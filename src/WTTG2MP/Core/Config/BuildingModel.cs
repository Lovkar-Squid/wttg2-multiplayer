using System;
using System.Collections.Generic;

namespace WTTG2MP.Core.Config
{
    /// <summary>Where an area sits in its floor's row of the building map.</summary>
    public enum MapLane : byte
    {
        /// <summary>The corridor of a floor (the middle band of every built floor).</summary>
        Hall = 0,
        /// <summary>Rooms beside the corridor: the apartment, the lobby, the maintenance room, the dead drop room.</summary>
        Rooms = 1,
        /// <summary>Outdoors behind the rooms: the balcony.</summary>
        Outside = 2,
        /// <summary>A column over every floor of the building (the stairwell).</summary>
        Full = 3,
    }

    /// <summary>Which power a camera hangs on (decisions R39).</summary>
    public enum CameraPower : byte
    {
        /// <summary>The building's own power: the game never switches it off.</summary>
        Building = 0,
        /// <summary>The apartment's breaker (PowerBehaviour): off in a blackout.</summary>
        Breaker = 1,
    }

    /// <summary>A modelled part of the world: a box in world coordinates and its place on the map.</summary>
    public sealed class BuildingArea
    {
        public readonly string Id;
        public readonly string Label;
        /// <summary>Floor number (1-10), 0 = the street outside (the dead drop, reached through the lobby door).</summary>
        public readonly int Floor;
        public readonly MapLane Lane;
        public readonly float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        /// <summary>The PLAYER_LOCATION value of the game's location volume this area is (255 = none).</summary>
        public readonly byte Location;
        public readonly CameraPower Power;

        public BuildingArea(string id, string label, int floor, MapLane lane, byte location, CameraPower power,
            float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            Id = id;
            Label = label;
            Floor = floor;
            Lane = lane;
            Location = location;
            Power = power;
            MinX = minX;
            MinY = minY;
            MinZ = minZ;
            MaxX = maxX;
            MaxY = maxY;
            MaxZ = maxZ;
        }

        public bool Contains(float x, float y, float z)
        {
            return x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
        }

        public float Volume { get { return (MaxX - MinX) * (MaxY - MinY) * (MaxZ - MinZ); } }
    }

    /// <summary>
    /// The game's building as the survey smoke measured it (docs/building-survey.md): one stairwell, corridors on floors
    /// 1, 3, 5, 6, 8 and 10 (2, 4, 7 and 9 have no floor at all), the apartment on floor 8, the lobby on floor 1, and the
    /// street with the dead drop far away (the lobby's front door teleports there). Our own measured numbers, no game data.
    /// </summary>
    public static class BuildingModel
    {
        /// <summary>Height of one storey (floor 3 is at 11.31, floor 10 at 50.89).</summary>
        public const float StoreyHeight = 5.655f;
        public const int TopFloor = 10;
        /// <summary>The corridors run along x; the stairwell is at the east end.</summary>
        public const float BuildingMinX = -28f, BuildingMaxX = 36f;
        /// <summary>The street (dead drop) map row's x range.</summary>
        public const float StreetMinX = -10f, StreetMaxX = 38f;
        /// <summary>Everything this far along z is the street, not the building.</summary>
        public const float StreetZ = 150f;

        // PLAYER_LOCATION values (game enum, declaration order): see Game/Modes/Operator/Rooms.cs.
        public const byte LocUnknown = 0, LocMainRoom = 1, LocBathRoom = 2, LocHall10 = 3, LocHall8 = 4, LocHall6 = 5, LocHall5 = 6, LocHall3 = 7, LocHall1 = 8,
            LocStairWay = 9, LocMaintenance = 10, LocLobby = 11, LocOutside = 12, LocDeadDrop = 13, LocLobbyComputer = 14, LocDeadDropRoom = 15, LocNone = 255;

        static readonly int[] Built = { 1, 3, 5, 6, 8, 10 };

        /// <summary>Floor numbers with a modelled corridor, top to bottom order is up to the caller.</summary>
        public static int[] BuiltFloors { get { return (int[])Built.Clone(); } }

        public static bool IsBuilt(int floor) { return Array.IndexOf(Built, floor) >= 0; }

        /// <summary>The floor's level (y of its corridor floor).</summary>
        public static float FloorY(int floor) { return (floor - 1) * StoreyHeight; }

        /// <summary>The floor a height belongs to (1..TopFloor; a point up to 0.4 m under a floor counts to it).</summary>
        public static int FloorOf(float y)
        {
            int f = (int)Math.Floor((y + 0.4f) / StoreyHeight) + 1;
            return Math.Max(1, Math.Min(TopFloor, f));
        }

        /// <summary>The areas, smallest first within a floor so a lookup finds rooms before their surroundings.</summary>
        public static readonly IList<BuildingArea> Areas = BuildAreas();

        static List<BuildingArea> BuildAreas()
        {
            var a = new List<BuildingArea>
            {
                new BuildingArea("bathroom", "Bathroom", 8, MapLane.Rooms, LocBathRoom, CameraPower.Breaker, 4.3f, 39.4f, -0.3f, 6.6f, 42.3f, 3.4f),
                new BuildingArea("apartment", "Apartment 8", 8, MapLane.Rooms, LocMainRoom, CameraPower.Breaker, -9.3f, 39.4f, -5.0f, 6.6f, 42.6f, 3.4f),
                new BuildingArea("balcony", "Balcony", 8, MapLane.Outside, LocOutside, CameraPower.Building, -9.2f, 36.5f, 3.4f, 3.6f, 47.7f, 8.0f),
                new BuildingArea("maintenance", "Maintenance", 8, MapLane.Rooms, LocMaintenance, CameraPower.Building, 25.2f, 39.4f, -4.95f, 27.4f, 42.3f, -1.4f),
                new BuildingArea("lobby", "Lobby", 1, MapLane.Rooms, LocLobby, CameraPower.Building, -6.5f, -0.5f, -30.2f, 8.8f, 3.4f, -7.7f),
                new BuildingArea("stairwell", "Stairwell", TopFloor, MapLane.Full, LocStairWay, CameraPower.Building, 24.7f, -0.5f, -11.1f, 35.8f, 59.2f, -4.5f),
                new BuildingArea("deaddroproom", "Dead drop room", 0, MapLane.Rooms, LocDeadDropRoom, CameraPower.Building, 22.2f, -0.5f, 195.0f, 24.9f, 3.6f, 198.1f),
                new BuildingArea("alley", "Alley", 0, MapLane.Hall, LocDeadDrop, CameraPower.Building, 1.0f, -0.5f, 196.0f, 38.2f, 6.3f, 204.0f),
                new BuildingArea("street", "Street", 0, MapLane.Hall, LocDeadDrop, CameraPower.Building, -12.0f, -0.5f, 180.0f, 1.0f, 12f, 215.0f),
            };
            // The corridors: the game's location volumes, one per built floor; floor 8's lights hang on the breaker.
            byte[] locs = { LocHall1, LocHall3, LocHall5, LocHall6, LocHall8, LocHall10 };
            for (int i = 0; i < Built.Length; i++)
            {
                int f = Built[i];
                float y = FloorY(f);
                a.Add(new BuildingArea("hall" + f, "Hall " + f, f, MapLane.Hall, locs[i], f == 8 ? CameraPower.Breaker : CameraPower.Building,
                    -27.0f, y - 0.5f, -8.0f, 24.75f, y + 2.9f, -4.4f));
            }
            return a;
        }

        public static BuildingArea Find(string id)
        {
            foreach (BuildingArea a in Areas) if (a.Id == id) return a;
            return null;
        }

        /// <summary>The area containing a point (the smallest if several do), else null.</summary>
        public static BuildingArea AreaAt(float x, float y, float z)
        {
            BuildingArea best = null;
            foreach (BuildingArea a in Areas)
                if (a.Contains(x, y, z) && (best == null || a.Volume < best.Volume)) best = a;
            return best;
        }

        /// <summary>The area of a game location (PLAYER_LOCATION value) on a floor, for points the boxes miss.</summary>
        public static BuildingArea AreaOfLocation(byte location, float y)
        {
            if (location == LocLobbyComputer) location = LocLobby;
            if (location == LocDeadDrop) return Find("alley");
            foreach (BuildingArea a in Areas) if (a.Location == location) return a;
            return null;
        }

        /// <summary>The floor of a point: 0 on the street, else by height.</summary>
        public static int FloorAt(float x, float y, float z)
        {
            return z > StreetZ ? 0 : FloorOf(y);
        }

        /// <summary>Which power a camera at this point hangs on (breaker = the apartment and the corridor of floor 8).</summary>
        public static CameraPower PowerAt(float x, float y, float z)
        {
            BuildingArea a = AreaAt(x, y, z);
            return a != null ? a.Power : CameraPower.Building;
        }
    }
}
