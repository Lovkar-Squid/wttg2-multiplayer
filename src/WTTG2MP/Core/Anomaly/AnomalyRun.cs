using System;
using System.Collections.Generic;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>Something the host must tell the guest: a spawn or a clear.</summary>
    public struct AnomalyEvent
    {
        public AnomalyInfo Spawn;
        public uint ClearId;
        public ClearCause Cause;

        public bool IsSpawn { get { return Spawn != null; } }

        public static AnomalyEvent Spawned(AnomalyInfo a) { return new AnomalyEvent { Spawn = a }; }

        public static AnomalyEvent Cleared(uint id, ClearCause c) { return new AnomalyEvent { ClearId = id, Cause = c }; }
    }

    /// <summary>
    /// One night of anomalies on the host (decisions R51): the scheduler, the active anomalies, the acknowledgements, report
    /// validation and its consequences, the danger meter, the escalation planner and the score, driven by the game side
    /// (AnomalyHost) with the world as plain inputs. Everything that decides an outcome is here and unit-tested.
    /// </summary>
    public sealed class AnomalyRun
    {
        /// <summary>A spawn the guest did not acknowledge within this is voided.</summary>
        public const double AckTimeout = 5;
        /// <summary>A reported anomaly (switch 1 off) stays on the feed this long.</summary>
        public const double FadeAfter = 180;
        /// <summary>After an escalation the spawns pause until the threat is over (mutex idle, power on) + 60 s.</summary>
        public const double QuietAfterEscalation = 60;

        readonly List<ActiveAnomaly> active = new List<ActiveAnomaly>();
        readonly List<ActiveAnomaly> scratch = new List<ActiveAnomaly>();
        uint nextId = 1;
        bool escalationRunning;
        double escalatedAt;

        public AnomalyRun(AnomalySettings settings, AnomalyCatalog catalog, int seed)
        {
            Settings = settings.Clone();
            Catalog = catalog;
            Rules = Settings.Rules;
            Scheduler = new AnomalyScheduler(Rules, catalog, seed);
            Validator = new ReportValidator();
            Danger = new DangerMeter(Rules.DangerLimit);
            Planner = new EscalationPlanner(Rules.Ladder);
            Stats = new AnomalyStats();
        }

        public AnomalySettings Settings { get; private set; }
        public PresetRules Rules { get; private set; }
        public AnomalyCatalog Catalog { get; private set; }
        public AnomalyScheduler Scheduler { get; private set; }
        public ReportValidator Validator { get; private set; }
        public DangerMeter Danger { get; private set; }
        public EscalationPlanner Planner { get; private set; }
        public AnomalyStats Stats { get; private set; }
        public IList<ActiveAnomaly> Active { get { return active; } }
        public int Voided { get; private set; }

        public ActiveAnomaly Find(uint id)
        {
            foreach (ActiveAnomaly a in active) if (a.Info.Id == id) return a;
            return null;
        }

        /// <summary>One frame: acknowledgement timeouts, fades, voids, at most one spawn, then the danger meter.</summary>
        public void Tick(AnomalyWorld w, List<AnomalyEvent> events)
        {
            Scheduler.Observe(w);
            if (escalationRunning)
            {
                // the threat (or the blackout) is over: spawns resume 60 s later
                if (w.Now - escalatedAt > 10 && !w.ThreatRunning && w.PowerOn)
                {
                    escalationRunning = false;
                    Scheduler.PauseUntil(w.Now + QuietAfterEscalation);
                }
                else Scheduler.PauseUntil(w.Now + 1);
            }
            scratch.Clear();
            scratch.AddRange(active);
            foreach (ActiveAnomaly a in scratch)
            {
                if (!a.Acked && w.Now - a.SpawnedAt > AckTimeout) Remove(a, ClearCause.Void, w.Now, events, "no acknowledgement");
                else if (a.Reported && w.Now - a.ReportedAt > FadeAfter) Remove(a, ClearCause.Faded, w.Now, events, null);
                else if (a.Info.Type == AnomalyType.Door && w.DoorClosed != null && !w.DoorClosed(a.Info.Target)) Remove(a, ClearCause.Void, w.Now, events, "the door opened");
                else if (a.Info.Type == AnomalyType.Figure && w.FigureBlocked != null && w.FigureBlocked(a.Info.Area)) Remove(a, ClearCause.Void, w.Now, events, "a real threat or the hacker is there");
                else if (a.Info.Type == AnomalyType.CameraFault && !Catalog.HasSignal(a.Cameras.Length > 0 ? a.Cameras[0] : "", w.PowerOn)) Remove(a, ClearCause.Void, w.Now, events, "the camera lost power");
            }
            AnomalyInfo next = Scheduler.Next(w, active, nextId);
            if (next != null)
            {
                nextId++;
                Add(next, w.Now);
                events.Add(AnomalyEvent.Spawned(next));
            }
            Danger.Tick(active, w, Catalog);
        }

        /// <summary>
        /// The "spawn an anomaly" cheat: the scheduler's own pick now, without its timing (grace, spacing, quiet after a threat,
        /// the next due time), with its rules on where an anomaly may go. Null when nothing fits.
        /// </summary>
        public AnomalyInfo SpawnNow(AnomalyWorld w, List<AnomalyEvent> events)
        {
            Scheduler.Observe(w);
            AnomalyInfo a = Scheduler.Pick(w, active, nextId, false) ?? Scheduler.Pick(w, active, nextId, true);
            if (a == null) return null;
            nextId++;
            Add(a, w.Now);
            Scheduler.Spawned(a, w.Now);
            events.Add(AnomalyEvent.Spawned(a));
            return a;
        }

        /// <summary>A spawn chosen from outside (smoke: forced spawns). Returns null when the target is unknown.</summary>
        public AnomalyInfo Force(AnomalyType type, byte variant, string target, string extra, int seed, double now, List<AnomalyEvent> events)
        {
            AnomalyTarget t = Catalog.Get(target);
            if (t == null || type == AnomalyType.None) return null;
            var a = new AnomalyInfo
            {
                Id = nextId++,
                Type = type,
                Variant = variant,
                Area = t.Area,
                Target = t.Key,
                Extra = extra ?? "",
                Seed = seed,
                SpawnedAt = (float)now,
            };
            Add(a, now);
            Scheduler.Spawned(a, now);
            events.Add(AnomalyEvent.Spawned(a));
            return a;
        }

        void Add(AnomalyInfo info, double now)
        {
            active.Add(new ActiveAnomaly { Info = info, Cameras = CamerasOf(info), SpawnedAt = now });
        }

        /// <summary>Where the operator can see it: the target's cameras (a figure or an extra copy: its spot's; a fault: its camera).</summary>
        public string[] CamerasOf(AnomalyInfo info)
        {
            AnomalyTarget t = Catalog.Get(info.Type == AnomalyType.Extra && !string.IsNullOrEmpty(info.Extra) ? info.Extra : info.Target);
            if (t == null) return new string[0];
            return (string[])t.Cameras.Clone();
        }

        /// <summary>The guest's acknowledgement: rendered (now it counts) or failed (void, never punished).</summary>
        public void Ack(uint id, AckKind kind, double now, List<AnomalyEvent> events)
        {
            ActiveAnomaly a = Find(id);
            if (a == null || a.Acked) return;
            if (kind == AckKind.Rendered)
            {
                a.Acked = true;
                Stats.OnSpawned();
            }
            else if (kind == AckKind.Failed) Remove(a, ClearCause.Void, now, events, "the guest could not render it");
        }

        /// <summary>A report: validated, then its consequences (clear, confirm, lock, false alarm, score).</summary>
        public ReportVerdict Report(AnomalyReportMsg r, bool live, double now, List<AnomalyEvent> events)
        {
            ReportVerdict v = Validator.Validate(r, active, Settings, live, now);
            switch (v.Outcome)
            {
                case ReportOutcome.Correct:
                    Stats.OnFound(v.Match.VisibleAge);
                    Remove(v.Match, ClearCause.Cleared, now, events, null);
                    break;
                case ReportOutcome.Confirmed:
                    Stats.OnFound(v.Match.VisibleAge);
                    v.Match.Reported = true;
                    v.Match.Info.Reported = true;
                    v.Match.ReportedAt = now;
                    break;
                case ReportOutcome.Wrong:
                    Stats.OnFalseReport();
                    if (!Settings.ReportsClear) Danger.FalseAlarm(now);
                    break;
            }
            return v;
        }

        /// <summary>The limit sent a threat: every anomaly is cleared as missed, danger 0, spawns pause (the lock and score stay).</summary>
        public void Escalated(double now, List<AnomalyEvent> events)
        {
            ClearAll(ClearCause.Reset, now, events);
            Danger.Reset();
            Planner.Done(now);
            Stats.OnEscalation();
            escalationRunning = true;
            escalatedAt = now;
            Scheduler.PauseUntil(now + QuietAfterEscalation);
        }

        /// <summary>The run ended: what is still active is missed. Returns the score card.</summary>
        public ScoreCard End(string reason, double now, List<AnomalyEvent> events)
        {
            ClearAll(ClearCause.Missed, now, events);
            return Stats.Card(reason);
        }

        void ClearAll(ClearCause cause, double now, List<AnomalyEvent> events)
        {
            scratch.Clear();
            scratch.AddRange(active);
            foreach (ActiveAnomaly a in scratch) Remove(a, a.Acked ? cause : ClearCause.Void, now, events, null);
        }

        void Remove(ActiveAnomaly a, ClearCause cause, double now, List<AnomalyEvent> events, string why)
        {
            if (!active.Remove(a)) return;
            if ((cause == ClearCause.Missed || cause == ClearCause.Reset) && !a.Reported) Stats.OnMissed();
            if (cause == ClearCause.Void) Voided++;
            Scheduler.Used(a.Info.Target, now);
            if (!string.IsNullOrEmpty(a.Info.Extra)) Scheduler.Used(a.Info.Extra, now);
            events.Add(AnomalyEvent.Cleared(a.Info.Id, cause));
            LastClearReason = why;
        }

        /// <summary>Why the last anomaly left (void reasons; for the log).</summary>
        public string LastClearReason { get; private set; }

        /// <summary>The snapshot after every Ready (a resume restores the anomalies, the lock and the meter).</summary>
        public AnomalySnapshotMsg Snapshot(double now)
        {
            var m = new AnomalySnapshotMsg
            {
                Settings = Settings.Clone(),
                LockSeconds = Validator.LockLeft(now),
                Meter = Math.Min(100f, Danger.Value),
                Stage = Danger.Stage,
                Holding = Planner.Holding,
                Score = Stats.Card(""),
            };
            foreach (ActiveAnomaly a in active)
                if (a.Acked || now - a.SpawnedAt <= AckTimeout) m.Active.Add(a.Info.Clone());
            while (m.Active.Count > AnomalySnapshotMsg.MaxActive) m.Active.RemoveAt(0);
            return m;
        }
    }
}
