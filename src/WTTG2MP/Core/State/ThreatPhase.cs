using System;
using System.Collections.Generic;
using System.IO;

namespace WTTG2MP.Core.State
{
    /// <summary>Threats the host reports. Values are wire values.</summary>
    public enum ThreatKind : byte
    {
        None = 0,
        Hitman = 1,
        Cult = 2,
        DollMaker = 3,
        Police = 4,
        Breather = 5,
    }

    public enum ThreatPhase : byte
    {
        Start = 0,
        Warning = 1,
        End = 2,
        /// <summary>M4: a visible step inside a running threat (see <see cref="ThreatStep"/>).</summary>
        Step = 3,
        /// <summary>M4: the hacker died (or the night ended); the event's detail is the game's game-over text.</summary>
        Kill = 4,
    }

    /// <summary>Visible steps of a running threat (plan M4: "replay at the granularity of public steps"). Wire values.</summary>
    public enum ThreatStep : byte
    {
        None = 0,
        HitmanApproach = 1,
        HitmanLockPick = 2,
        HitmanEntering = 3,
        HitmanSearching = 4,
        HitmanLeaving = 5,
        HitmanWaitingOutside = 6,
        CultAppeared = 10,
        DollMakerTalk = 20,
        DollMakerPowerTrip = 21,
        DollMakerMarkerPlaced = 22,
        PoliceRoomRaid = 30,
        PoliceStairway = 31,
        PoliceHallway = 32,
        PoliceBreach = 33,
        BreatherPatrol = 40,
        BreatherAtDoor = 41,
        BreatherDoorOpening = 42,
        BreatherWalksAway = 43,
    }

    /// <summary>One running threat as the host knows it.</summary>
    public struct ThreatStatus
    {
        public ThreatKind Kind;
        public ThreatStep Step;
    }

    /// <summary>
    /// The threat phase state machine (plan M4), used on both sides: the host feeds it the events of its postfixes and
    /// sends only the events that changed something (so a method the game calls twice reports once), the guest applies
    /// the same events, and a snapshot after Ready puts a guest that resumed mid-threat into the right phase.
    /// A step implies a start (a guest that missed the start still knows the threat runs); an end of a threat that is
    /// not running, a repeated start or a repeated step changes nothing.
    /// </summary>
    public sealed class ThreatTracker
    {
        /// <summary>How long the enemy mutex must disagree before <see cref="Reconcile"/> trusts it.</summary>
        public double ReconcileAfter = 2.0;

        readonly bool[] active = new bool[8];
        readonly ThreatStep[] step = new ThreatStep[8];
        readonly double[] disagreeSince = new double[8];

        public bool HostDied { get; private set; }
        public ThreatKind Killer { get; private set; }
        public string KillReason { get; private set; }

        public ThreatTracker()
        {
            for (int i = 0; i < disagreeSince.Length; i++) disagreeSince[i] = -1;
        }

        public bool IsActive(ThreatKind k) { return Index(k) >= 0 && active[Index(k)]; }

        public ThreatStep StepOf(ThreatKind k) { return Index(k) >= 0 ? step[Index(k)] : ThreatStep.None; }

        static int Index(ThreatKind k)
        {
            int i = (int)k;
            return i >= 1 && i <= 5 ? i : -1;
        }

        /// <summary>Applies one event; true when it is new information (worth sending, logging, playing a cue).</summary>
        public bool Apply(ThreatKind kind, ThreatPhase phase, ThreatStep s, string detail)
        {
            if (phase == ThreatPhase.Kill)
            {
                if (HostDied) return false;
                HostDied = true;
                Killer = kind;
                KillReason = detail ?? "";
                return true;
            }
            int i = Index(kind);
            if (i < 0) return false;
            switch (phase)
            {
                case ThreatPhase.Start:
                    if (active[i]) return false;
                    active[i] = true;
                    step[i] = ThreatStep.None;
                    return true;
                case ThreatPhase.Warning:
                    return true; // an event (the police scanner warns again after every re-roll), not a state
                case ThreatPhase.Step:
                    if (active[i] && step[i] == s) return false;
                    active[i] = true;
                    step[i] = s;
                    return true;
                case ThreatPhase.End:
                    if (!active[i]) return false;
                    active[i] = false;
                    step[i] = ThreatStep.None;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Host side: the enemy mutex is the game's own truth. A threat the mutex shows for <see cref="ReconcileAfter"/>
        /// seconds without a start (a path the postfixes do not see, e.g. the hitman's proxy spawn or the cult's lights-out
        /// jump) starts; a running threat whose mutex value is gone for that long ends (a despawn path without a hook).
        /// The doll maker keeps running while the mutex is idle between its door visit and the marker check, so only its
        /// start is reconciled. Adds the resulting events to <paramref name="events"/>.
        /// </summary>
        public void Reconcile(byte enemyState, double now, List<ThreatEvent> events)
        {
            if (enemyState == ThreatBoard.EnemyLocked) return; // the ending: nothing runs any more, keep the last picture
            for (int i = 1; i <= 5; i++)
            {
                var kind = (ThreatKind)i;
                bool mutex = enemyState == ThreatBoard.EnemyStateOf(kind);
                bool disagree = mutex ? !active[i] : active[i] && kind != ThreatKind.DollMaker;
                if (!disagree)
                {
                    disagreeSince[i] = -1;
                    continue;
                }
                if (disagreeSince[i] < 0)
                {
                    disagreeSince[i] = now;
                    continue;
                }
                if (now - disagreeSince[i] < ReconcileAfter) continue;
                disagreeSince[i] = -1;
                var e = new ThreatEvent { Kind = kind, Phase = mutex ? ThreatPhase.Start : ThreatPhase.End };
                if (Apply(e.Kind, e.Phase, ThreatStep.None, null)) events.Add(e);
            }
        }

        public List<ThreatStatus> Snapshot()
        {
            var l = new List<ThreatStatus>();
            for (int i = 1; i <= 5; i++) if (active[i]) l.Add(new ThreatStatus { Kind = (ThreatKind)i, Step = step[i] });
            return l;
        }

        /// <summary>Replaces the whole state with the host's (guest, after Ready). True when anything differed.</summary>
        public bool ApplySnapshot(IList<ThreatStatus> running, bool hostDied, ThreatKind killer, string reason)
        {
            bool changed = false;
            var nowActive = new bool[8];
            var nowStep = new ThreatStep[8];
            foreach (ThreatStatus s in running)
            {
                int i = Index(s.Kind);
                if (i < 0) continue;
                nowActive[i] = true;
                nowStep[i] = s.Step;
            }
            for (int i = 1; i <= 5; i++)
            {
                if (active[i] != nowActive[i] || step[i] != nowStep[i]) changed = true;
                active[i] = nowActive[i];
                step[i] = nowStep[i];
                disagreeSince[i] = -1;
            }
            if (HostDied != hostDied) changed = true;
            HostDied = hostDied;
            Killer = hostDied ? killer : ThreatKind.None;
            KillReason = hostDied ? reason ?? "" : null;
            return changed;
        }

        public void Reset()
        {
            for (int i = 0; i < active.Length; i++)
            {
                active[i] = false;
                step[i] = ThreatStep.None;
                disagreeSince[i] = -1;
            }
            HostDied = false;
            Killer = ThreatKind.None;
            KillReason = null;
        }
    }

    /// <summary>A threat event as the host's postfixes produce it.</summary>
    public struct ThreatEvent
    {
        public ThreatKind Kind;
        public ThreatPhase Phase;
        public ThreatStep Step;
        public string Detail;
    }

    /// <summary>Texts for the operator's log and kill banner.</summary>
    public static class ThreatText
    {
        public const string Ending = "ENDING";
        /// <summary>Mode A (M6): the host's option made the guard's death end the run (the host's game over text).</summary>
        public const string GuardKilled = "THE GUARD WAS KILLED";

        /// <summary>The killer behind one of the game's game-over texts (UIManager.TriggerGameOver/TriggerHardGameOver).</summary>
        public static ThreatKind KillerOf(string reason)
        {
            switch ((reason ?? "").Trim().ToUpperInvariant())
            {
                case "ASSASSINATED": return ThreatKind.Hitman;
                case "KILLED": return ThreatKind.Cult;
                case "YOU DISAPPOINTED THE DOLL MAKER": return ThreatKind.DollMaker;
                case "ARRESTED": return ThreatKind.Police;
                case "YOU WERE KILLED": return ThreatKind.Breather;
                default: return ThreatKind.None;
            }
        }

        /// <summary>The kill banner, e.g. "THE HACKER IS DEAD (ASSASSINATED)".</summary>
        public static string KillBanner(string reason)
        {
            string r = (reason ?? "").Trim();
            if (r == Ending) return "THE HACKER MADE IT TO THE END OF THE NIGHT";
            if (r == GuardKilled) return "THE GUARD'S DEATH ENDED THE RUN";
            if (r.ToUpperInvariant() == "ARRESTED") return "THE HACKER WAS ARRESTED";
            if (r.ToUpperInvariant().StartsWith("TIME", StringComparison.Ordinal)) return "TIME IS UP";
            return "THE HACKER IS DEAD" + (r.Length > 0 ? " (" + r.ToUpperInvariant() + ")" : "");
        }

        public static string Step(ThreatStep s, string detail)
        {
            switch (s)
            {
                case ThreatStep.HitmanApproach: return "Someone is walking to the main door";
                case ThreatStep.HitmanLockPick: return "Someone is picking the main door's lock";
                case ThreatStep.HitmanEntering: return "Someone is coming in through the main door";
                case ThreatStep.HitmanSearching: return "Someone is searching the apartment";
                case ThreatStep.HitmanLeaving: return "The intruder is leaving the apartment";
                case ThreatStep.HitmanWaitingOutside: return "Someone is waiting for the hacker outside the apartment";
                case ThreatStep.CultAppeared: return "A figure is standing there";
                case ThreatStep.DollMakerTalk: return "The visitor is talking to the hacker";
                case ThreatStep.DollMakerPowerTrip: return "The visitor cut the power";
                case ThreatStep.DollMakerMarkerPlaced: return "The marker was placed" + (string.IsNullOrEmpty(detail) ? "" : " (unit " + detail + ")");
                case ThreatStep.PoliceRoomRaid: return "SWAT team at the main door";
                case ThreatStep.PoliceStairway: return "SWAT team waiting in the stairwell";
                case ThreatStep.PoliceHallway: return "SWAT team waiting in the hallway";
                case ThreatStep.PoliceBreach: return "SWAT team is breaking in";
                case ThreatStep.BreatherPatrol: return "Something is walking behind the dead drop";
                case ThreatStep.BreatherAtDoor: return "Something is breathing at the dead drop door";
                case ThreatStep.BreatherDoorOpening: return "Something is pushing the dead drop door";
                case ThreatStep.BreatherWalksAway: return "Something walked away from the dead drop door";
                default: return null;
            }
        }
    }

    /// <summary>The wire form of the tracker's state (sent after every Ready).</summary>
    public static class ThreatSnapshotCodec
    {
        public static void Write(BinaryWriter w, IList<ThreatStatus> running, bool hostDied, ThreatKind killer, string reason)
        {
            w.Write((byte)running.Count);
            foreach (ThreatStatus s in running)
            {
                w.Write((byte)s.Kind);
                w.Write((byte)s.Step);
            }
            w.Write(hostDied);
            w.Write((byte)killer);
            w.Write(reason ?? "");
        }

        public static void Read(BinaryReader r, List<ThreatStatus> running, out bool hostDied, out ThreatKind killer, out string reason)
        {
            int n = r.ReadByte();
            if (n > 8) throw new IOException("too many running threats: " + n);
            running.Clear();
            for (int i = 0; i < n; i++) running.Add(new ThreatStatus { Kind = (ThreatKind)r.ReadByte(), Step = (ThreatStep)r.ReadByte() });
            hostDied = r.ReadBoolean();
            killer = (ThreatKind)r.ReadByte();
            reason = r.ReadString();
            if (reason.Length > 120) reason = reason.Substring(0, 120); // as ThreatEventMsg.Detail
        }
    }
}
