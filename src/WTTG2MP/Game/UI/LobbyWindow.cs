using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Steam;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// The lobby (uGUI since 0.8.0), a window in the style of the game's computer OS ("Multiplayer.exe"): name, mode, then
    /// two tabs: "Steam" (host via Steam, invite through the overlay or the friends list, join a friend; the default when
    /// Steam is up) and "Direct IP / Tailscale" (host on a port, join an address, optional password; the fallback). Below
    /// the tabs the status (phase, RTT, peer, last error) and Disconnect. Toggled with F8 (config), shown by default on the
    /// title screen. While it is open in a game world the cursor is freed and the player's controls are locked like the
    /// game's own pause does.
    /// </summary>
    internal sealed class LobbyWindow
    {
        const int TabSteam = 0;
        const int TabDirect = 1;
        const float WinW = 480f;
        static readonly string[] ModeNames = { "Ghost test", "Operator (E)", "Guard (A)", "Director (B)", "Versus (D)" };
        static readonly ModeId[] Modes = { ModeId.GhostTest, ModeId.Operator, ModeId.Guard, ModeId.Director, ModeId.Versus };

        readonly MpConfig cfg;
        readonly MpSession session;
        int tab = -1;
        bool showAllFriends;
        bool open;
        bool hiddenOnTitle;
        string portText;
        string hostPassword;
        string joinAddress;
        string joinPassword;
        string playerName;
        string uiError;

        public LobbyWindow(MpConfig cfg, MpSession session)
        {
            this.cfg = cfg;
            this.session = session;
            playerName = cfg.PlayerName.Value;
            portText = cfg.HostPort.Value.ToString();
            hostPassword = cfg.HostPassword.Value;
            joinAddress = cfg.JoinAddress.Value;
            joinPassword = cfg.JoinPassword.Value;
        }

        /// <summary>The Steam lobby (host/invite/join through Steam).</summary>
        public SteamLobby SteamLobby;

        /// <summary>Name override from the command line (not saved).</summary>
        public string NameOverride;

        public string EffectiveName { get { return string.IsNullOrEmpty(NameOverride) ? playerName : NameOverride; } }

        public bool Visible
        {
            get { return open || (GameBridge.Phase == GamePhase.Title && !hiddenOnTitle); }
        }

        public void Toggle()
        {
            if (GameBridge.Phase == GamePhase.Title)
            {
                hiddenOnTitle = Visible;
                open = false;
            }
            else
            {
                open = !open;
            }
        }

        /// <summary>Opens the window on a tab ("steam" or "direct"; smoke screenshots).</summary>
        public void ShowTab(string which)
        {
            tab = which == "steam" ? TabSteam : TabDirect;
            if (tabs != null) tabs.Show(tab);
            if (!Visible) Toggle();
        }

        public void Update()
        {
            if (Input.GetKeyDown(cfg.MenuKey.Value)) Toggle();
            if (GameBridge.Phase != GamePhase.Live && GameBridge.Phase != GamePhase.Loading) open = false;

            GameLock.Hold(this, open && GameBridge.Phase == GamePhase.Live);
        }

        /// <summary>Which tab is shown (for the smoke test): "steam" or "direct", null before the first draw.</summary>
        public string TabShown { get { return tab < 0 || win == null ? null : (tab == TabSteam ? "steam" : "direct"); } }

        public bool Open { get { return open; } }

        /// <summary>Guest in a live session world: Esc opens/closes this menu instead of pausing.</summary>
        public void OnGuestEscape()
        {
            open = !open;
        }

        // ------------------------------------------------------------ uGUI

        RectTransform layer;
        UWindow win;
        CanvasGroup group;
        float shownAt;
        readonly Flow flow = new Flow();
        UTabBar tabs, modeTabs;
        InputField nameField, portField, hostPwField, addressField, joinPwField;
        Text nameLabel, modeLabel, modeText, modeActive;
        UToggle allowToggle, allFriends, guardDeathToggle;
        // Operator + anomalies (host): the variant, the preset and the owner's three switches
        UTabBar variantTabs, difficultyTabs;
        UToggle clearToggle, coinsToggle, scoreToggle;
        UButton coinsLess, coinsMore;
        Text variantLabel, difficultyLabel, coinsText, variantNote, variantInfo, lastScore;
        // Cheats: the host's switch for the session, the single player's own switch, the guest's view of the host's
        UToggle cheatsToggle, spCheatsToggle;
        Text cheatsInfo;
        // Mode B "Director": the host's budget preset and source, the guest's read-only view, the last summary
        UTabBar directorBudgetTabs;
        UToggle directorOnlyToggle;
        Text directorLabel, directorInfo, directorHold, directorLast;
        // Mode D "Hacker vs Hacker": the host's death rule and switches, the guest's read-only view, the last race
        UTabBar versusDeathTabs;
        UToggle versusWebToggle;
        UButton versusThreatsLess, versusThreatsMore;
        Text versusLabel, versusThreats, versusInfo, versusLast;
        // The game's microphone check (host switch, every mode; owner answer 23 Oct 2026)
        UToggle micToggle;
        Text micInfo;
        // Steam tab
        Text steamError, steamHint, steamSignedIn, steamInvite, steamState, steamLobbyError, steamNotice, friendsHeader, friendsEmpty;
        UButton acceptInvite, dismissInvite, hostSteam, inviteOverlay;
        ScrollRect friendsScroll;
        RectTransform friendsContent;
        readonly List<FriendRow> friendRows = new List<FriendRow>();
        // Direct tab
        Text directBusy, hostHeader, joinHeader, portLabel, hostPwLabel, addressLabel, joinPwLabel;
        UButton hostButton, joinButton;
        // Status
        Text statusHeader, status, phase, peer, error, guard;
        UButton stopButton, leaveButton, closeButton, assistantButton;
        float nextRefresh;

        sealed class FriendRow
        {
            public RectTransform Rt;
            public Text Name;
            public UButton Invite, Join;
            public SteamFriend Friend;
            public bool HasFriend;
        }

        public void Tick()
        {
            bool vis = Visible;
            if (!vis)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (win == null) Build();
            if (!layer.gameObject.activeSelf)
            {
                layer.gameObject.SetActive(true);
                shownAt = Time.unscaledTime;
                nextRefresh = 0f;
            }
            // Fade and a short slide in when shown.
            float k = UiMotion.EaseOutCubic((Time.unscaledTime - shownAt) / 0.25f);
            group.alpha = k;
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            Refresh();
        }

        void Build()
        {
            UiRoot root = UiRoot.Get();
            layer = root.Layer("Lobby", 30);
            // A modal look over the console: the scene behind is dimmed (clicks still go through, as before).
            Image backdrop = Ui.Image(layer, "Backdrop", UiTheme.White, UiTheme.C(Palette.Backdrop));
            Ui.Fill(backdrop.rectTransform);
            win = new UWindow(layer, "Multiplayer.exe", UiIcon.Globe, 16f, 16f, WinW, 600f, () =>
            {
                if (GameBridge.Phase == GamePhase.Title) hiddenOnTitle = true;
                open = false;
            });
            group = win.Rt.gameObject.AddComponent<CanvasGroup>();
            RectTransform b = win.Body;
            float w = WinW - 24f;

            nameLabel = flow.Manage(Label(b, "NAME"));
            nameField = flow.Manage(Ui.Input(b, "Name", EffectiveName, 24, false, "your name"));
            nameField.onValueChanged.AddListener(s => { if (string.IsNullOrEmpty(NameOverride)) playerName = s; });
            modeLabel = flow.Manage(Label(b, "MODE"));
            modeTabs = new UTabBar(b, ModeNames, new UiIcon?[] { UiIcon.Person, UiIcon.Camera, UiIcon.Door, UiIcon.Skull, UiIcon.Monitor }, i =>
            {
                cfg.Mode.Value = Modes[i];
                cfg.File.Save();
            }, 0f, 0f, w - 70f, 26f);
            flow.Manage(modeTabs.Rt);
            modeActive = flow.Manage(Ui.Text(b, "ModeActive", "", 14, UiTheme.C(Palette.Text)));
            modeText = flow.Manage(Ui.Text(b, "ModeText", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft));
            allowToggle = new UToggle(b, "Host: allow the operator's remote actions", cfg.AllowRemoteActions.Value, 0f, 0f, w);
            allowToggle.Changed = v =>
            {
                cfg.AllowRemoteActions.Value = v;
                cfg.File.Save();
            };
            flow.Manage(allowToggle.Rt);
            guardDeathToggle = new UToggle(b, "Host: a guard death ends the run (off: guard down, back in the lobby)", cfg.CoopDeathEndsRun.Value, 0f, 0f, w);
            guardDeathToggle.Changed = v =>
            {
                cfg.CoopDeathEndsRun.Value = v;
                cfg.File.Save();
            };
            flow.Manage(guardDeathToggle.Rt);
            UTip.On(guardDeathToggle.Rt.gameObject, "Mode A: off (default), a dead guard watches the cameras for " + cfg.CoopDownSeconds.Value.ToString("0") + " s and respawns in the lobby; on, the guard's death ends the run for both. No save is written or deleted either way. More co-op rules: [Coop] in wttg2mp.cfg.");
            BuildVariant(b, w);
            cheatsToggle = new UToggle(b, "Cheats for both players (hacker: F9, operator: CHEATS tab)", cfg.HostCheats.Value, 0f, 0f, w);
            cheatsToggle.Changed = v =>
            {
                cfg.HostCheats.Value = v;
                cfg.File.Save();
            };
            flow.Manage(cheatsToggle.Rt);
            UTip.On(cheatsToggle.Rt.gameObject, "Host: both players may use cheats in the next game (coins, threats now, time, free deliveries, no threats, ...). Your game runs every cheat; both of you see each one in the log.");
            spCheatsToggle = new UToggle(b, "Cheats in single player (F9)", cfg.SinglePlayerCheats.Value, 0f, 0f, w);
            spCheatsToggle.Changed = v =>
            {
                cfg.SinglePlayerCheats.Value = v;
                cfg.File.Save();
            };
            flow.Manage(spCheatsToggle.Rt);
            cheatsInfo = flow.Manage(Ui.Text(b, "CheatsInfo", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft));
            directorLabel = flow.Manage(Label(b, "BUDGET"));
            directorBudgetTabs = new UTabBar(b, new[] { "Slow", "Normal", "Fast" }, null, i =>
            {
                cfg.DirectorBudget.Value = (Core.Director.DirectorBudget)i;
                cfg.File.Save();
            }, 0f, 0f, w - 70f, 24f);
            directorBudgetTabs.Tab(0).Tip("Slow: +1 point per 45 s, at most 8 saved: a calmer night");
            directorBudgetTabs.Tab(1).Tip("Normal: start with 3, +1 per 30 s, at most 10 (about one Lucas every 3 minutes at most)");
            directorBudgetTabs.Tab(2).Tip("Fast: +1 per 20 s, at most 12: a hard night");
            flow.Manage(directorBudgetTabs.Rt);
            directorOnlyToggle = new UToggle(b, "Only the director sends threats (the game's own are paused)", cfg.DirectorSource.Value == Core.Director.DirectorSource.DirectorOnly, 0f, 0f, w);
            directorOnlyToggle.Changed = v =>
            {
                cfg.DirectorSource.Value = v ? Core.Director.DirectorSource.DirectorOnly : Core.Director.DirectorSource.GameAndDirector;
                cfg.File.Save();
            };
            flow.Manage(directorOnlyToggle.Rt);
            UTip.On(directorOnlyToggle.Rt.gameObject, "On (default): the game's random threats stand still for the run; every danger is a card the director paid for. If the director leaves for good, the game's own threats come back. Off: the director adds threats to the normal game (much harder).");
            directorInfo = flow.Manage(Ui.Text(b, "DirectorInfo", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft));
            directorHold = flow.Manage(Ui.Text(b, "DirectorHold", "", 12, UiTheme.C(Palette.Caution), TextAnchor.UpperLeft));
            directorLast = flow.Manage(Ui.Text(b, "DirectorLast", "", 12, UiTheme.C(Palette.Accent), TextAnchor.UpperLeft));
            versusLabel = flow.Manage(Label(b, "DEATH"));
            versusDeathTabs = new UTabBar(b, new[] { "Death loses", "Knocked out" }, null, i =>
            {
                cfg.VersusDeath.Value = (Core.Versus.VersusDeath)i;
                cfg.File.Save();
            }, 0f, 0f, w - 70f, 24f);
            versusDeathTabs.Tab(0).Tip("Death loses (default): a death or TIMES UP loses the race at once; both within 1 s is a draw");
            versusDeathTabs.Tab(1).Tip("Knocked out: a death puts you out for a while and costs coins, notes and maybe a found key; then you play on in the same world. TIMES UP: more keys win");
            flow.Manage(versusDeathTabs.Rt);
            versusWebToggle = new UToggle(b, "Same deep web for both (the same keys and sites)", cfg.VersusSameWeb.Value, 0f, 0f, w);
            versusWebToggle.Changed = v =>
            {
                cfg.VersusSameWeb.Value = v;
                cfg.File.Save();
            };
            flow.Manage(versusWebToggle.Rt);
            versusThreats = flow.Manage(Ui.Text(b, "VersusThreats", "", 12, UiTheme.C(Palette.Text)));
            versusThreatsLess = Ui.Button(b, "-", () => { cfg.VersusGameThreats.Value = Mathf.Max(0, cfg.VersusGameThreats.Value - 10); cfg.File.Save(); }, null, null, 13);
            versusThreatsMore = Ui.Button(b, "+", () => { cfg.VersusGameThreats.Value = Mathf.Min(100, cfg.VersusGameThreats.Value + 10); cfg.File.Save(); }, null, null, 13);
            flow.Manage(versusThreatsLess.Rt);
            flow.Manage(versusThreatsMore.Rt);
            versusInfo = flow.Manage(Ui.Text(b, "VersusInfo", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft));
            versusLast = flow.Manage(Ui.Text(b, "VersusLast", "", 12, UiTheme.C(Palette.Accent), TextAnchor.UpperLeft));
            micToggle = new UToggle(b, "Game microphone (Lucas hears you)", cfg.GameMicrophone.Value, 0f, 0f, w);
            micToggle.Changed = v =>
            {
                cfg.GameMicrophone.Value = v;
                cfg.File.Save();
            };
            flow.Manage(micToggle.Rt);
            UTip.On(micToggle.Rt.gameObject, "Host, every mode: the game's own microphone check. While Lucas searches the room the game listens to your microphone and a loud voice gets you caught - your voice chat too. Off (default): the game does not listen in a session. Your game's Mic option is kept; single player is unchanged.");
            micInfo = flow.Manage(Ui.Text(b, "MicInfo", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft));

            tabs = new UTabBar(b, new[] { "STEAM", "DIRECT IP / TAILSCALE" }, new UiIcon?[] { UiIcon.Steam, UiIcon.Link }, i => tab = i, 0f, 0f, w, 28f);
            flow.Manage(tabs.Rt);

            // Steam tab
            steamError = flow.Manage(Ui.Text(b, "SteamError", "", 13, UiTheme.C(Palette.Danger), TextAnchor.UpperLeft));
            steamHint = flow.Manage(Ui.Text(b, "SteamHint", "Use the Direct IP / Tailscale tab instead.", 13, UiTheme.C(Palette.TextDim)));
            steamSignedIn = flow.Manage(Ui.Text(b, "SignedIn", "", 13, UiTheme.C(Palette.Text)));
            steamInvite = flow.Manage(Ui.Text(b, "Invite", "", 13, UiTheme.C(Palette.Caution)));
            acceptInvite = Ui.Button(b, "Accept (ends the current session)", () =>
            {
                session.Stop("accepted a Steam invite");
                if (GameBridge.Phase != GamePhase.Title) GameBridge.ReturnToTitle("accepted a Steam invite");
            }, UiIcon.Check);
            flow.Manage(acceptInvite.Rt);
            dismissInvite = Ui.Button(b, "Dismiss", () => { if (SteamLobby != null) SteamLobby.DismissInvite(); }, UiIcon.Close);
            flow.Manage(dismissInvite.Rt);
            steamState = flow.Manage(Ui.Text(b, "SteamState", "", 13, UiTheme.C(Palette.Text), TextAnchor.UpperLeft));
            hostSteam = Ui.Button(b, "Host via Steam", () => { if (SteamLobby != null) SteamLobby.Host(); }, UiIcon.Steam);
            flow.Manage(hostSteam.Rt);
            inviteOverlay = Ui.Button(b, "Invite friend (Steam overlay)", () => { if (SteamLobby != null) SteamLobby.OpenInviteDialog(); }, UiIcon.Person);
            flow.Manage(inviteOverlay.Rt);
            steamLobbyError = flow.Manage(Ui.Text(b, "LobbyError", "", 13, UiTheme.C(Palette.Danger), TextAnchor.UpperLeft));
            steamNotice = flow.Manage(Ui.Text(b, "Notice", "", 13, UiTheme.C(Palette.Caution), TextAnchor.UpperLeft));
            friendsHeader = Ui.Header(b, "Friends", 0f, 0f, 120f, UiIcon.Person);
            flow.Manage((RectTransform)friendsHeader.transform.parent);
            allFriends = new UToggle(b, "also friends not in WTTG2", showAllFriends, 0f, 0f, 240f);
            allFriends.Changed = v =>
            {
                showAllFriends = v;
                if (SteamLobby != null) SteamLobby.RefreshFriendsSoon();
            };
            flow.Manage(allFriends.Rt);
            friendsEmpty = flow.Manage(Ui.Text(b, "FriendsEmpty", "", 13, UiTheme.C(Palette.TextDim)));
            friendsContent = Ui.Scroll(b, "Friends", out friendsScroll);
            flow.Manage((RectTransform)friendsScroll.transform);

            // Direct tab
            directBusy = flow.Manage(Ui.Text(b, "DirectBusy", "A Steam session is running (see the Steam tab).", 13, UiTheme.C(Palette.Caution)));
            hostHeader = Ui.Header(b, "Host", 0f, 0f, w, UiIcon.Monitor);
            flow.Manage((RectTransform)hostHeader.transform.parent);
            portLabel = flow.Manage(Label(b, "PORT"));
            portField = flow.Manage(Ui.Input(b, "Port", portText, 5, false, "26950"));
            portField.contentType = InputField.ContentType.IntegerNumber;
            portField.onValueChanged.AddListener(s => portText = s);
            hostPwLabel = flow.Manage(Label(b, "PASSWORD"));
            hostPwField = flow.Manage(Ui.Input(b, "HostPassword", hostPassword, 32, true, "optional"));
            hostPwField.onValueChanged.AddListener(s => hostPassword = s);
            hostButton = Ui.Button(b, "Host", DoHost, UiIcon.Monitor);
            flow.Manage(hostButton.Rt);
            joinHeader = Ui.Header(b, "Join", 0f, 0f, w, UiIcon.Link);
            flow.Manage((RectTransform)joinHeader.transform.parent);
            addressLabel = flow.Manage(Label(b, "ADDRESS"));
            addressField = flow.Manage(Ui.Input(b, "Address", joinAddress, 64, false, "100.64.0.1:" + ProtocolInfo.DefaultPort));
            addressField.onValueChanged.AddListener(s => joinAddress = s);
            joinPwLabel = flow.Manage(Label(b, "PASSWORD"));
            joinPwField = flow.Manage(Ui.Input(b, "JoinPassword", joinPassword, 32, true, "optional"));
            joinPwField.onValueChanged.AddListener(s => joinPassword = s);
            joinButton = Ui.Button(b, "Join", DoJoin, UiIcon.Link);
            flow.Manage(joinButton.Rt);

            // Status
            statusHeader = Ui.Header(b, "Status", 0f, 0f, w, UiIcon.Signal);
            flow.Manage((RectTransform)statusHeader.transform.parent);
            status = flow.Manage(Ui.Text(b, "Status", "", 13, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono));
            phase = flow.Manage(Ui.Text(b, "Phase", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono));
            peer = flow.Manage(Ui.Text(b, "Peer", "", 12, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Mono));
            error = flow.Manage(Ui.Text(b, "Error", "", 13, UiTheme.C(Palette.Danger), TextAnchor.UpperLeft));
            guard = flow.Manage(Ui.Text(b, "Guard", "Your own save file is protected in this session.", 12, UiTheme.C(Palette.Ok)));
            stopButton = Ui.Button(b, "Disconnect", () => session.Stop("left from the menu"), UiIcon.Close, Palette.ButtonDanger);
            flow.Manage(stopButton.Rt);
            // the guest has no pause menu: leave the session first, or FollowHost would start the game again
            leaveButton = Ui.Button(b, "Leave to title", () =>
            {
                session.Stop("left to the title");
                GameBridge.ReturnToTitle("the guest left to the title");
                open = false;
            }, UiIcon.ChevronLeft);
            flow.Manage(leaveButton.Rt);
            closeButton = Ui.Button(b, "Close menu", () => open = false, UiIcon.Close);
            flow.Manage(closeButton.Rt);
            assistantButton = Ui.Button(b, "Web Assistant (fan tool; the panel is " + cfg.AssistantKey.Value + ")", cfg.OpenAssistant, UiIcon.Globe);
            flow.Manage(assistantButton.Rt);
            if (tab < 0) tab = SteamLobby != null && SteamLobby.Available ? TabSteam : TabDirect;
            tabs.Show(tab);
        }

        void BuildVariant(RectTransform b, float w)
        {
            variantLabel = flow.Manage(Label(b, "VARIANT"));
            variantTabs = new UTabBar(b, new[] { "Classic", "Operator + anomalies" }, new UiIcon?[] { UiIcon.Camera, UiIcon.Flag }, i =>
            {
                cfg.Variant.Value = i == 1 ? OperatorVariant.Anomalies : OperatorVariant.Classic;
                cfg.File.Save();
            }, 0f, 0f, w - 70f, 26f);
            flow.Manage(variantTabs.Rt);
            difficultyLabel = flow.Manage(Label(b, "PRESET"));
            difficultyTabs = new UTabBar(b, new[] { "Calm", "Normal", "Hard" }, null, i =>
            {
                cfg.AnomalyDifficulty.Value = (AnomalyDifficulty)i;
                cfg.File.Save();
            }, 0f, 0f, w - 70f, 24f);
            difficultyTabs.Tab(0).Tip("Calm: slower, a higher danger limit, only big props, a reference view (Tab); the limit sends a blackout first");
            difficultyTabs.Tab(1).Tip("Normal: the planned pace, a reference view (Tab); the limit sends the cult first");
            difficultyTabs.Tab(2).Tip("Hard: fast, a low limit, smaller props and short moves, no reference view; the limit sends the hitman first");
            flow.Manage(difficultyTabs.Rt);
            clearToggle = new UToggle(b, "Reports clear anomalies (a wrong report locks reporting for 30 s)", cfg.ReportsClear.Value, 0f, 0f, w);
            clearToggle.Changed = v =>
            {
                cfg.ReportsClear.Value = v;
                cfg.File.Save();
            };
            flow.Manage(clearToggle.Rt);
            coinsToggle = new UToggle(b, "DOS coins for the hacker per correct report", cfg.CoinsPerReport.Value > 0, 0f, 0f, w - 150f);
            coinsToggle.Changed = v =>
            {
                cfg.CoinsPerReport.Value = v ? Mathf.Max(1, lastCoins) : 0;
                cfg.File.Save();
            };
            flow.Manage(coinsToggle.Rt);
            coinsLess = Ui.Button(b, "-", () => StepCoins(-1), null, null, 13);
            flow.Manage(coinsLess.Rt);
            coinsText = flow.Manage(Ui.Text(b, "Coins", "", 13, UiTheme.C(Palette.Text), TextAnchor.MiddleCenter, FontRole.Mono));
            coinsMore = Ui.Button(b, "+", () => StepCoins(1), null, null, 13);
            flow.Manage(coinsMore.Rt);
            scoreToggle = new UToggle(b, "Score card at the end of the run", cfg.ShowScore.Value, 0f, 0f, w);
            scoreToggle.Changed = v =>
            {
                cfg.ShowScore.Value = v;
                cfg.File.Save();
            };
            flow.Manage(scoreToggle.Rt);
            variantNote = flow.Manage(Ui.Text(b, "VariantNote", "", 12, UiTheme.C(Palette.Caution)));
            variantInfo = flow.Manage(Ui.Text(b, "VariantInfo", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft));
            lastScore = flow.Manage(Ui.Text(b, "LastScore", "", 12, UiTheme.C(Palette.Accent)));
            if (cfg.CoinsPerReport.Value > 0) lastCoins = cfg.CoinsPerReport.Value;
        }

        int lastCoins = AnomalySettings.DefaultCoins;

        void StepCoins(int d)
        {
            int c = AnomalySettings.ClampCoins((cfg.CoinsPerReport.Value > 0 ? cfg.CoinsPerReport.Value : lastCoins) + d);
            c = Mathf.Max(1, c);
            lastCoins = c;
            cfg.CoinsPerReport.Value = c;
            cfg.File.Save();
        }

        /// <summary>
        /// The variant block: the host sets it (locked while its game is live: it applies to the next New Game, R50); the guest
        /// sees the host's settings read-only (from Welcome, later the snapshots). The last run's score stays here (R58).
        /// </summary>
        void RefreshVariant(float w)
        {
            bool operatorMode = (session.Active ? session.Mode : cfg.Mode.Value) == ModeId.Operator;
            bool guest = session.Active && session.Role == Role.Guest;
            if (!operatorMode) return;
            ScoreCard last = guest ? Plugin.Instance.OperatorGuest.Anomalies.Board.LastRunScore : Plugin.Instance.AnomalyHost.LastScore;
            if (guest)
            {
                AnomalySettings hs = Plugin.Instance.OperatorGuest.Anomalies.Board.Snapshots > 0 ? Plugin.Instance.OperatorGuest.Anomalies.Board.Settings
                    : session.Guest != null && session.Guest.Welcome != null ? session.Guest.Welcome.Anomalies : null;
                Ui.Set(variantInfo, "The host's variant: " + (hs != null ? hs.Describe() : "Classic"));
                flow.Row(variantInfo, Mathf.Max(18f, variantInfo.preferredHeight), 6f);
            }
            else
            {
                AnomalySettings s = Plugin.Instance.AnomalySettingsNow;
                bool editable = GameBridge.Phase != GamePhase.Live;
                variantTabs.Show(s.On ? 1 : 0);
                variantTabs.SetInteractable(editable && !Plugin.Instance.Args.Anomalies.HasValue);
                flow.Side(variantLabel.rectTransform, 0f, 26f, 64f);
                flow.Row(variantTabs.Rt, 26f, 6f, 70f);
                if (s.On)
                {
                    difficultyTabs.Show((int)s.Difficulty);
                    difficultyTabs.SetInteractable(editable);
                    flow.Side(difficultyLabel.rectTransform, 0f, 24f, 64f);
                    flow.Row(difficultyTabs.Rt, 24f, 6f, 70f);
                    clearToggle.Set(s.ReportsClear);
                    clearToggle.Interactable = editable;
                    flow.Row(clearToggle.Rt, 22f, 4f);
                    coinsToggle.Set(s.CoinsPerReport > 0);
                    coinsToggle.Interactable = editable;
                    coinsLess.Interactable = editable && s.CoinsPerReport > 1;
                    coinsMore.Interactable = editable && s.CoinsPerReport > 0 && s.CoinsPerReport < AnomalySettings.MaxCoins;
                    Ui.Set(coinsText, s.CoinsPerReport > 0 ? s.CoinsPerReport + " DOS" : "off");
                    flow.Side(coinsToggle.Rt, 0f, 22f, w - 150f);
                    flow.Side(coinsLess.Rt, w - 142f, 22f, 30f);
                    flow.Side(coinsText.rectTransform, w - 108f, 22f, 72f);
                    flow.Row(coinsMore.Rt, 22f, 4f, w - 32f, 30f);
                    scoreToggle.Set(s.ShowScore);
                    scoreToggle.Interactable = editable;
                    flow.Row(scoreToggle.Rt, 22f, 4f);
                }
                if (!editable || Plugin.Instance.Args.Anomalies.HasValue)
                {
                    Ui.Set(variantNote, !editable ? "Locked while your game runs: changes apply to the next New Game." : "The variant is set on the command line (-mp-anomalies).");
                    flow.Row(variantNote, 18f, 4f);
                }
                if (s.On)
                {
                    Ui.Set(variantInfo, "The operator also watches the feeds for anomalies (things wrong in the picture, only on the operator's cameras) and reports them with R. Missed ones raise the danger; at the limit a real threat comes for you. Your friend needs WTTG2MP 0.9.0.");
                    flow.Row(variantInfo, Mathf.Max(18f, variantInfo.preferredHeight), 6f);
                }
            }
            if (last != null)
            {
                Ui.Set(lastScore, "Last run: " + last.Points + " points, grade " + last.Grade + " (" + last.Found + " found, " + last.Missed + " missed, " + last.FalseReports + " false)");
                flow.Row(lastScore, 18f, 6f);
            }
        }

        /// <summary>
        /// The cheat switches: the host's (locked while its game runs: it applies to the next New Game, like the variant), the
        /// single player's own (no session), and for the guest the host's switch read-only.
        /// </summary>
        void RefreshCheats()
        {
            bool live = GameBridge.Phase == GamePhase.Live;
            if (session.Active && session.Role == Role.Guest)
            {
                Ui.Set(cheatsInfo, "The host's cheats: " + (Plugin.Instance.Cheats.Enabled ? "ON (" + (session.Mode == ModeId.Operator ? "the console's CHEATS tab" : cfg.CheatsKey.Value.ToString()) + ")" : "off"));
                flow.Row(cheatsInfo, 18f, 6f);
                return;
            }
            bool hostLive = session.IsHosting && live;
            bool modeB = Plugin.Instance.ModeNow == ModeId.Director;
            cheatsToggle.Set(!modeB && (hostLive ? session.Host.Cheats : cfg.HostCheats.Value));
            cheatsToggle.Interactable = !hostLive && !modeB;
            flow.Row(cheatsToggle.Rt, 22f, 4f);
            if (modeB && session.Active)
            {
                Ui.Set(cheatsInfo, "Mode B has no cheats (they would void the director or bypass the budget).");
                flow.Row(cheatsInfo, 18f, 6f);
                return;
            }
            if (!session.Active)
            {
                spCheatsToggle.Set(cfg.SinglePlayerCheats.Value);
                flow.Row(spCheatsToggle.Rt, 22f, 4f);
            }
            if (hostLive)
            {
                Ui.Set(cheatsInfo, "Cheats are locked while your game runs: the switch applies to the next New Game.");
                flow.Row(cheatsInfo, 18f, 6f);
            }
            else flow.Space(4f);
        }

        /// <summary>
        /// The game's microphone check: the host's switch (locked while its game runs: the game opens the microphone when the world
        /// goes live); a guest's game never listens in a session.
        /// </summary>
        void RefreshMic()
        {
            if (session.Active && session.Role == Role.Guest)
            {
                Ui.Set(micInfo, "The game's microphone check is off for you in this session (voice chat is safe).");
                flow.Row(micInfo, 18f, 6f);
                return;
            }
            bool hostLive = session.IsHosting && GameBridge.Phase == GamePhase.Live;
            micToggle.Set(cfg.GameMicrophone.Value);
            micToggle.Interactable = !hostLive;
            flow.Row(micToggle.Rt, 22f, 4f);
            if (hostLive)
            {
                Ui.Set(micInfo, "Locked while your game runs: the switch applies to the next New Game.");
                flow.Row(micInfo, 18f, 6f);
            }
            else flow.Space(4f);
        }

        /// <summary>
        /// Mode B: the host's budget preset and the "director only" switch (locked while its game runs, R50), the guest's read-only view
        /// of the host's settings (from Welcome, later the director states), and the last night's result.
        /// </summary>
        void RefreshDirector(float w)
        {
            bool modeB = (session.Active ? session.Mode : cfg.Mode.Value) == ModeId.Director;
            if (!modeB) return;
            bool guest = session.Active && session.Role == Role.Guest;
            Core.Director.DirectorSummary last = guest ? Plugin.Instance.DirectorGuest.Board.Summary : Plugin.Instance.Toasts.LastSummary;
            if (guest)
            {
                Core.Director.DirectorSettings hs = Plugin.Instance.DirectorGuest.Board.Settings
                    ?? (session.Guest != null && session.Guest.Welcome != null ? session.Guest.Welcome.Director : null);
                Ui.Set(directorInfo, "The host's director settings: " + (hs != null ? hs.Describe() : "-"));
                flow.Row(directorInfo, Mathf.Max(18f, directorInfo.preferredHeight), 6f);
            }
            else
            {
                Core.Director.DirectorSettings s = Plugin.Instance.DirectorSettingsNow;
                bool editable = GameBridge.Phase != GamePhase.Live;
                directorBudgetTabs.Show((int)s.Budget);
                directorBudgetTabs.SetInteractable(editable && !Plugin.Instance.Args.DirectorBudget.HasValue);
                flow.Side(directorLabel.rectTransform, 0f, 24f, 64f);
                flow.Row(directorBudgetTabs.Rt, 24f, 6f, 70f);
                directorOnlyToggle.Set(s.Source == Core.Director.DirectorSource.DirectorOnly);
                directorOnlyToggle.Interactable = editable;
                flow.Row(directorOnlyToggle.Rt, 22f, 4f);
                Ui.Set(directorInfo, (editable ? "" : "Locked while your game runs: changes apply to the next New Game. ") + s.Describe() + ". More numbers: [Director] in wttg2mp.cfg.");
                flow.Row(directorInfo, Mathf.Max(18f, directorInfo.preferredHeight), 6f);
                // the hold as a line while the night runs (plan "The host's screen", review L-8)
                Modes.Director.DirectorHost dh = Plugin.Instance.DirectorHost;
                string hold = !session.Active || GameBridge.Phase != GamePhase.Live || dh == null ? null
                    : dh.Holding ? "The game's own threats are held (the police trace still runs): the director sends them."
                    : dh.HoldLifted ? "The director left: the game's own threats are back."
                    : null;
                if (hold != null)
                {
                    Ui.Set(directorHold, hold);
                    flow.Row(directorHold, Mathf.Max(18f, directorHold.preferredHeight), 6f);
                }
            }
            if (last != null)
            {
                Ui.Set(directorLast, "Last night: " + Core.Director.DirectorRun.ResultText(last.Result) + " - " + last.Cause);
                flow.Row(directorLast, Mathf.Max(18f, directorLast.preferredHeight), 6f);
            }
        }

        /// <summary>
        /// Mode D: the host's death rule, the same-web switch and the game's threat rate (locked while its game runs, R50), the guest's
        /// read-only view of the host's settings, and the last race's result.
        /// </summary>
        void RefreshVersus(float w)
        {
            bool modeD = (session.Active ? session.Mode : cfg.Mode.Value) == ModeId.Versus;
            if (!modeD) return;
            bool guest = session.Active && session.Role == Role.Guest;
            if (guest)
            {
                Core.Versus.VersusSettings hs = session.Guest != null && session.Guest.Welcome != null ? session.Guest.Welcome.Versus : null;
                Modes.Versus.VersusSide vs = Plugin.Instance.Versus;
                if (vs != null && vs.InRace) hs = vs.Settings;
                Ui.Set(versusInfo, "The host's race settings: " + (hs != null ? hs.Describe() : "-"));
                flow.Row(versusInfo, Mathf.Max(18f, versusInfo.preferredHeight), 6f);
            }
            else
            {
                Core.Versus.VersusSettings s = Plugin.Instance.VersusSettingsNow;
                bool editable = GameBridge.Phase != GamePhase.Live;
                versusDeathTabs.Show((int)s.Death);
                versusDeathTabs.SetInteractable(editable && !Plugin.Instance.Args.VersusDeath.HasValue);
                flow.Side(versusLabel.rectTransform, 0f, 24f, 64f);
                flow.Row(versusDeathTabs.Rt, 24f, 6f, 70f);
                versusWebToggle.Set(s.SameWeb);
                versusWebToggle.Interactable = editable;
                flow.Row(versusWebToggle.Rt, 22f, 4f);
                Ui.Set(versusThreats, "The game's own threats: " + s.GameThreatPercent + "% of single player");
                versusThreatsLess.Interactable = editable && s.GameThreatPercent > 0;
                versusThreatsMore.Interactable = editable && s.GameThreatPercent < 100;
                flow.Row(versusThreats, 22f, 4f, w - 76f, 38f);
                flow.Side(versusThreatsLess.Rt, w - 72f, 22f, 30f);
                flow.Side(versusThreatsMore.Rt, w - 36f, 22f, 30f);
                Ui.Set(versusInfo, (editable ? "" : "Locked while your game runs: changes apply to the next New Game. ") + s.Describe() + ". Attack prices in DOS coins (F5 in the race): " + (s.Prices ?? new Core.Versus.VersusPrices()).Format().Replace(",", ", ") + ". More numbers: [Versus] in wttg2mp.cfg.");
                flow.Row(versusInfo, Mathf.Max(18f, versusInfo.preferredHeight), 6f);
            }
            Core.Versus.VersusSummary last = Plugin.Instance.Versus != null ? Plugin.Instance.Versus.LastSummary : null;
            if (last != null)
            {
                Core.Versus.VersusSide self = session.Role == Role.Guest ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host;
                Ui.Set(versusLast, "Last race: " + Core.Versus.VersusNames.Verdict(last.VerdictFor(self)) + " - " + last.Cause);
                flow.Row(versusLast, Mathf.Max(18f, versusLast.preferredHeight), 6f);
            }
        }

        static Text Label(Transform parent, string s)
        {
            Text t = Ui.Text(parent, "Label_" + s, s, 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            t.fontStyle = FontStyle.Bold;
            return t;
        }

        void Refresh()
        {
            float w = WinW - 24f;
            win.SetTitle("Multiplayer.exe  ·  WTTG2MP " + Plugin.Version + "   [" + cfg.MenuKey.Value + "]");
            flow.Begin(0f, w);
            flow.Side(nameLabel.rectTransform, 0f, 26f, 64f);
            flow.Row((RectTransform)nameField.transform, 26f, 8f, 70f);
            if (!nameField.isFocused && nameField.text != EffectiveName) nameField.text = EffectiveName;
            nameField.interactable = string.IsNullOrEmpty(NameOverride);

            if (session.Active)
            {
                string you = session.Mode == ModeId.Versus ? "  (hacker vs " + (session.PeerName ?? "your rival") + ")"
                    : session.Mode == ModeId.Director ? (session.Role == Role.Host ? "  (you are the hacker)" : "  (you are the director)")
                    : session.Mode == ModeId.Operator ? (session.Role == Role.Host ? "  (you are the hacker)" : "  (you are the operator)")
                    : session.Mode == ModeId.Guard ? (session.Role == Role.Host ? "  (you are the hacker)" : "  (you are the guard, feed: " + cfg.FeedKey.Value + ")") : "";
                Ui.Set(modeActive, "Mode: " + ProtocolInfo.ModeName(session.Mode) + you);
                flow.Row(modeActive, 22f, 6f);
            }
            else
            {
                int cur = System.Array.IndexOf(Modes, cfg.Mode.Value);
                if (cur < 0) cur = 0;
                modeTabs.Show(cur);
                flow.Side(modeLabel.rectTransform, 0f, 26f, 64f);
                flow.Row(modeTabs.Rt, 26f, 6f, 70f);
                Ui.Set(modeText, cfg.Mode.Value == ModeId.Operator
                    ? "The host plays; the guest has no body and watches the cameras, switches lights, locks the main door, uses the breaker, knocks and pings. Both pick this mode (a Steam guest follows the host's mode)."
                    : cfg.Mode.Value == ModeId.Director
                    ? "Director: the host is the hacker and plays a normal night; the guest is the director: the cameras, the map and the hacker's PC, and a deck of the game's own threats bought with points that grow over time. The hacker can always survive with correct play. Both need WTTG2MP 0.13.0."
                    : cfg.Mode.Value == ModeId.Versus
                    ? "Hacker vs Hacker: two hackers, two apartments, one race. Each plays a full night in their own world on the same deep web; the first to reach the ending wins. A small panel shows the rival's progress. Either player's pause holds both worlds. Both need WTTG2MP 0.15.0."
                    : cfg.Mode.Value == ModeId.Guard
                    ? "Hacker + Guard: the host is the hacker at the PC; the guest walks the building as the guard: doors, lights, the breaker, fetching boxes from the dead drop, motion sensors, the doll maker's marker, and a live feed of the hacker's PC. Threats can hunt the guard too (a dead guard watches the cameras, then respawns in the lobby). Both need WTTG2MP 0.12.1."
                    : "Both walk around the apartment; the guest's world mirrors the host's.");
                flow.Row(modeText, cfg.Mode.Value == ModeId.GhostTest ? 18f : 48f, 6f);
                if (SteamLobby != null) SteamLobby.Mode = cfg.Mode.Value;
            }
            if (cfg.Mode.Value == ModeId.Operator && (!session.Active || session.Role == Role.Host))
            {
                allowToggle.Set(cfg.AllowRemoteActions.Value);
                flow.Row(allowToggle.Rt, 22f, 8f);
            }
            if (cfg.Mode.Value == ModeId.Guard && (!session.Active || session.Role == Role.Host))
            {
                guardDeathToggle.Set(cfg.CoopDeathEndsRun.Value);
                flow.Row(guardDeathToggle.Rt, 22f, 8f);
            }
            RefreshVariant(w);
            RefreshDirector(w);
            RefreshVersus(w);
            RefreshCheats();
            RefreshMic();

            if (tab < 0) tab = SteamLobby != null && SteamLobby.Available ? TabSteam : TabDirect;
            tabs.Show(tab);
            flow.Space(4f);
            flow.Row(tabs.Rt, 28f, 10f);
            if (tab == TabSteam) RefreshSteam(w);
            else RefreshDirect(w);

            flow.Space(6f);
            flow.Row((RectTransform)statusHeader.transform.parent, 20f, 4f);
            Ui.Set(status, session.StatusText);
            flow.Row(status, Mathf.Max(18f, status.preferredHeight), 2f);
            Ui.Set(phase, "Game: " + GameBridge.Phase + (GameBridge.Phase == GamePhase.Live ? (GameBridge.LeetMode ? " (1337)" : " (normal)") : ""));
            flow.Row(phase, 18f, 2f);
            if (session.PeerConnected)
            {
                double rtt = session.RttMs;
                Ui.Set(peer, "Peer: " + session.PeerName + "   RTT: " + (rtt < 0 ? "-" : ((int)rtt) + " ms") + (session.ViaSteam ? "   (Steam)" : ""));
                flow.Row(peer, 18f, 2f);
            }
            string err = uiError ?? session.SessionError;
            if (!string.IsNullOrEmpty(err))
            {
                Ui.Set(error, "Last error: " + err);
                flow.Row(error, Mathf.Max(18f, error.preferredHeight), 2f);
            }
            if (Patches.SaveGuard.Blocked) flow.Row(guard, 18f, 2f);
            flow.Space(6f);
            flow.Row(assistantButton.Rt, 26f, 4f);
            float bw = (w - 8f) / 3f;
            int n = 0;
            if (session.Active)
            {
                stopButton.SetText(session.Role == Role.Host ? "Stop hosting" : "Disconnect");
                flow.Side(stopButton.Rt, 0f, 28f, bw);
                n++;
                if (session.Role == Role.Guest && GameBridge.Phase == GamePhase.Live)
                {
                    flow.Side(leaveButton.Rt, n * (bw + 4f), 28f, bw);
                    n++;
                }
            }
            if (GameBridge.Phase == GamePhase.Live)
            {
                flow.Side(closeButton.Rt, n * (bw + 4f), 28f, bw);
                n++;
            }
            if (n > 0) flow.Space(32f);
            flow.End();
            float h = UWindow.TitleHeight + 8f + flow.Y + 12f;
            UiRoot root = UiRoot.Get();
            h = Mathf.Min(h, root.Height - 32f);
            Vector2 pos = win.Rt.anchoredPosition;
            Ui.Place(win.Rt, pos.x, -pos.y, WinW, h);
        }

        void RefreshSteam(float w)
        {
            SteamLobby sl = SteamLobby;
            if (sl == null || !sl.Available)
            {
                Ui.Set(steamError, "Steam is not available: " + SteamGate.UnavailableReason + ".");
                flow.Row(steamError, Mathf.Max(18f, steamError.preferredHeight), 4f);
                flow.Row(steamHint, 18f, 4f);
                return;
            }
            Ui.Set(steamSignedIn, "Signed in to Steam as " + SteamGate.LocalName);
            flow.Row(steamSignedIn, 18f, 6f);
            bool onTitle = GameBridge.Phase == GamePhase.Title;
            if (sl.PendingLobby != 0)
            {
                Ui.Set(steamInvite, "Invite: " + sl.PendingFrom + (session.Active ? "" : onTitle ? "   joining..." : "   go to the title screen: it joins by itself"));
                flow.Row(steamInvite, 18f, 4f);
                if (session.Active) flow.Side(acceptInvite.Rt, 0f, 26f, w - 110f);
                flow.Row(dismissInvite.Rt, 26f, 6f, w - 100f, 100f);
            }
            switch (sl.State)
            {
                case SteamLobbyState.None:
                    if (session.Active && !session.ViaSteam)
                    {
                        Ui.Set(steamState, "A Direct IP session is running (see the other tab).");
                        flow.Row(steamState, 18f, 4f);
                        break;
                    }
                    hostSteam.Interactable = !session.Active;
                    flow.Row(hostSteam.Rt, 28f, 4f);
                    Ui.Set(steamState, "Your friend joins by accepting your Steam invite, or by picking you in their list below.");
                    flow.Row(steamState, 34f, 4f);
                    break;
                case SteamLobbyState.Creating:
                    Ui.Set(steamState, "Creating the Steam lobby...");
                    flow.Row(steamState, 18f, 4f);
                    break;
                case SteamLobbyState.Hosting:
                    Ui.Set(steamState, "Steam lobby open (" + sl.MemberCount + "/2 players, friends only)");
                    flow.Row(steamState, 18f, 4f);
                    flow.Row(inviteOverlay.Rt, 28f, 4f);
                    break;
                case SteamLobbyState.Joining:
                    Ui.Set(steamState, "Joining the host's Steam lobby...");
                    flow.Row(steamState, 18f, 4f);
                    break;
                case SteamLobbyState.Joined:
                    Ui.Set(steamState, "In the host's Steam lobby.");
                    flow.Row(steamState, 18f, 4f);
                    break;
            }
            if (!string.IsNullOrEmpty(sl.Error))
            {
                Ui.Set(steamLobbyError, sl.Error);
                flow.Row(steamLobbyError, Mathf.Max(18f, steamLobbyError.preferredHeight), 4f);
            }
            if (!string.IsNullOrEmpty(sl.Notice))
            {
                Ui.Set(steamNotice, sl.Notice);
                flow.Row(steamNotice, Mathf.Max(18f, steamNotice.preferredHeight), 4f);
            }
            flow.Space(4f);
            flow.Side((RectTransform)friendsHeader.transform.parent, 0f, 20f, 120f);
            allFriends.Set(showAllFriends);
            flow.Row(allFriends.Rt, 22f, 4f, w - 230f, 230f);
            List<SteamFriend> list = sl.Friends(showAllFriends);
            if (list.Count == 0)
            {
                Ui.Set(friendsEmpty, showAllFriends ? "No friends online." : "No friend is playing Welcome to the Game II right now.");
                flow.Row(friendsEmpty, 18f, 4f);
                return;
            }
            bool canJoin = onTitle && !session.Active && sl.State == SteamLobbyState.None;
            while (friendRows.Count < list.Count) friendRows.Add(NewFriendRow(w));
            for (int i = 0; i < friendRows.Count; i++)
            {
                FriendRow r = friendRows[i];
                bool on = i < list.Count;
                Ui.SetActive(r.Rt, on);
                if (!on) continue;
                SteamFriend f = list[i];
                r.Friend = f;
                r.HasFriend = true;
                Ui.Place(r.Rt, 0f, i * 28f, w - 8f, 26f);
                Ui.Set(r.Name, f.Name + (f.Lobby != 0 ? "  (hosting)" : f.InThisGame ? "  (in WTTG2)" : ""));
                r.Invite.SetActive(sl.State == SteamLobbyState.Hosting);
                bool join = f.Lobby != 0 && sl.State != SteamLobbyState.Hosting;
                r.Join.SetActive(join);
                if (join)
                {
                    r.Join.Interactable = canJoin;
                    r.Join.SetText(onTitle ? "Join" : "Join (title)");
                }
            }
            friendsContent.sizeDelta = new Vector2(0f, list.Count * 28f);
            flow.Row((RectTransform)friendsScroll.transform, Mathf.Min(150f, 28f * list.Count + 4f), 4f);
        }

        FriendRow NewFriendRow(float w)
        {
            var r = new FriendRow();
            Image back = Ui.Image(friendsContent, "Friend", UiTheme.Panel(4), UiTheme.C(Palette.GlassLight, 0.5f));
            r.Rt = back.rectTransform;
            Image ic = Ui.Icon(r.Rt, UiIcon.Person, UiTheme.C(Palette.Accent));
            Ui.Place(ic.rectTransform, 6f, 5f, 16f, 16f);
            r.Name = Ui.Text(r.Rt, "Name", "", 13, UiTheme.C(Palette.Text));
            Ui.Place(r.Name.rectTransform, 28f, 0f, w - 200f, 26f);
            FriendRow self = r;
            r.Invite = Ui.Button(r.Rt, "Invite", () => { if (SteamLobby != null && self.HasFriend) SteamLobby.Invite(self.Friend); }, null, null, 12).At(w - 170f, 2f, 76f, 22f);
            r.Join = Ui.Button(r.Rt, "Join", () => { if (SteamLobby != null && self.HasFriend) SteamLobby.Join(self.Friend.Lobby, self.Friend.Name); }, null, null, 12).At(w - 90f, 2f, 80f, 22f);
            return r;
        }

        void RefreshDirect(float w)
        {
            bool idle = !session.Active;
            if (session.Active && session.ViaSteam) flow.Row(directBusy, 18f, 4f);
            flow.Row((RectTransform)hostHeader.transform.parent, 20f, 6f);
            flow.Side(portLabel.rectTransform, 0f, 26f, 44f);
            flow.Side((RectTransform)portField.transform, 48f, 26f, 80f);
            flow.Side(hostPwLabel.rectTransform, 140f, 26f, 76f);
            flow.Row((RectTransform)hostPwField.transform, 26f, 6f, 218f);
            portField.interactable = idle;
            hostPwField.interactable = idle;
            hostButton.Interactable = idle;
            flow.Row(hostButton.Rt, 28f, 10f);
            flow.Row((RectTransform)joinHeader.transform.parent, 20f, 6f);
            flow.Side(addressLabel.rectTransform, 0f, 26f, 76f);
            flow.Row((RectTransform)addressField.transform, 26f, 4f, 80f);
            flow.Side(joinPwLabel.rectTransform, 0f, 26f, 76f);
            flow.Row((RectTransform)joinPwField.transform, 26f, 6f, 80f);
            addressField.interactable = idle;
            joinPwField.interactable = idle;
            bool canJoin = GameBridge.Phase == GamePhase.Title;
            joinButton.Interactable = idle && canJoin;
            joinButton.SetText(canJoin ? "Join" : "Join (go to the title screen first)");
            flow.Row(joinButton.Rt, 28f, 4f);
        }

        void DoHost()
        {
            uiError = null;
            int port;
            if (!int.TryParse(portText, out port) || port <= 0 || port > 65535)
            {
                uiError = "port must be 1-65535";
                return;
            }
            SaveSettings(port);
            if (session.StartHost(port, hostPassword, EffectiveName, cfg.Mode.Value))
                MpLog.Info("hosting from the menu on port " + port);
        }

        void DoJoin()
        {
            uiError = null;
            string h;
            int p;
            if (!Address.TrySplit(joinAddress, ProtocolInfo.DefaultPort, out h, out p))
            {
                uiError = "address must look like 100.64.0.1:" + ProtocolInfo.DefaultPort;
                return;
            }
            SaveSettings(0);
            session.StartJoin(joinAddress, joinPassword, EffectiveName, cfg.Mode.Value, 0);
        }

        void SaveSettings(int port)
        {
            if (string.IsNullOrEmpty(NameOverride)) cfg.PlayerName.Value = playerName;
            if (port > 0) cfg.HostPort.Value = port;
            cfg.HostPassword.Value = hostPassword ?? "";
            cfg.JoinAddress.Value = joinAddress ?? "";
            cfg.JoinPassword.Value = joinPassword ?? "";
            cfg.File.Save();
        }
    }
}
