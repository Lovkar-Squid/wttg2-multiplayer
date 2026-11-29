using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Operator.Anomalies
{
    /// <summary>
    /// The host's side of "Operator + anomalies" (decisions R51): one <see cref="AnomalyRun"/> per live world when the variant
    /// is on, fed with the host's world as plain inputs each frame; the guest's acknowledgements and reports go in, spawns,
    /// clears, report results, the danger meter and the score go out; at the limit <see cref="Escalation"/> sends a real threat;
    /// correct reports pay DOS coins (switch 2). The host never renders an anomaly and changes nothing in its world for one.
    /// </summary>
    internal sealed class AnomalyHost
    {
        static readonly AccessTools.FieldRef<DoorTrigger, bool> DoorOpened = AccessTools.FieldRefAccess<DoorTrigger, bool>("amOpend");

        readonly Func<AnomalySettings> settings;
        readonly Func<bool> cuesForHacker;
        readonly HostToasts toasts;
        readonly Queue<IMessage> inbox = new Queue<IMessage>();
        readonly List<AnomalyEvent> events = new List<AnomalyEvent>();
        readonly AnomalyWorld world = new AnomalyWorld();
        readonly RateGate dangerGate = new RateGate(4f);
        readonly Dictionary<string, DoorTrigger> doorOf = new Dictionary<string, DoorTrigger>();
        readonly Dictionary<int, string> switchArea = new Dictionary<int, string>();
        readonly HashSet<string> blocked = new HashSet<string>();
        /// <summary>The run's time: stands still while the host is paused or the operator cannot see (review M-1).</summary>
        readonly RunClock clock = new RunClock(MpSession.Now);
        AnomalyCatalog catalog;
        AnomalyRun run;
        bool consoleOn;
        bool needSnapshot = true;
        bool scored;
        bool wasLive;
        float lastMeter = -1f;
        DangerStage lastStage;
        bool lastHolding;
        DangerStage cueStage;
        float blockedAt = -10f;

        public AnomalyHost(Func<AnomalySettings> settings, Func<bool> cuesForHacker, HostToasts toasts)
        {
            this.settings = settings;
            this.cuesForHacker = cuesForHacker;
            this.toasts = toasts;
        }

        public AnomalyRun Run { get { return run; } }
        public bool ConsoleOn { get { return consoleOn; } }
        /// <summary>Smoke: no spawns of the scheduler (forced spawns only).</summary>
        public bool SchedulerOff;
        public int Spawned { get; private set; }
        public int Reports { get; private set; }
        public int CoinsPaid { get; private set; }
        public int Escalations { get; private set; }
        public EscalationThreat LastThreat { get; private set; }
        public string LastThreatDetail { get; private set; }
        public int DangerSent { get; private set; }
        public int SnapshotsSent { get; private set; }
        public ScoreCard LastScore { get; private set; }
        public ReportOutcome LastOutcome { get; private set; }
        public int Cues { get; private set; }

        public void OnGuestReady() { needSnapshot = true; }

        public void Handle(IMessage msg)
        {
            if ((msg.Type == MsgType.AnomalyReport || msg.Type == MsgType.AnomalyAck) && inbox.Count < 64) inbox.Enqueue(msg);
        }

        HostWorldSync lastSync;

        public void Update(MpSession s, HostWorldSync sync, OperatorHost oh)
        {
            lastSync = sync;
            bool operatorMode = s.Role == Core.Protocol.Role.Host && s.Host != null && s.Mode == ModeId.Operator;
            bool live = operatorMode && GameBridge.Phase == GamePhase.Live && sync.HasWorld;
            if (!live)
            {
                clock.Advance(MpSession.Now, false);
                if (wasLive) EndOfWorld(s, oh, "the host left the game");
                wasLive = false;
                Answer(s, false);
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                StartRun();
            }
            bool guestReady = s.Host.HasGuest && s.Host.GuestReady;
            bool paused = Paused;
            // the operator cannot see, or the hacker sits in the pause menu: nothing ages, spawns, times out or escalates
            bool canPlay = guestReady && !paused;
            clock.Advance(MpSession.Now, canPlay && run != null && !scored && !oh.Threats.HostDied);
            if (guestReady && needSnapshot) SendSnapshot(s);
            if (run == null)
            {
                Answer(s, false);
                return;
            }
            if (oh.Threats.HostDied && !scored)
            {
                Score(s, ThreatText.KillBanner(oh.Threats.KillReason) ?? "the end of the run");
                return;
            }
            if (scored)
            {
                Answer(s, false);
                return;
            }
            ReadWorld(sync);
            Answer(s, canPlay);
            if (!canPlay) return;
            events.Clear();
            world.ConsoleOn = consoleOn && !SchedulerOff;
            run.Tick(world, events);
            Flush(s);
            Escalate(s);
            SendDanger(s);
            Cue();
        }

        /// <summary>The host's game is paused (the game's pause menu sets the time scale to 0, the phase stays Live).</summary>
        public bool Paused
        {
            get
            {
                try
                {
                    return GameManager.PauseManager != null && GameManager.PauseManager.Paused;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>The run's clock (smoke: a pause stands it still).</summary>
        public double RunNow { get { return clock.Now; } }

        void StartRun()
        {
            AnomalySettings st = settings();
            run = null;
            scored = false;
            consoleOn = false;
            needSnapshot = true;
            lastMeter = -1f;
            cueStage = DangerStage.Calm;
            doorOf.Clear();
            switchArea.Clear();
            Escalation.Reset();
            if (st == null || !st.On) return;
            catalog = AnomalyCatalog.Default();
            run = new AnomalyRun(st, catalog, Environment.TickCount);
            MpLog.Info("anomalies: a new run (" + st.Describe() + ", " + catalog.Targets.Count + " targets)");
        }

        void EndOfWorld(MpSession s, OperatorHost oh, string reason)
        {
            if (run != null && !scored) Score(s, reason);
            run = null;
            consoleOn = false;
        }

        /// <summary>The run's end: what is still active is missed; both see the card (switch 3).</summary>
        void Score(MpSession s, string reason)
        {
            scored = true;
            events.Clear();
            ScoreCard card = run.End(reason, clock.Now, events);
            Flush(s);
            LastScore = card;
            MpLog.Info("anomalies: run over (" + reason + "): " + card.Found + " found, " + card.Missed + " missed, " + card.FalseReports + " false, "
                + card.Escalations + " escalations, " + card.Points + " points, grade " + card.Grade);
            if (!run.Settings.ShowScore) return;
            if (s.Host != null) s.Host.Send(new AnomalyScoreMsg { Card = card });
            toasts.ShowScore(card);
        }

        void SendSnapshot(MpSession s)
        {
            AnomalySnapshotMsg m = run != null ? run.Snapshot(clock.Now) : new AnomalySnapshotMsg { Settings = (settings() ?? new AnomalySettings()).Clone() };
            if (!s.Host.Send(m)) return;
            needSnapshot = false;
            SnapshotsSent++;
            lastMeter = -1f;
        }

        // ---- the world as inputs

        void ReadWorld(HostWorldSync sync)
        {
            WorldState w = sync.Current;
            world.Now = clock.Now;
            world.Live = true;
            world.Hour = w.HasClock ? w.Hour : 10;
            world.Minute = w.HasClock ? w.Minute : 0;
            world.Locked = EnemyManager.State == ENEMY_STATE.LOCKED;
            world.ThreatRunning = EnemyManager.State != ENEMY_STATE.IDLE && !world.Locked;
            world.PowerOn = EnvironmentManager.PowerState == POWER_STATE.ON;
            if (switchArea.Count != sync.Objects.Lights.Count) MapSwitches(sync);
            world.AreaLit = area => Lit(area, w);
            if (Time.realtimeSinceStartup - blockedAt > 0.5f) ReadBlocked();
            world.FigureBlocked = area => blocked.Contains(area);
            world.DoorClosed = DoorClosed;
        }

        void MapSwitches(HostWorldSync sync)
        {
            switchArea.Clear();
            List<Rooms.Volume> vols = Rooms.ReadVolumes();
            foreach (KeyValuePair<int, LightTrigger> kv in sync.Objects.Lights)
            {
                if (kv.Value == null) continue;
                PLAYER_LOCATION l = Rooms.LocationOf(kv.Value.transform.position, vols);
                switchArea[kv.Key] = l == PLAYER_LOCATION.BATH_ROOM ? "bathroom" : "apartment";
            }
        }

        /// <summary>Lit in the host's world: the apartment and bathroom need the power and one of their switches on, corridor 8 the power.</summary>
        bool Lit(string area, WorldState w)
        {
            bool power = EnvironmentManager.PowerState == POWER_STATE.ON;
            if (area == "hall8") return power;
            if (area != "apartment" && area != "bathroom") return true;
            if (!power) return false;
            foreach (KeyValuePair<int, string> kv in switchArea)
            {
                bool on;
                if (kv.Value == area && w.Lights.TryGetValue(kv.Key, out on) && on) return true;
            }
            return false;
        }

        /// <summary>Where a Figure must not stand: the hacker's area, and the areas of threat actors in sight (R59).</summary>
        void ReadBlocked()
        {
            blockedAt = Time.realtimeSinceStartup;
            blocked.Clear();
            Camera main;
            if (CameraManager.Get(CAMERA_ID.MAIN, out main) && main != null)
            {
                Vector3 p = roamController.Ins != null ? roamController.Ins.transform.position : main.transform.position;
                BuildingArea a = BuildingModel.AreaAt(p.x, p.y, p.z) ?? BuildingModel.AreaOfLocation((byte)StateManager.PlayerLocation, p.y);
                if (a != null) blocked.Add(a.Id);
                if (a != null && (a.Id == "apartment" || a.Id == "bathroom")) blocked.Add(a.Id == "apartment" ? "bathroom" : "apartment");
            }
            ThreatActorsHost actors = Plugin.Instance.ActorsHost;
            if (actors == null) return;
            foreach (ActorDef d in actors.Registry.All)
            {
                if (d.Root == null || !d.Root.gameObject.activeInHierarchy || d.Local) continue;
                bool shown = false;
                foreach (Renderer r in d.Renderers) if (r != null && r.enabled && r.gameObject.activeInHierarchy) shown = true;
                if (!shown) continue;
                Vector3 p = d.Root.position;
                BuildingArea a = BuildingModel.AreaAt(p.x, p.y, p.z);
                if (a != null) blocked.Add(a.Id);
            }
        }

        bool DoorClosed(string key)
        {
            DoorTrigger d;
            if (!doorOf.TryGetValue(key, out d))
            {
                AnomalyTarget t = catalog != null ? catalog.Get(key) : null;
                d = t != null ? AnomalyStage.DoorOf(PropResolver.Find(t.Path)) : null;
                doorOf[key] = d;
            }
            return d == null || !DoorOpened(d);
        }

        // ---- messages in

        void Answer(MpSession s, bool canPlay)
        {
            while (inbox.Count > 0)
            {
                IMessage m = inbox.Dequeue();
                var ack = m as AnomalyAckMsg;
                if (ack != null)
                {
                    if (ack.Kind == AckKind.ConsoleOn)
                    {
                        if (!consoleOn && run != null) MpLog.Info("anomalies: the operator's console is on; the grace period starts");
                        consoleOn = true;
                        continue;
                    }
                    if (run == null) continue;
                    events.Clear();
                    run.Ack(ack.Id, ack.Kind, clock.Now, events);
                    if (ack.Kind == AckKind.Failed) MpLog.Info("anomalies: #" + ack.Id + " voided, the guest could not render it (" + ack.Reason + ")");
                    Flush(s);
                    continue;
                }
                var rep = m as AnomalyReportMsg;
                if (rep != null) Report(s, rep, canPlay);
            }
        }

        void Report(MpSession s, AnomalyReportMsg r, bool canPlay)
        {
            Reports++;
            double now = clock.Now;
            bool locked = EnemyManager.State == ENEMY_STATE.LOCKED;
            var res = new AnomalyReportResultMsg { ReportId = r.ReportId };
            if (run == null)
            {
                res.Outcome = settings() != null && settings().On && GameBridge.Phase != GamePhase.Live ? ReportOutcome.NotLive : ReportOutcome.Disabled;
                s.Host.Send(res);
                return;
            }
            events.Clear();
            ReportVerdict v = run.Report(r, canPlay && !locked && !scored, now, events);
            Flush(s);
            res.Outcome = v.Outcome;
            res.AnomalyId = v.Match != null ? v.Match.Info.Id : 0u;
            res.LockSeconds = v.LockSeconds;
            LastOutcome = v.Outcome;
            int coins = AnomalyRewards.CoinsFor(run.Settings, v.Outcome, GameBridge.Phase == GamePhase.Live, locked);
            if (coins > 0)
            {
                try
                {
                    CurrencyManager.AddCurrency(coins);
                    res.CoinsPaid = coins;
                    CoinsPaid += coins;
                    toasts.Show("+" + coins + " DOS from the operator");
                }
                catch (Exception e)
                {
                    MpLog.Warn("anomalies: could not pay the coins: " + e.Message);
                }
            }
            MpLog.Info("anomalies: report #" + r.ReportId + " " + r.Kind + " on '" + r.Camera + "' / " + r.Area + ": " + v.Outcome
                + (v.Match != null ? " (#" + v.Match.Info.Id + ")" : "") + (v.LockSeconds > 0 ? ", lock " + v.LockSeconds.ToString("0.0") + " s" : "") + (res.CoinsPaid > 0 ? ", +" + res.CoinsPaid + " DOS" : ""));
            s.Host.Send(res);
        }

        // ---- messages out

        void Flush(MpSession s)
        {
            foreach (AnomalyEvent e in events)
            {
                if (e.IsSpawn)
                {
                    Spawned++;
                    MpLog.Info("anomalies: #" + e.Spawn.Id + " " + e.Spawn.Type + (AnomalyVariant.Name(e.Spawn.Type, e.Spawn.Variant).Length > 0 ? " (" + AnomalyVariant.Name(e.Spawn.Type, e.Spawn.Variant) + ")" : "")
                        + " on " + e.Spawn.Target + (e.Spawn.Extra.Length > 0 ? " / " + e.Spawn.Extra : "") + " in " + e.Spawn.Area);
                    s.Host.Send(new AnomalySpawnMsg { Info = e.Spawn });
                }
                else
                {
                    if (e.Cause == ClearCause.Void && run != null && run.LastClearReason != null) MpLog.Info("anomalies: #" + e.ClearId + " void: " + run.LastClearReason);
                    s.Host.Send(new AnomalyClearMsg { Id = e.ClearId, Cause = e.Cause });
                }
            }
            events.Clear();
        }

        void SendDanger(MpSession s)
        {
            float m = Mathf.Round(Mathf.Min(100f, run.Danger.Value) * 100f) / 100f;
            DangerStage st = run.Danger.Stage;
            bool holding = run.Planner.Holding && st == DangerStage.Limit;
            if (Mathf.Abs(m - lastMeter) < 0.005f && st == lastStage && holding == lastHolding) return;
            if (!dangerGate.Due(Time.realtimeSinceStartup)) return;
            if (!s.Host.Send(new DangerStateMsg { Meter = m, Stage = st, Holding = holding })) return;
            DangerSent++;
            lastMeter = m;
            lastStage = st;
            lastHolding = holding;
        }

        void Escalate(MpSession s)
        {
            if (Cheats.CheatCenter.NoThreats) return; // the cheat pauses every threat scheduler, ours too: the limit waits
            double now = clock.Now;
            EscalationThreat t = run.Planner.Tick(now, run.Danger.Stage == DangerStage.Limit, Escalation.ReadGates());
            if (t == EscalationThreat.None) return;
            if (!SendThreat(s, t)) run.Planner.Failed(now);
        }

        /// <summary>Sends <paramref name="t"/> at the hacker; when it went out the run resets (smoke: the hitman rung directly).</summary>
        public bool SendThreat(MpSession s, EscalationThreat t)
        {
            if (run == null) return false;
            double now = clock.Now;
            string detail;
            bool ok = Escalation.Fire(t, out detail);
            LastThreat = t;
            LastThreatDetail = detail;
            MpLog.Info("anomalies: the danger limit sends " + t + (ok ? "" : " - FAILED") + " (" + detail + ")");
            if (!ok) return false;
            Escalations++;
            events.Clear();
            run.Escalated(now, events);
            Flush(s);
            lastMeter = -1f;
            return true;
        }

        /// <summary>The hacker's cue at the High stage: a small toast, nothing in the world (R57).</summary>
        void Cue()
        {
            DangerStage st = run.Danger.Stage;
            if (st >= DangerStage.High && cueStage < DangerStage.High && cuesForHacker())
            {
                Cues++;
                toasts.ShowCue("The operator's cameras are acting up");
            }
            cueStage = st;
        }

        // ---- smoke hooks

        /// <summary>A forced spawn (smoke): type, variant, target key, extra (spot or source camera).</summary>
        public AnomalyInfo Force(MpSession s, AnomalyType type, byte variant, string target, string extra)
        {
            if (run == null) return null;
            events.Clear();
            AnomalyInfo a = run.Force(type, variant, target, extra, Environment.TickCount, clock.Now, events);
            Flush(s);
            return a;
        }

        /// <summary>
        /// The "spawn an anomaly" cheat: one anomaly now, picked by the scheduler from the host's world as it is (its timing,
        /// spacing and quiet times are skipped; where it may go is not). The detail stays vague: the log is shared, and the
        /// operator should still have to find it.
        /// </summary>
        public bool CheatSpawn(MpSession s, out string detail)
        {
            detail = null;
            if (run == null || lastSync == null || scored)
            {
                detail = "no anomaly run";
                return false;
            }
            if (!consoleOn || s.Host == null || !s.Host.HasGuest || !s.Host.GuestReady)
            {
                detail = "the operator's console is not on";
                return false;
            }
            ReadWorld(lastSync);
            world.ConsoleOn = true;
            events.Clear();
            AnomalyInfo a = run.SpawnNow(world, events);
            Flush(s);
            if (a == null)
            {
                detail = "nothing fits right now";
                return false;
            }
            return true;
        }

        /// <summary>Smoke: every active anomaly gets <paramref name="seconds"/> of visible age.</summary>
        public void ForceAge(double seconds)
        {
            if (run == null) return;
            foreach (ActiveAnomaly a in run.Active) a.VisibleAge = seconds;
        }

        /// <summary>Smoke: clear every active anomaly as void (between steps) and forget the lock and the cooldown.</summary>
        public void ClearAll(MpSession s)
        {
            if (run == null) return;
            events.Clear();
            foreach (ActiveAnomaly a in new List<ActiveAnomaly>(run.Active)) events.Add(AnomalyEvent.Cleared(a.Info.Id, ClearCause.Void));
            foreach (AnomalyEvent e in events) run.Active.Remove(run.Find(e.ClearId));
            Flush(s);
            run.Validator.Reset();
            run.Planner.ClearCooldown();
            run.Danger.Reset();
            needSnapshot = true; // the guest's board drops its lock and anomalies too
        }

        /// <summary>Smoke: switch 1 changed between steps (the run takes its settings at the start of the night).</summary>
        public void SetReportsClear(bool on)
        {
            if (run != null) run.Settings.ReportsClear = on;
        }

        public void SetCoins(int coins)
        {
            if (run != null) run.Settings.CoinsPerReport = coins;
        }
    }
}
