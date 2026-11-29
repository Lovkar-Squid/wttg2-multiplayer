using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// Mode D "Hacker vs Hacker" on one side (plan M8 + M9 step 2; one per process, both roles). Two own worlds in one session: the
    /// host's web is copied into the guest's world (<see cref="WebSeedGame"/>), each world is held from its <c>TheGameIsLive</c> until
    /// both are live and the 3-2-1 countdown ends, either player's pause holds both (<see cref="WorldHold"/>), each side reports its own
    /// end on its race clock and the host referees (Core <see cref="VersusRace"/>) and sends the result to both. "Knocked out": a death
    /// is no game over; the world is copied at the death, the penalty of Core <see cref="Knockout.Plan"/> is taken out of the copy, and
    /// the copy is loaded again as the game's own Continue would (every threat of the old world is gone with it), held behind the
    /// knock-out card until the out-time is over. The game's own threats run at the host's lower rate. Nothing is ever saved.
    /// </summary>
    internal sealed partial class VersusSide
    {
        const double LinkLossDetect = 5.0;
        const float StateMinInterval = 0.5f, StateKeepAlive = 1f;
        const float LoserGameOverAfter = 8f;
        const float ResultSeconds = 25f;
        public const string RaceLostText = "THE RIVAL WON THE RACE";

        static VersusSide ins;
        /// <summary>Smoke: the host's next race seed (the subtle cue's plan is drawn from it: a seed with a sign and a silent attack).</summary>
        public static uint? SmokeRaceSeed;

        /// <summary>Smoke only: the cue seed of this side (else a local random one that never leaves this process).</summary>
        public static uint? SmokeCueSeed;

        readonly MpSession s;
        readonly HostToasts toasts;
        readonly Func<VersusSettings> hostSettings;
        readonly WorldHold world = new WorldHold();
        readonly VersusHud hud = new VersusHud();
        readonly System.Random seeds = new System.Random();

        bool wasVersus;
        Role lastRole;
        int raceCount;
        VersusSettings settings = new VersusSettings();
        VersusSettings latestHostSettings;
        VersusStateMsg rival;
        VersusLife lastRivalLife = VersusLife.Waiting;

        // guest: the host's worlds and its seed
        GamePhase lastHostPhase = GamePhase.Unknown;
        int hostEpoch, followedEpoch;
        double hostLiveSince = -1;
        byte[] seedBlob;
        string seedRefused;
        int seedEpoch = -1;
        string pendingWebNote;

        // the race
        bool inRace;
        int raceNumber;
        uint raceSeed;
        /// <summary>
        /// The seed of the cues before the deadly attacks on this world (review M8 L-1): made here and never sent, so the attacker
        /// cannot work out which of his attacks will come without a sign (the race seed is known to both).
        /// </summary>
        uint cueSeed;
        VersusHold hold;
        RunClock clock = new RunClock(0);
        VersusRace referee;
        KnockoutTimer ko = new KnockoutTimer();
        VersusEnd ownEnd;
        bool endSent;
        /// <summary>The numbers of this world when the race was decided without its own end: to the rival's card (VersusEndKind.Playing).</summary>
        VersusEnd snapshot;
        bool snapshotSent;
        VersusSummary result;
        bool resultSent;
        bool decided;
        float decidedAt = -100f;
        VersusLife life = VersusLife.Waiting;
        bool goSeen;
        bool ownPauseSeen;
        double lostSince = -1;
        bool rivalGone;
        bool hadGuest;
        string webNote;
        bool loserGameOverDone;
        readonly List<VersusLine> lines = new List<VersusLine>();

        // host: the seed for the guest
        VersusSeedMsg seedMsg;
        bool seedSent;

        // the knock-out
        DataLookUp koWorld;
        bool koLeet, koReloadPending, koReloading, koWorldLive, koTimeOver, koReturnAsked;
        float koReloadAt;
        string koReason = "";
        KnockoutPenalty koPenalty;
        readonly List<int> koCarry = new List<int>();
        float coinsLost;
        int notesLost, keysForgotten;

        // the state out
        VersusStateMsg lastState;
        float lastStateAt = -10f;
        string clockText = "";

        public VersusSide(MpSession session, HostToasts toasts, Func<VersusSettings> hostSettings)
        {
            ins = this;
            s = session;
            this.toasts = toasts;
            this.hostSettings = hostSettings;
            GameBridge.PhaseChanged += OnPhase;
            s.VersusMayFollow = MayFollow;
            s.VersusRaceOver = () => !inRace || decided || (hold != null && hold.Solo);
            InitAttacks();
        }

        // ------------------------------------------------------------------ for the HUD, the lobby and the smoke

        public Core.Versus.VersusSide Side { get { return s.Role == Role.Guest ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host; } }
        public bool BlocksPause { get { return world.Active || life == VersusLife.KnockedOut && GameBridge.Phase == GamePhase.Live; } }
        public WorldHold.HoldKind HoldKind { get { return world.Kind; } }
        public int RemotePauses { get { return world.RemotePauses; } }
        public bool InRace { get { return inRace; } }
        public int RaceNumber { get { return raceNumber; } }
        public uint RaceSeed { get { return raceSeed; } }
        public bool GoSeen { get { return goSeen; } }
        public double RaceTime { get { return clock.Now; } }
        public VersusLife Life { get { return life; } }
        public bool Decided { get { return decided; } }
        public VersusSummary Result { get { return result; } }
        /// <summary>The last race's result (the F8 lobby keeps it).</summary>
        public VersusSummary LastSummary { get; private set; }
        public VersusEnd OwnEnd { get { return ownEnd; } }
        public VersusStateMsg Rival { get { return rival; } }
        public VersusHold Hold { get { return hold; } }
        public VersusSettings Settings { get { return settings; } }
        public string WebNote { get { return webNote; } }
        public int SeedBytes { get; private set; }
        public int SeedsReceived { get; private set; }
        public int KnockoutsTaken { get; private set; }
        public int KnockoutsBack { get; private set; }
        public KnockoutPenalty LastPenalty { get { return koPenalty; } }
        public int Knockouts { get { return ko.Count; } }
        public int StatesSent { get; private set; }
        /// <summary>Messages of the mirror modes that reached this side (a versus world must receive none: nothing is mirrored).</summary>
        public int WorldMessagesReceived { get; private set; }
        public int StatesReceived { get; private set; }
        public int PausesSent { get; private set; }
        public int PausesReceived { get; private set; }
        public int TimedLoserGameOvers { get; private set; }
        /// <summary>The real time of GO on this side (MpSession.Now), for the smoke's "released together" check.</summary>
        public double GoAt { get; private set; }
        public VersusHud Hud { get { return hud; } }

        /// <summary>The game-over hook (Patches/Threats/Guards): true = the knock-out took this death, no game over plays.</summary>
        public static bool TakeGameOver(string reason) { return ins != null && ins.TakeKnockout(reason); }

        // ------------------------------------------------------------------ session events

        public void OnGuestReady()
        {
            if (!s.Versus) return;
            lastStateAt = -10f; // the state (with the settings) goes out at once
            if (inRace && hold != null && rival != null && rival.Life == VersusLife.Waiting && rival.Held) hold.RivalWentLive();
            engine.OnPeerReady();
        }

        public void OnPeerGone()
        {
            lastState = null;
            lastStateAt = -10f;
            if (!goSeen) seedSent = false; // a new guest gets the seed again
            endSent = false;
            snapshotSent = false;
            resultSent = false;
        }

        public void Handle(IMessage msg)
        {
            double real = MpSession.Now;
            if (HandleAttack(msg)) return; // the director messages of the attacks, both ways (step 3)
            if ((byte)msg.Type < 0x90 && msg.Type != MsgType.Chat) WorldMessagesReceived++;
            switch (msg.Type)
            {
                case MsgType.VersusState:
                    HandleState((VersusStateMsg)msg);
                    break;
                case MsgType.VersusSeed:
                    if (s.Role != Role.Guest) break;
                    var seed = (VersusSeedMsg)msg;
                    SeedsReceived++;
                    seedEpoch = hostEpoch;
                    seedBlob = seed.Ok ? seed.Blob : null;
                    seedRefused = seed.Ok ? null : (seed.Reason.Length > 0 ? seed.Reason : "the host sent no web");
                    MpLog.Info("versus: the host's web " + (seed.Ok ? "arrived (" + seed.Blob.Length + " bytes)" : "is not coming: " + seedRefused));
                    break;
                case MsgType.VersusStart:
                    if (s.Role != Role.Guest) break;
                    var st = (VersusStartMsg)msg;
                    raceNumber = st.Race;
                    raceSeed = st.RaceSeed;
                    if (inRace && hold != null)
                    {
                        hold.BeginCountdown(real, st.Delay);
                        MpLog.Info("versus: race " + raceNumber + " starts in " + st.Delay.ToString("0.#") + " s");
                    }
                    break;
                case MsgType.VersusPause:
                    var p = (VersusPauseMsg)msg;
                    PausesReceived++;
                    if (hold == null || p.By == Side) break;
                    if (p.Paused ? hold.Pause(p.By, real) : hold.Resume(p.By))
                        MpLog.Info("versus: the rival " + (p.Paused ? "paused the game: this world is held" : "resumed: this world runs again"));
                    break;
                case MsgType.VersusEnd:
                    VersusEnd e = ((VersusEndMsg)msg).End;
                    if (e.Kind == VersusEndKind.Playing)
                    {
                        // the rival's numbers at the result, for the rival's column of this card
                        if (result != null)
                        {
                            VersusColumn col = result.Of(Side == Core.Versus.VersusSide.Host ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host);
                            if (col.End == null)
                            {
                                col.End = e;
                                hud.ShowResult(result, Side);
                            }
                        }
                        break;
                    }
                    if (s.Role != Role.Host || !inRace || referee == null) break;
                    if (referee.Report(Core.Versus.VersusSide.Guest, e, real))
                    {
                        Line(Core.Versus.VersusSide.Guest, e.RaceTime, EndText(e));
                        MpLog.Info("versus: the guest's end: " + e.Kind + (e.Reason.Length > 0 ? " (" + e.Reason + ")" : "") + " at race time " + VersusRace.RaceClock(e.RaceTime));
                    }
                    break;
                case MsgType.VersusResult:
                    if (s.Role != Role.Guest) break;
                    Apply(((VersusResultMsg)msg).Summary);
                    break;
            }
        }

        void HandleState(VersusStateMsg m)
        {
            StatesReceived++;
            rival = m;
            if (s.Role == Role.Guest && m.Settings != null)
            {
                latestHostSettings = m.Settings;
                if (!inRace || !goSeen) settings = m.Settings.Clone();
            }
            if (s.Role == Role.Host && inRace && hold != null)
            {
                if (m.Life == VersusLife.Waiting && m.Held) hold.RivalWentLive();
                // the knock-out and the return come from the states; the ends come with the guest's VersusEnd (no double lines)
                if (goSeen && m.Life != lastRivalLife && (m.Life == VersusLife.KnockedOut || m.Life == VersusLife.Playing && lastRivalLife == VersusLife.KnockedOut))
                    Line(Core.Versus.VersusSide.Guest, m.RaceTime, m.Life == VersusLife.KnockedOut ? "knocked out" : "back in the race");
            }
            lastRivalLife = m.Life;
            RivalCoinsCaught(m);
        }

        // ------------------------------------------------------------------ phases

        void OnPhase(GamePhase p)
        {
            if (!s.Versus) return;
            try
            {
                switch (p)
                {
                    case GamePhase.Loading:
                        if (!koReloading) NewRace();
                        break;
                    case GamePhase.Live:
                        // inside the game's TheGameIsLive: the hold starts in the same frame as the intro (decisions R120)
                        if (!inRace) NewRace();
                        if (koReloading)
                        {
                            koReloading = false;
                            koWorldLive = true;
                            MpLog.Info("versus: the knocked-out world is back (a Continue of the copy); held until the out-time is over");
                        }
                        else
                        {
                            hold.OwnWentLive();
                            if (s.Role == Role.Host) BuildSeed();
                            MpLog.Info("versus: the world is live and held until both worlds are live");
                        }
                        world.Set(WorldHold.HoldKind.Start);
                        lastStateAt = -10f;
                        break;
                    default:
                        world.Forget();
                        if (inRace && !decided && ownEnd == null && !koReloadPending && !koReloading)
                        {
                            MpLog.Info("versus: this world ended without an end of the race (" + p + "): the race has no result");
                            ReportOwn(VersusEndKind.Left, "left the race");
                        }
                        break;
                }
            }
            catch (Exception e)
            {
                MpLog.Error("versus: phase " + p + " failed: " + e);
            }
        }

        void NewRace()
        {
            inRace = true;
            Core.Versus.VersusSide self = Side;
            raceNumber = s.Role == Role.Host ? ++raceCount : 0;
            raceSeed = s.Role == Role.Host ? SmokeRaceSeed ?? ((uint)seeds.Next() ^ ((uint)seeds.Next() << 16)) : 0;
            cueSeed = SmokeCueSeed ?? ((uint)seeds.Next() ^ ((uint)seeds.Next() << 16));
            if (s.Role == Role.Host) settings = (s.Host != null && s.Host.Versus != null ? s.Host.Versus : hostSettings()).Clamped();
            else settings = (latestHostSettings ?? (s.Guest != null && s.Guest.Welcome != null ? s.Guest.Welcome.Versus : null) ?? new VersusSettings()).Clamped();
            hold = new VersusHold(self);
            clock = new RunClock(0);
            referee = s.Role == Role.Host ? new VersusRace(settings.Death) : null;
            ko = new KnockoutTimer();
            ownEnd = null;
            endSent = false;
            snapshot = null;
            snapshotSent = false;
            result = null;
            resultSent = false;
            decided = false;
            life = VersusLife.Waiting;
            goSeen = false;
            ownPauseSeen = false;
            rivalGone = false;
            hadGuest = s.PeerConnected;
            rival = null;
            lastRivalLife = VersusLife.Waiting;
            seedMsg = null;
            seedSent = false;
            koWorld = null;
            koReloadPending = koReloading = koWorldLive = koTimeOver = false;
            koPenalty = null;
            koCarry.Clear();
            coinsLost = 0f;
            notesLost = keysForgotten = 0;
            loserGameOverDone = false;
            lines.Clear();
            webNote = s.Role == Role.Guest ? pendingWebNote : null;
            pendingWebNote = null;
            if (!settings.SameWeb) webNote = "own webs this race (host setting)";
            ResetAttacks();
            MpLog.Info("versus: a new race (" + settings.Describe() + ")");
        }

        void BuildSeed()
        {
            if (!settings.SameWeb)
            {
                seedMsg = new VersusSeedMsg { Ok = false, Reason = "own webs this race (host setting)" };
                return;
            }
            try
            {
                List<WebSeedEntry> entries = WebSeedGame.TakeSeed();
                byte[] blob;
                try
                {
                    blob = WebSeed.Pack(entries, true);
                }
                catch (Exception e)
                {
                    MpLog.Warn("versus: the web could not be compressed (" + e.Message + "); it goes raw");
                    blob = WebSeed.Pack(entries, false);
                }
                SeedBytes = blob.Length;
                seedMsg = new VersusSeedMsg { Ok = true, Blob = blob };
                MpLog.Info("versus: the web seed is ready: " + entries.Count + " objects, " + blob.Length + " bytes");
            }
            catch (Exception e)
            {
                MpLog.Error("versus: the web could not be read for the guest: " + e);
                seedMsg = new VersusSeedMsg { Ok = false, Reason = "the host's web could not be read" };
                webNote = "different webs this race (the host's web could not be read)";
            }
        }

        /// <summary>The guest may start its New Game: the host's web arrived (or will not come), or the timeout passed.</summary>
        bool MayFollow()
        {
            if (s.Role != Role.Guest) return true;
            if (koReloadPending || koReloading) return false;
            if (hostEpoch <= followedEpoch) return false;
            double real = MpSession.Now;
            if (seedEpoch == hostEpoch && seedBlob != null)
            {
                try
                {
                    GameBridge.PendingLookUp = WebSeedGame.LookUpOf(WebSeed.Unpack(seedBlob));
                    GameBridge.PendingContinue = false;
                    pendingWebNote = null;
                    MpLog.Info("versus: the host's web goes into this world (" + seedBlob.Length + " bytes)");
                }
                catch (Exception e)
                {
                    GameBridge.PendingLookUp = null;
                    pendingWebNote = "different webs this race (the host's web did not decode)";
                    MpLog.Warn("versus: the host's web did not decode, this world makes its own: " + e.Message);
                }
            }
            else if (seedEpoch == hostEpoch && seedRefused != null)
            {
                GameBridge.PendingLookUp = null;
                pendingWebNote = seedRefused.StartsWith("own webs", StringComparison.Ordinal) ? seedRefused : "different webs this race (" + seedRefused + ")";
            }
            else if (lastHostPhase == GamePhase.Live && hostLiveSince >= 0 && real - hostLiveSince >= (latestHostSettings ?? settings).SeedTimeout)
            {
                GameBridge.PendingLookUp = null;
                pendingWebNote = "different webs this race (the host's web did not arrive in time)";
                MpLog.Warn("versus: no web from the host in " + (latestHostSettings ?? settings).SeedTimeout.ToString("0") + " s; this world makes its own");
            }
            else return false;
            seedBlob = null;
            seedRefused = null;
            followedEpoch = hostEpoch;
            return true;
        }

        // ------------------------------------------------------------------ every frame

        public void Update(HostWorldSync sync, OperatorHost oh)
        {
            bool versus = s.Versus;
            if (!versus)
            {
                if (wasVersus) EndSession();
                wasVersus = false;
                CoinGuard.Active = false;
                PoliceTipOff.Active = false;
                return;
            }
            wasVersus = true;
            lastRole = s.Role;
            double real = MpSession.Now;
            float t = Time.realtimeSinceStartup;
            TrackHost(real);
            if (sync.Current != null && sync.Current.HasClock && GameBridge.Phase == GamePhase.Live) clockText = WorldState.ClockText(sync.Current.Hour, sync.Current.Minute);
            // the coin guard watches this world while its race runs (review M8 H-1)
            CoinGuard.Active = inRace && !decided && ownEnd == null;
            CoinGuard.Step();
            if (!inRace)
            {
                PoliceTipOff.Active = false;
                SendState(t);
                return;
            }

            // the link: a lost link ends the pause the rival put on this world (after the 5 s detection)
            if (!s.PeerConnected)
            {
                if (lostSince < 0) lostSince = real;
                if (real - lostSince >= LinkLossDetect && hold.LinkLost()) MpLog.Info("versus: the link is lost; the rival's pause on this world ends");
            }
            else lostSince = -1;
            CheckGone(real);

            // the host's web goes to the guest once its world is staged (and again to a new guest before GO)
            if (s.Role == Role.Host && seedMsg != null && !seedSent && !goSeen && s.PeerConnected)
            {
                seedSent = s.SendToPeer(seedMsg);
                if (seedSent) MpLog.Info("versus: sent the web seed (" + (seedMsg.Ok ? seedMsg.Blob.Length + " bytes" : "none: " + seedMsg.Reason) + ")");
            }

            if (s.Role == Role.Host && hold.TakeStart())
            {
                var st = new VersusStartMsg { Delay = settings.CountdownSeconds, RaceSeed = raceSeed, Race = (byte)Math.Min(255, raceNumber) };
                s.SendToPeer(st);
                hold.BeginCountdown(real, settings.CountdownSeconds);
                MpLog.Info("versus: both worlds are live; race " + raceNumber + " starts in " + settings.CountdownSeconds + " s");
            }
            if (!goSeen && hold.Released(real) && hold.OwnLive)
            {
                goSeen = true;
                GoAt = real;
                if (life == VersusLife.Waiting) life = VersusLife.Playing;
                Line(Side, 0, hold.Solo ? "the rival left before the start" : "GO");
                MpLog.Info("versus: GO (race " + raceNumber + ")");
                if (webNote != null) toasts.ShowCue(webNote);
            }
            clock.Advance(real, hold.RaceRunning(real));
            double rt = clock.Now;

            DetectOwnPause(real);
            KnockoutStep(t, rt);

            // the own end: the ending, a death ("Death loses") or TIMES UP, from the threat tracker (the game-over hooks)
            if (GameBridge.Phase == GamePhase.Live && goSeen && ownEnd == null && !decided && oh.Threats.HostDied)
            {
                string reason = oh.Threats.KillReason ?? "";
                VersusEndKind kind = reason == ThreatText.Ending ? VersusEndKind.Ending
                    : reason.IndexOf("TIMES UP", StringComparison.OrdinalIgnoreCase) >= 0 ? VersusEndKind.TimesUp : VersusEndKind.Death;
                ReportOwn(kind, reason == ThreatText.Ending ? "" : reason);
            }
            if (s.Role == Role.Guest && ownEnd != null && !endSent) endSent = s.SendToPeer(new VersusEndMsg { End = ownEnd });
            if (s.Role == Role.Guest && snapshot != null && !snapshotSent) snapshotSent = s.SendToPeer(new VersusEndMsg { End = snapshot });

            if (s.Role == Role.Host && referee != null)
            {
                referee.Progress(Core.Versus.VersusSide.Host, rt);
                if (rival != null && rival.Life != VersusLife.Waiting && goSeen) referee.Progress(Core.Versus.VersusSide.Guest, rival.RaceTime);
                if (!decided && referee.Update(real)) Decide();
                if (decided && !resultSent && result != null) resultSent = s.SendToPeer(new VersusResultMsg { Summary = result });
            }

            // the game's own threats at the host's lower rate (owner answer Q4), while the race runs in this world
            if (GameBridge.Phase == GamePhase.Live && goSeen && !decided && !world.Active && life == VersusLife.Playing && settings.GameThreatPercent < 100)
                CheatActions.SlowTimers(settings.GameThreatPercent / 100f);

            // after the result the loser's world plays its game over (as in single player)
            if (decided && !loserGameOverDone && result != null && result.VerdictFor(Side) == VersusVerdict.YouLose && t - decidedAt >= LoserGameOverAfter)
            {
                loserGameOverDone = true;
                if (GameBridge.Phase == GamePhase.Live && (life == VersusLife.Playing || life == VersusLife.KnockedOut))
                {
                    TimedLoserGameOvers++;
                    MpLog.Info("versus: the race is lost; this world plays its game over");
                    UIManager.TriggerGameOver(RaceLostText);
                }
            }

            AttacksStep(sync, real);
            ApplyHold(real);
            SendState(t);
        }

        void TrackHost(double real)
        {
            if (s.Role != Role.Guest || s.Guest == null || !s.Guest.IsConnected) return;
            GamePhase hp = s.Guest.HostPhase;
            bool inWorld = hp == GamePhase.Loading || hp == GamePhase.Live;
            bool wasInWorld = lastHostPhase == GamePhase.Loading || lastHostPhase == GamePhase.Live;
            if (inWorld && !wasInWorld) hostEpoch++;
            if (hp == GamePhase.Live && lastHostPhase != GamePhase.Live) hostLiveSince = real;
            lastHostPhase = hp;
            // a host world inside the running race (its knock-out's Continue) is no new race
            if (inRace && !decided && hostEpoch > followedEpoch) followedEpoch = hostEpoch;
            // the race is over and the host started the next one while this world still runs: back to the title to follow
            if (inRace && decided && hostEpoch > followedEpoch && GameBridge.Phase == GamePhase.Live)
                GameBridge.ReturnToTitle("the host started the next race");
        }

        void CheckGone(double real)
        {
            if (s.Role != Role.Host || s.Host == null || rivalGone) return;
            if (s.Host.HasGuest) hadGuest = true;
            if (!hadGuest || s.Host.State != HostState.Listening) return;
            rivalGone = true;
            if (referee != null) referee.Gone(Core.Versus.VersusSide.Guest);
            hold.RivalGone(real);
            Line(Core.Versus.VersusSide.Guest, clock.Now, "left the race");
            MpLog.Info("versus: the guest is gone for good");
        }

        void DetectOwnPause(double real)
        {
            bool paused = false;
            try
            {
                paused = GameBridge.Phase == GamePhase.Live && GameManager.PauseManager != null && GameManager.PauseManager.Paused;
            }
            catch (Exception)
            {
            }
            if (paused == ownPauseSeen) return;
            ownPauseSeen = paused;
            if (paused ? hold.Pause(Side, real) : hold.Resume(Side))
            {
                PausesSent++;
                s.SendToPeer(new VersusPauseMsg { Paused = paused, By = Side });
                MpLog.Info("versus: " + (paused ? "paused: both worlds hold" : "resumed: both worlds run"));
            }
        }

        void ApplyHold(double real)
        {
            WorldHold.HoldKind want = WorldHold.HoldKind.None;
            if (GameBridge.Phase == GamePhase.Live && inRace)
            {
                if (koWorldLive && !decided) want = WorldHold.HoldKind.Start;
                else if (!hold.Released(real)) want = WorldHold.HoldKind.Start;
                else if (hold.PausedByRival) want = WorldHold.HoldKind.Remote;
            }
            world.Set(want);
        }

        // ------------------------------------------------------------------ ends and the result

        void ReportOwn(VersusEndKind kind, string reason)
        {
            ownEnd = new VersusEnd
            {
                Kind = kind,
                Reason = VersusNames.Cap(reason ?? "", VersusEnd.MaxReason),
                RaceTime = clock.Now,
                Clock = VersusNames.Cap(clockText, VersusEnd.MaxClock),
                Keys = KeyWatch.Tally.Found,
                Coins = TrustedCoins(),
                Knockouts = ko.Count,
                CoinsLost = coinsLost,
                NotesLost = notesLost,
                KeysForgotten = keysForgotten,
            };
            endSent = false;
            life = kind == VersusEndKind.Ending ? VersusLife.Finished : kind == VersusEndKind.Death ? VersusLife.Dead
                : kind == VersusEndKind.TimesUp ? VersusLife.TimedOut : VersusLife.Left;
            Line(Side, ownEnd.RaceTime, EndText(ownEnd));
            StopOwnEngine(kind == VersusEndKind.Ending ? ThreatText.Ending : kind == VersusEndKind.Left ? null : (reason != null && reason.Length > 0 ? reason : kind.ToString()));
            MpLog.Info("versus: own end: " + kind + (reason != null && reason.Length > 0 ? " (" + reason + ")" : "") + " at race time " + VersusRace.RaceClock(ownEnd.RaceTime));
            if (s.Role == Role.Host && referee != null) referee.Report(Core.Versus.VersusSide.Host, ownEnd, MpSession.Now);
            lastStateAt = -10f;
        }

        void Decide()
        {
            string hostName = Plugin.Instance.Lobby.EffectiveName;
            string guestName = s.PeerName ?? "Guest";
            VersusSummary sum = VersusSummary.Build(referee, hostName, guestName, null, null, lines);
            resultSent = false;
            Apply(sum);
        }

        void Apply(VersusSummary sum)
        {
            if (sum == null) return;
            decided = true;
            result = sum;
            LastSummary = sum;
            if (ownEnd == null && snapshot == null)
            {
                // still playing at the result (the winner): this world's numbers fill its own column of the card
                snapshot = new VersusEnd
                {
                    Kind = VersusEndKind.Playing,
                    RaceTime = clock != null ? clock.Now : 0.0,
                    Clock = VersusNames.Cap(clockText ?? "", VersusEnd.MaxClock),
                    Keys = KeyWatch.Tally.Found,
                    Coins = TrustedCoins(),
                    Knockouts = ko != null ? ko.Count : 0,
                    CoinsLost = coinsLost,
                    NotesLost = notesLost,
                    KeysForgotten = keysForgotten,
                };
                if (sum.Of(Side).End == null) sum.Of(Side).End = snapshot.Clone();
            }
            decidedAt = Time.realtimeSinceStartup;
            // the coin guard's numbers of both sides (each side counts its own; the rival's come with its states)
            sum.SetTakenBack(Side, CoinGuard.Ledger.TakenBack, CoinGuard.Ledger.Catches);
            sum.SetTakenBack(Side == Core.Versus.VersusSide.Host ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host, rivalTakenBack, rivalCatches);
            StopAttacks(sum); // both engines stop in this frame; this world's attack numbers go onto the card
            if (hold != null) hold.End();
            ko.Clear();
            koWorldLive = false;
            if (koReloadPending)
            {
                koReloadPending = false; // the knocked-out player stays on the title: the race is over
                if (life == VersusLife.KnockedOut) life = VersusLife.Dead;
            }
            VersusVerdict v = sum.VerdictFor(Side);
            hud.ShowResult(sum, Side);
            MpLog.Info("versus: result: " + VersusNames.Verdict(v) + " - " + sum.Cause);
            lastStateAt = -10f;
        }

        void EndSession()
        {
            world.Release();
            if (inRace && !decided && lastRole == Role.Guest)
            {
                // the host is gone for good: no result (a crash must not decide a race)
                var r = new VersusRace(settings.Death);
                r.Gone(Core.Versus.VersusSide.Host);
                r.Update(MpSession.Now);
                Apply(VersusSummary.Build(r, null, Plugin.Instance.Lobby.EffectiveName, null, null, lines));
            }
            if (koReloadPending) koReloadPending = false;
            engine.Reset();
            GiveBack(wallet.DropAll(), "the session ended");
            inRace = false;
            hostEpoch = followedEpoch = 0;
            lastHostPhase = GamePhase.Unknown;
            seedBlob = null;
            seedRefused = null;
            seedEpoch = -1;
            rival = null;
            lastState = null;
            MpLog.Info("versus: the session ended");
        }

        // ------------------------------------------------------------------ the knock-out

        bool TakeKnockout(string reason)
        {
            if (!s.Versus || !inRace || decided || ownEnd != null || settings.Death != VersusDeath.KnockedOut) return false;
            if (GameBridge.Phase != GamePhase.Live || !goSeen) return false;
            if (reason != null && reason.IndexOf("TIMES UP", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (life == VersusLife.KnockedOut) return true; // a second game over of the same death
            try
            {
                DataLookUp copy = WebSeedGame.CopyOfLive();
                List<NotesData> notes = WebSeedGame.All<NotesData>(copy);
                int noteCount = notes.Count > 0 && notes[0].Notes != null ? notes[0].Notes.Count : 0;
                var found = new List<int>();
                for (int k = 1; k <= PcState.TotalKeys; k++) if (KeyWatch.Tally.Has(k)) found.Add(k);
                ko.Start(clock.Now, settings.KnockoutSeconds);
                // the coins the game's own paths account for (the coin guard): a trainer's coins neither count nor survive the reload
                float trusted = TrustedCoins();
                KnockoutPenalty p = Knockout.Plan(raceSeed, Side, ko.Count, new KnockoutInput { Coins = trusted, Notes = noteCount, FoundKeys = found }, settings);
                // the game saves its coin counter only after the first change: a world that never earned or spent has none in its save yet
                List<CurrencyData> coins = WebSeedGame.All<CurrencyData>(copy);
                if (coins.Count == 0)
                {
                    var c0 = new CurrencyData(WebSeedGame.CurrencyId) { CurrentCurrency = trusted };
                    WebSeedGame.Put(copy, typeof(CurrencyData), WebSeedGame.CurrencyId, c0);
                    coins.Add(c0);
                }
                foreach (CurrencyData c in coins) c.CurrentCurrency = Math.Max(0f, trusted - p.CoinsLost);
                if (notes.Count > 0 && notes[0].Notes != null)
                    for (int i = p.NotesLost.Count - 1; i >= 0; i--)
                        if (p.NotesLost[i] < notes[0].Notes.Count) notes[0].Notes.RemoveAt(p.NotesLost[i]);
                if (p.KeyForgotten > 0)
                    foreach (TextDocManagerData d in WebSeedGame.All<TextDocManagerData>(copy))
                        if (d.CurrentDocs != null) d.CurrentDocs.RemoveAll(doc => doc != null && KeyTally.KeyOfDocName(doc.TextDocName) == p.KeyForgotten);
                koCarry.Clear();
                foreach (int k in found) if (k != p.KeyForgotten) koCarry.Add(k);
                coinsLost += p.CoinsLost;
                notesLost += p.NotesLost.Count;
                if (p.KeyForgotten > 0) keysForgotten++;
                koWorld = copy;
                koLeet = DataManager.LeetMode;
                koPenalty = p;
                koReason = reason ?? "";
                koReloadPending = true;
                koReturnAsked = false;
                koReloadAt = Time.realtimeSinceStartup + 0.75f;
                koTimeOver = false;
                life = VersusLife.KnockedOut;
                KnockoutsTaken++;
                Line(Side, clock.Now, "knocked out" + (koReason.Length > 0 ? " (" + koReason + ")" : ""));
                MpLog.Info("versus: knocked out (" + koReason + ") at race time " + VersusRace.RaceClock(clock.Now) + ": out for " + settings.KnockoutSeconds.ToString("0")
                    + " s; " + p.Describe("the player") + "; the world is reloaded from its copy at the death");
                lastStateAt = -10f;
                return true;
            }
            catch (Exception e)
            {
                MpLog.Error("versus: the knock-out failed, the game over plays: " + e);
                return false;
            }
        }

        void KnockoutStep(float t, double rt)
        {
            if (ko.Out && ko.Update(rt)) koTimeOver = true;
            if (koReloadPending && !koReturnAsked && GameBridge.Phase == GamePhase.Live && t >= koReloadAt)
            {
                koReturnAsked = true;
                GameBridge.ReturnToTitle("knocked out: the world is reloaded");
            }
            if (koReloadPending && GameBridge.Phase == GamePhase.Title && GameBridge.TitleReady)
            {
                if (GameBridge.StartIsolatedContinue(koWorld, koLeet, "the knocked-out world"))
                {
                    koReloadPending = false;
                    koReloading = true;
                    koWorld = null;
                }
            }
            if (koWorldLive && koTimeOver && GameBridge.Phase == GamePhase.Live)
            {
                koWorldLive = false;
                life = VersusLife.Playing;
                KnockoutsBack++;
                foreach (int k in koCarry) KeyWatch.Tally.MarkFound(k);
                engine.BackInRace(); // review M-1: the respites count from the return, not from the death
                string lost = koPenalty != null ? koPenalty.Describe("you") : "you lost nothing";
                Line(Side, rt, "back in the race (" + lost + ")");
                toasts.ShowCue("Back in the race: " + lost);
                MpLog.Info("versus: back in the race at race time " + VersusRace.RaceClock(rt) + " (" + lost + ")");
                lastStateAt = -10f;
            }
        }

        public double KnockoutLeft { get { return ko.Left(clock.Now); } }

        // ------------------------------------------------------------------ the state out and the HUD

        void SendState(float t)
        {
            if (!s.PeerConnected) return;
            var m = new VersusStateMsg
            {
                Life = inRace ? life : VersusLife.Waiting,
                Keys = KeyWatch.Tally.Found,
                Clock = inRace ? clockText : "",
                RaceTime = (float)clock.Now,
                KnockoutLeft = (float)ko.Left(clock.Now),
                Knockouts = ko.Count,
                WebId = Plugin.Instance.AssistantData != null ? Plugin.Instance.AssistantData.RunId ?? "" : "",
                // held = the world is live and stands (the host starts the countdown on "waiting and held": a loading world is not held)
                Held = world.Active && GameBridge.Phase == GamePhase.Live,
                Paused = hold != null && hold.Paused,
                Settings = s.Role == Role.Host && s.Host != null ? s.Host.Versus : null,
                CoinsTakenBack = CoinGuard.Ledger.TakenBack,
                CoinCatches = CoinGuard.Ledger.Catches,
            };
            bool changed = lastState == null || lastState.Life != m.Life || lastState.Keys != m.Keys || lastState.Clock != m.Clock
                || Mathf.CeilToInt(lastState.KnockoutLeft) != Mathf.CeilToInt(m.KnockoutLeft) || lastState.Knockouts != m.Knockouts
                || lastState.WebId != m.WebId || lastState.Held != m.Held || lastState.Paused != m.Paused || lastState.CoinCatches != m.CoinCatches;
            if (t - lastStateAt < (changed ? StateMinInterval : StateKeepAlive)) return;
            if (!s.SendToPeer(m)) return;
            StatesSent++;
            lastState = m;
            lastStateAt = t;
        }

        public void Tick()
        {
            world.Reassert();
            if (!s.Versus && result == null)
            {
                hud.Hide();
                return;
            }
            double real = MpSession.Now;
            var model = new VersusHudModel { Self = Side, PanelKey = Plugin.Instance.Cfg.FeedKey.Value };
            string rivalName = s.PeerName ?? "your rival";
            model.Panel = s.Versus && GameBridge.Phase == GamePhase.Live;
            if (model.Panel)
            {
                var input = new VersusPanelInput
                {
                    RivalName = s.PeerName,
                    HasState = rival != null,
                    Life = rival != null ? rival.Life : VersusLife.Waiting,
                    Keys = rival != null ? rival.Keys : 0,
                    Clock = rival != null ? rival.Clock : "",
                    KnockoutLeft = rival != null ? rival.KnockoutLeft : 0,
                    Connected = s.PeerConnected,
                    RttMs = (int)Math.Max(0, s.RttMs),
                    ResumeLeft = s.Role == Role.Host && s.Host != null && s.Host.State == HostState.GuestLost ? s.Host.Slot.SecondsLeft(real) : -1,
                    Gone = rivalGone,
                    Verdict = result != null ? result.VerdictFor(Side) : VersusVerdict.None,
                };
                model.View = VersusPanel.Build(input);
                string ownWeb = Plugin.Instance.AssistantData != null ? Plugin.Instance.AssistantData.RunId ?? "" : "";
                if (webNote != null) model.WebLine = webNote;
                else if (rival != null && rival.WebId.Length > 0 && ownWeb.Length > 0 && rival.WebId != ownWeb) model.WebLine = "different webs this race";
            }
            if (s.Versus && inRace && !decided)
            {
                if (life == VersusLife.KnockedOut)
                {
                    model.Card = true;
                    model.CardTitle = "KNOCKED OUT";
                    model.CardSub = koTimeOver ? "back in a moment..." : "back in " + Core.Director.DirectorText.Clock(Math.Max(0, ko.Left(clock.Now)));
                    model.CardDetail = (koReason.Length > 0 ? koReason + "\n" : "") + (koPenalty != null ? koPenalty.Describe("You") : "") + "\n" + rivalName + " races on.";
                }
                else if (GameBridge.Phase == GamePhase.Live && hold != null && !hold.Released(real))
                {
                    model.Card = true;
                    int n = hold.CountdownShown(real);
                    model.CardTitle = n > 0 ? n.ToString() : "WAITING";
                    model.CardSub = n > 0 ? "Hacker vs Hacker - race " + raceNumber : "Waiting for " + rivalName + "'s world...";
                    model.CardDetail = settings.Describe();
                }
                else if (GameBridge.Phase == GamePhase.Live && hold != null && hold.PausedByRival)
                {
                    model.Card = true;
                    model.CardTitle = "PAUSED";
                    model.CardSub = rivalName + " paused the game";
                    model.CardDetail = "Both worlds stand still. Only " + rivalName + " can resume.";
                }
            }
            model.Result = result;
            model.ResultAge = Time.realtimeSinceStartup - decidedAt;
            model.ResultSeconds = ResultSeconds;
            hud.Tick(model);
        }

        // ------------------------------------------------------------------ helpers

        void Line(Core.Versus.VersusSide side, double raceTime, string text)
        {
            if (lines.Count < 200) lines.Add(new VersusLine { RaceTime = raceTime, Side = side, Text = text });
        }

        static float Coins()
        {
            try
            {
                return CurrencyManager.CurrentCurrency;
            }
            catch (Exception)
            {
                return 0f;
            }
        }

        static string EndText(VersusEnd e)
        {
            switch (e.Kind)
            {
                case VersusEndKind.Ending: return "reached the ending";
                case VersusEndKind.Death: return "died" + (e.Reason.Length > 0 ? " (" + e.Reason + ")" : "");
                case VersusEndKind.TimesUp: return "TIMES UP";
                default: return "left the race";
            }
        }

        static string LifeText(VersusLife l)
        {
            switch (l)
            {
                case VersusLife.Playing: return "playing";
                case VersusLife.KnockedOut: return "knocked out";
                case VersusLife.Dead: return "died";
                case VersusLife.Finished: return "reached the ending";
                case VersusLife.TimedOut: return "TIMES UP";
                case VersusLife.Left: return "left the race";
                default: return VersusNames.Life(l);
            }
        }
    }
}
