using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>A small catalogue on the real default cameras.</summary>
    internal static class TestCatalog
    {
        public static List<AnomalyTarget> Targets()
        {
            return new List<AnomalyTarget>
            {
                new AnomalyTarget("p.chair", TargetKind.Prop, "apartment", "A/Chair", 0.9f, false, 0, 40, 0, "Main room", "Desk"),
                new AnomalyTarget("p.mug", TargetKind.Prop, "apartment", "A/Mug", 0.3f, false, 1, 40, 0, "Desk"),
                new AnomalyTarget("p.sofa", TargetKind.Prop, "apartment", "A/Sofa", 2.0f, true, -5, 40, 0, "Main room"),
                new AnomalyTarget("p.plant", TargetKind.Prop, "lobby", "L/Plant", 0.8f, false, 0, 1, -20, "Lobby", "Lobby wide"),
                new AnomalyTarget("p.trash", TargetKind.Prop, "stairwell", "S/Trash", 0.5f, false, 26, 40, -9, "Stairwell"),
                new AnomalyTarget("d.door5", TargetKind.Door, "hall5", "H5/Door", 2.1f, false, 0, 23, -8, "Hall 5"),
                new AnomalyTarget("l.lobby", TargetKind.Lamp, "lobby", "L/Lamp", 0.3f, false, 0, 3, -20, "Lobby"),
                new AnomalyTarget("l.stair", TargetKind.Lamp, "stairwell", "S/Lamp", 0.3f, false, 26, 42, -9, "Stairwell"),
                new AnomalyTarget("s.apt", TargetKind.Spot, "apartment", "", 0.5f, false, -2, 39.6f, 0, "Main room"),
                new AnomalyTarget("s.lobby1", TargetKind.Spot, "lobby", "", 0.5f, false, 0, 0, -22, "Lobby"),
                new AnomalyTarget("s.lobby2", TargetKind.Spot, "lobby", "", 0.5f, false, 2, 0, -24, "Lobby", "Lobby wide"),
            };
        }

        public static AnomalyCatalog Make() { return new AnomalyCatalog(Targets(), CameraTable.Defaults()); }

        public static AnomalySettings On(AnomalyDifficulty d = AnomalyDifficulty.Normal, bool clear = true, int coins = 0)
        {
            return new AnomalySettings { Variant = OperatorVariant.Anomalies, Difficulty = d, ReportsClear = clear, CoinsPerReport = coins };
        }

        public static AnomalyWorld World(double now)
        {
            return new AnomalyWorld { Now = now, Hour = 11, Minute = 0 };
        }
    }

    public class AnomalyCatalogTests
    {
        [Fact]
        public void The_default_table_is_consistent()
        {
            AnomalyCatalog cat = AnomalyCatalog.Default();
            var cams = new HashSet<string>(cat.CameraNames);
            var keys = new HashSet<string>();
            int props = 0, doors = 0, lamps = 0, spots = 0;
            foreach (AnomalyTarget t in AnomalyProps.Targets())
            {
                Assert.True(keys.Add(t.Key), "duplicate key " + t.Key);
                Assert.NotNull(BuildingModel.Find(t.Area));
                Assert.NotEmpty(t.Cameras);
                foreach (string c in t.Cameras) Assert.True(cams.Contains(c), t.Key + ": unknown camera " + c);
                Assert.DoesNotContain("frontDoor", t.Path); // the main door is never an anomaly (R59)
                if (t.Kind == TargetKind.Lamp) Assert.DoesNotContain(t.Area, new[] { "apartment", "bathroom", "hall8" });
                if (t.Kind == TargetKind.Spot) Assert.Equal(BuildingModel.AreaAt(t.X, t.Y + 0.5f, t.Z).Id, t.Area);
                if (t.Kind == TargetKind.Prop) props++;
                if (t.Kind == TargetKind.Door) doors++;
                if (t.Kind == TargetKind.Lamp) lamps++;
                if (t.Kind == TargetKind.Spot) spots++;
            }
            Assert.True(props >= 60 && doors >= 8 && lamps >= 15 && spots >= 40, props + " props, " + doors + " doors, " + lamps + " lamps, " + spots + " spots");
            // every type has targets in at least two areas on Normal
            PresetRules n = PresetRules.For(AnomalyDifficulty.Normal);
            for (int ti = 1; ti <= 9; ti++)
            {
                var areas = new HashSet<string>();
                foreach (AnomalyTarget t in cat.Targets) if (cat.Allows((AnomalyType)ti, t, n)) areas.Add(t.Area);
                Assert.True(areas.Count >= 2, (AnomalyType)ti + " in " + areas.Count + " areas");
            }
        }
    }

    public class AnomalySettingsTests
    {
        [Fact]
        public void Settings_round_trip_and_lobby_value()
        {
            var s = new AnomalySettings { Variant = OperatorVariant.Anomalies, Difficulty = AnomalyDifficulty.Hard, ReportsClear = false, CoinsPerReport = 25, ShowScore = false };
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            var back = new AnomalySettings();
            back.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
            Assert.True(back.SameAs(s));
            AnomalySettings parsed;
            Assert.True(AnomalySettings.TryParseLobby(s.LobbyVariant, s.LobbyValue, out parsed));
            Assert.True(parsed.SameAs(s));
            Assert.True(AnomalySettings.TryParseLobby("classic", "", out parsed));
            Assert.False(parsed.On);
            Assert.False(AnomalySettings.TryParseLobby("", "", out parsed));
            Assert.Contains("Hard", s.Describe());
        }

        [Fact]
        public void Welcome_carries_the_settings_and_an_old_welcome_still_reads()
        {
            var w = new WelcomeMsg { SessionId = 7, HostName = "H", Mode = ModeId.Operator, Anomalies = TestCatalog.On(AnomalyDifficulty.Calm, false, 12) };
            MsgType t;
            var back = (WelcomeMsg)Codec.Decode(Codec.Encode(w), out t);
            Assert.NotNull(back.Anomalies);
            Assert.True(back.Anomalies.SameAs(w.Anomalies));
            // a protocol 1.4 host wrote the fields up to Resumed only
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            bw.Write((byte)MsgType.Welcome);
            bw.Write(7u);
            bw.Write("tok");
            bw.Write((byte)ModeId.Operator);
            bw.Write((byte)Role.Guest);
            bw.Write("H");
            bw.Write("0.8.0");
            bw.Write(false);
            bw.Write((byte)GamePhase.Title);
            bw.Write(false);
            var old = (WelcomeMsg)Codec.Decode(ms.ToArray(), out t);
            Assert.Null(old.Anomalies);
            Assert.Equal("H", old.HostName);
        }

        [Fact]
        public void The_variant_needs_protocol_1_5_and_classic_stays_at_1_4()
        {
            var ctx = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Operator, Anomalies = true };
            HandshakeDecision d = Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 4 }, ctx);
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject);
            Assert.Contains("Operator + anomalies", d.Detail);
            Assert.Contains("1.5", d.Detail);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 5 }, ctx).Accepted);
            ctx.Anomalies = false;
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 4 }, ctx).Accepted);
            Assert.Equal(5, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, true));
            Assert.Equal(1, ProtocolInfo.RequiredGuestMinor(ModeId.GhostTest, true));
        }

        [Fact]
        public void Lobby_data_announces_the_variant_and_an_old_guest_is_refused()
        {
            var data = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.9.0", "b", ModeId.Operator, "Host", TestCatalog.On(AnomalyDifficulty.Hard, true, 5)))
                data[kv.Key] = kv.Value;
            System.Func<string, string> get = k => data.ContainsKey(k) ? data[k] : "";
            Assert.Equal("anomalies", data["variant"]);
            LobbyCheck ok = LobbyMetadata.Check(get, "0.9.0", "b", ModeId.Operator);
            Assert.True(ok.Ok);
            Assert.True(ok.Anomalies.On);
            Assert.Equal(AnomalyDifficulty.Hard, ok.Anomalies.Difficulty);
            Assert.Equal(5, ok.Anomalies.CoinsPerReport);
            LobbyCheck old = LobbyMetadata.Check(get, "0.8.0", "b", ModeId.Operator, 4);
            Assert.False(old.Ok);
            Assert.Contains("1.5", old.Error);
            // Classic for an older host without the keys
            data.Remove("variant");
            Assert.False(LobbyMetadata.Check(get, "0.9.0", "b", ModeId.Operator).Anomalies.On);
            Assert.True(LobbyMetadata.Check(get, "0.8.0", "b", ModeId.Operator, 4).Ok);
        }
    }

    public class AnomalySchedulerTests
    {
        static AnomalyScheduler Make(AnomalyDifficulty d = AnomalyDifficulty.Normal, int seed = 1)
        {
            return new AnomalyScheduler(PresetRules.For(d), TestCatalog.Make(), seed);
        }

        [Fact]
        public void Presets_have_the_planned_numbers()
        {
            PresetRules calm = PresetRules.For(AnomalyDifficulty.Calm), normal = PresetRules.For(AnomalyDifficulty.Normal), hard = PresetRules.For(AnomalyDifficulty.Hard);
            Assert.Equal(150, calm.Interval(0));
            Assert.Equal(90, calm.Interval(1));
            Assert.Equal(110, normal.Interval(0));
            Assert.Equal(55, normal.Interval(1));
            Assert.Equal(80, hard.Interval(0));
            Assert.Equal(35, hard.Interval(1));
            Assert.Equal(82.5, normal.Interval(0.5), 3);
            Assert.Equal(240, normal.GraceSeconds);
            Assert.Equal(180, hard.GraceSeconds);
            Assert.Equal(new[] { 7f, 6f, 5f }, new[] { calm.DangerLimit, normal.DangerLimit, hard.DangerLimit });
            Assert.Equal(new[] { 45.0, 30.0, 20.0 }, new[] { calm.MinSpacing, normal.MinSpacing, hard.MinSpacing });
            Assert.False(hard.ReferenceView);
            Assert.True(calm.ReferenceView);
            Assert.Equal(EscalationThreat.Blackout, calm.Ladder[0]);
            Assert.Equal(EscalationThreat.Cult, normal.Ladder[0]);
            Assert.Equal(EscalationThreat.Hitman, hard.Ladder[0]);
        }

        [Fact]
        public void Night_fraction_runs_from_10_pm_to_4_am()
        {
            Assert.Equal(0, new AnomalyWorld { Hour = 10, Minute = 0 }.NightFraction);
            Assert.Equal(0.5, new AnomalyWorld { Hour = 13, Minute = 0 }.NightFraction, 3);
            Assert.Equal(1, new AnomalyWorld { Hour = 16, Minute = 0 }.NightFraction);
            Assert.True(new AnomalyWorld { Hour = 16 }.NightOver);
            Assert.False(new AnomalyWorld { Hour = 15, Minute = 59 }.NightOver);
        }

        [Fact]
        public void Nothing_before_the_console_is_on_and_before_the_grace()
        {
            AnomalyScheduler s = Make();
            var active = new List<ActiveAnomaly>();
            AnomalyWorld w = TestCatalog.World(0);
            w.ConsoleOn = false;
            Assert.Null(s.Next(w, active, 1));
            Assert.Equal("the console is not on", s.Blocked(w));
            w.Now = 100;
            w.ConsoleOn = true;
            Assert.Null(s.Next(w, active, 1)); // grace starts now
            w.Now = 100 + 239;
            Assert.Null(s.Next(w, active, 1));
            w.Now = 100 + 240;
            Assert.NotNull(s.Next(w, active, 1));
        }

        [Fact]
        public void Spacing_and_interval_after_a_spawn()
        {
            AnomalyScheduler s = Make();
            var active = new List<ActiveAnomaly>();
            AnomalyWorld w = TestCatalog.World(0);
            s.Observe(w);
            w.Now = 240;
            Assert.NotNull(s.Next(w, active, 1));
            // the next is 0.75-1.25 x the interval (night fraction 1/6 at 11 PM) away, never less than the spacing
            double interval = PresetRules.For(AnomalyDifficulty.Normal).Interval(w.NightFraction);
            Assert.InRange(s.NextAt - 240, interval * 0.75 - 0.01, interval * 1.25 + 0.01);
            w.Now = 240 + 29;
            Assert.NotNull(s.Blocked(w));
        }

        [Fact]
        public void One_per_object_two_per_area_one_camera_fault()
        {
            AnomalyScheduler s = Make();
            AnomalyCatalog cat = TestCatalog.Make();
            var active = new List<ActiveAnomaly>
            {
                Act(1, AnomalyType.Missing, "apartment", "p.chair"),
                Act(2, AnomalyType.Moved, "apartment", "p.mug"),
                Act(3, AnomalyType.CameraFault, "lobby", "cam:Lobby"),
            };
            AnomalyWorld w = TestCatalog.World(0);
            for (int i = 0; i < 300; i++)
            {
                AnomalyInfo a = s.Pick(w, active, 9, true);
                Assert.NotNull(a);
                Assert.NotEqual("apartment", a.Area);
                Assert.NotEqual(AnomalyType.CameraFault, a.Type);
            }
        }

        static ActiveAnomaly Act(uint id, AnomalyType t, string area, string target)
        {
            return new ActiveAnomaly { Info = new AnomalyInfo { Id = id, Type = t, Area = area, Target = target }, Acked = true };
        }

        [Fact]
        public void The_same_object_waits_ten_minutes()
        {
            AnomalyScheduler s = Make();
            AnomalyWorld w = TestCatalog.World(1000);
            var active = new List<ActiveAnomaly>();
            foreach (AnomalyTarget t in TestCatalog.Make().Targets) if (t.Key != "p.chair") s.Used(t.Key, 1000);
            // only the chair is free; once used it is blocked for 600 s
            Assert.Equal("p.chair", s.Pick(w, active, 1, true).Target);
            s.Used("p.chair", 1000);
            Assert.Null(s.Pick(w, active, 1, true));
            w.Now = 1000 + 600;
            Assert.NotNull(s.Pick(w, active, 1, true));
        }

        [Fact]
        public void No_spawn_while_a_threat_runs_and_for_60_s_after()
        {
            AnomalyScheduler s = Make();
            var active = new List<ActiveAnomaly>();
            AnomalyWorld w = TestCatalog.World(0);
            s.Observe(w);
            w.Now = 300;
            w.ThreatRunning = true;
            Assert.Null(s.Next(w, active, 1));
            Assert.Equal("a threat runs", s.Blocked(w));
            w.Now = 400;
            w.ThreatRunning = false;
            Assert.Null(s.Next(w, active, 1));
            w.Now = 459;
            Assert.Null(s.Next(w, active, 1));
            w.Now = 460;
            Assert.NotNull(s.Next(w, active, 1));
        }

        [Fact]
        public void Stops_at_4_am_and_when_the_night_is_over()
        {
            AnomalyScheduler s = Make();
            AnomalyWorld w = TestCatalog.World(0);
            s.Observe(w);
            w.Now = 1000;
            w.Hour = 16;
            Assert.Equal("4 AM", s.Blocked(w));
            w.Hour = 12;
            w.Locked = true;
            Assert.Equal("the night is over", s.Blocked(w));
        }

        [Fact]
        public void No_spawn_where_every_camera_lost_its_signal()
        {
            AnomalyScheduler s = Make();
            AnomalyWorld w = TestCatalog.World(0);
            w.PowerOn = false; // the apartment's breaker cameras show no signal
            var active = new List<ActiveAnomaly>();
            for (int i = 0; i < 300; i++)
            {
                AnomalyInfo a = s.Pick(w, active, 1, true);
                Assert.NotEqual("apartment", a.Area);
                if (a.Type == AnomalyType.CameraFault)
                {
                    Assert.NotEqual(CameraPower.Breaker, TestCatalog.Make().PowerOf(a.Target.Substring(4)));
                    if (a.Variant == AnomalyVariant.FaultWrongRoom) Assert.NotEqual(CameraPower.Breaker, TestCatalog.Make().PowerOf(a.Extra));
                }
            }
        }

        [Fact]
        public void Colour_only_where_lit_and_figures_never_beside_a_threat_or_the_hacker()
        {
            AnomalyScheduler s = Make();
            AnomalyWorld w = TestCatalog.World(0);
            w.AreaLit = area => area != "lobby";
            w.FigureBlocked = area => area == "apartment";
            var active = new List<ActiveAnomaly>();
            for (int i = 0; i < 600; i++)
            {
                AnomalyInfo a = s.Pick(w, active, 1, true);
                if (a.Type == AnomalyType.Changed) Assert.NotEqual("lobby", a.Area);
                if (a.Type == AnomalyType.Changed) Assert.NotEqual("stairwell", a.Area); // a night area
                if (a.Type == AnomalyType.Light && a.Variant != AnomalyVariant.LightDead) Assert.Equal("never", a.Area);
                if (a.Type == AnomalyType.Figure) Assert.NotEqual("apartment", a.Area);
            }
        }

        [Fact]
        public void Doors_only_when_closed()
        {
            AnomalyScheduler s = Make();
            AnomalyWorld w = TestCatalog.World(0);
            w.DoorClosed = key => key != "d.door5";
            var active = new List<ActiveAnomaly>();
            for (int i = 0; i < 300; i++) Assert.NotEqual(AnomalyType.Door, s.Pick(w, active, 1, true).Type);
        }

        [Fact]
        public void Calm_never_uses_the_big_strange_or_small_props()
        {
            AnomalyScheduler s = Make(AnomalyDifficulty.Calm);
            AnomalyWorld w = TestCatalog.World(0);
            var active = new List<ActiveAnomaly>();
            for (int i = 0; i < 600; i++)
            {
                AnomalyInfo a = s.Pick(w, active, 1, true);
                if (a.Type == AnomalyType.Strange) Assert.NotEqual(AnomalyVariant.StrangeBig, a.Variant);
                if (a.Type == AnomalyType.Missing || a.Type == AnomalyType.Changed) Assert.NotEqual("p.mug", a.Target);
                if (a.Type == AnomalyType.Moved || a.Type == AnomalyType.Strange || a.Type == AnomalyType.Extra) Assert.NotEqual("p.sofa", a.Target); // batched
            }
        }

        [Fact]
        public void No_type_takes_more_than_a_quarter()
        {
            AnomalyScheduler s = Make();
            var active = new List<ActiveAnomaly>();
            AnomalyWorld w = TestCatalog.World(0);
            for (int i = 0; i < 12; i++)
            {
                AnomalyInfo a = s.Pick(w, active, (uint)i, false);
                Assert.NotNull(a);
                s.Spawned(a, w.Now);
                s.Used(a.Target, -10000); // not blocked for the next pick
            }
            for (int t = 1; t <= 9; t++) Assert.True(s.TypeCount((AnomalyType)t) <= 3, (AnomalyType)t + " " + s.TypeCount((AnomalyType)t));
        }

        [Fact]
        public void The_same_seed_gives_the_same_night()
        {
            List<string> a = Night(42), b = Night(42), c = Night(43);
            Assert.Equal(a, b);
            Assert.NotEqual(a, c);
        }

        static List<string> Night(int seed)
        {
            var run = new AnomalyRun(TestCatalog.On(), TestCatalog.Make(), seed);
            var ev = new List<AnomalyEvent>();
            var log = new List<string>();
            for (double t = 0; t < 3600; t += 1)
            {
                AnomalyWorld w = TestCatalog.World(t);
                w.Hour = 10 + (int)(t / 600);
                ev.Clear();
                run.Tick(w, ev);
                foreach (AnomalyEvent e in ev)
                    if (e.IsSpawn)
                    {
                        log.Add(t + ":" + e.Spawn.Type + ":" + e.Spawn.Target + ":" + e.Spawn.Variant);
                        run.Ack(e.Spawn.Id, AckKind.Rendered, t, ev);
                    }
            }
            Assert.True(log.Count >= 6, "only " + log.Count + " spawns in an hour"); // nothing is cleared here: the caps stop it
            return log;
        }
    }

    public class AnomalyRunTests
    {
        static AnomalyRun Run(AnomalySettings s = null) { return new AnomalyRun(s ?? TestCatalog.On(), TestCatalog.Make(), 5); }

        static uint Spawn(AnomalyRun run, AnomalyType t, string target, double now, bool ack = true, byte variant = 0, string extra = "")
        {
            var ev = new List<AnomalyEvent>();
            AnomalyInfo a = run.Force(t, variant, target, extra, 1, now, ev);
            if (ack) run.Ack(a.Id, AckKind.Rendered, now, ev);
            return a.Id;
        }

        static AnomalyReportMsg Rep(AnomalyType t, string area, string camera = "")
        {
            return new AnomalyReportMsg { Kind = t, Area = area, Camera = camera };
        }

        [Fact]
        public void Spawn_now_skips_the_timing_but_keeps_the_rules()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            AnomalyWorld w = TestCatalog.World(1);
            run.Tick(w, ev); // the console just came on: the grace period runs, nothing is due
            Assert.Empty(ev);
            AnomalyInfo a = run.SpawnNow(w, ev);
            Assert.NotNull(a);
            AnomalyEvent e = Assert.Single(ev);
            Assert.True(e.IsSpawn);
            Assert.Same(a, e.Spawn);
            Assert.Single(run.Active);
            Assert.Equal(1, run.Scheduler.Total);

            // a second one at once is another object (one anomaly per object)
            ev.Clear();
            AnomalyInfo b = run.SpawnNow(w, ev);
            Assert.NotNull(b);
            Assert.NotEqual(a.Id, b.Id);
            Assert.NotEqual(a.Target, b.Target);
        }

        [Fact]
        public void Spawn_now_returns_null_when_nothing_fits()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            AnomalyWorld w = TestCatalog.World(1);
            for (int i = 0; i < 200; i++)
                if (run.SpawnNow(w, ev) == null) break;
            int n = run.Active.Count;
            ev.Clear();
            Assert.Null(run.SpawnNow(w, ev));
            Assert.Empty(ev);
            Assert.Equal(n, run.Active.Count);
        }

        [Fact]
        public void A_failed_or_missing_acknowledgement_voids_the_spawn()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            uint a = Spawn(run, AnomalyType.Missing, "p.chair", 0, false);
            uint b = Spawn(run, AnomalyType.Missing, "p.plant", 0, false);
            run.Ack(a, AckKind.Failed, 1, ev);
            Assert.Equal(ClearCause.Void, Assert.Single(ev).Cause);
            ev.Clear();
            AnomalyWorld w = TestCatalog.World(5.1);
            w.ConsoleOn = false;
            run.Tick(w, ev);
            Assert.Contains(ev, e => e.ClearId == b && e.Cause == ClearCause.Void);
            Assert.Equal(0, run.Stats.Spawned);
            Assert.Equal(2, run.Voided);
        }

        [Fact]
        public void A_door_anomaly_ends_void_when_the_real_door_opens()
        {
            AnomalyRun run = Run();
            uint id = Spawn(run, AnomalyType.Door, "d.door5", 0);
            var ev = new List<AnomalyEvent>();
            AnomalyWorld w = TestCatalog.World(2);
            w.ConsoleOn = false;
            w.DoorClosed = k => false;
            run.Tick(w, ev);
            Assert.Contains(ev, e => e.ClearId == id && e.Cause == ClearCause.Void);
            Assert.Equal(0, run.Stats.Missed);
        }

        [Fact]
        public void A_correct_report_clears_and_scores()
        {
            AnomalyRun run = Run();
            uint id = Spawn(run, AnomalyType.Missing, "p.chair", 0);
            var ev = new List<AnomalyEvent>();
            ReportVerdict v = run.Report(Rep(AnomalyType.Missing, "apartment", "Main room"), true, 10, ev);
            Assert.Equal(ReportOutcome.Correct, v.Outcome);
            Assert.Equal(id, v.Match.Info.Id);
            Assert.Contains(ev, e => e.ClearId == id && e.Cause == ClearCause.Cleared);
            Assert.Empty(run.Active);
            Assert.Equal(1, run.Stats.Found);
        }

        [Fact]
        public void The_camera_that_sees_it_counts_even_from_another_area()
        {
            AnomalyRun run = Run();
            Spawn(run, AnomalyType.Missing, "p.plant", 0);
            var ev = new List<AnomalyEvent>();
            Assert.Equal(ReportOutcome.Correct, run.Report(Rep(AnomalyType.Missing, "hall1", "Lobby wide"), true, 2, ev).Outcome);
        }

        [Fact]
        public void Wrong_type_or_nothing_there_locks_for_30_s_without_extension()
        {
            AnomalyRun run = Run();
            Spawn(run, AnomalyType.Missing, "p.chair", 0);
            var ev = new List<AnomalyEvent>();
            ReportVerdict v = run.Report(Rep(AnomalyType.Moved, "apartment", "Main room"), true, 10, ev);
            Assert.Equal(ReportOutcome.Wrong, v.Outcome);
            Assert.Equal(30f, v.LockSeconds);
            v = run.Report(Rep(AnomalyType.Missing, "apartment", "Main room"), true, 20, ev);
            Assert.Equal(ReportOutcome.Locked, v.Outcome);
            Assert.Equal(20f, v.LockSeconds, 3);
            Assert.Equal(40, run.Validator.LockUntil, 3); // not extended
            Assert.Equal(ReportOutcome.Correct, run.Report(Rep(AnomalyType.Missing, "apartment", "Main room"), true, 40.01, ev).Outcome);
            Assert.Equal(1, run.Stats.FalseReports);
            Assert.Equal(ReportOutcome.Wrong, run.Report(Rep(AnomalyType.Missing, "lobby", "Lobby"), true, 80, ev).Outcome);
        }

        [Fact]
        public void A_report_for_an_anomaly_already_cleared_is_wrong()
        {
            AnomalyRun run = Run();
            Spawn(run, AnomalyType.Missing, "p.chair", 0);
            var ev = new List<AnomalyEvent>();
            run.Report(Rep(AnomalyType.Missing, "apartment"), true, 10, ev);
            Assert.Equal(ReportOutcome.Wrong, run.Report(Rep(AnomalyType.Missing, "apartment"), true, 12, ev).Outcome);
        }

        [Fact]
        public void One_report_in_flight_and_the_refusals()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            Spawn(run, AnomalyType.Missing, "p.chair", 0);
            Spawn(run, AnomalyType.Missing, "p.plant", 0);
            Assert.Equal(ReportOutcome.Correct, run.Report(Rep(AnomalyType.Missing, "apartment"), true, 10, ev).Outcome);
            Assert.Equal(ReportOutcome.Busy, run.Report(Rep(AnomalyType.Missing, "lobby"), true, 10.5, ev).Outcome);
            Assert.Equal(ReportOutcome.NotLive, run.Report(Rep(AnomalyType.Missing, "lobby"), false, 12, ev).Outcome);
            Assert.Equal(ReportOutcome.Invalid, run.Report(Rep((AnomalyType)42, "lobby"), true, 13, ev).Outcome);
            Assert.Equal(ReportOutcome.Invalid, run.Report(Rep(AnomalyType.Missing, "nowhere"), true, 14, ev).Outcome);
            var off = new AnomalyRun(new AnomalySettings(), TestCatalog.Make(), 1);
            Assert.Equal(ReportOutcome.Disabled, off.Report(Rep(AnomalyType.Missing, "lobby"), true, 1, ev).Outcome);
        }

        [Fact]
        public void Camera_faults_need_the_camera_and_figures_their_area()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            Spawn(run, AnomalyType.CameraFault, "cam:Lobby", 0);
            Spawn(run, AnomalyType.Figure, "s.lobby2", 0);
            Assert.Equal(ReportOutcome.Wrong, run.Report(Rep(AnomalyType.CameraFault, "lobby", "Lobby wide"), true, 1, ev).Outcome);
            run.Validator.Reset();
            Assert.Equal(ReportOutcome.Correct, run.Report(Rep(AnomalyType.CameraFault, "lobby", "Lobby"), true, 2, ev).Outcome);
            Assert.Equal(ReportOutcome.Correct, run.Report(Rep(AnomalyType.Figure, "lobby", ""), true, 4, ev).Outcome);
        }

        [Fact]
        public void Switch_1_off_confirms_without_a_lock_and_false_alarms_weigh_half_for_60_s()
        {
            AnomalyRun run = Run(TestCatalog.On(AnomalyDifficulty.Normal, false));
            uint id = Spawn(run, AnomalyType.Missing, "p.chair", 0);
            var ev = new List<AnomalyEvent>();
            ReportVerdict v = run.Report(Rep(AnomalyType.Missing, "apartment"), true, 10, ev);
            Assert.Equal(ReportOutcome.Confirmed, v.Outcome);
            Assert.Empty(ev);
            Assert.True(run.Find(id).Reported);
            Assert.Equal(ReportOutcome.Already, run.Report(Rep(AnomalyType.Missing, "apartment"), true, 12, ev).Outcome);
            v = run.Report(Rep(AnomalyType.Door, "lobby"), true, 14, ev);
            Assert.Equal(ReportOutcome.Wrong, v.Outcome);
            Assert.Equal(0f, v.LockSeconds);
            Assert.False(run.Validator.LockedAt(15));
            AnomalyWorld w = TestCatalog.World(15);
            w.ConsoleOn = false;
            run.Tick(w, ev);
            Assert.Equal(0.5f, run.Danger.Weight, 3); // the reported chair weighs 0
            w.Now = 74.1;
            run.Tick(w, ev);
            Assert.Equal(0f, run.Danger.Weight, 3);
            // the reported anomaly fades 180 s after the report
            w.Now = 191;
            ev.Clear();
            run.Tick(w, ev);
            Assert.Contains(ev, e => e.ClearId == id && e.Cause == ClearCause.Faded);
            Assert.Equal(0, run.Stats.Missed);
        }

        [Fact]
        public void An_escalation_clears_everything_as_missed_and_keeps_the_stats_and_the_lock()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            Spawn(run, AnomalyType.Missing, "p.chair", 0);
            Spawn(run, AnomalyType.Missing, "p.plant", 0);
            Spawn(run, AnomalyType.Missing, "p.trash", 0);
            run.Report(Rep(AnomalyType.Missing, "apartment"), true, 5, ev);
            run.Report(Rep(AnomalyType.Door, "hall3"), true, 7, ev); // wrong: locked to 37
            ev.Clear();
            run.Escalated(10, ev);
            Assert.Equal(2, ev.Count);
            Assert.All(ev, e => Assert.Equal(ClearCause.Reset, e.Cause));
            Assert.Empty(run.Active);
            Assert.Equal(0f, run.Danger.Value);
            Assert.Equal(2, run.Stats.Missed);
            Assert.Equal(1, run.Stats.Found);
            Assert.Equal(1, run.Stats.Escalations);
            Assert.True(run.Validator.LockedAt(20));
            Assert.True(run.Planner.CoolingDown(10 + 479));
        }

        [Fact]
        public void The_end_of_the_run_counts_the_rest_as_missed()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            Spawn(run, AnomalyType.Missing, "p.chair", 0);
            Spawn(run, AnomalyType.Missing, "p.plant", 0, false); // never acknowledged: void, not missed
            ScoreCard c = run.End("THE HACKER IS DEAD", 100, ev);
            Assert.Equal(1, c.Missed);
            Assert.Equal(1, c.Spawned);
            Assert.Equal("THE HACKER IS DEAD", c.Reason);
        }

        [Fact]
        public void The_snapshot_restores_the_anomalies_the_lock_and_the_meter()
        {
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            Spawn(run, AnomalyType.Missing, "p.chair", 0);
            run.Report(Rep(AnomalyType.Door, "hall3"), true, 5, ev);
            AnomalyWorld w = TestCatalog.World(6);
            w.ConsoleOn = false;
            run.Tick(w, ev);
            AnomalySnapshotMsg m = run.Snapshot(10);
            Assert.Single(m.Active);
            Assert.Equal(25f, m.LockSeconds, 3);
            Assert.True(m.Settings.On);
            var board = new AnomalyBoard();
            board.ApplySnapshot(m, 1000);
            Assert.Equal(1, board.Count);
            Assert.True(board.Locked(1024));
            Assert.False(board.Locked(1025.1));
        }

        [Fact]
        public void The_run_clock_stands_still_while_not_running()
        {
            var c = new RunClock(100);
            Assert.Equal(100, c.Advance(5, true)); // the first running frame only starts counting
            Assert.Equal(102, c.Advance(7, true));
            Assert.Equal(102, c.Advance(8, false)); // paused
            Assert.Equal(102, c.Advance(500, false));
            Assert.Equal(102, c.Advance(501, true)); // the paused stretch is never counted
            Assert.Equal(103.5, c.Advance(502.5, true));
            Assert.Equal(103.5, c.Advance(502, true)); // never backwards
        }

        [Fact]
        public void A_paused_stretch_neither_ages_nor_times_out_nor_unlocks()
        {
            // review anomalies M-1: the host's pause (or a lost guest) stops the run's clock
            AnomalyRun run = Run();
            var ev = new List<AnomalyEvent>();
            var clock = new RunClock(0);
            clock.Advance(0, true);
            uint seen = Spawn(run, AnomalyType.Missing, "p.plant", clock.Now);
            uint unacked = Spawn(run, AnomalyType.Missing, "p.chair", clock.Now, false);
            run.Report(Rep(AnomalyType.Door, "hall3"), true, clock.Now, ev); // a wrong report: the 30 s lock
            AnomalyWorld w = TestCatalog.World(0);
            w.ConsoleOn = false;
            for (int real = 1; real <= 3; real++)
            {
                w.Now = clock.Advance(real, true);
                run.Tick(w, ev);
            }
            for (int real = 4; real <= 900; real += 10) clock.Advance(real, false); // fifteen minutes in the pause menu
            w.Now = clock.Advance(901, true);
            run.Tick(w, ev);
            Assert.Equal(3, w.Now, 3);
            Assert.NotNull(run.Find(unacked)); // 3 s of run time: the acknowledgement may still come
            Assert.Equal(2, run.Find(seen).VisibleAge, 3); // the meter counts from its first tick (run time 1)
            Assert.Equal(27, run.Validator.LockLeft(w.Now), 3);
            Assert.True(run.Danger.Value < 0.5f);
        }
    }

    public class DangerTests
    {
        static ActiveAnomaly A(AnomalyType t, string area, string cam, byte variant = 0)
        {
            return new ActiveAnomaly { Info = new AnomalyInfo { Type = t, Area = area, Variant = variant }, Cameras = new[] { cam }, Acked = true };
        }

        [Fact]
        public void Weight_grows_from_1_to_2_over_120_s_of_visible_time()
        {
            var d = new DangerMeter(6);
            var list = new List<ActiveAnomaly> { A(AnomalyType.Missing, "lobby", "Lobby") };
            AnomalyCatalog cat = TestCatalog.Make();
            AnomalyWorld w = TestCatalog.World(0);
            d.Tick(list, w, cat);
            Assert.Equal(1f, d.Weight, 3);
            for (int i = 1; i <= 60; i++)
            {
                w.Now = i;
                d.Tick(list, w, cat);
            }
            Assert.Equal(1.5f, d.Weight, 2);
            for (int i = 61; i <= 200; i++)
            {
                w.Now = i;
                d.Tick(list, w, cat);
            }
            Assert.Equal(2f, d.Weight, 3);
            Assert.Equal(2f / 6f, d.Value, 3);
        }

        [Fact]
        public void Hidden_and_reported_weigh_nothing_and_threats_stop_the_clock()
        {
            var d = new DangerMeter(6);
            AnomalyCatalog cat = TestCatalog.Make();
            ActiveAnomaly apt = A(AnomalyType.Missing, "apartment", "Main room");
            ActiveAnomaly colour = A(AnomalyType.Changed, "lobby", "Lobby");
            ActiveAnomaly rep = A(AnomalyType.Missing, "lobby", "Lobby");
            rep.Reported = true;
            var list = new List<ActiveAnomaly> { apt, colour, rep };
            AnomalyWorld w = TestCatalog.World(0);
            w.PowerOn = false; // the breaker camera has no picture
            w.AreaLit = a => a != "lobby"; // colour is invisible in the dark (IR)
            d.Tick(list, w, cat);
            w.Now = 50;
            d.Tick(list, w, cat);
            Assert.Equal(0f, d.Weight);
            Assert.Equal(0, apt.VisibleAge);
            w.PowerOn = true;
            w.ThreatRunning = true;
            w.Now = 52;
            d.Tick(list, w, cat);
            w.Now = 100;
            d.Tick(list, w, cat);
            Assert.Equal(1f, d.Weight, 3); // the apartment anomaly is visible but its age stood still
            Assert.Equal(0, apt.VisibleAge);
        }

        [Fact]
        public void Stages_with_hysteresis()
        {
            Assert.Equal(DangerStage.Calm, DangerMeter.StageFor(0.49f, DangerStage.Calm));
            Assert.Equal(DangerStage.Warning, DangerMeter.StageFor(0.5f, DangerStage.Calm));
            Assert.Equal(DangerStage.High, DangerMeter.StageFor(0.8f, DangerStage.Warning));
            Assert.Equal(DangerStage.Limit, DangerMeter.StageFor(1.0f, DangerStage.High));
            Assert.Equal(DangerStage.Warning, DangerMeter.StageFor(0.47f, DangerStage.Warning));
            Assert.Equal(DangerStage.Calm, DangerMeter.StageFor(0.44f, DangerStage.Warning));
            Assert.Equal(DangerStage.High, DangerMeter.StageFor(0.72f, DangerStage.High));
            Assert.Equal(DangerStage.Warning, DangerMeter.StageFor(0.69f, DangerStage.High));
            Assert.Equal(DangerStage.Limit, DangerMeter.StageFor(0.96f, DangerStage.Limit));
            Assert.Equal(DangerStage.Warning, DangerMeter.StageFor(0.6f, DangerStage.Limit));
        }

        [Fact]
        public void Six_new_anomalies_reach_the_normal_limit()
        {
            var d = new DangerMeter(PresetRules.For(AnomalyDifficulty.Normal).DangerLimit);
            var list = new List<ActiveAnomaly>();
            for (int i = 0; i < 6; i++) list.Add(A(AnomalyType.Missing, "lobby", "Lobby"));
            d.Tick(list, TestCatalog.World(0), TestCatalog.Make());
            Assert.Equal(DangerStage.Limit, d.Stage);
        }
    }

    public class EscalationTests
    {
        static ThreatGates Open()
        {
            return new ThreatGates { Live = true, MutexIdle = true, PowerOn = true, ThreatsActivated = true, CultSpawnHere = true, OpenForHacks = true, AtComputer = true, Online = true };
        }

        [Fact]
        public void The_ladder_fires_its_first_open_entry()
        {
            var p = new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Normal).Ladder);
            Assert.Equal(EscalationThreat.Cult, p.Tick(0, true, Open()));
            ThreatGates g = Open();
            g.CultSpawnHere = false;
            Assert.Equal(EscalationThreat.Blackout, p.Tick(0, true, g));
            Assert.Equal(EscalationThreat.Hitman, new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Hard).Ladder).Tick(0, true, Open()));
            Assert.Equal(EscalationThreat.Blackout, new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Calm).Ladder).Tick(0, true, Open()));
        }

        [Fact]
        public void Lethal_threats_only_after_the_game_activated_its_threats()
        {
            var p = new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Hard).Ladder);
            ThreatGates g = Open();
            g.ThreatsActivated = false;
            Assert.Equal(EscalationThreat.Blackout, p.Tick(0, true, g));
            Assert.False(g.Pass(EscalationThreat.Cult));
            Assert.False(g.Pass(EscalationThreat.Hitman));
        }

        [Fact]
        public void Common_gates()
        {
            ThreatGates g = Open();
            Assert.True(g.Pass(EscalationThreat.Hack));
            g.AtComputer = false;
            Assert.False(g.Pass(EscalationThreat.Hack));
            g = Open();
            g.MutexIdle = false;
            Assert.False(g.Pass(EscalationThreat.Blackout));
            g = Open();
            g.BeingHacked = true;
            Assert.False(g.Pass(EscalationThreat.Blackout));
            g = Open();
            g.LockedOut = true;
            Assert.False(g.Pass(EscalationThreat.Blackout));
            g = Open();
            g.Locked = true;
            Assert.False(g.Pass(EscalationThreat.Hitman));
        }

        [Fact]
        public void Retry_every_5_s_then_hold_and_fire_when_a_gate_opens()
        {
            var p = new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Normal).Ladder);
            var closed = new ThreatGates { Live = true, MutexIdle = false };
            Assert.Equal(EscalationThreat.None, p.Tick(0, true, closed));
            Assert.False(p.Holding);
            Assert.Equal(EscalationThreat.None, p.Tick(2, true, Open())); // waits for the retry
            Assert.Equal(EscalationThreat.Cult, p.Tick(5, true, Open()));
            for (double t = 5; t <= 70; t += 5) p.Tick(t, true, closed);
            Assert.True(p.Holding);
            Assert.Equal(EscalationThreat.Cult, p.Tick(70.6, true, Open()));
            p.Done(70.6);
            Assert.False(p.Holding);
            Assert.Equal(1, p.Fired);
        }

        [Fact]
        public void Eight_minutes_between_two_escalations()
        {
            var p = new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Normal).Ladder);
            Assert.Equal(EscalationThreat.Cult, p.Tick(0, true, Open()));
            p.Done(0);
            Assert.Equal(EscalationThreat.None, p.Tick(100, true, Open()));
            Assert.True(p.Holding);
            Assert.Equal(EscalationThreat.None, p.Tick(479, true, Open()));
            Assert.Equal(EscalationThreat.Cult, p.Tick(480, true, Open()));
            p.ClearCooldown();
            Assert.False(p.CoolingDown(481));
        }

        [Fact]
        public void Below_the_limit_nothing_happens()
        {
            var p = new EscalationPlanner(PresetRules.For(AnomalyDifficulty.Normal).Ladder);
            Assert.Equal(EscalationThreat.None, p.Tick(0, false, Open()));
            Assert.False(p.Holding);
        }
    }

    public class AnomalyScoreTests
    {
        [Fact]
        public void Points_speed_bonus_grade_and_floor()
        {
            var s = new AnomalyStats();
            s.OnSpawned();
            s.OnSpawned();
            s.OnFound(0);   // 100 + 50
            s.OnFound(60);  // 100 + 25
            Assert.Equal(275, s.Points);
            Assert.Equal(300, s.Best);
            Assert.Equal("S", s.Grade);
            s.OnFalseReport();
            Assert.Equal(235, s.Points);
            Assert.Equal("A", s.Grade);
            s.OnMissed();
            Assert.Equal(175, s.Points);
            Assert.Equal(450, s.Best);
            Assert.Equal("C", s.Grade);
            s.OnEscalation();
            Assert.Equal(25, s.Points);
            Assert.Equal("D", s.Grade);
            s.OnEscalation();
            Assert.Equal(0, s.Points); // floor
            Assert.Equal(30, s.AverageSeconds, 3);
            Assert.Equal(60, s.SlowestSeconds, 3);
            Assert.Equal("-", AnomalyStats.GradeFor(0, 0));
            var a = new AnomalyStats();
            a.OnFound(200);
            Assert.Equal(100, a.Points); // no speed bonus after 120 s
        }

        [Fact]
        public void Coins_only_with_switch_2_for_correct_reports_while_live()
        {
            AnomalySettings s = TestCatalog.On(AnomalyDifficulty.Normal, true, 10);
            Assert.Equal(10, AnomalyRewards.CoinsFor(s, ReportOutcome.Correct, true, false));
            Assert.Equal(10, AnomalyRewards.CoinsFor(s, ReportOutcome.Confirmed, true, false));
            Assert.Equal(0, AnomalyRewards.CoinsFor(s, ReportOutcome.Wrong, true, false));
            Assert.Equal(0, AnomalyRewards.CoinsFor(s, ReportOutcome.Correct, false, false));
            Assert.Equal(0, AnomalyRewards.CoinsFor(s, ReportOutcome.Correct, true, true));
            s.CoinsPerReport = 0;
            Assert.Equal(0, AnomalyRewards.CoinsFor(s, ReportOutcome.Correct, true, false));
            s.CoinsPerReport = 99;
            Assert.Equal(50, AnomalyRewards.CoinsFor(s, ReportOutcome.Correct, true, false));
        }
    }

    public class AnomalyBoardTests
    {
        [Fact]
        public void Card_flow_one_report_in_flight_and_the_lock()
        {
            var b = new AnomalyBoard { Settings = TestCatalog.On() };
            Assert.True(b.Open(2, "Bathroom", "bathroom", 0));
            Assert.False(b.CanSend(0));
            b.PickType(AnomalyType.Door);
            AnomalyReportMsg r = b.Send(0.1);
            Assert.NotNull(r);
            Assert.Equal("Bathroom", r.Camera);
            Assert.Null(b.Send(0.2));
            Assert.Equal(CardState.Sent, b.Card);
            b.ApplyResult(new AnomalyReportResultMsg { ReportId = r.ReportId, Outcome = ReportOutcome.Wrong, LockSeconds = 30 }, 0.3);
            Assert.Equal(CardState.Verifying, b.Card);
            b.Tick(1.9);
            Assert.Equal(CardState.Result, b.Card);
            b.Tick(4.5);
            Assert.Equal(CardState.Closed, b.Card);
            Assert.True(b.Locked(10));
            Assert.False(b.Open(0, "Main room", "apartment", 10));
            Assert.Equal("LOCKED 0:21", AnomalyBoard.LockText(b.LockLeft(10)));
            Assert.True(b.Open(0, "Main room", "apartment", 30.4));
            b.PickArea("lobby");
            Assert.Equal(-1, b.CardCamera);
            b.PickType(AnomalyType.Figure);
            Assert.Equal("", b.Send(31).Camera);
        }

        [Fact]
        public void The_lock_waits_while_the_host_is_paused()
        {
            var b = new AnomalyBoard { Settings = TestCatalog.On() };
            b.ApplyResult(new AnomalyReportResultMsg { ReportId = 1, Outcome = ReportOutcome.Wrong, LockSeconds = 30 }, 0);
            b.HoldLock(10, 100); // the host's clock stood still for 100 s
            Assert.Equal(20, b.LockLeft(110), 3);
            b.HoldLock(110, 5);
            Assert.False(b.Locked(136));
            b.HoldLock(136, 50); // not locked: nothing to hold
            Assert.False(b.Locked(136));
        }

        [Fact]
        public void Spawns_clears_meter_and_score()
        {
            var b = new AnomalyBoard { Settings = TestCatalog.On() };
            b.ApplySpawn(new AnomalyInfo { Id = 3, Type = AnomalyType.Light, Area = "lobby", Target = "l.lobby" });
            b.ApplySpawn(new AnomalyInfo { Id = 4, Type = AnomalyType.Missing, Area = "lobby", Target = "p.plant" });
            Assert.Equal(2, b.Count);
            Assert.NotNull(b.ApplyClear(3, ClearCause.Cleared));
            Assert.Null(b.ApplyClear(3, ClearCause.Cleared));
            b.ApplyDanger(new DangerStateMsg { Meter = 0.62f, Stage = DangerStage.Warning });
            Assert.Equal(38, b.IntegrityPercent);
            b.ApplyScore(new ScoreCard { Points = 300, Grade = "A" });
            b.Reset();
            Assert.Equal(0, b.Count);
            Assert.Equal("A", b.LastRunScore.Grade);
        }

        [Fact]
        public void Off_means_no_card()
        {
            var b = new AnomalyBoard();
            Assert.False(b.Open(0, "Main room", "apartment", 0));
        }
    }

    public class AnomalyCodecTests
    {
        static T RoundTrip<T>(IMessage m) where T : class, IMessage
        {
            MsgType t;
            IMessage back = Codec.Decode(Codec.Encode(m), out t);
            Assert.Equal(m.Type, t);
            return Assert.IsType<T>(back);
        }

        internal static AnomalyInfo Info(uint id)
        {
            return new AnomalyInfo { Id = id, Type = AnomalyType.CameraFault, Variant = AnomalyVariant.FaultWrongRoom, Area = "lobby", Target = "cam:Lobby", Extra = "Hall 5", Seed = -12345, SpawnedAt = 321.5f, Reported = true };
        }

        [Fact]
        public void Every_message_round_trips()
        {
            AnomalyInfo a = RoundTrip<AnomalySpawnMsg>(new AnomalySpawnMsg { Info = Info(9) }).Info;
            Assert.Equal(9u, a.Id);
            Assert.Equal(AnomalyType.CameraFault, a.Type);
            Assert.Equal("Hall 5", a.Extra);
            Assert.Equal(-12345, a.Seed);
            Assert.True(a.Reported);
            AnomalyClearMsg c = RoundTrip<AnomalyClearMsg>(new AnomalyClearMsg { Id = 4, Cause = ClearCause.Reset });
            Assert.Equal(ClearCause.Reset, c.Cause);
            var snap = new AnomalySnapshotMsg { Settings = TestCatalog.On(AnomalyDifficulty.Hard), LockSeconds = 12.5f, Meter = 0.8f, Stage = DangerStage.High, Holding = true, Score = new ScoreCard { Found = 3, Grade = "B", Reason = "x" } };
            snap.Active.Add(Info(1));
            snap.Active.Add(Info(2));
            AnomalySnapshotMsg s2 = RoundTrip<AnomalySnapshotMsg>(snap);
            Assert.Equal(2, s2.Active.Count);
            Assert.True(s2.Settings.SameAs(snap.Settings));
            Assert.Equal(12.5f, s2.LockSeconds);
            Assert.True(s2.Holding);
            Assert.Equal("B", s2.Score.Grade);
            AnomalyReportResultMsg rr = RoundTrip<AnomalyReportResultMsg>(new AnomalyReportResultMsg { ReportId = 7, Outcome = ReportOutcome.Locked, AnomalyId = 3, LockSeconds = 22, CoinsPaid = 10 });
            Assert.Equal(ReportOutcome.Locked, rr.Outcome);
            Assert.Equal(10, rr.CoinsPaid);
            DangerStateMsg ds = RoundTrip<DangerStateMsg>(new DangerStateMsg { Meter = 1.2f, Stage = DangerStage.Limit, Holding = true });
            Assert.Equal(DangerStage.Limit, ds.Stage);
            AnomalyScoreMsg sc = RoundTrip<AnomalyScoreMsg>(new AnomalyScoreMsg { Card = new ScoreCard { Spawned = 9, Found = 7, Missed = 2, FalseReports = 1, Escalations = 1, AverageSeconds = 40, SlowestSeconds = 99, Points = 700, Best = 1350, Grade = "C", Reason = "the end of the night" } });
            Assert.Equal(7, sc.Card.Found);
            Assert.Equal("the end of the night", sc.Card.Reason);
            AnomalyReportMsg rep = RoundTrip<AnomalyReportMsg>(new AnomalyReportMsg { ReportId = 2, Camera = "Lobby", Area = "lobby", Kind = AnomalyType.Figure });
            Assert.Equal(AnomalyType.Figure, rep.Kind);
            AnomalyAckMsg ack = RoundTrip<AnomalyAckMsg>(new AnomalyAckMsg { Id = 0, Kind = AckKind.ConsoleOn, Reason = "console" });
            Assert.Equal(AckKind.ConsoleOn, ack.Kind);
        }

        [Fact]
        public void Limits_are_checked_on_read()
        {
            Bad(new AnomalySpawnMsg { Info = new AnomalyInfo { Id = 1, Type = AnomalyType.Missing, Area = new string('a', 40), Target = "x" } });
            Bad(new AnomalySpawnMsg { Info = new AnomalyInfo { Id = 1, Type = AnomalyType.Missing, Target = new string('k', 200) } });
            Bad(new AnomalySpawnMsg { Info = new AnomalyInfo { Id = 1, Type = AnomalyType.Light, Variant = 9 } });
            Bad(new AnomalySpawnMsg { Info = new AnomalyInfo { Id = 1, Type = (AnomalyType)12 } });
            Bad(new AnomalySpawnMsg { Info = new AnomalyInfo { Id = 1, Type = AnomalyType.Missing, SpawnedAt = float.NaN } });
            Bad(new DangerStateMsg { Meter = float.PositiveInfinity });
            Bad(new DangerStateMsg { Stage = (DangerStage)7 });
            Bad(new AnomalyClearMsg { Cause = (ClearCause)9 });
            Bad(new AnomalyReportResultMsg { CoinsPaid = 51 });
            Bad(new AnomalyReportResultMsg { Outcome = (ReportOutcome)40 });
            Bad(new AnomalyAckMsg { Kind = (AckKind)5 });
            Bad(new AnomalyScoreMsg { Card = new ScoreCard { Points = -1 } });
            Bad(new AnomalyScoreMsg { Card = new ScoreCard { Grade = "SSS" } });
            var big = new AnomalySnapshotMsg();
            for (int i = 0; i < AnomalySnapshotMsg.MaxActive + 1; i++) big.Active.Add(Info((uint)i));
            Assert.Throws<System.InvalidOperationException>(() => Codec.Encode(big));
            // a truncated message is a protocol error
            byte[] full = Codec.Encode(new AnomalySpawnMsg { Info = Info(1) });
            byte[] cut = new byte[full.Length - 3];
            System.Array.Copy(full, cut, cut.Length);
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(cut, out t));
        }

        static void Bad(IMessage m)
        {
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(m), out t));
        }
    }

    /// <summary>The anomaly messages travel over both transports' session stacks.</summary>
    public class AnomalySessionTests
    {
        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Operator, Anomalies = TestCatalog.On(AnomalyDifficulty.Calm, false, 7) };
        }

        static void Exchange(HostSession host, GuestSession guest, ManualClock clock)
        {
            var atGuest = new List<IMessage>();
            var atHost = new List<IMessage>();
            guest.MessageReceived += atGuest.Add;
            host.MessageReceived += atHost.Add;
            for (int i = 0; i < 8 && guest.State != GuestState.Connected; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.NotNull(guest.Welcome.Anomalies);
            Assert.True(guest.Welcome.Anomalies.On);
            Assert.Equal(7, guest.Welcome.Anomalies.CoinsPerReport);
            var snap = new AnomalySnapshotMsg { Settings = TestCatalog.On() };
            for (int i = 0; i < AnomalySnapshotMsg.MaxActive; i++) snap.Active.Add(AnomalyCodecTests.Info((uint)i));
            Assert.True(host.Send(snap));
            Assert.True(host.Send(new AnomalySpawnMsg { Info = AnomalyCodecTests.Info(99) }));
            Assert.True(host.Send(new DangerStateMsg { Meter = 0.5f, Stage = DangerStage.Warning }));
            Assert.True(guest.Send(new AnomalyReportMsg { ReportId = 1, Camera = "Lobby", Area = "lobby", Kind = AnomalyType.Extra }));
            Assert.True(guest.Send(new AnomalyAckMsg { Id = 99, Kind = AckKind.Rendered }));
            for (int i = 0; i < 4; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            Assert.Equal(3, atGuest.Count);
            Assert.Equal(AnomalySnapshotMsg.MaxActive, Assert.IsType<AnomalySnapshotMsg>(atGuest[0]).Active.Count);
            Assert.Equal(2, atHost.Count);
            Assert.Equal(AnomalyType.Extra, Assert.IsType<AnomalyReportMsg>(atHost[0]).Kind);
        }

        [Fact]
        public void Over_the_tcp_session_stack()
        {
            var net = new MemoryNetwork();
            var clock = new ManualClock { Now = 10 };
            var host = new HostSession(new MemoryTransport(net), Cfg("Host"), clock.Get);
            var guest = new GuestSession(new MemoryTransport(net), Cfg("Guest"), clock.Get);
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
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), Cfg("Guest"), clock.Get);
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            Exchange(host, guest, clock);
        }
    }
}
