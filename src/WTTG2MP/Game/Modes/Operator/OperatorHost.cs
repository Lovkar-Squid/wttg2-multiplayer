using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Patches.Threats;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// Host side of mode E (plan M3): answers the operator's requests (validated against the host's own world, then
    /// applied through the game's own methods, so the M2 mirror carries the result back), keeps the operator state
    /// (placed motion sensors, police scanner, hack, warning, remote actions on/off) and forwards threat events and
    /// sensor trips, and the hacker's PC (<see cref="PcIntelHost"/>). Every applied request shows a toast; a ping shows a
    /// warning with a sound.
    /// </summary>
    internal sealed class OperatorHost
    {
        /// <summary>How long the police scanner's warning stays on the operator's banner.</summary>
        const float PoliceWarningSeconds = 60f;

        static readonly AccessTools.FieldRef<MotionSensorManager, List<MotionSensorObject>> OwnedSensors =
            AccessTools.FieldRefAccess<MotionSensorManager, List<MotionSensorObject>>("currentlyOwnedMotionSensors");
        internal static readonly AccessTools.FieldRef<PowerBehaviour, bool> FireWindowActive =
            AccessTools.FieldRefAccess<PowerBehaviour, bool>("fireWindowActive");

        readonly RequestValidator validator = new RequestValidator();
        readonly OperatorStateSender sender = new OperatorStateSender();
        readonly OperatorState state = new OperatorState();
        readonly TripDebouncer trips = new TripDebouncer();
        readonly ThreatTracker threats = new ThreatTracker();
        readonly ThreatWatchdog watchdog = new ThreatWatchdog();
        float watchdogNext;
        readonly PcIntelHost pc = new PcIntelHost();
        readonly List<ThreatEvent> reconciled = new List<ThreatEvent>();
        bool needThreatSnapshot = true;
        readonly Queue<RequestMsg> inbox = new Queue<RequestMsg>();
        readonly Func<bool> remoteAllowed;
        readonly HostToasts toasts;
        Dictionary<int, string> lightLabels = new Dictionary<int, string>();
        bool wasLive;
        float policeWarningAt = -1000f;

        public int Applied { get; private set; }
        public int Rejected { get; private set; }
        public int ThreatEventsSent { get; private set; }
        public int TripsSent { get; private set; }
        public int Pings { get; private set; }
        public int Knocks { get; private set; }
        public RequestReason LastReason { get; private set; }
        public RemoteAction LastAction { get; private set; }
        public OperatorState State { get { return state; } }
        /// <summary>The threats running in the host's world (M4), as the operator is told.</summary>
        public ThreatTracker Threats { get { return threats; } }
        public int ThreatSnapshotsSent { get; private set; }
        public RequestValidator Validator { get { return validator; } }
        /// <summary>The operator intel: the hacker's PC as the operator is told.</summary>
        public PcIntelHost Pc { get { return pc; } }

        public OperatorHost(Func<bool> remoteAllowed, HostToasts toasts)
        {
            this.remoteAllowed = remoteAllowed;
            this.toasts = toasts;
        }

        /// <summary>The guest's world is live (also after a resume): send the whole operator state again.</summary>
        public void OnGuestReady()
        {
            sender.RequestFull();
            pc.OnGuestReady();
            needThreatSnapshot = true;
        }

        public void Handle(IMessage msg)
        {
            var r = msg as RequestMsg;
            if (r != null && inbox.Count < 32) inbox.Enqueue(r);
        }

        public void Update(MpSession s, HostWorldSync sync)
        {
            // the threat tracker, the watchdog and the PC read run in every own world of a session (mode D: both sides); the sends need a mirroring guest (R123)
            bool live = s.Active && s.OwnsWorld && GameBridge.Phase == GamePhase.Live && sync.HasWorld;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    sender.Reset();
                    validator.Reset();
                    trips.Clear();
                    lightLabels.Clear();
                    threats.Reset();
                    pc.Reset();
                    needThreatSnapshot = true;
                }
                OperatorFeed.Clear();
                AnswerAll(s, RequestReason.NotLive);
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                policeWarningAt = -1000f;
                OperatorFeed.Clear();
            }
            if (lightLabels.Count != sync.Objects.Lights.Count) lightLabels = Rooms.LightLabels(sync.Objects.Lights);
            bool operatorMode = s.Mode == ModeId.Operator;
            // mode B (M7): the director's console is the operator console (cameras, map, PC, sensors, threat events), no remote actions
            bool directorMode = s.Mode == ModeId.Director;
            // mode A: the guard's hacker feed is made from the same operator and PC states (plan M5)
            bool feedMode = operatorMode || directorMode || s.Mode == ModeId.Guard;
            bool guestReady = s.SendsWorld && s.Host.HasGuest && s.Host.GuestReady;

            // mode A (M6): the guard gets the threat events too (the host's death ends the guard's game; the guard-down console's log)
            bool threatSend = feedMode && guestReady;
            if (threatSend && needThreatSnapshot) SendThreatSnapshot(s);
            while (OperatorFeed.Threats.Count > 0) Report(s, OperatorFeed.Threats.Dequeue(), threatSend);
            reconciled.Clear();
            threats.Reconcile(sync.Current.EnemyState, MpSession.Now, reconciled);
            foreach (ThreatEvent e in reconciled) Send(s, e, threatSend, "reconciled with the enemy mutex");
            if (reconciled.Count > 0) watchdog.Progress(MpSession.Now);
            if (Time.realtimeSinceStartup >= watchdogNext)
            {
                watchdogNext = Time.realtimeSinceStartup + 1f;
                Watch(s, sync, threatSend);
            }

            ReadState();
            // The state goes before the trips, so the console already knows a sensor placed this frame when it trips.
            if (feedMode && guestReady) sender.Update(state, m => s.Host.Send(m));
            pc.Update(s, feedMode && guestReady);
            while (OperatorFeed.Trips.Count > 0)
            {
                MotionSensorObject m = OperatorFeed.Trips.Dequeue();
                if (m == null || !trips.ShouldReport(m.GetInstanceID(), MpSession.Now)) continue;
                int slot = SlotOf(m);
                MpLog.Info("motion sensor " + slot + " tripped in " + m.Location);
                if ((operatorMode || directorMode) && guestReady && s.Host.Send(new MotionSensorTrippedMsg { Slot = (byte)Mathf.Clamp(slot, 0, 255), Location = (byte)m.Location })) TripsSent++;
            }

            if (s.SendsWorld) while (inbox.Count > 0) Answer(s, sync, inbox.Dequeue(), operatorMode);
            else inbox.Clear();
        }

        /// <summary>The host's threat watchdog (the smoke shortens its limit).</summary>
        public ThreatWatchdog Watchdog { get { return watchdog; } }

        public int WatchdogReleases { get; private set; }

        /// <summary>What the watchdog's last probe found behind the hold ("nothing" or the figure, light or wait; for the smoke).</summary>
        public string LastBacking { get; private set; }

        /// <summary>
        /// Once a second: a hold of the enemy mutex or the breaker lock-out with no threat in the world, nothing the game
        /// waits for and no threat event for <see cref="ThreatWatchdog.Limit"/> seconds is released, and the threats the
        /// console still shows end (the banner and the refusals follow the released state).
        /// </summary>
        void Watch(MpSession s, HostWorldSync sync, bool send)
        {
            byte enemy = sync.Current.EnemyState;
            bool lockedOut = EnvironmentManager.PowerBehaviour != null && EnvironmentManager.PowerBehaviour.LockedOut;
            if ((enemy == ThreatBoard.EnemyIdle || enemy == ThreatBoard.EnemyLocked) && !lockedOut)
            {
                watchdog.Reset();
                return;
            }
            // The probes (FindObjectsOfType per figure type) run only once a hold has lasted a while (review camfix L-7): until
            // then the timer runs as for a hold with nothing behind it, and a probe that finds something restarts it.
            bool probe = watchdog.StaleFor(MpSession.Now) >= Math.Min(60.0, watchdog.Limit * 0.5);
            if (probe) LastBacking = ThreatHold.Backing(EnemyManager.State) ?? "nothing";
            bool backed = probe && LastBacking != "nothing";
            if (!watchdog.Stale(enemy, lockedOut, backed, false, MpSession.Now)) return;
            string what = ThreatHold.Release();
            WatchdogReleases++;
            watchdog.Reset();
            MpLog.Warn("threat watchdog: nothing of the threat in the world and nothing waiting for " + watchdog.Limit.ToString("0") + " s; released " + what);
            foreach (ThreatStatus t in threats.Snapshot())
            {
                var e = new ThreatEvent { Kind = t.Kind, Phase = ThreatPhase.End };
                if (threats.Apply(e.Kind, e.Phase, ThreatStep.None, null)) Send(s, e, send, "released by the threat watchdog");
            }
        }

        /// <summary>A threat event from the postfixes: only news goes to the guest (the game calls some hooks twice).</summary>
        void Report(MpSession s, ThreatEvent e, bool send)
        {
            if (e.Kind == ThreatKind.Police && e.Phase == ThreatPhase.Warning) policeWarningAt = Time.realtimeSinceStartup;
            watchdog.Progress(MpSession.Now);
            if (!threats.Apply(e.Kind, e.Phase, e.Step, e.Detail)) return;
            Send(s, e, send, null);
        }

        void Send(MpSession s, ThreatEvent e, bool send, string why)
        {
            MpLog.Info("threat event: " + e.Kind + " " + e.Phase + (e.Step != ThreatStep.None ? " " + e.Step : "")
                + (string.IsNullOrEmpty(e.Detail) ? "" : " (" + e.Detail + ")") + (why != null ? " - " + why : ""));
            if (send && s.Host.Send(new ThreatEventMsg { Kind = e.Kind, Phase = e.Phase, Step = e.Step, Detail = e.Detail ?? "" })) ThreatEventsSent++;
        }

        void SendThreatSnapshot(MpSession s)
        {
            var m = new ThreatSnapshotMsg { HostDied = threats.HostDied, Killer = threats.Killer, Reason = threats.KillReason ?? "" };
            m.Running.AddRange(threats.Snapshot());
            if (!s.Host.Send(m)) return;
            needThreatSnapshot = false;
            ThreatSnapshotsSent++;
        }

        void AnswerAll(MpSession s, RequestReason why)
        {
            while (inbox.Count > 0)
            {
                RequestMsg r = inbox.Dequeue();
                if (s.Host != null) s.Host.Send(new RequestResultMsg { Id = r.Id, Action = r.Action, Reason = why });
            }
        }

        void ReadState()
        {
            state.RemoteActionsEnabled = remoteAllowed() && Plugin.Instance.Session.Mode != ModeId.Director;
            state.BeingHacked = StateManager.BeingHacked;
            state.OwnsPoliceScanner = InventoryManager.GetProductCount(HARDWARE_PRODUCTS.POLICE_SCANNER) > 0;
            state.PoliceWarning = Time.realtimeSinceStartup - policeWarningAt < PoliceWarningSeconds;
            state.Sensors.Clear();
            MotionSensorManager msm = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.MotionSensorManager : null;
            List<MotionSensorObject> owned = msm != null ? OwnedSensors(msm) : null;
            if (owned == null) return;
            for (int i = 0; i < owned.Count && state.Sensors.Count < OperatorState.MaxSensors; i++)
            {
                MotionSensorObject m = owned[i];
                if (m == null || !m.Placed) continue;
                Vector3 p = m.transform.position;
                state.Sensors.Add(new SensorInfo { Slot = (byte)i, Location = (byte)m.Location, X = p.x, Y = p.y, Z = p.z });
            }
        }

        static int SlotOf(MotionSensorObject m)
        {
            MotionSensorManager msm = GameManager.ManagerSlinger.MotionSensorManager;
            List<MotionSensorObject> owned = msm != null ? OwnedSensors(msm) : null;
            return owned != null ? owned.IndexOf(m) : -1;
        }

        void Answer(MpSession s, HostWorldSync sync, RequestMsg r, bool operatorMode)
        {
            double now = MpSession.Now;
            var ctx = new RequestContext
            {
                Live = true,
                OperatorMode = operatorMode,
                RemoteActionsEnabled = remoteAllowed(),
                BeingHacked = StateManager.BeingHacked,
            };
            RequestVerdict v = validator.Validate(r, sync.Observation, ctx, now);
            string what = Describe(r);
            if (v.Accepted)
            {
                try
                {
                    Apply(r, sync, s.PeerName);
                    validator.Commit(r.Action, now);
                }
                catch (Exception e)
                {
                    MpLog.Error("operator request " + r.Action + " failed: " + (e.InnerException ?? e));
                    v = RequestVerdict.No(RequestReason.Failed, null);
                }
            }
            LastAction = r.Action;
            LastReason = v.Reason;
            if (v.Accepted)
            {
                Applied++;
                MpLog.Info("operator request #" + r.Id + " applied: " + what);
                if (r.Action != RemoteAction.PingHacker) toasts.Show((s.PeerName ?? "Operator") + " (operator): " + what);
            }
            else
            {
                Rejected++;
                MpLog.Info("operator request #" + r.Id + " refused: " + what + ": " + RequestValidator.Describe(v.Reason) + (v.Detail != null ? " (" + v.Detail + ")" : ""));
            }
            s.Host.Send(new RequestResultMsg { Id = r.Id, Action = r.Action, Reason = v.Reason, Detail = v.Detail ?? "" });
        }

        string Describe(RequestMsg r)
        {
            if (r.Action != RemoteAction.ToggleLight) return RequestValidator.ActionText(r.Action);
            string label;
            return "switched the lights (" + (lightLabels.TryGetValue(r.Light, out label) ? label : "switch " + r.Light) + ")";
        }

        void Apply(RequestMsg r, HostWorldSync sync, string from)
        {
            switch (r.Action)
            {
                case RemoteAction.ToggleLight:
                    WorldObjects.ToggleLight(sync.Objects.Lights[r.Light]);
                    break;
                case RemoteAction.LockMainDoor:
                case RemoteAction.UnlockMainDoor:
                    WorldObjects.ToggleLock(sync.Objects.Doors[RequestValidator.MainDoor]);
                    break;
                case RemoteAction.CloseMainDoor:
                    sync.Objects.Doors[RequestValidator.MainDoor].ForceDoorClose();
                    break;
                case RemoteAction.BreakerOff:
                    EnvironmentManager.PowerBehaviour.ForcePowerOff();
                    // Disarm the random blackout the way the game does when it fires, or it cuts the power a second
                    // time while it is still off; SwitchPowerOn arms it again.
                    FireWindowActive(EnvironmentManager.PowerBehaviour) = false;
                    break;
                case RemoteAction.BreakerOn:
                    EnvironmentManager.PowerBehaviour.SwitchPowerOn();
                    break;
                case RemoteAction.FakeKnock:
                    Knock();
                    Knocks++;
                    break;
                case RemoteAction.PingHacker:
                    Pings++;
                    toasts.ShowPing(from ?? "Operator", r.Text);
                    if (LookUp.SoundLookUp != null && GameManager.AudioSlinger != null) GameManager.AudioSlinger.PlaySound(LookUp.SoundLookUp.CantBuyItem);
                    break;
            }
        }

        /// <summary>Three bangs on the main door, played where the door is (both worlds play it).</summary>
        public static void Knock()
        {
            DoorTrigger d = LookUp.Doors != null ? LookUp.Doors.MainDoor : null;
            if (d == null || d.AudioHub == null || LookUp.SoundLookUp == null) throw new InvalidOperationException("no main door to knock on");
            AudioFileDefinition bang = LookUp.SoundLookUp.LoudDoorBang;
            d.AudioHub.PlaySound(bang);
            d.AudioHub.PlaySoundCustomDelay(bang, 0.45f);
            d.AudioHub.PlaySoundCustomDelay(bang, 0.9f);
        }
    }
}
