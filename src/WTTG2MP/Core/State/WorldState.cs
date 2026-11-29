using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WTTG2MP.Core.State
{
    /// <summary>One door of the shared world: open (or opening) and lock state.</summary>
    public struct DoorState : IEquatable<DoorState>
    {
        public bool Open;
        public bool Locked;

        public DoorState(bool open, bool locked)
        {
            Open = open;
            Locked = locked;
        }

        public bool Equals(DoorState o) { return Open == o.Open && Locked == o.Locked; }

        public override bool Equals(object obj) { return obj is DoorState && Equals((DoorState)obj); }

        public override int GetHashCode() { return (Open ? 1 : 0) | (Locked ? 2 : 0); }

        public override string ToString() { return (Open ? "open" : "closed") + (Locked ? "+locked" : ""); }
    }

    /// <summary>
    /// The continuous shared state the host owns and the guest mirrors (plan M2, decision D5): clock, power, the
    /// enemy mutex, threat activation, doors and light switches. A FullSnapshot carries all of it; deltas carry
    /// only what changed (see <see cref="WorldDiff"/>). Plain data, no Unity: the game layer reads and applies it.
    /// </summary>
    public sealed class WorldState
    {
        /// <summary>Format of the serialized block; readers ignore trailing data of newer formats.</summary>
        public const byte FormatVersion = 1;
        /// <summary>Highest hour index the game's clock text can show (TimeKeeper.hourArray has 24 entries).</summary>
        public const byte MaxHour = 23;
        public const byte MaxMinute = 59;
        /// <summary>Highest ENEMY_STATE value (LOCKED).</summary>
        public const byte MaxEnemyState = 6;

        /// <summary>False until the clock was read (TimeKeeper staged).</summary>
        public bool HasClock;
        /// <summary>The game's hour index (10 = 10 PM at the start, 16 = 4 AM = time's up).</summary>
        public byte Hour;
        public byte Minute;
        public bool PowerOn = true;
        /// <summary>PowerBehaviour.LockedOut: random blackouts are suppressed while an enemy is active.</summary>
        public bool PowerLockedOut;
        /// <summary>EnemyManager.State as its enum value (0 = IDLE).</summary>
        public byte EnemyState;
        /// <summary>StageManager.ThreatsNowActivated has fired on the host.</summary>
        public bool ThreatsActivated;

        /// <summary>Door id (the LookUp.Doors field name, or a position id for other doors) -> state.</summary>
        public readonly SortedDictionary<string, DoorState> Doors = new SortedDictionary<string, DoorState>(StringComparer.Ordinal);
        /// <summary>Light switch id (LightTrigger position hash, as the game's save ids) -> lights on.</summary>
        public readonly SortedDictionary<int, bool> Lights = new SortedDictionary<int, bool>();

        public WorldState Clone()
        {
            var c = new WorldState();
            c.CopyFrom(this);
            return c;
        }

        public void CopyFrom(WorldState o)
        {
            if (o == null) throw new ArgumentNullException("o");
            HasClock = o.HasClock;
            Hour = o.Hour;
            Minute = o.Minute;
            PowerOn = o.PowerOn;
            PowerLockedOut = o.PowerLockedOut;
            EnemyState = o.EnemyState;
            ThreatsActivated = o.ThreatsActivated;
            Doors.Clear();
            foreach (KeyValuePair<string, DoorState> kv in o.Doors) Doors.Add(kv.Key, kv.Value);
            Lights.Clear();
            foreach (KeyValuePair<int, bool> kv in o.Lights) Lights.Add(kv.Key, kv.Value);
        }

        /// <summary>Back to the defaults of a fresh world, without allocating (read every frame).</summary>
        public void Reset()
        {
            HasClock = false;
            Hour = 0;
            Minute = 0;
            PowerOn = true;
            PowerLockedOut = false;
            EnemyState = 0;
            ThreatsActivated = false;
            Doors.Clear();
            Lights.Clear();
        }

        public bool SameAs(WorldState o)
        {
            return o != null && Fingerprint(true) == o.Fingerprint(true);
        }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write(HasClock);
            w.Write(Hour);
            w.Write(Minute);
            w.Write(PowerOn);
            w.Write(PowerLockedOut);
            w.Write(EnemyState);
            w.Write(ThreatsActivated);
            if (Doors.Count > ushort.MaxValue || Lights.Count > ushort.MaxValue) throw new InvalidOperationException("world too large");
            w.Write((ushort)Doors.Count);
            foreach (KeyValuePair<string, DoorState> kv in Doors)
            {
                w.Write(kv.Key);
                w.Write(kv.Value.Open);
                w.Write(kv.Value.Locked);
            }
            w.Write((ushort)Lights.Count);
            foreach (KeyValuePair<int, bool> kv in Lights)
            {
                w.Write(kv.Key);
                w.Write(kv.Value);
            }
        }

        /// <summary>Reads a block written by <see cref="Write"/>; a newer format with the same prefix is accepted.</summary>
        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad world state format " + v); // the codec turns it into a protocol error
            HasClock = r.ReadBoolean();
            Hour = r.ReadByte();
            Minute = r.ReadByte();
            CheckClock(Hour, Minute);
            PowerOn = r.ReadBoolean();
            PowerLockedOut = r.ReadBoolean();
            EnemyState = r.ReadByte();
            CheckEnemyState(EnemyState);
            ThreatsActivated = r.ReadBoolean();
            Doors.Clear();
            int n = r.ReadUInt16();
            for (int i = 0; i < n; i++)
            {
                string id = r.ReadString();
                bool open = r.ReadBoolean();
                bool locked = r.ReadBoolean();
                Doors[id] = new DoorState(open, locked);
            }
            Lights.Clear();
            n = r.ReadUInt16();
            for (int i = 0; i < n; i++)
            {
                int id = r.ReadInt32();
                Lights[id] = r.ReadBoolean();
            }
        }

        /// <summary>
        /// A canonical one-line text of the whole state (sorted), used to compare two worlds (smoke runs) and for logs.
        /// The threat flag can be left out because a guest's own StageManager does not mirror it.
        /// </summary>
        public string Fingerprint(bool includeThreats)
        {
            var sb = new StringBuilder(64 + Doors.Count * 16 + Lights.Count * 14);
            sb.Append("clock=").Append(HasClock ? Hour + ":" + Minute.ToString("00") : "-");
            sb.Append(";power=").Append(PowerOn ? "on" : "off").Append(PowerLockedOut ? "/lockedout" : "");
            sb.Append(";enemy=").Append(EnemyState);
            if (includeThreats) sb.Append(";threats=").Append(ThreatsActivated ? 1 : 0);
            sb.Append(";doors=");
            bool first = true;
            foreach (KeyValuePair<string, DoorState> kv in Doors)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(kv.Key).Append(':').Append(kv.Value.Open ? 'O' : 'c').Append(kv.Value.Locked ? 'L' : 'u');
            }
            sb.Append(";lights=");
            first = true;
            foreach (KeyValuePair<int, bool> kv in Lights)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(kv.Key).Append(':').Append(kv.Value ? '1' : '0');
            }
            return sb.ToString();
        }

        /// <summary>Short human summary for the debug overlay and logs.</summary>
        public string Summary()
        {
            int open = 0, locked = 0, on = 0;
            foreach (DoorState d in Doors.Values)
            {
                if (d.Open) open++;
                if (d.Locked) locked++;
            }
            foreach (bool l in Lights.Values) if (l) on++;
            return "clock " + (HasClock ? ClockText(Hour, Minute) : "-")
                + ", power " + (PowerOn ? "on" : "OFF") + (PowerLockedOut ? " (locked out)" : "")
                + ", enemy " + EnemyState + (ThreatsActivated ? ", threats active" : "")
                + ", doors " + open + " open/" + locked + " locked of " + Doors.Count
                + ", lights " + on + "/" + Lights.Count + " on";
        }

        /// <summary>
        /// The guest writes the clock into TimeKeeper, whose clock text indexes a 24-entry array: a value out of range
        /// would make every later clock read throw (review M2-4). The codec turns the IOException into a protocol error.
        /// </summary>
        public static void CheckClock(byte hour, byte minute)
        {
            if (hour > MaxHour || minute > MaxMinute) throw new IOException("clock out of range: " + hour + ":" + minute);
        }

        /// <summary>The guest casts the value to ENEMY_STATE; an unknown value is refused (review M2-4).</summary>
        public static void CheckEnemyState(byte state)
        {
            if (state > MaxEnemyState) throw new IOException("unknown enemy state " + state);
        }

        /// <summary>The game's clock text for an hour index (TimeKeeper: index &gt; 11 is AM).</summary>
        public static string ClockText(int hour, int minute)
        {
            int h12 = hour % 12;
            if (h12 == 0) h12 = 12;
            return h12 + ":" + minute.ToString("00") + (hour > 11 ? " AM" : " PM");
        }
    }
}
