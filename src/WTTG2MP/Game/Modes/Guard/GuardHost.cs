using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Guard
{
    /// <summary>
    /// Host side of mode A (plan M5): answers the guard's requests (validated against the host's own world as read this frame,
    /// applied through the game's own methods; the M2 mirror and the guard world carry the result back), reads the delivered
    /// boxes, the motion sensors and the doll maker's marker every frame and sends them as the guard world. What the guard
    /// carries (a sensor, the marker) is kept here; it goes back to its place when the guard leaves. The hacker's feed for the
    /// guard is the operator console's PC and operator states (<see cref="Operator.OperatorHost"/> sends them in mode A too).
    /// </summary>
    internal sealed class GuardHost
    {
        /// <summary>PLAYER_LOCATION's values run 0..n-1 (no explicit values in the game's enum).</summary>
        static readonly int LocationCount = Enum.GetValues(typeof(PLAYER_LOCATION)).Length;

        readonly RequestValidator validator = new RequestValidator();
        readonly GuardWorldSender sender = new GuardWorldSender();
        readonly GuardWorldState state = new GuardWorldState();
        readonly Queue<RequestMsg> inbox = new Queue<RequestMsg>();
        readonly Dictionary<ShippedProductObject, uint> boxIds = new Dictionary<ShippedProductObject, uint>();
        readonly List<ShippedProductObject> scratch = new List<ShippedProductObject>();
        readonly HostToasts toasts;
        readonly GhostManager ghosts;
        uint nextBoxId = 1;
        MotionSensorObject guardSensor;
        bool guardMarker;
        bool wasLive;
        int readErrors;

        public int Applied { get; private set; }
        public int Rejected { get; private set; }
        public RequestReason LastReason { get; private set; }
        public RemoteAction LastAction { get; private set; }
        public GuardWorldState State { get { return state; } }
        public int StatesSent { get { return sender.Sent; } }
        public bool GuardHasMarker { get { return guardMarker; } }
        public int GuardSensorSlot { get { return GuardObjects.SlotOf(guardSensor); } }

        /// <summary>Mode A is hosted and the world is live (the door auto-close then also measures the guard).</summary>
        public static bool Active { get; private set; }

        /// <summary>
        /// Picked-up boxes kept out of the game's pool until the pick-up's one-second timer has moved them to the origin
        /// (decisions R104): a delivery that got such a box would be moved off the drone to the origin and never reach the drop.
        /// </summary>
        static readonly PoolHold<ShippedProductObject> held = new PoolHold<ShippedProductObject>();
        static readonly List<ShippedProductObject> releasing = new List<ShippedProductObject>();

        public static int BoxesHeld { get { return held.Count; } }
        public static int BoxesHeldTotal { get { return held.Held; } }

        /// <summary>ProductsManager.productWasPickedUp (postfix, host, mode A): the box the game just put back into its pool comes out again.</summary>
        public static void PickedUpPostfix(ShippedProductObject TheProduct)
        {
            if (!Active || TheProduct == null) return;
            if (GuardObjects.TakeFromPool(TheProduct)) held.Hold(TheProduct, Time.time);
        }

        /// <summary>Every frame, live or not: the held boxes whose timer has run go back into the pool (a destroyed world drops them).</summary>
        static void ReleaseHeld()
        {
            if (held.Count == 0) return;
            held.Release(Time.time, GuardObjects.AtOrigin, b => b == null, releasing);
            foreach (ShippedProductObject b in releasing) GuardObjects.BackIntoPool(b);
            releasing.Clear();
        }

        /// <summary>Mode A's co-op rules (M6): refusals before the normal rules, the hitman's ambush after a door opens.</summary>
        public CoopHost Coop;

        public GuardHost(HostToasts toasts, GhostManager ghosts)
        {
            this.toasts = toasts;
            this.ghosts = ghosts;
        }

        public void OnGuestReady() { sender.RequestFull(); }

        public void Handle(IMessage msg)
        {
            var r = msg as RequestMsg;
            if (r != null && inbox.Count < 32) inbox.Enqueue(r);
        }

        /// <summary>The guard is gone (left, or a new world joined fresh): what the guard carried goes back where the hacker can get it.</summary>
        public void OnPeerGone() { ReturnCarried("the guard left"); }

        /// <summary>
        /// What the guard carries goes back where the hacker can get it: when the guard leaves, and when the guard is down (M6,
        /// review m6 M1; the respawned world starts with empty hands, so a sensor or the marker kept "in the guard's hand" here
        /// would be lost for the rest of the run).
        /// </summary>
        public void ReturnCarried(string why)
        {
            if (!wasLive) return;
            try
            {
                if (guardSensor != null)
                {
                    GuardObjects.SendHome(guardSensor);
                    MpLog.Info("guard: the sensor the guard carried is back on its shelf spot (" + why + ")");
                }
                if (guardMarker && GuardObjects.MarkerObject() != null && !GuardObjects.MarkerShown())
                {
                    DollMakerManager dm = GuardObjects.DollMaker;
                    GuardObjects.MarkerObject().SpawnMeTo(GuardObjects.MarkerHomePos(dm), GuardObjects.MarkerHomeRot(dm));
                    GuardObjects.SetTriggers(false, null);
                    MpLog.Info("guard: the marker the guard carried is back at the main door (" + why + ")");
                }
            }
            catch (Exception e)
            {
                MpLog.Warn("guard: could not put back what the guard carried: " + e.Message);
            }
            guardSensor = null;
            guardMarker = false;
        }

        public void Update(MpSession s, HostWorldSync sync)
        {
            ReleaseHeld();
            bool live = s.Role == Role.Host && s.Host != null && s.Mode == ModeId.Guard && GameBridge.Phase == GamePhase.Live && sync.HasWorld;
            Active = live;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    sender.Reset();
                    validator.Reset();
                    boxIds.Clear();
                    guardSensor = null;
                    guardMarker = false;
                }
                while (inbox.Count > 0)
                {
                    RequestMsg r = inbox.Dequeue();
                    if (s.Host != null) s.Host.Send(new RequestResultMsg { Id = r.Id, Action = r.Action, Reason = RequestReason.NotLive });
                }
                return;
            }
            wasLive = true;
            // Requests first, then the state: the state that goes out right after a result already shows it.
            if (!Read()) return;
            while (inbox.Count > 0)
            {
                Answer(s, sync, inbox.Dequeue());
                Read();
            }
            if (s.Host.HasGuest && s.Host.GuestReady) sender.Update(state, m => s.Host.Send(m));
        }

        bool Read()
        {
            try
            {
                ReadWorld();
                return true;
            }
            catch (Exception e)
            {
                if (readErrors++ < 5) MpLog.Warn("guard: could not read the guard world: " + e.Message);
                return false;
            }
        }

        void ReadWorld()
        {
            state.Packages.Clear();
            List<ShippedProductObject> shipped = GuardObjects.ShippedNow();
            scratch.Clear();
            if (shipped != null)
                foreach (ShippedProductObject box in shipped)
                {
                    if (box == null) continue;
                    scratch.Add(box);
                    uint id;
                    if (!boxIds.TryGetValue(box, out id))
                    {
                        id = nextBoxId++;
                        boxIds[box] = id;
                        MpLog.Info("guard: delivery #" + id + " (" + HackerFeed.Product(GuardObjects.ProductOf(box)) + ") is on its way");
                    }
                    if (state.Packages.Count < GuardWorldState.MaxPackages)
                        state.Packages.Add(new PackageInfo { Id = id, Product = GuardObjects.ProductOf(box), Landed = GuardObjects.Landed(box), Pos = GuardObjects.PositionOf(box) });
                }
            if (boxIds.Count > scratch.Count)
            {
                // a box left the list (picked up): a pooled object coming back later is a new delivery with a new id
                var gone = new List<ShippedProductObject>();
                foreach (ShippedProductObject b in boxIds.Keys) if (!scratch.Contains(b)) gone.Add(b);
                foreach (ShippedProductObject b in gone) boxIds.Remove(b);
            }

            state.Sensors.Clear();
            List<MotionSensorObject> owned = GuardObjects.OwnedSensors();
            if (guardSensor != null && (owned == null || !owned.Contains(guardSensor))) guardSensor = null;
            if (owned != null)
                for (int i = 0; i < owned.Count && state.Sensors.Count < GuardWorldState.MaxSensors; i++)
                    if (owned[i] != null) state.Sensors.Add(GuardObjects.Describe(owned[i], i, guardSensor));

            if (guardMarker && GuardObjects.MarkerShown()) guardMarker = false; // the hacker placed it meanwhile
            GuardObjects.ReadMarker(state, guardMarker);
        }

        uint IdOf(ShippedProductObject box)
        {
            uint id;
            return box != null && boxIds.TryGetValue(box, out id) ? id : 0;
        }

        ShippedProductObject BoxOf(uint id)
        {
            foreach (KeyValuePair<ShippedProductObject, uint> kv in boxIds) if (kv.Value == id) return kv.Key;
            return null;
        }

        void Answer(MpSession s, HostWorldSync sync, RequestMsg r)
        {
            double now = MpSession.Now;
            Vec3 head;
            bool hasHead = ghosts.TryPeerHead(out head);
            var ctx = new RequestContext { Live = true, GuardMode = true, BeingHacked = StateManager.BeingHacked, HasGuardHead = hasHead, GuardHead = head, LocationCount = LocationCount };
            RequestReason coopNo = Coop != null ? Coop.Refuse(r) : RequestReason.Ok;
            RequestVerdict v = coopNo != RequestReason.Ok ? RequestVerdict.No(coopNo, null) : validator.Validate(r, sync.Observation, ctx, now, state);
            string what = Describe(r);
            if (v.Accepted)
            {
                try
                {
                    Apply(r, sync);
                }
                catch (Exception e)
                {
                    MpLog.Error("guard request " + r.Action + " failed: " + (e.InnerException ?? e));
                    v = RequestVerdict.No(RequestReason.Failed, null);
                }
            }
            LastAction = r.Action;
            LastReason = v.Reason;
            if (v.Accepted)
            {
                Applied++;
                MpLog.Info("guard request #" + r.Id + " applied: " + what);
                if (r.Action == RemoteAction.DoorUse && Coop != null) Coop.OnGuardOpened(r.Target);
            }
            else
            {
                Rejected++;
                MpLog.Info("guard request #" + r.Id + " refused: " + what + ": " + RequestValidator.Describe(v.Reason) + (v.Detail != null ? " (" + v.Detail + ")" : ""));
            }
            s.Host.Send(new RequestResultMsg { Id = r.Id, Action = r.Action, Reason = v.Reason, Detail = v.Detail ?? "" });
        }

        static string Describe(RequestMsg r)
        {
            switch (r.Action)
            {
                case RemoteAction.ToggleLight: return "switch the lights (" + r.Light + ")";
                case RemoteAction.DoorUse:
                case RemoteAction.DoorLock:
                    return RequestValidator.ActionText(r.Action) + " " + r.Target;
                case RemoteAction.PickUpPackage: return "pick up box #" + r.Light;
                case RemoteAction.SensorTake:
                case RemoteAction.SensorReturn:
                    return RequestValidator.ActionText(r.Action) + " (slot " + r.Light + ")";
                case RemoteAction.SensorPlace: return "place motion sensor " + r.Light + " at " + r.Pos;
                case RemoteAction.MarkerPlace: return "place the marker at unit " + r.Light;
                default: return RequestValidator.ActionText(r.Action);
            }
        }

        void Apply(RequestMsg r, HostWorldSync sync)
        {
            switch (r.Action)
            {
                case RemoteAction.ToggleLight:
                    WorldObjects.ToggleLight(sync.Objects.Lights[r.Light]);
                    break;
                case RemoteAction.BreakerOn:
                    EnvironmentManager.PowerBehaviour.SwitchPowerOn();
                    break;
                case RemoteAction.DoorUse:
                    // what the guard's click does in single player (DoorTrigger.leftClickAction on a closed, unlocked door); a door
                    // that checks its path pushes the host's own player aside if the host stands in it
                    sync.Objects.Doors[r.Target].ForceOpenDoor();
                    break;
                case RemoteAction.DoorLock:
                    WorldObjects.ToggleLock(sync.Objects.Doors[r.Target]);
                    break;
                case RemoteAction.PickUpPackage:
                {
                    ShippedProductObject box = BoxOf((uint)r.Light);
                    if (box == null) throw new InvalidOperationException("no box #" + r.Light);
                    GuardObjects.BoxPickUp.Invoke(box, null); // the game's pick-up: the product goes into the hacker's inventory
                    toasts.ShowCue((Plugin.Instance.Session.PeerName ?? "The guard") + " picked up the " + HackerFeed.Product(GuardObjects.ProductOf(box)));
                    break;
                }
                case RemoteAction.SensorTake:
                {
                    MotionSensorObject m = GuardObjects.OwnedSensors()[r.Light];
                    GuardObjects.HostTake(m);
                    guardSensor = m;
                    break;
                }
                case RemoteAction.SensorPlace:
                    GuardObjects.HostPlace(guardSensor, r.Pos, r.Rot, r.Location);
                    guardSensor = null;
                    break;
                case RemoteAction.SensorReturn:
                    GuardObjects.SendHome(guardSensor);
                    guardSensor = null;
                    break;
                case RemoteAction.MarkerTake:
                    // the game's pick-up (its events arm the tenant doors and the doll maker's quest); the marker icon is the
                    // guard's, not the hacker's
                    GuardObjects.MarkerTake.Invoke(GuardObjects.MarkerObject(), null);
                    UIInventoryManager.HideDollMakerMarker();
                    guardMarker = true;
                    break;
                case RemoteAction.MarkerPlace:
                {
                    DollMakerMarkerTrigger t = GuardObjects.TriggerOf(r.Light);
                    if (t == null) throw new InvalidOperationException("no marker door for unit " + r.Light);
                    GuardObjects.TriggerPlace.Invoke(t, null); // the game's placement: DollMakerManager.MarkerWasPlaced
                    guardMarker = false;
                    toasts.ShowCue((Plugin.Instance.Session.PeerName ?? "The guard") + " placed the marker at unit " + r.Light);
                    break;
                }
                default:
                    throw new InvalidOperationException("not a guard action: " + r.Action);
            }
        }

        /// <summary>For the smoke: the id the host gave the box (0 = none).</summary>
        public uint SmokeIdOf(ShippedProductObject box) { return IdOf(box); }

        /// <summary>For the smoke: the host's box of a delivery id (null = none).</summary>
        public ShippedProductObject SmokeBoxOf(uint id) { return BoxOf(id); }
    }
}
