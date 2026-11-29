using System.IO;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Game
{
    /// <summary>Lobby settings persisted in BepInEx/config/wttg2mp.cfg.</summary>
    internal sealed class MpConfig
    {
        public readonly ConfigFile File;
        public readonly ConfigEntry<string> PlayerName;
        public readonly ConfigEntry<int> HostPort;
        public readonly ConfigEntry<string> HostPassword;
        public readonly ConfigEntry<string> JoinAddress;
        public readonly ConfigEntry<string> JoinPassword;
        public readonly ConfigEntry<KeyCode> MenuKey;
        public readonly ConfigEntry<KeyCode> MirrorOverlayKey;
        public readonly ConfigEntry<KeyCode> CameraPickKey;
        public readonly ConfigEntry<ModeId> Mode;
        public readonly ConfigEntry<bool> AllowRemoteActions;
        public readonly ConfigEntry<float> ThumbnailsPerSecond;
        public readonly ConfigEntry<int> FeedMemoryMB;
        public readonly ConfigEntry<bool> NightVision;
        public readonly ConfigEntry<OperatorVariant> Variant;
        public readonly ConfigEntry<AnomalyDifficulty> AnomalyDifficulty;
        public readonly ConfigEntry<bool> ReportsClear;
        public readonly ConfigEntry<int> CoinsPerReport;
        public readonly ConfigEntry<bool> ShowScore;
        public readonly ConfigEntry<bool> AnomalyCuesForHacker;
        public readonly ConfigEntry<bool> HostCheats;
        public readonly ConfigEntry<bool> GameMicrophone;
        public readonly ConfigEntry<bool> SinglePlayerCheats;
        public readonly ConfigEntry<KeyCode> CheatsKey;
        public readonly ConfigEntry<KeyCode> FeedKey;
        public readonly ConfigEntry<KeyCode> AssistantKey;
        public readonly ConfigEntry<string> AssistantUrl;
        public readonly ConfigEntry<bool> PlayerModel;
        public readonly ConfigEntry<bool> FaceBlur;
        public readonly ConfigEntry<string> HackerSuit, HackerShirt, HackerHair, GuardSuit, GuardShirt, GuardHair;
        public readonly ConfigEntry<bool> CoopDeathEndsRun, CoopHitmanHuntsGuard, CoopHitmanAmbushesGuard, CoopBreatherHuntsGuard;
        public readonly ConfigEntry<float> CoopDownSeconds, CoopLockPickDelay, CoopHuntGrace, CoopCultGuardWeight, CoopCultGuardAloneWeight;
        public readonly ConfigEntry<Core.Director.DirectorBudget> DirectorBudget;
        public readonly ConfigEntry<Core.Director.DirectorSource> DirectorSource;
        public readonly ConfigEntry<Core.Director.LucasFrom> DirectorLucasFrom;
        public readonly ConfigEntry<Core.Director.HackerCue> DirectorCue;
        public readonly ConfigEntry<bool> DirectorWinner;
        public readonly ConfigEntry<int> DirectorStartPoints, DirectorCap;
        public readonly ConfigEntry<float> DirectorRegenSeconds, DirectorRespiteLethal, DirectorRespiteAny, DirectorOpeningGrace, DirectorTrapExpiry;
        // Mode D "Hacker vs Hacker" (plan M8 + M9, owner answers of 10 Nov 2026): the host's file decides; locked while the host's game runs.
        public readonly ConfigEntry<Core.Versus.VersusDeath> VersusDeath;
        public readonly ConfigEntry<bool> VersusSameWeb, VersusForgetKey, VersusCue;
        public readonly ConfigEntry<float> VersusKnockoutSeconds, VersusCueLeadMin, VersusCueLeadMax, VersusSeedTimeout;
        public readonly ConfigEntry<int> VersusCoinLoss, VersusNotesLoss, VersusGameThreats, VersusNoCue, VersusCountdown, VersusTipOff;
        public readonly ConfigEntry<string> VersusPrices;
        public readonly ConfigEntry<KeyCode> VersusDeckKey;

        public MpConfig()
        {
            File = new ConfigFile(Path.Combine(Paths.ConfigPath, "wttg2mp.cfg"), true);
            PlayerName = File.Bind("General", "PlayerName", "Player", "Name shown above your ghost on the other PC.");
            MenuKey = File.Bind("General", "MenuKey", KeyCode.F8, "Opens and closes the multiplayer menu.");
            MirrorOverlayKey = File.Bind("Debug", "MirrorOverlayKey", KeyCode.F11, "Shows the world-mirror debug overlay in a live game.");
            CheatsKey = File.Bind("Cheats", "PanelKey", KeyCode.F9, "Opens and closes the cheat panel in a live game (when cheats are on).");
            FeedKey = File.Bind("Guard", "FeedKey", KeyCode.F7, "Mode A, the guard: hides and shows the hacker feed (the hacker's PC activity) at the top right.");
            AssistantKey = File.Bind("Assistant", "Key", KeyCode.F6, "Opens or closes our own Assistant panel (keys, sites, wifi, notes; any mode, also in single player and on the title screen). The panel has a button that opens the fan tool WTTG2 Assistant in your web browser.");
            AssistantUrl = File.Bind("Assistant", "Url", Core.Ui.AssistantLink.DefaultUrl, "The address the panel's web button and the F8 menu's web button open (only http and https; anything else uses the default).");
            HostCheats = File.Bind("Cheats", "AllowInMultiplayer", false, "Host: cheats for both players in the next game (the lobby's Cheats switch; locked while your game runs).");
            GameMicrophone = File.Bind("Host", "GameMicrophone", false, "Host, every multiplayer mode: the game's own microphone check (Lucas hears loud sounds while he searches the room). Off by default because your voice chat would be heard; your game's own Mic option is kept and never rewritten. Single player is unchanged.");
            SinglePlayerCheats = File.Bind("Cheats", "AllowInSinglePlayer", false, "Single player (no session): the cheat panel on the cheat key works for you.");
            // 0.9.2 and older had the mirror overlay on F9, which is now the cheat panel's key.
            if (MirrorOverlayKey.Value == CheatsKey.Value) MirrorOverlayKey.Value = KeyCode.F11;
            CameraPickKey = File.Bind("Debug", "CameraPickKey", KeyCode.F10, "In a live game (not as the operator): appends your current view as a new operator camera to wttg2mp.cameras.cfg.");
            Mode = File.Bind("General", "Mode", ModeId.GhostTest, "Session mode: GhostTest (both walk around), Operator (the guest watches the cameras and helps; mode E), Guard (the guest walks the building as the guard; mode A), Director (the guest sends the threats; mode B) or Versus (two hackers race in their own worlds; mode D).");
            AllowRemoteActions = File.Bind("Host", "AllowRemoteActions", true, "Operator mode: the operator may switch lights, lock the main door, use the breaker, knock and ping.");
            ThumbnailsPerSecond = File.Bind("Operator", "ThumbnailsPerSecond", 8f, "Operator console: thumbnail renders per second, shared round robin by the visible page's cameras (the big view is always live).");
            FeedMemoryMB = File.Bind("Operator", "FeedMemoryMB", 8, "Operator console: the most video memory the thumbnails may use, in MB (they get smaller to fit).");
            NightVision = File.Bind("Operator", "NightVision", true, "Operator console: a camera whose area is dark but has power switches to an infrared night-vision picture.");
            Variant = File.Bind("Operator", "Variant", OperatorVariant.Classic, "Host, mode Operator: Classic, or Anomalies (the operator also spots and reports anomalies on the camera feeds).");
            AnomalyDifficulty = File.Bind("Operator", "AnomalyDifficulty", Core.Anomaly.AnomalyDifficulty.Normal, "Host, Operator + anomalies: Calm, Normal or Hard (pace, danger limit, sizes, reference view, the threat ladder).");
            ReportsClear = File.Bind("Operator", "ReportsClear", true, "Host, Operator + anomalies: a correct report removes the anomaly, a wrong one locks reporting for 30 s (off: correct reports only confirm; wrong ones are false alarms).");
            CoinsPerReport = File.Bind("Operator", "CoinsPerReport", 0, "Host, Operator + anomalies: DOS coins for the hacker per correct report (0 = off, 1-50).");
            ShowScore = File.Bind("Operator", "ShowScore", true, "Host, Operator + anomalies: a score card for both players at the end of the run.");
            AnomalyCuesForHacker = File.Bind("Host", "AnomalyCuesForHacker", true, "Operator + anomalies: a small toast for the hacker when the operator's cameras are close to the limit.");
            HostPort = File.Bind("Host", "Port", ProtocolInfo.DefaultPort, "TCP port to listen on when hosting.");
            HostPassword = File.Bind("Host", "Password", "", "Optional password guests must enter. Stored in plain text.");
            JoinAddress = File.Bind("Join", "Address", "100.64.0.1:" + ProtocolInfo.DefaultPort, "Host address (Tailscale IP) and port.");
            JoinPassword = File.Bind("Join", "Password", "", "Password of the host, if it set one. Stored in plain text.");
            PlayerModel = File.Bind("PlayerModel", "Enabled", true, "Show the other player as a human model of the game (built at runtime from your own install); off = the primitive ghost.");
            FaceBlur = File.Bind("PlayerModel", "FaceBlur", true, "Blur a player's face on every security camera picture (big view, thumbnails, infrared).");
            HackerSuit = File.Bind("PlayerModel", "HackerSuit", "", "The hacker's jacket colour, #RRGGBB (empty = the default burgundy #6A1E28).");
            HackerShirt = File.Bind("PlayerModel", "HackerShirt", "", "The hacker's shirt colour, #RRGGBB (empty = the default charcoal #3C4048).");
            HackerHair = File.Bind("PlayerModel", "HackerHair", "", "The hacker's hair colour, #RRGGBB (empty = the model's own black hair).");
            GuardSuit = File.Bind("PlayerModel", "GuardSuit", "", "The guard's jacket colour, #RRGGBB (empty = the default navy #1E2E52).");
            GuardShirt = File.Bind("PlayerModel", "GuardShirt", "", "The guard's shirt colour, #RRGGBB (empty = the default light blue #B4C8DE).");
            GuardHair = File.Bind("PlayerModel", "GuardHair", "", "The guard's hair colour, #RRGGBB (empty = the default dark brown #2E1C10; keep = the model's own).");
            // Mode A's co-op threat rules (plan M6, decisions "M6 defaults (owner may change)"): the host's file decides.
            CoopDeathEndsRun = File.Bind("Coop", "GuardDeathEndsRun", false, "Host, mode A: a guard death ends the run for both (off: guard down - the guard watches the cameras, then respawns in the lobby). No save is written or deleted either way.");
            CoopDownSeconds = File.Bind("Coop", "GuardDownSeconds", 60f, "Host, mode A: how long a dead guard watches the operator console before the respawn (10-600 s).");
            CoopHitmanHuntsGuard = File.Bind("Coop", "HitmanHuntsGuard", true, "Host, mode A: Lucas kills a guard he finds in the room he searches, the hacker's room (exposed, lit, or looking out of a hiding spot too often).");
            CoopHitmanAmbushesGuard = File.Bind("Coop", "HitmanAmbushesGuard", true, "Host, mode A: during Lucas' visit, a guard outside the apartment who opens the stairwell door of the guard's own floor meets him (the game's hallway ambush).");
            CoopLockPickDelay = File.Bind("Coop", "LockPickDelaySeconds", 10f, "Host, mode A: the guard at the peephole while Lucas picks the main door's lock adds this much to the lock pick, once per visit (0 = off; the game's own lock pick is 10 s).");
            CoopHuntGrace = File.Bind("Coop", "HuntGraceSeconds", 2f, "Host, mode A: when Lucas starts his search, a guard still stepping into a hiding spot has this long.");
            CoopCultGuardWeight = File.Bind("Coop", "CultGuardWeight", 1f, "Host, mode A: the cult picks the guard with this weight against the hacker's 1 (1 = 50/50, 0 = never the guard).");
            CoopCultGuardAloneWeight = File.Bind("Coop", "CultGuardAloneWeight", 1.5f, "Host, mode A: the guard's weight when the guard is alone in a room (1.5 = 60 %).");
            CoopBreatherHuntsGuard = File.Bind("Coop", "BreatherHuntsGuard", true, "Host, mode A: the breather rolls for the guard arriving at the dead drop.");
            // Mode B "Director" (plan M7, owner answers of 23 Oct 2026): the host's file decides; locked while the host's game runs.
            DirectorBudget = File.Bind("Director", "Budget", Core.Director.DirectorBudget.Normal, "Host, mode B: the director's budget: Slow (+1 per 45 s, at most 8), Normal (+1 per 30 s, at most 10) or Fast (+1 per 20 s, at most 12).");
            DirectorSource = File.Bind("Director", "Source", Core.Director.DirectorSource.DirectorOnly, "Host, mode B: DirectorOnly (the game's own random threats are paused for the run; back if the director leaves for good) or GameAndDirector.");
            DirectorLucasFrom = File.Bind("Director", "LucasFrom", Core.Director.LucasFrom.GameArmed, "Host, mode B: when the director may send Lucas: GameArmed (once the game itself armed him), ThreatsBegun or Anytime.");
            DirectorCue = File.Bind("Director", "HackerCue", Core.Director.HackerCue.Vague, "Host, mode B: the hacker's warning before a deadly card: Vague ('You feel watched...' 3 s before), None or Named.");
            DirectorWinner = File.Bind("Director", "Winner", true, "Host, mode B: the summary card names a winner (the hacker by reaching the ending, the director on a death or TIMES UP).");
            DirectorStartPoints = File.Bind("Director", "StartPoints", 3, "Host, mode B: the director's points when the run goes live (0-20).");
            DirectorRegenSeconds = File.Bind("Director", "RegenSeconds", 0f, "Host, mode B: seconds of run time per point (0 = the budget preset's).");
            DirectorCap = File.Bind("Director", "Cap", 0, "Host, mode B: the most points the director can save (0 = the budget preset's).");
            DirectorRespiteLethal = File.Bind("Director", "RespiteLethal", 90f, "Host, mode B: after a deadly threat ends, no deadly card fires for this long (seconds).");
            DirectorRespiteAny = File.Bind("Director", "RespiteAny", 20f, "Host, mode B: after any threat, blackout or hack ends, no threat card fires for this long (scares are always allowed).");
            DirectorOpeningGrace = File.Bind("Director", "OpeningGrace", 120f, "Host, mode B: the first seconds of a run allow only scares.");
            DirectorTrapExpiry = File.Bind("Director", "TrapExpiry", 240f, "Host, mode B: an armed trap expires after this long (half its points back); the breather's waits for his next roll.");
            VersusDeath = File.Bind("Versus", "Death", Core.Versus.VersusDeath.DeathLoses, "Host, mode D: DeathLoses (a death or TIMES UP loses the race at once) or KnockedOut (a death puts you out for a while with a penalty, then you play on in the same world; TIMES UP compares keys).");
            VersusSameWeb = File.Bind("Versus", "SameWeb", true, "Host, mode D: both hackers search the same deep web (the same keys and sites, copied from the host's world).");
            VersusKnockoutSeconds = File.Bind("Versus", "KnockoutSeconds", 60f, "Host, mode D, KnockedOut: race seconds out of play after a death (10-600).");
            VersusCoinLoss = File.Bind("Versus", "CoinLossPercent", 30, "Host, mode D, KnockedOut: the share of the DOS coins a knock-out costs (0-100).");
            VersusNotesLoss = File.Bind("Versus", "NotesLossPercent", 50, "Host, mode D, KnockedOut: the share of the notes a knock-out costs (at least one when there are any; 0-100).");
            VersusForgetKey = File.Bind("Versus", "ForgetKey", true, "Host, mode D, KnockedOut: a knock-out makes you forget one found key (its key file is taken away).");
            VersusGameThreats = File.Bind("Versus", "GameThreatPercent", 70, "Host, mode D: the game's own threats at this percentage of their single-player rate (100 = as in single player, 0 = none).");
            VersusCue = File.Bind("Versus", "Cue", true, "Host, mode D: a subtle in-world sign before a deadly attack (no text).");
            VersusCueLeadMin = File.Bind("Versus", "CueLeadMin", 1f, "Host, mode D: the cue's shortest lead (seconds).");
            VersusCueLeadMax = File.Bind("Versus", "CueLeadMax", 4f, "Host, mode D: the cue's longest lead (seconds).");
            VersusNoCue = File.Bind("Versus", "NoCuePercent", 25, "Host, mode D: the share of deadly attacks that come without any sign (0-100).");
            VersusTipOff = File.Bind("Versus", "TipOffPercent", 50, "Host, mode D: the police tip-off. The rival's trace time stays; the roll at its end hits with the network's chance plus this share of the rest (0-100; 50: a 30% network rolls 65%).");
            VersusDeckKey = File.Bind("Versus", "DeckKey", KeyCode.F5, "Mode D: opens and closes the attack window (Rival.exe) in a race.");
            VersusPrices = File.Bind("Versus", "Prices", new Core.Versus.VersusPrices().Format(), "Host, mode D: the attack prices in DOS coins (card=coins, comma separated; cards left out keep their default).");
            VersusSeedTimeout = File.Bind("Versus", "SeedTimeout", 20f, "Host, mode D: the guest waits this long (seconds after the host's world is live) for the host's web before it makes its own.");
            VersusCountdown = File.Bind("Versus", "CountdownSeconds", 3, "Host, mode D: the countdown before GO (0-10).");
            File.Save(); // writes the defaults on the first run
        }

        /// <summary>How often the key or button asked for the Assistant, and the address it resolved (smoke checks).</summary>
        public int AssistantAsked { get; private set; }
        public string AssistantLastUrl { get; private set; }
        public bool AssistantOpenedBrowser { get; private set; }

        /// <summary>
        /// Opens the WTTG2 Assistant (a link only) in the default web browser. In a smoke run (-mp-smoke) no browser is opened: the
        /// address is only logged, so a test never leaves a window behind.
        /// </summary>
        public void OpenAssistant()
        {
            string url = Core.Ui.AssistantLink.Resolve(AssistantUrl.Value);
            AssistantAsked++;
            AssistantLastUrl = url;
            if (Plugin.Instance != null && !string.IsNullOrEmpty(Plugin.Instance.Args.Smoke))
            {
                MpLog.Info("smoke mode: the WTTG2 Assistant link is logged, not opened: " + url);
                return;
            }
            MpLog.Info("opening the WTTG2 Assistant in the web browser: " + url);
            AssistantOpenedBrowser = true;
            Application.OpenURL(url);
        }

        public string ConfigPath { get { return File.ConfigFilePath; } }

        /// <summary>Mode A's co-op settings from the file (clamped; <paramref name="deathEndsRun"/> overrides the death option without writing it).</summary>
        public Core.Rules.CoopSettings Coop(bool? deathEndsRun)
        {
            return new Core.Rules.CoopSettings
            {
                DeathEndsRun = deathEndsRun ?? CoopDeathEndsRun.Value,
                DownSeconds = CoopDownSeconds.Value,
                HitmanHuntsGuard = CoopHitmanHuntsGuard.Value,
                HitmanAmbushesGuard = CoopHitmanAmbushesGuard.Value,
                LockPickDelaySeconds = CoopLockPickDelay.Value,
                HuntGraceSeconds = CoopHuntGrace.Value,
                CultGuardWeight = CoopCultGuardWeight.Value,
                CultGuardAloneWeight = CoopCultGuardAloneWeight.Value,
                BreatherHuntsGuard = CoopBreatherHuntsGuard.Value,
            }.Clamped();
        }

        /// <summary>Mode B's director settings from the file (clamped; <paramref name="budget"/> overrides the preset without writing it).</summary>
        public Core.Director.DirectorSettings Director(Core.Director.DirectorBudget? budget)
        {
            return new Core.Director.DirectorSettings
            {
                Budget = budget ?? DirectorBudget.Value,
                Source = DirectorSource.Value,
                Lucas = DirectorLucasFrom.Value,
                Cue = DirectorCue.Value,
                Winner = DirectorWinner.Value,
                StartPoints = DirectorStartPoints.Value,
                RegenSeconds = DirectorRegenSeconds.Value,
                Cap = DirectorCap.Value,
                RespiteLethal = DirectorRespiteLethal.Value,
                RespiteAny = DirectorRespiteAny.Value,
                OpeningGrace = DirectorOpeningGrace.Value,
                TrapExpiry = DirectorTrapExpiry.Value,
            }.Clamped();
        }

        /// <summary>
        /// Mode D's settings from the file (clamped; <paramref name="death"/> and <paramref name="knockoutSeconds"/> override the file without
        /// writing it). Mode B's respites, grace and trap expiry are shared with <c>[Director]</c> (the same rule book).
        /// </summary>
        public Core.Versus.VersusSettings Versus(Core.Versus.VersusDeath? death, float? knockoutSeconds)
        {
            var errors = new System.Collections.Generic.List<string>();
            var s = new Core.Versus.VersusSettings
            {
                SameWeb = VersusSameWeb.Value,
                Death = death ?? VersusDeath.Value,
                KnockoutSeconds = knockoutSeconds ?? VersusKnockoutSeconds.Value,
                CoinLossPercent = VersusCoinLoss.Value,
                NotesLossPercent = VersusNotesLoss.Value,
                ForgetKey = VersusForgetKey.Value,
                GameThreatPercent = VersusGameThreats.Value,
                Cue = VersusCue.Value,
                CueLeadMin = VersusCueLeadMin.Value,
                CueLeadMax = VersusCueLeadMax.Value,
                NoCuePercent = VersusNoCue.Value,
                TipOffPercent = VersusTipOff.Value,
                Prices = Core.Versus.VersusPrices.Parse(VersusPrices.Value, errors),
                Lucas = DirectorLucasFrom.Value,
                RespiteLethal = DirectorRespiteLethal.Value,
                RespiteAny = DirectorRespiteAny.Value,
                OpeningGrace = DirectorOpeningGrace.Value,
                TrapExpiry = DirectorTrapExpiry.Value,
                SeedTimeout = VersusSeedTimeout.Value,
                CountdownSeconds = VersusCountdown.Value,
            }.Clamped();
            if (errors.Count > 0 && !pricesWarned)
            {
                pricesWarned = true;
                MpLog.Warn("config [Versus] Prices: skipped " + string.Join(", ", errors.ToArray()) + " (the defaults are used for them)");
            }
            return s;
        }

        bool pricesWarned;

        /// <summary>The look of a player with the config's colour overrides; a bad entry is logged and ignored.</summary>
        public Core.Avatar.PlayerLook Look(Core.Avatar.LookId id)
        {
            string error;
            Core.Avatar.PlayerLook l = id == Core.Avatar.LookId.Hacker
                ? Core.Avatar.PlayerLooks.With(Core.Avatar.PlayerLooks.Hacker(), HackerSuit.Value, HackerShirt.Value, HackerHair.Value, out error)
                : Core.Avatar.PlayerLooks.With(Core.Avatar.PlayerLooks.Guard(), GuardSuit.Value, GuardShirt.Value, GuardHair.Value, out error);
            if (error != null) MpLog.Warn("config [PlayerModel]: " + error + " (the default is used)");
            return l;
        }

        /// <summary>
        /// The variant settings as configured (the command line's -mp-anomalies overrides the variant, -mp-anomaly-difficulty
        /// the preset; neither is written to the file).
        /// </summary>
        public AnomalySettings Anomalies(bool? overrideOn, Core.Anomaly.AnomalyDifficulty? overrideDifficulty = null)
        {
            return new AnomalySettings
            {
                Variant = overrideOn.HasValue ? (overrideOn.Value ? OperatorVariant.Anomalies : OperatorVariant.Classic) : Variant.Value,
                Difficulty = overrideDifficulty ?? AnomalyDifficulty.Value,
                ReportsClear = ReportsClear.Value,
                CoinsPerReport = AnomalySettings.ClampCoins(CoinsPerReport.Value),
                ShowScore = ShowScore.Value,
            };
        }
    }
}
