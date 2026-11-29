using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Director
{
    /// <summary>What the engine's owner tells it each frame (mode B's <see cref="DirectorHost"/>, mode D's versus side).</summary>
    internal struct EngineFrame
    {
        /// <summary>The run exists: the world is live (mode B) or the race runs in it (mode D, also through a knock-out's reload).</summary>
        public bool On;
        /// <summary>The run clock stands and the cards are refused ("paused"): the game's pause, in mode D also a held world.</summary>
        public bool Paused;
        /// <summary>Mode D "Knocked out": the world is out; it is not read, every card is refused, armed traps wait.</summary>
        public bool KnockedOut;
        /// <summary>The own world's death or ending (the threat tracker); mode D ends its engine itself and leaves this false.</summary>
        public bool Died;
        public string KillReason;
        /// <summary>The world read (the game clock of the log lines).</summary>
        public WorldState World;
    }

    /// <summary>How an engine differs between mode B and mode D (mode B's defaults keep it exactly as in 0.14.4).</summary>
    internal sealed class EngineOptions
    {
        /// <summary>The mod log's prefix ("director: ..." in mode B).</summary>
        public string Tag = "director";
        /// <summary>Mode B: auto mode (the robot), "Director only"'s hold of the game's threats, the director leaving, the summary toast.</summary>
        public bool ModeB = true;
        /// <summary>The message card's banner label.</summary>
        public string PingLabel = "DIRECTOR";
        /// <summary>A new run from the settings (mode D: the coin prices and the cue planner).</summary>
        public Func<DirectorSettings, DirectorRun> NewRun = st => new DirectorRun(st);
        /// <summary>A cue event in this world (null: mode B's cue toast).</summary>
        public Action<DirectorEvent> Cue;
        /// <summary>An event's line for the mod log and <see cref="DirectorEngine.Lines"/> (null: <see cref="DirectorLines.Full"/>).</summary>
        public Func<DirectorEvent, string> LineOf;
        /// <summary>Every event after it was logged and sent (mode D's own log and timeline).</summary>
        public Action<DirectorEvent> OnEvent;
        /// <summary>Mode D: the police card is a tip-off (the trace time stays; the run's flag raises the roll), not mode B's cut to 60 s.</summary>
        public bool PoliceTipOff;
    }

    /// <summary>
    /// Mode B's director engine, lifted out of <see cref="DirectorHost"/> (plan M8 + M9 step 3, no behaviour change in mode B): the
    /// requests of the other side go through Core <see cref="DirectorRun"/> (budget or coin prices on the run clock, gates, respites,
    /// traps) and run in this world through the entry points the cheats already use (decisions R72), the operator's knock and the
    /// ping banner; the state, the answers, the events and the summary go back through a <see cref="PeerLink"/>. Mode B runs one on
    /// the host (the hacker's world, the director attacking); mode D one in each world (the rival attacking).
    /// </summary>
    internal sealed class DirectorEngine
    {
        const double StateInterval = 0.25;

        readonly HostToasts toasts;
        readonly Func<DirectorSettings> settings;
        readonly PeerLink link;
        readonly EngineOptions opts;
        readonly Queue<IMessage> inbox = new Queue<IMessage>();
        readonly List<DirectorEvent> events = new List<DirectorEvent>();
        readonly RunClock clock = new RunClock(0);
        DirectorRun run;
        DirectorRobot robot = new DirectorRobot(1);
        bool wasLive, hadDirector, gone, needState;
        bool? holdKnown;
        double lastStateAt = -10;
        byte[] lastState;
        int breatherWinsSeen;
        string clockText = "";

        /// <summary>Smoke: the hacker's location and "at the PC" for the triggers (the game rewrites PlayerLocation every frame).</summary>
        public static PLAYER_LOCATION? ForceLocation;
        public static bool? ForceAtPc;
        /// <summary>Smoke: the next card's game call reports a refusal (the refund path of a refusal by the game).</summary>
        public static bool SmokeFailNext;
        /// <summary>Smoke: the robot's seed (a repeatable robot; the smoke sets its pace and cards on <see cref="Robot"/>).</summary>
        public static int? SmokeRobotSeed = null;

        public DirectorEngine(HostToasts toasts, Func<DirectorSettings> settings, PeerLink link, EngineOptions options)
        {
            this.toasts = toasts;
            this.settings = settings;
            this.link = link;
            opts = options ?? new EngineOptions();
        }

        public DirectorRun Run { get { return run; } }
        public double RunNow { get { return clock.Now; } }
        public DirectorSummary LastSummary { get; private set; }
        public bool Holding { get { return CheatCenter.DirectorHold; } }
        public bool HoldLifted { get { return gone; } }
        public int Plays { get; private set; }
        public DirectorRobot Robot { get { return robot; } }
        public int RobotPlays { get { return robot.Plays; } }
        public int AutoRequests { get; private set; }
        public int Refused { get; private set; }
        public int StatesSent { get; private set; }
        public int EventsSent { get; private set; }
        public int CuesShown { get; private set; }
        public int Fired { get; private set; }
        public string LastLine { get; private set; }
        public readonly List<string> Lines = new List<string>();

        /// <summary>The other side's world is live (also after a resume): send the whole state again.</summary>
        public void OnPeerReady()
        {
            needState = true;
        }

        public void Handle(IMessage msg)
        {
            if ((msg.Type == MsgType.DirectorPlay || msg.Type == MsgType.DirectorCancel || msg.Type == MsgType.DirectorAuto) && inbox.Count < 32) inbox.Enqueue(msg);
        }

        /// <summary>Smoke: points on top of the budget (the run does not wait for points).</summary>
        public void SmokeTopUp(int points)
        {
            if (run != null) Traverse.Create(run).Field("points").SetValue(Math.Min(run.Settings.MaxPoints, run.Points + points));
            needState = true;
        }

        public void Update(EngineFrame f)
        {
            if (!f.On)
            {
                clock.Advance(MpSession.Now, false);
                if (wasLive) EndOfWorld();
                wasLive = false;
                if (opts.ModeB)
                {
                    CheatCenter.DirectorHold = false;
                    toasts.RobotPlaying = false;
                }
                AnswerAll();
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                StartRun();
            }
            bool paused = f.Paused;
            clock.Advance(MpSession.Now, !paused && !run.Ended);
            double now = clock.Now;
            WorldState ws = f.World;
            if (!f.KnockedOut) clockText = ws != null && ws.HasClock ? WorldState.ClockText(ws.Hour, ws.Minute) : "";

            bool here = link.Ready();
            if (here) hadDirector = true;
            if (opts.ModeB)
            {
                // the director's slot is lost for good (the resume window ended): the game's own threats come back for the run
                if (hadDirector && !gone && link.Gone() && !run.Ended)
                {
                    gone = true;
                    events.Add(run.HoldLifted(now));
                    toasts.ShowCue("The director left: the game's own threats are back");
                }
                // held only while a director is connected or may still resume (review M-2): a run nobody directs is the game's own
                bool hold = DirectorRun.HoldsGameThreats(run.Settings.Source, link.Connected(), hadDirector, gone, run.Ended);
                if (run.Settings.Source == DirectorSource.DirectorOnly && !gone && !run.Ended && holdKnown != hold)
                {
                    if (hold) MpLog.Info("director: a director is connected; the game's own threats are held (the police trace still runs)");
                    else MpLog.Info("director: no director is connected; the game's own threats run");
                    // the hacker hears of it when it changes under him, not on the run's first frame with the director in the lobby
                    if (holdKnown.HasValue || !hold) toasts.ShowCue(hold ? "The director is here: the game's own threats are held (the police trace still runs)" : "No director yet: the game's own threats run");
                    holdKnown = hold;
                }
                CheatCenter.DirectorHold = hold;
                if (hold && !CheatCenter.NoThreats) CheatActions.HoldTimers(false, false); // the game's own police trace runs (owner answer 7 Nov 2026)
            }

            DirectorWorld w = f.KnockedOut ? KnockedOutWorld(here) : ReadWorld(paused, here);
            // a roll the armed breather won ends his trap first; then the cheats' flag follows the trap list
            if (CheatPatches.BreatherWins > breatherWinsSeen)
            {
                breatherWinsSeen = CheatPatches.BreatherWins;
                run.BreatherRolled(now, events);
            }
            CheatPatches.BreatherArmed = run.HasTrap(DirectorCard.Breather) && !f.KnockedOut;

            if (f.Died && !run.Ended) End(f.KillReason, now);
            else if (!run.Ended)
            {
                while (inbox.Count > 0) Answer(inbox.Dequeue(), w, now);
                // the director left for good: the robot stands down with him (the game's own threats are back)
                if (gone && robot.On) SwitchAuto(false, now);
                run.Tick(now, w, RunCard, events);
                StepRobot(w, now);
            }
            else AnswerAll();
            if (opts.ModeB) toasts.RobotPlaying = robot.On && !run.Ended;
            Flush();
            SendState(w, now);
        }

        /// <summary>Mode D: the run ends now (the race was decided or this world's own end): no more cards, the summary goes out.</summary>
        public DirectorSummary Stop(string reason)
        {
            if (run == null) return LastSummary;
            if (!run.Ended) End(reason, clock.Now);
            return LastSummary;
        }

        /// <summary>Mode D: the run is dropped without an end (a new race begins; the session ended).</summary>
        public void Reset()
        {
            if (wasLive) EndOfWorld();
            wasLive = false;
            inbox.Clear();
            events.Clear();
            LastSummary = null;
            Lines.Clear();
        }

        /// <summary>The game's own pause (mode B's paused flag).</summary>
        public static bool GamePaused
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

        void StartRun()
        {
            DirectorSettings st = settings() ?? new DirectorSettings();
            run = opts.NewRun(st); // its clock starts at the first tick with the real world (an empty world would read "a threat runs")
            hadDirector = false;
            gone = false;
            holdKnown = null;
            needState = true;
            lastState = null;
            LastSummary = null;
            // a new run starts with the director at the deck (auto mode is per run)
            robot = new DirectorRobot(SmokeRobotSeed ?? Environment.TickCount);
            breatherWinsSeen = CheatPatches.BreatherWins;
            Lines.Clear();
            CheatPatches.BreatherMayWin = () => run != null && run.BreatherMayWin(ReadWorld(GamePaused, true), clock.Now);
            MpLog.Info(opts.Tag + ": a new run (" + st.Describe() + ")");
        }

        void EndOfWorld()
        {
            if (run != null && !run.Ended) End(null, clock.Now);
            CheatPatches.BreatherArmed = false;
            CheatPatches.BreatherMayWin = () => true;
            robot.SetOn(false, clock.Now);
            if (opts.ModeB) toasts.RobotPlaying = false;
            ForceLocation = null;
            ForceAtPc = null;
            run = null;
        }

        /// <summary>The run's end from the game's own end: the ending, a death, "TIMES UP!" or the host leaving.</summary>
        void End(string reason, double now)
        {
            DirectorRun.EndKind how = reason == null ? DirectorRun.EndKind.Left
                : reason == ThreatText.Ending ? DirectorRun.EndKind.Ending
                : reason.IndexOf("TIMES UP", StringComparison.OrdinalIgnoreCase) >= 0 ? DirectorRun.EndKind.TimesUp
                : DirectorRun.EndKind.Death;
            try
            {
                run.Stats.KeysFound = Patches.KeyWatch.Tally.Found; // keys really shown, not the game's first-visit counter (0.13.3)
                run.Stats.Coins = CurrencyManager.CurrentCurrency;
            }
            catch (Exception e)
            {
                MpLog.Warn(opts.Tag + ": could not read keys and coins for the summary: " + e.Message);
            }
            if (robot.On) SwitchAuto(false, now); // the summary shows how long the robot played
            DirectorSummary sum = run.End(how, reason, clockText.Length > 0 ? clockText : "?", now, events);
            if (opts.ModeB)
            {
                toasts.RobotPlaying = false;
                CheatCenter.DirectorHold = false;
            }
            CheatPatches.BreatherArmed = false;
            LastSummary = sum;
            Flush();
            MpLog.Info(opts.Tag + ": run over: " + DirectorRun.ResultText(sum.Result) + " - " + sum.Cause + "; " + sum.CardsPlayed + " cards, "
                + sum.Spent + (run.ExternalPrice ? " coins" : " points") + " spent, " + sum.LethalSent + " deadly threats, " + sum.LethalSurvived + " survived");
            if (link.Connected()) link.Send(new DirectorSummaryMsg { Summary = sum });
            if (opts.ModeB) toasts.ShowSummary(sum);
            needState = true;
        }

        /// <summary>Mode D "Knocked out" (review M-1): the player is back; the respites count from now, so traps and deadly cards wait.</summary>
        public void BackInRace()
        {
            if (run == null || run.Ended) return;
            run.BackInRace(clock.Now);
            needState = true;
            MpLog.Info(opts.Tag + ": back in the race; the respites count from now (deadly " + DirectorText.Clock(run.LethalRespiteLeft(clock.Now))
                + ", any " + DirectorText.Clock(run.AnyRespiteLeft(clock.Now)) + ")");
        }

        /// <summary>A knocked-out world (mode D): not read (it may be reloading); every card says "the rival is knocked out".</summary>
        static DirectorWorld KnockedOutWorld(bool here)
        {
            return new DirectorWorld { Live = true, MutexIdle = true, PowerOn = true, KnockedOut = true, DirectorHere = here, PlaceName = "" };
        }

        DirectorWorld ReadWorld(bool paused, bool here)
        {
            ThreatGates g = Escalation.ReadGates();
            var w = new DirectorWorld
            {
                Live = g.Live,
                Paused = paused,
                NightOver = g.Locked,
                MutexIdle = g.MutexIdle,
                BeingHacked = g.BeingHacked,
                ThreatsBegun = CheatActions.ThreatsActive(),
                LucasArmed = Escalation.HitmanArmedByGame,
                PowerOn = g.PowerOn,
                LockedOut = g.LockedOut,
                Online = g.Online,
                OpenForHacks = g.OpenForHacks,
                AtPc = ForceAtPc ?? g.AtComputer,
                OwnsScanner = InventoryManager.GetProductCount(HARDWARE_PRODUCTS.POLICE_SCANNER) > 0,
                FirstDelivery = CheatActions.BreatherFirstDelivery(),
                DollMakerAvailable = CheatActions.DollMakerAvailable(),
                DollMakerReleased = CheatActions.DollMakerReleased(),
                DirectorHere = here,
            };
            PLAYER_LOCATION loc = ForceLocation ?? StateManager.PlayerLocation;
            w.Place = CoopRules.PlaceOf((byte)loc);
            w.PlaceName = loc.ToString();
            w.CultSpawnHere = ForceLocation.HasValue ? Escalation.CultSpawnAt(loc) : g.CultSpawnHere;
            double left;
            w.TraceRunning = CheatActions.TraceLeft(out left);
            w.TraceLeft = left;
            return w;
        }

        /// <summary>A card's game call (the cheats' entry points, R72); false with the game's reason when it refused.</summary>
        bool RunCard(DirectorCard card, DirectorTrigger trigger, string text, out string detail)
        {
            detail = null;
            if (SmokeFailNext)
            {
                SmokeFailNext = false;
                detail = "smoke: the game refused it";
                return false;
            }
            Fired++;
            switch (card)
            {
                case DirectorCard.Knock:
                    OperatorHost.Knock();
                    return true;
                case DirectorCard.Message:
                    toasts.ShowPing(opts.PingLabel, link.Name() ?? "", text);
                    if (LookUp.SoundLookUp != null && GameManager.AudioSlinger != null) GameManager.AudioSlinger.PlaySound(LookUp.SoundLookUp.CantBuyItem);
                    return true;
                case DirectorCard.FalseAlert: return CheatActions.Run(CheatId.PoliceWarning, 0, out detail);
                case DirectorCard.Virus: return CheatActions.Run(CheatId.Virus, 0, out detail);
                case DirectorCard.Blackout: return CheatActions.Run(CheatId.Blackout, 0, out detail);
                case DirectorCard.Hack: return CheatActions.Run(CheatId.HackAttack, 0, out detail);
                case DirectorCard.Trace: return opts.PoliceTipOff ? CheatActions.PoliceTipOffCheck(out detail) : CheatActions.Run(CheatId.PoliceTrace, 0, out detail);
                case DirectorCard.Cult: return CheatActions.Run(CheatId.Cult, 0, out detail);
                case DirectorCard.Lucas: return CheatActions.Run(CheatId.Hitman, 0, out detail);
                case DirectorCard.DollMaker: return CheatActions.DollMakerCard(out detail); // never releases him (L-4)
                case DirectorCard.Wake:
                    if (GameManager.StageManager == null)
                    {
                        detail = "no stage manager";
                        return false;
                    }
                    GameManager.StageManager.ManuallyActivateThreats(); // the game's own activation, as the first key would
                    return CheatActions.ThreatsActive();
            }
            Fired--;
            detail = "not a card the host runs";
            return false;
        }

        void Answer(IMessage msg, DirectorWorld w, double now)
        {
            var auto = msg as DirectorAutoMsg;
            if (auto != null)
            {
                if (!opts.ModeB) return; // mode D has no robot (plan M8 + M9)
                AutoRequests++;
                SwitchAuto(auto.On, now);
                needState = true;
                return;
            }
            var play = msg as DirectorPlayMsg;
            if (play != null)
            {
                byte trap = 0;
                // the robot has the deck while auto mode is on (it plays by the same Play below, so the rules are one)
                DirectorVerdict v = robot.On ? DirectorVerdict.No(DirectorReason.AutoMode, null) : run.Play(play.Card, play.Trigger, play.Text, w, now, events, out trap);
                if (v.Accepted) Plays++;
                else Refused++;
                link.Send(new DirectorResultMsg
                {
                    Id = play.Id,
                    Card = play.Card,
                    Outcome = !v.Accepted ? PlayOutcome.Refused : play.Trigger == DirectorTrigger.Now ? PlayOutcome.Sent : PlayOutcome.Armed,
                    Reason = v.Reason,
                    Detail = v.Detail ?? "",
                    Paid = v.Accepted ? run.PriceOf(play.Card) : 0,
                });
                needState = true;
                return;
            }
            var cancel = msg as DirectorCancelMsg;
            if (cancel == null) return;
            DirectorCard card = DirectorCard.None;
            int paid = 0;
            foreach (DirectorTrap t in run.Traps)
                if (t.Id == cancel.TrapId)
                {
                    card = t.Card;
                    paid = t.Paid;
                }
            bool ok = run.Cancel(cancel.TrapId, now, events);
            link.Send(new DirectorResultMsg
            {
                Id = cancel.Id,
                Card = card,
                Outcome = ok ? PlayOutcome.Cancelled : PlayOutcome.Refused,
                Reason = ok ? DirectorReason.Ok : DirectorReason.NoTrap,
                Refunded = ok ? paid : 0,
            });
            needState = true;
        }

        /// <summary>The robot's look at the deck; a fault in it switches auto mode off and is logged, it never stops the host's update.</summary>
        void StepRobot(DirectorWorld w, double now)
        {
            if (!robot.On) return;
            try
            {
                robot.Step(run, w, now, events);
            }
            catch (Exception e)
            {
                MpLog.Warn("director: the robot failed and auto mode is off: " + e);
                SwitchAuto(false, now);
            }
        }

        /// <summary>The director's switch: on = the robot plays from its first human-like wait, off = it stops now, the deck is the director's.</summary>
        void SwitchAuto(bool on, double now)
        {
            if (run == null || run.Ended || robot.On == on) return;
            robot.SetOn(on, now);
            run.SetAuto(on, now, events);
            MpLog.Info("director: auto mode " + (on ? "ON, the robot plays the deck" : "OFF, the director has the deck back"));
        }

        void AnswerAll()
        {
            while (inbox.Count > 0)
            {
                IMessage m = inbox.Dequeue();
                var p = m as DirectorPlayMsg;
                var c = m as DirectorCancelMsg;
                if (m is DirectorAutoMsg) continue;
                if (p != null) link.Send(new DirectorResultMsg { Id = p.Id, Card = p.Card, Outcome = PlayOutcome.Refused, Reason = DirectorReason.NotLive });
                else if (c != null) link.Send(new DirectorResultMsg { Id = c.Id, Outcome = PlayOutcome.Refused, Reason = DirectorReason.NotLive });
            }
        }

        /// <summary>Every event: the mod log (both sides build the same line), the cue on the hacker's side, the director's log.</summary>
        void Flush()
        {
            bool send = link.Ready();
            foreach (DirectorEvent ev in events)
            {
                DirectorEvent e = ev;
                e.Clock = clockText;
                string line = opts.LineOf != null ? opts.LineOf(e) : DirectorLines.Full(e);
                LastLine = line;
                Lines.Add(line);
                while (Lines.Count > 60) Lines.RemoveAt(0);
                MpLog.Info(line);
                // no toast for the deck (it would leak it); the cue only
                if (e.Phase == DirectorPhase.Cue)
                {
                    if (opts.Cue != null) opts.Cue(e);
                    else toasts.ShowCue(e.Detail);
                    CuesShown++;
                }
                if (send && link.Send(new DirectorEventMsg { Event = e })) EventsSent++;
                if (opts.OnEvent != null) opts.OnEvent(e);
            }
            events.Clear();
        }

        void SendState(DirectorWorld w, double now)
        {
            if (!link.Ready() || run == null) return;
            double real = MpSession.Now;
            if (!needState && real - lastStateAt < StateInterval) return;
            var m = new DirectorStateMsg
            {
                Settings = run.Settings,
                Points = (float)run.Points,
                RegenHeld = run.RegenHeld,
                RunTime = (float)run.RunTime,
                GraceLeft = (float)run.GraceLeft(now),
                LethalRespiteLeft = (float)run.LethalRespiteLeft(now),
                AnyRespiteLeft = (float)run.AnyRespiteLeft(now),
                Holding = CheatCenter.DirectorHold,
                Ended = run.Ended,
                AutoOn = robot.On && !run.Ended,
                Spent = run.Stats.Spent,
                Refunded = run.Stats.Refunded,
            };
            foreach (CardDef d in DirectorDeck.All) m.Cards.Add(run.Status(d.Card, w, now));
            foreach (DirectorTrap t in run.Traps)
                if (t.IsTrap) m.Traps.Add(new TrapInfo { Id = t.Id, Card = t.Card, Trigger = t.Trigger, Left = (float)t.Left(now, run.Settings.TrapExpiry), Firing = t.Pending });
            byte[] bytes = Codec.Encode(m);
            if (!needState && lastState != null && Same(bytes, lastState)) return;
            if (!link.Send(m)) return;
            lastState = bytes;
            lastStateAt = real;
            needState = false;
            StatesSent++;
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
