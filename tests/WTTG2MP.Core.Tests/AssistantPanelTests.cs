using System;
using System.IO;
using WTTG2MP.Core.Assistant;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The in-game Assistant panel's logic (0.14.0): keys, visited sites, wifi wording and the notes file.</summary>
    public class AssistantPanelTests
    {
        static readonly string[] Keys = { "aaaa", "bbbb", "cccc", "dddd", "eeee", "ffff", "gggg", "hhhh" };

        // ---------------------------------------------------------------- keys

        [Fact]
        public void Only_the_keys_the_hacker_was_shown_are_listed_with_their_hash()
        {
            var tally = new KeyTally();
            tally.MarkFound(3);
            tally.MarkFound(1);
            var found = KeyBook.Found(Keys, tally);
            Assert.Equal(2, found.Count);
            Assert.Equal(1, found[0].Number);
            Assert.Equal("aaaa", found[0].Hash);
            Assert.Equal("3 - cccc", found[1].Line);
            // a key the hacker has not seen is nowhere in the list
            Assert.DoesNotContain(found, k => k.Hash == "bbbb" || k.Hash == "dddd");
        }

        [Fact]
        public void A_site_visited_does_not_reveal_a_key()
        {
            var tally = new KeyTally { SitesVisited = 5 };
            Assert.Empty(KeyBook.Found(Keys, tally));
        }

        [Fact]
        public void Empty_and_missing_inputs_give_an_empty_list()
        {
            var tally = new KeyTally();
            tally.MarkFound(2);
            Assert.Empty(KeyBook.Found(null, tally));
            Assert.Empty(KeyBook.Found(Keys, null));
            Assert.Empty(KeyBook.Found(new string[0], tally));
            Assert.Empty(KeyBook.Found(new[] { "x", "" }, tally)); // key 2 has no hash: nothing to show
        }

        [Fact]
        public void Copy_text_is_one_line_per_key()
        {
            var tally = new KeyTally();
            tally.OnTextDoc("Key2.txt");
            tally.OnTextDoc("Key8.txt");
            Assert.Equal("2 - bbbb\n8 - hhhh", KeyBook.CopyText(KeyBook.Found(Keys, tally)));
            Assert.Equal("", KeyBook.CopyText(KeyBook.Found(Keys, new KeyTally())));
            Assert.Equal("", KeyBook.CopyText(null));
        }

        // ---------------------------------------------------------------- visited sites

        [Theory]
        [InlineData("http://abc.ann/page.html?x=1#top", "abc")]
        [InlineData("ABC.ann", "abc")]
        [InlineData("abc", "abc")]
        [InlineData("https://Abc.Ann", "abc")]
        [InlineData("  http://abc.ann/  ", "abc")]
        [InlineData("", null)]
        [InlineData("http://", null)]
        [InlineData(null, null)]
        public void Addresses_are_reduced_to_the_site(string url, string key)
        {
            Assert.Equal(key, VisitedSites.KeyOf(url));
        }

        [Fact]
        public void A_site_is_listed_once_in_the_order_of_the_first_visit()
        {
            var v = new VisitedSites();
            Assert.True(v.Add("http://one.ann", "One"));
            Assert.True(v.Add("http://two.ann/sub", "Two"));
            Assert.False(v.Add("http://ONE.ann/other", "One / other"));
            Assert.Equal(2, v.Count);
            Assert.Equal("one.ann", v.Sites[0].Address);
            Assert.Equal("One", v.Sites[0].Title);
            Assert.Equal("two.ann", v.Sites[1].Address);
            Assert.False(v.Add("", "nothing"));
        }

        [Fact]
        public void A_missing_title_is_filled_in_by_a_later_visit()
        {
            var v = new VisitedSites();
            v.Add("x.ann", "");
            v.Add("x.ann", "Late title");
            v.Add("x.ann", "Another");
            Assert.Equal("Late title", v.Sites[0].Title);
        }

        [Fact]
        public void The_key_cue_mark_is_set_only_when_asked_and_only_once()
        {
            var v = new VisitedSites();
            v.Add("plain.ann", "Plain");
            v.Add("keyed.ann", "Keyed");
            Assert.Equal(0, v.KeyCueCount);
            Assert.True(v.MarkKeyCue("http://keyed.ann/p2", "Keyed"));
            Assert.False(v.MarkKeyCue("keyed.ann", "Keyed"));
            Assert.False(v.Sites[0].KeyCue);
            Assert.True(v.Sites[1].KeyCue);
            Assert.Equal(1, v.KeyCueCount);
        }

        [Fact]
        public void Revisiting_a_site_never_marks_it()
        {
            var v = new VisitedSites();
            v.Add("a.ann", "A");
            v.Add("a.ann", "A");
            Assert.False(v.Sites[0].KeyCue);
        }

        [Fact]
        public void A_cue_on_an_unlisted_site_lists_it_marked()
        {
            var v = new VisitedSites();
            Assert.True(v.MarkKeyCue("new.ann", "New"));
            Assert.Equal(1, v.Count);
            Assert.True(v.Sites[0].KeyCue);
        }

        [Fact]
        public void The_list_is_capped_and_clears()
        {
            var v = new VisitedSites();
            for (int i = 0; i < VisitedSites.MaxSites + 20; i++) v.Add("s" + i + ".ann", "S");
            Assert.Equal(VisitedSites.MaxSites, v.Count);
            v.Clear();
            Assert.Equal(0, v.Count);
            Assert.True(v.Add("s0.ann", "S")); // the lookup was cleared too
        }

        // ---------------------------------------------------------------- wifi wording

        [Fact]
        public void The_network_line()
        {
            var pc = new PcState { Online = true, Network = "TP-LINK_8907_5G", Bars = 2 };
            Assert.Equal("TP-LINK_8907_5G  ·  2 of 3 bars", AssistantText.Network(pc));
            pc.Online = false;
            Assert.Equal("Offline", AssistantText.Network(pc));
            Assert.Equal("Offline", AssistantText.Network(null));
        }

        [Fact]
        public void A_running_trace_shows_the_clock_the_chance_and_the_level()
        {
            var pc = new PcState { Online = true, Trace = TraceStatus.Running, TraceSecondsLeft = 29, TraceFullSeconds = 600, TraceChance = 88 };
            TraceView v = AssistantText.Trace(pc);
            Assert.Equal("0:29", v.Head);
            Assert.Equal(2, v.Level);
            Assert.True(v.Counting);
            Assert.Contains("88%", v.Detail);
            Assert.Contains("10:00", v.Detail);
            pc.TraceSecondsLeft = 400;
            Assert.Equal(0, AssistantText.Trace(pc).Level);
        }

        [Fact]
        public void A_trace_that_waits_for_the_threats_says_so()
        {
            var pc = new PcState { Online = true, Trace = TraceStatus.Waiting, TraceSecondsLeft = 977, TraceFullSeconds = 977 };
            TraceView v = AssistantText.Trace(pc);
            Assert.Equal("16:17", v.Head);
            Assert.True(v.Counting);
            Assert.Equal(0, v.Level);
            Assert.Contains("threats begin", v.Detail);
        }

        [Fact]
        public void Offline_shows_the_hot_network_the_game_remembers()
        {
            var pc = new PcState { Trace = TraceStatus.Offline, HotNetwork = "D59709", HotSecondsLeft = 9, HotExpiresIn = 300 };
            TraceView v = AssistantText.Trace(pc);
            Assert.False(v.Counting);
            Assert.Equal("Offline: no trace running", v.Head);
            Assert.Contains("D59709", v.Detail);
            Assert.Contains("5:00", v.Detail);
            Assert.Contains("0:09", v.Detail);
            Assert.Equal("", AssistantText.Trace(new PcState()).Detail);
        }

        [Fact]
        public void A_finished_trace_is_the_highest_level()
        {
            var pc = new PcState { Trace = TraceStatus.Raid };
            TraceView v = AssistantText.Trace(pc);
            Assert.Equal(3, v.Level);
            Assert.Contains("POLICE", v.Head);
            Assert.False(v.Counting);
        }

        [Fact]
        public void A_cracked_network_line_and_the_site_summary()
        {
            Assert.Equal("D59709  ·  password: hunter2", AssistantText.CrackedLine("D59709", "hunter2"));
            Assert.Equal("(hidden network)  ·  password: x", AssistantText.CrackedLine("", "x"));
            Assert.Equal("1 site visited", AssistantText.SitesSummary(1, 0, false));
            Assert.Equal("3 sites visited, the key cue lit on 1", AssistantText.SitesSummary(3, 1, true));
        }

        // ---------------------------------------------------------------- notes file

        sealed class TempDir : IDisposable
        {
            public readonly string Path;

            public TempDir()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wttg2mp-notes-" + Guid.NewGuid().ToString("N"));
            }

            public void Dispose()
            {
                if (Directory.Exists(Path)) Directory.Delete(Path, true);
            }
        }

        [Fact]
        public void The_run_id_follows_the_keys_and_hides_them()
        {
            string a = NoteBook.RunId(Keys);
            Assert.Equal(12, a.Length);
            Assert.Equal(a, NoteBook.RunId((string[])Keys.Clone()));
            Assert.NotEqual(a, NoteBook.RunId(new[] { "zzzz", "yyyy" }));
            foreach (string k in Keys) Assert.DoesNotContain(k, a);
            Assert.Equal("", NoteBook.RunId(null));
            Assert.Equal("", NoteBook.RunId(new[] { "", null }));
        }

        [Theory]
        [InlineData("a1b2c3", "assistant-notes-a1b2c3.txt")]
        [InlineData("..\\..\\evil", "assistant-notes-evil.txt")]
        [InlineData("a/b:c*d", "assistant-notes-abcd.txt")]
        [InlineData("", "")]
        [InlineData(null, "")]
        [InlineData("///", "")]
        public void File_names_cannot_leave_the_folder(string id, string name)
        {
            Assert.Equal(name, NoteBook.FileName(id));
        }

        [Fact]
        public void Notes_are_saved_after_a_pause_and_found_again_by_the_same_run()
        {
            using (var dir = new TempDir())
            {
                var book = new NoteBook(dir.Path);
                book.Open("run1");
                book.Set("call Dave\nkey 3 is on the doll site", 10.0);
                Assert.True(book.Dirty);
                book.Tick(10.5);
                Assert.True(book.Dirty); // not yet: one second after the last edit
                Assert.False(File.Exists(book.FilePath));
                book.Tick(11.1);
                Assert.False(book.Dirty);
                Assert.Equal(1, book.Saves);
                Assert.Equal(Path.Combine(dir.Path, "assistant-notes-run1.txt"), book.FilePath);

                var again = new NoteBook(dir.Path);
                again.Open("run1");
                Assert.Equal("call Dave\nkey 3 is on the doll site", again.Text);
                var other = new NoteBook(dir.Path);
                other.Open("run2");
                Assert.Equal("", other.Text); // another run has its own notes
            }
        }

        [Fact]
        public void Switching_runs_writes_the_open_notes_first()
        {
            using (var dir = new TempDir())
            {
                var book = new NoteBook(dir.Path);
                book.Open("one");
                book.Set("first run", 1.0);
                book.Open("two");
                Assert.Equal("", book.Text);
                book.Open("one");
                Assert.Equal("first run", book.Text);
            }
        }

        [Fact]
        public void Notes_use_lf_and_are_capped()
        {
            using (var dir = new TempDir())
            {
                var book = new NoteBook(dir.Path);
                book.Open("cap");
                book.Set("a\r\nb\rc", 0.0);
                Assert.Equal("a\nb\nc", book.Text);
                book.Set(new string('x', NoteBook.MaxChars + 500), 1.0);
                Assert.Equal(NoteBook.MaxChars, book.Text.Length);
                Assert.True(book.Flush());
                Assert.Equal(NoteBook.MaxChars, File.ReadAllText(book.FilePath).Length);
                Assert.False(book.Flush()); // nothing changed since
            }
        }

        [Fact]
        public void Without_a_run_nothing_is_written()
        {
            using (var dir = new TempDir())
            {
                var book = new NoteBook(dir.Path);
                book.Open("");
                book.Set("lost", 0.0);
                Assert.False(book.Flush());
                Assert.False(Directory.Exists(dir.Path));
                Assert.Null(book.FilePath);
            }
        }

        [Fact]
        public void A_save_that_fails_is_reported_and_kept_for_the_next_try()
        {
            using (var dir = new TempDir())
            {
                File.WriteAllText(dir.Path, "a file where the folder should be"); // the folder cannot be created
                var book = new NoteBook(dir.Path);
                book.Open("blocked");
                book.Set("keep me", 0.0);
                Assert.False(book.Flush());
                Assert.True(book.Dirty);
                Assert.NotNull(book.LastError);
                File.Delete(dir.Path);
                Assert.True(book.Flush());
                Assert.Null(book.LastError);
            }
        }

        [Fact]
        public void The_notes_file_is_plain_text_without_a_byte_order_mark()
        {
            using (var dir = new TempDir())
            {
                var book = new NoteBook(dir.Path);
                book.Open("plain");
                book.Set("note · 1", 0.0);
                book.Flush();
                byte[] raw = File.ReadAllBytes(book.FilePath);
                Assert.NotEqual(0xEF, raw[0]);
                Assert.Equal("note · 1", File.ReadAllText(book.FilePath));
            }
        }
    }
}
