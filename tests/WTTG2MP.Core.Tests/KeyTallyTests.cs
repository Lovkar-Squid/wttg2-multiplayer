using System.IO;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Keys found versus key sites visited (0.13.3, owner report 25 Oct 2026).</summary>
    public class KeyTallyTests
    {
        [Theory]
        [InlineData("Key1.txt", 1)]
        [InlineData("Key8.txt", 8)]
        [InlineData("Key9.txt", 0)]
        [InlineData("Key0.txt", 0)]
        [InlineData("Key12.txt", 0)]
        [InlineData("Key.txt", 0)]
        [InlineData("key3.txt", 0)]
        [InlineData("Key3.TXT", 0)]
        [InlineData("Key-1.txt", 0)]
        [InlineData("Notes.txt", 0)]
        [InlineData("Key3.txt.bak", 0)]
        [InlineData("", 0)]
        [InlineData(null, 0)]
        public void Key_file_names(string name, int key)
        {
            Assert.Equal(key, KeyTally.KeyOfDocName(name));
        }

        [Fact]
        public void A_first_visit_is_not_a_found_key()
        {
            var t = new KeyTally();
            t.SitesVisited = 3; // the game's event fired three times: no key was shown yet
            Assert.Equal(0, t.Found);
            Assert.Equal("keys found 0/8 · key sites visited 3/8", KeyTally.Line(t.Found, t.SitesVisited));
        }

        [Fact]
        public void A_click_sound_counts_only_on_a_tapped_click_page()
        {
            var t = new KeyTally();
            Assert.False(t.OnKeySound(false, true, 2));  // the page holds no key
            Assert.False(t.OnKeySound(true, false, 2));  // plain sight: the game plays no sound there, anything else is not a key
            Assert.Equal(0, t.Found);
            Assert.True(t.OnKeySound(true, true, 2));    // HashIndex 2 is key 3
            Assert.True(t.Has(3));
            Assert.Equal(1, t.Found);
            Assert.False(t.OnKeySound(true, true, 2));   // clicking again: still one key
            Assert.False(t.OnKeySound(true, true, 8));   // out of range
            Assert.False(t.OnKeySound(true, true, -1));
            Assert.Equal(1, t.Found);
        }

        // 0.15.2 (owner report 10 Nov 2026): each of the game's four modes is found by its own event, and only by that one.
        [Theory]
        [InlineData(KeyMode.PlainSight, true, false, false)]   // written on the page at once
        [InlineData(KeyMode.SourceCode, false, true, false)]   // a comment in the page's source
        [InlineData(KeyMode.ClickToFile, false, false, true)]  // a click: the sound (and the key file)
        [InlineData(KeyMode.ClickToPlainSight, false, false, true)]
        public void Each_mode_is_found_by_its_own_event(KeyMode mode, bool byPage, bool bySource, bool bySound)
        {
            var t = new KeyTally();
            Assert.Equal(byPage, t.OnPageShown(true, mode, 3));
            Assert.Equal(bySource, t.OnSourceShown(true, mode, 3));
            Assert.Equal(bySound, t.OnKeySound(true, mode, 3));
            Assert.Equal(bySound, KeyTally.NeedsClick(mode));
            Assert.Equal(1, t.Found);
            Assert.True(t.Has(4));
        }

        [Theory]
        [InlineData(KeyMode.PlainSight)]
        [InlineData(KeyMode.SourceCode)]
        [InlineData(KeyMode.ClickToFile)]
        [InlineData(KeyMode.ClickToPlainSight)]
        public void A_page_without_a_key_finds_nothing_in_any_mode(KeyMode mode)
        {
            var t = new KeyTally();
            Assert.False(t.OnPageShown(false, mode, 1));
            Assert.False(t.OnSourceShown(false, mode, 1));
            Assert.False(t.OnKeySound(false, mode, 1));
            Assert.Equal(0, t.Found);
        }

        [Fact]
        public void Keys_without_a_click_count_once_and_stay_in_range()
        {
            var t = new KeyTally();
            Assert.True(t.OnPageShown(true, KeyMode.PlainSight, 0));    // key 1 on the page
            Assert.False(t.OnPageShown(true, KeyMode.PlainSight, 0));   // shown again (back, refresh): still one
            Assert.True(t.OnSourceShown(true, KeyMode.SourceCode, 7));  // key 8 in the source
            Assert.False(t.OnSourceShown(true, KeyMode.SourceCode, 7)); // the source opened again
            Assert.False(t.OnTextDoc("Key8.txt"));                      // the reveal-key cheat would skip it anyway
            Assert.False(t.OnPageShown(true, KeyMode.PlainSight, 8));   // out of range
            Assert.False(t.OnSourceShown(true, KeyMode.SourceCode, -1));
            Assert.Equal(2, t.Found);
            Assert.True(t.Has(1) && t.Has(8));
            t.Reset();
            Assert.True(t.OnPageShown(true, KeyMode.PlainSight, 0));    // a new world finds it again
        }

        [Fact]
        public void Click_to_file_counts_once_for_its_sound_and_its_file()
        {
            var t = new KeyTally();
            Assert.True(t.OnKeySound(true, true, 4));
            Assert.False(t.OnTextDoc("Key5.txt"));
            Assert.Equal(1, t.Found);
            Assert.True(t.OnTextDoc("Key1.txt"));        // the reveal-key cheat makes only the file
            Assert.False(t.OnTextDoc("Notes.txt"));
            Assert.Equal(2, t.Found);
        }

        [Fact]
        public void Seed_from_the_desktop_and_reset()
        {
            var t = new KeyTally();
            t.Seed(new[] { "Key2.txt", "Key2.txt", "readme.txt", null, "Key7.txt" });
            t.Seed(null);
            Assert.Equal(2, t.Found);
            Assert.True(t.Has(2) && t.Has(7) && !t.Has(1));
            t.SitesVisited = 5;
            t.Reset();
            Assert.Equal(0, t.Found);
            Assert.Equal(0, t.SitesVisited);
            Assert.False(t.Has(2));
        }

        [Fact]
        public void All_eight_and_the_limits()
        {
            var t = new KeyTally();
            for (int i = 1; i <= 8; i++) Assert.True(t.MarkFound(i));
            Assert.False(t.MarkFound(9));
            Assert.False(t.MarkFound(0));
            Assert.Equal(8, t.Found);
            t.SitesVisited = 12;
            Assert.Equal(8, t.SitesVisited);
            t.SitesVisited = -1;
            Assert.Equal(0, t.SitesVisited);
        }

        [Fact]
        public void Pc_state_carries_both_numbers_and_reads_format_1()
        {
            PcState s = PcStateCodecTests.Sample();
            s.KeysFound = 2;
            s.KeySites = 5;
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            var back = new PcState();
            back.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
            Assert.Equal(2, back.KeysFound);
            Assert.Equal(5, back.KeySites);
            Assert.True(back.SameContent(s));
            var other = back.Clone();
            other.KeySites = 6;
            Assert.False(other.SameContent(s));

            // a 0.13.2 host: format 1, no key sites at the end
            byte[] bytes = ms.ToArray();
            byte[] v1 = new byte[bytes.Length - 1];
            System.Array.Copy(bytes, v1, v1.Length);
            v1[0] = 1;
            var old = new PcState();
            old.Read(new BinaryReader(new MemoryStream(v1)));
            Assert.Equal(2, old.KeysFound);
            Assert.Equal(0, old.KeySites);
        }
    }
}
