using System;
using System.Collections.Generic;
using System.Globalization;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.State
{
    /// <summary>Keys of the separately applied parts of a <see cref="WorldState"/> (the guest's pending set).</summary>
    public static class MirrorKeys
    {
        public const string Power = "power";
        public const string LockedOut = "lockedout";
        public const string Clock = "clock";
        public const string Enemy = "enemy";
        const string DoorPrefix = "door:";
        const string LightPrefix = "light:";

        public static string Door(string id) { return DoorPrefix + id; }

        public static string Light(int id) { return LightPrefix + id.ToString(CultureInfo.InvariantCulture); }

        public static bool TryDoor(string key, out string id)
        {
            id = null;
            if (key == null || !key.StartsWith(DoorPrefix, StringComparison.Ordinal)) return false;
            id = key.Substring(DoorPrefix.Length);
            return true;
        }

        public static bool TryLight(string key, out int id)
        {
            id = 0;
            if (key == null || !key.StartsWith(LightPrefix, StringComparison.Ordinal)) return false;
            return int.TryParse(key.Substring(LightPrefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out id);
        }

        /// <summary>Every key of a state (what a snapshot makes pending).</summary>
        public static void AddAll(WorldState s, ICollection<string> keys)
        {
            keys.Add(Power);
            keys.Add(LockedOut);
            keys.Add(Clock);
            keys.Add(Enemy);
            foreach (string id in s.Doors.Keys) keys.Add(Door(id));
            foreach (int id in s.Lights.Keys) keys.Add(Light(id));
        }
    }

    /// <summary>Delta messages between two world states, and applying them to a (guest-side) target state.</summary>
    public static class WorldDiff
    {
        /// <summary>
        /// Appends one message per changed part of <paramref name="cur"/> against <paramref name="prev"/>, and nothing
        /// for unchanged parts. Objects missing from <paramref name="cur"/> are not reported (nothing is ever removed
        /// from a live world). <paramref name="powerOnByBreaker"/> marks a power-on that came from the breaker box.
        /// </summary>
        public static void Diff(WorldState prev, WorldState cur, bool powerOnByBreaker, List<IMessage> into)
        {
            if (prev == null) throw new ArgumentNullException("prev");
            if (cur == null) throw new ArgumentNullException("cur");
            if (prev.PowerOn != cur.PowerOn || prev.PowerLockedOut != cur.PowerLockedOut)
                into.Add(new PowerChangedMsg { On = cur.PowerOn, LockedOut = cur.PowerLockedOut, ByBreaker = powerOnByBreaker && cur.PowerOn && !prev.PowerOn });
            foreach (KeyValuePair<int, bool> kv in cur.Lights)
            {
                bool old;
                if (!prev.Lights.TryGetValue(kv.Key, out old) || old != kv.Value)
                    into.Add(new LightChangedMsg { Id = kv.Key, On = kv.Value });
            }
            foreach (KeyValuePair<string, DoorState> kv in cur.Doors)
            {
                DoorState old;
                if (!prev.Doors.TryGetValue(kv.Key, out old) || !old.Equals(kv.Value))
                    into.Add(new DoorChangedMsg { Id = kv.Key, Open = kv.Value.Open, Locked = kv.Value.Locked });
            }
            if (cur.HasClock && (!prev.HasClock || prev.Hour != cur.Hour || prev.Minute != cur.Minute))
                into.Add(new ClockMsg { Hour = cur.Hour, Minute = cur.Minute });
            if (prev.EnemyState != cur.EnemyState) into.Add(new EnemyMutexMsg { State = cur.EnemyState });
            if (prev.ThreatsActivated != cur.ThreatsActivated) into.Add(new ThreatsActivatedMsg { Activated = cur.ThreatsActivated });
        }

        /// <summary>
        /// Applies a world message to <paramref name="target"/> and adds the keys it touched to
        /// <paramref name="pending"/>. Returns false for a message that is not a world message.
        /// </summary>
        public static bool Apply(WorldState target, IMessage msg, ICollection<string> pending)
        {
            switch (msg.Type)
            {
                case MsgType.FullSnapshot:
                    target.CopyFrom(((FullSnapshotMsg)msg).World);
                    MirrorKeys.AddAll(target, pending);
                    return true;
                case MsgType.DoorChanged:
                    var d = (DoorChangedMsg)msg;
                    target.Doors[d.Id] = new DoorState(d.Open, d.Locked);
                    pending.Add(MirrorKeys.Door(d.Id));
                    return true;
                case MsgType.LightChanged:
                    var l = (LightChangedMsg)msg;
                    target.Lights[l.Id] = l.On;
                    pending.Add(MirrorKeys.Light(l.Id));
                    return true;
                case MsgType.PowerChanged:
                    var p = (PowerChangedMsg)msg;
                    target.PowerOn = p.On;
                    target.PowerLockedOut = p.LockedOut;
                    pending.Add(MirrorKeys.Power);
                    pending.Add(MirrorKeys.LockedOut);
                    return true;
                case MsgType.Clock:
                    var c = (ClockMsg)msg;
                    target.HasClock = true;
                    target.Hour = c.Hour;
                    target.Minute = c.Minute;
                    pending.Add(MirrorKeys.Clock);
                    return true;
                case MsgType.EnemyMutex:
                    target.EnemyState = ((EnemyMutexMsg)msg).State;
                    pending.Add(MirrorKeys.Enemy);
                    return true;
                case MsgType.ThreatsActivated:
                    target.ThreatsActivated = ((ThreatsActivatedMsg)msg).Activated;
                    return true;
                default:
                    return false;
            }
        }
    }
}
