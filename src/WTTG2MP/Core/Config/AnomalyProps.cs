using System;
using System.Collections.Generic;
using WTTG2MP.Core.Anomaly;

namespace WTTG2MP.Core.Config
{
    /// <summary>What an anomaly target is in the world.</summary>
    public enum TargetKind : byte
    {
        /// <summary>A prop: a renderer (and its children) from the prop survey.</summary>
        Prop = 0,
        /// <summary>A door leaf (a door that is closed in the mirrored world).</summary>
        Door = 1,
        /// <summary>A building lamp (a Light).</summary>
        Lamp = 2,
        /// <summary>A free floor or table spot of an area (Figure, and where an Extra goes).</summary>
        Spot = 3,
        /// <summary>An operator camera (Camera fault).</summary>
        Camera = 4,
    }

    /// <summary>
    /// One curated anomaly target (decisions R60): our own data, measured by the <c>props</c> smoke (docs/building-survey.md):
    /// the object's scene path in the game's <c>apartment</c> scene ("#n" picks the n-th object with that path), its area, its
    /// size (largest bounds extent, metres), whether its renderers are static-batched (then only hiding works), a point
    /// (bounds centre; a spot's floor point) and the default cameras that see it.
    /// </summary>
    public sealed class AnomalyTarget
    {
        public string Key = "";
        public TargetKind Kind;
        public string Area = "";
        public string Path = "";
        public float Size;
        public bool Batched;
        public float X, Y, Z;
        public string[] Cameras = new string[0];

        public AnomalyTarget() { }

        public AnomalyTarget(string key, TargetKind kind, string area, string path, float size, bool batched, float x, float y, float z, params string[] cameras)
        {
            Key = key;
            Kind = kind;
            Area = area;
            Path = path;
            Size = size;
            Batched = batched;
            X = x;
            Y = y;
            Z = z;
            Cameras = cameras ?? new string[0];
        }

        public bool SeenBy(string camera)
        {
            return Array.IndexOf(Cameras, camera) >= 0;
        }
    }

    /// <summary>
    /// The anomaly targets for the default cameras and the rules which type may use which target (plan "Anomaly catalogue").
    /// The host picks from it; the guest resolves the same keys in its own world (and acknowledges or voids, R60).
    /// </summary>
    public sealed class AnomalyCatalog
    {
        /// <summary>The building's IR "night areas": never lit for colour anomalies (R40, plan "Light").</summary>
        public static readonly string[] NightAreas = { "stairwell", "balcony", "alley", "street" };

        /// <summary>Areas never used for anything: the hacker's own room is checked at spawn time; nothing here is fixed.</summary>
        readonly List<AnomalyTarget> targets = new List<AnomalyTarget>();
        readonly Dictionary<string, AnomalyTarget> byKey = new Dictionary<string, AnomalyTarget>();
        readonly Dictionary<string, AnchorSpec> cameras = new Dictionary<string, AnchorSpec>();
        readonly List<string> cameraOrder = new List<string>();

        public AnomalyCatalog(IList<AnomalyTarget> list, IList<AnchorSpec> cams)
        {
            foreach (AnchorSpec a in cams)
            {
                if (a == null || cameras.ContainsKey(a.Name)) continue;
                cameras[a.Name] = a;
                cameraOrder.Add(a.Name);
            }
            foreach (AnomalyTarget t in list)
            {
                if (t == null || byKey.ContainsKey(t.Key)) continue;
                byKey[t.Key] = t;
                targets.Add(t);
            }
            foreach (string c in cameraOrder)
            {
                AnchorSpec a = cameras[c];
                BuildingArea area = BuildingModel.AreaAt(a.X, a.Y, a.Z);
                var t = new AnomalyTarget("cam:" + c, TargetKind.Camera, area != null ? area.Id : "", "", 0f, false, a.X, a.Y, a.Z, c);
                if (!byKey.ContainsKey(t.Key))
                {
                    byKey[t.Key] = t;
                    targets.Add(t);
                }
            }
        }

        /// <summary>The default catalogue: the curated table with the default cameras.</summary>
        public static AnomalyCatalog Default()
        {
            return new AnomalyCatalog(AnomalyProps.Targets(), CameraTable.Defaults());
        }

        public IList<AnomalyTarget> Targets { get { return targets; } }
        public IList<string> CameraNames { get { return cameraOrder; } }

        public AnomalyTarget Get(string key)
        {
            AnomalyTarget t;
            return key != null && byKey.TryGetValue(key, out t) ? t : null;
        }

        public bool HasCamera(string name) { return name != null && cameras.ContainsKey(name); }

        public CameraPower PowerOf(string camera)
        {
            AnchorSpec a;
            return camera != null && cameras.TryGetValue(camera, out a) ? a.PowerOrBuilding : CameraPower.Building;
        }

        /// <summary>A camera shows a picture: building cameras always, breaker cameras only with the power on (R39).</summary>
        public bool HasSignal(string camera, bool powerOn)
        {
            return powerOn || PowerOf(camera) != CameraPower.Breaker;
        }

        public static bool IsNightArea(string area) { return Array.IndexOf(NightAreas, area) >= 0; }

        /// <summary>The spots of <paramref name="area"/> that a camera of <paramref name="near"/> also sees.</summary>
        public List<AnomalyTarget> SpotsFor(AnomalyTarget near)
        {
            var l = new List<AnomalyTarget>();
            foreach (AnomalyTarget t in targets)
            {
                if (t.Kind != TargetKind.Spot || t.Area != near.Area) continue;
                foreach (string c in t.Cameras)
                    if (near.SeenBy(c))
                    {
                        l.Add(t);
                        break;
                    }
            }
            return l;
        }

        /// <summary>Whether <paramref name="type"/> may use <paramref name="t"/> under <paramref name="rules"/> (static rules only;
        /// light, signal, threats and caps are checked at spawn time).</summary>
        public bool Allows(AnomalyType type, AnomalyTarget t, PresetRules rules)
        {
            if (t == null) return false;
            switch (type)
            {
                case AnomalyType.Missing:
                    return t.Kind == TargetKind.Prop && t.Size >= rules.MinMissingSize;
                case AnomalyType.Moved:
                    return t.Kind == TargetKind.Prop && !t.Batched && t.Size >= 0.25f;
                case AnomalyType.Strange:
                    return t.Kind == TargetKind.Prop && !t.Batched && t.Size >= 0.3f;
                case AnomalyType.Extra:
                    return t.Kind == TargetKind.Prop && !t.Batched && t.Size >= 0.25f && SpotsFor(t).Count >= 1;
                case AnomalyType.Changed:
                    return t.Kind == TargetKind.Prop && t.Size >= rules.MinChangedSize;
                case AnomalyType.Door:
                    return t.Kind == TargetKind.Door;
                case AnomalyType.Light:
                    return t.Kind == TargetKind.Lamp;
                case AnomalyType.Figure:
                    return t.Kind == TargetKind.Spot;
                case AnomalyType.CameraFault:
                    return t.Kind == TargetKind.Camera;
                default:
                    return false;
            }
        }

        /// <summary>The variants of <paramref name="type"/> allowed by the preset.</summary>
        public static bool VariantAllowed(AnomalyType type, byte variant, PresetRules rules)
        {
            if (variant >= AnomalyVariant.Count(type)) return false;
            if (type == AnomalyType.Strange && variant == AnomalyVariant.StrangeBig && !rules.StrangeBig) return false;
            return true;
        }
    }

    /// <summary>
    /// The curated table, our own data from the <c>props</c> smoke (docs/building-survey.md "Anomaly props"): props the default
    /// cameras show with at least 100 of 36864 pixels, the doors a camera sees (never the apartment's main door, R59), the
    /// building lamps whose loss is measurable on a camera (never the apartment's or corridor 8's, R59), and free floor spots
    /// where a standing person is in a camera's picture. "Batched" = only hiding works (no copy of the mesh is kept, R60).
    /// </summary>
    public static class AnomalyProps
    {
        static AnomalyTarget T(string key, TargetKind kind, string area, string path, float size, bool batched, float x, float y, float z, params string[] cams)
        {
            return new AnomalyTarget(key, kind, area, path, size, batched, x, y, z, cams);
        }

        public static List<AnomalyTarget> Targets()
        {
            return new List<AnomalyTarget>
            {
                T("apartment.lchairbacklow", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/L_chair_back_low", 1.34f, false, -8.39f, 39.86f, 0.33f, "Main room"),
                T("apartment.couch", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/couch", 3.12f, false, -7.45f, 39.68f, 2.77f, "Main room"),
                T("apartment.chaircomputer", TargetKind.Prop, "apartment", "ApartmentStructure/NonStatic/MainRoom/chairComputer", 1.30f, false, 3.14f, 40.23f, -3.73f, "Desk"),
                T("apartment.wardrobebase", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/WardrobeBase", 2.59f, false, -3.24f, 40.49f, 2.94f, "Main room"),
                T("apartment.bed", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/bed", 2.34f, false, -7.80f, 40.20f, -2.50f, "Main room", "Desk"),
                T("apartment.desk", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/desk", 1.86f, false, 3.80f, 40.05f, -3.77f, "Desk"),
                T("apartment.coffeetable", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/coffeeTable", 1.13f, false, -6.93f, 39.48f, 1.10f, "Main room"),
                T("apartment.bench", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/Bench", 1.50f, true, 3.97f, 39.80f, -1.24f, "Desk"),
                T("apartment.folderlarge", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/FolderLarge", 0.43f, true, 3.96f, 40.58f, -3.08f, "Desk"),
                T("apartment.pinboard", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/PinBoard", 1.41f, true, 1.83f, 41.18f, -4.87f, "Desk"),
                T("apartment.computermonitor", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/Computer/WTTG2_AB_computer/computerMonitor", 0.95f, true, 4.07f, 40.80f, -3.82f, "Desk"),
                T("apartment.dresser", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/Dresser", 1.07f, false, -5.34f, 40.12f, -4.57f, "Main room"),
                T("apartment.picture", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/Picture", 0.79f, true, 3.43f, 41.19f, 3.36f, "Desk"),
                T("apartment.lampbase2", TargetKind.Prop, "apartment", "ApartmentStructure/NonStatic/MainRoom/AptLightFixuers/Group3/lampBase2", 1.58f, false, 3.91f, 40.37f, 0.05f, "Desk"),
                T("apartment.refrigerator", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/refrigerator", 1.89f, false, -1.30f, 40.52f, 2.87f, "Desk"),
                T("apartment.buffettable", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/buffetTable", 1.66f, false, -2.81f, 39.66f, -0.08f, "Main room"),
                T("apartment.picture1", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/Picture1", 1.27f, true, -5.35f, 41.18f, -4.85f, "Main room"),
                T("apartment.dinnertable", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/dinnerTable", 1.17f, false, 1.73f, 40.07f, 2.77f, "Desk"),
                T("apartment.bedsidetable1", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/bedsideTable1", 0.79f, false, -8.67f, 39.94f, -3.75f, "Main room"),
                T("apartment.kitchenchair01", TargetKind.Prop, "apartment", "ApartmentStructure/Static/MainRoom/kitchenChair01", 1.14f, false, 0.56f, 40.15f, -0.86f, "Desk"),
                T("bathroom.laundryhamper", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/LaundryHamper", 0.82f, false, 4.62f, 39.98f, 2.91f, "Bathroom"),
                T("bathroom.sink", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/SInk", 0.76f, false, 6.27f, 40.30f, 2.62f, "Bathroom"),
                T("bathroom.toilet", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/Toilet", 0.99f, false, 5.97f, 40.07f, 1.66f, "Bathroom"),
                T("bathroom.shelves", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/shelves", 0.63f, true, 6.45f, 40.97f, 2.62f, "Bathroom"),
                T("bathroom.bathroomrug", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/BathroomRug", 0.95f, false, 5.05f, 39.58f, 1.67f, "Bathroom"),
                T("bathroom.towel", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/Towel", 0.79f, true, 5.51f, 40.57f, 3.30f, "Bathroom"),
                T("bathroom.towelrack", TargetKind.Prop, "bathroom", "ApartmentStructure/Static/BathRoom/towelRack", 0.92f, false, 5.39f, 40.94f, 3.32f, "Bathroom"),
                T("bathroom.showercurtainleft", TargetKind.Prop, "bathroom", "ApartmentStructure/NonStatic/MainRoom/ShowerCurtain/CurtainLeft/Geo/ShowerCurtainLeft", 2.05f, true, 6.00f, 40.78f, 0.81f, "Bathroom"),
                T("bathroom.curtainright1", TargetKind.Prop, "bathroom", "ApartmentStructure/NonStatic/MainRoom/ShowerCurtain/CurtainRight/Geo 1/CurtainRight 1", 2.14f, true, 5.07f, 40.77f, 0.81f, "Bathroom"),
                T("lobby.pinboard", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyPapers/PinBoard", 1.41f, true, 6.00f, 1.90f, -24.19f, "Lobby wide"),
                T("lobby.chair1", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyChairs/Chair1", 1.27f, false, -2.79f, 0.53f, -24.24f, "Lobby", "Lobby wide"),
                T("lobby.lobbylight4", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTGG2_AB_LobbyLightsProps/LobbyLight4", 1.24f, true, -1.07f, 2.89f, -26.29f, "Lobby", "Lobby wide"),
                T("lobby.couch", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG_AB_LobbyCouch/couch", 2.43f, false, -4.26f, 0.53f, -21.76f, "Lobby", "Lobby wide", "Lobby entrance"),
                T("lobby.lobbylight5", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTGG2_AB_LobbyLightsProps/LobbyLight5", 1.24f, true, -1.07f, 2.89f, -17.16f, "Lobby entrance"),
                T("lobby.sidetable1", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyCoffeeTable/SideTable1", 0.64f, false, -3.90f, 0.31f, -23.56f, "Lobby"),
                T("lobby.vase2", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_lobby/Vase2", 0.83f, false, -4.25f, 0.42f, -25.03f, "Lobby"),
                T("lobby.chair2", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyChairs/Chair2", 1.26f, false, -2.81f, 0.53f, -19.35f, "Lobby", "Lobby entrance"),
                T("lobby.coffeetable", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyCoffeeTable/coffeeTable", 2.52f, false, -2.76f, 0.30f, -21.77f, "Lobby", "Lobby wide", "Lobby entrance"),
                T("lobby.lobbyentryrug", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTGG2_AB_LobbyLightsProps/LobbyEntryRug", 2.41f, false, -1.59f, 0.00f, -28.60f, "Lobby wide"),
                T("lobby.mailrug", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTGG2_AB_LobbyLightsProps/MailRug", 2.77f, false, 6.11f, 0.42f, -26.49f, "Lobby"),
                T("lobby.largepiece2", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyArt2/LargePiece2", 1.95f, true, -4.82f, 1.96f, -21.78f, "Lobby", "Lobby entrance"),
                T("lobby.vase1", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_lobby/Vase1", 0.83f, false, -4.25f, 0.42f, -18.08f, "Lobby entrance"),
                T("lobby.lobbylight1", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTGG2_AB_LobbyLightsProps/LobbyLight1", 1.49f, true, -1.01f, 2.83f, -21.89f, "Lobby"),
                T("lobby.chair4", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyChairs/Chair4", 1.09f, false, -4.21f, 0.53f, -26.44f, "Lobby wide"),
                T("lobby.largepiece3", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_LobbyArt2/LargePiece3", 1.36f, true, 4.27f, 1.64f, -21.55f, "Lobby", "Lobby entrance"),
                T("lobby.vase3", TargetKind.Prop, "lobby", "ApartmentStructure/Static/Lobby/WTTG2_AB_lobby/Vase3", 0.83f, false, -3.26f, 0.42f, -29.05f, "Lobby wide"),
                T("deaddroproom.shelves", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Shelves", 2.10f, false, 24.54f, 1.50f, 195.90f, "Dead drop room"),
                T("deaddroproom.box6", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Box6", 0.39f, true, 24.54f, 2.70f, 195.32f, "Dead drop room"),
                T("deaddroproom.garbagecan3", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/garbageCan3", 1.02f, false, 22.64f, 0.96f, 195.95f, "Dead drop room"),
                T("deaddroproom.box7", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Box7", 0.39f, true, 24.54f, 2.70f, 195.73f, "Dead drop room"),
                T("deaddroproom.traygroup", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/TrayGroup", 0.95f, true, 24.60f, 1.44f, 196.02f, "Dead drop room"),
                T("deaddroproom.box8", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Box8", 0.39f, true, 24.55f, 2.70f, 196.14f, "Dead drop room"),
                T("deaddroproom.box1", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Box1", 0.39f, false, 24.55f, 1.32f, 195.33f, "Dead drop room"),
                T("deaddroproom.boxbydoor1", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/BoxByDoor#1", 0.69f, true, 22.62f, 1.22f, 197.78f, "Dead drop room"),
                T("deaddroproom.cans", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Cans", 0.68f, true, 24.59f, 2.00f, 196.21f, "Dead drop room"),
                T("deaddroproom.menus", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Menus", 0.47f, true, 24.53f, 1.36f, 196.15f, "Dead drop room"),
                T("deaddroproom.chair2", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/Chair2", 1.35f, false, 22.69f, 1.23f, 195.29f, "Dead drop room"),
                T("deaddroproom.boxbydoor", TargetKind.Prop, "deaddroproom", "DeadDrop/Static/WTTG2_DD_SideRoom/BoxByDoor", 0.68f, true, 22.69f, 0.71f, 197.72f, "Dead drop room"),
                T("maintenance.closet", TargetKind.Prop, "maintenance", "ApartmentStructure/Static/StairWell/WTTG2_AB_MaintenanceRoomProps/Culled/closet", 2.23f, false, 27.26f, 40.69f, -2.65f, "Maintenance room"),
                T("maintenance.whiteboard", TargetKind.Prop, "maintenance", "ApartmentStructure/Static/StairWell/WTTG2_AB_MaintenanceRoomProps/Culled/WhiteBoard", 0.88f, true, 25.35f, 40.99f, -3.69f, "Maintenance room"),
                T("maintenance.lightboxes", TargetKind.Prop, "maintenance", "ApartmentStructure/Static/StairWell/WTTG2_AB_MaintenanceRoomProps/Culled/LightBoxes", 2.00f, false, 25.47f, 40.32f, -3.92f, "Maintenance room"),
                T("maintenance.organizer", TargetKind.Prop, "maintenance", "ApartmentStructure/Static/StairWell/WTTG2_AB_MaintenanceRoomProps/Culled/Organizer", 0.46f, true, 27.39f, 40.71f, -4.12f, "Maintenance room"),
                T("maintenance.stool", TargetKind.Prop, "maintenance", "ApartmentStructure/Static/StairWell/WTTG2_AB_MaintenanceRoomProps/Culled/Stool", 0.82f, false, 27.08f, 39.99f, -3.73f, "Maintenance room"),
                T("maintenance.workbench", TargetKind.Prop, "maintenance", "ApartmentStructure/Static/StairWell/WTTG2_AB_MaintenanceRoomProps/Culled/WorkBench", 1.21f, false, 27.31f, 40.04f, -3.87f, "Maintenance room"),
                T("stairwell.tub", TargetKind.Prop, "stairwell", "ApartmentStructure/Static/StairWell/WTTG2_AB_stairwellTrash/tub", 0.87f, false, 25.08f, 29.06f, -8.79f, "Stairs middle"),
                T("stairwell.trashpile15", TargetKind.Prop, "stairwell", "ApartmentStructure/Static/StairWell/WTTG2_AB_stairwellTrash/Trashpile15", 1.61f, true, 29.01f, 0.19f, -7.57f, "Stairs bottom"),
                T("stairwell.garbagecan1", TargetKind.Prop, "stairwell", "ApartmentStructure/Static/StairWell/WTTG2_AB_stairwellTrash/garbageCan1", 1.05f, false, 34.96f, 0.52f, -8.89f, "Stairs bottom"),
                T("alley.dumpster1", TargetKind.Prop, "alley", "DeadDrop/Static/dumpster1", 2.84f, false, 16.96f, 1.01f, 200.71f, "Dead drop alley", "Alley (from the street)"),
                T("alley.garbagecan3", TargetKind.Prop, "alley", "DeadDrop/Static/garbageCan3", 1.02f, false, 8.79f, 0.51f, 198.51f, "Alley (from the street)"),
                T("hall10.doorexit1", TargetKind.Door, "hall10", "ApartmentStructure/NonStatic/Misc/WTTG2_AB_DoorExit/Floor10Door/DoorExit 1", 2.22f, false, 24.74f, 52.00f, -6.28f, "Stairs top"),
                T("hall1.doorexit2", TargetKind.Door, "hall1", "ApartmentStructure/NonStatic/Misc/WTTG2_AB_DoorExit/Floor1Door/DoorExit 2", 2.22f, false, 24.74f, 1.11f, -6.28f, "Stairs bottom"),
                T("hall6.doorexit5", TargetKind.Door, "hall6", "ApartmentStructure/NonStatic/Misc/WTTG2_AB_DoorExit/Floor6Door/DoorExit 5", 2.22f, false, 24.74f, 29.39f, -6.28f, "Stairs middle"),
                T("hall8.doorexit6", TargetKind.Door, "hall8", "ApartmentStructure/NonStatic/Misc/WTTG2_AB_DoorExit/Floor8Door/DoorExit 6", 2.22f, false, 24.74f, 40.70f, -6.28f, "Stairwell"),
                T("maintenance.door", TargetKind.Door, "maintenance", "ApartmentStructure/NonStatic/Misc/MaintenanceRoomDoor/Door", 2.20f, false, 26.42f, 40.70f, -4.94f, "Stairwell", "Maintenance room"),
                T("deaddroproom.base", TargetKind.Door, "deaddroproom", "DeadDrop/NonStatic/Door/Base", 2.17f, false, 23.61f, 1.55f, 198.13f, "Dead drop room"),
                T("bathroom.doorbathroom", TargetKind.Door, "bathroom", "ApartmentStructure/NonStatic/MainRoom/WTTG2_AB_ApartmentDoors/BathroomDoor/doorBathroom", 2.18f, false, 4.34f, 40.68f, 1.84f, "Bathroom"),
                T("stairwell.maintenanceroomfake1", TargetKind.Door, "stairwell", "ApartmentStructure/Static/StairWell/WTTG2_AB_stairwell/MaintenanceRoomFake1", 2.31f, false, 26.42f, 51.99f, -5.01f, "Stairs top"),
                T("stairwell.maintenanceroomfake2", TargetKind.Door, "stairwell", "ApartmentStructure/Static/StairWell/WTTG2_AB_stairwell/MaintenanceRoomFake2", 2.31f, false, 26.42f, 29.37f, -5.01f, "Stairs middle"),
                T("stairwell.maintenanceroomfake5", TargetKind.Door, "stairwell", "ApartmentStructure/Static/StairWell/WTTG2_AB_stairwell/MaintenanceRoomFake5", 2.31f, false, 26.42f, 1.10f, -5.01f, "Stairs bottom"),

                T("hall10.lampfloor10halllight4", TargetKind.Lamp, "hall10", "Lighting/HallWays/Floor10/hallLight#4", 0.3f, false, 22.48f, 53.43f, -6.31f, "Hall 10"),
                T("hall1.lamplobbyhallhalllight4", TargetKind.Lamp, "hall1", "Lighting/HallWays/LobbyHall/hallLight#4", 0.3f, false, 22.48f, 2.52f, -6.31f, "Hall 1"),
                T("hall6.lampfloor6halllight4", TargetKind.Lamp, "hall6", "Lighting/HallWays/Floor6/hallLight#4", 0.3f, false, 22.48f, 30.82f, -6.31f, "Hall 6"),
                T("hall5.lampfloor5halllight4", TargetKind.Lamp, "hall5", "Lighting/HallWays/Floor5/hallLight#4", 0.3f, false, 22.48f, 25.16f, -6.31f, "Hall 5"),
                T("hall3.lampfloor3halllight4", TargetKind.Lamp, "hall3", "Lighting/HallWays/Floor3/hallLight#4", 0.3f, false, 22.48f, 13.86f, -6.31f, "Hall 3"),
                T("lobby.lamplobbylightsceillight1", TargetKind.Lamp, "lobby", "Lighting/LobbyLights/ceilLight#1", 0.3f, false, 6.12f, 3.17f, -26.48f, "Lobby", "Lobby wide"),
                T("lobby.lamplobbylightsceillight", TargetKind.Lamp, "lobby", "Lighting/LobbyLights/ceilLight", 0.3f, false, 2.20f, 3.17f, -16.76f, "Lobby entrance"),
                T("lobby.lamplobbylightschanlight2", TargetKind.Lamp, "lobby", "Lighting/LobbyLights/chanLight#2", 0.3f, false, -1.09f, 2.62f, -26.28f, "Lobby", "Lobby wide"),
                T("lobby.lamplobbylightschanlight", TargetKind.Lamp, "lobby", "Lighting/LobbyLights/chanLight", 0.3f, false, -1.09f, 2.62f, -17.15f, "Lobby", "Lobby entrance"),
                T("stairwell.lampstairwellpointlight20", TargetKind.Lamp, "stairwell", "Lighting/StairWell/Point light (20)", 0.3f, false, 26.18f, 4.37f, -7.94f, "Stairs bottom"),
                T("stairwell.lampstairwellpointlight4", TargetKind.Lamp, "stairwell", "Lighting/StairWell/Point light (4)", 0.3f, false, 26.18f, 55.05f, -7.94f, "Stairs top"),
                T("stairwell.lampstairwellpointlight10", TargetKind.Lamp, "stairwell", "Lighting/StairWell/Point light (10)", 0.3f, false, 26.18f, 32.41f, -7.94f, "Stairs middle"),
                T("stairwell.lampstairwellpointlight", TargetKind.Lamp, "stairwell", "Lighting/StairWell/Point light", 0.3f, false, 26.18f, 43.73f, -7.94f, "Stairwell", "Maintenance room"),
                T("alley.lampdeaddropwalllight1", TargetKind.Lamp, "alley", "Lighting/DeadDrop/WallLight#1", 0.3f, false, 17.25f, 2.81f, 198.41f, "Dead drop alley"),
                T("alley.lampdeaddropwalllight2", TargetKind.Lamp, "alley", "Lighting/DeadDrop/WallLight#2", 0.3f, false, 33.93f, 2.82f, 201.13f, "Alley east end"),
                T("alley.lampdeaddropwalllight", TargetKind.Lamp, "alley", "Lighting/DeadDrop/WallLight", 0.3f, false, 9.88f, 2.78f, 201.18f, "Alley (from the street)"),
                T("deaddroproom.lampdeaddropsideroomlight", TargetKind.Lamp, "deaddroproom", "Lighting/DeadDrop/SideRoomLight", 0.3f, false, 23.55f, 3.05f, 196.22f, "Dead drop room"),
                T("maintenance.lampmatienceroompointlight", TargetKind.Lamp, "maintenance", "Lighting/MatienceRoom/Point light", 0.3f, false, 26.33f, 41.95f, -3.03f, "Maintenance room"),

                T("bathroom.spot0", TargetKind.Spot, "bathroom", "", 0.5f, false, 4.7f, 39.583f, 1.6f, "Bathroom"),
                T("apartment.spot1", TargetKind.Spot, "apartment", "", 0.5f, false, -8.4f, 40.225f, -3.1f, "Main room", "Desk"),
                T("bathroom.spot2", TargetKind.Spot, "bathroom", "", 0.5f, false, 5.6f, 39.583f, 2.4f, "Bathroom"),
                T("apartment.spot3", TargetKind.Spot, "apartment", "", 0.5f, false, 0.1f, 39.583f, -4.1f, "Main room", "Desk"),
                T("apartment.spot4", TargetKind.Spot, "apartment", "", 0.5f, false, -0.4f, 39.583f, 2.9f, "Desk"),
                T("apartment.spot5", TargetKind.Spot, "apartment", "", 0.5f, false, -6.9f, 39.788f, 2.4f, "Main room", "Desk"),
                T("apartment.spot6", TargetKind.Spot, "apartment", "", 0.5f, false, -3.9f, 39.583f, -1.6f, "Main room", "Desk"),
                T("maintenance.spot7", TargetKind.Spot, "maintenance", "", 0.5f, false, 26.1f, 39.58f, -4.55f, "Maintenance room"),
                T("maintenance.spot8", TargetKind.Spot, "maintenance", "", 0.5f, false, 26.6f, 39.58f, -3.05f, "Maintenance room"),
                T("lobby.spot9", TargetKind.Spot, "lobby", "", 0.5f, false, -1.6f, 0.008f, -22.3f, "Lobby", "Lobby wide", "Lobby entrance"),
                T("lobby.spot11", TargetKind.Spot, "lobby", "", 0.5f, false, 2.9f, 0f, -15.8f, "Lobby"),
                T("lobby.spot12", TargetKind.Spot, "lobby", "", 0.5f, false, 3.9f, 0f, -27.8f, "Lobby entrance"),
                T("lobby.spot14", TargetKind.Spot, "lobby", "", 0.5f, false, -4.1f, 0f, -28.3f, "Lobby wide"),
                T("stairwell.spot15", TargetKind.Spot, "stairwell", "", 0.5f, false, 31.6f, 0f, -7.7f, "Stairs bottom"),
                T("stairwell.spot16", TargetKind.Spot, "stairwell", "", 0.5f, false, 34.6f, 53.715f, -5.7f, "Stairs top"),
                T("stairwell.spot17", TargetKind.Spot, "stairwell", "", 0.5f, false, 32.6f, 53.715f, -6.7f, "Stairs top"),
                T("alley.spot18", TargetKind.Spot, "alley", "", 0.5f, false, 18.9f, 0f, 198.9f, "Dead drop alley", "Alley (from the street)", "Alley east end"),
                T("alley.spot21", TargetKind.Spot, "alley", "", 0.5f, false, 28.4f, 0f, 198.9f, "Dead drop alley", "Alley east end"),
                T("alley.spot22", TargetKind.Spot, "alley", "", 0.5f, false, 9.4f, 0f, 198.9f, "Alley (from the street)"),
                T("hall1.spot31", TargetKind.Spot, "hall1", "", 0.5f, false, 21.9f, 0f, -5.6f, "Hall 1"),
                T("hall1.spot34", TargetKind.Spot, "hall1", "", 0.5f, false, 15.9f, 0f, -7.1f, "Hall 1"),
                T("hall1.spot35", TargetKind.Spot, "hall1", "", 0.5f, false, 12.9f, 0f, -5.6f, "Hall 1"),
                T("hall3.spot37", TargetKind.Spot, "hall3", "", 0.5f, false, 21.9f, 11.311f, -5.6f, "Hall 3"),
                T("hall3.spot38", TargetKind.Spot, "hall3", "", 0.5f, false, 12.4f, 11.311f, -6.6f, "Hall 3"),
                T("hall3.spot40", TargetKind.Spot, "hall3", "", 0.5f, false, 17.4f, 11.311f, -6.6f, "Hall 3"),
                T("hall3.spot41", TargetKind.Spot, "hall3", "", 0.5f, false, 14.9f, 11.311f, -5.6f, "Hall 3"),
                T("hall5.spot43", TargetKind.Spot, "hall5", "", 0.5f, false, 21.9f, 22.62f, -5.6f, "Hall 5"),
                T("hall5.spot44", TargetKind.Spot, "hall5", "", 0.5f, false, 12.4f, 22.62f, -6.6f, "Hall 5"),
                T("hall5.spot46", TargetKind.Spot, "hall5", "", 0.5f, false, 17.4f, 22.62f, -6.6f, "Hall 5"),
                T("hall5.spot47", TargetKind.Spot, "hall5", "", 0.5f, false, 14.9f, 22.62f, -5.6f, "Hall 5"),
                T("hall6.spot49", TargetKind.Spot, "hall6", "", 0.5f, false, 21.9f, 28.273f, -5.6f, "Hall 6"),
                T("hall6.spot50", TargetKind.Spot, "hall6", "", 0.5f, false, 12.4f, 28.273f, -6.6f, "Hall 6"),
                T("hall6.spot52", TargetKind.Spot, "hall6", "", 0.5f, false, 17.4f, 28.273f, -6.6f, "Hall 6"),
                T("hall6.spot53", TargetKind.Spot, "hall6", "", 0.5f, false, 14.9f, 28.273f, -5.6f, "Hall 6"),
                T("hall8.spot54", TargetKind.Spot, "hall8", "", 0.5f, false, -5.1f, 39.583f, -5.6f, "Main door (outside)", "Hall 8 (elevator end)"),
                T("hall8.spot56", TargetKind.Spot, "hall8", "", 0.5f, false, -24.1f, 39.583f, -6.6f, "Hall 8 (elevator end)"),
                T("hall8.spot57", TargetKind.Spot, "hall8", "", 0.5f, false, 4.9f, 39.583f, -6.6f, "Hallway"),
                T("hall8.spot58", TargetKind.Spot, "hall8", "", 0.5f, false, -14.6f, 39.583f, -6.1f, "Hall 8 (elevator end)"),
                T("hall10.spot61", TargetKind.Spot, "hall10", "", 0.5f, false, 21.9f, 50.892f, -5.6f, "Hall 10"),
                T("hall10.spot62", TargetKind.Spot, "hall10", "", 0.5f, false, 12.4f, 50.892f, -6.6f, "Hall 10"),
                T("hall10.spot64", TargetKind.Spot, "hall10", "", 0.5f, false, 17.4f, 50.892f, -6.6f, "Hall 10"),
                T("hall10.spot65", TargetKind.Spot, "hall10", "", 0.5f, false, 14.9f, 50.892f, -5.6f, "Hall 10"),
            };
        }
    }
}
