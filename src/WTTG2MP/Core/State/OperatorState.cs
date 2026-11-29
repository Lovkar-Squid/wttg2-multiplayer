using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WTTG2MP.Core.State
{
    /// <summary>A motion sensor the hacker placed (slot = its index among the sensors the hacker owns).</summary>
    public struct SensorInfo : IEquatable<SensorInfo>
    {
        public byte Slot;
        /// <summary>PLAYER_LOCATION value where it was placed.</summary>
        public byte Location;
        public float X, Y, Z;

        public bool Equals(SensorInfo o)
        {
            return Slot == o.Slot && Location == o.Location && X == o.X && Y == o.Y && Z == o.Z;
        }

        public override bool Equals(object obj) { return obj is SensorInfo && Equals((SensorInfo)obj); }

        public override int GetHashCode() { return Slot | Location << 8; }
    }

    /// <summary>
    /// What the operator console shows about the host beyond the mirrored world (plan M3): the placed motion sensors,
    /// whether the hacker owns the police scanner, is being hacked or got a police warning, and whether the host allows
    /// remote actions. Small, so the host sends all of it whenever any part changes (and after every Ready).
    /// </summary>
    public sealed class OperatorState
    {
        public const byte FormatVersion = 1;
        public const int MaxSensors = 16;

        public bool RemoteActionsEnabled = true;
        public bool OwnsPoliceScanner;
        public bool BeingHacked;
        /// <summary>The police scanner warned of a trace recently (the host keeps it set for a while).</summary>
        public bool PoliceWarning;
        public readonly List<SensorInfo> Sensors = new List<SensorInfo>();

        public void CopyFrom(OperatorState o)
        {
            RemoteActionsEnabled = o.RemoteActionsEnabled;
            OwnsPoliceScanner = o.OwnsPoliceScanner;
            BeingHacked = o.BeingHacked;
            PoliceWarning = o.PoliceWarning;
            Sensors.Clear();
            Sensors.AddRange(o.Sensors);
        }

        public OperatorState Clone()
        {
            var c = new OperatorState();
            c.CopyFrom(this);
            return c;
        }

        public bool SameAs(OperatorState o)
        {
            if (o == null || RemoteActionsEnabled != o.RemoteActionsEnabled || OwnsPoliceScanner != o.OwnsPoliceScanner
                || BeingHacked != o.BeingHacked || PoliceWarning != o.PoliceWarning || Sensors.Count != o.Sensors.Count) return false;
            for (int i = 0; i < Sensors.Count; i++) if (!Sensors[i].Equals(o.Sensors[i])) return false;
            return true;
        }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write(RemoteActionsEnabled);
            w.Write(OwnsPoliceScanner);
            w.Write(BeingHacked);
            w.Write(PoliceWarning);
            if (Sensors.Count > MaxSensors) throw new InvalidOperationException("too many sensors");
            w.Write((byte)Sensors.Count);
            foreach (SensorInfo s in Sensors)
            {
                w.Write(s.Slot);
                w.Write(s.Location);
                w.Write(s.X);
                w.Write(s.Y);
                w.Write(s.Z);
            }
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad operator state format " + v);
            RemoteActionsEnabled = r.ReadBoolean();
            OwnsPoliceScanner = r.ReadBoolean();
            BeingHacked = r.ReadBoolean();
            PoliceWarning = r.ReadBoolean();
            int n = r.ReadByte();
            if (n > MaxSensors) throw new IOException("too many sensors: " + n);
            Sensors.Clear();
            for (int i = 0; i < n; i++)
            {
                var s = new SensorInfo { Slot = r.ReadByte(), Location = r.ReadByte() };
                s.X = r.ReadSingle();
                s.Y = r.ReadSingle();
                s.Z = r.ReadSingle();
                Sensors.Add(s);
            }
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append(Sensors.Count).Append(" sensors placed");
            if (OwnsPoliceScanner) sb.Append(", scanner");
            if (BeingHacked) sb.Append(", being hacked");
            if (PoliceWarning) sb.Append(", police warning");
            if (!RemoteActionsEnabled) sb.Append(", remote actions off");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Host side: sends the operator state the first time, after <see cref="RequestFull"/> (guest Ready) and whenever it
    /// differs from what was sent; a failed send is retried next time.
    /// </summary>
    public sealed class OperatorStateSender
    {
        OperatorState lastSent;
        bool needFull = true;

        public int Sent { get; private set; }

        public void RequestFull() { needFull = true; }

        public void Reset()
        {
            lastSent = null;
            needFull = true;
        }

        /// <summary>True when a message was sent.</summary>
        public bool Update(OperatorState current, Func<Protocol.IMessage, bool> send)
        {
            if (!needFull && lastSent != null && lastSent.SameAs(current)) return false;
            if (!send(new Protocol.OperatorStateMsg { State = current.Clone() })) return false;
            if (lastSent == null) lastSent = current.Clone();
            else lastSent.CopyFrom(current);
            needFull = false;
            Sent++;
            return true;
        }
    }

    /// <summary>
    /// The operator's threat banner. It follows the mirrored enemy mutex (state, so a resume shows it at once) and the
    /// host's police warning; police are only named when the hacker owns the police scanner (plan M3). The ENEMY_STATE
    /// values are the game's: 0 IDLE, 1 POLICE, 2 HITMAN, 3 BREATHER, 4 DOLL_MAKER, 5 CULT, 6 LOCKED.
    /// </summary>
    public static class ThreatBoard
    {
        public const byte EnemyIdle = 0;
        public const byte EnemyPolice = 1;
        public const byte EnemyHitman = 2;
        public const byte EnemyBreather = 3;
        public const byte EnemyDollMaker = 4;
        public const byte EnemyCult = 5;
        public const byte EnemyLocked = 6;

        /// <summary>The banner line, or null when there is nothing to show.</summary>
        public static string Banner(byte enemyState, OperatorState op)
        {
            return Banner(enemyState, op, ThreatStep.None);
        }

        /// <summary>
        /// The banner with the M4 steps: the mutex says which threat runs, the hitman's step says where he is (he holds the
        /// mutex from the hallway walk to his exit), the doll maker's step whether he still stands at the door (he holds it
        /// from the door until his talk in the apartment, through the power trip). After the trip, with the power back, the
        /// game waits until the hacker walks into the doll maker in the apartment (<paramref name="powerBack"/>); a mutex of
        /// his without a door step while the hacker is at the dead drop is his marker visit, which waits until the hacker
        /// is back (<paramref name="hackerAtDeadDrop"/>; review camfix L-3, L-4).
        /// </summary>
        public static string Banner(byte enemyState, OperatorState op, ThreatStep hitmanStep, ThreatStep dollStep = ThreatStep.None,
            bool powerBack = false, bool hackerAtDeadDrop = false)
        {
            if (enemyState == EnemyDollMaker)
            {
                switch (dollStep)
                {
                    case ThreatStep.DollMakerPowerTrip: return powerBack ? "The visitor is waiting for the hacker" : "The visitor cut the power";
                    case ThreatStep.DollMakerTalk: return "Someone is behind the hacker";
                    case ThreatStep.None:
                        if (hackerAtDeadDrop) return "The doll maker is waiting for the hacker";
                        break;
                }
            }
            if (enemyState == EnemyHitman)
            {
                switch (hitmanStep)
                {
                    case ThreatStep.HitmanEntering: return "Someone is coming in";
                    case ThreatStep.HitmanSearching: return "Someone is in the apartment";
                    case ThreatStep.HitmanLeaving: return "Someone is leaving the apartment";
                    case ThreatStep.HitmanLockPick: return "Someone is picking the lock";
                }
            }
            bool scanner = op != null && op.OwnsPoliceScanner;
            switch (enemyState)
            {
                case EnemyHitman: return "Something is in the hallway";
                case EnemyCult: return "Someone is in the apartment";
                case EnemyDollMaker: return "Someone is at the door";
                case EnemyBreather: return "Something is waiting at the dead drop";
                case EnemyPolice:
                    if (scanner) return "Police are coming";
                    break;
            }
            if (scanner && op.PoliceWarning) return "Police scanner: the trace is closing in";
            return null;
        }

        /// <summary>The ENEMY_STATE value that belongs to a threat kind.</summary>
        public static byte EnemyStateOf(ThreatKind kind)
        {
            switch (kind)
            {
                case ThreatKind.Hitman: return EnemyHitman;
                case ThreatKind.Cult: return EnemyCult;
                case ThreatKind.DollMaker: return EnemyDollMaker;
                case ThreatKind.Police: return EnemyPolice;
                case ThreatKind.Breather: return EnemyBreather;
                default: return EnemyIdle;
            }
        }

        /// <summary>One line for the operator's event log, including the M4 steps and the hacker's death.</summary>
        public static string Describe(ThreatKind kind, ThreatPhase phase, ThreatStep step, string detail, bool ownsScanner)
        {
            if (phase == ThreatPhase.Step) return ThreatText.Step(step, detail);
            if (phase == ThreatPhase.Kill) return ThreatText.KillBanner(detail);
            return Describe(kind, phase, ownsScanner);
        }

        /// <summary>One line for the operator's event log.</summary>
        public static string Describe(ThreatKind kind, ThreatPhase phase, bool ownsScanner)
        {
            switch (kind)
            {
                case ThreatKind.Hitman:
                    return phase == ThreatPhase.End ? "The hallway is quiet again" : "Footsteps in the hallway";
                case ThreatKind.Cult:
                    return phase == ThreatPhase.End ? "The figure is gone" : "A figure appeared";
                case ThreatKind.DollMaker:
                    return phase == ThreatPhase.End ? "The visitor left the door" : "Someone is at the main door";
                case ThreatKind.Breather:
                    return phase == ThreatPhase.End ? "The dead drop is quiet again" : "Something is at the dead drop";
                case ThreatKind.Police:
                    if (!ownsScanner) return null; // the operator only knows what the scanner says
                    if (phase == ThreatPhase.Warning) return "Police scanner: a trace is closing in";
                    return phase == ThreatPhase.End ? "Police scanner: quiet" : "Police scanner: units dispatched";
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// Host side: a sensor trips every physics frame while something is in front of it; the operator gets one event per
    /// sensor per <see cref="Window"/> seconds.
    /// </summary>
    public sealed class TripDebouncer
    {
        public double Window = 5.0;
        readonly Dictionary<int, double> last = new Dictionary<int, double>();

        public bool ShouldReport(int sensor, double now)
        {
            double t;
            if (last.TryGetValue(sensor, out t) && now - t < Window) return false;
            last[sensor] = now;
            return true;
        }

        public void Clear() { last.Clear(); }
    }
}
