using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The robot director of auto mode (0.13.2): it plays the deck by the human director's rules, and only by them.</summary>
    public class RobotTests
    {
        sealed class PlayRecord
        {
            public double Time;
            public DirectorCard Card;
            public DirectorTrigger Trigger;
            public bool MutexIdle, BeingHacked, TraceReleased, LucasArmed;
            public double LethalEnd, AnyEnd;
            public int WholeBefore, WholeAfter, Cap;
        }

        /// <summary>
        /// A simulated night: the world answers the cards the way the game does (a deadly card holds the mutex for a while, a blackout
        /// turns the power off, a hack holds the PC), the run ticks every half second and the robot looks at the deck after it.
        /// The harness keeps its own record of when each threat ended, so the rules are checked independently of the run.
        /// </summary>
        sealed class Night
        {
            public readonly DirectorRun Run;
            public readonly DirectorRobot Robot;
            public DirectorWorld W;
            public double Now;
            public readonly List<DirectorEvent> All = new List<DirectorEvent>();
            public readonly List<PlayRecord> Plays = new List<PlayRecord>();
            public double LucasArmedFrom = 0;
            public double DirectorGoneAt = double.PositiveInfinity;
            double mutexUntil, powerUntil, hackUntil, traceUntil;
            bool lethalBusy, anyBusy;
            double lethalEnd = -1e9, anyEnd = -1e9;

            public Night(int seed, DirectorSettings s = null)
            {
                Run = new DirectorRun(s ?? new DirectorSettings());
                Robot = new DirectorRobot(seed);
                W = new DirectorWorld
                {
                    Live = true,
                    MutexIdle = true,
                    ThreatsBegun = true,
                    PowerOn = true,
                    Online = true,
                    OpenForHacks = true,
                    AtPc = true,
                    OwnsScanner = true,
                    FirstDelivery = true,
                    CultSpawnHere = true,
                    DollMakerAvailable = true,
                    TraceRunning = true,
                    TraceLeft = 400,
                    Place = GuardPlace.MainRoom,
                    PlaceName = "MAIN_ROON",
                    DirectorHere = true,
                };
                Run.Tick(0, W, Fire, All);
            }

            bool Fire(DirectorCard c, DirectorTrigger t, string text, out string detail)
            {
                detail = null;
                switch (c)
                {
                    case DirectorCard.Cult: mutexUntil = Now + 40; break;
                    case DirectorCard.Lucas: mutexUntil = Now + 55; break;
                    case DirectorCard.DollMaker: mutexUntil = Now + 70; break;
                    case DirectorCard.Trace: traceUntil = Now + 60; break;
                    case DirectorCard.Blackout: powerUntil = Now + 25; break;
                    case DirectorCard.Hack: hackUntil = Now + 20; break;
                    case DirectorCard.Wake: W.ThreatsBegun = true; break;
                }
                return true;
            }

            void UpdateWorld()
            {
                W.LucasArmed = Now >= LucasArmedFrom;
                W.MutexIdle = Now >= mutexUntil;
                W.PowerOn = Now >= powerUntil;
                W.BeingHacked = Now < hackUntil;
                if (Now < traceUntil)
                {
                    W.TraceRunning = true;
                    W.TraceLeft = traceUntil - Now;
                }
                else
                {
                    W.TraceRunning = true;
                    W.TraceLeft = 400;
                }
                W.DirectorHere = Now < DirectorGoneAt;
                bool lethalNow = !W.MutexIdle || Run.TraceReleased;
                bool anyNow = lethalNow || !W.PowerOn || W.BeingHacked;
                if (lethalBusy && !lethalNow) lethalEnd = Now;
                if (anyBusy && !anyNow) anyEnd = Now;
                lethalBusy = lethalNow;
                anyBusy = anyNow;
            }

            /// <summary>Runs the night for <paramref name="seconds"/>; <paramref name="each"/> runs after every tick.</summary>
            public void Go(double seconds, Action each = null)
            {
                double end = Now + seconds;
                while (Now < end)
                {
                    Now += 0.5;
                    UpdateWorld();
                    int mark = All.Count;
                    Run.Tick(Now, W, Fire, All);
                    // the breather's armed roll comes from the game: here at the end of every 200 s
                    if (Run.HasTrap(DirectorCard.Breather) && ((int)Now) % 200 == 0 && Now - Math.Floor(Now) < 0.5)
                    {
                        Run.BreatherRolled(Now, All);
                        mutexUntil = Now + 30;
                    }
                    int before = Run.Whole;
                    int plays0 = Robot.Plays;
                    int at = All.Count;
                    bool played = Robot.Step(Run, W, Now, All);
                    if (played)
                    {
                        DirectorEvent sent = default(DirectorEvent);
                        for (int i = at; i < All.Count; i++)
                            if ((All[i].Phase == DirectorPhase.Sent || All[i].Phase == DirectorPhase.Armed)) sent = All[i];
                        CardDef d = DirectorDeck.Get(sent.Card);
                        Plays.Add(new PlayRecord
                        {
                            Time = Now,
                            Card = sent.Card,
                            Trigger = sent.Trigger,
                            MutexIdle = W.MutexIdle,
                            BeingHacked = W.BeingHacked,
                            TraceReleased = Run.TraceReleased,
                            LucasArmed = W.LucasArmed,
                            LethalEnd = lethalEnd,
                            AnyEnd = anyEnd,
                            WholeBefore = before,
                            WholeAfter = Run.Whole,
                            Cap = Run.Settings.MaxPoints,
                        });
                        Assert.NotNull(d);
                    }
                    if (each != null) each();
                }
            }
        }

        static Night Long(int seed, double seconds = 2400)
        {
            var n = new Night(seed);
            n.Robot.SetOn(true, 0);
            n.Run.SetAuto(true, 0, n.All);
            n.Go(seconds);
            return n;
        }

        // ---------------------------------------------------------------- legal cards only

        [Fact]
        public void The_robot_only_plays_legal_cards_over_a_whole_night()
        {
            for (int seed = 1; seed <= 6; seed++)
            {
                Night n = Long(seed);
                Assert.True(n.Robot.Plays > 10, "seed " + seed + " played " + n.Robot.Plays);
                // the run never refused one of the robot's plays (it validated every candidate through the human's own check)
                foreach (DirectorEvent e in n.All) Assert.False(e.Robot && e.Phase == DirectorPhase.Refused, "seed " + seed + ": " + DirectorLines.Line(e));
                Assert.Equal(0, n.Run.Stats.Refusals);
                // the same rules, checked from outside
                foreach (PlayRecord p in n.Plays)
                {
                    CardDef d = DirectorDeck.Get(p.Card);
                    string who = "seed " + seed + " " + p.Card + " at " + p.Time;
                    if (d.Kind != CardKind.Scare) Assert.True(p.Time >= n.Run.Settings.OpeningGrace, who + ": only scares in the opening grace");
                    if (p.Trigger == DirectorTrigger.Now && d.Threat) Assert.True(p.MutexIdle && !p.BeingHacked && !p.TraceReleased, who + ": one threat at a time");
                    if (d.Lethal) Assert.True(p.Time >= p.LethalEnd + n.Run.Settings.RespiteLethal - 1e-6, who + ": respite after a deadly threat");
                    if (d.Kind == CardKind.Lethal || d.Kind == CardKind.Nuisance) Assert.True(p.Time >= p.AnyEnd + n.Run.Settings.RespiteAny - 1e-6, who + ": respite after any threat");
                    if (p.Card == DirectorCard.Lucas) Assert.True(p.LucasArmed, who + ": Lucas only once the game armed him");
                    Assert.True(p.WholeBefore >= d.Cost, who + ": paid for from the budget");
                }
                Assert.True(n.Run.Points >= 0);
            }
        }

        [Fact]
        public void The_robot_never_plays_the_trace_card_when_the_game_could_not_run_a_trace()
        {
            // owner answer 7 Nov 2026: the robot follows the same rule (it validates through the run); the hacker stays offline
            for (int seed = 1; seed <= 4; seed++)
            {
                var n = new Night(seed);
                n.W.Online = false;
                n.Robot.SetOn(true, 0);
                n.Run.SetAuto(true, 0, n.All);
                n.Go(2400);
                Assert.True(n.Robot.Plays > 5, "seed " + seed);
                Assert.DoesNotContain(n.Plays, p => p.Card == DirectorCard.Trace);
                Assert.Equal(0, n.Run.Stats.Refusals);
            }
        }

        [Fact]
        public void The_robot_plays_only_scares_in_the_opening_grace()
        {
            var n = new Night(3);
            n.Robot.SetOn(true, 0);
            n.Run.SetAuto(true, 0, n.All);
            n.Go(119);
            Assert.True(n.Plays.Count > 0);
            foreach (PlayRecord p in n.Plays) Assert.Equal(CardKind.Scare, DirectorDeck.Get(p.Card).Kind);
        }

        [Fact]
        public void Lucas_waits_for_the_game_to_arm_him()
        {
            int unarmed = 0, armedLate = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                var a = new Night(seed) { LucasArmedFrom = double.PositiveInfinity };
                a.Robot.SetOn(true, 0);
                a.Go(2400);
                foreach (PlayRecord p in a.Plays) if (p.Card == DirectorCard.Lucas) unarmed++;
                var b = new Night(seed) { LucasArmedFrom = 1200 };
                b.Robot.SetOn(true, 0);
                b.Go(3000);
                foreach (PlayRecord p in b.Plays)
                    if (p.Card == DirectorCard.Lucas)
                    {
                        Assert.True(p.Time >= 1200, "Lucas at " + p.Time + " before the game armed him");
                        armedLate++;
                    }
            }
            Assert.Equal(0, unarmed);
            Assert.True(armedLate > 0, "the robot should send Lucas once the game armed him");
        }

        [Fact]
        public void The_robot_keeps_every_respite()
        {
            // a deadly threat ended just now, plenty of points: nothing deadly for 90 s and nothing threatening for 20 s, scares go on
            var n = new Night(7);
            n.Go(300); // grace over, points saved up
            n.Run.SetAuto(true, n.Now, n.All);
            n.Robot.Only = new[] { DirectorCard.Knock, DirectorCard.Message, DirectorCard.Blackout, DirectorCard.Cult, DirectorCard.Lucas };
            Traverse(n.Run, "points", 10.0);
            byte id;
            Assert.True(n.Run.Play(DirectorCard.Cult, DirectorTrigger.Now, null, n.W, n.Now, n.All, out id).Accepted);
            n.Go(60); // the cue, the cult, its end
            double ended = n.Now;
            Assert.True(n.Run.LethalRespiteLeft(n.Now) >= 0);
            n.Robot.SetOn(true, n.Now);
            n.Plays.Clear();
            n.Go(80);
            foreach (PlayRecord p in n.Plays)
            {
                CardDef d = DirectorDeck.Get(p.Card);
                Assert.False(d.Lethal && p.Time < p.LethalEnd + 90 - 1e-6, p.Card + " inside the lethal respite");
                Assert.False((d.Lethal || d.Kind == CardKind.Nuisance) && p.Time < p.AnyEnd + 20 - 1e-6, p.Card + " inside the respite");
            }
            Assert.True(ended > 0);
        }

        [Fact]
        public void The_robot_may_play_the_cult_in_a_blackout()
        {
            // owner answer 7 Nov 2026 (R117): the power being off does not hold the cult card back, for the robot as for the human
            bool played = false;
            for (int seed = 1; seed <= 6 && !played; seed++)
            {
                var n = new Night(seed);
                n.Go(900); // far enough into the night for the robot to want the cult (its appetite starts at a quarter)
                n.Run.SetAuto(true, n.Now, n.All);
                n.Robot.Only = new[] { DirectorCard.Cult };
                n.Robot.Pace = 0.02; // no human-like wait
                Traverse(n.Run, "points", 10.0);
                byte id;
                Assert.True(n.Run.Play(DirectorCard.Blackout, DirectorTrigger.Now, null, n.W, n.Now, n.All, out id).Accepted);
                n.Robot.SetOn(true, n.Now);
                n.Plays.Clear();
                n.Go(24); // the blackout lasts 25 s here
                Assert.False(n.W.PowerOn);
                foreach (PlayRecord p in n.Plays) if (p.Card == DirectorCard.Cult) played = true;
                Assert.Equal(0, n.Run.Stats.Refusals);
            }
            Assert.True(played);
        }

        static void Traverse(DirectorRun run, string field, double value)
        {
            typeof(DirectorRun).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(run, value);
        }

        // ---------------------------------------------------------------- taste

        [Fact]
        public void The_robot_keeps_some_points_in_reserve()
        {
            for (int seed = 1; seed <= 6; seed++)
            {
                Night n = Long(seed);
                foreach (PlayRecord p in n.Plays)
                {
                    int cost = DirectorDeck.Get(p.Card).Cost;
                    if (cost == 0) continue;
                    // after paying at least one point is left, except when the budget was full (then it spends)
                    Assert.True(p.WholeAfter >= 1 || p.WholeBefore >= p.Cap, "seed " + seed + " " + p.Card + " left " + p.WholeAfter + " of " + p.WholeBefore);
                }
            }
        }

        [Fact]
        public void The_robot_waits_a_human_like_random_time()
        {
            var n = new Night(11);
            n.Robot.SetOn(true, 0);
            n.Go(1800);
            Assert.True(n.Plays.Count >= 12);
            Assert.True(n.Plays[0].Time >= DirectorRobot.FirstMin, "the first move comes after a wait, not at once");
            var gaps = new HashSet<int>();
            for (int i = 1; i < n.Plays.Count; i++)
            {
                double gap = n.Plays[i].Time - n.Plays[i - 1].Time;
                Assert.True(gap >= DirectorRobot.GapMin * 0.6 - 1e-6, "gap " + gap);
                gaps.Add((int)gap);
            }
            Assert.True(gaps.Count >= 5, "the waits are random, not a fixed beat (" + gaps.Count + " different)");
        }

        [Fact]
        public void The_robot_varies_its_picks()
        {
            for (int seed = 1; seed <= 6; seed++)
            {
                var n = new Night(seed);
                n.Robot.SetOn(true, 0);
                var distinct = new HashSet<DirectorCard>();
                DirectorCard last = DirectorCard.None;
                int repeats = 0;
                while (n.Now < 2400)
                {
                    // before each step: what else could it have played (the most reserve it ever keeps is 3)
                    DirectorCard prev = n.Robot.Last;
                    var others = new List<DirectorCard>();
                    foreach (CardDef d in DirectorDeck.All)
                        if (d.Card != prev && DirectorRobot.Appetite(d, DirectorRobot.Progress(n.Run.RunTime)) > 0 && n.Run.Whole >= d.Cost + 3
                            && n.Run.Validate(d.Card, d.Triggers[0], d.Card == DirectorCard.Message ? "x" : null, n.W, n.Now + 0.5).Accepted
                            && !(d.Card == DirectorCard.Breather && n.Run.HasTrap(d.Card)))
                            others.Add(d.Card);
                    int plays = n.Robot.Plays;
                    bool saving = n.Robot.SavingFor != DirectorCard.None; // only the surplus above the saved-for card is spent
                    bool inRange = n.Now >= n.Robot.NextAt - 0.5;
                    n.Go(0.5);
                    if (n.Robot.Plays > plays)
                    {
                        DirectorCard now = n.Robot.Last;
                        distinct.Add(now);
                        if (now == last)
                        {
                            repeats++;
                            Assert.True(others.Count == 0 || !inRange || saving, "seed " + seed + ": " + now + " twice in a row with " + others.Count + " other cards possible");
                        }
                        last = now;
                    }
                }
                Assert.True(distinct.Count >= 6, "seed " + seed + " played only " + distinct.Count + " different cards");
                Assert.True(repeats <= 6, "seed " + seed + " repeated " + repeats + " times");
            }
        }

        [Fact]
        public void The_robot_repeats_a_card_when_it_is_the_only_one_it_may_play()
        {
            var n = new Night(5);
            n.Robot.Only = new[] { DirectorCard.Knock };
            n.Robot.SetOn(true, 0);
            n.Go(600);
            Assert.True(n.Plays.Count >= 5);
            foreach (PlayRecord p in n.Plays) Assert.Equal(DirectorCard.Knock, p.Card);
        }

        [Fact]
        public void The_night_builds_up_scares_and_knocks_early_deadly_cards_later()
        {
            int earlyLethal = 0, earlyScare = 0, lateLethal = 0, early = 0, late = 0;
            for (int seed = 1; seed <= 8; seed++)
            {
                Night n = Long(seed, 2400);
                foreach (PlayRecord p in n.Plays)
                {
                    CardDef d = DirectorDeck.Get(p.Card);
                    if (p.Time < 300)
                    {
                        early++;
                        if (d.Lethal) earlyLethal++;
                        if (d.Kind == CardKind.Scare) earlyScare++;
                    }
                    else if (p.Time > 1500)
                    {
                        late++;
                        if (d.Lethal) lateLethal++;
                    }
                }
            }
            Assert.Equal(0, earlyLethal); // nothing deadly in the first five minutes
            Assert.True(earlyScare * 10 >= early * 7, "early plays are scares and knocks (" + earlyScare + " of " + early + ")");
            Assert.True(lateLethal >= 16, "late in the night deadly cards are common (" + lateLethal + " of " + late + ")");
        }

        [Fact]
        public void The_robot_spends_over_a_long_night()
        {
            for (int seed = 1; seed <= 4; seed++)
            {
                Night n = Long(seed, 3000);
                DirectorStats st = n.Run.Stats;
                Assert.True(st.Spent >= 0.5 * st.Earned, "seed " + seed + " spent " + st.Spent + " of " + st.Earned + " earned");
                Assert.True(n.Plays.Count >= 30, "seed " + seed + " played " + n.Plays.Count + " cards");
                Assert.True(st.LethalSent >= 3, "seed " + seed + " sent " + st.LethalSent + " deadly threats");
                Assert.Equal(n.Robot.Plays, n.Plays.Count);
            }
        }

        // ---------------------------------------------------------------- switching

        [Fact]
        public void Switching_it_off_stops_it_at_once_and_on_again_waits_first()
        {
            var n = new Night(9);
            n.Robot.SetOn(true, 0);
            n.Run.SetAuto(true, 0, n.All);
            n.Go(400);
            int plays = n.Robot.Plays;
            Assert.True(plays > 0);
            // plenty to play, its time has come: off in the same frame, nothing more
            Traverse(n.Run, "points", 10.0);
            n.Now += 100;
            n.Robot.SetOn(false, n.Now);
            Assert.True(n.Run.SetAuto(false, n.Now, n.All));
            Assert.False(n.Robot.On);
            Assert.False(n.Run.Auto);
            for (int i = 0; i < 400; i++)
            {
                n.Now += 0.5;
                Assert.False(n.Robot.Step(n.Run, n.W, n.Now, n.All));
            }
            Assert.Equal(plays, n.Robot.Plays);
            // on again: the first move comes after its wait
            double t = n.Now;
            n.Robot.SetOn(true, t);
            Assert.False(n.Robot.Step(n.Run, n.W, t, n.All));
            Assert.True(n.Robot.NextAt >= t + DirectorRobot.FirstMin);
            Assert.Contains(n.All, e => e.Phase == DirectorPhase.AutoOff);
        }

        [Fact]
        public void The_robot_stands_still_without_a_director_and_after_the_run()
        {
            var n = new Night(4);
            n.Robot.SetOn(true, 0);
            n.DirectorGoneAt = 100;
            n.Go(120);
            int plays = n.Robot.Plays;
            n.Go(400);
            Assert.Equal(plays, n.Robot.Plays); // the director left: no regeneration and no robot either
            var m = new Night(4);
            m.Robot.SetOn(true, 0);
            m.Go(60);
            m.Run.End(DirectorRun.EndKind.Death, "ASSASSINATED", "1:00 AM", m.Now, m.All);
            int p2 = m.Robot.Plays;
            m.Go(200);
            Assert.Equal(p2, m.Robot.Plays);
        }

        [Fact]
        public void It_is_deterministic_for_a_seed_and_differs_between_seeds()
        {
            Func<int, string> trace = seed =>
            {
                Night n = Long(seed, 900);
                var sb = new System.Text.StringBuilder();
                foreach (PlayRecord p in n.Plays) sb.Append(p.Card).Append('@').Append(p.Time).Append(';');
                return sb.ToString();
            };
            Assert.Equal(trace(21), trace(21));
            Assert.NotEqual(trace(21), trace(22));
        }

        // ---------------------------------------------------------------- marks, summary, winner

        [Fact]
        public void The_robots_plays_say_robot_in_the_lines_the_timeline_and_the_summary()
        {
            Night n = Long(2, 900);
            var robotFired = new List<DirectorEvent>();
            foreach (DirectorEvent e in n.All) if (e.Robot && e.Phase == DirectorPhase.Fired) robotFired.Add(e);
            Assert.True(robotFired.Count >= 5);
            Assert.Contains("robot: " + DirectorDeck.Name(robotFired[0].Card), DirectorLines.Line(robotFired[0]));
            DirectorSummary sum = n.Run.End(DirectorRun.EndKind.Ending, null, "4:00 AM", n.Now, n.All);
            Assert.True(sum.RobotCards <= n.Robot.Plays && sum.RobotCards >= n.Robot.Plays - 3, "robot cards " + sum.RobotCards + " of " + n.Robot.Plays + " plays (the last may still wait for its cue)");
            Assert.True(sum.RobotCards > 0);
            Assert.True(sum.AutoSeconds > 800);
            bool inTimeline = false;
            foreach (string l in sum.Timeline) if (l.Contains("robot: ")) inTimeline = true;
            Assert.True(inTimeline, "the timeline marks the robot's plays");
            Assert.Contains("Robot director: " + sum.RobotCards, sum.Lines(false));
            // the summary survives the wire
            var back = RoundTrip(sum);
            Assert.Equal(sum.RobotCards, back.RobotCards);
            Assert.Equal(sum.AutoSeconds, back.AutoSeconds);
            Assert.Equal(sum.Timeline.Count, back.Timeline.Count);
        }

        static DirectorSummary RoundTrip(DirectorSummary s)
        {
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            return DirectorSummary.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
        }

        [Fact]
        public void A_version_1_summary_still_reads_without_the_robot_fields()
        {
            var s = new DirectorSummary { Cause = "x", GameClock = "1 AM" };
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            byte[] all = ms.ToArray();
            byte[] old = new byte[all.Length - 8];
            Array.Copy(all, old, old.Length);
            old[0] = 1;
            DirectorSummary back = DirectorSummary.Read(new BinaryReader(new MemoryStream(old)));
            Assert.Equal(0, back.RobotCards);
            Assert.Equal(0f, back.AutoSeconds);
        }

        [Fact]
        public void A_humans_plays_carry_no_robot_mark_and_auto_mode_leaves_the_winner_rule_alone()
        {
            var n = new Night(1);
            n.Go(200);
            byte id;
            Assert.True(n.Run.Play(DirectorCard.Knock, DirectorTrigger.Now, null, n.W, n.Now, n.All, out id).Accepted);
            n.Go(5);
            foreach (DirectorEvent e in n.All) Assert.False(e.Robot);
            Assert.DoesNotContain("robot", DirectorLines.Line(n.All[n.All.Count - 1]));
            // the winner rule: the ending is the hacker's, a death the director's, with or without the robot
            foreach (bool robotOn in new[] { false, true })
            {
                Night a = Long(3, 300);
                if (!robotOn) { a.Robot.SetOn(false, a.Now); a.Run.SetAuto(false, a.Now, a.All); }
                a.Run.End(DirectorRun.EndKind.Ending, null, "4:00 AM", a.Now, a.All);
                Assert.Equal(DirectorResult.HackerWon, a.Run.Result);
                Night b = Long(3, 300);
                if (!robotOn) { b.Robot.SetOn(false, b.Now); b.Run.SetAuto(false, b.Now, b.All); }
                b.Run.End(DirectorRun.EndKind.Death, "ASSASSINATED", "1:00 AM", b.Now, b.All);
                Assert.Equal(DirectorResult.DirectorWon, b.Run.Result);
            }
        }

        // ---------------------------------------------------------------- the wire and the board

        [Fact]
        public void The_auto_request_the_state_flag_and_the_event_mark_travel()
        {
            MsgType t;
            var m = (DirectorAutoMsg)Codec.Decode(Codec.Encode(new DirectorAutoMsg { On = true }), out t);
            Assert.Equal(MsgType.DirectorAuto, t);
            Assert.True(m.On);
            var st = (DirectorStateMsg)Codec.Decode(Codec.Encode(new DirectorStateMsg { AutoOn = true }), out t);
            Assert.True(st.AutoOn);
            var ev = (DirectorEventMsg)Codec.Decode(Codec.Encode(new DirectorEventMsg { Event = new DirectorEvent { Card = DirectorCard.Knock, Phase = DirectorPhase.Fired, Robot = true } }), out t);
            Assert.True(ev.Event.Robot);
            var on = (DirectorEventMsg)Codec.Decode(Codec.Encode(new DirectorEventMsg { Event = new DirectorEvent { Phase = DirectorPhase.AutoOn } }), out t);
            Assert.Equal(DirectorPhase.AutoOn, on.Event.Phase);
            // a 1.9 host sends neither flag: it reads as off
            byte[] bytes = Codec.Encode(new DirectorStateMsg { AutoOn = true });
            byte[] old = new byte[bytes.Length - 1];
            Array.Copy(bytes, old, old.Length);
            Assert.False(((DirectorStateMsg)Codec.Decode(old, out t)).AutoOn);
            bytes = Codec.Encode(new DirectorEventMsg { Event = new DirectorEvent { Phase = DirectorPhase.Fired, Robot = true } });
            old = new byte[bytes.Length - 1];
            Array.Copy(bytes, old, old.Length);
            Assert.False(((DirectorEventMsg)Codec.Decode(old, out t)).Event.Robot);
        }

        [Fact]
        public void The_board_shows_auto_mode_and_the_director_cannot_send_while_it_is_on()
        {
            var b = new DirectorBoard();
            var st = new DirectorStateMsg();
            foreach (CardDef d in DirectorDeck.All) st.Cards.Add(new CardStatus { Card = d.Card, Reason = DirectorReason.Ok, UsesLeft = 255 });
            b.OnState(st, 1);
            Assert.Equal("AUTO: OFF", b.AutoText);
            b.Select(DirectorCard.Knock);
            Assert.True(b.CanSend);
            st.AutoOn = true;
            b.OnState(st, 2);
            Assert.True(b.AutoOn);
            Assert.Equal("AUTO: ON", b.AutoText);
            Assert.False(b.CanSend);
            Assert.Equal(SendStep.None, b.Press(2));
            Assert.Contains("auto mode", DirectorText.Status(DirectorReason.AutoMode, null));
        }

        [Fact]
        public void Auto_events_are_logged_once_per_switch()
        {
            var run = new DirectorRun(new DirectorSettings());
            var ev = new List<DirectorEvent>();
            run.Tick(0, new DirectorWorld { Live = true, MutexIdle = true, PowerOn = true, DirectorHere = true }, null, ev);
            Assert.True(run.SetAuto(true, 1, ev));
            Assert.False(run.SetAuto(true, 2, ev));
            Assert.True(run.SetAuto(false, 3, ev));
            Assert.False(run.SetAuto(false, 4, ev));
            Assert.Equal(2, ev.Count);
            Assert.Contains("auto mode ON", DirectorLines.Line(ev[0]));
            Assert.Contains("auto mode OFF", DirectorLines.Line(ev[1]));
            Assert.Equal(1, run.Stats.AutoSwitches);
        }
    }
}
