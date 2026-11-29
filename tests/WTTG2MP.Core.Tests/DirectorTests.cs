using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Mode B "Director" (plan M7): budget, costs, cooldowns, grace, respites, gates, traps, the summary, the wire.</summary>
    public class DirectorTests
    {
        /// <summary>A world where every card could go: live, threats begun, Lucas armed, online at the PC with a long trace.</summary>
        static DirectorWorld Open()
        {
            return new DirectorWorld
            {
                Live = true,
                MutexIdle = true,
                ThreatsBegun = true,
                LucasArmed = true,
                PowerOn = true,
                Online = true,
                OpenForHacks = true,
                AtPc = true,
                OwnsScanner = true,
                FirstDelivery = true,
                CultSpawnHere = true,
                DollMakerAvailable = true,
                DollMakerReleased = true,
                TraceRunning = true,
                TraceLeft = 400,
                Place = GuardPlace.MainRoom,
                PlaceName = "MAIN_ROON",
                DirectorHere = true,
            };
        }

        sealed class Runner
        {
            public readonly List<DirectorCard> Ran = new List<DirectorCard>();
            public bool Answer = true;
            public string Detail;

            public bool Run(DirectorCard c, DirectorTrigger t, string text, out string detail)
            {
                Ran.Add(c);
                detail = Detail;
                return Answer;
            }
        }

        /// <summary>A run with lots of points and the grace over (at run time 200 s).</summary>
        static DirectorRun Rich(out double now, DirectorSettings s = null)
        {
            s = s ?? new DirectorSettings();
            s.StartPoints = 20;
            s.Cap = 20;
            var run = new DirectorRun(s);
            var ev = new List<DirectorEvent>();
            run.Tick(0, Open(), new Runner().Run, ev);
            now = 200;
            run.Tick(now, Open(), new Runner().Run, ev);
            return run;
        }

        static DirectorVerdict Play(DirectorRun run, DirectorCard c, DirectorTrigger t, DirectorWorld w, double now, List<DirectorEvent> ev = null)
        {
            byte id;
            return run.Play(c, t, c == DirectorCard.Message ? "hello" : null, w, now, ev ?? new List<DirectorEvent>(), out id);
        }

        // ---------------------------------------------------------------- budget

        [Fact]
        public void The_budget_starts_at_3_and_grows_one_point_per_30_s_to_10()
        {
            var run = new DirectorRun(new DirectorSettings());
            var ev = new List<DirectorEvent>();
            var r = new Runner();
            run.Tick(0, Open(), r.Run, ev);
            Assert.Equal(3, run.Whole);
            run.Tick(30, Open(), r.Run, ev);
            Assert.Equal(4, run.Whole);
            run.Tick(29.9 + 30 * 10, Open(), r.Run, ev);
            Assert.Equal(10, run.Whole);
            run.Tick(10000, Open(), r.Run, ev);
            Assert.Equal(10, run.Whole); // the cap stops banking a whole night
            Assert.Equal(10.0, run.Points, 6);
        }

        [Theory]
        [InlineData(DirectorBudget.Slow, 45f, 8)]
        [InlineData(DirectorBudget.Normal, 30f, 10)]
        [InlineData(DirectorBudget.Fast, 20f, 12)]
        public void Presets_set_the_regeneration_and_the_cap(DirectorBudget b, float regen, int cap)
        {
            var s = new DirectorSettings { Budget = b };
            Assert.Equal(regen, s.Regen);
            Assert.Equal(cap, s.MaxPoints);
            var run = new DirectorRun(s);
            var ev = new List<DirectorEvent>();
            run.Tick(0, Open(), new Runner().Run, ev);
            run.Tick(regen * 2, Open(), new Runner().Run, ev);
            Assert.Equal(5, run.Whole);
            run.Tick(100000, Open(), new Runner().Run, ev);
            Assert.Equal(cap, run.Whole);
        }

        [Fact]
        public void Regeneration_stops_while_paused_during_a_threat_and_while_the_director_is_gone()
        {
            var run = new DirectorRun(new DirectorSettings());
            var ev = new List<DirectorEvent>();
            var r = new Runner();
            run.Tick(0, Open(), r.Run, ev);
            DirectorWorld paused = Open();
            paused.Paused = true;
            run.Tick(60, paused, r.Run, ev);
            Assert.Equal(3, run.Whole);
            Assert.True(run.RegenHeld);
            DirectorWorld threat = Open();
            threat.MutexIdle = false;
            run.Tick(120, threat, r.Run, ev);
            Assert.Equal(3, run.Whole);
            DirectorWorld gone = Open();
            gone.DirectorHere = false;
            run.Tick(180, gone, r.Run, ev);
            Assert.Equal(3, run.Whole);
            run.Tick(210, Open(), r.Run, ev);
            Assert.Equal(4, run.Whole);
        }

        [Fact]
        public void A_card_over_budget_is_refused_with_the_points_needed()
        {
            var run = new DirectorRun(new DirectorSettings());
            var ev = new List<DirectorEvent>();
            run.Tick(0, Open(), new Runner().Run, ev);
            run.Tick(100, Open(), new Runner().Run, ev); // 3 + 3.33 points (the budget is checked before the grace)
            DirectorVerdict v = Play(run, DirectorCard.DollMaker, DirectorTrigger.Now, Open(), 100, ev);
            Assert.Equal(DirectorReason.NoBudget, v.Reason);
            Assert.Contains("8 points", v.Detail);
            Assert.Contains("needs 8 points", DirectorText.Status(v.Reason, v.Detail));
            Assert.Equal(1, run.Stats.Refusals);
        }

        // ---------------------------------------------------------------- costs, refunds, cooldowns

        [Fact]
        public void A_sent_card_is_paid_fired_at_the_next_tick_and_cools_down_from_the_fire_time()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now, ev).Accepted);
            Assert.Equal(19, run.Whole);
            Assert.Empty(r.Ran);
            run.Tick(now + 0.1, Open(), r.Run, ev);
            Assert.Equal(new[] { DirectorCard.Knock }, r.Ran.ToArray());
            Assert.Equal(DirectorReason.Cooldown, Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now + 10).Reason);
            Assert.Equal("0:11", Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now + 9.1).Detail);
            Assert.True(Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now + 20.2).Accepted);
            Assert.Contains(ev, e => e.Phase == DirectorPhase.Fired && e.Card == DirectorCard.Knock);
        }

        [Fact]
        public void A_card_the_game_refuses_is_refunded_in_full()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner { Answer = false, Detail = "the cult has no spawn where the hacker is (KITCHEN)" };
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), now, ev).Accepted);
            Assert.Equal(15, run.Whole);
            run.Tick(now + 3.1, Open(), r.Run, ev); // after the cue
            Assert.Single(r.Ran);
            Assert.Equal(20, run.Whole);
            Assert.Equal(5, run.Stats.Refunded);
            Assert.Equal(0, run.CooldownLeft(DirectorCard.Cult, now + 4)); // no cooldown for a card that did not fire
            DirectorEvent refused = ev.Find(e => e.Phase == DirectorPhase.Refused);
            Assert.Equal(5, refused.Points);
            Assert.Contains("KITCHEN", DirectorLines.Line(refused));
        }

        [Fact]
        public void Once_per_run_cards_are_used_up()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner();
            DirectorWorld w = Open();
            w.ThreatsBegun = false;
            Assert.True(Play(run, DirectorCard.Wake, DirectorTrigger.Now, w, now).Accepted);
            run.Tick(now + 0.1, w, r.Run, new List<DirectorEvent>());
            Assert.True(run.Used(DirectorCard.Wake));
            Assert.Equal(DirectorReason.UsedUp, Play(run, DirectorCard.Wake, DirectorTrigger.Now, w, now + 1).Reason);
            Assert.Equal(0, run.Status(DirectorCard.Wake, w, now + 1).UsesLeft);
            Assert.Equal(255, run.Status(DirectorCard.Knock, w, now + 1).UsesLeft);
        }

        // ---------------------------------------------------------------- grace, threats begun, Lucas

        [Fact]
        public void The_opening_grace_allows_only_scares()
        {
            var s = new DirectorSettings { StartPoints = 20, Cap = 20 };
            var run = new DirectorRun(s);
            var ev = new List<DirectorEvent>();
            run.Tick(0, Open(), new Runner().Run, ev);
            DirectorVerdict v = Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), 30);
            Assert.Equal(DirectorReason.OpeningGrace, v.Reason);
            Assert.Equal("1:30", v.Detail);
            Assert.Equal(DirectorReason.OpeningGrace, Play(run, DirectorCard.Virus, DirectorTrigger.Now, Open(), 30).Reason);
            Assert.True(Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), 30).Accepted);
            Assert.True(Play(run, DirectorCard.Message, DirectorTrigger.Now, Open(), 30).Accepted);
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), 120.5).Accepted);
        }

        [Fact]
        public void Lethal_cards_need_the_nights_threats()
        {
            double now;
            DirectorRun run = Rich(out now);
            DirectorWorld w = Open();
            w.ThreatsBegun = false;
            w.LucasArmed = false;
            foreach (DirectorCard c in new[] { DirectorCard.Cult, DirectorCard.Trace, DirectorCard.Lucas, DirectorCard.Blackout })
                Assert.Equal(DirectorReason.ThreatsNotBegun, Play(run, c, DirectorTrigger.Now, w, now).Reason);
            Assert.Equal(DirectorReason.ThreatsNotBegun, Play(run, DirectorCard.Breather, DirectorTrigger.DeadDrop, w, now).Reason);
            // the doll maker waits for the hacker's visit of his site (which begins the threats in the game, L-4)
            w.DollMakerReleased = false;
            Assert.Equal(DirectorReason.DollMakerNotReleased, Play(run, DirectorCard.DollMaker, DirectorTrigger.Now, w, now).Reason);
            w.DollMakerReleased = true; // a world that cannot be (his release begins the threats): the threats rule still holds
            Assert.Equal(DirectorReason.ThreatsNotBegun, Play(run, DirectorCard.DollMaker, DirectorTrigger.Now, w, now).Reason);
            w.ThreatsBegun = true;
            Assert.True(Play(run, DirectorCard.DollMaker, DirectorTrigger.Now, w, now).Accepted);
        }

        [Fact]
        public void Wake_the_building_opens_the_lethal_cards()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            DirectorWorld w = Open();
            w.ThreatsBegun = false;
            Assert.Equal(DirectorReason.ThreatsNotBegun, Play(run, DirectorCard.Cult, DirectorTrigger.Now, w, now).Reason);
            Assert.True(Play(run, DirectorCard.Wake, DirectorTrigger.Now, w, now, ev).Accepted);
            run.Tick(now + 0.1, w, r.Run, ev);
            Assert.Equal(DirectorCard.Wake, r.Ran[0]);
            w.ThreatsBegun = true; // the game's activation
            Assert.Equal(DirectorReason.UsedUp, Play(run, DirectorCard.Wake, DirectorTrigger.Now, w, now + 1).Reason);
            Assert.Equal(DirectorReason.AlreadyAwake, new DirectorRun(new DirectorSettings { StartPoints = 20 }).Validate(DirectorCard.Wake, DirectorTrigger.Now, null, w, 500).Reason);
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Now, w, now + 1).Accepted);
        }

        [Theory]
        [InlineData(LucasFrom.GameArmed, false, true, DirectorReason.LucasNotArmed)]
        [InlineData(LucasFrom.GameArmed, false, false, DirectorReason.ThreatsNotBegun)]
        [InlineData(LucasFrom.GameArmed, true, true, DirectorReason.Ok)]
        [InlineData(LucasFrom.ThreatsBegun, false, true, DirectorReason.Ok)]
        [InlineData(LucasFrom.ThreatsBegun, false, false, DirectorReason.ThreatsNotBegun)]
        [InlineData(LucasFrom.Anytime, false, false, DirectorReason.Ok)]
        public void Lucas_follows_the_LucasFrom_setting(LucasFrom from, bool armed, bool begun, DirectorReason expect)
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Lucas = from });
            DirectorWorld w = Open();
            w.LucasArmed = armed;
            w.ThreatsBegun = begun;
            Assert.Equal(expect, Play(run, DirectorCard.Lucas, DirectorTrigger.Now, w, now).Reason);
        }

        [Fact]
        public void The_owners_defaults_are_the_answers_of_23_October()
        {
            var s = new DirectorSettings();
            Assert.Equal(DirectorBudget.Normal, s.Budget);
            Assert.Equal(3, s.StartPoints);
            Assert.Equal(30f, s.Regen);
            Assert.Equal(10, s.MaxPoints);
            Assert.Equal(DirectorSource.DirectorOnly, s.Source);
            Assert.Equal(LucasFrom.GameArmed, s.Lucas);
            Assert.Equal(HackerCue.Vague, s.Cue);
            Assert.True(s.Winner);
        }

        // ---------------------------------------------------------------- respites and one threat at a time

        [Fact]
        public void Respites_run_from_the_mutex_going_idle()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            DirectorWorld busy = Open();
            busy.MutexIdle = false;
            run.Tick(now, busy, r.Run, ev);
            Assert.Equal(DirectorReason.ThreatRunning, Play(run, DirectorCard.Lucas, DirectorTrigger.Now, busy, now).Reason);
            run.Tick(now + 10, Open(), r.Run, ev); // the threat ended
            DirectorVerdict v = Play(run, DirectorCard.Lucas, DirectorTrigger.Now, Open(), now + 10);
            Assert.Equal(DirectorReason.Respite, v.Reason);
            Assert.Equal("1:30", v.Detail);
            Assert.Equal(DirectorReason.Respite, Play(run, DirectorCard.Virus, DirectorTrigger.Now, Open(), now + 25).Reason);
            Assert.True(Play(run, DirectorCard.Virus, DirectorTrigger.Now, Open(), now + 30.1).Accepted); // 20 s for any card
            Assert.True(Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now + 11).Accepted); // scares always
            Assert.Equal(DirectorReason.Respite, Play(run, DirectorCard.Lucas, DirectorTrigger.Now, Open(), now + 99).Reason);
            Assert.True(Play(run, DirectorCard.Lucas, DirectorTrigger.Now, Open(), now + 100.1).Accepted);
        }

        [Fact]
        public void The_cult_card_is_playable_in_a_blackout_but_keeps_its_other_gates()
        {
            // owner answer 7 Nov 2026 (R117): the power being off no longer refuses the cult; the rest of its gates stand
            double now;
            DirectorRun run = Rich(out now);
            DirectorWorld dark = Open();
            dark.PowerOn = false;
            DirectorWorld noSpawn = dark;
            noSpawn.CultSpawnHere = false;
            Assert.Equal(DirectorReason.NoCultSpawn, run.Validate(DirectorCard.Cult, DirectorTrigger.Now, null, noSpawn, now).Reason);
            DirectorWorld busy = dark;
            busy.MutexIdle = false;
            Assert.Equal(DirectorReason.ThreatRunning, run.Validate(DirectorCard.Cult, DirectorTrigger.Now, null, busy, now).Reason);
            DirectorWorld early = dark;
            early.ThreatsBegun = false;
            Assert.Equal(DirectorReason.ThreatsNotBegun, run.Validate(DirectorCard.Cult, DirectorTrigger.Now, null, early, now).Reason);
            // the other cards that need the power still say so
            Assert.Equal(DirectorReason.PowerOff, run.Validate(DirectorCard.Blackout, DirectorTrigger.Now, null, dark, now).Reason);
            Assert.Equal(DirectorReason.PowerOff, run.Validate(DirectorCard.Lucas, DirectorTrigger.Now, null, dark, now).Reason);
            Assert.Equal(DirectorReason.Ok, run.Validate(DirectorCard.Cult, DirectorTrigger.Now, null, dark, now).Reason);
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Bathroom, dark, now).Accepted); // a trap arms in the dark too
            Assert.False(Play(run, DirectorCard.Cult, DirectorTrigger.Now, dark, now).Accepted); // armed already
        }

        [Fact]
        public void A_blackout_or_a_hack_ending_starts_the_short_respite_only()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            DirectorWorld dark = Open();
            dark.PowerOn = false;
            run.Tick(now, dark, r.Run, ev);
            run.Tick(now + 5, Open(), r.Run, ev);
            Assert.Equal(DirectorReason.Respite, Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), now + 10).Reason);
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), now + 25.1).Accepted);
        }

        [Fact]
        public void Combination_rules_no_trace_while_hacked_no_hack_under_90_s_of_trace()
        {
            double now;
            DirectorRun run = Rich(out now);
            DirectorWorld hacked = Open();
            hacked.BeingHacked = true;
            Assert.Equal(DirectorReason.BeingHacked, Play(run, DirectorCard.Trace, DirectorTrigger.Now, hacked, now).Reason);
            DirectorWorld shortTrace = Open();
            shortTrace.TraceLeft = 80;
            Assert.Equal(DirectorReason.TraceShort, Play(run, DirectorCard.Hack, DirectorTrigger.Now, shortTrace, now).Reason);
            shortTrace.TraceLeft = 95;
            Assert.True(Play(run, DirectorCard.Hack, DirectorTrigger.Now, shortTrace, now).Accepted);
        }

        [Theory]
        [InlineData(DirectorCard.FalseAlert, "OwnsScanner", DirectorReason.NoScanner)]
        [InlineData(DirectorCard.Blackout, "PowerOn", DirectorReason.PowerOff)]
        [InlineData(DirectorCard.Blackout, "LockedOut", DirectorReason.LockedOut)]
        [InlineData(DirectorCard.Hack, "Online", DirectorReason.Offline)]
        [InlineData(DirectorCard.Hack, "AtPc", DirectorReason.NotAtPc)]
        [InlineData(DirectorCard.Hack, "OpenForHacks", DirectorReason.HacksNotBegun)]
        [InlineData(DirectorCard.Trace, "Online", DirectorReason.Offline)]
        [InlineData(DirectorCard.Trace, "TraceRunning", DirectorReason.NoTrace)]
        [InlineData(DirectorCard.Trace, "TraceShort", DirectorReason.NoTrace)]
        [InlineData(DirectorCard.Cult, "CultSpawnHere", DirectorReason.NoCultSpawn)]
        [InlineData(DirectorCard.Cult, "MutexIdle", DirectorReason.ThreatRunning)]
        [InlineData(DirectorCard.Lucas, "LockedOut", DirectorReason.LockedOut)]
        [InlineData(DirectorCard.Lucas, "BeingHacked", DirectorReason.BeingHacked)]
        [InlineData(DirectorCard.DollMaker, "DollMakerAvailable", DirectorReason.DollMakerDone)]
        [InlineData(DirectorCard.Knock, "Paused", DirectorReason.Paused)]
        [InlineData(DirectorCard.Knock, "Live", DirectorReason.NotLive)]
        [InlineData(DirectorCard.Knock, "NightOver", DirectorReason.NightOver)]
        public void Every_card_has_its_gates_with_a_reason(DirectorCard card, string flip, DirectorReason expect)
        {
            double now;
            DirectorRun run = Rich(out now);
            DirectorWorld w = Open();
            switch (flip)
            {
                case "OwnsScanner": w.OwnsScanner = false; break;
                case "PowerOn": w.PowerOn = false; break;
                case "LockedOut": w.LockedOut = true; break;
                case "Online": w.Online = false; break;
                case "AtPc": w.AtPc = false; break;
                case "OpenForHacks": w.OpenForHacks = false; break;
                case "TraceRunning": w.TraceRunning = false; break;
                case "TraceShort": w.TraceLeft = 59; break;
                case "CultSpawnHere": w.CultSpawnHere = false; break;
                case "MutexIdle": w.MutexIdle = false; break;
                case "BeingHacked": w.BeingHacked = true; break;
                case "DollMakerAvailable": w.DollMakerAvailable = false; break;
                case "Paused": w.Paused = true; break;
                case "Live": w.Live = false; break;
                case "NightOver": w.NightOver = true; break;
            }
            DirectorVerdict v = Play(run, card, DirectorTrigger.Now, w, now);
            Assert.Equal(expect, v.Reason);
            Assert.NotEqual(expect.ToString(), DirectorText.Status(v.Reason, v.Detail)); // words, not the enum
            if (expect == DirectorReason.NoCultSpawn) Assert.Equal("MAIN_ROON", v.Detail);
            Assert.Equal(20, run.Whole); // refusals cost nothing
        }

        [Fact]
        public void A_bad_trigger_or_message_is_refused()
        {
            double now;
            DirectorRun run = Rich(out now);
            Assert.Equal(DirectorReason.BadTrigger, Play(run, DirectorCard.Knock, DirectorTrigger.Outside, Open(), now).Reason);
            byte id;
            Assert.Equal(DirectorReason.BadText, run.Play(DirectorCard.Message, DirectorTrigger.Now, "  ", Open(), now, new List<DirectorEvent>(), out id).Reason);
            Assert.Equal(DirectorReason.BadText, run.Play(DirectorCard.Message, DirectorTrigger.Now, new string('x', 81), Open(), now, new List<DirectorEvent>(), out id).Reason);
            Assert.Equal(DirectorReason.UnknownCard, Play(run, (DirectorCard)99, DirectorTrigger.Now, Open(), now).Reason);
        }

        // ---------------------------------------------------------------- the cue

        [Theory]
        [InlineData(HackerCue.Vague, 3.0, true)]
        [InlineData(HackerCue.None, 0.0, false)]
        [InlineData(HackerCue.Named, 0.0, true)]
        public void The_cue_comes_3_s_before_a_lethal_card_or_named_at_fire_time(HackerCue cue, double delay, bool anyCue)
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = cue });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Lucas, DirectorTrigger.Now, Open(), now, ev).Accepted);
            if (cue == HackerCue.Vague)
            {
                DirectorEvent c = ev.Find(e => e.Phase == DirectorPhase.Cue);
                Assert.Equal("You feel watched...", c.Detail);
                run.Tick(now + 2.9, Open(), r.Run, ev);
                Assert.Empty(r.Ran);
            }
            run.Tick(now + delay + 0.01, Open(), r.Run, ev);
            Assert.Single(r.Ran);
            List<DirectorEvent> cues = ev.FindAll(e => e.Phase == DirectorPhase.Cue);
            Assert.Equal(anyCue ? 1 : 0, cues.Count);
            if (cue == HackerCue.Named) Assert.Equal("The director sent Lucas", cues[0].Detail);
        }

        [Fact]
        public void Scares_and_nuisances_never_get_a_cue()
        {
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now, ev);
            Play(run, DirectorCard.Blackout, DirectorTrigger.Now, Open(), now, ev);
            run.Tick(now + 0.1, Open(), new Runner().Run, ev);
            Assert.DoesNotContain(ev, e => e.Phase == DirectorPhase.Cue);
        }

        // ---------------------------------------------------------------- traps

        [Fact]
        public void A_trap_fires_when_its_trigger_held_1_s_and_not_before()
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Lucas, DirectorTrigger.Outside, Open(), now, ev).Accepted);
            Assert.Equal(14, run.Whole);
            Assert.Contains(ev, e => e.Phase == DirectorPhase.Armed);
            DirectorWorld outside = Open();
            outside.AtPc = false;
            outside.Place = GuardPlace.Hallway8;
            run.Tick(now + 1, Open(), r.Run, ev);
            run.Tick(now + 2, outside, r.Run, ev);
            run.Tick(now + 2.5, Open(), r.Run, ev); // flickered back
            run.Tick(now + 3, outside, r.Run, ev);
            run.Tick(now + 3.9, outside, r.Run, ev);
            Assert.Empty(r.Ran);
            run.Tick(now + 4.01, outside, r.Run, ev);
            Assert.Equal(new[] { DirectorCard.Lucas }, r.Ran.ToArray());
            Assert.Equal(1, run.Stats.TrapsFired);
            Assert.Empty(run.Traps);
        }

        [Fact]
        public void A_trap_waits_through_a_failing_gate_and_a_respite()
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Bathroom, Open(), now, ev).Accepted);
            DirectorWorld bath = Open();
            bath.AtPc = false;
            bath.Place = GuardPlace.Bathroom;
            bath.CultSpawnHere = false;
            run.Tick(now + 1, bath, r.Run, ev);
            run.Tick(now + 5, bath, r.Run, ev);
            Assert.Empty(r.Ran); // no spawn there: it waits
            DirectorWorld busy = bath;
            busy.MutexIdle = false;
            busy.CultSpawnHere = true;
            run.Tick(now + 6, busy, r.Run, ev);
            run.Tick(now + 7, bath.WithSpawn(), r.Run, ev); // the threat ended: respite 90 s
            run.Tick(now + 50, bath.WithSpawn(), r.Run, ev);
            Assert.Empty(r.Ran);
            run.Tick(now + 97.5, bath.WithSpawn(), r.Run, ev);
            Assert.Single(r.Ran);
        }

        [Fact]
        public void A_threat_waiting_for_its_cue_refuses_a_second_threat_in_the_same_frame()
        {
            // review L-3: a modified guest's two plays handled in one update must not both validate against the idle world
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), now, ev).Accepted);
            Assert.Equal(DirectorReason.ThreatRunning, Play(run, DirectorCard.Trace, DirectorTrigger.Now, Open(), now, ev).Reason);
            Assert.Equal(DirectorReason.ThreatRunning, Play(run, DirectorCard.Blackout, DirectorTrigger.Now, Open(), now, ev).Reason);
            Assert.Equal(DirectorReason.ThreatRunning, run.Status(DirectorCard.Hack, Open(), now).Reason);
            Assert.Single(ev.FindAll(e => e.Phase == DirectorPhase.Cue));
            Assert.Equal(15, run.Whole); // only the cult was paid
            // a scare is not a threat: it still goes
            Assert.True(Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now, ev).Accepted);
        }

        [Fact]
        public void A_trap_waits_while_a_threat_is_pending_and_in_the_tick_that_fires_it()
        {
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            var r = new Runner();
            Assert.True(Play(run, DirectorCard.Hack, DirectorTrigger.AtPc, Open(), now, ev).Accepted); // a trap, armed first
            run.Tick(now + 0.5, Open(), r.Run, ev); // its trigger holds from here
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), now + 0.5, ev).Accepted);
            run.Tick(now + 1.6, Open(), r.Run, ev); // the trap's hold is over, the cult's cue runs
            Assert.Empty(r.Ran);
            run.Tick(now + 3.6, Open(), r.Run, ev); // the cult fires; the trap does not join it in the same tick
            Assert.Equal(new[] { DirectorCard.Cult }, r.Ran.ToArray());
            Assert.Single(run.Traps);
        }

        [Fact]
        public void A_refund_at_the_cap_counts_only_what_came_back()
        {
            // review L-6
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            byte id;
            Assert.True(run.Play(DirectorCard.Blackout, DirectorTrigger.Outside, null, Open(), now, ev, out id).Accepted);
            Assert.True(run.Cancel(id, now, ev));
            Assert.Equal(20, run.Whole);
            Assert.Equal(3, run.Stats.Refunded); // under the cap: all of it
            Assert.True(run.Play(DirectorCard.Blackout, DirectorTrigger.Outside, null, Open(), now, ev, out id).Accepted);
            run.Tick(now + 100, Open(), new Runner().Run, ev); // the budget is back at its cap
            Assert.Equal(20, run.Whole);
            Assert.True(run.Cancel(id, now + 100, ev));
            Assert.Equal(20, run.Whole);
            Assert.Equal(3, run.Stats.Refunded); // nothing came back the second time
            Assert.Equal(0, ev.FindLast(e => e.Phase == DirectorPhase.Cancelled).Points);
        }

        [Fact]
        public void A_trap_expires_after_4_min_with_half_the_points_back_rounded_down()
        {
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Blackout, DirectorTrigger.Outside, Open(), now, ev).Accepted); // 3 points
            Assert.Equal(17, run.Whole);
            run.Tick(now + 239, Open(), new Runner().Run, ev);
            Assert.Single(run.Traps);
            run.Tick(now + 240, Open(), new Runner().Run, ev);
            Assert.Empty(run.Traps);
            DirectorEvent ex = ev.Find(e => e.Phase == DirectorPhase.Expired);
            // 4 minutes refilled the budget to its cap: the half point back (1) is lost there and not counted (review L-6)
            Assert.Equal(20, run.Whole);
            Assert.Equal(0, ex.Points);
            Assert.Equal(1, run.Stats.TrapsExpired);
            Assert.Equal(0, run.Stats.Refunded);
        }

        [Fact]
        public void A_cancelled_trap_refunds_everything()
        {
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            byte id;
            Assert.True(run.Play(DirectorCard.Lucas, DirectorTrigger.Bathroom, null, Open(), now, ev, out id).Accepted);
            Assert.Equal(14, run.Whole);
            Assert.False(run.Cancel((byte)(id + 1), now, ev));
            Assert.True(run.Cancel(id, now + 1, ev));
            Assert.Equal(20, run.Whole);
            Assert.Equal(1, run.Stats.TrapsCancelled);
            Assert.Contains("6 points back", DirectorLines.Line(ev.Find(e => e.Phase == DirectorPhase.Cancelled)));
        }

        [Fact]
        public void At_most_two_traps_and_one_of_them_lethal()
        {
            double now;
            DirectorRun run = Rich(out now);
            Assert.True(Play(run, DirectorCard.Lucas, DirectorTrigger.Outside, Open(), now).Accepted);
            Assert.Equal(DirectorReason.LethalTrapArmed, Play(run, DirectorCard.Cult, DirectorTrigger.Bathroom, Open(), now).Reason);
            Assert.Equal(DirectorReason.AlreadyArmed, Play(run, DirectorCard.Lucas, DirectorTrigger.Bathroom, Open(), now).Reason);
            Assert.True(Play(run, DirectorCard.Blackout, DirectorTrigger.Outside, Open(), now).Accepted);
            Assert.Equal(DirectorReason.TrapsFull, Play(run, DirectorCard.Virus, DirectorTrigger.AtPc, Open(), now).Reason);
            Assert.True(Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now).Accepted); // "now" is not a trap
        }

        [Fact]
        public void Traps_can_be_armed_in_the_grace_and_wait_through_it()
        {
            var run = new DirectorRun(new DirectorSettings { StartPoints = 20, Cap = 20, Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            run.Tick(0, Open(), r.Run, ev);
            CardStatus before = run.Status(DirectorCard.Cult, Open(), 10);
            Assert.Equal(DirectorReason.OpeningGrace, before.Reason);
            Assert.True(before.CanArm);
            Assert.True(Play(run, DirectorCard.Cult, DirectorTrigger.AtPc, Open(), 10, ev).Accepted);
            Assert.Equal(DirectorReason.AlreadyArmed, run.Status(DirectorCard.Cult, Open(), 10).Reason);
            Assert.False(run.Status(DirectorCard.Cult, Open(), 10).CanArm);
            run.Tick(60, Open(), r.Run, ev);
            Assert.Empty(r.Ran);
            run.Tick(119, Open(), r.Run, ev);
            Assert.Empty(r.Ran);
            run.Tick(120.5, Open(), r.Run, ev);
            Assert.Single(r.Ran);
        }

        [Fact]
        public void The_breather_trap_waits_for_the_next_real_roll_and_never_expires()
        {
            double now;
            DirectorRun run = Rich(out now);
            var ev = new List<DirectorEvent>();
            Assert.Equal(DirectorReason.BadTrigger, Play(run, DirectorCard.Breather, DirectorTrigger.Now, Open(), now).Reason);
            DirectorWorld noBox = Open();
            noBox.FirstDelivery = false;
            Assert.Equal(DirectorReason.NoFirstDelivery, Play(run, DirectorCard.Breather, DirectorTrigger.DeadDrop, noBox, now).Reason);
            Assert.True(Play(run, DirectorCard.Breather, DirectorTrigger.DeadDrop, Open(), now, ev).Accepted);
            run.Tick(now + 1000, Open(), new Runner().Run, ev);
            Assert.True(run.HasTrap(DirectorCard.Breather));
            Assert.Equal(-1, run.Traps[0].Left(now + 1000, 240));
            DirectorWorld busy = Open();
            busy.MutexIdle = false;
            Assert.False(run.BreatherMayWin(busy, now + 1000)); // a threat runs: this roll is not his
            Assert.True(run.BreatherMayWin(Open(), now + 1000));
            run.BreatherRolled(now + 1001, ev);
            Assert.False(run.HasTrap(DirectorCard.Breather));
            Assert.Equal(1, run.Stats.TrapsFired);
            Assert.Contains(ev, e => e.Phase == DirectorPhase.Cue && e.Card == DirectorCard.Breather); // his cue at the roll
        }

        // ---------------------------------------------------------------- the trace

        [Fact]
        public void The_trace_card_is_playable_only_when_the_game_could_run_a_trace_now()
        {
            // owner answer 7 Nov 2026: the game's own rules (threats begun, online on a network, no raid or threat on the mutex)
            Assert.True(DirectorRun.GameCouldTrace(Open()).Accepted);
            double now;
            DirectorRun run = Rich(out now);
            var cases = new List<KeyValuePair<DirectorReason, DirectorWorld>>();
            DirectorWorld w = Open();
            w.ThreatsBegun = false;
            cases.Add(new KeyValuePair<DirectorReason, DirectorWorld>(DirectorReason.ThreatsNotBegun, w));
            w = Open();
            w.MutexIdle = false; // a raid (or any threat) holds the game's enemy mutex
            cases.Add(new KeyValuePair<DirectorReason, DirectorWorld>(DirectorReason.ThreatRunning, w));
            w = Open();
            w.Online = false;
            cases.Add(new KeyValuePair<DirectorReason, DirectorWorld>(DirectorReason.Offline, w));
            w = Open();
            w.TraceRunning = false;
            cases.Add(new KeyValuePair<DirectorReason, DirectorWorld>(DirectorReason.NoTrace, w));
            foreach (KeyValuePair<DirectorReason, DirectorWorld> c in cases)
            {
                Assert.Equal(c.Key, DirectorRun.GameCouldTrace(c.Value).Reason);
                Assert.Equal(c.Key, Play(run, DirectorCard.Trace, DirectorTrigger.Now, c.Value, now).Reason);
                Assert.NotEqual(DirectorReason.Ok, run.Status(DirectorCard.Trace, c.Value, now).Reason);
            }
            Assert.Equal(20, run.Whole); // refusals cost nothing
            // the line says why: no trace running is not the same as a short one
            DirectorWorld none = Open();
            none.TraceRunning = false;
            Assert.Contains("none is running", DirectorText.Status(DirectorReason.NoTrace, DirectorRun.GameCouldTrace(none).Detail));
            // a running trace is only shortened: above 1:00 it plays, at or under it does not
            DirectorWorld longer = Open();
            longer.TraceLeft = 61;
            Assert.True(run.Validate(DirectorCard.Trace, DirectorTrigger.Now, null, longer, now).Accepted);
            longer.TraceLeft = 60;
            DirectorVerdict atSixty = run.Validate(DirectorCard.Trace, DirectorTrigger.Now, null, longer, now);
            Assert.Equal(DirectorReason.NoTrace, atSixty.Reason);
            Assert.Contains("left", atSixty.Detail);
            Assert.True(Play(run, DirectorCard.Trace, DirectorTrigger.Now, Open(), now).Accepted);
        }

        [Fact]
        public void The_trace_card_releases_the_trace_until_its_window_starts_again()
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Trace, DirectorTrigger.Now, Open(), now, ev).Accepted);
            run.Tick(now + 0.1, Open(), r.Run, ev);
            Assert.True(run.TraceReleased);
            DirectorWorld w = Open();
            w.TraceLeft = 30;
            run.Tick(now + 30, w, r.Run, ev);
            Assert.True(run.TraceReleased);
            Assert.Equal(DirectorReason.ThreatRunning, Play(run, DirectorCard.Cult, DirectorTrigger.Now, w, now + 31).Reason);
            w.TraceLeft = 500; // the roll went the hacker's way: a new window
            run.Tick(now + 61, w, r.Run, ev);
            Assert.False(run.TraceReleased);
            Assert.Equal(1, run.Stats.LethalSurvived);
            Assert.Contains(ev, e => e.Phase == DirectorPhase.Survived && e.Card == DirectorCard.Trace);
        }

        [Fact]
        public void Going_offline_ends_the_released_trace_as_survived_and_starts_the_lethal_respite()
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Assert.True(Play(run, DirectorCard.Trace, DirectorTrigger.Now, Open(), now, ev).Accepted);
            run.Tick(now + 0.1, Open(), r.Run, ev); // the card fires (the game's window is still long here)
            Assert.True(run.TraceReleased);
            DirectorWorld w = Open();
            w.TraceLeft = 40;
            run.Tick(now + 20, w, r.Run, ev);
            Assert.True(run.TraceReleased);
            DirectorWorld offline = Open();
            offline.Online = false;
            offline.TraceRunning = false; // the game's userWentOffline stops the trace
            offline.TraceLeft = 0;
            run.Tick(now + 25, offline, r.Run, ev);
            Assert.False(run.TraceReleased);
            Assert.Equal(1, run.Stats.LethalSurvived);
            Assert.Single(ev.FindAll(e => e.Phase == DirectorPhase.Survived && e.Card == DirectorCard.Trace));
            Assert.Equal(new DirectorSettings().RespiteLethal, run.LethalRespiteLeft(now + 25), 3);
            Assert.Equal(DirectorReason.Respite, Play(run, DirectorCard.Cult, DirectorTrigger.Now, offline, now + 26).Reason);
            // back online on the hot network with less than the trace's 65 s: the release stays over, nothing counts twice
            w.TraceLeft = 35;
            run.Tick(now + 30, w, r.Run, ev);
            Assert.False(run.TraceReleased);
            Assert.Equal(1, run.Stats.LethalSurvived);
            Assert.Equal(DirectorReason.Ok, Play(run, DirectorCard.Cult, DirectorTrigger.Now, w, now + 25 + new DirectorSettings().RespiteLethal + 1).Reason);
        }

        // ---------------------------------------------------------------- stats, result, summary

        [Fact]
        public void A_survived_lethal_threat_counts_with_the_closest_call()
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Play(run, DirectorCard.Cult, DirectorTrigger.Now, Open(), now, ev);
            run.Tick(now + 0.1, Open(), r.Run, ev);
            DirectorWorld busy = Open();
            busy.MutexIdle = false;
            run.Tick(now + 1, busy, r.Run, ev);
            run.Tick(now + 41.1, Open(), r.Run, ev);
            Assert.Equal(1, run.Stats.LethalSent);
            Assert.Equal(1, run.Stats.LethalSurvived);
            Assert.Equal(41.0, run.Stats.ClosestCall, 3);
            Assert.Equal(40.1, run.Stats.ThreatSeconds, 3);
        }

        [Theory]
        [InlineData(DirectorRun.EndKind.Ending, true, DirectorResult.HackerWon)]
        [InlineData(DirectorRun.EndKind.Death, true, DirectorResult.DirectorWon)]
        [InlineData(DirectorRun.EndKind.TimesUp, true, DirectorResult.DirectorWon)]
        [InlineData(DirectorRun.EndKind.Left, true, DirectorResult.NoWinner)]
        [InlineData(DirectorRun.EndKind.Death, false, DirectorResult.NoWinner)]
        public void The_result_per_option(DirectorRun.EndKind how, bool winner, DirectorResult expect)
        {
            Assert.Equal(expect, DirectorRun.ResultOf(how, winner));
        }

        [Theory]
        [InlineData(DirectorSource.DirectorOnly, true, false, false, false, true)]   // connected (in the lobby, loading)
        [InlineData(DirectorSource.DirectorOnly, false, true, false, false, true)]   // dropped, inside the resume window
        [InlineData(DirectorSource.DirectorOnly, false, false, false, false, false)] // the run starts without a director
        [InlineData(DirectorSource.DirectorOnly, true, true, true, false, false)]    // he left for good (back as a new guest)
        [InlineData(DirectorSource.DirectorOnly, true, true, false, true, false)]    // the run is over
        [InlineData(DirectorSource.GameAndDirector, true, true, false, false, false)] // the game's threats run with his
        public void The_games_threats_are_held_only_while_a_director_is_there(DirectorSource src, bool connected, bool had, bool gone, bool ended, bool expect)
        {
            Assert.Equal(expect, DirectorRun.HoldsGameThreats(src, connected, had, gone, ended));
        }

        [Fact]
        public void A_night_nobody_directed_has_no_winner()
        {
            var run = new DirectorRun(new DirectorSettings());
            var ev = new List<DirectorEvent>();
            DirectorWorld alone = Open();
            alone.DirectorHere = false;
            run.Tick(0, alone, new Runner().Run, ev);
            run.Tick(600, alone, new Runner().Run, ev);
            Assert.False(run.DirectorSeen);
            Assert.Equal(DirectorResult.NoWinner, run.End(DirectorRun.EndKind.TimesUp, "TIMES UP!", "6:00 AM", 601, ev).Result);
        }

        [Fact]
        public void A_death_by_the_directors_trap_is_named_in_the_summary()
        {
            double now;
            DirectorRun run = Rich(out now, new DirectorSettings { Cue = HackerCue.None });
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            Play(run, DirectorCard.Lucas, DirectorTrigger.Outside, Open(), now, ev);
            DirectorWorld outside = Open();
            outside.Place = GuardPlace.Hallway8;
            outside.AtPc = false;
            run.Tick(now + 1, outside, r.Run, ev);
            run.Tick(now + 2.1, outside, r.Run, ev);
            Assert.Single(r.Ran);
            outside.MutexIdle = false;
            run.Tick(now + 30, outside, r.Run, ev);
            run.Stats.KeysFound = 3;
            run.Stats.Coins = 125.5f;
            DirectorSummary s = run.End(DirectorRun.EndKind.Death, "ASSASSINATED", "2:14 AM", now + 40, ev);
            Assert.Equal(DirectorResult.DirectorWon, s.Result);
            Assert.Equal("The hacker died (ASSASSINATED) at 2:14 AM after the director's Lucas trap 'outside the apartment'", s.Cause);
            Assert.Equal(3, s.KeysFound);
            Assert.Equal(1, s.TrapsArmed);
            Assert.Equal(1, s.TrapsFired);
            Assert.Equal(6, s.Spent);
            Assert.Equal(1, s.LethalSent);
            Assert.Equal(0, s.LethalSurvived);
            Assert.Equal(-1f, s.ClosestCall);
            Assert.Contains(ev, e => e.Phase == DirectorPhase.Died);
            Assert.Contains(s.Timeline, l => l.Contains("THE DIRECTOR WINS"));
            Assert.Equal(new KeyValuePair<DirectorCard, int>(DirectorCard.Lucas, 1), s.Played[0]);
            string lines = s.Lines(true);
            Assert.Contains("TIMELINE", lines);
            Assert.Contains("Lucas 1", lines);
            Assert.True(run.Ended);
            Assert.Equal(DirectorReason.NotLive, Play(run, DirectorCard.Knock, DirectorTrigger.Now, Open(), now + 41).Reason);
        }

        [Fact]
        public void The_timeline_keeps_the_last_12_events()
        {
            double now;
            DirectorRun run = Rich(out now);
            var r = new Runner();
            var ev = new List<DirectorEvent>();
            for (int i = 0; i < 20; i++)
            {
                Play(run, DirectorCard.Message, DirectorTrigger.Now, Open(), now + i * 31, ev);
                run.Tick(now + i * 31 + 0.1, Open(), r.Run, ev);
            }
            DirectorSummary s = run.End(DirectorRun.EndKind.Ending, null, "6:00 AM", now + 1000, ev);
            Assert.Equal(DirectorSummary.MaxTimeline, s.Timeline.Count);
            Assert.Equal(DirectorResult.HackerWon, s.Result);
            Assert.Contains("THE HACKER WINS", s.Timeline[s.Timeline.Count - 1]);
            Assert.Equal(20, s.CardsPlayed);
        }

        // ---------------------------------------------------------------- the guest's board

        [Fact]
        public void The_board_shows_the_hosts_status_and_confirms_lethal_cards()
        {
            var b = new DirectorBoard();
            var st = new DirectorStateMsg { Points = 7.5f };
            st.Cards.Add(new CardStatus { Card = DirectorCard.Lucas, Reason = DirectorReason.Ok, UsesLeft = 255 });
            st.Cards.Add(new CardStatus { Card = DirectorCard.Cult, Reason = DirectorReason.Respite, Detail = "0:42", UsesLeft = 255, CanArm = true });
            st.Cards.Add(new CardStatus { Card = DirectorCard.Knock, Reason = DirectorReason.Ok, UsesLeft = 255 });
            b.OnState(st, 100);
            Assert.Equal("READY", b.StatusText(DirectorCard.Lucas));
            Assert.Equal("respite 0:42 · trap", b.StatusText(DirectorCard.Cult));
            Assert.Equal("respite 0:42 (a trap can be armed)", b.LongStatus(DirectorCard.Cult));
            Assert.Equal("not live", b.StatusText(DirectorCard.Virus));
            b.Select(DirectorCard.Lucas);
            Assert.Equal(SendStep.Confirm, b.Press(100));
            Assert.Equal("CONFIRM - SEND LUCAS", b.SendText(100.5));
            Assert.Equal(SendStep.Send, b.Press(102));
            Assert.Equal(SendStep.Confirm, b.Press(110)); // a new send asks again
            Assert.Equal(SendStep.Confirm, b.Press(113.5)); // too late: asks again
            b.Select(DirectorCard.Knock);
            Assert.Equal(SendStep.Send, b.Press(120)); // scares need no confirm
            b.Select(DirectorCard.Cult);
            Assert.False(b.CanSend);
            b.SetAim(DirectorTrigger.Bathroom);
            Assert.True(b.CanSend);
            Assert.StartsWith("ARM TRAP", b.SendText(121));
            b.SetAim(DirectorTrigger.Outside); // not a cult trigger: unchanged
            Assert.Equal(DirectorTrigger.Bathroom, b.Aim);
            b.Select(DirectorCard.Knock);
            Assert.Equal(DirectorTrigger.Now, b.Aim);
            Assert.True(b.SelectKey(9));
            Assert.Equal(DirectorCard.Lucas, b.Selected);
            Assert.False(b.SelectKey(10));
        }

        [Fact]
        public void Every_deck_status_fits_one_short_line()
        {
            foreach (DirectorReason r in Enum.GetValues(typeof(DirectorReason)))
            {
                string s = DirectorText.Short(r, r == DirectorReason.NoBudget ? "12 points (10.4)" : "12:59");
                Assert.True(s.Length + " · trap".Length <= 26, r + ": '" + s + "'");
                Assert.NotEqual(r.ToString(), DirectorText.Status(r, null));
            }
            Assert.Equal("needs 8 (3.4)", DirectorText.Short(DirectorReason.NoBudget, "8 points (3.4)"));
        }

        [Fact]
        public void The_board_counts_the_budget_on_for_a_second_and_shows_the_respite()
        {
            var b = new DirectorBoard();
            b.OnState(new DirectorStateMsg { Points = 4.5f }, 10);
            Assert.Equal(4.5, b.PointsNow(10), 3);
            Assert.Equal(4.5 + 1.0 / 30, b.PointsNow(20), 3);
            Assert.Equal("+1 in 0:15", b.NextText(10));
            Assert.Equal("4 / 10", b.PointsText(10));
            Assert.Equal("READY", b.RespiteText(false));
            Assert.Equal("HELD", b.RespiteText(true));
            b.OnState(new DirectorStateMsg { Points = 10f, LethalRespiteLeft = 41.2f, RegenHeld = true }, 11);
            Assert.Equal("FULL", b.NextText(11));
            Assert.Equal("RESPITE 0:42", b.RespiteText(false));
            b.OnState(new DirectorStateMsg { Points = 2f, GraceLeft = 70f, RegenHeld = true }, 12);
            Assert.Equal("HELD", b.NextText(12));
            Assert.Equal("GRACE 1:10", b.RespiteText(false));
            Assert.Equal("Lucas · outside the apartment · 3:12", DirectorBoard.TrapText(new TrapInfo { Card = DirectorCard.Lucas, Trigger = DirectorTrigger.Outside, Left = 191.2f }));
        }

        [Fact]
        public void The_tracker_matches_answers_and_gives_up_after_10_s()
        {
            var t = new DirectorTracker();
            DirectorPlayMsg a = t.Play(DirectorCard.Knock, DirectorTrigger.Now, "x", 0);
            Assert.Equal("", a.Text);
            DirectorPlayMsg m = t.Play(DirectorCard.Message, DirectorTrigger.Now, "hi", 0);
            Assert.Equal("hi", m.Text);
            Assert.Same(a, t.Match(new DirectorResultMsg { Id = a.Id }));
            Assert.Null(t.Match(new DirectorResultMsg { Id = a.Id }));
            Assert.Single(t.Expire(10.5));
            Assert.False(t.Waiting);
        }

        // ---------------------------------------------------------------- settings, protocol, lobby

        [Fact]
        public void Settings_round_trip_and_clamp()
        {
            var s = new DirectorSettings { Budget = DirectorBudget.Fast, Source = DirectorSource.GameAndDirector, Lucas = LucasFrom.Anytime, Cue = HackerCue.Named, Winner = false, StartPoints = 5, RegenSeconds = 12f, Cap = 15, TrapExpiry = 100f };
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            ms.Position = 0;
            DirectorSettings back = DirectorSettings.Read(new BinaryReader(ms));
            Assert.True(s.SameAs(back));
            var bad = new DirectorSettings { Budget = (DirectorBudget)9, StartPoints = 99, RegenSeconds = 1f, Cap = 50, TrapExpiry = 1f, RespiteLethal = float.NaN }.Clamped();
            Assert.Equal(DirectorBudget.Normal, bad.Budget);
            Assert.Equal(20, bad.StartPoints);
            Assert.Equal(5f, bad.RegenSeconds);
            Assert.Equal(20, bad.Cap);
            Assert.Equal(30f, bad.TrapExpiry);
            Assert.Equal(0f, bad.RespiteLethal);
            DirectorBudget b;
            Assert.True(DirectorSettings.TryParseBudget("Fast", out b));
            Assert.Equal(DirectorBudget.Fast, b);
            Assert.False(DirectorSettings.TryParseBudget("turbo", out b));
            Assert.Contains("Normal budget: 3 to start, +1 per 30 s, at most 10", new DirectorSettings().Describe());
        }

        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        [Fact]
        public void Welcome_carries_the_director_settings_after_the_cheat_switch()
        {
            WelcomeMsg back = RoundTrip(new WelcomeMsg { HostName = "h", Mode = ModeId.Director, Cheats = true, Director = new DirectorSettings { Budget = DirectorBudget.Slow } });
            Assert.True(back.Cheats);
            Assert.Equal(DirectorBudget.Slow, back.Director.Budget);
            // a 1.8 host's Welcome ends after the cheat switch: still reads, no director settings
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((byte)MsgType.Welcome);
            new WelcomeMsg { HostName = "old", Cheats = true }.Write(w);
            byte[] all = ms.ToArray();
            var settingsLen = new MemoryStream();
            new DirectorSettings().Write(new BinaryWriter(settingsLen));
            new Versus.VersusSettings().Write(new BinaryWriter(settingsLen)); // the 1.12 tail after it
            byte[] old = new byte[all.Length - settingsLen.ToArray().Length];
            Array.Copy(all, old, old.Length);
            MsgType t;
            var o = (WelcomeMsg)Codec.Decode(old, out t);
            Assert.True(o.Cheats);
            Assert.Null(o.Director);
        }

        [Fact]
        public void Mode_B_needs_a_guest_with_protocol_1_11_and_E_and_A_are_unchanged()
        {
            Assert.True(ProtocolInfo.ProtoMinor >= 11); // 1.12 added mode D; mode B still needs 1.11
            Assert.Equal(11, ProtocolInfo.RequiredGuestMinor(ModeId.Director, false));
            Assert.Equal(8, ProtocolInfo.RequiredGuestMinor(ModeId.Guard, false));
            Assert.Equal(4, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, false));
            Assert.Equal(5, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, true));
            Assert.Equal("Director", ProtocolInfo.ModeName(ModeId.Director));
            var host = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Director };
            HandshakeDecision d = Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Director, ProtoMinor = 10 }, host);
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject);
            Assert.Contains("1.11", d.Detail);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Director, ProtoMinor = 11 }, host).Accepted);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 8 },
                new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Guard }).Accepted);
        }

        [Fact]
        public void The_lobby_announces_mode_B_and_its_budget()
        {
            var data = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.13.0", "b", ModeId.Director, "Host", null, false, new DirectorSettings { Budget = DirectorBudget.Fast }))
                data[kv.Key] = kv.Value;
            Func<string, string> get = k => data.ContainsKey(k) ? data[k] : "";
            Assert.Equal("fast", get(LobbyMetadata.KeyDirector));
            ModeId m;
            Assert.True(LobbyMetadata.TryReadMode(get, out m));
            Assert.Equal(ModeId.Director, m);
            LobbyCheck c = LobbyMetadata.Check(get, "0.13.0", "b", ModeId.Director);
            Assert.True(c.Ok, c.Error);
            Assert.Equal("fast", c.DirectorBudget);
            LobbyCheck old = LobbyMetadata.Check(get, "0.12.1", "b", ModeId.Director, 8);
            Assert.False(old.Ok);
            Assert.Contains("1.11", old.Error);
            // other modes carry no budget
            data.Clear();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.13.0", "b", ModeId.Operator, "Host", null, false, new DirectorSettings()))
                data[kv.Key] = kv.Value;
            Assert.Equal("", get(LobbyMetadata.KeyDirector));
        }

        [Fact]
        public void Every_director_message_round_trips()
        {
            var st = new DirectorStateMsg { Points = 4.25f, RegenHeld = true, RunTime = 99f, GraceLeft = 1f, LethalRespiteLeft = 2f, AnyRespiteLeft = 3f, Holding = true, Spent = 7, Refunded = 2 };
            st.Settings.Budget = DirectorBudget.Fast;
            st.Cards.Add(new CardStatus { Card = DirectorCard.Cult, Reason = DirectorReason.NoCultSpawn, Detail = "KITCHEN", CooldownLeft = 5f, UsesLeft = 255, CanArm = true });
            st.Traps.Add(new TrapInfo { Id = 3, Card = DirectorCard.Lucas, Trigger = DirectorTrigger.Outside, Left = 100f, Firing = true });
            DirectorStateMsg sb = RoundTrip(st);
            Assert.Equal(4.25f, sb.Points);
            Assert.True(sb.Holding);
            Assert.Equal(DirectorBudget.Fast, sb.Settings.Budget);
            Assert.Equal("KITCHEN", sb.Cards[0].Detail);
            Assert.True(sb.Cards[0].CanArm);
            Assert.Equal(DirectorTrigger.Outside, sb.Traps[0].Trigger);
            Assert.True(sb.Traps[0].Firing);

            DirectorResultMsg rb = RoundTrip(new DirectorResultMsg { Id = 9, Card = DirectorCard.Knock, Outcome = PlayOutcome.Refused, Reason = DirectorReason.Cooldown, Detail = "0:12", Paid = 0, Refunded = 1 });
            Assert.Equal(PlayOutcome.Refused, rb.Outcome);
            Assert.Equal("0:12", rb.Detail);

            DirectorEventMsg eb = RoundTrip(new DirectorEventMsg { Event = new DirectorEvent { Card = DirectorCard.Lucas, Phase = DirectorPhase.Armed, Trigger = DirectorTrigger.Outside, Points = 6, RunTime = 845, Clock = "10:41 PM" } });
            Assert.Equal("10:41 PM run 14:05 Director: Lucas armed (outside the apartment), 6 points", DirectorLines.Full(eb.Event));

            var sum = new DirectorSummary { Result = DirectorResult.HackerWon, Cause = "c", KeysFound = 8, Spent = 30, ClosestCall = 12f };
            sum.Played.Add(new KeyValuePair<DirectorCard, int>(DirectorCard.Knock, 3));
            sum.Timeline.Add("run 1:00  Knock fired");
            DirectorSummaryMsg mb = RoundTrip(new DirectorSummaryMsg { Summary = sum });
            Assert.Equal(DirectorResult.HackerWon, mb.Summary.Result);
            Assert.Equal(3, mb.Summary.Played[0].Value);
            Assert.Equal("run 1:00  Knock fired", mb.Summary.Timeline[0]);

            DirectorPlayMsg pb = RoundTrip(new DirectorPlayMsg { Id = 4, Card = DirectorCard.Message, Trigger = DirectorTrigger.Now, Text = new string('a', 500) });
            Assert.Equal(DirectorDeck.MaxMessage + 1, pb.Text.Length); // capped on read, still refused by the rules
            Assert.Equal(5, RoundTrip(new DirectorCancelMsg { Id = 2, TrapId = 5 }).TrapId);
        }

        [Fact]
        public void Bad_director_wire_values_are_refused()
        {
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.DirectorPlay, w => { w.Write((ushort)1); w.Write((byte)99); w.Write((byte)0); w.Write(""); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.DirectorPlay, w => { w.Write((ushort)1); w.Write((byte)1); w.Write((byte)77); w.Write(""); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.DirectorResult, w => { w.Write((ushort)1); w.Write((byte)1); w.Write((byte)9); w.Write((byte)0); w.Write(""); w.Write(0); w.Write(0); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.DirectorEvent, w => { w.Write((byte)1); w.Write((byte)200); w.Write((byte)0); w.Write(0); w.Write(""); w.Write(0f); w.Write(""); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.DirectorState, w => w.Write((byte)0)));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.DirectorSummary, w => { w.Write((byte)1); w.Write((byte)7); }));
        }

        static IMessage Decode(MsgType t, Action<BinaryWriter> body)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((byte)t);
            body(w);
            MsgType got;
            return Codec.Decode(ms.ToArray(), out got);
        }

        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Director, Director = new DirectorSettings { Budget = DirectorBudget.Fast } };
        }

        static void Exchange(HostSession host, GuestSession guest, ManualClock clock)
        {
            var hostGot = new List<IMessage>();
            var guestGot = new List<IMessage>();
            host.MessageReceived += hostGot.Add;
            guest.MessageReceived += guestGot.Add;
            for (int i = 0; i < 8 && guest.State != GuestState.Connected; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.Equal(ModeId.Director, guest.Welcome.Mode);
            Assert.Equal(DirectorBudget.Fast, guest.Welcome.Director.Budget);
            Assert.True(host.Send(new DirectorStateMsg { Points = 3f }));
            Assert.True(host.Send(new DirectorResultMsg { Id = 1, Card = DirectorCard.Knock, Outcome = PlayOutcome.Sent, Paid = 1 }));
            Assert.True(host.Send(new DirectorEventMsg { Event = new DirectorEvent { Card = DirectorCard.Knock, Phase = DirectorPhase.Fired } }));
            Assert.True(host.Send(new DirectorSummaryMsg { Summary = new DirectorSummary { Result = DirectorResult.DirectorWon } }));
            Assert.True(guest.Send(new DirectorPlayMsg { Id = 1, Card = DirectorCard.Knock }));
            Assert.True(guest.Send(new DirectorCancelMsg { Id = 2, TrapId = 1 }));
            for (int i = 0; i < 4; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            Assert.Equal(4, guestGot.Count);
            Assert.Equal(3f, Assert.IsType<DirectorStateMsg>(guestGot[0]).Points);
            Assert.Equal(DirectorResult.DirectorWon, Assert.IsType<DirectorSummaryMsg>(guestGot[3]).Summary.Result);
            Assert.Equal(2, hostGot.Count);
            Assert.Equal(DirectorCard.Knock, Assert.IsType<DirectorPlayMsg>(hostGot[0]).Card);
            Assert.Equal(1, Assert.IsType<DirectorCancelMsg>(hostGot[1]).TrapId);
        }

        [Fact]
        public void Over_the_tcp_session_stack()
        {
            var net = new MemoryNetwork();
            var clock = new ManualClock { Now = 10 };
            var host = new HostSession(new MemoryTransport(net), Cfg("Host"), clock.Get);
            var guest = new GuestSession(new MemoryTransport(net), Cfg("Director"), clock.Get);
            host.Start(26950);
            guest.Connect("127.0.0.1", 26950);
            Exchange(host, guest, clock);
        }

        [Fact]
        public void Over_steam_p2p()
        {
            var hub = new FakeP2PHub();
            var clock = new ManualClock { Now = 10 };
            var hostT = new P2PTransport(hub.Node(HostId), clock.Get);
            hostT.Allowlist.Allow(GuestId);
            var host = new HostSession(hostT, Cfg("Host"), clock.Get);
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), Cfg("Director"), clock.Get);
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            Exchange(host, guest, clock);
        }
    }

    static class DirectorWorldTestExtensions
    {
        public static DirectorWorld WithSpawn(this DirectorWorld w)
        {
            w.CultSpawnHere = true;
            w.MutexIdle = true;
            return w;
        }
    }
}
