using System;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Smoke;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game
{
    /// <summary>
    /// BepInEx 5 entry point. Lives for the whole process (BepInEx keeps its manager object across scene loads), so a
    /// session survives title -> game -> game over -> title. All patches are inert while no session is active.
    /// Frame order (plan 1.8): network pump + session logic, then ghost, then UI/smoke.
    /// </summary>
    [BepInPlugin(Guid, "WTTG2 Multiplayer", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "wttg2mp.multiplayer";
        public const string Version = "0.15.2";

        internal static Plugin Instance;
        internal static string DataDir;

        internal MpConfig Cfg;
        internal MpSession Session;
        internal GhostManager Ghosts;
        internal HostWorldSync HostSync;
        internal GuestMirror GuestMirror;
        internal ThreatActorsHost ActorsHost;
        internal ThreatActorsGuest ActorsGuest;
        internal MirrorOverlay MirrorOverlay;
        internal HostToasts Toasts;
        internal StatusBanner Status;
        internal OperatorHost OperatorHost;
        internal Modes.Operator.Anomalies.AnomalyHost AnomalyHost;
        internal OperatorGuest OperatorGuest;
        internal Modes.Guard.GuardHost GuardHost;
        internal Modes.Guard.GuardGuest GuardGuest;
        internal Modes.Guard.CoopHost CoopHost;
        internal Modes.Guard.CoopGuest CoopGuest;
        internal Modes.Director.DirectorHost DirectorHost;
        internal Modes.Director.DirectorGuest DirectorGuest;
        /// <summary>Mode D "Hacker vs Hacker": the race on this side (both roles; plan M8 + M9).</summary>
        internal Modes.Versus.VersusSide Versus;
        /// <summary>The smoke's override of the host's "guard death ends the run" (null: the config / command line).</summary>
        internal bool? CoopDeathOverride;
        /// <summary>The smoke's override of the host's versus death rule (null: the command line, then the config).</summary>
        internal Core.Versus.VersusDeath? VersusDeathOverride;
        /// <summary>Smoke: the game's own threat rate for the next race (0 stands the game's timers still, so only the attacks come).</summary>
        internal int? VersusThreatOverride;
        internal HackerFeedView HackerFeed;
        internal OperatorConsole Console;
        internal LobbyWindow Lobby;
        internal Cheats.CheatCenter Cheats;
        internal CheatPanel CheatPanel;
        internal VersusDeckWindow VersusDeck;
        internal Assistant.AssistantData AssistantData;
        internal AssistantPanel AssistantPanel;
        internal Steam.SteamLobby SteamLobby;
        internal CommandLine Args;
        /// <summary>Smoke: a press of the Assistant key (F6, the panel) for the next frame.</summary>
        internal static bool SmokeAssistantKey;
        internal SmokeRunner Smoke;
        internal int AuditFailures;
        bool autoDone;

        void Awake()
        {
            Instance = this;
            DataDir = Path.Combine(Paths.BepInExRootPath, "wttg2mp");
            MpLog.Init(Logger, DataDir);
            MpLog.Info("WTTG2 Multiplayer " + Version + " loading (Unity " + Application.unityVersion + ", pid " + System.Diagnostics.Process.GetCurrentProcess().Id + ")");

            Args = CommandLine.Parse(Environment.GetCommandLineArgs());
            Application.runInBackground = true; // an unfocused window keeps networking and simulating
            if (Args.AllowSecondInstance) Dev.SingleInstance.Release();

            Cfg = new MpConfig();
            Session = new MpSession();
            Ghosts = new GhostManager();
            HostSync = new HostWorldSync();
            GuestMirror = new GuestMirror();
            ActorsHost = new ThreatActorsHost();
            ActorsGuest = new ThreatActorsGuest();
            MirrorOverlay = new MirrorOverlay(this);
            Toasts = new HostToasts();
            Status = new StatusBanner();
            OperatorHost = new OperatorHost(() => Cfg.AllowRemoteActions.Value, Toasts);
            AnomalyHost = new Modes.Operator.Anomalies.AnomalyHost(() => AnomalySettingsNow, () => Cfg.AnomalyCuesForHacker.Value, Toasts);
            OperatorGuest = new OperatorGuest();
            GuardHost = new Modes.Guard.GuardHost(Toasts, Ghosts);
            GuardGuest = new Modes.Guard.GuardGuest(Toasts);
            CoopHost = new Modes.Guard.CoopHost(Toasts, Ghosts, () => CoopSettingsNow);
            GuardHost.Coop = CoopHost;
            CoopHost.GuardWentDown = () => GuardHost.ReturnCarried("the guard is down");
            CoopGuest = new Modes.Guard.CoopGuest(Toasts);
            DirectorHost = new Modes.Director.DirectorHost(Toasts, () => DirectorSettingsNow);
            DirectorGuest = new Modes.Director.DirectorGuest();
            Versus = new Modes.Versus.VersusSide(Session, Toasts, () => VersusSettingsNow);
            OperatorGuest.DirectorSource = () => Session.Role == Role.Guest && Session.Mode == ModeId.Director;
            OperatorGuest.GuardDownSource = () => CoopGuest.ConsoleView;
            OperatorGuest.GuardDownText = () => "GUARD DOWN" + (string.IsNullOrEmpty(CoopGuest.Life.KilledBy) ? "" : " (" + CoopGuest.Life.KilledBy + ")")
                + " - BACK IN " + Core.Rules.GuardLife.Countdown(CoopGuest.Life.SecondsLeft(MpSession.Now));
            HackerFeed = new HackerFeedView(GuardGuest, Cfg);
            Console = new OperatorConsole(Session, OperatorGuest);
            Cheats = new Cheats.CheatCenter(Cfg, Session, Toasts)
            {
                Anomalies = () => AnomalyHost,
                OperatorLog = line => OperatorGuest.Note(line, false),
            };
            CheatPanel = new CheatPanel(Cfg, Cheats) { OperatorKey = () => Console.ShowCheats = !Console.ShowCheats };
            VersusDeck = new VersusDeckWindow(Cfg, Toasts);
            AssistantData = new Assistant.AssistantData();
            AssistantPanel = new AssistantPanel(Cfg, AssistantData, DataDir);
            Dev.LogWatch.Init();
            Lobby = new LobbyWindow(Cfg, Session) { NameOverride = Args.Name };
            SteamLobby = new Steam.SteamLobby(Session, () => Lobby.EffectiveName);
            SteamLobby.TakeLaunchArgs(Environment.GetCommandLineArgs());
            SteamLobby.Anomalies = () => AnomalySettingsNow;
            SteamLobby.Cheats = () => Session.IsHosting ? Session.Host.Cheats : HostCheatsNow;
            SteamLobby.Director = () => Session.IsHosting && Session.Host.Director != null ? Session.Host.Director : DirectorSettingsNow;
            SteamLobby.Versus = () => Session.IsHosting && Session.Host.Versus != null ? Session.Host.Versus : VersusSettingsNow;
            Lobby.SteamLobby = SteamLobby;

            SaveGuard.NoSave = Args.NoSave;
            SaveGuard.GuestSessionActive = () => Session.IsGuestActive;
            // mode D: both worlds are isolated, a race never writes or deletes either player's save (plan M8 + M9 "Saves")
            SaveGuard.VersusSession = () => Session.Versus;
            // the versus guest owns its world like a host: the host's lobby switch applies to both (switch list, Plugin.cs:124)
            MicCheck.ForcedOff = () => Core.Session.GameMic.ForcedOff(Session.Active, Session.Role == Role.Host || Session.Versus, Cfg.GameMicrophone.Value);
            // a mirror guest cannot pause; a versus world held by the start, the rival's pause or a knock-out blocks the game's own Esc (R120, R121)
            PausePatches.BlockPause = () => (!Session.OwnsWorld && GameBridge.Phase == GamePhase.Live) || Versus.BlocksPause;
            CursorPatches.KeepFree = () => OperatorGuest.Engaged || UI.Kit.GameLock.Locked;
            PausePatches.EscapeInstead = () =>
            {
                if (Versus.BlocksPause) return; // held: Esc does nothing (only the pausing player resumes)
                if (Console.CloseOnEscape()) return; // the anomaly report card or score card first
                Lobby.OnGuestEscape();
            };
            Session.AvatarReceived += m => Ghosts.OnAvatar(m, MpSession.Now);
            Session.AvatarReceived += m => { if (Session.Role == Role.Guest) OperatorGuest.OnHostAvatar(m); };
            Session.AvatarReceived += m => { if (Session.Role == Role.Host) CoopHost.OnAvatar(m); };
            Session.PeerGone += () => Ghosts.Reset();
            Session.PeerGone += () => GuestMirror.Reset();
            Session.PeerGone += () => ActorsGuest.Reset();
            Session.PeerGone += () => { if (Session.Role != Role.Guest) GuardHost.OnPeerGone(); };
            Session.PeerGone += () => GuardGuest.Reset();
            Session.PeerGone += () => { if (Session.Role != Role.Guest) CoopHost.OnPeerGone(); };
            Session.PeerGone += () => DirectorGuest.Reset();
            Session.PeerGone += () => Versus.OnPeerGone();
            Session.GuestReady += () => HostSync.OnGuestReady();
            Session.GuestReady += () => ActorsHost.OnGuestReady();
            Session.GuestReady += () => OperatorHost.OnGuestReady();
            Session.GuestReady += () => AnomalyHost.OnGuestReady();
            Session.GuestReady += () => Cheats.OnGuestReady();
            Session.GuestReady += () => GuardHost.OnGuestReady();
            Session.GuestReady += () => CoopHost.OnGuestReady();
            Session.GuestReady += () => DirectorHost.OnGuestReady();
            Session.GuestReady += () => Versus.OnGuestReady();
            Session.OtherMessage += OnOtherMessage;
            // the M2 kill-switch is for mirror worlds only; a versus guest runs its own night (switch list, Plugin.cs:151, 152)
            GuestSchedulers.Active = () => !Session.OwnsWorld || GuestMirror.MirrorWorld;
            OperatorFeed.HostActive = () => Session.Active && Session.OwnsWorld && !GuestMirror.MirrorWorld;
            KeyWatch.Counting = () => !GuestMirror.MirrorWorld;
            GuestInteractions.Active = () => Session.Role == Role.Guest && Session.Mode == ModeId.Guard && GuestMirror.MirrorWorld;
            GuestSchedulers.Lifted = Modes.Guard.CoopGuest.IsLifted;
            ActorsGuest.Taken = Modes.Guard.CoopGuest.FigureTaken;

            AuditFailures = HookTargets.Audit();
            var harmony = new Harmony(Guid);
            HookTargets.ApplyPatches(harmony);
            if (Args.TraceThreats) Dev.ThreatTrace.Install(harmony);
            GameBridge.Init();

            try
            {
                MpLog.Info("game build id " + GameBridge.GameBuildId);
            }
            catch (Exception e)
            {
                MpLog.Error("could not read the game build id: " + e.Message);
            }
            if (Args.NoSave) MpLog.Info("-mp-nosave: this process never writes or deletes the save file");
            if (!string.IsNullOrEmpty(Args.Smoke)) Smoke = new SmokeRunner(this, Args.Smoke);
            MpLog.Info("loaded; config " + Cfg.ConfigPath + ", log " + MpLog.FilePath);
        }

        void Update()
        {
            try
            {
                GameBridge.Update();
                MicCheck.Update();
                AutoStart();
                Session.Tick();
                HostSync.Update(Session);
                ActorsHost.Update(Session);
                OperatorHost.Update(Session, HostSync);
                GuardHost.Update(Session, HostSync);
                CoopHost.Update(Session, HostSync);
                AnomalyHost.Update(Session, HostSync, OperatorHost);
                DirectorHost.Update(Session, HostSync, OperatorHost);
                Versus.Update(HostSync, OperatorHost);
                SyncAnomalySettings();
                Cheats.Update();
                GuestMirror.Update(Session.IsGuestActive && !Session.OwnsWorld); // a versus guest's world is no mirror
                ActorsGuest.Update(GuestMirror);
                OperatorGuest.Update(Session, GuestMirror);
                GuardGuest.Update(Session, GuestMirror);
                CoopGuest.Update(Session, GuestMirror);
                DirectorGuest.Update(Session, OperatorGuest);
                HackerFeed.Update();
                Console.Update();
                CameraPick();
                AssistantData.Update(!GuestMirror.MirrorWorld);
                AssistantPanel.Update(GuestMirror.MirrorWorld);
                Steam.SteamP2PTransport.Housekeeping();
                SteamLobby.Update();
                Ghosts.Update(MpSession.Now, Session.PeerConnected || Session.Active, Session.PeerName, Session.Role == Role.Guest);
                Lobby.Update();
                CheatPanel.Update();
                VersusDeck.Update();
                MirrorOverlay.Update();
                if (Smoke != null) Smoke.Update();
            }
            catch (Exception e)
            {
                MpLog.Error("update failed: " + e);
            }
        }

        void LateUpdate()
        {
            try
            {
                ActorsGuest.LateUpdate();
                OperatorGuest.LateUpdate();
            }
            catch (Exception e)
            {
                MpLog.Error("late update failed: " + e);
            }
            TickUi();
        }

        /// <summary>
        /// All mod UI is uGUI on one overlay canvas (since 0.8.0; there is no OnGUI any more): the screens refresh after the
        /// game's updates and the operator's camera rig, so they show this frame's state.
        /// </summary>
        void TickUi()
        {
            try
            {
                UI.Kit.UiRoot.Get().Update();
                Console.Tick();
                Toasts.Tick();
                Versus.Tick();
                Status.Tick(StatusText(), Session.IsGuestActive && !Session.Guest.IsConnected);
                Lobby.Tick();
                HackerFeed.Tick();
                CheatPanel.Tick();
                VersusDeck.Tick();
                AssistantPanel.Tick();
                MirrorOverlay.Tick();
            }
            catch (Exception e)
            {
                MpLog.Error("ui update failed: " + e);
            }
        }

        /// <summary>Dev key (plan M3): appends the current view as an operator camera.</summary>
        void CameraPick()
        {
            if (GameBridge.Phase != GamePhase.Live || OperatorGuest.Engaged || !Input.GetKeyDown(Cfg.CameraPickKey.Value)) return;
            Camera cam;
            if (CameraManager.Get(CAMERA_ID.MAIN, out cam) && cam != null) CameraAnchors.AppendView(cam.transform, cam.fieldOfView);
        }

        void OnApplicationQuit()
        {
            AssistantPanel.Flush();
            bool wasActive = Session.Active;
            Session.Stop("game closed");
            if (SteamLobby != null && SteamLobby.LobbyId != 0) SteamLobby.LeaveLobby("game closed");
            // The writer threads are background threads that die with the process: give them a moment to send the
            // Bye, so the peer sees "session ended" instead of a lost connection and a 2-minute retry (review m-4).
            if (wasActive) System.Threading.Thread.Sleep(200);
        }

        /// <summary>World messages go to the guest's mirror; a snapshot also carries the host's pose for the ghost.</summary>
        void OnOtherMessage(IMessage msg)
        {
            // mode D: both roles hand every message to the versus side (the role branches below are the mirror modes')
            if (Session.Mode == ModeId.Versus)
            {
                Versus.Handle(msg);
                return;
            }
            if (Session.Role == Role.Host)
            {
                // a request is the guard's in mode A, the operator's otherwise
                if (Session.Mode == ModeId.Guard)
                {
                    GuardHost.Handle(msg);
                    CoopHost.Handle(msg);
                }
                else OperatorHost.Handle(msg);
                AnomalyHost.Handle(msg);
                Cheats.Handle(msg);
                if (Session.Mode == ModeId.Director) DirectorHost.Handle(msg);
                return;
            }
            if (Session.Role != Role.Guest) return;
            Cheats.Handle(msg);
            GuestMirror.Handle(msg);
            ActorsGuest.Handle(msg);
            OperatorGuest.Handle(msg);
            GuardGuest.Handle(Session, msg);
            CoopGuest.Handle(Session, msg);
            DirectorGuest.Handle(Session, OperatorGuest, msg);
            var snap = msg as FullSnapshotMsg;
            if (snap != null && snap.HasAvatar && snap.Avatar != null)
            {
                Ghosts.OnAvatar(snap.Avatar, MpSession.Now);
                OperatorGuest.OnHostAvatar(snap.Avatar); // the console knows where the hacker is right after a resume (review M3 I-3)
            }
        }

        /// <summary>The host's "Operator + anomalies" settings now (config, -mp-anomalies overrides the variant).</summary>
        internal Core.Anomaly.AnomalySettings AnomalySettingsNow { get { return Cfg.Anomalies(Args.Anomalies, Args.AnomalyDifficulty); } }

        /// <summary>Mode A's co-op settings now (config; -mp-guard-death and the smoke override the death option).</summary>
        internal Core.Rules.CoopSettings CoopSettingsNow { get { return Cfg.Coop(CoopDeathOverride ?? Args.GuardDeathEndsRun); } }

        /// <summary>
        /// The host's cheat switch for the next game (the lobby's config entry; -mp-cheats overrides it without writing the config). Off in
        /// mode B: the hacker's "no threats" would void the director, the director's cheats would bypass the budget (plan M7).
        /// </summary>
        internal bool HostCheatsNow { get { return ModeNow != ModeId.Director && ModeNow != ModeId.Versus && (Args.Cheats ?? Cfg.HostCheats.Value); } }

        /// <summary>The session's mode, or the one the next session will have (command line, then the config).</summary>
        internal ModeId ModeNow { get { return Session.Active ? Session.Mode : Args.Mode ?? Cfg.Mode.Value; } }

        /// <summary>Mode B's director settings now (config; -mp-director-budget overrides the preset).</summary>
        internal Core.Director.DirectorSettings DirectorSettingsNow { get { return Cfg.Director(Args.DirectorBudget); } }

        /// <summary>Mode D's settings now (config <c>[Versus]</c>; -mp-versus-death and -mp-versus-knockout override them without writing).</summary>
        internal Core.Versus.VersusSettings VersusSettingsNow
        {
            get
            {
                Core.Versus.VersusSettings v = Cfg.Versus(VersusDeathOverride ?? Args.VersusDeath, Args.VersusKnockoutSeconds);
                if (VersusThreatOverride.HasValue) v.GameThreatPercent = VersusThreatOverride.Value;
                return v;
            }
        }

        /// <summary>
        /// The settings the next Welcome carries follow the lobby's switches while the host's game is not live (they lock while it
        /// is: they apply to the next New Game, R50).
        /// </summary>
        void SyncAnomalySettings()
        {
            if (!Session.IsHosting || GameBridge.Phase == GamePhase.Live) return;
            Core.Anomaly.AnomalySettings now = AnomalySettingsNow;
            Core.Anomaly.AnomalySettings sent = Session.Host.AnomalySettings;
            if (sent == null || !sent.SameAs(now)) Session.Host.SetAnomalySettings(now);
            if (Session.Mode == ModeId.Director)
            {
                Core.Director.DirectorSettings d = DirectorSettingsNow;
                if (Session.Host.Director == null || !Session.Host.Director.SameAs(d)) Session.Host.Director = d;
            }
            if (Session.Mode == ModeId.Versus)
            {
                Core.Versus.VersusSettings v = VersusSettingsNow;
                if (Session.Host.Versus == null || !Session.Host.Versus.SameAs(v)) Session.Host.Versus = v;
            }
        }

        /// <summary>-mp-autohost / -mp-autojoin once the title screen is up.</summary>
        void AutoStart()
        {
            if (autoDone || GameBridge.Phase != GamePhase.Title) return;
            if (Args.AutoHostPort > 0)
            {
                autoDone = true;
                Session.StartHost(Args.AutoHostPort, Args.Password ?? Cfg.HostPassword.Value, Lobby.EffectiveName, Args.Mode ?? Cfg.Mode.Value);
            }
            else if (!string.IsNullOrEmpty(Args.AutoJoin))
            {
                autoDone = true;
                // the host may still be starting: keep retrying the first connect for a minute
                Session.StartJoin(Args.AutoJoin, Args.Password ?? Cfg.JoinPassword.Value, Lobby.EffectiveName, Args.Mode ?? Cfg.Mode.Value, 60);
            }
            else
            {
                autoDone = true;
            }
        }

        /// <summary>The session banner of a guest: the host paused, or the connection is lost.</summary>
        string StatusText()
        {
            if (GameBridge.Phase != GamePhase.Live || !Session.Active) return null;
            if (Session.IsGuestActive && !Session.OwnsWorld && Session.Guest.HostPaused) return "Host paused the game";
            if (Session.IsGuestActive && !Session.Guest.IsConnected && !OperatorGuest.Engaged) return "Connection lost - reconnecting...";
            return null;
        }
    }
}
