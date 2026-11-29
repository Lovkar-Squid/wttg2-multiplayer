using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Guard
{
    /// <summary>
    /// Guest side of mode A (plan M5): the guard walks the mirror world. Clicks on shared things arrive here from
    /// <see cref="Patches.GuestInteractions"/> and go to the host as requests; refusals show as a small notice (a locked door
    /// also sounds locked). The guard world from the host is brought into the guest's world every frame
    /// (<see cref="GuardWorldPlanner"/>, state driven: the guard's own pick-ups end in its world when a host state shows them).
    /// The PC and operator states feed the guard's hacker feed (<see cref="HackerFeed"/>, drawn by <see cref="HackerFeedView"/>).
    /// </summary>
    internal sealed class GuardGuest
    {
        const double PendingSeconds = 6.0;

        readonly RequestTracker tracker = new RequestTracker();
        readonly HackerFeed feed = new HackerFeed();
        readonly GuardWorldView view = new GuardWorldView();
        readonly List<GuardAction> actions = new List<GuardAction>();
        readonly Dictionary<uint, ShippedProductObject> boxes = new Dictionary<uint, ShippedProductObject>();
        /// <summary>Deliveries whose box could not be made here: counted as shown, so they are not tried every frame.</summary>
        readonly HashSet<uint> brokenBoxes = new HashSet<uint>();
        /// <summary>When each box was first seen on the ground here (or last put at the host's spot).</summary>
        readonly Dictionary<uint, double> landedSince = new Dictionary<uint, double>();
        /// <summary>Boxes picked up on the host while this world's drone still carried them: back to the pool once dropped.</summary>
        readonly List<ShippedProductObject> removing = new List<ShippedProductObject>();
        readonly Dictionary<ushort, string> requestDoors = new Dictionary<ushort, string>();
        readonly HostToasts toasts;
        GuardWorldState target;
        bool targetFull;
        bool applyFull;
        double pendingAt = -100;
        bool wasLive;
        string lastNotice;
        float lastNoticeAt = -100f;
        readonly Dictionary<string, int> errors = new Dictionary<string, int>();

        public HackerFeed Feed { get { return feed; } }
        public GuardWorldState Target { get { return target; } }
        public GuardWorldView View { get { return view; } }
        public RequestTracker Tracker { get { return tracker; } }
        public int Sent { get; private set; }
        public int ResultsOk { get; private set; }
        public int ResultsRefused { get; private set; }
        public RequestResultMsg LastResult { get; private set; }
        public RemoteAction LastResultAction { get; private set; }
        public double LastResultSeconds { get; private set; }
        public int StatesReceived { get; private set; }
        public int ActionsDone { get; private set; }
        public int ActionErrors { get; private set; }
        /// <summary>Boxes put at the host's spot because this world's box lay elsewhere (decisions R104).</summary>
        public int Settled { get; private set; }
        public string LastNotice { get { return lastNotice; } }
        public int Notices { get; private set; }
        public IEnumerable<string> RecentActions { get { return recent; } }
        readonly Queue<string> recent = new Queue<string>();

        /// <summary>This process is the guard in a live mode A world.</summary>
        public bool Engaged { get; private set; }

        public GuardGuest(HostToasts toasts) { this.toasts = toasts; }

        public void Reset()
        {
            tracker.Clear();
            requestDoors.Clear();
            feed.Reset();
            target = null;
            ClearWorld();
        }

        void ClearWorld()
        {
            boxes.Clear();
            brokenBoxes.Clear();
            landedSince.Clear();
            removing.Clear();
            view.Packages.Clear();
            view.Landed.Clear();
            view.PickedByGuard.Clear();
            view.Sensors.Clear();
            view.SensorPos.Clear();
            view.GuestCarries = -1;
            view.PendingTake = -1;
            view.MarkerShown = false;
            view.GuestHasMarker = false;
            view.PendingMarkerTake = false;
            view.PendingMarkerUnit = 0;
            applyFull = true;
        }

        public void Handle(MpSession s, IMessage msg)
        {
            if (s.Mode != ModeId.Guard) return;
            switch (msg.Type)
            {
                case MsgType.GuardWorld:
                    var g = (GuardWorldMsg)msg;
                    target = g.State;
                    if (g.Full) targetFull = true;
                    StatesReceived++;
                    feed.OnWorld(g.State);
                    if (g.Full) MpLog.Info("guard world received: " + g.State.Summary());
                    break;
                case MsgType.PcState:
                    feed.OnPc(((PcStateMsg)msg).State);
                    break;
                case MsgType.OperatorState:
                    feed.OnOperator(((OperatorStateMsg)msg).State);
                    break;
                case MsgType.RequestResult:
                    OnResult((RequestResultMsg)msg);
                    break;
            }
        }

        public void Update(MpSession s, GuestMirror mirror)
        {
            bool live = s.Role == Role.Guest && s.Mode == ModeId.Guard && mirror.MirrorWorld && GameBridge.Phase == GamePhase.Live;
            Engaged = live;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    ClearWorld();
                    target = null;
                }
                if (s.Role != Role.Guest) tracker.Clear();
                return;
            }
            wasLive = true;
            foreach (RequestMsg r in tracker.Expire(MpSession.Now))
            {
                requestDoors.Remove(r.Id);
                Notice(Capital(RequestValidator.ActionText(r.Action)) + ": " + RequestValidator.Describe(RequestReason.NoAnswer));
            }
            if (MpSession.Now - pendingAt > PendingSeconds)
            {
                view.PendingTake = -1;
                view.PendingMarkerTake = false;
                view.PendingMarkerUnit = 0;
            }
            for (int i = removing.Count - 1; i >= 0; i--)
                if (GuardObjects.FinishRemoval(removing[i])) removing.RemoveAt(i);
            if (target == null) return;
            if (targetFull)
            {
                targetFull = false;
                applyFull = true;
            }
            ReadView();
            GuardWorldPlanner.Plan(target, view, applyFull, actions);
            applyFull = false;
            if (actions.Count == 0) return;
            Replay.Begin();
            try
            {
                foreach (GuardAction a in actions) Perform(a);
            }
            finally
            {
                Replay.End();
            }
        }

        // ------------------------------------------------------------------ requests (from the patches)

        public bool Request(RemoteAction a, int arg)
        {
            return Send(a, arg, null, new Vec3(), new Vec3(), 0);
        }

        public void RequestDoor(DoorTrigger d, RemoteAction a)
        {
            string id = DoorId(d);
            if (id == null)
            {
                Notice("This door is not shared with the host");
                return;
            }
            Send(a, 0, id, new Vec3(), new Vec3(), 0);
        }

        public void RequestBox(ShippedProductObject box)
        {
            foreach (KeyValuePair<uint, ShippedProductObject> kv in boxes)
                if (kv.Value == box)
                {
                    Send(RemoteAction.PickUpPackage, (int)kv.Key, null, new Vec3(), new Vec3(), 0);
                    return;
                }
            Notice("That box is not in the hacker's world");
        }

        public void RequestSensor(MotionSensorObject m, RemoteAction a, Vector3 pos, Vector3 rot)
        {
            int slot = GuardObjects.SlotOf(m);
            if (slot < 0)
            {
                Notice("That motion sensor is not the hacker's");
                return;
            }
            Send(a, slot, null, new Vec3(pos.x, pos.y, pos.z), new Vec3(rot.x, rot.y, rot.z), (byte)StateManager.PlayerLocation);
        }

        bool Send(RemoteAction a, int arg, string door, Vec3 pos, Vec3 rot, byte location)
        {
            MpSession s = Plugin.Instance.Session;
            if (!s.IsGuestActive || s.Guest == null || !s.Guest.IsConnected)
            {
                Notice("Not connected to the host");
                return false;
            }
            if (tracker.IsOpen(a)) return false;
            RequestMsg r = tracker.Create(a, arg, null, MpSession.Now);
            r.Target = door ?? "";
            r.Pos = pos;
            r.Rot = rot;
            r.Location = location;
            if (!s.Guest.Send(r))
            {
                double unused;
                tracker.Match(new RequestResultMsg { Id = r.Id }, MpSession.Now, out unused);
                return false;
            }
            if (door != null) requestDoors[r.Id] = door;
            Sent++;
            MpLog.Info("guard request #" + r.Id + ": " + a + (door != null ? " " + door : arg != 0 ? " " + arg : ""));
            return true;
        }

        void OnResult(RequestResultMsg res)
        {
            double secs;
            RequestMsg r = tracker.Match(res, MpSession.Now, out secs);
            if (r == null) return;
            string door;
            requestDoors.TryGetValue(r.Id, out door);
            requestDoors.Remove(r.Id);
            LastResult = res;
            LastResultAction = r.Action;
            LastResultSeconds = secs;
            if (res.Accepted)
            {
                ResultsOk++;
                pendingAt = MpSession.Now;
                switch (r.Action)
                {
                    case RemoteAction.PickUpPackage: view.PickedByGuard.Add((uint)r.Light); break;
                    case RemoteAction.SensorTake: view.PendingTake = r.Light; break;
                    case RemoteAction.MarkerTake: view.PendingMarkerTake = true; break;
                    case RemoteAction.MarkerPlace: view.PendingMarkerUnit = r.Light; break;
                }
                return;
            }
            ResultsRefused++;
            if (res.Reason == RequestReason.Locked && door != null) PlayLocked(door);
            if (r.Action == RemoteAction.SensorPlace || r.Action == RemoteAction.SensorReturn) GuardObjects.StillCarried();
            Notice(Capital(RequestValidator.ActionText(r.Action)) + ": " + RequestValidator.Describe(res.Reason) + (string.IsNullOrEmpty(res.Detail) ? "" : " (" + res.Detail + ")"));
        }

        /// <summary>A locked door sounds locked in the guard's world, as the game's own click would.</summary>
        void PlayLocked(string id)
        {
            DoorTrigger d;
            if (!Plugin.Instance.GuestMirror.Objects.Doors.TryGetValue(id, out d) || d == null) return;
            if (d.AudioHub != null && d.DoorIsLockedSFX != null) d.AudioHub.PlaySound(d.DoorIsLockedSFX);
        }

        static string DoorId(DoorTrigger d)
        {
            foreach (KeyValuePair<string, DoorTrigger> kv in Plugin.Instance.GuestMirror.Objects.Doors) if (kv.Value == d) return kv.Key;
            return null;
        }

        public void Notice(string text)
        {
            float now = Time.realtimeSinceStartup;
            if (text == lastNotice && now - lastNoticeAt < 2f) return;
            lastNotice = text;
            lastNoticeAt = now;
            Notices++;
            toasts.ShowCue(text);
            MpLog.Info("guard notice: " + text);
        }

        static string Capital(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        // ------------------------------------------------------------------ the guard world in the guest's world

        void ReadView()
        {
            view.Packages.Clear();
            view.Landed.Clear();
            double now = MpSession.Now;
            var dead = new List<uint>();
            foreach (KeyValuePair<uint, ShippedProductObject> kv in boxes)
            {
                if (kv.Value == null)
                {
                    dead.Add(kv.Key);
                    continue;
                }
                view.Packages.Add(kv.Key);
                double since;
                if (GuardObjects.Phase(kv.Value) != BoxPhase.Landed) landedSince.Remove(kv.Key);
                else
                {
                    if (!landedSince.TryGetValue(kv.Key, out since)) landedSince[kv.Key] = since = now;
                    view.Landed[kv.Key] = new GuestBox { Pos = GuardObjects.PositionOf(kv.Value), For = now - since };
                }
            }
            foreach (uint id in dead)
            {
                boxes.Remove(id);
                landedSince.Remove(id);
            }
            foreach (uint id in brokenBoxes) view.Packages.Add(id);
            view.PickedByGuard.IntersectWith(view.Packages);

            view.Sensors.Clear();
            view.SensorPos.Clear();
            view.GuestCarries = -1;
            List<MotionSensorObject> owned = GuardObjects.OwnedSensors();
            MotionSensorObject carried = GuardObjects.CarriedSensor();
            if (owned != null)
                for (int i = 0; i < owned.Count; i++)
                {
                    MotionSensorObject m = owned[i];
                    SensorWhere w;
                    if (m == null) w = SensorWhere.Hacker;
                    else if (m == carried)
                    {
                        w = SensorWhere.Guard;
                        view.GuestCarries = i;
                    }
                    else if (m.Placed) w = SensorWhere.Placed;
                    else if (GuardObjects.SensorShown(m)) w = SensorWhere.Home;
                    else w = SensorWhere.Hacker;
                    view.Sensors.Add(w);
                    view.SensorPos.Add(m != null ? GuardObjects.PositionOf(m) : new Vec3());
                }
            if (view.GuestCarries >= 0 && view.PendingTake == view.GuestCarries) view.PendingTake = -1;

            view.MarkerShown = GuardObjects.MarkerShown();
            DollMakerMarkerBehaviour mk = GuardObjects.MarkerObject();
            view.MarkerPos = mk != null ? GuardObjects.PositionOf(mk) : new Vec3();
        }

        void Perform(GuardAction a)
        {
            try
            {
                Do(a);
                ActionsDone++;
                recent.Enqueue(a.ToString());
                while (recent.Count > 8) recent.Dequeue();
            }
            catch (Exception e)
            {
                ActionErrors++;
                string k = a.Kind.ToString();
                int n;
                errors.TryGetValue(k, out n);
                errors[k] = n + 1;
                if (n < 3) MpLog.Error("guard world step " + a + " failed: " + (e.InnerException ?? e));
                // a box that could not be made is remembered as there, or it would be tried every frame
                if (a.Kind == GuardActionKind.ShipPackage || a.Kind == GuardActionKind.PlacePackage) brokenBoxes.Add(a.Package);
            }
        }

        void Do(GuardAction a)
        {
            List<MotionSensorObject> owned = GuardObjects.OwnedSensors();
            switch (a.Kind)
            {
                case GuardActionKind.ShipPackage:
                case GuardActionKind.PlacePackage:
                {
                    ShippedProductObject box = a.Kind == GuardActionKind.ShipPackage ? GuardObjects.Ship(a.Product) : GuardObjects.PlaceDirect(a.Product, a.HasPos, a.Pos);
                    if (box == null) throw new InvalidOperationException("the products manager made no box");
                    boxes[a.Package] = box;
                    break;
                }
                case GuardActionKind.RemovePackage:
                {
                    ShippedProductObject box;
                    boxes.TryGetValue(a.Package, out box);
                    boxes.Remove(a.Package);
                    brokenBoxes.Remove(a.Package);
                    landedSince.Remove(a.Package);
                    view.PickedByGuard.Remove(a.Package);
                    if (!GuardObjects.RemoveBox(box, a.ByGuest)) removing.Add(box);
                    break;
                }
                case GuardActionKind.SettlePackage:
                {
                    ShippedProductObject box;
                    if (!boxes.TryGetValue(a.Package, out box) || box == null) break;
                    GuardObjects.SettleBox(box, a.Pos);
                    landedSince[a.Package] = MpSession.Now;
                    Settled++;
                    MpLog.Info("guard world: box #" + a.Package + " put where the host's lies (" + a.Pos + ")");
                    break;
                }
                case GuardActionKind.SpawnSensor:
                    GuardObjects.SpawnSensor();
                    break;
                case GuardActionKind.SensorHome:
                    if (a.ByGuest) GuardObjects.Sensors.ReturnMotionSensor(); // the game's return: the guard's placement mode ends
                    else GuardObjects.SendHome(owned[a.Slot]);
                    break;
                case GuardActionKind.SensorPlace:
                    if (a.ByGuest) owned[a.Slot].PlaceMe(U(a.Pos), U(a.Rot)); // the game's placement: its sound, the guard roams again
                    else GuardObjects.SetPlaced(owned[a.Slot], a.Pos, a.Rot, a.Location);
                    break;
                case GuardActionKind.SensorHide:
                    if (a.Drop) GuardObjects.DropCarried();
                    GuardObjects.HideSensor(owned[a.Slot]);
                    break;
                case GuardActionKind.SensorTakeLocal:
                    view.PendingTake = -1;
                    GuardObjects.SensorTake.Invoke(owned[a.Slot], null); // the game's pick-up: placement mode in the guard's world
                    break;
                case GuardActionKind.MarkerShow:
                    if (a.Drop) DropMarker();
                    GuardObjects.ShowMarker(a.Pos, a.Rot);
                    break;
                case GuardActionKind.MarkerHide:
                    if (a.Drop) DropMarker();
                    GuardObjects.HideMarker();
                    break;
                case GuardActionKind.MarkerTakeLocal:
                    view.PendingMarkerTake = false;
                    GuardObjects.MarkerTake.Invoke(GuardObjects.MarkerObject(), null); // the game's pick-up: sound, icon, the doors take it
                    GuardObjects.SetTriggers(true, target.OpenUnits);
                    view.GuestHasMarker = true;
                    break;
                case GuardActionKind.MarkerPlaceLocal:
                {
                    view.PendingMarkerUnit = 0;
                    DollMakerMarkerTrigger t = GuardObjects.TriggerOf(a.Unit);
                    view.GuestHasMarker = false;
                    if (t != null) GuardObjects.TriggerPlace.Invoke(t, null); // the game's placement at that door
                    else
                    {
                        UIInventoryManager.HideDollMakerMarker();
                        GuardObjects.SetTriggers(false, null);
                        GuardObjects.ShowMarker(a.Pos, a.Rot);
                    }
                    break;
                }
            }
        }

        void DropMarker()
        {
            view.GuestHasMarker = false;
            UIInventoryManager.HideDollMakerMarker();
            GuardObjects.SetTriggers(false, null);
        }

        static Vector3 U(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        /// <summary>For the smoke: the guest's box of a delivery id (null = none).</summary>
        public ShippedProductObject BoxOf(uint id)
        {
            ShippedProductObject b;
            return boxes.TryGetValue(id, out b) ? b : null;
        }

        public Dictionary<string, int> ErrorsByStep { get { return errors; } }
    }
}
