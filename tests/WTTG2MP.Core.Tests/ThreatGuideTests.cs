using System.Collections.Generic;
using System.Linq;
using WTTG2MP.Core.Assistant;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The Assistant's Threat guide (0.14.1): one entry per threat, with the numbers read from the game and the 1337 differences.</summary>
    public class ThreatGuideTests
    {
        static LucasFacts Facts()
        {
            return new LucasFacts { KeysRequired = 2, WindowMin = 30f, WindowMax = 60f, LockPickSeconds = 10f, MaxPeeks = 3, PeekCheckSeconds = 3f };
        }

        static string Text(IEnumerable<PanelLine> lines) { return string.Join("\n", lines.Select(l => l.Text).ToArray()); }

        [Fact]
        public void Every_threat_has_one_entry_in_order_with_notice_and_survival_lines()
        {
            List<PanelLine> lines = ThreatGuide.Build(false, Facts());
            List<string> titles = lines.Where(l => l.Kind == LineKind.Title).Select(l => l.Text).ToList();
            Assert.Equal(ThreatGuide.Names, titles);
            Assert.Equal(8, titles.Count);
            Assert.Equal(8, lines.Count(l => l.Kind == LineKind.Dim && l.Text.StartsWith("How you notice it: ")));
            // every entry says how to live: at least one "good" line between its title and the next
            int at = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Kind != LineKind.Title) continue;
                int next = lines.FindIndex(i + 1, l => l.Kind == LineKind.Title);
                int end = next < 0 ? lines.Count : next;
                Assert.True(lines.Skip(i).Take(end - i).Any(l => l.Kind == LineKind.Good), lines[i].Text + " has no survival line");
                at++;
            }
            Assert.Equal(8, at);
        }

        [Fact]
        public void Lucas_numbers_come_from_the_games_definition_and_shrink_on_1337()
        {
            string normal = Text(ThreatGuide.Build(false, Facts()));
            Assert.Contains("found 2 keys", normal);
            Assert.Contains("waits 30-60 s of calm", normal);
            Assert.Contains("takes him 10 s", normal);
            Assert.Contains("every 3 s the game checks, and 3 peeks", normal);
            string leet = Text(ThreatGuide.Build(true, Facts()));
            Assert.Contains("waits 12-24 s of calm", leet);
            Assert.DoesNotContain("30-60 s", leet);
        }

        [Fact]
        public void Without_the_games_numbers_none_is_made_up()
        {
            string t = Text(ThreatGuide.Build(false, null));
            Assert.Contains("a couple of keys", t);
            string assassin = t.Split('\n').First(l => l.StartsWith("The assassin"));
            Assert.DoesNotContain("s of calm", assassin);
            Assert.DoesNotContain("takes him 10", t); // the lock picking time is not guessed either
            Assert.Contains("takes him a few seconds", t);
        }

        [Fact]
        public void The_difficulty_note_follows_the_mode()
        {
            Assert.StartsWith("Normal mode", ThreatGuide.Build(false, null)[0].Text);
            Assert.StartsWith("1337 mode", ThreatGuide.Build(true, null)[0].Text);
        }

        [Fact]
        public void An_unknown_difficulty_says_the_numbers_are_the_normal_ones()
        {
            List<PanelLine> lines = ThreatGuide.Build(false, null, false);
            Assert.StartsWith("Normal-mode numbers", lines[0].Text);
            Assert.DoesNotContain("1337 mode", Text(lines));
        }

        [Fact]
        public void The_1337_differences_appear_only_on_1337()
        {
            string normal = Text(ThreatGuide.Build(false, Facts()));
            string leet = Text(ThreatGuide.Build(true, Facts()));
            Assert.DoesNotContain("95%", normal);
            Assert.Contains("95%", leet);
            Assert.Contains("always brings a virus", leet);
            Assert.DoesNotContain("2.5 times", normal);
            Assert.Contains("2.5 times", leet);
            Assert.DoesNotContain("1337 from the start", normal);
            Assert.Contains("1337 from the start", leet);
        }

        [Fact]
        public void The_rules_written_down_match_the_game_numbers()
        {
            string t = Text(ThreatGuide.Build(false, Facts()));
            // the breather's chance table, the VPN table and the dead drop rule are read from the game's code
            Assert.Contains("20% with 0 or 1 keys, 25% with 2, up to 50% with 7 and 65% with 8", t);
            Assert.Contains("79%, 59%, 39%, 19% or 1%", t);
            Assert.Contains("only after you have collected your first order", t);
        }

        [Fact]
        public void No_line_is_empty_or_too_long_to_read()
        {
            foreach (bool leet in new[] { false, true })
                foreach (PanelLine l in ThreatGuide.Build(leet, Facts()))
                {
                    if (l.Kind == LineKind.Gap) continue;
                    Assert.NotEmpty(l.Text);
                    Assert.True(l.Text.Length < 520, "too long: " + l.Text.Substring(0, System.Math.Min(40, l.Text.Length)));
                }
        }

        [Fact]
        public void No_wifi_password_or_key_hash_can_come_from_the_guide()
        {
            // the guide is static text plus a few numbers: it takes no password or hash input at all
            string t = Text(ThreatGuide.Build(true, Facts()));
            Assert.DoesNotContain("password:", t);
        }
    }
}
