using System;
using System.Collections.Generic;

namespace WTTG2MP.Core.State
{
    public enum MirrorActionKind : byte
    {
        PowerOn,
        PowerOff,
        ToggleLight,
        OpenDoor,
        CloseDoor,
        ToggleLock,
        SetClock,
        SetLockedOut,
        SetEnemyState,
    }

    /// <summary>One step the guest performs on its own world through the game's methods.</summary>
    public struct MirrorAction
    {
        public MirrorActionKind Kind;
        public string DoorId;
        public int LightId;
        /// <summary>PowerOn: replay the breaker flip (sounds, handle, PowerOnEvent) instead of a silent ForcePowerOn.</summary>
        public bool Breaker;
        /// <summary>PowerOn/PowerOff that only exists so lights can be switched during a blackout: no sounds.</summary>
        public bool Quiet;

        public override string ToString()
        {
            switch (Kind)
            {
                case MirrorActionKind.ToggleLight: return "ToggleLight " + LightId;
                case MirrorActionKind.OpenDoor:
                case MirrorActionKind.CloseDoor:
                case MirrorActionKind.ToggleLock: return Kind + " " + DoorId;
                case MirrorActionKind.PowerOn: return "PowerOn" + (Breaker ? " (breaker)" : "") + (Quiet ? " (quiet)" : "");
                case MirrorActionKind.PowerOff: return "PowerOff" + (Quiet ? " (quiet)" : "");
                default: return Kind.ToString();
            }
        }
    }

    /// <summary>What the guest's world looks like right now, plus which objects cannot be acted on this frame.</summary>
    public sealed class MirrorObservation
    {
        public readonly WorldState Actual = new WorldState();
        /// <summary>Doors in an animation or disabled (DoorTrigger busy while not open: closing, (un)locking, DisableDoor).</summary>
        public readonly HashSet<string> BusyDoors = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Doors that have a lock (DoorTrigger.DoorLockable).</summary>
        public readonly HashSet<string> LockableDoors = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Light switches inside their 0.75 s cooldown.</summary>
        public readonly HashSet<int> BusyLights = new HashSet<int>();

        public void Clear()
        {
            Actual.Reset();
            BusyDoors.Clear();
            LockableDoors.Clear();
            BusyLights.Clear();
        }
    }

    /// <summary>
    /// Decides, once per frame, which game calls bring the guest's world to the host's (pending parts only) and in
    /// which order. Rules that come from the game code:
    /// - Light switches toggle InteractiveLights directly; during a blackout that would turn a light on with the power
    ///   off and corrupt the value PowerBehaviour restores later. So lights are switched with the power on: power
    ///   first when it comes back anyway, otherwise a quiet on/off cycle around the switches, and a blackout last.
    /// - A door can only be (un)locked while it is closed and idle; ForceOpenDoor ignores the lock, so a door the host
    ///   opened (it was unlocked then) is unlocked first and opened in a later frame. Closing works at any time.
    /// - Clock, power lock-out and the enemy mutex are plain values the guest never changes itself: always enforced.
    /// Satisfied keys are removed from <c>pending</c>; keys whose object the guest does not know are reported in
    /// <c>missing</c> and stay pending.
    /// </summary>
    public static class MirrorPlanner
    {
        public static void Plan(WorldState target, MirrorObservation obs, HashSet<string> pending, bool powerOnByBreaker,
            List<MirrorAction> into, List<string> missing)
        {
            if (target == null) throw new ArgumentNullException("target");
            if (obs == null) throw new ArgumentNullException("obs");
            into.Clear();
            if (missing != null) missing.Clear();
            WorldState actual = obs.Actual;

            var keys = new List<string>(pending);
            keys.Sort(StringComparer.Ordinal);
            var lights = new List<int>();
            var doors = new List<string>();
            foreach (string key in keys)
            {
                if (IsSatisfied(key, target, obs))
                {
                    pending.Remove(key);
                    continue;
                }
                int lightId;
                string doorId;
                if (MirrorKeys.TryLight(key, out lightId))
                {
                    if (!actual.Lights.ContainsKey(lightId) || !target.Lights.ContainsKey(lightId))
                    {
                        if (missing != null) missing.Add(key);
                    }
                    else if (!obs.BusyLights.Contains(lightId))
                    {
                        lights.Add(lightId);
                    }
                }
                else if (MirrorKeys.TryDoor(key, out doorId))
                {
                    if (!actual.Doors.ContainsKey(doorId) || !target.Doors.ContainsKey(doorId))
                    {
                        if (missing != null) missing.Add(key);
                    }
                    else
                    {
                        doors.Add(doorId);
                    }
                }
            }

            // Power and lights.
            bool powerPending = pending.Contains(MirrorKeys.Power);
            bool on = actual.PowerOn;
            bool temporary = false;
            if (powerPending && target.PowerOn && !on)
            {
                into.Add(new MirrorAction { Kind = MirrorActionKind.PowerOn, Breaker = powerOnByBreaker });
                on = true;
            }
            if (lights.Count > 0 && !on)
            {
                into.Add(new MirrorAction { Kind = MirrorActionKind.PowerOn, Quiet = true });
                on = true;
                temporary = true;
            }
            foreach (int id in lights) into.Add(new MirrorAction { Kind = MirrorActionKind.ToggleLight, LightId = id });
            bool wantOn = powerPending ? target.PowerOn : actual.PowerOn;
            if (on && !wantOn)
                into.Add(new MirrorAction { Kind = MirrorActionKind.PowerOff, Quiet = temporary && !powerPending });

            // Doors.
            foreach (string id in doors)
            {
                DoorState t = target.Doors[id];
                DoorState a = actual.Doors[id];
                bool busy = obs.BusyDoors.Contains(id);
                bool lockable = obs.LockableDoors.Contains(id);
                if (t.Open && !a.Open)
                {
                    if (a.Locked && !t.Locked && lockable)
                    {
                        if (!busy) into.Add(new MirrorAction { Kind = MirrorActionKind.ToggleLock, DoorId = id });
                    }
                    else if (!busy)
                    {
                        into.Add(new MirrorAction { Kind = MirrorActionKind.OpenDoor, DoorId = id });
                    }
                }
                else if (!t.Open && a.Open)
                {
                    into.Add(new MirrorAction { Kind = MirrorActionKind.CloseDoor, DoorId = id });
                }
                else if (!a.Open && t.Locked != a.Locked && lockable && !busy)
                {
                    into.Add(new MirrorAction { Kind = MirrorActionKind.ToggleLock, DoorId = id });
                }
            }

            // Plain values.
            if (target.HasClock && (!actual.HasClock || actual.Hour != target.Hour || actual.Minute != target.Minute))
                into.Add(new MirrorAction { Kind = MirrorActionKind.SetClock });
            if (actual.PowerLockedOut != target.PowerLockedOut) into.Add(new MirrorAction { Kind = MirrorActionKind.SetLockedOut });
            if (actual.EnemyState != target.EnemyState) into.Add(new MirrorAction { Kind = MirrorActionKind.SetEnemyState });
            pending.Remove(MirrorKeys.Clock);
            pending.Remove(MirrorKeys.LockedOut);
            pending.Remove(MirrorKeys.Enemy);
        }

        /// <summary>The part named by <paramref name="key"/> already matches the target.</summary>
        public static bool IsSatisfied(string key, WorldState target, MirrorObservation obs)
        {
            WorldState actual = obs.Actual;
            if (key == MirrorKeys.Power) return actual.PowerOn == target.PowerOn;
            if (key == MirrorKeys.LockedOut) return actual.PowerLockedOut == target.PowerLockedOut;
            if (key == MirrorKeys.Enemy) return actual.EnemyState == target.EnemyState;
            if (key == MirrorKeys.Clock) return !target.HasClock || (actual.HasClock && actual.Hour == target.Hour && actual.Minute == target.Minute);
            int lightId;
            if (MirrorKeys.TryLight(key, out lightId))
            {
                bool t, a;
                return target.Lights.TryGetValue(lightId, out t) && actual.Lights.TryGetValue(lightId, out a) && a == t;
            }
            string doorId;
            if (MirrorKeys.TryDoor(key, out doorId))
            {
                DoorState t, a;
                if (!target.Doors.TryGetValue(doorId, out t) || !actual.Doors.TryGetValue(doorId, out a)) return false;
                return a.Open == t.Open && (a.Locked == t.Locked || !obs.LockableDoors.Contains(doorId));
            }
            return true; // unknown key: nothing to do
        }
    }
}
