using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using WTTG2MP.Core.Versus;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Mode D "Hacker vs Hacker" Core (plan M8 + M9 step 1; owner answers of 10 Nov 2026).</summary>
    public class VersusTests
    {
        const VersusSide H = VersusSide.Host, G = VersusSide.Guest;

        static VersusEnd End(VersusEndKind kind, double t, int keys = 0, string reason = "", string clock = "")
        {
            return new VersusEnd { Kind = kind, RaceTime = t, Keys = keys, Reason = reason, Clock = clock };
        }

        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        // ------------------------------------------------------------------ settings and prices

        [Fact]
        public void The_defaults_follow_the_owner_answers()
        {
            var s = new VersusSettings();
            Assert.True(s.SameWeb);                                  // Q1 a
            Assert.Equal(VersusDeath.DeathLoses, s.Death);           // Q2: default switch position
            Assert.Equal(60f, s.KnockoutSeconds);
            Assert.Equal(30, s.CoinLossPercent);
            Assert.True(s.ForgetKey);
            Assert.Equal(70, s.GameThreatPercent);                   // Q4
            Assert.True(s.Cue);                                      // Q5
            Assert.Equal(1f, s.CueLeadMin);
            Assert.Equal(4f, s.CueLeadMax);
            Assert.Equal(25, s.NoCuePercent);
            Assert.Equal(60, s.Prices.Of(DirectorCard.Lucas));       // Q3 b: 10 coins per mode B point
            Assert.Equal(0, s.Prices.Of(DirectorCard.Message));
            Assert.Equal(100f / 70f, s.GameThreatWaitFactor, 4);
            Assert.True(float.IsPositiveInfinity(new VersusSettings { GameThreatPercent = 0 }.GameThreatWaitFactor));
            Assert.Equal(1f, new VersusSettings { GameThreatPercent = 100 }.GameThreatWaitFactor);
        }

        [Fact]
        public void Settings_round_trip_and_clamp()
        {
            var s = new VersusSettings
            {
                SameWeb = false, Death = VersusDeath.KnockedOut, KnockoutSeconds = 45f, CoinLossPercent = 40, NotesLossPercent = 20,
                ForgetKey = false, GameThreatPercent = 55, Cue = false, CueLeadMin = 2f, CueLeadMax = 3f, NoCuePercent = 10,
                Lucas = LucasFrom.ThreatsBegun, RespiteLethal = 100f, RespiteAny = 30f, OpeningGrace = 60f, TrapExpiry = 200f,
                SeedTimeout = 30f, CountdownSeconds = 5,
            };
            s.Prices.Set(DirectorCard.Lucas, 75);
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            VersusSettings back = VersusSettings.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
            Assert.True(s.SameAs(back));
            Assert.Equal(75, back.Prices.Of(DirectorCard.Lucas));

            VersusSettings c = new VersusSettings
            {
                KnockoutSeconds = 1f, CoinLossPercent = 300, GameThreatPercent = -5, CueLeadMin = 8f, CueLeadMax = 2f,
                NoCuePercent = 101, TrapExpiry = 1f, SeedTimeout = float.NaN, CountdownSeconds = 99, Death = (VersusDeath)9,
            }.Clamped();
            Assert.Equal(10f, c.KnockoutSeconds);
            Assert.Equal(100, c.CoinLossPercent);
            Assert.Equal(0, c.GameThreatPercent);
            Assert.Equal(8f, c.CueLeadMin);
            Assert.Equal(8f, c.CueLeadMax); // never below the minimum
            Assert.Equal(100, c.NoCuePercent);
            Assert.Equal(30f, c.TrapExpiry);
            Assert.Equal(5f, c.SeedTimeout);
            Assert.Equal(10, c.CountdownSeconds);
            Assert.Equal(VersusDeath.DeathLoses, c.Death);

            // a bad death rule on the wire is an error, not a silent default
            byte[] bytes = ms.ToArray();
            bytes[2] = 7;
            Assert.Throws<IOException>(() => VersusSettings.Read(new BinaryReader(new MemoryStream(bytes))));
        }

        [Fact]
        public void The_engine_settings_are_mode_B_rules_with_the_game_threats_on_and_no_text_cue()
        {
            DirectorSettings d = new VersusSettings { RespiteLethal = 80f, OpeningGrace = 30f, Lucas = LucasFrom.Anytime }.ToDirector();
            Assert.Equal(DirectorSource.GameAndDirector, d.Source);
            Assert.Equal(HackerCue.None, d.Cue);
            Assert.False(d.Winner);
            Assert.Equal(80f, d.RespiteLethal);
            Assert.Equal(30f, d.OpeningGrace);
            Assert.Equal(LucasFrom.Anytime, d.Lucas);
        }

        [Fact]
        public void The_lobby_value_and_the_description_name_the_death_rule()
        {
            Assert.Equal("loses", new VersusSettings().LobbyValue);
            Assert.Equal("knockout", new VersusSettings { Death = VersusDeath.KnockedOut }.LobbyValue);
            VersusDeath d;
            Assert.True(VersusSettings.TryParseDeath("Knocked out", out d));
            Assert.Equal(VersusDeath.KnockedOut, d);
            Assert.True(VersusSettings.TryParseDeath("death-loses", out d));
            Assert.Equal(VersusDeath.DeathLoses, d);
            Assert.False(VersusSettings.TryParseDeath("sudden", out d));
            Assert.Contains("Death: Death loses", new VersusSettings().Describe());
            string ko = new VersusSettings { Death = VersusDeath.KnockedOut }.Describe();
            Assert.Contains("Knocked out (60 s, -30% coins, -50% notes, one key forgotten)", ko);
            Assert.Contains("game threats at 70%", ko);
            Assert.Contains("cue 1-4 s, 25% none", ko);
        }

        [Fact]
        public void Prices_parse_onto_the_defaults_and_round_trip()
        {
            var errors = new List<string>();
            VersusPrices p = VersusPrices.Parse("lucas=25, Knock = 3; virus=x; ghost=4; cult=-9; dollmaker=99999", errors);
            Assert.Equal(25, p.Of(DirectorCard.Lucas));
            Assert.Equal(3, p.Of(DirectorCard.Knock));
            Assert.Equal(20, p.Of(DirectorCard.Virus));         // bad number: the default stays
            Assert.Equal(0, p.Of(DirectorCard.Cult));           // clamped at 0
            Assert.Equal(VersusPrices.MaxPrice, p.Of(DirectorCard.DollMaker));
            Assert.Equal(new[] { "virus=x", "ghost=4" }, errors);
            Assert.Equal(-1, p.Of(DirectorCard.None));
            Assert.True(VersusPrices.Parse(p.Format(), null).SameAs(p));
            Assert.StartsWith("knock=3,message=0,", p.Format());
            Assert.True(VersusPrices.Parse("", null).SameAs(new VersusPrices()));

            // the wire: a card this build does not know (a later deck) is skipped
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((byte)2);
            w.Write((byte)DirectorCard.Lucas);
            w.Write((ushort)44);
            w.Write((byte)200);
            w.Write((ushort)5);
            VersusPrices back = VersusPrices.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
            Assert.Equal(44, back.Of(DirectorCard.Lucas));
            Assert.Equal(10, back.Of(DirectorCard.Knock));
        }

        [Fact]
        public void A_playing_snapshot_is_no_end_and_round_trips()
        {
            var r = new VersusRace(VersusDeath.DeathLoses);
            Assert.False(r.Report(G, End(VersusEndKind.Playing, 40, 3, "", "11:00 PM"), 0));
            Assert.Null(r.EndOf(G));
            Assert.True(r.Report(G, End(VersusEndKind.Death, 50, 3, "KILLED"), 0)); // the snapshot did not use up the guest's end
            VersusEndMsg back = RoundTrip(new VersusEndMsg { End = End(VersusEndKind.Playing, 40, 3, "", "11:00 PM") });
            Assert.Equal(VersusEndKind.Playing, back.End.Kind);
            Assert.Equal(3, back.End.Keys);
        }

        // ------------------------------------------------------------------ the referee: "Death loses"

        [Fact]
        public void Death_loses_the_first_ending_wins_once_the_rival_is_past_the_window()
        {
            var r = new VersusRace(VersusDeath.DeathLoses);
            Assert.True(r.Report(H, End(VersusEndKind.Ending, 100, 8, "", "5:40 AM"), 0));
            r.Progress(G, 100.5);
            Assert.False(r.Update(0.1)); // the guest could still end within 1 s
            r.Progress(G, 101.1);
            Assert.True(r.Update(0.2));
            Assert.Equal(VersusOutcome.Win, r.Outcome);
            Assert.Equal(H, r.Winner);
            Assert.Equal(VersusDecision.Ending, r.Decision);
            Assert.Equal(VersusVerdict.YouWin, r.VerdictFor(H));
            Assert.Equal(VersusVerdict.YouLose, r.VerdictFor(G));
            Assert.Equal("Ann reached the ending at 5:40 AM in 1:40", r.Cause("Ann", "Bob"));
            // a later end changes nothing
            Assert.True(r.Report(G, End(VersusEndKind.Ending, 101.5), 0.3));
            Assert.False(r.Update(0.4));
            Assert.Equal(H, r.Winner);
        }

        [Fact]
        public void Death_loses_a_death_or_times_up_gives_the_rival_the_win_even_with_fewer_keys()
        {
            var r = new VersusRace(VersusDeath.DeathLoses);
            r.Report(G, End(VersusEndKind.Death, 50, 6, "ASSASSINATED", "2:14 AM"), 0);
            r.Progress(H, 52);
            Assert.True(r.Update(0));
            Assert.Equal(H, r.Winner);
            Assert.Equal(VersusDecision.Death, r.Decision);
            Assert.Equal("Bob died (ASSASSINATED) at 2:14 AM", r.Cause("Ann", "Bob"));

            var t = new VersusRace(VersusDeath.DeathLoses);
            t.Report(H, End(VersusEndKind.TimesUp, 3600, 7), 0);
            Assert.False(t.Update(1)); // the guest's race time is not known yet
            Assert.True(t.Update(VersusRace.DecideTimeout)); // waited long enough
            Assert.Equal(G, t.Winner);
            Assert.Equal("Ann ran out of time (TIMES UP)", t.Cause("Ann", "Bob"));
        }

        [Fact]
        public void Death_loses_two_ends_within_a_second_that_name_different_winners_are_a_draw()
        {
            var both = new VersusRace(VersusDeath.DeathLoses);
            both.Report(H, End(VersusEndKind.Death, 200), 0);
            both.Report(G, End(VersusEndKind.Death, 200.9), 0);
            Assert.True(both.Update(0));
            Assert.Equal(VersusOutcome.Draw, both.Outcome);
            Assert.Equal(VersusVerdict.Draw, both.VerdictFor(G));
            Assert.Equal("Ann (died) and Bob (died) within 1 s of each other", both.Cause("Ann", "Bob"));

            var endings = new VersusRace(VersusDeath.DeathLoses);
            endings.Report(H, End(VersusEndKind.Ending, 300.4), 0);
            endings.Report(G, End(VersusEndKind.Ending, 300), 0);
            endings.Update(0);
            Assert.Equal(VersusOutcome.Draw, endings.Outcome);

            // the same winner named twice within the window is no draw: an ending and the rival's death
            var same = new VersusRace(VersusDeath.DeathLoses);
            same.Report(H, End(VersusEndKind.Ending, 10), 0);
            same.Report(G, End(VersusEndKind.Death, 10.5), 0);
            same.Update(0);
            Assert.Equal(VersusOutcome.Win, same.Outcome);
            Assert.Equal(H, same.Winner);
        }

        [Fact]
        public void Death_loses_ends_more_than_a_second_apart_decide_by_the_earlier_and_arrival_order_does_not_matter()
        {
            var r = new VersusRace(VersusDeath.DeathLoses);
            // the guest's late death arrives first, then the host's earlier death (the wire's order is not the race's)
            r.Report(G, End(VersusEndKind.Death, 201.2), 0);
            r.Report(H, End(VersusEndKind.Death, 200), 0.1);
            Assert.True(r.Update(0.1));
            Assert.Equal(VersusOutcome.Win, r.Outcome);
            Assert.Equal(G, r.Winner); // the host died first

            var e = new VersusRace(VersusDeath.DeathLoses);
            e.Report(G, End(VersusEndKind.Ending, 90), 0);
            e.Report(H, End(VersusEndKind.Ending, 88.8), 0);
            e.Update(0);
            Assert.Equal(H, e.Winner);
        }

        [Fact]
        public void A_player_who_leaves_before_a_result_ends_the_race_with_no_result()
        {
            var r = new VersusRace(VersusDeath.DeathLoses);
            r.Gone(G);
            Assert.True(r.Update(0));
            Assert.Equal(VersusOutcome.NoResult, r.Outcome);
            Assert.Equal(VersusVerdict.NoResult, r.VerdictFor(H));
            Assert.Equal("Bob left the race", r.Cause("Ann", "Bob"));

            // the host died, the guest's game crashed before the window passed: no result, not a win
            var crash = new VersusRace(VersusDeath.DeathLoses);
            crash.Report(H, End(VersusEndKind.Death, 100), 0);
            crash.Progress(G, 100.3);
            crash.Report(G, End(VersusEndKind.Left, 100.4), 0.1);
            Assert.True(crash.Update(0.2));
            Assert.Equal(VersusOutcome.NoResult, crash.Outcome);

            // a player who leaves after their own end does not void it
            var after = new VersusRace(VersusDeath.DeathLoses);
            after.Report(G, End(VersusEndKind.Death, 100), 0);
            after.Gone(G);
            after.Progress(H, 101.5);
            Assert.True(after.Update(0.2));
            Assert.Equal(VersusOutcome.Win, after.Outcome);
            Assert.Equal(H, after.Winner);

            // a decided race stands when someone leaves later
            var done = new VersusRace(VersusDeath.DeathLoses);
            done.Report(H, End(VersusEndKind.Ending, 10), 0);
            done.Progress(G, 20);
            done.Update(0);
            done.Gone(G);
            Assert.False(done.Update(1));
            Assert.Equal(VersusOutcome.Win, done.Outcome);
        }

        [Fact]
        public void Only_a_sides_first_end_counts()
        {
            var r = new VersusRace(VersusDeath.DeathLoses);
            Assert.True(r.Report(H, End(VersusEndKind.Death, 10), 0));
            Assert.False(r.Report(H, End(VersusEndKind.Ending, 5), 0));
            Assert.Equal(VersusEndKind.Death, r.EndOf(H).Kind);
            Assert.False(r.Report(G, null, 0));
        }

        // ------------------------------------------------------------------ the referee: "Knocked out"

        [Fact]
        public void Knocked_out_a_death_is_no_end_and_the_first_ending_still_wins()
        {
            var r = new VersusRace(VersusDeath.KnockedOut);
            Assert.False(r.Report(G, End(VersusEndKind.Death, 100), 0)); // the knock-out runs in the guest's world
            Assert.Null(r.EndOf(G));
            Assert.False(r.Update(0));
            r.Report(G, End(VersusEndKind.Ending, 500, 8), 0);
            r.Progress(H, 500.5);
            Assert.False(r.Update(1));
            r.Progress(H, 501.2);
            Assert.True(r.Update(1.1));
            Assert.Equal(G, r.Winner);
            Assert.Equal(VersusDecision.Ending, r.Decision);

            var both = new VersusRace(VersusDeath.KnockedOut);
            both.Report(H, End(VersusEndKind.Ending, 500.2), 0);
            both.Report(G, End(VersusEndKind.Ending, 500), 0);
            both.Update(0);
            Assert.Equal(VersusOutcome.Draw, both.Outcome);
        }

        [Fact]
        public void Knocked_out_times_up_puts_a_player_out_and_both_out_compares_keys()
        {
            var r = new VersusRace(VersusDeath.KnockedOut);
            r.Report(H, End(VersusEndKind.TimesUp, 3600, 5), 0);
            r.Progress(G, 3700);
            Assert.False(r.Update(100)); // the guest may still reach the ending or time out: no timeout here
            r.Report(G, End(VersusEndKind.TimesUp, 3601, 3), 100);
            Assert.True(r.Update(100));
            Assert.Equal(H, r.Winner);
            Assert.Equal(VersusDecision.Keys, r.Decision);
            Assert.Equal("TIMES UP for both: Ann had 5 keys, Bob 3", r.Cause("Ann", "Bob"));

            var draw = new VersusRace(VersusDeath.KnockedOut);
            draw.Report(H, End(VersusEndKind.TimesUp, 3600, 4), 0);
            draw.Report(G, End(VersusEndKind.TimesUp, 3600, 4), 0);
            draw.Update(0);
            Assert.Equal(VersusOutcome.Draw, draw.Outcome);
            Assert.Equal("TIMES UP for both, with 4 keys each", draw.Cause("Ann", "Bob"));

            // out by TIMES UP, the rival reaches the ending later: the rival wins at once
            var late = new VersusRace(VersusDeath.KnockedOut);
            late.Report(H, End(VersusEndKind.TimesUp, 3600, 7), 0);
            late.Report(G, End(VersusEndKind.Ending, 3630, 8), 1);
            Assert.True(late.Update(1));
            Assert.Equal(G, late.Winner);
        }

        // ------------------------------------------------------------------ the start hold and the pause

        [Fact]
        public void The_start_hold_releases_both_worlds_after_the_countdown()
        {
            var host = new VersusHold(H);
            var guest = new VersusHold(G);
            host.OwnWentLive();
            Assert.True(host.Held(0));
            Assert.False(host.TakeStart()); // the guest is not live yet
            host.RivalWentLive();           // the guest's Ready
            Assert.True(host.TakeStart());
            host.RivalWentLive();           // a Ready twice
            Assert.False(host.TakeStart()); // only one start
            Assert.False(guest.TakeStart()); // never on the guest
            host.BeginCountdown(10, 3);
            guest.OwnWentLive();
            guest.BeginCountdown(10.05, 3); // VersusStart arrived
            guest.BeginCountdown(11, 3);    // twice: ignored
            Assert.Equal(3, host.CountdownShown(10));
            Assert.Equal(2, host.CountdownShown(11.5));
            Assert.Equal(1, host.CountdownShown(12.9));
            Assert.True(host.Held(12.9));
            Assert.False(host.RaceRunning(12.9));
            Assert.False(host.Held(13));
            Assert.True(host.RaceRunning(13));
            Assert.Equal(0, host.CountdownShown(13));
            Assert.True(guest.RaceRunning(13.05));
        }

        [Fact]
        public void A_lost_link_during_the_start_hold_keeps_waiting_and_a_rival_gone_lets_the_world_play_alone()
        {
            var host = new VersusHold(H);
            host.OwnWentLive();
            Assert.False(host.LinkLost()); // nothing to lift: the world keeps waiting for the resume
            Assert.True(host.Held(5));
            host.RivalGone(130);
            Assert.True(host.Solo);
            Assert.False(host.Held(130));
            Assert.False(host.RaceRunning(130)); // no race
            Assert.False(host.TakeStart());
        }

        [Fact]
        public void Either_side_pauses_both_only_the_pauser_resumes_and_the_race_clocks_stand()
        {
            var host = new VersusHold(H);
            var guest = new VersusHold(G);
            foreach (VersusHold v in new[] { host, guest })
            {
                v.OwnWentLive();
                v.RivalWentLive();
                v.BeginCountdown(0, 0);
            }
            Assert.False(new VersusHold(H).Pause(H, 0)); // before GO: refused
            var hostClock = new RunClock(0);
            var guestClock = new RunClock(0);
            hostClock.Advance(1, host.RaceRunning(1));
            guestClock.Advance(1, guest.RaceRunning(1));
            hostClock.Advance(11, host.RaceRunning(11));
            guestClock.Advance(11, guest.RaceRunning(11));
            Assert.True(guest.Pause(G, 11));  // the guest's Esc
            Assert.True(host.Pause(G, 11));   // its VersusPause on the host
            Assert.True(host.PausedByRival);
            Assert.False(guest.PausedByRival);
            Assert.False(host.Pause(H, 12));  // already paused
            Assert.False(host.Resume(H));     // only the pauser resumes
            hostClock.Advance(50, host.RaceRunning(50));
            guestClock.Advance(50, guest.RaceRunning(50));
            Assert.Equal(10, hostClock.Now, 6);
            Assert.Equal(10, guestClock.Now, 6);
            Assert.True(guest.Resume(G));
            Assert.True(host.Resume(G));
            hostClock.Advance(50, host.RaceRunning(50)); // the first running frame after the pause (RunClock counts from it)
            guestClock.Advance(50, guest.RaceRunning(50));
            hostClock.Advance(55, host.RaceRunning(55));
            guestClock.Advance(55, guest.RaceRunning(55));
            Assert.Equal(15, hostClock.Now, 6);
            Assert.Equal(15, guestClock.Now, 6);
        }

        [Fact]
        public void A_lost_link_ends_only_the_hold_the_rival_put_on_this_world()
        {
            var host = new VersusHold(H);
            host.OwnWentLive();
            host.RivalWentLive();
            host.BeginCountdown(0, 0);
            host.Pause(G, 1);
            Assert.True(host.LinkLost());
            Assert.False(host.Paused);
            host.Pause(H, 2);            // the host's own pause
            Assert.False(host.LinkLost()); // stays: it is the host's own
            Assert.True(host.Paused);
            host.End();
            Assert.False(host.Held(3));
            Assert.False(host.RaceRunning(3));
        }

        // ------------------------------------------------------------------ the knock-out

        static KnockoutInput Has(float coins, int notes, params int[] keys)
        {
            return new KnockoutInput { Coins = coins, Notes = notes, FoundKeys = keys };
        }

        [Fact]
        public void The_penalty_is_the_same_for_the_same_seed_and_takes_the_set_shares()
        {
            var s = new VersusSettings { Death = VersusDeath.KnockedOut };
            KnockoutPenalty a = Knockout.Plan(1234, G, 0, Has(150.5f, 6, 2, 5, 7), s);
            KnockoutPenalty b = Knockout.Plan(1234, G, 0, Has(150.5f, 6, 7, 2, 5), s); // the keys' order does not matter
            Assert.Equal(45.15f, a.CoinsLost, 3);
            Assert.Equal(3, a.NotesLost.Count); // 50 % of 6
            Assert.Equal(a.NotesLost, b.NotesLost);
            Assert.Equal(a.KeyForgotten, b.KeyForgotten);
            Assert.Contains(a.KeyForgotten, new[] { 2, 5, 7 });
            Assert.Equal(a.NotesLost.OrderBy(i => i), a.NotesLost);
            Assert.Equal(a.NotesLost.Distinct().Count(), a.NotesLost.Count);
            Assert.All(a.NotesLost, i => Assert.InRange(i, 0, 5));
            Assert.Equal(0, a.Index);

            // other knock-outs, sides and races draw differently (at least somewhere over a few draws)
            var seen = new HashSet<string>();
            for (int i = 0; i < 8; i++)
            {
                KnockoutPenalty p = Knockout.Plan(1234, H, i, Has(100f, 8, 1, 2, 3, 4, 5, 6, 7, 8), s);
                seen.Add(string.Join(",", p.NotesLost) + "/" + p.KeyForgotten);
            }
            Assert.True(seen.Count > 1);
        }

        [Fact]
        public void The_penalty_loses_at_least_one_note_and_nothing_it_is_told_not_to()
        {
            var s = new VersusSettings { NotesLossPercent = 10, ForgetKey = false, CoinLossPercent = 0 };
            KnockoutPenalty p = Knockout.Plan(7, H, 1, Has(80f, 2, 3), s);
            Assert.Single(p.NotesLost);
            Assert.Equal(0, p.KeyForgotten);
            Assert.Equal(0f, p.CoinsLost);

            KnockoutPenalty none = Knockout.Plan(7, H, 1, Has(0f, 0), new VersusSettings());
            Assert.True(none.Nothing);
            Assert.Equal("you lost nothing", none.Describe("you"));

            KnockoutPenalty bad = Knockout.Plan(7, H, 1, new KnockoutInput { Coins = float.NaN, Notes = -3, FoundKeys = new[] { 0, 9, -1 } }, new VersusSettings());
            Assert.True(bad.Nothing);

            KnockoutPenalty all = Knockout.Plan(7, H, 2, Has(10f, 1, 4), new VersusSettings { CoinLossPercent = 100, NotesLossPercent = 100 });
            Assert.Equal(10f, all.CoinsLost);
            Assert.Equal(new[] { 0 }, all.NotesLost);
            Assert.Equal(4, all.KeyForgotten);
            Assert.Equal("Bob lost 10 coins, 1 note and key 4", all.Describe("Bob"));
        }

        [Fact]
        public void The_knockout_timer_runs_on_race_time()
        {
            var t = new KnockoutTimer();
            Assert.True(t.Start(100, 60));
            Assert.False(t.Start(110, 60)); // already out
            Assert.Equal(1, t.Count);
            Assert.Equal(30, t.Left(130), 6);
            Assert.False(t.Update(159.9));
            Assert.True(t.Update(160));
            Assert.False(t.Update(161));    // once
            Assert.False(t.Out);
            Assert.Equal(0, t.Left(161));
            t.Start(200, 60);
            Assert.Equal(2, t.Count);
            t.Clear();
            Assert.False(t.Out);
        }

        // ------------------------------------------------------------------ the subtle cue

        [Fact]
        public void The_cue_has_a_random_lead_in_range_about_one_in_four_without_and_never_a_name()
        {
            var s = new VersusSettings();
            int none = 0, sound = 0, flicker = 0;
            for (int i = 0; i < 2000; i++)
            {
                CuePlan p = VersusCue.Plan(99, G, i, s);
                Assert.Equal(p.Show, VersusCue.Plan(99, G, i, s).Show); // deterministic
                if (!p.Show)
                {
                    none++;
                    Assert.Equal(0, p.Lead);
                    continue;
                }
                Assert.InRange(p.Lead, 1.0, 4.0);
                if (p.Sign == (byte)CueSign.Sound) sound++;
                else if (p.Sign == (byte)CueSign.Flicker) flicker++;
                else Assert.Fail("bad sign " + p.Sign);
            }
            Assert.InRange(none, 400, 600); // 25 % of 2000, with room
            Assert.True(sound > 300 && flicker > 300);
            Assert.False(VersusCue.Plan(99, G, 3, new VersusSettings { Cue = false }).Show);
            Assert.Equal("a quiet sound", CuePlan.Detail((byte)CueSign.Sound));
            Assert.Equal("a flicker", CuePlan.Detail((byte)CueSign.Flicker));
        }

        // ------------------------------------------------------------------ the engine with coins and the cue planner

        static DirectorWorld Victim()
        {
            return new DirectorWorld
            {
                Live = true, MutexIdle = true, ThreatsBegun = true, LucasArmed = true, PowerOn = true, Online = true, OpenForHacks = true,
                AtPc = true, OwnsScanner = true, FirstDelivery = true, CultSpawnHere = true, DollMakerAvailable = true, DollMakerReleased = true,
                TraceRunning = true, TraceLeft = 400, Place = GuardPlace.MainRoom, PlaceName = "MAIN_ROON", DirectorHere = true,
            };
        }

        static DirectorRun Engine(VersusSettings s)
        {
            return new DirectorRun(s.ToDirector(), s.Prices.Of);
        }

        [Fact]
        public void The_victims_engine_charges_coin_prices_without_a_budget_or_regeneration()
        {
            var s = new VersusSettings { OpeningGrace = 0f };
            DirectorRun run = Engine(s);
            Assert.True(run.ExternalPrice);
            Assert.Equal(0, run.Points);
            var ev = new List<DirectorEvent>();
            byte id;
            // Lucas costs 60 coins, and the run has no points: it is played anyway (the attacker's wallet paid)
            Assert.True(run.Play(DirectorCard.Lucas, DirectorTrigger.Now, null, Victim(), 0, ev, out id).Accepted);
            Assert.Equal(60, ev.Last(e => e.Phase == DirectorPhase.Sent).Points);
            Assert.Equal(60, run.Stats.Spent);
            run.Tick(600, Victim(), (DirectorCard c, DirectorTrigger t, string x, out string d) => { d = null; return true; }, ev);
            Assert.Equal(0, run.Points); // no regeneration
            Assert.Equal(0, run.Stats.Earned);

            // a trap: armed at its price, cancelled = the full price back (no cap), expired = half
            DirectorRun traps = Engine(s);
            Assert.True(traps.Play(DirectorCard.Blackout, DirectorTrigger.Outside, null, Victim(), 0, ev, out id).Accepted);
            Assert.Equal(30, ev.Last().Points);
            Assert.True(traps.Cancel(id, 1, ev));
            Assert.Equal(DirectorPhase.Cancelled, ev.Last().Phase);
            Assert.Equal(30, ev.Last().Points);
            traps.Play(DirectorCard.Virus, DirectorTrigger.AtPc, null, Victim(), 2, ev, out id);
            DirectorWorld away = Victim();
            away.AtPc = false;
            traps.Tick(2 + s.TrapExpiry, away, (DirectorCard c, DirectorTrigger t, string x, out string d) => { d = null; return true; }, ev);
            Assert.Equal(DirectorPhase.Expired, ev.Last().Phase);
            Assert.Equal(10, ev.Last().Points);
            Assert.Equal(40, traps.Stats.Refunded);
        }

        [Fact]
        public void Mode_B_runs_keep_their_points()
        {
            var run = new DirectorRun(new DirectorSettings());
            Assert.False(run.ExternalPrice);
            Assert.Equal(3, run.Points);
            Assert.Null(run.Cues);
        }

        [Fact]
        public void The_cue_planner_sets_the_lead_and_the_sign_and_a_planless_attack_fires_at_once()
        {
            var s = new VersusSettings { OpeningGrace = 0f };
            DirectorRun run = Engine(s);
            run.Cues = (c, i) => new CuePlan { Show = true, Lead = 2.5, Sign = (byte)CueSign.Flicker };
            var ev = new List<DirectorEvent>();
            var fired = new List<DirectorCard>();
            CardRunner go = (DirectorCard c, DirectorTrigger t, string x, out string d) => { d = null; fired.Add(c); return true; };
            byte id;
            run.Play(DirectorCard.Lucas, DirectorTrigger.Now, null, Victim(), 0, ev, out id);
            DirectorEvent cue = ev.Single(e => e.Phase == DirectorPhase.Cue);
            Assert.Equal("a flicker", cue.Detail);
            Assert.DoesNotContain("Lucas", cue.Detail);
            run.Tick(2.4, Victim(), go, ev);
            Assert.Empty(fired);
            run.Tick(2.5, Victim(), go, ev);
            Assert.Equal(new[] { DirectorCard.Lucas }, fired);
            Assert.DoesNotContain(ev, e => e.Phase == DirectorPhase.Cue && e.Detail == "You feel watched...");

            DirectorRun quiet = Engine(s);
            int asked = 0;
            quiet.Cues = (c, i) => { asked++; return new CuePlan(); };
            fired.Clear();
            ev.Clear();
            quiet.Play(DirectorCard.Cult, DirectorTrigger.Now, null, Victim(), 0, ev, out id);
            quiet.Tick(0, Victim(), go, ev);
            Assert.Equal(new[] { DirectorCard.Cult }, fired);
            Assert.DoesNotContain(ev, e => e.Phase == DirectorPhase.Cue);
            // scares and nuisances never ask the planner
            quiet.Play(DirectorCard.Knock, DirectorTrigger.Now, null, Victim(), 30, ev, out id);
            Assert.Equal(1, asked);
        }

        [Fact]
        public void A_knocked_out_victim_refuses_every_card()
        {
            DirectorRun run = Engine(new VersusSettings { OpeningGrace = 0f });
            DirectorWorld w = Victim();
            w.KnockedOut = true;
            DirectorVerdict v = run.Validate(DirectorCard.Knock, DirectorTrigger.Now, null, w, 0);
            Assert.Equal(DirectorReason.KnockedOut, v.Reason);
            Assert.Equal("the rival is knocked out", DirectorText.Status(DirectorReason.KnockedOut, null));
            Assert.Equal("knocked out", DirectorText.Short(DirectorReason.KnockedOut, null));
        }

        // ------------------------------------------------------------------ the attacker's wallet

        [Fact]
        public void The_wallet_reserves_settles_and_refunds_coins()
        {
            var w = new AttackWallet(new VersusPrices());
            string why;
            // 0.15.2 (review M8 L-2): SEND holds the price and the game takes it from the counter at once
            float coins = 100f;
            Assert.True(w.Reserve(1, DirectorCard.Lucas, coins, out why));
            Assert.Equal(60, w.Reserved);
            Assert.Equal(60, w.HeldFor(1));
            coins -= w.HeldFor(1);
            Assert.Equal(40f, w.Free(coins));
            Assert.False(w.Reserve(2, DirectorCard.Cult, coins, out why)); // 50 > 40 free
            Assert.Equal("needs 50 coins (40 free)", why);
            Assert.Equal(0, w.HeldFor(2));
            Assert.False(w.Reserve(1, DirectorCard.Knock, coins, out why)); // the same id twice
            Assert.True(w.Reserve(3, DirectorCard.Knock, coins, out why));
            coins -= w.HeldFor(3);
            Assert.Equal(70, w.Reserved);
            Assert.Equal(0f, w.Settle(1, PlayOutcome.Sent, 60, coins));   // sent: the held price is kept, nothing more
            Assert.Equal(0f, w.Settle(1, PlayOutcome.Sent, 60, coins));   // answered twice: nothing more
            Assert.Equal(10f, w.Settle(3, PlayOutcome.Refused, 0, coins)); // refused: the held price goes back
            coins += 10f;
            Assert.Equal(40f, coins);
            Assert.Equal(0, w.Reserved);
            Assert.Equal(60, w.Spent);

            // refunds come from the rival engine's events only
            Assert.Equal(30, w.RefundOf(new DirectorEvent { Phase = DirectorPhase.Cancelled, Points = 30 }));
            Assert.Equal(15, w.RefundOf(new DirectorEvent { Phase = DirectorPhase.Expired, Points = 15 }));
            Assert.Equal(60, w.RefundOf(new DirectorEvent { Phase = DirectorPhase.Refused, Points = 60 }));
            Assert.Equal(0, w.RefundOf(new DirectorEvent { Phase = DirectorPhase.Refused, Points = 0 }));
            Assert.Equal(0, w.RefundOf(new DirectorEvent { Phase = DirectorPhase.Sent, Points = 60 }));
            Assert.Equal(105, w.Refunded);

            // coins spent on gear while the answer is on its way cannot make the play cheaper: the price left the counter at SEND
            Assert.True(w.Reserve(4, DirectorCard.Blackout, 35f, out why));
            float left = 35f - w.HeldFor(4) - 5f;                           // 30 held, then 5 spent on gear
            Assert.Equal(0f, w.Settle(4, PlayOutcome.Armed, 30, left));
            Assert.Equal(0f, w.Shortfall);
            Assert.Equal(90, w.Spent);
            // the rival's engine charged less (or more) than was held: the difference is settled, more only as far as there are coins
            Assert.True(w.Reserve(7, DirectorCard.Virus, 50f, out why));     // 20 held
            Assert.Equal(5f, w.Settle(7, PlayOutcome.Sent, 15, 30f));
            Assert.True(w.Reserve(8, DirectorCard.Virus, 50f, out why));
            Assert.Equal(-4f, w.Settle(8, PlayOutcome.Sent, 30, 4f));
            Assert.Equal(6f, w.Shortfall);
            Assert.Equal(90 + 15 + 24, w.Spent);

            // no answer: the held price goes back; a late answer settles nothing
            w.Reserve(5, DirectorCard.Knock, 50f, out why);
            Assert.Equal(10, w.Expire(5));
            Assert.Equal(0, w.Expire(5));
            Assert.Equal(0f, w.Settle(5, PlayOutcome.Sent, 10, 50f));
            w.Reserve(6, DirectorCard.Knock, 50f, out why);
            w.Reserve(9, DirectorCard.Lucas, 50f, out why);                  // refused: 60 > 50
            Assert.Equal(10, w.DropAll());
            Assert.Equal(0, w.DropAll());
            Assert.Equal(0, w.Reserved);
            Assert.False(w.CanPay(DirectorCard.None, 999f, out why));
            Assert.True(w.CanPay(DirectorCard.Message, 0f, out why)); // the taunt is free
        }

        [Theory]
        [InlineData(59.96f, "59.9")]
        [InlineData(60f, "60")]
        [InlineData(0.04f, "0")]
        [InlineData(-3f, "0")]
        [InlineData(12.25f, "12.2")]
        public void The_window_rounds_coins_down(float coins, string shown)
        {
            Assert.Equal(shown, AttackWallet.Show(coins));
            string why;
            if (coins < 60f) Assert.False(new AttackWallet(new VersusPrices()).CanPay(DirectorCard.Lucas, coins, out why) && why == null);
        }

        [Fact]
        public void Two_engines_and_two_wallets_attack_each_other_at_once()
        {
            var s = new VersusSettings { OpeningGrace = 0f };
            DirectorRun hostWorld = Engine(s), guestWorld = Engine(s);
            var hostWallet = new AttackWallet(s.Prices);
            var guestWallet = new AttackWallet(s.Prices);
            float hostCoins = 100f, guestCoins = 100f;
            var evH = new List<DirectorEvent>();
            var evG = new List<DirectorEvent>();
            string why;
            byte trap;
            // the host attacks the guest's world, the guest the host's, in the same frame
            Assert.True(hostWallet.Reserve(1, DirectorCard.Lucas, hostCoins, out why));
            Assert.True(guestWallet.Reserve(1, DirectorCard.Blackout, guestCoins, out why));
            hostCoins -= hostWallet.HeldFor(1);
            guestCoins -= guestWallet.HeldFor(1);
            DirectorVerdict a = guestWorld.Play(DirectorCard.Lucas, DirectorTrigger.Now, null, Victim(), 0, evG, out trap);
            DirectorVerdict b = hostWorld.Play(DirectorCard.Blackout, DirectorTrigger.Outside, null, Victim(), 0, evH, out trap);
            hostCoins += hostWallet.Settle(1, a.Accepted ? PlayOutcome.Sent : PlayOutcome.Refused, evG.Last().Points, hostCoins);
            guestCoins += guestWallet.Settle(1, b.Accepted ? PlayOutcome.Armed : PlayOutcome.Refused, evH.Last().Points, guestCoins);
            Assert.Equal(40f, hostCoins);
            Assert.Equal(70f, guestCoins);
            // the guest cancels its trap in the host's world: the refund event goes back to the guest's wallet
            Assert.True(hostWorld.Cancel(trap, 1, evH));
            guestCoins += guestWallet.RefundOf(evH.Last());
            Assert.Equal(100f, guestCoins);
            Assert.Equal(60, guestWorld.Stats.Spent);
            Assert.Equal(30, hostWorld.Stats.Spent);
            Assert.Equal(30, hostWorld.Stats.Refunded);
        }

        // ------------------------------------------------------------------ the rival panel

        [Fact]
        public void The_panel_shows_progress_only()
        {
            VersusPanelView v = VersusPanel.Build(new VersusPanelInput
            {
                RivalName = "Bob", HasState = true, Life = VersusLife.Playing, Keys = 3, Clock = "1:12 AM", Connected = true, RttMs = 45,
                ResumeLeft = -1, OwnTraps = 1,
            });
            Assert.Equal("Bob", v.Title);
            Assert.Equal("connected · 45 ms", v.Link);
            Assert.Equal("Keys 3/8", v.Keys);
            Assert.Equal("Clock 1:12 AM", v.Clock);
            Assert.Equal("alive", v.State);
            Assert.Equal("1 trap armed", v.Own);
            Assert.Equal("", v.Result);
            Assert.False(v.Alert);

            VersusPanelView ko = VersusPanel.Build(new VersusPanelInput { HasState = true, Life = VersusLife.KnockedOut, KnockoutLeft = 41.2, Connected = true, ResumeLeft = -1, OwnTraps = 2 });
            Assert.Equal("Rival", ko.Title);
            Assert.Equal("knocked out - back in 0:42", ko.State);
            Assert.Equal("2 traps armed", ko.Own);
            Assert.True(ko.Alert);

            VersusPanelView lost = VersusPanel.Build(new VersusPanelInput { RivalName = "Bob", HasState = true, Life = VersusLife.Playing, ResumeLeft = 41 });
            Assert.Equal("connection lost - 0:41 left to come back", lost.Link);
            Assert.True(lost.Alert);

            VersusPanelView waiting = VersusPanel.Build(new VersusPanelInput { Connected = true, ResumeLeft = -1 });
            Assert.Equal("loading...", waiting.State);
            Assert.Equal("Keys -/8", waiting.Keys);

            VersusPanelView gone = VersusPanel.Build(new VersusPanelInput { HasState = true, Life = VersusLife.Playing, Gone = true, Verdict = VersusVerdict.NoResult });
            Assert.Equal("left the race", gone.Link);
            Assert.Equal("left", gone.State);
            Assert.Equal("NO RESULT", gone.Result);

            Assert.Equal("finished", VersusPanel.Build(new VersusPanelInput { HasState = true, Life = VersusLife.Finished, Connected = true }).State);
            Assert.Equal("out (TIMES UP)", VersusPanel.Build(new VersusPanelInput { HasState = true, Life = VersusLife.TimedOut, Connected = true }).State);
            Assert.Equal("Keys 8/8", VersusPanel.Build(new VersusPanelInput { HasState = true, Keys = 99, Connected = true }).Keys);
        }

        // ------------------------------------------------------------------ the summary

        static VersusSummary Summary()
        {
            var race = new VersusRace(VersusDeath.KnockedOut);
            race.Report(H, new VersusEnd { Kind = VersusEndKind.Ending, RaceTime = 2472, Clock = "5:30 AM", Keys = 8, Coins = 42.5f, Knockouts = 1, CoinsLost = 30f, NotesLost = 2, KeysForgotten = 1 }, 0);
            race.Progress(G, 2480);
            race.Update(0);
            var hostWorld = new DirectorSummary { Spent = 90, Refunded = 30, Refusals = 2, LethalSent = 2, LethalSurvived = 1, ClosestCall = 12f, TrapsArmed = 1 };
            hostWorld.Played.Add(new KeyValuePair<DirectorCard, int>(DirectorCard.Knock, 2));
            hostWorld.Played.Add(new KeyValuePair<DirectorCard, int>(DirectorCard.Lucas, 1));
            var guestWorld = new DirectorSummary { Spent = 60, Refunded = 0, LethalSent = 1, LethalSurvived = 1, ClosestCall = -1f };
            guestWorld.Played.Add(new KeyValuePair<DirectorCard, int>(DirectorCard.Cult, 1));
            var lines = new List<VersusLine>();
            for (int i = 0; i < 10; i++) lines.Add(new VersusLine { RaceTime = i * 10, Side = H, Text = "h" + i });
            for (int i = 0; i < 10; i++) lines.Add(new VersusLine { RaceTime = i * 10 + 5, Side = G, Text = "g" + i });
            return VersusSummary.Build(race, "Ann", "Bob", hostWorld, guestWorld, lines);
        }

        [Fact]
        public void A_world_put_in_later_fills_the_columns_once()
        {
            VersusSummary full = Summary();
            var race = new VersusRace(VersusDeath.KnockedOut);
            race.Report(H, new VersusEnd { Kind = VersusEndKind.Ending, RaceTime = 2472, Clock = "5:30 AM", Keys = 8 }, 0);
            race.Progress(G, 2480);
            race.Update(0);
            VersusSummary late = VersusSummary.Build(race, "Ann", "Bob", null, null, null);
            Assert.Equal(0, late.Host.AttacksReceived);
            var hostWorld = new DirectorSummary { Spent = 90, Refunded = 30, Refusals = 2, LethalSent = 2, LethalSurvived = 1, ClosestCall = 12f, TrapsArmed = 1 };
            hostWorld.Played.Add(new KeyValuePair<DirectorCard, int>(DirectorCard.Knock, 2));
            hostWorld.Played.Add(new KeyValuePair<DirectorCard, int>(DirectorCard.Lucas, 1));
            late.SetWorld(H, hostWorld);
            late.SetWorld(H, hostWorld); // twice (the card refreshed): still once
            Assert.Equal(full.Host.AttacksReceived, late.Host.AttacksReceived);
            Assert.Equal(2, late.Host.Received.Count);
            Assert.Equal(full.Guest.AttacksSent, late.Guest.AttacksSent);
            Assert.Equal(90, late.Guest.CoinsSpent);
            Assert.Equal(30, late.Guest.CoinsRefunded);
            Assert.Equal(1, late.Host.LethalSurvived);
            Assert.Equal(0, late.Host.AttacksSent); // the guest's world never arrived
            late.SetWorld(G, null);
            Assert.Equal(0, late.Guest.AttacksReceived);
        }

        [Fact]
        public void Attack_lines_name_both_players_and_coins_and_the_victim_sees_only_what_happened()
        {
            var fired = new DirectorEvent { Card = DirectorCard.Lucas, Phase = DirectorPhase.Fired, Trigger = DirectorTrigger.Outside, RunTime = 125, Clock = "10:41 PM" };
            Assert.Equal("Bob sent Lucas (trap: " + DirectorDeck.TriggerText(DirectorTrigger.Outside) + ")", VersusAttackLines.Line(fired, "Bob", "you"));
            Assert.StartsWith("10:41 PM race ", VersusAttackLines.Full(fired, "Bob", "you"));
            var refused = new DirectorEvent { Card = DirectorCard.Cult, Phase = DirectorPhase.Refused, Points = 50, Detail = "a threat is running" };
            Assert.Equal("your " + DirectorDeck.Name(DirectorCard.Cult) + " was refused: a threat is running, 50 coins back", VersusAttackLines.Line(refused, "you", "Bob"));
            var cancelled = new DirectorEvent { Card = DirectorCard.Blackout, Phase = DirectorPhase.Cancelled, Points = 1, Trigger = DirectorTrigger.Bathroom };
            Assert.Contains("Bobs' Blackout trap", VersusAttackLines.Line(cancelled, "Bobs", "you"));
            Assert.Contains("1 coin back", VersusAttackLines.Line(cancelled, "Bobs", "you"));
            Assert.True(VersusAttackLines.VictimSees(DirectorPhase.Fired));
            Assert.True(VersusAttackLines.VictimSees(DirectorPhase.Survived));
            Assert.False(VersusAttackLines.VictimSees(DirectorPhase.Armed));
            Assert.False(VersusAttackLines.VictimSees(DirectorPhase.Cue));
            Assert.False(VersusAttackLines.VictimSees(DirectorPhase.Sent));
        }

        [Fact]
        public void A_run_with_coin_prices_charges_the_coins()
        {
            var run = new DirectorRun(new VersusSettings().ToDirector(), new VersusPrices().Of);
            Assert.Equal(60, run.PriceOf(DirectorCard.Lucas));
            Assert.Equal(0, run.PriceOf(DirectorCard.Message));
            Assert.Equal(DirectorDeck.Get(DirectorCard.Lucas).Cost, new DirectorRun(new DirectorSettings()).PriceOf(DirectorCard.Lucas));
        }

        [Fact]
        public void The_summary_has_two_columns_from_both_worlds_and_a_merged_timeline()
        {
            VersusSummary s = Summary();
            Assert.Equal(VersusOutcome.Win, s.Outcome);
            Assert.Equal(H, s.Winner);
            Assert.Equal("Ann reached the ending at 5:30 AM in 41:12", s.Cause);
            // the host's world received the guest's attacks
            Assert.Equal(3, s.Host.AttacksReceived);
            Assert.Equal(1, s.Host.LethalSurvived);
            Assert.Equal(2, s.Host.LethalReceived);
            Assert.Equal(3, s.Guest.AttacksSent);
            Assert.Equal(90, s.Guest.CoinsSpent);
            Assert.Equal(30, s.Guest.CoinsRefunded);
            Assert.Equal(2, s.Guest.Refusals);
            Assert.Equal(1, s.Host.AttacksSent);
            Assert.Equal(60, s.Host.CoinsSpent);
            Assert.Null(s.Guest.End);
            Assert.Equal(VersusSummary.MaxTimeline, s.Timeline.Count);
            Assert.Equal("h4", s.Timeline[0].Text); // the last 12 of 20, by race time: 40 (h4) .. 95 (g9)
            Assert.Equal("g9", s.Timeline[11].Text);
            for (int i = 1; i < s.Timeline.Count; i++) Assert.True(s.Timeline[i - 1].RaceTime <= s.Timeline[i].RaceTime);

            string card = s.Lines(G);
            Assert.StartsWith("YOU LOSE\nAnn reached the ending", card);
            Assert.Contains("Keys found: - | 8/8", card);
            Assert.Contains("Knock-outs: - | 1", card);
            Assert.Contains("Lost to them: - | 30 coins, 2 notes, 1 key", card);
            Assert.Contains("Attacks received: 1 (Cult (Noir) 1) | 3 (Knock 2, Lucas 1)", card);
            Assert.Contains("Closest call: - | 0:12", card);
            Assert.Contains("1:35  you: g9", card);
            Assert.Contains("1:30  Ann: h9", card);
            Assert.StartsWith("YOU WIN", s.Lines(H));
        }

        [Fact]
        public void The_merge_breaks_ties_by_side_then_order()
        {
            var lines = new List<VersusLine>
            {
                new VersusLine { RaceTime = 5, Side = G, Text = "g1" },
                new VersusLine { RaceTime = 5, Side = H, Text = "h1" },
                new VersusLine { RaceTime = 5, Side = G, Text = "g2" },
                new VersusLine { RaceTime = double.NaN, Side = H, Text = new string('x', 500) },
            };
            List<VersusLine> m = VersusSummary.Merge(lines, 10);
            Assert.Equal(new[] { 0.0, 5, 5, 5 }, m.Select(l => l.RaceTime));
            Assert.Equal(VersusSummary.MaxText, m[0].Text.Length);
            Assert.Equal(new[] { "h1", "g1", "g2" }, m.Skip(1).Select(l => l.Text));
            Assert.Empty(VersusSummary.Merge(lines, 0));
        }

        [Fact]
        public void The_result_message_round_trips_the_summary()
        {
            VersusSummary s = Summary();
            VersusSummary back = RoundTrip(new VersusResultMsg { Summary = s }).Summary;
            Assert.Equal(s.Lines(H), back.Lines(H));
            Assert.Equal(s.Lines(G), back.Lines(G));
            Assert.Equal(VersusDeath.KnockedOut, back.Rule);
            Assert.Equal(VersusDecision.Ending, back.Decision);
        }

        // ------------------------------------------------------------------ the web seed

        static List<WebSeedEntry> Web()
        {
            var r = new Random(5);
            var l = new List<WebSeedEntry>();
            foreach (var kv in new[] { new KeyValuePair<string, int>("MasterKeyData", 1010), new KeyValuePair<string, int>("WikiSiteData", 1919), new KeyValuePair<string, int>("WebSitesData", 2020) })
            {
                var d = new byte[3000];
                for (int i = 0; i < d.Length; i++) d[i] = (byte)(i % 7 == 0 ? r.Next(256) : i % 13);
                l.Add(new WebSeedEntry { Kind = kv.Key, Id = kv.Value, Data = d });
            }
            for (int i = 0; i < 43; i++) l.Add(new WebSeedEntry { Kind = "WifiNetworkData", Id = -1000 + i * 77, Data = new byte[] { (byte)i, 1, 2, 3 } });
            l.Add(new WebSeedEntry { Kind = "Empty", Id = 0, Data = new byte[0] });
            return l;
        }

        static void SameEntries(List<WebSeedEntry> a, List<WebSeedEntry> b)
        {
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].Kind, b[i].Kind);
                Assert.Equal(a[i].Id, b[i].Id);
                Assert.Equal(a[i].Data, b[i].Data);
            }
        }

        [Fact]
        public void The_web_seed_round_trips_gzipped_and_raw()
        {
            List<WebSeedEntry> web = Web();
            byte[] gz = WebSeed.Pack(web, true);
            byte[] raw = WebSeed.Pack(web, false);
            Assert.True(gz.Length < raw.Length);
            SameEntries(web, WebSeed.Unpack(gz));
            SameEntries(web, WebSeed.Unpack(raw));
            Assert.Empty(WebSeed.Unpack(WebSeed.Pack(new List<WebSeedEntry>(), true)));
        }

        [Fact]
        public void A_bad_web_seed_is_an_IOException()
        {
            byte[] gz = WebSeed.Pack(Web(), true);
            byte[] raw = WebSeed.Pack(Web(), false);
            Assert.Throws<IOException>(() => WebSeed.Unpack(null));
            Assert.Throws<IOException>(() => WebSeed.Unpack(new byte[5]));
            Assert.Throws<IOException>(() => WebSeed.Unpack(gz.Take(gz.Length - 20).ToArray()));   // truncated gzip
            Assert.Throws<IOException>(() => WebSeed.Unpack(raw.Take(raw.Length - 1).ToArray())); // truncated raw
            byte[] magic = (byte[])gz.Clone();
            magic[0] ^= 0xFF;
            Assert.Throws<IOException>(() => WebSeed.Unpack(magic));
            byte[] format = (byte[])gz.Clone();
            format[4] = 9;
            Assert.Contains("format 9", Assert.Throws<IOException>(() => WebSeed.Unpack(format)).Message);
            byte[] flags = (byte[])gz.Clone();
            flags[5] = 0x80;
            Assert.Throws<IOException>(() => WebSeed.Unpack(flags));
            byte[] damaged = (byte[])gz.Clone();
            for (int i = 20; i < 60; i++) damaged[i] ^= 0x5A; // the deflate stream itself
            Assert.Throws<IOException>(() => WebSeed.Unpack(damaged));
            byte[] flipped = (byte[])raw.Clone();
            flipped[flipped.Length - 1] ^= 1; // the hash catches a raw flip
            Assert.Contains("hash", Assert.Throws<IOException>(() => WebSeed.Unpack(flipped)).Message);
            byte[] longer = (byte[])raw.Clone();
            BitConverter.GetBytes(WebSeed.MaxBytes + 1).CopyTo(longer, 6);
            Assert.Throws<IOException>(() => WebSeed.Unpack(longer));
            Assert.Throws<IOException>(() => WebSeed.Unpack(new byte[WebSeed.MaxBytes + 1]));
            // over the cap when packing
            var big = new List<WebSeedEntry> { new WebSeedEntry { Kind = "x", Data = new byte[WebSeed.MaxBytes] } };
            Assert.Throws<IOException>(() => WebSeed.Pack(big, true));
        }

        // ------------------------------------------------------------------ messages and the protocol

        [Fact]
        public void The_versus_messages_round_trip_and_check_their_limits()
        {
            VersusStateMsg st = RoundTrip(new VersusStateMsg
            {
                Life = VersusLife.KnockedOut, Keys = 5, Clock = "1:12 AM", RaceTime = 812.5f, KnockoutLeft = 41f, Knockouts = 2, WebId = "b89864cb25a0",
                Held = true, Paused = true, Settings = new VersusSettings { Death = VersusDeath.KnockedOut },
            });
            Assert.Equal(VersusLife.KnockedOut, st.Life);
            Assert.Equal(5, st.Keys);
            Assert.Equal("1:12 AM", st.Clock);
            Assert.Equal(812.5f, st.RaceTime);
            Assert.Equal(41f, st.KnockoutLeft);
            Assert.Equal(2, st.Knockouts);
            Assert.Equal("b89864cb25a0", st.WebId);
            Assert.True(st.Held && st.Paused);
            Assert.Equal(VersusDeath.KnockedOut, st.Settings.Death);
            Assert.Null(RoundTrip(new VersusStateMsg { Keys = 99, WebId = new string('a', 100) }).Settings);
            Assert.Equal(VersusStateMsg.MaxWebId, RoundTrip(new VersusStateMsg { WebId = new string('a', 100) }).WebId.Length);
            Assert.Equal(8, RoundTrip(new VersusStateMsg { Keys = 99 }).Keys);
            byte[] badLife = Codec.Encode(new VersusStateMsg());
            badLife[2] = 42;
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(badLife, out t));
            byte[] badKeys = Codec.Encode(new VersusStateMsg());
            badKeys[3] = 9;
            Assert.Throws<ProtocolException>(() => Codec.Decode(badKeys, out t));

            byte[] blob = WebSeed.Pack(Web(), true);
            VersusSeedMsg seed = RoundTrip(new VersusSeedMsg { Ok = true, Blob = blob });
            SameEntries(Web(), WebSeed.Unpack(seed.Blob));
            VersusSeedMsg no = RoundTrip(new VersusSeedMsg { Ok = false, Reason = "serialise failed", Blob = blob });
            Assert.False(no.Ok);
            Assert.Empty(no.Blob);
            Assert.Equal("serialise failed", no.Reason);
            var over = new MemoryStream();
            var w = new BinaryWriter(over);
            w.Write((byte)MsgType.VersusSeed);
            w.Write(true);
            w.Write("");
            w.Write(WebSeed.MaxBytes + 1);
            Assert.Throws<ProtocolException>(() => Codec.Decode(over.ToArray(), out t));
            byte[] cut = Codec.Encode(new VersusSeedMsg { Ok = true, Blob = blob });
            Assert.Throws<ProtocolException>(() => Codec.Decode(cut.Take(cut.Length - 10).ToArray(), out t));
            Assert.Throws<IOException>(() => Codec.Encode(new VersusSeedMsg { Ok = true, Blob = new byte[WebSeed.MaxBytes + 1] }));

            VersusStartMsg start = RoundTrip(new VersusStartMsg { Delay = 3f, RaceSeed = 0xDEADBEEF, Race = 2 });
            Assert.Equal(0xDEADBEEF, start.RaceSeed);
            Assert.Equal(2, start.Race);
            Assert.Equal(10f, RoundTrip(new VersusStartMsg { Delay = 99f }).Delay);
            Assert.Equal(0f, RoundTrip(new VersusStartMsg { Delay = float.NaN }).Delay);

            VersusPauseMsg pause = RoundTrip(new VersusPauseMsg { Paused = true, By = G });
            Assert.True(pause.Paused);
            Assert.Equal(G, pause.By);
            byte[] badSide = Codec.Encode(new VersusPauseMsg { By = G });
            badSide[2] = 5;
            Assert.Throws<ProtocolException>(() => Codec.Decode(badSide, out t));

            VersusEnd e = RoundTrip(new VersusEndMsg
            {
                End = new VersusEnd { Kind = VersusEndKind.Death, Reason = new string('R', 90), RaceTime = 100.25, Clock = "2:14 AM", Keys = 4, Coins = 12.5f, Knockouts = 3, CoinsLost = 9f, NotesLost = 4, KeysForgotten = 2 },
            }).End;
            Assert.Equal(VersusEndKind.Death, e.Kind);
            Assert.Equal(VersusEnd.MaxReason, e.Reason.Length);
            Assert.Equal(100.25, e.RaceTime, 3);
            Assert.Equal(4, e.Keys);
            Assert.Equal(3, e.Knockouts);
            Assert.Equal(9f, e.CoinsLost);
            Assert.Equal(4, e.NotesLost);
            Assert.Equal(2, e.KeysForgotten);
            byte[] badEnd = Codec.Encode(new VersusEndMsg());
            badEnd[1] = 0;
            Assert.Throws<ProtocolException>(() => Codec.Decode(badEnd, out t));
        }

        [Fact]
        public void Welcome_carries_the_versus_settings_after_the_director_settings_and_a_1_11_welcome_still_reads()
        {
            WelcomeMsg back = RoundTrip(new WelcomeMsg
            {
                HostName = "h", Mode = ModeId.Versus, Director = new DirectorSettings { Budget = DirectorBudget.Slow },
                Versus = new VersusSettings { Death = VersusDeath.KnockedOut, GameThreatPercent = 50 },
            });
            Assert.Equal(DirectorBudget.Slow, back.Director.Budget);
            Assert.Equal(VersusDeath.KnockedOut, back.Versus.Death);
            Assert.Equal(50, back.Versus.GameThreatPercent);

            // a 1.11 host's Welcome ends after the director settings
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((byte)MsgType.Welcome);
            w.Write(7u);
            w.Write("tok");
            w.Write((byte)ModeId.Director);
            w.Write((byte)Role.Guest);
            w.Write("h");
            w.Write("0.14.4");
            w.Write(false);
            w.Write((byte)GamePhase.Title);
            w.Write(false);
            new AnomalySettings().Write(w);
            w.Write(true);
            new DirectorSettings { Budget = DirectorBudget.Fast }.Write(w);
            MsgType t;
            var old = (WelcomeMsg)Codec.Decode(ms.ToArray(), out t);
            Assert.Equal(DirectorBudget.Fast, old.Director.Budget);
            Assert.Null(old.Versus);
        }

        [Fact]
        public void Mode_D_needs_a_guest_with_protocol_1_13_and_the_other_modes_keep_their_minimums()
        {
            Assert.Equal(13, ProtocolInfo.ProtoMinor);
            Assert.Equal(13, ProtocolInfo.RequiredGuestMinor(ModeId.Versus, false));
            Assert.Equal(11, ProtocolInfo.RequiredGuestMinor(ModeId.Director, false));
            Assert.Equal(8, ProtocolInfo.RequiredGuestMinor(ModeId.Guard, false));
            Assert.Equal(4, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, false));
            Assert.Equal(5, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, true));
            Assert.Equal("Hacker vs Hacker", ProtocolInfo.ModeName(ModeId.Versus));
            var host = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Versus };
            HandshakeDecision d = Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Versus, ProtoMinor = 12 }, host);
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject); // a 0.15.0 guest has no coin guard and no tip-off
            Assert.Contains("1.13", d.Detail);
            Assert.Contains("Hacker vs Hacker", d.Detail);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Versus, ProtoMinor = 13 }, host).Accepted);
            // a 1.11 guest still joins mode B
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Director, ProtoMinor = 11 },
                new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Director }).Accepted);
        }

        [Fact]
        public void The_lobby_announces_mode_D_and_its_death_rule()
        {
            var data = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.15.0", "b", ModeId.Versus, "Host", null, false, null, new VersusSettings { Death = VersusDeath.KnockedOut }))
                data[kv.Key] = kv.Value;
            Func<string, string> get = k => data.ContainsKey(k) ? data[k] : "";
            Assert.Equal("knockout", get(LobbyMetadata.KeyVersus));
            Assert.Equal("", get(LobbyMetadata.KeyDirector));
            ModeId m;
            Assert.True(LobbyMetadata.TryReadMode(get, out m)); // adopted since step 2 (the game side runs it)
            Assert.Equal(ModeId.Versus, m);
            LobbyCheck c = LobbyMetadata.Check(get, "0.15.0", "b", ModeId.Versus);
            Assert.True(c.Ok, c.Error);
            Assert.Equal("knockout", c.VersusRule);
            LobbyCheck old = LobbyMetadata.Check(get, "0.15.0", "b", ModeId.Versus, 12); // 0.15.0 has no coin guard and no tip-off
            Assert.False(old.Ok);
            Assert.Contains("1.13", old.Error);
            data.Clear();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.15.0", "b", ModeId.Director, "Host", null, false, new DirectorSettings(), new VersusSettings()))
                data[kv.Key] = kv.Value;
            Assert.Equal("", get(LobbyMetadata.KeyVersus));
            Assert.Equal("normal", get(LobbyMetadata.KeyDirector));
        }

        // ------------------------------------------------------------------ both transports

        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Versus, Versus = new VersusSettings { Death = VersusDeath.KnockedOut } };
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
            Assert.Equal(ModeId.Versus, guest.Welcome.Mode);
            Assert.Equal(VersusDeath.KnockedOut, guest.Welcome.Versus.Death);
            byte[] blob = WebSeed.Pack(Web(), true);
            Assert.True(host.Send(new VersusSeedMsg { Ok = true, Blob = blob }));
            Assert.True(host.Send(new VersusStartMsg { RaceSeed = 42, Race = 1 }));
            Assert.True(host.Send(new VersusStateMsg { Life = VersusLife.Playing, Keys = 2, Settings = new VersusSettings() }));
            Assert.True(host.Send(new VersusPauseMsg { Paused = true, By = H }));
            Assert.True(host.Send(new VersusResultMsg { Summary = Summary() }));
            Assert.True(host.Send(new DirectorPlayMsg { Id = 1, Card = DirectorCard.Knock })); // the director messages flow both ways
            Assert.True(guest.Send(new VersusStateMsg { Life = VersusLife.KnockedOut, Keys = 1 }));
            Assert.True(guest.Send(new VersusEndMsg { End = new VersusEnd { Kind = VersusEndKind.TimesUp, Keys = 1 } }));
            Assert.True(guest.Send(new VersusPauseMsg { Paused = false, By = G }));
            Assert.True(guest.Send(new DirectorStateMsg()));
            Assert.True(guest.Send(new DirectorResultMsg { Id = 1, Card = DirectorCard.Knock, Outcome = PlayOutcome.Sent, Paid = 10 }));
            for (int i = 0; i < 8; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            Assert.Equal(6, guestGot.Count);
            SameEntries(Web(), WebSeed.Unpack(Assert.IsType<VersusSeedMsg>(guestGot[0]).Blob));
            Assert.Equal(42u, Assert.IsType<VersusStartMsg>(guestGot[1]).RaceSeed);
            Assert.NotNull(Assert.IsType<VersusStateMsg>(guestGot[2]).Settings);
            Assert.True(Assert.IsType<VersusPauseMsg>(guestGot[3]).Paused);
            Assert.Equal(H, Assert.IsType<VersusResultMsg>(guestGot[4]).Summary.Winner);
            Assert.Equal(DirectorCard.Knock, Assert.IsType<DirectorPlayMsg>(guestGot[5]).Card);
            Assert.Equal(5, hostGot.Count);
            Assert.Equal(VersusLife.KnockedOut, Assert.IsType<VersusStateMsg>(hostGot[0]).Life);
            Assert.Equal(VersusEndKind.TimesUp, Assert.IsType<VersusEndMsg>(hostGot[1]).End.Kind);
            Assert.Equal(G, Assert.IsType<VersusPauseMsg>(hostGot[2]).By);
            Assert.IsType<DirectorStateMsg>(hostGot[3]);
            Assert.Equal(10, Assert.IsType<DirectorResultMsg>(hostGot[4]).Paid);
        }

        [Fact]
        public void Over_the_tcp_session_stack()
        {
            var net = new MemoryNetwork();
            var clock = new ManualClock { Now = 10 };
            var host = new HostSession(new MemoryTransport(net), Cfg("Host"), clock.Get);
            var guest = new GuestSession(new MemoryTransport(net), Cfg("Rival"), clock.Get);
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
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), Cfg("Rival"), clock.Get);
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            Exchange(host, guest, clock);
        }
    }
}
