using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Versus;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>
    /// Review M8 fixes (0.15.1, protocol 1.13): the coin guard (H-1), the police tip-off (H-2), the respites after a knock-out (M-1).
    /// </summary>
    public class VersusReviewFixTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        static readonly CardRunner Ok = (DirectorCard c, DirectorTrigger t, string x, out string d) => { d = null; return true; };

        static DirectorWorld Victim(double traceLeft = 400)
        {
            return new DirectorWorld
            {
                Live = true, MutexIdle = true, ThreatsBegun = true, LucasArmed = true, PowerOn = true, Online = true, OpenForHacks = true,
                AtPc = true, OwnsScanner = true, FirstDelivery = true, CultSpawnHere = true, DollMakerAvailable = true, DollMakerReleased = true,
                TraceRunning = true, TraceLeft = traceLeft, Place = GuardPlace.MainRoom, PlaceName = "MAIN_ROON", DirectorHere = true,
            };
        }

        static DirectorRun Engine(VersusSettings s, bool tipOff = true)
        {
            return new DirectorRun(s.ToDirector(), s.Prices.Of) { PoliceTipOff = tipOff };
        }

        // ------------------------------------------------------------------ H-1 the coin guard

        [Fact]
        public void The_ledger_follows_the_games_own_paths_and_takes_back_a_trainers_coins()
        {
            var l = new CoinLedger();
            Assert.Equal(0f, l.Check(99999f)); // not started: nothing to compare with
            l.GameSet(10f); // the stage
            l.GameAdd(60f); // the doll maker's reward
            l.GameRemove(25f); // a purchase
            Assert.Equal(45f, l.Expected, 3);
            Assert.Equal(0f, l.Check(45f));
            Assert.Equal(0f, l.Check(45.005f)); // float noise is no cheat

            // a trainer writes the counter
            Assert.Equal(99954f, l.Check(99999f), 1);
            Assert.Equal(1, l.Catches);
            Assert.Equal(45f, l.Expected, 3); // the game side sets the counter back to this
            Assert.Equal(0f, l.Check(45f));
            Assert.Equal(99954f, l.TakenBack, 1);

            // a counter below the ledger is followed down (losing coins gains nothing)
            Assert.Equal(0f, l.Check(20f));
            Assert.Equal(20f, l.Expected, 3);
            l.GameRemove(500f); // the game never goes below 0
            Assert.Equal(0f, l.Expected);

            l.Reset();
            Assert.False(l.Started);
            Assert.Equal(0, l.Catches);
            Assert.Equal(0f, l.TakenBack);
        }

        [Fact]
        public void The_ledger_pays_pending_vpn_coins_only_as_far_as_it_saw_them_held_back()
        {
            var l = new CoinLedger();
            l.Start(100f);
            l.GamePending(12f);
            l.GamePending(3f);
            l.GamePendingPaid(15f);
            Assert.Equal(115f, l.Expected, 3);
            Assert.Equal(0f, l.Pending);
            // a pending amount written from outside: only what was held back counts, the rest is taken back by the check
            l.GamePending(5f);
            l.GamePendingPaid(500f);
            Assert.Equal(120f, l.Expected, 3);
            Assert.Equal(495f, l.Check(615f), 1);
            l.GamePendingPaid(0f);
            Assert.Equal(120f, l.Expected, 3);
        }

        [Fact]
        public void A_play_counts_on_the_ledger_not_the_counter()
        {
            var l = new CoinLedger();
            Assert.Equal(999f, l.Trusted(999f)); // not started: the counter
            l.Start(40f);
            Assert.Equal(40f, l.Trusted(999f));
            Assert.Equal(30f, l.Trusted(30f));
            Assert.Equal(0f, l.Trusted(float.NaN));
            var wallet = new AttackWallet(new VersusPrices());
            string why;
            Assert.False(wallet.Reserve(1, DirectorCard.Lucas, l.Trusted(99999f), out why)); // Lucas is 60, the ledger holds 40
            Assert.Contains("needs 60", why);
        }

        [Fact]
        public void The_state_and_the_summary_carry_the_coins_taken_back_and_an_old_state_still_reads()
        {
            VersusStateMsg st = RoundTrip(new VersusStateMsg { Life = VersusLife.Playing, Keys = 3, CoinsTakenBack = 99499.5f, CoinCatches = 2, Settings = new VersusSettings { TipOffPercent = 70 } });
            Assert.Equal(99499.5f, st.CoinsTakenBack);
            Assert.Equal(2, st.CoinCatches);
            Assert.Equal(70, st.Settings.TipOffPercent);

            // a 1.12 state (format 1): no coin fields at the end
            byte[] raw = Codec.Encode(new VersusStateMsg { Life = VersusLife.Playing, Keys = 3, CoinCatches = 5 });
            byte[] old = raw.Take(raw.Length - 6).ToArray();
            old[1] = 1;
            MsgType t;
            var back = Assert.IsType<VersusStateMsg>(Codec.Decode(old, out t));
            Assert.Equal(3, back.Keys);
            Assert.Equal(0, back.CoinCatches);

            var race = new VersusRace(VersusDeath.DeathLoses);
            race.Report(VersusSide.Guest, new VersusEnd { Kind = VersusEndKind.Death, RaceTime = 100 }, 0);
            race.Update(10);
            VersusSummary sum = VersusSummary.Build(race, "H", "G", null, null, null);
            Assert.DoesNotContain("Coins taken back", sum.Lines(VersusSide.Host));
            sum.SetTakenBack(VersusSide.Guest, 500f, 1);
            sum.SetTakenBack(VersusSide.Guest, 400f, 0); // an older count does not replace a newer one
            var msg = RoundTrip(new VersusResultMsg { Summary = sum });
            Assert.Equal(500f, msg.Summary.Guest.CoinsTakenBack);
            Assert.Equal(1, msg.Summary.Guest.CoinCatches);
            Assert.Contains("Coins taken back (not earned): 0 | 500 (1x)", msg.Summary.Lines(VersusSide.Host));
        }

        // ------------------------------------------------------------------ H-2 the police tip-off

        [Fact]
        public void The_tip_off_raises_the_roll_by_the_hosts_share_of_the_rest()
        {
            var s = new VersusSettings();
            Assert.Equal(50, s.TipOffPercent);
            Assert.Equal(0.65f, s.TippedOffChance(0.3f), 3);
            Assert.Equal(1f, s.TippedOffChance(1f), 3);
            Assert.Equal(0.5f, s.TippedOffChance(0f), 3);
            Assert.Equal(0.3f, new VersusSettings { TipOffPercent = 0 }.TippedOffChance(0.3f), 3);
            Assert.Equal(100, new VersusSettings { TipOffPercent = 500 }.Clamped().TipOffPercent);
            Assert.False(new VersusSettings().SameAs(new VersusSettings { TipOffPercent = 60 }));

            // the settings' format 2 ends with the share; a format 1 (protocol 1.12) blob keeps the default
            var ms = new MemoryStream();
            new VersusSettings { TipOffPercent = 80 }.Write(new BinaryWriter(ms));
            byte[] b = ms.ToArray();
            Assert.Equal(80, VersusSettings.Read(new BinaryReader(new MemoryStream(b))).TipOffPercent);
            byte[] v1 = b.Take(b.Length - 1).ToArray();
            v1[0] = 1;
            Assert.Equal(50, VersusSettings.Read(new BinaryReader(new MemoryStream(v1))).TipOffPercent);
        }

        [Fact]
        public void The_tip_off_does_not_need_a_long_trace_and_holds_for_this_trace_only()
        {
            var s = new VersusSettings { OpeningGrace = 0f, Cue = false };
            DirectorRun run = Engine(s);
            var ev = new List<DirectorEvent>();
            byte id;
            // a trace with 40 s left: mode B's cut would refuse ("no trace above 1:00"), the tip-off plays
            Assert.True(run.Play(DirectorCard.Trace, DirectorTrigger.Now, null, Victim(40), 0, ev, out id).Accepted);
            run.Tick(0.1, Victim(40), Ok, ev);
            Assert.True(run.TraceReleased);
            Assert.Equal(DirectorPhase.Fired, ev.Last(e => e.Card == DirectorCard.Trace && e.Phase == DirectorPhase.Fired).Phase);
            // once per trace
            Assert.False(run.Play(DirectorCard.Trace, DirectorTrigger.Now, null, Victim(35), 1, ev, out id).Accepted);
            // the trace counts down: it holds
            run.Tick(5, Victim(35), Ok, ev);
            Assert.True(run.TraceReleased);
            // the roll missed: the game's new window (the time left jumps up) ends the tip-off, the respite begins
            run.Tick(41, Victim(400), Ok, ev);
            Assert.False(run.TraceReleased);
            Assert.True(run.LethalRespiteLeft(41) > 0);

            // going offline ends it too
            DirectorRun off = Engine(s);
            off.Play(DirectorCard.Trace, DirectorTrigger.Now, null, Victim(300), 0, ev, out id);
            off.Tick(0.1, Victim(300), Ok, ev);
            Assert.True(off.TraceReleased);
            DirectorWorld offline = Victim(300);
            offline.Online = false;
            offline.TraceRunning = false;
            off.Tick(2, offline, Ok, ev);
            Assert.False(off.TraceReleased);
            Assert.Contains(ev, e => e.Card == DirectorCard.Trace && e.Phase == DirectorPhase.Survived);

            // mode B keeps its cut: a short trace is refused
            DirectorRun modeB = Engine(s, false);
            Assert.Equal(DirectorReason.NoTrace, modeB.Play(DirectorCard.Trace, DirectorTrigger.Now, null, Victim(40), 0, ev, out id).Reason);
        }

        [Fact]
        public void The_tip_off_line_names_no_trace_cut()
        {
            var e = new DirectorEvent { Card = DirectorCard.Trace, Phase = DirectorPhase.Fired, Trigger = DirectorTrigger.Now };
            Assert.Equal("Rival tipped off the police: the trace's roll is more likely to bring them", VersusAttackLines.Line(e, "Rival", "you"));
            Assert.Equal("Police tip-off", VersusAttackLines.Name(DirectorCard.Trace));
            Assert.Equal("Lucas", VersusAttackLines.Name(DirectorCard.Lucas));
            Assert.DoesNotContain("60 s", VersusAttackLines.Help(DirectorDeck.Get(DirectorCard.Trace)));
        }

        // ------------------------------------------------------------------ M-1 the respites after a knock-out

        [Fact]
        public void After_a_knock_out_the_respites_count_from_the_return()
        {
            var s = new VersusSettings { OpeningGrace = 0f, Cue = false };
            DirectorRun run = Engine(s);
            var ev = new List<DirectorEvent>();
            byte id;
            // a deadly trap armed before the death waits through the knock-out
            Assert.True(run.Play(DirectorCard.Lucas, DirectorTrigger.Outside, null, Victim(), 0, ev, out id).Accepted);
            // a game threat kills the player at 10 s (the mutex is busy, then the knocked-out world reads idle)
            DirectorWorld busy = Victim();
            busy.MutexIdle = false;
            run.Tick(5, busy, Ok, ev);
            DirectorWorld knocked = new DirectorWorld { Live = true, MutexIdle = true, PowerOn = true, KnockedOut = true, DirectorHere = true, PlaceName = "" };
            for (double t = 10; t <= 130; t += 10) run.Tick(t, knocked, Ok, ev);
            // back at 130 s (the out-time and the reload were longer than the 90 s respite)
            run.BackInRace(130);
            Assert.Equal(s.RespiteLethal, run.LethalRespiteLeft(130), 3);
            Assert.Equal(s.RespiteAny, run.AnyRespiteLeft(130), 3);
            DirectorWorld outside = Victim();
            outside.Place = GuardPlace.Hallway8;
            int fired = ev.Count(e => e.Phase == DirectorPhase.Fired);
            run.Tick(131, outside, Ok, ev);
            Assert.Equal(fired, ev.Count(e => e.Phase == DirectorPhase.Fired)); // the trap waits for the respite
            Assert.Equal(DirectorReason.Respite, run.Play(DirectorCard.Cult, DirectorTrigger.Now, null, Victim(), 131, ev, out id).Reason);
            run.Tick(130 + s.RespiteLethal + 1, outside, Ok, ev);
            Assert.Contains(ev, e => e.Card == DirectorCard.Lucas && e.Phase == DirectorPhase.Fired);
        }
    }
}
