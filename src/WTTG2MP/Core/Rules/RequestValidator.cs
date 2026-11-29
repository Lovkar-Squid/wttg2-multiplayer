using System;
using System.Collections.Generic;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Rules
{
    /// <summary>
    /// The operator's remote actions (owner answers: lights per room, main-door lock, ping, breaker, knock) and, from protocol
    /// 1.7, the guard's shared interactions in mode A (plan M5; the guard also uses ToggleLight and BreakerOn).
    /// </summary>
    public enum RemoteAction : byte
    {
        None = 0,
        ToggleLight = 1,
        LockMainDoor = 2,
        UnlockMainDoor = 3,
        CloseMainDoor = 4,
        PingHacker = 5,
        BreakerOff = 6,
        BreakerOn = 7,
        FakeKnock = 8,
        /// <summary>Guard: a left click on a closed door (opens it; a locked door answers Locked).</summary>
        DoorUse = 9,
        /// <summary>Guard: a right click on a lockable door (locks or unlocks it).</summary>
        DoorLock = 10,
        /// <summary>Guard: picks up a delivered box (Light = its delivery id); it goes into the hacker's inventory.</summary>
        PickUpPackage = 11,
        /// <summary>Guard: picks up a motion sensor (Light = slot).</summary>
        SensorTake = 12,
        /// <summary>Guard: places the sensor it carries (Light = slot, Pos/Rot/Location).</summary>
        SensorPlace = 13,
        /// <summary>Guard: puts the sensor it carries back on its shelf spot (Light = slot).</summary>
        SensorReturn = 14,
        /// <summary>Guard: picks up the doll maker's marker.</summary>
        MarkerTake = 15,
        /// <summary>Guard: places the marker at a tenant's door (Light = unit number).</summary>
        MarkerPlace = 16,
    }

    /// <summary>Why the host refused a request (wire values; Ok = applied).</summary>
    public enum RequestReason : byte
    {
        Ok = 0,
        UnknownAction = 1,
        Disabled = 2,
        NotLive = 3,
        GameLocked = 4,
        Cooldown = 5,
        UnknownTarget = 6,
        Busy = 7,
        AlreadyDone = 8,
        DoorOpen = 9,
        NoLock = 10,
        NoPower = 11,
        EnemyActive = 12,
        BeingHacked = 13,
        Failed = 14,
        NotOperator = 15,
        NoAnswer = 16,
        /// <summary>The door is locked (the guard hears the locked door).</summary>
        Locked = 17,
        /// <summary>Someone else has it (the hacker carries the sensor, the marker is not lying anywhere).</summary>
        Taken = 18,
        /// <summary>Too far from where the guard stands (a sensor placed out of reach).</summary>
        TooFar = 19,
        /// <summary>The session is not in mode A.</summary>
        NotGuard = 20,
        /// <summary>M6: the hitman has a jump armed on that door for the hacker; the guard's click would spring it on the hacker.</summary>
        HeldShut = 21,
        /// <summary>M6: the guard is down (dead, on the console) or respawning.</summary>
        GuardDown = 22,
    }

    /// <summary>What the host knows besides its world when a request arrives.</summary>
    public struct RequestContext
    {
        /// <summary>The host's world is live (TheGameIsLive).</summary>
        public bool Live;
        /// <summary>The session runs the operator mode.</summary>
        public bool OperatorMode;
        /// <summary>The host allows remote actions (F8 menu).</summary>
        public bool RemoteActionsEnabled;
        /// <summary>StateManager.BeingHacked on the host.</summary>
        public bool BeingHacked;
        /// <summary>The session runs mode A (the guard's requests).</summary>
        public bool GuardMode;
        /// <summary>The guard's head as the host shows it (mode A; a placed sensor must be within reach).</summary>
        public bool HasGuardHead;
        public Interp.Vec3 GuardHead;
        /// <summary>How many PLAYER_LOCATION values the game defines (mode A; a placed sensor's location must be one of them).</summary>
        public int LocationCount;
    }

    public struct RequestVerdict
    {
        public RequestReason Reason;
        public string Detail;

        public bool Accepted { get { return Reason == RequestReason.Ok; } }

        public static RequestVerdict Ok() { return new RequestVerdict(); }

        public static RequestVerdict No(RequestReason r, string detail)
        {
            return new RequestVerdict { Reason = r, Detail = detail };
        }
    }

    /// <summary>
    /// Host side: decides whether an operator request may be applied now, against the host's own world as read this
    /// frame (doors, light switches, power, enemy mutex) and a cooldown per action. The game rules behind the checks:
    /// a door is (un)locked only while closed and idle (DoorTrigger.rightClickAction), a light switch has a 0.75 s
    /// cooldown and is locked in a blackout, random blackouts never happen while an enemy holds the power lock-out or
    /// while the hacker is being hacked (PowerBehaviour), and nothing may change once the enemy mutex is LOCKED (the
    /// night's end).
    /// </summary>
    public sealed class RequestValidator
    {
        public const string MainDoor = "MainDoor";

        readonly Dictionary<RemoteAction, double> cooldowns = new Dictionary<RemoteAction, double>();
        readonly Dictionary<RemoteAction, double> lastApplied = new Dictionary<RemoteAction, double>();

        public RequestValidator()
        {
            cooldowns[RemoteAction.ToggleLight] = 1.5;
            cooldowns[RemoteAction.LockMainDoor] = 2.0;
            cooldowns[RemoteAction.UnlockMainDoor] = 2.0;
            cooldowns[RemoteAction.CloseMainDoor] = 2.0;
            cooldowns[RemoteAction.PingHacker] = 5.0;
            cooldowns[RemoteAction.BreakerOff] = 60.0;
            cooldowns[RemoteAction.BreakerOn] = 5.0;
            cooldowns[RemoteAction.FakeKnock] = 20.0;
        }

        public double CooldownOf(RemoteAction a)
        {
            double c;
            return cooldowns.TryGetValue(a, out c) ? c : 0;
        }

        public void SetCooldown(RemoteAction a, double seconds) { cooldowns[a] = seconds; }

        /// <summary>Seconds until <paramref name="a"/> may be used again (0 = ready).</summary>
        public double CooldownLeft(RemoteAction a, double now)
        {
            double t;
            if (!lastApplied.TryGetValue(a, out t)) return 0;
            return Math.Max(0, CooldownOf(a) - (now - t));
        }

        /// <summary>Starts the action's cooldown; call after the action was applied.</summary>
        public void Commit(RemoteAction a, double now) { lastApplied[a] = now; }

        public void Reset() { lastApplied.Clear(); }

        /// <summary>How far from the guard's head a sensor may be placed (the game's placement ray is 1 m long from the eyes).</summary>
        public const float SensorReach = 2.5f;

        public static bool Known(RemoteAction a)
        {
            return a >= RemoteAction.ToggleLight && a <= RemoteAction.MarkerPlace;
        }

        /// <summary>An action only the guard sends (protocol 1.7, the request carries the appended fields).</summary>
        public static bool IsGuardAction(RemoteAction a)
        {
            return a >= RemoteAction.DoorUse && a <= RemoteAction.MarkerPlace;
        }

        /// <summary>What the guard may ask for in mode A: the shared interactions plus the light switches and the breaker.</summary>
        public static bool GuardMay(RemoteAction a)
        {
            return IsGuardAction(a) || a == RemoteAction.ToggleLight || a == RemoteAction.BreakerOn;
        }

        public RequestVerdict Validate(RequestMsg r, MirrorObservation world, RequestContext ctx, double now)
        {
            return Validate(r, world, ctx, now, null);
        }

        /// <summary>
        /// The operator's actions (mode E) or the guard's (mode A, <paramref name="guard"/> = the host's guard world as read this
        /// frame). The guard stands in the world, so the guard's actions have no cooldowns: the game's own busy states decide.
        /// </summary>
        public RequestVerdict Validate(RequestMsg r, MirrorObservation world, RequestContext ctx, double now, GuardWorldState guard)
        {
            if (r == null || !Known(r.Action)) return RequestVerdict.No(RequestReason.UnknownAction, null);
            if (ctx.GuardMode) return ValidateGuard(r, world, ctx, guard);
            if (IsGuardAction(r.Action)) return RequestVerdict.No(RequestReason.NotGuard, null);
            if (!ctx.OperatorMode) return RequestVerdict.No(RequestReason.NotOperator, null);
            if (!ctx.RemoteActionsEnabled) return RequestVerdict.No(RequestReason.Disabled, null);
            if (!ctx.Live || world == null) return RequestVerdict.No(RequestReason.NotLive, null);
            WorldState w = world.Actual;
            if (w.EnemyState == ThreatBoard.EnemyLocked) return RequestVerdict.No(RequestReason.GameLocked, null);
            double left = CooldownLeft(r.Action, now);
            if (left > 0) return RequestVerdict.No(RequestReason.Cooldown, ((int)Math.Ceiling(left)) + " s");

            switch (r.Action)
            {
                case RemoteAction.ToggleLight:
                {
                    bool on;
                    if (!w.Lights.TryGetValue(r.Light, out on)) return RequestVerdict.No(RequestReason.UnknownTarget, "light switch " + r.Light);
                    if (!w.PowerOn) return RequestVerdict.No(RequestReason.NoPower, null);
                    if (world.BusyLights.Contains(r.Light)) return RequestVerdict.No(RequestReason.Busy, null);
                    return RequestVerdict.Ok();
                }
                case RemoteAction.LockMainDoor:
                case RemoteAction.UnlockMainDoor:
                {
                    DoorState d;
                    if (!w.Doors.TryGetValue(MainDoor, out d)) return RequestVerdict.No(RequestReason.UnknownTarget, MainDoor);
                    if (!world.LockableDoors.Contains(MainDoor)) return RequestVerdict.No(RequestReason.NoLock, null);
                    bool wantLocked = r.Action == RemoteAction.LockMainDoor;
                    if (d.Locked == wantLocked) return RequestVerdict.No(RequestReason.AlreadyDone, wantLocked ? "already locked" : "already unlocked");
                    if (d.Open) return RequestVerdict.No(RequestReason.DoorOpen, null);
                    if (world.BusyDoors.Contains(MainDoor)) return RequestVerdict.No(RequestReason.Busy, null);
                    return RequestVerdict.Ok();
                }
                case RemoteAction.CloseMainDoor:
                {
                    DoorState d;
                    if (!w.Doors.TryGetValue(MainDoor, out d)) return RequestVerdict.No(RequestReason.UnknownTarget, MainDoor);
                    if (!d.Open) return RequestVerdict.No(RequestReason.AlreadyDone, "already closed");
                    if (world.BusyDoors.Contains(MainDoor)) return RequestVerdict.No(RequestReason.Busy, null);
                    return RequestVerdict.Ok();
                }
                case RemoteAction.BreakerOff:
                    if (!w.PowerOn) return RequestVerdict.No(RequestReason.AlreadyDone, "the power is already off");
                    if (w.PowerLockedOut || w.EnemyState != ThreatBoard.EnemyIdle) return RequestVerdict.No(RequestReason.EnemyActive, null);
                    if (ctx.BeingHacked) return RequestVerdict.No(RequestReason.BeingHacked, null);
                    return RequestVerdict.Ok();
                case RemoteAction.BreakerOn:
                    if (w.PowerOn) return RequestVerdict.No(RequestReason.AlreadyDone, "the power is on");
                    return RequestVerdict.Ok();
                case RemoteAction.PingHacker:
                case RemoteAction.FakeKnock:
                    return RequestVerdict.Ok();
            }
            return RequestVerdict.No(RequestReason.UnknownAction, null);
        }

        RequestVerdict ValidateGuard(RequestMsg r, MirrorObservation world, RequestContext ctx, GuardWorldState guard)
        {
            if (!GuardMay(r.Action)) return RequestVerdict.No(RequestReason.UnknownAction, "the guard has no " + r.Action);
            if (!ctx.Live || world == null || guard == null) return RequestVerdict.No(RequestReason.NotLive, null);
            WorldState w = world.Actual;
            if (w.EnemyState == ThreatBoard.EnemyLocked) return RequestVerdict.No(RequestReason.GameLocked, null);
            switch (r.Action)
            {
                case RemoteAction.ToggleLight:
                {
                    bool on;
                    if (!w.Lights.TryGetValue(r.Light, out on)) return RequestVerdict.No(RequestReason.UnknownTarget, "light switch " + r.Light);
                    if (!w.PowerOn) return RequestVerdict.No(RequestReason.NoPower, null);
                    if (world.BusyLights.Contains(r.Light)) return RequestVerdict.No(RequestReason.Busy, null);
                    return RequestVerdict.Ok();
                }
                case RemoteAction.BreakerOn:
                    if (w.PowerOn) return RequestVerdict.No(RequestReason.AlreadyDone, "the power is on");
                    return RequestVerdict.Ok();
                case RemoteAction.DoorUse:
                {
                    DoorState d;
                    if (string.IsNullOrEmpty(r.Target) || !w.Doors.TryGetValue(r.Target, out d)) return RequestVerdict.No(RequestReason.UnknownTarget, r.Target);
                    if (d.Open) return RequestVerdict.No(RequestReason.AlreadyDone, "already open");
                    if (world.BusyDoors.Contains(r.Target)) return RequestVerdict.No(RequestReason.Busy, null);
                    if (d.Locked) return RequestVerdict.No(RequestReason.Locked, null);
                    return RequestVerdict.Ok();
                }
                case RemoteAction.DoorLock:
                {
                    DoorState d;
                    if (string.IsNullOrEmpty(r.Target) || !w.Doors.TryGetValue(r.Target, out d)) return RequestVerdict.No(RequestReason.UnknownTarget, r.Target);
                    if (!world.LockableDoors.Contains(r.Target)) return RequestVerdict.No(RequestReason.NoLock, null);
                    if (d.Open) return RequestVerdict.No(RequestReason.DoorOpen, null);
                    if (world.BusyDoors.Contains(r.Target)) return RequestVerdict.No(RequestReason.Busy, null);
                    return RequestVerdict.Ok();
                }
                case RemoteAction.PickUpPackage:
                {
                    PackageInfo p;
                    if (!guard.TryPackage((uint)r.Light, out p)) return RequestVerdict.No(RequestReason.UnknownTarget, "box " + r.Light);
                    if (!p.Landed) return RequestVerdict.No(RequestReason.Busy, "still on the drone");
                    return RequestVerdict.Ok();
                }
                case RemoteAction.SensorTake:
                {
                    GuardSensor s;
                    if (!guard.TrySensor(r.Light, out s)) return RequestVerdict.No(RequestReason.UnknownTarget, "sensor " + r.Light);
                    if (s.Where == SensorWhere.Hacker || s.Where == SensorWhere.Guard) return RequestVerdict.No(RequestReason.Taken, null);
                    if (guard.GuardSensorSlot() >= 0) return RequestVerdict.No(RequestReason.Busy, "you already carry one");
                    return RequestVerdict.Ok();
                }
                case RemoteAction.SensorPlace:
                case RemoteAction.SensorReturn:
                {
                    GuardSensor s;
                    if (!guard.TrySensor(r.Light, out s)) return RequestVerdict.No(RequestReason.UnknownTarget, "sensor " + r.Light);
                    if (s.Where != SensorWhere.Guard) return RequestVerdict.No(RequestReason.Taken, "you do not carry it");
                    if (r.Action == RemoteAction.SensorReturn) return RequestVerdict.Ok();
                    // the placement goes into the host's save: nothing but a sane spot near the guard the host sees
                    if (!Sane(r.Pos) || !Sane(r.Rot)) return RequestVerdict.No(RequestReason.Failed, "not a valid spot");
                    if (r.Location >= ctx.LocationCount) return RequestVerdict.No(RequestReason.UnknownTarget, "location " + r.Location);
                    if (!ctx.HasGuardHead) return RequestVerdict.No(RequestReason.Busy, "the host does not see you yet");
                    float dist = Interp.Vec3.Distance(ctx.GuardHead, r.Pos);
                    if (dist > SensorReach)
                        return RequestVerdict.No(RequestReason.TooFar, dist.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m");
                    return RequestVerdict.Ok();
                }
                case RemoteAction.MarkerTake:
                    if (guard.Marker != MarkerWhere.Placed) return RequestVerdict.No(guard.Marker == MarkerWhere.None ? RequestReason.UnknownTarget : RequestReason.Taken, null);
                    return RequestVerdict.Ok();
                case RemoteAction.MarkerPlace:
                    if (guard.Marker != MarkerWhere.Guard) return RequestVerdict.No(RequestReason.Taken, "you do not carry the marker");
                    if (!guard.OpenUnits.Contains(r.Light)) return RequestVerdict.No(RequestReason.UnknownTarget, "unit " + r.Light);
                    return RequestVerdict.Ok();
            }
            return RequestVerdict.No(RequestReason.UnknownAction, null);
        }

        /// <summary>Every component is a number within the building's range (the anchor file's bound).</summary>
        static bool Sane(Interp.Vec3 v)
        {
            return Sane(v.X) && Sane(v.Y) && Sane(v.Z);
        }

        static bool Sane(float f)
        {
            return !float.IsNaN(f) && !float.IsInfinity(f) && Math.Abs(f) <= 100000f;
        }

        public static string ActionText(RemoteAction a)
        {
            switch (a)
            {
                case RemoteAction.ToggleLight: return "switch the lights";
                case RemoteAction.LockMainDoor: return "lock the main door";
                case RemoteAction.UnlockMainDoor: return "unlock the main door";
                case RemoteAction.CloseMainDoor: return "close the main door";
                case RemoteAction.PingHacker: return "ping the hacker";
                case RemoteAction.BreakerOff: return "cut the power";
                case RemoteAction.BreakerOn: return "flip the breaker on";
                case RemoteAction.FakeKnock: return "knock on the main door";
                case RemoteAction.DoorUse: return "open the door";
                case RemoteAction.DoorLock: return "lock or unlock the door";
                case RemoteAction.PickUpPackage: return "pick up the box";
                case RemoteAction.SensorTake: return "pick up the motion sensor";
                case RemoteAction.SensorPlace: return "place the motion sensor";
                case RemoteAction.SensorReturn: return "put the motion sensor back";
                case RemoteAction.MarkerTake: return "pick up the marker";
                case RemoteAction.MarkerPlace: return "place the marker";
                default: return "unknown action";
            }
        }

        public static string Describe(RequestReason r)
        {
            switch (r)
            {
                case RequestReason.Ok: return "done";
                case RequestReason.UnknownAction: return "unknown action";
                case RequestReason.Disabled: return "the host turned remote actions off";
                case RequestReason.NotLive: return "the host is not in a game";
                case RequestReason.GameLocked: return "the night is over";
                case RequestReason.Cooldown: return "cooling down";
                case RequestReason.UnknownTarget: return "not found in the host's world";
                case RequestReason.Busy: return "busy, try again in a moment";
                case RequestReason.AlreadyDone: return "nothing to do";
                case RequestReason.DoorOpen: return "the door is open";
                case RequestReason.NoLock: return "that door has no lock";
                case RequestReason.NoPower: return "the power is out";
                case RequestReason.EnemyActive: return "not while something is out there";
                case RequestReason.BeingHacked: return "not while the hacker is being hacked";
                case RequestReason.Failed: return "the host could not do it";
                case RequestReason.NotOperator: return "the session is not in operator mode";
                case RequestReason.NoAnswer: return "no answer from the host";
                case RequestReason.Locked: return "the door is locked";
                case RequestReason.Taken: return "someone else has it";
                case RequestReason.TooFar: return "out of reach";
                case RequestReason.NotGuard: return "the session is not in mode A";
                case RequestReason.HeldShut: return "something holds it shut from the other side";
                case RequestReason.GuardDown: return "you are down";
                default: return "refused";
            }
        }
    }

    /// <summary>
    /// Guest side: numbers the operator's requests, remembers the open ones and matches the host's results; a request
    /// without an answer after <see cref="Timeout"/> seconds (session lost) is reported as NoAnswer.
    /// </summary>
    public sealed class RequestTracker
    {
        public double Timeout = 10.0;

        readonly Dictionary<ushort, KeyValuePair<RequestMsg, double>> open = new Dictionary<ushort, KeyValuePair<RequestMsg, double>>();
        readonly List<ushort> scratch = new List<ushort>();
        ushort nextId = 1;

        public int OpenCount { get { return open.Count; } }

        /// <summary>A request of this kind is waiting for its answer (the console greys its button out).</summary>
        public bool IsOpen(RemoteAction a)
        {
            foreach (KeyValuePair<RequestMsg, double> kv in open.Values) if (kv.Key.Action == a) return true;
            return false;
        }

        public RequestMsg Create(RemoteAction a, int light, string text, double now)
        {
            ushort id = nextId++;
            if (nextId == 0) nextId = 1;
            var r = new RequestMsg { Id = id, Action = a, Light = light, Text = text ?? "" };
            open[id] = new KeyValuePair<RequestMsg, double>(r, now);
            return r;
        }

        /// <summary>The request a result answers (null for an unknown or late result), with its round trip in seconds.</summary>
        public RequestMsg Match(RequestResultMsg res, double now, out double seconds)
        {
            seconds = 0;
            KeyValuePair<RequestMsg, double> kv;
            if (res == null || !open.TryGetValue(res.Id, out kv)) return null;
            open.Remove(res.Id);
            seconds = now - kv.Value;
            return kv.Key;
        }

        /// <summary>Removes and returns the requests that waited longer than <see cref="Timeout"/>.</summary>
        public List<RequestMsg> Expire(double now)
        {
            var gone = new List<RequestMsg>();
            if (open.Count == 0) return gone;
            scratch.Clear();
            foreach (KeyValuePair<ushort, KeyValuePair<RequestMsg, double>> kv in open)
                if (now - kv.Value.Value > Timeout) scratch.Add(kv.Key);
            foreach (ushort id in scratch)
            {
                gone.Add(open[id].Key);
                open.Remove(id);
            }
            return gone;
        }

        public void Clear() { open.Clear(); }
    }
}
