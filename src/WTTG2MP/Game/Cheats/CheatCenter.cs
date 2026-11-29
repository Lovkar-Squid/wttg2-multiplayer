using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Cheats
{
    /// <summary>
    /// Cheats for both players (decisions "Cheats"). The host has the authority: its own panel's cheats and the guest's
    /// requests go through the same <see cref="CheatValidator"/> and run through the game's own managers
    /// (<see cref="CheatActions"/>) in the host's world only; the guest's world stays a mirror and gets the result through
    /// the mirror like any other change. Every cheat that ran goes to both players' logs. In single player (no session) the
    /// config entry Cheats/AllowInSinglePlayer turns them on for the local player.
    /// </summary>
    internal sealed class CheatCenter
    {
        readonly MpConfig cfg;
        readonly MpSession session;
        readonly HostToasts toasts;
        readonly CheatValidator validator = new CheatValidator();
        readonly CheatTracker tracker = new CheatTracker();
        readonly CheatHistory history = new CheatHistory();
        readonly Queue<CheatRequestMsg> inbox = new Queue<CheatRequestMsg>();
        bool wasLive;
        bool sentEnabled, sentNoThreats, stateSent;
        bool guestEnabled, guestNoThreats;
        WelcomeMsg seenWelcome;

        /// <summary>The host's "no threats" switch (read by the scheduler prefixes; off again when the world ends).</summary>
        public static bool NoThreats { get; private set; }

        /// <summary>
        /// Mode B "director only" (plan M7 Q2): the same hold of the game's own threats as "no threats", under its own flag, for the
        /// whole run while the director is there (set every frame by the director's host).
        /// </summary>
        public static bool DirectorHold { get; set; }

        /// <summary>The game's own threats are held by either switch.</summary>
        public static bool Held { get { return NoThreats || DirectorHold; } }

        /// <summary>The operator console's log (set by the plugin), so a cheat also shows there.</summary>
        public Action<string> OperatorLog;
        /// <summary>The anomaly run (host), for the two anomaly cheats.</summary>
        public Func<Modes.Operator.Anomalies.AnomalyHost> Anomalies;

        public CheatHistory History { get { return history; } }
        /// <summary>The last answer to this player's own cheat (a refusal, or what it did), for the panels.</summary>
        public string LastAnswer { get; private set; }
        public bool LastAnswerOk { get; private set; }
        public float LastAnswerAt { get; private set; } = -100f;
        public int Ran { get; private set; }
        public int Refused { get; private set; }

        public CheatCenter(MpConfig cfg, MpSession session, HostToasts toasts)
        {
            this.cfg = cfg;
            this.session = session;
            this.toasts = toasts;
        }

        /// <summary>This player may use cheats now (the host's session switch, the guest's copy of it, or single player).</summary>
        public bool Enabled
        {
            get
            {
                if (session.IsHosting) return session.Host.Cheats;
                if (session.Role == Role.Guest && session.Guest != null) return guestEnabled;
                return !session.Active && cfg.SinglePlayerCheats.Value;
            }
        }

        /// <summary>"No threats" as this player knows it (the guest's copy comes with the cheat state).</summary>
        public bool NoThreatsShown { get { return session.Role == Role.Guest ? guestNoThreats : NoThreats; } }

        /// <summary>Cheats run here (host or single player), not as requests.</summary>
        public bool Local { get { return session.Role != Role.Guest; } }

        public CheatUser LocalUser
        {
            get
            {
                if (session.Role == Role.Guest) return session.Mode == ModeId.Operator ? CheatUser.Operator : CheatUser.Guest;
                return session.IsHosting ? CheatUser.Hacker : CheatUser.Player;
            }
        }

        /// <summary>The anomaly cheats apply (the host runs "Operator + anomalies").</summary>
        public bool AnomaliesOn
        {
            get
            {
                if (session.Role == Role.Guest) return session.Mode == ModeId.Operator && Plugin.Instance.OperatorGuest.Anomalies.On;
                Modes.Operator.Anomalies.AnomalyHost a = Anomalies != null ? Anomalies() : null;
                return session.IsHosting && session.Mode == ModeId.Operator && a != null && a.Run != null;
            }
        }

        /// <summary>A guest's request of this cheat waits for its answer (the button shows "…").</summary>
        public bool Waiting(CheatId id) { return session.Role == Role.Guest && tracker.IsOpen(id); }

        /// <summary>Uses a cheat: runs it here on the host (or in single player), or asks the host.</summary>
        public void Use(CheatId id, int amount)
        {
            if (Local)
            {
                Run(id, amount, LocalUser, 0, true);
                return;
            }
            if (!session.IsGuestActive || session.Guest == null || !session.Guest.IsConnected)
            {
                Answer(CheatValidator.Refusal(id, CheatReason.NoAnswer, "not connected"), false);
                return;
            }
            if (tracker.IsOpen(id)) return;
            CheatRequestMsg r = tracker.Create(id, amount, MpSession.Now);
            if (!session.Guest.Send(r))
            {
                tracker.Match(new CheatResultMsg { Id = r.Id });
                Answer(CheatValidator.Refusal(id, CheatReason.NoAnswer, "not connected"), false);
                return;
            }
            MpLog.Info("cheat request #" + r.Id + ": " + id + (amount != 0 ? " " + amount : ""));
        }

        public void Handle(IMessage msg)
        {
            switch (msg.Type)
            {
                case MsgType.CheatRequest:
                    if (session.Role == Role.Host && inbox.Count < 32) inbox.Enqueue((CheatRequestMsg)msg);
                    break;
                case MsgType.CheatState:
                    if (session.Role != Role.Guest) break;
                    var st = (CheatStateMsg)msg;
                    if (st.Enabled != guestEnabled) MpLog.Info("cheats: the host turned cheats " + (st.Enabled ? "on" : "off"));
                    guestEnabled = st.Enabled;
                    guestNoThreats = st.NoThreats;
                    break;
                case MsgType.CheatResult:
                    if (session.Role != Role.Guest) break;
                    var res = (CheatResultMsg)msg;
                    CheatRequestMsg req = tracker.Match(res);
                    if (req == null) break;
                    if (res.Accepted) Answer(CheatText.What(req.Cheat, req.Amount) + (string.IsNullOrEmpty(res.Detail) ? "" : " (" + res.Detail + ")"), true);
                    else
                    {
                        Refused++;
                        Answer(CheatValidator.Refusal(req.Cheat, res.Reason, res.Detail), false);
                        MpLog.Info("cheat request #" + res.Id + " refused: " + CheatValidator.Refusal(req.Cheat, res.Reason, res.Detail));
                    }
                    break;
                case MsgType.CheatEvent:
                    if (session.Role != Role.Guest) break;
                    var e = (CheatEventMsg)msg;
                    Note(e.Line);
                    break;
            }
        }

        public void OnGuestReady()
        {
            stateSent = false;
        }

        public void Update()
        {
            bool live = GameBridge.Phase == GamePhase.Live;
            if (!live && wasLive) EndOfWorld();
            wasLive = live;
            if (NoThreats && live && !GuestMirrorWorld) CheatActions.HoldTimers(true, true);
            // a guest takes the host's switch from every Welcome (a new join or a resume), later from the CheatState messages
            WelcomeMsg w = session.Role == Role.Guest && session.Guest != null ? session.Guest.Welcome : null;
            if (w != null && !ReferenceEquals(w, seenWelcome))
            {
                seenWelcome = w;
                guestEnabled = w.Cheats;
                if (!w.Resumed) guestNoThreats = false;
            }

            if (session.IsHosting)
            {
                // the switch follows the lobby on the title; it locks while the host's game runs (like the anomaly settings)
                bool lobbySwitch = Plugin.Instance.HostCheatsNow;
                if (!live && session.Host.Cheats != lobbySwitch) session.Host.Cheats = lobbySwitch;
                SendState();
                while (inbox.Count > 0)
                {
                    CheatRequestMsg r = inbox.Dequeue();
                    CheatUser by = session.Mode == ModeId.Operator ? CheatUser.Operator : CheatUser.Guest;
                    CheatVerdict v = Run(r.Cheat, r.Amount, by, r.Id, false);
                    session.Host.Send(new CheatResultMsg { Id = r.Id, Cheat = r.Cheat, Reason = v.Reason, Detail = v.Detail ?? "" });
                }
            }
            else
            {
                inbox.Clear();
                stateSent = false;
            }
            // wherever cheats stop (single player turned off, or hosting began mid-game with the host's switch off), "no
            // threats" must not keep the timers frozen behind a greyed panel; the host's switch is locked while live (review L-1)
            if (NoThreats && !Enabled && session.Role != Role.Guest) SetNoThreats(false, "cheats are off");
            if (session.Role == Role.Guest)
            {
                foreach (CheatRequestMsg r in tracker.Expire(MpSession.Now))
                    Answer(CheatValidator.Refusal(r.Cheat, CheatReason.NoAnswer, null), false);
            }
            else tracker.Clear();
            if (!session.Active && session.Role == Role.None)
            {
                guestEnabled = false;
                guestNoThreats = false;
            }
        }

        void EndOfWorld()
        {
            validator.Reset();
            if (NoThreats) SetNoThreats(false, "the game ended");
            CheatActions.Reset();
        }

        void SendState()
        {
            if (!session.Host.HasGuest)
            {
                stateSent = false;
                return;
            }
            bool en = session.Host.Cheats;
            if (stateSent && en == sentEnabled && NoThreats == sentNoThreats) return;
            if (!session.Host.Send(new CheatStateMsg { Enabled = en, NoThreats = NoThreats })) return;
            stateSent = true;
            sentEnabled = en;
            sentNoThreats = NoThreats;
        }

        /// <summary>Validates and runs a cheat on the host (or in single player). <paramref name="own"/>: this player's own panel.</summary>
        CheatVerdict Run(CheatId id, int amount, CheatUser by, ushort requestId, bool own)
        {
            double now = MpSession.Now;
            CheatVerdict v = validator.Validate(id, amount, ReadContext(), now);
            string detail = null;
            if (v.Accepted)
            {
                bool ok;
                try
                {
                    ok = id == CheatId.NoThreats ? SetNoThreats(amount != 0, null)
                        : id == CheatId.SpawnAnomaly || id == CheatId.ClearAnomalies ? RunAnomaly(id, out detail)
                        : CheatActions.Run(id, amount, out detail);
                }
                catch (Exception e)
                {
                    ok = false;
                    detail = (e.InnerException ?? e).Message;
                    MpLog.Error("cheat " + id + " failed: " + (e.InnerException ?? e));
                }
                if (ok) validator.Commit(id, now);
                else v = CheatVerdict.No(CheatReason.Failed, detail);
            }
            string who = by == CheatUser.Operator || by == CheatUser.Guest ? " request #" + requestId : "";
            if (!v.Accepted)
            {
                Refused++;
                MpLog.Info("cheat" + who + " refused: " + CheatValidator.Refusal(id, v.Reason, v.Detail));
                if (own) Answer(CheatValidator.Refusal(id, v.Reason, v.Detail), false);
                return v;
            }
            Ran++;
            string line = CheatText.Line(id, amount, by, detail);
            Note(line);
            if (own) Answer(CheatText.What(id, amount) + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"), true);
            if (session.IsHosting) session.Host.Send(new CheatEventMsg { Cheat = id, Amount = amount, By = by, Detail = detail ?? "" });
            return new CheatVerdict { Reason = CheatReason.Ok, Detail = detail };
        }

        /// <summary>A cheat line for this player: the mod log, the history, a toast on the hacker's screen, the console's log.</summary>
        void Note(string line)
        {
            MpLog.Info(line);
            history.Add(line);
            if (session.Role != Role.Guest) toasts.Show(line);
            else if (session.Mode == ModeId.Operator && OperatorLog != null) OperatorLog(line);
        }

        void Answer(string text, bool ok)
        {
            LastAnswer = text;
            LastAnswerOk = ok;
            LastAnswerAt = Time.unscaledTime;
        }

        bool SetNoThreats(bool on, string why)
        {
            if (NoThreats == on) return true;
            NoThreats = on;
            CheatActions.NoThreatsChanged(on);
            if (why != null) MpLog.Info("cheats: no threats off (" + why + ")");
            return true;
        }

        bool RunAnomaly(CheatId id, out string detail)
        {
            detail = null;
            Modes.Operator.Anomalies.AnomalyHost a = Anomalies != null ? Anomalies() : null;
            if (a == null || a.Run == null)
            {
                detail = "no anomaly run";
                return false;
            }
            if (id == CheatId.ClearAnomalies)
            {
                int n = a.Run.Active.Count;
                a.ClearAll(session);
                detail = n + " cleared";
                return true;
            }
            return a.CheatSpawn(session, out detail);
        }

        CheatContext ReadContext()
        {
            var c = new CheatContext();
            c.Enabled = Enabled;
            c.Live = GameBridge.Phase == GamePhase.Live && !GuestMirrorWorld;
            if (!c.Live) return c;
            try
            {
                c.Paused = GameManager.PauseManager != null && GameManager.PauseManager.Paused;
                c.NightOver = EnemyManager.State == ENEMY_STATE.LOCKED;
                c.MutexIdle = EnemyManager.State == ENEMY_STATE.IDLE;
                c.PowerOn = EnvironmentManager.PowerState == POWER_STATE.ON;
                c.LockedOut = EnvironmentManager.PowerBehaviour != null && EnvironmentManager.PowerBehaviour.LockedOut;
                c.BeingHacked = StateManager.BeingHacked;
                c.ThreatsActive = CheatActions.ThreatsActive();
                c.AnomaliesOn = AnomaliesOn;
                c.NoThreatsOn = NoThreats;
            }
            catch (Exception e)
            {
                MpLog.Warn("cheats: could not read the world: " + e.Message);
                c.Live = false;
            }
            return c;
        }

        static bool GuestMirrorWorld { get { return Plugin.Instance.GuestMirror.MirrorWorld; } }
    }
}
