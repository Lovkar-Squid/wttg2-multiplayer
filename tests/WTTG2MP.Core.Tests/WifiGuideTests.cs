using System.Collections.Generic;
using System.Linq;
using WTTG2MP.Core.Assistant;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The Assistant's Wifi helper (0.14.1): the rules of the game's wifi and the text built from the game's definitions.</summary>
    public class WifiGuideTests
    {
        const string Secret = "Zx9secretpw";

        static WifiNetworkFacts Net(string name, int security, int strength = 2, float rate = 600f, float prob = 0.5f)
        {
            return new WifiNetworkFacts
            {
                Name = name,
                Security = security,
                Strength = strength,
                TrackRate = rate,
                TrackProbability = prob,
                Channel = 6,
                PortStart = 100,
                PortEnd = 200,
                InjectionStart = 4,
                InjectionEnd = 9,
                MaxInjection = 5,
                InjectionCoolOff = 12f,
                OfflineCoolOff = 90f,
                Spot = "Main room",
                Password = security == WifiSecurity.None ? "" : Secret
            };
        }

        static WifiWorld World(params WifiNetworkFacts[] nets)
        {
            var w = new WifiWorld
            {
                Wep = new CrackerFacts { Owned = true, ScanMin = 4f, ScanMax = 10f, CrackMin = 8f, CrackMax = 45f },
                Wpa = new CrackerFacts { Owned = true, ScanMin = 4f, ScanMax = 10f, CrackMin = 8f, CrackMax = 45f },
                Wpa2 = new CrackerFacts { Owned = false, ScanMin = 4f, ScanMax = 10f, CrackMin = 10f, CrackMax = 60f }
            };
            w.Networks.AddRange(nets);
            return w;
        }

        static string Text(IEnumerable<PanelLine> lines) { return string.Join("\n", lines.Select(l => l.Text).ToArray()); }

        // ---------------------------------------------------------------- rules

        [Fact]
        public void The_first_trace_is_shorter_on_1337_only()
        {
            Assert.Equal(600f, WifiGuide.FirstTraceSeconds(600f, false));
            Assert.Equal(420f, WifiGuide.FirstTraceSeconds(600f, true), 3);
        }

        [Theory]
        [InlineData(0.88f, 88)]
        [InlineData(0.05f, 5)]
        [InlineData(1f, 100)]
        [InlineData(0f, 0)]
        public void The_chance_is_the_whole_percentage_the_game_compares(float p, int pct)
        {
            Assert.Equal(pct, WifiGuide.ChancePercent(p));
        }

        [Fact]
        public void The_average_wait_counts_a_full_window_for_every_failed_roll()
        {
            // 50%: the roll draws 0..100, so 50 of 101 values hit: 101/50 rolls on average, the first after the first window
            Assert.Equal(600f + (101f / 50f - 1f) * 600f, WifiGuide.AverageTraceSeconds(600f, 0.5f, false), 2);
            Assert.Equal(420f + (101f / 50f - 1f) * 600f, WifiGuide.AverageTraceSeconds(600f, 0.5f, true), 2);
            Assert.Equal(-1f, WifiGuide.AverageTraceSeconds(600f, 0f, false));
        }

        [Fact]
        public void Bars_follow_the_dongle_and_cap_at_three()
        {
            Assert.Equal(1, WifiGuide.Bars(1, 0));
            Assert.Equal(3, WifiGuide.Bars(2, 2));
            Assert.Equal(0, WifiGuide.Bars(0, 0)); // out of range
            Assert.Equal(2, WifiGuide.Bars(0, 2)); // a dongle brings a faint network in
        }

        [Fact]
        public void Injection_numbers_follow_the_games_exclusive_ranges_and_burst_limit()
        {
            Assert.Equal(8, WifiGuide.MaxNeeded(4, 9)); // Random.Range(4, 9) never gives 9
            Assert.Equal(5, WifiGuide.MaxNeeded(5, 5)); // an empty range keeps its start
            Assert.Equal(4, WifiGuide.SafeBurst(5));
            Assert.Equal(1, WifiGuide.SafeBurst(1));
            Assert.Equal(2, WifiGuide.Bursts(8, 5)); // 4 + 4
            Assert.Equal(1, WifiGuide.Bursts(4, 5));
            Assert.Equal(3, WifiGuide.Bursts(9, 5));
        }

        [Fact]
        public void The_probe_time_is_a_tenth_of_a_second_per_port()
        {
            Assert.Equal(9.9f, WifiGuide.ProbeSeconds(100, 200), 3);
            Assert.Equal(0f, WifiGuide.ProbeSeconds(50, 50));
        }

        [Theory]
        [InlineData(8f, "8")]
        [InlineData(8.5f, "8.5")]
        [InlineData(0.3f, "0.3")]
        [InlineData(45f, "45")]
        public void Seconds_are_written_short(float s, string text)
        {
            Assert.Equal(text, WifiGuide.Secs(s));
        }

        // ---------------------------------------------------------------- the text

        [Fact]
        public void A_password_is_written_only_for_a_cracked_network()
        {
            var open = Net("Cafe", WifiSecurity.None);
            var wep = Net("Home", WifiSecurity.Wep);
            var wpa = Net("Office", WifiSecurity.Wpa);
            WifiWorld w = World(open, wep, wpa);
            w.VisibleNow.Add("Home");
            Assert.DoesNotContain(Secret, Text(WifiGuide.Build(w, false)));
            Assert.DoesNotContain(Secret, Text(WifiGuide.Build(w, true)));

            wpa.Cracked = true;
            List<PanelLine> lines = WifiGuide.Build(w, false);
            Assert.Equal(1, lines.Count(l => l.Text.Contains(Secret)));
            PanelLine cracked = lines.Single(l => l.Text.Contains(Secret));
            Assert.Equal(LineKind.Cracked, cracked.Kind);
            Assert.StartsWith("Office", cracked.Text);
        }

        [Fact]
        public void A_cracked_flag_without_a_password_or_on_an_open_network_writes_nothing()
        {
            var open = Net("Cafe", WifiSecurity.None);
            open.Cracked = true;
            open.Password = Secret; // never read for an open network
            var odd = Net("Odd", WifiSecurity.Wep);
            odd.Cracked = true;
            odd.Password = "";
            List<PanelLine> lines = WifiGuide.Build(World(open, odd), false);
            Assert.DoesNotContain(Secret, Text(lines));
            Assert.DoesNotContain(lines, l => l.Kind == LineKind.Cracked);
        }

        [Fact]
        public void The_same_network_at_two_spots_is_one_entry_and_the_password_appears_once()
        {
            var a = Net("Twin", WifiSecurity.Wpa2, 3);
            a.Cracked = true;
            var b = Net("Twin", WifiSecurity.Wpa2, 1);
            b.Spot = "Bathroom";
            b.Cracked = true;
            List<PanelLine> lines = WifiGuide.Build(World(a, b), false);
            Assert.Equal(1, lines.Count(l => l.Kind == LineKind.Title && l.Text.StartsWith("Twin")));
            Assert.Equal(1, lines.Count(l => l.Kind == LineKind.Cracked));
        }

        [Fact]
        public void Networks_in_range_come_first_and_the_filter_drops_the_others()
        {
            WifiWorld w = World(Net("A-far", WifiSecurity.Wpa2), Net("B-near", WifiSecurity.Wep), Net("C-open", WifiSecurity.None));
            w.VisibleNow.Add("B-near");
            w.VisibleNow.Add("C-open");
            List<string> titles = WifiGuide.Build(w, false).Where(l => l.Kind == LineKind.Title && l.Text.Contains("  ·  ")).Select(l => l.Text.Split(' ')[0]).ToList();
            Assert.Equal(new[] { "C-open", "B-near", "A-far" }, titles); // in range first, then open before WEP, then the rest
            List<PanelLine> only = WifiGuide.Build(w, true);
            Assert.DoesNotContain("A-far", Text(only));
            Assert.Contains("B-near", Text(only));
        }

        [Fact]
        public void An_empty_filter_result_says_so()
        {
            WifiWorld w = World(Net("A", WifiSecurity.Wep));
            Assert.Contains("No network reaches your dongle", Text(WifiGuide.Build(w, true)));
        }

        [Fact]
        public void The_wep_entry_gives_the_port_range_and_the_wpa_entry_the_injection_numbers()
        {
            WifiWorld w = World(Net("W", WifiSecurity.Wep), Net("P", WifiSecurity.Wpa2));
            string t = Text(WifiGuide.Build(w, false));
            Assert.Contains("Open port between 100 and 199", t);
            Assert.Contains("9.9 s at most", t);
            Assert.Contains("Needs 4-8 injections in total", t);
            Assert.Contains("At most 4 per burst, then wait 12 s", t);
            Assert.Contains("5 at once knocks it offline for 90 s", t);
            Assert.Contains("Channel 6", t);
        }

        [Fact]
        public void The_crack_times_come_from_the_games_crackers()
        {
            WifiWorld w = World(Net("P", WifiSecurity.Wpa2));
            w.Wpa2.CrackMin = 11f;
            w.Wpa2.CrackMax = 77f;
            Assert.Contains("Crack: 11-77 s", Text(WifiGuide.Build(w, false)));
            w.Wpa2 = null; // cracker not found: no number is invented
            string t = Text(WifiGuide.Build(w, false));
            Assert.DoesNotContain("Crack: ", t);
        }

        [Fact]
        public void Trace_text_shows_the_1337_window_and_the_chance()
        {
            WifiNetworkFacts f = Net("N", WifiSecurity.None, 2, 600f, 0.45f);
            string normal = WifiGuide.TraceLine(f, false);
            string leet = WifiGuide.TraceLine(f, true);
            Assert.Contains("10:00", normal);
            Assert.Contains("45% they come", normal);
            Assert.DoesNotContain("1337", normal);
            Assert.Contains("1337: first window 7:00", leet);
            f.TrackProbability = 0f;
            Assert.Contains("(never)", WifiGuide.TraceLine(f, false));
        }

        [Fact]
        public void The_difficulty_note_follows_the_mode()
        {
            WifiWorld w = World(Net("N", WifiSecurity.Wep));
            Assert.Contains("Normal mode", Text(WifiGuide.Build(w, false)));
            w.Leet = true;
            Assert.Contains("1337 mode", Text(WifiGuide.Build(w, false)));
        }

        [Fact]
        public void The_dongle_boost_brings_a_weak_network_into_the_spot_list()
        {
            var weak = Net("Weak", WifiSecurity.Wep, 0);
            Assert.Contains("Out of reach", WifiGuide.SpotLineOf(new List<WifiNetworkFacts> { weak }, 0));
            Assert.Contains("Main room (2 bars)", WifiGuide.SpotLineOf(new List<WifiNetworkFacts> { weak }, 2));
        }

        [Fact]
        public void The_spot_list_puts_the_best_signal_first()
        {
            var a = Net("N", WifiSecurity.Wep, 1);
            a.Spot = "Bathroom";
            var b = Net("N", WifiSecurity.Wep, 3);
            b.Spot = "Main room";
            string s = WifiGuide.SpotLineOf(new List<WifiNetworkFacts> { a, b }, 0);
            Assert.True(s.IndexOf("Main room (3 bars)") < s.IndexOf("Bathroom (1 bar)"));
        }

        [Fact]
        public void Rooms_with_several_spots_are_numbered()
        {
            string[] names = WifiGuide.SpotNames(new[] { "Main room", "Bathroom", "Main room", "" });
            Assert.Equal(new[] { "Main room #1", "Bathroom", "Main room #2", "Unknown room" }, names);
        }

        [Fact]
        public void The_cracker_ownership_note_only_applies_to_the_extra_crackers()
        {
            WifiWorld w = World(Net("N", WifiSecurity.Wep));
            string t = Text(WifiGuide.Build(w, false));
            Assert.Contains("WPA  (you own this cracker)", t);
            Assert.Contains("WPA2  (you do not own this cracker yet", t);
            Assert.Contains("WEP  (you always have this cracker)", t);
        }

        [Fact]
        public void No_world_gives_a_waiting_line()
        {
            Assert.Single(WifiGuide.Build(null, false));
            Assert.Single(WifiGuide.Build(new WifiWorld(), true));
        }

        [Fact]
        public void The_list_signature_changes_with_any_line()
        {
            var a = new PanelLines().Add(LineKind.Body, "x").Add(LineKind.Dim, "y");
            var b = new PanelLines().Add(LineKind.Body, "x").Add(LineKind.Dim, "z");
            var c = new PanelLines().Add(LineKind.Body, "x").Add(LineKind.Warn, "y");
            int sa = PanelLines.Signature(a.Lines);
            Assert.Equal(sa, PanelLines.Signature(new PanelLines().Add(LineKind.Body, "x").Add(LineKind.Dim, "y").Lines));
            Assert.NotEqual(sa, PanelLines.Signature(b.Lines));
            Assert.NotEqual(sa, PanelLines.Signature(c.Lines));
        }
    }
}
