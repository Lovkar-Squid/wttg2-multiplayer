using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Guard
{
    /// <summary>
    /// Host side of mode A's co-op threat rules (plan M6, decisions R97-R104): the host decides when a threat involves the guard
    /// (Core <see cref="CoopRules"/>) and sends a <see cref="VictimStartMsg"/>; the sequence runs on the guard's machine
    /// (<see cref="CoopGuest"/>) and the outcome comes back. The host keeps the enemy mutex and the lock-out authoritative and
    /// releases them when the guard's sequence ends. A guard death never ends the host's run unless the host's option says so,
    /// and never touches a save.
    /// - Cult: every spawn (normal or dark) rolls a target; for the guard the host skips its own spawn and names a definition
    ///   of the guard's place.
    /// - Hitman: while he searches the apartment the host watches the guard (exposed, lit or looking out too often = caught);
    ///   the guard at the peephole adds to his lock pick once per visit; a door the guard opens while he waits outside springs
    ///   the hallway ambush of the guard's place; doors armed with the hacker's jumps are held shut for the guard.
    /// - Breather: the guard arriving at the dead drop rolls the game's own breather roll on the host.
    /// </summary>
    internal sealed class CoopHost
    {
        /// <summary>A guard avatar older than this is not "in the world" (the guest stops sending while down).</summary>
        const double FreshAvatar = 2.0;
        /// <summary>A victim sequence without an outcome is released after this (the guest gives up at <see cref="GuardLife.DyingTimeout"/>).</summary>
        const double PendingTimeout = GuardLife.DyingTimeout + 20;

        static CoopHost ins;
        static readonly AccessTools.FieldRef<CultManager, CultSpawnDefinition[]> NormalSpawns =
            AccessTools.FieldRefAccess<CultManager, CultSpawnDefinition[]>("normalSpawns");
        static readonly AccessTools.FieldRef<CultManager, CultSpawnDefinition[]> DarkSpawns =
            AccessTools.FieldRefAccess<CultManager, CultSpawnDefinition[]>("darkSpawns");
        static readonly AccessTools.FieldRef<CultManager, Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>>> NormalLookUp =
            AccessTools.FieldRefAccess<CultManager, Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>>>("normalSpawnLookUp");
        static readonly AccessTools.FieldRef<CultManager, Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>>> DarkLookUp =
            AccessTools.FieldRefAccess<CultManager, Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>>>("darkSpawnLookUp");
        static readonly AccessTools.FieldRef<Timer, float> TimerDuration = AccessTools.FieldRefAccess<Timer, float>("duration");

        sealed class Pending
        {
            public ushort Seq;
            public CoopThreat Threat;
            public double At;
            public string What;
        }

        readonly HostToasts toasts;
        readonly GhostManager ghosts;
        readonly Func<CoopSettings> settingsNow;
        readonly System.Random rng = new System.Random();
        readonly HuntWatch hunt = new HuntWatch();
        readonly VisitLimits visit = new VisitLimits();
        CoopSettings settings = new CoopSettings();
        AvatarStateMsg guard;
        double guardAt = -100;
        GuardStatus guardStatus = GuardStatus.Alive;
        bool guardPeeking;
        Pending pending;
        ushort nextSeq = 1;
        bool outsideArmed, lockPicking, wasLive, runEnded, sendState = true;
        ENEMY_STATE lastEnemy = ENEMY_STATE.IDLE;
        CoopStateMsg lastSent;

        /// <summary>Mode A is hosted and live.</summary>
        public static bool Active { get; private set; }
        /// <summary>The smoke: the next cult spawn goes to the guard (true), to the hacker (false) or rolls (null).</summary>
        public static bool? ForceCultTarget;
        /// <summary>The smoke: the normal spawn the guard gets (an index of the game's list; -1 = a random one of the guard's place).</summary>
        public static int ForceCultIndex = -1;
        /// <summary>The smoke: the hacker's place for the held doors (the game sets PlayerLocation from its volumes every frame).</summary>
        public static PLAYER_LOCATION? ForceHackerLocation;
        /// <summary>The host's own breather roll for the guard is running (the patches know whose roll it is).</summary>
        public static bool GuardRoll { get; private set; }

        public CoopSettings Settings { get { return settings; } }
        public GuardStatus GuardSees { get { return guardStatus; } }
        public bool Hunting { get { return hunt.Active; } }
        public bool OutsideArmed { get { return outsideArmed; } }
        public bool LockPicking { get { return lockPicking; } }
        public CoopThreat? PendingThreat { get { return pending != null ? pending.Threat : (CoopThreat?)null; } }
        public int VictimsSent { get; private set; }
        public int GuardDeaths { get; private set; }
        public int GuardSurvivals { get; private set; }
        public int VictimFailures { get; private set; }
        public int CultToGuard { get; private set; }
        public int CultToHacker { get; private set; }
        public int LockPickDelays { get; private set; }
        /// <summary>The last lock pick delay: the seconds he had left before and after (for the smoke and the log).</summary>
        public string LastLockPickDelay { get; private set; }
        public int HuntsStarted { get; private set; }
        public int HeldShut { get; private set; }
        public int Ambushes { get; private set; }
        public int BreatherRolls { get; private set; }
        public int RunEndsByGuardDeath { get; private set; }
        public string LastOutcome { get; private set; }

        /// <summary>The host learned the guard is down (status or outcome): what the guard carried goes back (GuardHost).</summary>
        public Action GuardWentDown;

        public CoopHost(HostToasts toasts, GhostManager ghosts, Func<CoopSettings> settingsNow)
        {
            this.toasts = toasts;
            this.ghosts = ghosts;
            this.settingsNow = settingsNow;
            ins = this;
        }

        public void OnGuestReady() { sendState = true; }

        public void OnAvatar(AvatarStateMsg m)
        {
            guard = m;
            guardAt = MpSession.Now;
        }

        /// <summary>The guard left (or joined fresh): a pending sequence is released, the guard counts as alive again.</summary>
        public void OnPeerGone()
        {
            if (pending != null) Release(pending, "the guard left");
            pending = null;
            guardStatus = GuardStatus.Alive;
            guardPeeking = false;
            guard = null;
            ghosts.Hidden = false;
        }

        string GuardName { get { return Plugin.Instance.Session.PeerName ?? "The guard"; } }

        bool GuardFresh { get { return guard != null && MpSession.Now - guardAt < FreshAvatar; } }

        /// <summary>In the world, alive, with a fresh pose, and no sequence of ours running.</summary>
        bool GuardFree
        {
            get
            {
                MpSession s = Plugin.Instance.Session;
                return Active && s.Host != null && s.Host.HasGuest && s.Host.GuestReady && guardStatus == GuardStatus.Alive && GuardFresh && pending == null;
            }
        }

        byte GuardLocation { get { return guard != null ? guard.Location : CoopRules.LocUnknown; } }
        GuardPlace Place { get { return CoopRules.PlaceOf(GuardLocation); } }
        /// <summary>The room Lucas searches: the hacker's (owner answers 12 Oct 2026; the game's patrol reads the hacker's location).</summary>
        static GuardPlace SearchedRoom { get { return CoopRules.SearchedRoom((byte)(ForceHackerLocation ?? StateManager.PlayerLocation)); } }

        GuardStance Stance
        {
            get
            {
                bool inWorld = guardStatus == GuardStatus.Alive && GuardFresh;
                return guard == null ? GuardStance.Down : CoopRules.StanceOf(inWorld, guard.PlayerState, guard.FlashlightOn, guardPeeking);
            }
        }

        public void Handle(IMessage msg)
        {
            switch (msg.Type)
            {
                case MsgType.VictimOutcome:
                    OnOutcome((VictimOutcomeMsg)msg);
                    break;
                case MsgType.GuardStatus:
                    var g = (GuardStatusMsg)msg;
                    if (g.Status != guardStatus) MpLog.Info("coop: the guard is " + g.Status + (g.Status == GuardStatus.Down ? " (" + g.SecondsLeft.ToString("0") + " s)" : ""));
                    if (g.Status == GuardStatus.Alive && guardStatus == GuardStatus.Respawning) toasts.ShowCue(GuardName + " is back (in the lobby)");
                    bool wentDown = g.Status == GuardStatus.Down && guardStatus != GuardStatus.Down;
                    guardStatus = g.Status;
                    if (wentDown) WentDown();
                    guardPeeking = g.Peeking;
                    sendState = true;
                    break;
                case MsgType.GuardEvent:
                    OnGuardEvent(((GuardEventMsg)msg).Event);
                    break;
            }
        }

        public void Update(MpSession s, HostWorldSync sync)
        {
            bool live = s.Role == Role.Host && s.Host != null && s.Mode == ModeId.Guard && GameBridge.Phase == GamePhase.Live && sync.HasWorld;
            Active = live;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    pending = null;
                    hunt.Stop();
                    outsideArmed = false;
                    lockPicking = false;
                    runEnded = false;
                    lastSent = null;
                    sendState = true;
                    ForceCultTarget = null;
                    ForceCultIndex = -1;
                    ForceHackerLocation = null;
                    ghosts.Hidden = false;
                }
                return;
            }
            wasLive = true;
            settings = settingsNow().Clamped();
            double now = MpSession.Now;

            ENEMY_STATE enemy = EnemyManager.State;
            if (enemy != lastEnemy)
            {
                if (enemy == ENEMY_STATE.HITMAN) visit.NewVisit();
                if (lastEnemy == ENEMY_STATE.HITMAN) EndVisit();
                lastEnemy = enemy;
            }

            if (hunt.Active && enemy == ENEMY_STATE.HITMAN && GuardFree)
            {
                HitmanDataDefinition data = EnemyManager.HitManManager != null ? EnemyManager.HitManManager.Data : null;
                float interval = data != null ? data.CheckPeakingInterval : 1f;
                int maxPeeks = data != null ? data.MaxPeakCount : 0;
                if (hunt.Observe(now, Place, Stance, SearchedRoom, settings, interval, maxPeeks))
                    Start(CoopThreat.HitmanHunt, new VictimStartMsg(), "caught in the " + (Place == GuardPlace.Bathroom ? "bathroom" : "main room") + " (" + Stance + (hunt.Peeks > 0 ? ", " + hunt.Peeks + " looks" : "") + ")");
            }

            if (lockPicking && enemy == ENEMY_STATE.HITMAN && GuardFresh && guardStatus == GuardStatus.Alive
                && CoopRules.Outcome(CoopThreat.HitmanLockPick, Place, Stance, settings) == CoopOutcome.DelaysLockPick && LockPickRunning && visit.TryDelay())
                DelayLockPick();

            if (pending != null && now - pending.At > PendingTimeout)
            {
                VictimFailures++;
                MpLog.Warn("coop: no outcome for " + pending.What + " after " + PendingTimeout.ToString("0") + " s; released");
                Release(pending, "no answer");
                pending = null;
                sendState = true;
            }

            ghosts.Hidden = guardStatus == GuardStatus.Down || guardStatus == GuardStatus.Respawning;
            if (s.Host.HasGuest && s.Host.GuestReady) SendState(s);
        }

        void EndVisit()
        {
            hunt.Stop();
            outsideArmed = false;
            lockPicking = false;
            sendState = true;
        }

        void SendState(MpSession s)
        {
            var m = new CoopStateMsg { Settings = settings, Hunt = hunt.Active, HostSees = guardStatus, HuntRoom = hunt.Active ? SearchedRoom : GuardPlace.Unknown };
            if (!sendState && lastSent != null && lastSent.Settings.SameAs(m.Settings) && lastSent.Hunt == m.Hunt && lastSent.HostSees == m.HostSees
                && lastSent.HuntRoom == m.HuntRoom) return;
            if (!s.Host.Send(m)) return;
            sendState = false;
            lastSent = new CoopStateMsg { Settings = settings.Clone(), Hunt = m.Hunt, HostSees = m.HostSees, HuntRoom = m.HuntRoom };
        }

        // ------------------------------------------------------------------ starting and ending a guard's sequence

        void Start(CoopThreat threat, VictimStartMsg m, string what)
        {
            MpSession s = Plugin.Instance.Session;
            m.Seq = nextSeq++;
            if (nextSeq == 0) nextSeq = 1;
            m.Threat = threat;
            pending = new Pending { Seq = m.Seq, Threat = threat, At = MpSession.Now, What = threat + " " + what };
            VictimsSent++;
            sendState = true;
            bool sent = s.Host != null && s.Host.Send(m);
            MpLog.Info("coop: " + threat + " goes for the guard: " + what + " (" + m + ")" + (sent ? "" : " - could not send"));
            if (!sent)
            {
                Release(pending, "not sent");
                pending = null;
            }
        }

        void OnOutcome(VictimOutcomeMsg o)
        {
            if (pending == null || pending.Seq != o.Seq)
            {
                // dropped: only the host starts a sequence, and the guard's status message reports a death anyway (review m6 L1)
                MpLog.Info("coop: an outcome for sequence " + o.Seq + " that is not running (" + o.Result + "); ignored");
                return;
            }
            Pending p = pending;
            pending = null;
            sendState = true;
            LastOutcome = p.Threat + ": " + o.Result + (string.IsNullOrEmpty(o.Reason) ? "" : " (" + o.Reason + ")");
            MpLog.Info("coop: the guard's " + p.What + " ended: " + o.Result + (string.IsNullOrEmpty(o.Reason) ? "" : " (" + o.Reason + ")"));
            switch (o.Result)
            {
                case VictimResult.Survived:
                    GuardSurvivals++;
                    Release(p, "the guard survived");
                    if (p.Threat == CoopThreat.Cult || p.Threat == CoopThreat.Breather) toasts.ShowCue(GuardName + " got away from the " + (p.Threat == CoopThreat.Cult ? "cult" : "breather"));
                    break;
                case VictimResult.Died:
                    Release(p, "the guard died");
                    GuardDied(o.Reason, p.Threat);
                    break;
                default:
                    VictimFailures++;
                    Release(p, "the guard's game could not run it");
                    break;
            }
        }

        void WentDown()
        {
            if (GuardWentDown == null) return;
            try
            {
                GuardWentDown();
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: could not put back what the guard carried: " + e.Message);
            }
        }

        void GuardDied(string reason, CoopThreat? threat)
        {
            GuardDeaths++;
            bool wentDown = guardStatus != GuardStatus.Down;
            guardStatus = GuardStatus.Down;
            guardPeeking = false;
            sendState = true;
            if (wentDown) WentDown();
            string by = threat == CoopThreat.Cult ? "the cult" : threat == CoopThreat.Breather ? "the breather" : threat.HasValue ? "Lucas" : "a threat";
            toasts.ShowCue(GuardName + " is down (killed by " + by + ")" + (settings.DeathEndsRun ? "" : " - back in " + settings.DownSeconds.ToString("0") + " s"));
            if (settings.DeathEndsRun && !runEnded && GameBridge.Phase == GamePhase.Live)
            {
                runEnded = true;
                RunEndsByGuardDeath++;
                MpLog.Info("coop: the guard's death ends the run (host option); no save is written or deleted");
                DataManager.LockSave = true; // the game's game over itself writes nothing; this also holds the autosave off
                UIManager.TriggerGameOver(GuardKilledText);
            }
        }

        /// <summary>The game-over text when the host's option makes a guard death end the run.</summary>
        public const string GuardKilledText = ThreatText.GuardKilled;

        /// <summary>The threat the guard's sequence held is given back to the host's game.</summary>
        static void Release(Pending p, string why)
        {
            try
            {
                switch (p.Threat)
                {
                    case CoopThreat.Cult:
                        // the game's own end of a cult visit: mutex idle, lock-out and save lock off, a new spawn window
                        if (EnemyManager.State == ENEMY_STATE.CULT && EnemyManager.CultManager != null) EnemyManager.CultManager.DeSpawn();
                        break;
                    case CoopThreat.Breather:
                        if (EnemyManager.State == ENEMY_STATE.BREATHER && EnemyManager.BreatherManager != null) EnemyManager.BreatherManager.PlayerLeftDeadDrop();
                        break;
                    // the hitman's visit goes on for the hacker: nothing of his to give back
                }
                MpLog.Info("coop: released " + p.Threat + " (" + why + ")");
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: could not release " + p.Threat + ": " + e.Message);
            }
        }

        // ------------------------------------------------------------------ the guard's requests (GuardHost asks first)

        /// <summary>A reason to refuse the guard's request before the normal rules (Ok = none).</summary>
        public RequestReason Refuse(RequestMsg r)
        {
            if (!Active) return RequestReason.Ok;
            if (guardStatus == GuardStatus.Down || guardStatus == GuardStatus.Respawning) return RequestReason.GuardDown;
            if (r.Action != RemoteAction.DoorUse || EnemyManager.State != ENEMY_STATE.HITMAN) return RequestReason.Ok;
            bool approach = !outsideArmed && !hunt.Active;
            if (!CoopRules.HackerDoor(r.Target, approach, outsideArmed, (byte)(ForceHackerLocation ?? StateManager.PlayerLocation))) return RequestReason.Ok;
            HeldShut++;
            MpLog.Info("coop: " + r.Target + " is held shut for the guard (the hitman has a jump on it for the hacker)");
            return RequestReason.HeldShut;
        }

        /// <summary>The guard opened a door: during the hitman's visit the guard's place may have its hallway ambush on it.</summary>
        public void OnGuardOpened(string door)
        {
            if (!GuardFree || EnemyManager.State != ENEMY_STATE.HITMAN) return;
            if (CoopRules.Outcome(CoopThreat.HitmanVisit, Place, Stance, settings) != CoopOutcome.AmbushArmed) return;
            AmbushDoor a;
            if (!CoopRules.AmbushFor(GuardLocation, door, out a) || !visit.TryAmbush()) return;
            Ambushes++;
            Start(CoopThreat.HitmanVisit, new VictimStartMsg { Door = a.Door, Jump = a.Jump }, "the ambush at " + a.Door + " (" + (PLAYER_LOCATION)GuardLocation + ")");
        }

        /// <summary>
        /// His lock pick timer still runs: "lockPick" is cleared only by his next animation, which waits while the hacker is busy,
        /// so the flag can outlive the timer (review m6 L3).
        /// </summary>
        static bool LockPickRunning
        {
            get
            {
                Timer t = EnemyManager.HitManManager != null ? EnemyManager.HitManManager.LockPickTimer : null;
                return t != null && t.TimeLeft > 0.25f;
            }
        }

        void DelayLockPick()
        {
            try
            {
                Timer t = EnemyManager.HitManManager.LockPickTimer;
                if (t == null)
                {
                    MpLog.Warn("coop: the guard is at the peephole but the lock pick has no timer");
                    return;
                }
                float before = t.TimeLeft;
                TimerDuration(t) += settings.LockPickDelaySeconds;
                LockPickDelays++;
                LastLockPickDelay = before.ToString("0.0") + " s -> " + (before + settings.LockPickDelaySeconds).ToString("0.0") + " s";
                MpLog.Info("coop: the guard at the peephole holds Lucas at the door: lock pick +" + settings.LockPickDelaySeconds.ToString("0.#") + " s (" + before.ToString("0.0") + " s were left)");
                toasts.ShowCue(GuardName + " holds the door: Lucas needs longer for the lock");
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: could not delay the lock pick: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ the guard's events

        void OnGuardEvent(GuardEventKind e)
        {
            switch (e)
            {
                case GuardEventKind.EnteredDeadDrop:
                    BreatherRollForGuard();
                    break;
                case GuardEventKind.LeftDeadDrop:
                    if (pending != null && pending.Threat == CoopThreat.Breather)
                    {
                        // the guard's own world ends the breather when the guard leaves; the outcome normally comes first
                        MpLog.Info("coop: the guard left the dead drop during the breather");
                    }
                    break;
            }
        }

        void BreatherRollForGuard()
        {
            if (!GuardFree || EnemyManager.State != ENEMY_STATE.IDLE || EnemyManager.BreatherManager == null) return;
            if (CoopRules.Outcome(CoopThreat.Breather, GuardPlace.DeadDrop, Stance == GuardStance.Down ? GuardStance.Roaming : Stance, settings) != CoopOutcome.CanBeTarget) return;
            bool lockSave = DataManager.LockSave;
            BreatherRolls++;
            GuardRoll = true;
            try
            {
                // the game's own roll (keys found, the first delivery, the night's threats; the cheats' armed roll works too)
                EnemyManager.BreatherManager.PlayerSpawnedToDeadDrop();
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: the breather's roll for the guard failed: " + e.Message);
            }
            finally
            {
                GuardRoll = false;
            }
            if (EnemyManager.State == ENEMY_STATE.BREATHER)
            {
                Start(CoopThreat.Breather, new VictimStartMsg(), "the roll at the dead drop was won");
                toasts.ShowCue("Something is waiting for " + GuardName + " at the dead drop");
            }
            else
            {
                DataManager.LockSave = lockSave; // the roll sets the save lock for the player who arrived; the hacker did not
                MpLog.Info("coop: the breather's roll for the guard was lost");
            }
        }

        // ------------------------------------------------------------------ patches (host only, mode A)

        /// <summary>
        /// Prefix on CultSpawnDefinition.InvokeSpawnEvent: the spawn rolls its target. False = the guard's machine runs a spawn of
        /// the guard's place instead (the mutex, lock-out and save lock the game set stay, released by the outcome).
        /// </summary>
        public static bool CultSpawnPrefix(CultSpawnDefinition __instance)
        {
            if (!Active || ins == null || Replay.Active) return true;
            try
            {
                return ins.CultSpawn(__instance);
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: the cult's target roll failed, the hacker gets it: " + e.Message);
                return true;
            }
        }

        bool CultSpawn(CultSpawnDefinition def)
        {
            CultManager cm = EnemyManager.CultManager;
            if (cm == null || def == null) return true;
            CultSpawnDefinition[] normal = NormalSpawns(cm), dark = DarkSpawns(cm);
            bool isDark = Array.IndexOf(dark, def) >= 0;
            if (!isDark && Array.IndexOf(normal, def) < 0) return true; // not one of the manager's spawns
            List<CultSpawnDefinition> list;
            Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>> look = isDark ? DarkLookUp(cm) : NormalLookUp(cm);
            bool eligible = GuardFree && CoopRules.Outcome(CoopThreat.Cult, Place, Stance, settings) == CoopOutcome.CanBeTarget
                && look.TryGetValue((PLAYER_LOCATION)GuardLocation, out list) && list.Count > 0;
            bool alone = GuardLocation != (byte)StateManager.PlayerLocation;
            bool pick = ForceCultTarget ?? CoopRules.CultPicksGuard(rng.NextDouble(), eligible, alone, settings);
            ForceCultTarget = null;
            if (!pick || !eligible)
            {
                CultToHacker++;
                MpLog.Info("coop: the cult's " + (isDark ? "dark" : "normal") + " spawn goes for the hacker" + (eligible ? " (rolled)" : " (the guard cannot be its target here)"));
                return true;
            }
            list = look[(PLAYER_LOCATION)GuardLocation];
            CultSpawnDefinition target = list[rng.Next(list.Count)];
            if (!isDark && ForceCultIndex >= 0 && ForceCultIndex < normal.Length && list.Contains(normal[ForceCultIndex])) target = normal[ForceCultIndex];
            ForceCultIndex = -1;
            int index = Array.IndexOf(isDark ? dark : normal, target);
            CultToGuard++;
            Start(CoopThreat.Cult, new VictimStartMsg { Dark = isDark, Index = (short)index }, (isDark ? "dark" : "normal") + " spawn " + index + " in " + (PLAYER_LOCATION)GuardLocation + (alone ? " (alone)" : ""));
            toasts.ShowCue("The cult came for " + GuardName);
            return false;
        }

        // HitmanPatrolBehaviour.mainRoomHunt (postfix): he is inside and searches.
        public static void HuntPostfix()
        {
            if (!Active || ins == null) return;
            ins.hunt.Start(MpSession.Now);
            ins.HuntsStarted++;
            ins.lockPicking = false;
            ins.sendState = true;
            MpLog.Info("coop: the hitman searches the apartment; the guard is watched (" + ins.Place + ", " + ins.Stance + ")");
        }

        // HitmanPatrolBehaviour.ReachedPatrolExitPoint and HitManManager.DeSpawn (postfixes): the search or the visit is over.
        public static void HuntEndPostfix()
        {
            if (!Active || ins == null) return;
            if (ins.hunt.Active) MpLog.Info("coop: the hitman's search is over");
            ins.EndVisit();
        }

        // HitManManager.outSideMainRoomAction (postfix): the hacker is outside; he waits behind the doors of the hacker's place.
        public static void OutsidePostfix()
        {
            if (!Active || ins == null) return;
            ins.outsideArmed = true;
        }

        // HitmanBehaviour.TriggerAnim(string) (postfix): "lockPick" starts the lock pick; his next animation ends it.
        public static void HitmanAnimPostfix(string SetTrigger)
        {
            if (!Active || ins == null || Replay.Active) return;
            if (SetTrigger == "lockPick") ins.lockPicking = true;
            else if (SetTrigger == "idle" || SetTrigger == "mainDoorOpenOutside") ins.lockPicking = false;
        }

        /// <summary>For the smoke: a victim sequence of any kind sent now (the guard must be free).</summary>
        public bool SmokeStart(CoopThreat threat, string door, string jump, out string why)
        {
            why = null;
            if (!GuardFree)
            {
                why = "the guard is not free (" + guardStatus + ", fresh " + GuardFresh + ", pending " + (pending != null) + ")";
                return false;
            }
            Start(threat, new VictimStartMsg { Door = door ?? "", Jump = jump ?? "" }, "sent by the smoke");
            return true;
        }

        public string Describe()
        {
            return "guard " + guardStatus + (GuardFresh ? " at " + (PLAYER_LOCATION)GuardLocation + " (" + Stance + ")" : " (no pose)") + ", pending " + (pending != null ? pending.What : "none")
                + ", hunt " + hunt.Active + ", outside " + outsideArmed + ", lock pick " + lockPicking;
        }
    }
}
