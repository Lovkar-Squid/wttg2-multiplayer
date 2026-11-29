using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class PcStateCodecTests
    {
        internal static PcState Sample()
        {
            var s = new PcState
            {
                PcOn = true,
                BrowserOpen = true,
                Url = "http://a1b2c3d4.ann/page2.html",
                Title = "Red Room / Page two",
                PageFound = true,
                SinceHour = 11,
                SinceMinute = 7,
                OpenSeconds = 95,
                Hour = 11,
                Minute = 9,
                IntoMinute = 12.5f,
                SecondsPerMinute = 30f,
                Online = true,
                Network = "Linksys_5G",
                Bars = 2,
                Trace = TraceStatus.Running,
                TraceSecondsLeft = 83,
                TraceFullSeconds = 300,
                TraceChance = 40,
                HotNetwork = "",
                KeysFound = 3,
                Coins = 123.456f,
            };
            s.AddVisit(new SiteVisit { Seq = 1, Hour = 11, Minute = 2, Url = "wiki1.ann", Title = "Wiki", Found = true });
            s.AddVisit(new SiteVisit { Seq = 2, Hour = 11, Minute = 7, Url = "http://a1b2c3d4.ann/page2.html", Title = "Red Room / Page two", Found = true });
            s.Sites.Add(new SiteInfo { Title = "Red Room", Url = "a1b2c3d4.ann", Window = SiteWindow.FirstQuarter, Visited = true });
            s.Sites.Add(new SiteInfo { Title = "The Late Shop", Url = "ffee0011.ann", Window = SiteWindow.SecondHalf });
            return s;
        }

        static PcState RoundTrip(PcState s)
        {
            MsgType t;
            IMessage back = Codec.Decode(Codec.Encode(new PcStateMsg { State = s }), out t);
            Assert.Equal(MsgType.PcState, t);
            return Assert.IsType<PcStateMsg>(back).State;
        }

        [Fact]
        public void Pc_state_round_trips()
        {
            PcState back = RoundTrip(Sample());
            Assert.True(back.SameContent(Sample()));
            Assert.True(back.SameCounters(Sample()));
            Assert.Equal("Red Room / Page two", back.Title);
            Assert.Equal(2, back.Visits.Count);
            Assert.Equal((ushort)2, back.Visits[1].Seq);
            Assert.Equal(SiteWindow.SecondHalf, back.Sites[1].Window);
            Assert.True(back.Sites[0].Visited);
            Assert.Equal(83, back.TraceSecondsLeft);
            Assert.Equal((byte)40, back.TraceChance);
            Assert.Equal(123.456f, back.Coins);
            Assert.Equal(12.5f, back.IntoMinute);
        }

        [Fact]
        public void Empty_pc_state_round_trips()
        {
            PcState back = RoundTrip(new PcState());
            Assert.False(back.PcOn);
            Assert.Equal("", back.Url);
            Assert.Empty(back.Sites);
            Assert.Equal(TraceStatus.Offline, back.Trace);
            Assert.True(back.SameContent(new PcState()));
        }

        [Fact]
        public void Offline_with_a_hot_network_round_trips()
        {
            var s = new PcState { Trace = TraceStatus.Offline, HotNetwork = "Home", HotSecondsLeft = 41, HotExpiresIn = 52 };
            PcState back = RoundTrip(s);
            Assert.True(back.HasHotNetwork);
            Assert.Equal(41, back.HotSecondsLeft);
            Assert.Equal(52, back.HotExpiresIn);
            back.HotExpiresIn = 0;
            Assert.False(back.HasHotNetwork);
        }

        [Fact]
        public void Long_strings_are_cut_on_both_ends()
        {
            var s = Sample();
            s.Url = new string('u', 500);
            s.Title = new string('t', 300);
            s.Network = new string('n', 100);
            PcState back = RoundTrip(s);
            Assert.Equal(PcState.MaxUrl, back.Url.Length);
            Assert.Equal(PcState.MaxTitle, back.Title.Length);
            Assert.Equal(PcState.MaxNetwork, back.Network.Length);
        }

        [Fact]
        public void Visits_keep_only_the_newest()
        {
            var s = new PcState();
            for (int i = 1; i <= 12; i++) s.AddVisit(new SiteVisit { Seq = (ushort)i, Url = "u" + i });
            Assert.Equal(PcState.MaxVisits, s.Visits.Count);
            Assert.Equal((ushort)5, s.Visits[0].Seq);
            Assert.Equal((ushort)12, RoundTrip(s).Visits[7].Seq);
        }

        static byte[] Payload(PcState s) { return Codec.Encode(new PcStateMsg { State = s }); }

        static void AssertBad(byte[] payload)
        {
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(payload, out t));
        }

        [Fact]
        public void Broken_pc_states_are_protocol_errors()
        {
            byte[] p = Payload(new PcState());
            // type, format, 3 flags, url "", title "", found, since h, since m, open seconds (4), visit count
            int visitCount = 1 + 1 + 3 + 1 + 1 + 1 + 1 + 1 + 4;
            byte[] q = (byte[])p.Clone();
            q[visitCount] = 9;
            AssertBad(q);
            int hour = visitCount + 1;
            q = (byte[])p.Clone();
            q[hour + 1] = 60; // minute 60
            AssertBad(q);
            int spm = hour + 2 + 4;
            q = (byte[])p.Clone();
            System.BitConverter.GetBytes(float.NaN).CopyTo(q, spm);
            AssertBad(q);
            q = (byte[])p.Clone();
            System.BitConverter.GetBytes(0.5f).CopyTo(q, spm);
            AssertBad(q);
            int siteCount = spm + 4;
            q = (byte[])p.Clone();
            q[siteCount] = 33;
            AssertBad(q);
            // trace status after online, network "" and bars
            int trace = siteCount + 1 + 1 + 1 + 1;
            q = (byte[])p.Clone();
            q[trace] = 4;
            AssertBad(q);
            q = (byte[])p.Clone();
            System.BitConverter.GetBytes(float.PositiveInfinity).CopyTo(q, p.Length - 5); // the coins, before the key sites byte (format 2)
            AssertBad(q);
            var cut = new byte[p.Length - 2];
            System.Array.Copy(p, cut, cut.Length);
            AssertBad(cut);
        }

        [Fact]
        public void A_bad_site_window_is_a_protocol_error()
        {
            var s = new PcState();
            s.Sites.Add(new SiteInfo { Title = "", Url = "", Window = SiteWindow.FirstHalf });
            byte[] p = Payload(s);
            // site count, then title "" (1), url "" (1), window
            int siteCount = 1 + 1 + 3 + 1 + 1 + 1 + 1 + 1 + 4 + 1 + 1 + 1 + 4 + 4;
            Assert.Equal(1, p[siteCount]);
            p[siteCount + 3] = 6;
            AssertBad(p);
        }

        [Fact]
        public void Out_of_range_values_are_clamped()
        {
            var s = Sample();
            s.TraceChance = 250;
            s.Bars = 9;
            s.KeysFound = 40;
            s.IntoMinute = 99f;
            PcState back = RoundTrip(s);
            Assert.Equal((byte)100, back.TraceChance);
            Assert.Equal((byte)3, back.Bars);
            Assert.Equal((byte)PcState.TotalKeys, back.KeysFound);
            Assert.Equal(30f, back.IntoMinute);
        }

        [Fact]
        public void Content_and_counters_are_told_apart()
        {
            PcState a = Sample(), b = Sample();
            b.TraceSecondsLeft--;
            b.OpenSeconds++;
            Assert.True(a.SameContent(b));
            Assert.False(a.SameCounters(b));
            b = Sample();
            b.IntoMinute += 0.4f; // the same whole second
            Assert.True(a.SameCounters(b));
            b.IntoMinute += 1f;
            Assert.False(a.SameCounters(b));
            b = Sample();
            b.Trace = TraceStatus.Raid;
            Assert.False(a.SameContent(b));
            b = Sample();
            var site = b.Sites[1];
            site.Visited = true;
            b.Sites[1] = site;
            Assert.False(a.SameContent(b));
        }
    }

    public class SiteScheduleTests
    {
        [Fact]
        public void Windows_match_the_game_bounds_included()
        {
            Assert.True(SiteSchedule.IsOpen(SiteWindow.FirstQuarter, 0));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.FirstQuarter, 15));
            Assert.False(SiteSchedule.IsOpen(SiteWindow.FirstQuarter, 16));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.SecondQuarter, 15));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.SecondQuarter, 30));
            Assert.False(SiteSchedule.IsOpen(SiteWindow.SecondQuarter, 14));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.ThirdQuarter, 45));
            Assert.False(SiteSchedule.IsOpen(SiteWindow.ThirdQuarter, 46));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.FourthQuarter, 59));
            Assert.False(SiteSchedule.IsOpen(SiteWindow.FourthQuarter, 0));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.FirstHalf, 30));
            Assert.False(SiteSchedule.IsOpen(SiteWindow.FirstHalf, 31));
            Assert.True(SiteSchedule.IsOpen(SiteWindow.SecondHalf, 30));
            Assert.False(SiteSchedule.IsOpen(SiteWindow.SecondHalf, 29));
        }

        [Fact]
        public void Next_change_of_an_open_site_is_its_close()
        {
            int h, m, away;
            Assert.True(SiteSchedule.NextChange(SiteWindow.FirstQuarter, 10, 5, out h, out m, out away));
            Assert.Equal(10, h);
            Assert.Equal(16, m);
            Assert.Equal(11, away);
        }

        [Fact]
        public void Next_change_of_a_closed_site_crosses_the_hour()
        {
            int h, m, away;
            Assert.True(SiteSchedule.NextChange(SiteWindow.FirstQuarter, 10, 40, out h, out m, out away));
            Assert.Equal(11, h);
            Assert.Equal(0, m);
            Assert.Equal(20, away);
            Assert.True(SiteSchedule.NextChange(SiteWindow.FourthQuarter, 10, 59, out h, out m, out away));
            Assert.Equal(11, h);
            Assert.Equal(0, m);
            Assert.Equal(1, away);
            Assert.True(SiteSchedule.NextChange(SiteWindow.SecondQuarter, 12, 14, out h, out m, out away));
            Assert.Equal(15, m);
            Assert.Equal(1, away);
        }

        [Fact]
        public void No_change_after_the_night_ends()
        {
            int h, m, away;
            // 3:50 AM (hour 15): a first-quarter site would open at 4:00, when the night is over
            Assert.False(SiteSchedule.NextChange(SiteWindow.FirstQuarter, 15, 50, out h, out m, out away));
            // but an open fourth-quarter site does not close before 4:00 either
            Assert.False(SiteSchedule.NextChange(SiteWindow.FourthQuarter, 15, 50, out h, out m, out away));
            Assert.True(SiteSchedule.NextChange(SiteWindow.SecondHalf, 15, 10, out h, out m, out away));
            Assert.Equal(30, m);
        }

        [Fact]
        public void Real_seconds_count_the_part_of_the_minute_already_gone()
        {
            Assert.Equal(330f - 12.5f, SiteSchedule.SecondsAway(11, 12.5f, 30f));
            Assert.Equal(0f, SiteSchedule.SecondsAway(0, 5f, 30f));
            Assert.Equal(17.5f, SiteSchedule.SecondsAway(1, 12.5f, 30f));
        }

        [Fact]
        public void Every_window_has_a_change_within_an_hour()
        {
            for (int w = 0; w <= (int)SiteWindow.SecondHalf; w++)
                for (int min = 0; min < 60; min++)
                {
                    int h, m, away;
                    Assert.True(SiteSchedule.NextChange((SiteWindow)w, 11, min, out h, out m, out away));
                    Assert.InRange(away, 1, 60);
                    Assert.NotEqual(SiteSchedule.IsOpen((SiteWindow)w, min), SiteSchedule.IsOpen((SiteWindow)w, m));
                }
        }
    }

    public class PcCountdownTests
    {
        [Fact]
        public void The_console_counts_on_for_a_short_while_only()
        {
            Assert.Equal(83, PcCountdown.Shown(83, 0, false));
            Assert.Equal(82.5, PcCountdown.Shown(83, 0.5, false));
            Assert.Equal(83 - PcCountdown.MaxCarry, PcCountdown.Shown(83, 10, false));
            Assert.Equal(83, PcCountdown.Shown(83, 0.7, true)); // the host is paused
            Assert.Equal(0, PcCountdown.Shown(1, 1.4, false));
            Assert.Equal(5, PcCountdown.Shown(5, -1, false));
        }

        [Fact]
        public void Clock_text_rounds_up()
        {
            Assert.Equal("1:05", PcCountdown.Clock(64.2));
            Assert.Equal("0:10", PcCountdown.Clock(10));
            Assert.Equal("0:00", PcCountdown.Clock(-3));
            Assert.Equal("12:00", PcCountdown.Clock(720));
        }

        [Fact]
        public void Levels_follow_the_thresholds()
        {
            Assert.Equal(0, PcCountdown.Level(61));
            Assert.Equal(1, PcCountdown.Level(60));
            Assert.Equal(1, PcCountdown.Level(31));
            Assert.Equal(2, PcCountdown.Level(30));
            Assert.Equal(2, PcCountdown.Level(11));
            Assert.Equal(3, PcCountdown.Level(10));
            Assert.Equal(3, PcCountdown.Level(0));
        }
    }

    public class TraceWatchTests
    {
        static PcState State(TraceStatus t, string net, int left, int full = 300)
        {
            return new PcState { Online = t != TraceStatus.Offline, Network = t == TraceStatus.Offline ? "" : net, Trace = t, TraceSecondsLeft = left, TraceFullSeconds = full, TraceChance = 40 };
        }

        static List<TraceNote> Feed(TraceWatch w, params PcState[] states)
        {
            var notes = new List<TraceNote>();
            foreach (PcState s in states) w.Observe(s, notes);
            return notes;
        }

        [Fact]
        public void The_first_state_is_only_the_baseline()
        {
            Assert.Empty(Feed(new TraceWatch(), State(TraceStatus.Running, "A", 25)));
        }

        [Fact]
        public void Thresholds_are_reported_once_each()
        {
            var w = new TraceWatch();
            var notes = Feed(w, State(TraceStatus.Running, "A", 62), State(TraceStatus.Running, "A", 61), State(TraceStatus.Running, "A", 60),
                State(TraceStatus.Running, "A", 59), State(TraceStatus.Running, "A", 31), State(TraceStatus.Running, "A", 30),
                State(TraceStatus.Running, "A", 29), State(TraceStatus.Running, "A", 10), State(TraceStatus.Running, "A", 9));
            Assert.Equal(3, notes.Count);
            Assert.Equal(new[] { 60, 30, 10 }, notes.ConvertAll(n => n.Threshold).ToArray());
            Assert.False(notes[0].Alert);
            Assert.True(notes[1].Alert);
            Assert.True(notes[2].Alert);
            Assert.Equal("Police trace: 10 s left on A", notes[2].Text());
        }

        [Fact]
        public void A_jump_over_several_thresholds_reports_the_lowest()
        {
            var notes = Feed(new TraceWatch(), State(TraceStatus.Running, "A", 70), State(TraceStatus.Running, "A", 8));
            Assert.Single(notes);
            Assert.Equal(10, notes[0].Threshold);
        }

        [Fact]
        public void Start_pause_resume_reset_and_raid()
        {
            var w = new TraceWatch();
            var notes = Feed(w, State(TraceStatus.Offline, "", 0), State(TraceStatus.Running, "A", 300));
            Assert.Equal(TraceNoteKind.Started, Assert.Single(notes).Kind);
            Assert.Contains("40% roll", notes[0].Text());
            notes = Feed(w, State(TraceStatus.Running, "A", 120), State(TraceStatus.Offline, "", 0));
            Assert.Equal(TraceNoteKind.Paused, Assert.Single(notes).Kind);
            Assert.Equal(120, notes[0].SecondsLeft);
            Assert.Equal("A", notes[0].Network);
            notes = Feed(w, State(TraceStatus.Running, "A", 120));
            Assert.Equal(TraceNoteKind.Resumed, Assert.Single(notes).Kind);
            // the roll failed: the game restarts the countdown
            notes = Feed(w, State(TraceStatus.Running, "A", 1), State(TraceStatus.Running, "A", 300));
            Assert.Equal(TraceNoteKind.Threshold, notes[0].Kind);
            Assert.Equal(TraceNoteKind.Reset, notes[1].Kind);
            notes = Feed(w, State(TraceStatus.Running, "A", 0), State(TraceStatus.Raid, "A", 0));
            Assert.Equal(TraceNoteKind.Completed, notes[notes.Count - 1].Kind);
            Assert.True(notes[notes.Count - 1].Alert);
            Assert.Empty(Feed(w, State(TraceStatus.Raid, "A", 0)));
        }

        [Fact]
        public void Waiting_for_the_threats_then_running()
        {
            var w = new TraceWatch();
            var notes = Feed(w, State(TraceStatus.Offline, "", 0), State(TraceStatus.Waiting, "A", 300), State(TraceStatus.Waiting, "A", 300),
                State(TraceStatus.Running, "A", 300));
            Assert.Equal(2, notes.Count);
            Assert.Equal(TraceNoteKind.Waiting, notes[0].Kind);
            Assert.Equal(TraceNoteKind.Began, notes[1].Kind);
        }

        [Fact]
        public void Switching_networks_starts_a_new_trace()
        {
            var w = new TraceWatch();
            var notes = Feed(w, State(TraceStatus.Running, "A", 100), State(TraceStatus.Running, "B", 200, 200));
            Assert.Equal(TraceNoteKind.Started, Assert.Single(notes).Kind);
            Assert.Equal("B", notes[0].Network);
        }

        [Fact]
        public void Reset_forgets_the_baseline()
        {
            var w = new TraceWatch();
            Feed(w, State(TraceStatus.Running, "A", 100));
            w.Reset();
            Assert.Empty(Feed(w, State(TraceStatus.Running, "A", 5)));
        }
    }

    public class PcStateSenderTests
    {
        [Fact]
        public void Sends_on_change_and_ticks_once_a_second()
        {
            var sender = new PcStateSender();
            var sent = new List<PcState>();
            System.Func<IMessage, bool> send = m => { sent.Add(((PcStateMsg)m).State); return true; };
            PcState s = PcStateCodecTests.Sample();
            Assert.True(sender.Update(s, 10.0, send)); // the first state
            Assert.False(sender.Update(s, 10.1, send)); // nothing changed
            s.TraceSecondsLeft--;
            Assert.False(sender.Update(s, 10.5, send)); // a countdown only: wait for the tick
            Assert.True(sender.Update(s, 11.0, send));
            s.Url = "other.ann";
            Assert.False(sender.Update(s, 11.1, send)); // content: at most every 0.25 s
            Assert.True(sender.Update(s, 11.25, send));
            Assert.Equal("other.ann", sent[sent.Count - 1].Url);
            sender.RequestFull();
            Assert.True(sender.Update(s, 11.26, send)); // after Ready: at once
            Assert.Equal(4, sender.Sent);
            s.Url = "changed again";
            Assert.NotEqual(s.Url, sent[sent.Count - 1].Url); // the message holds a copy
        }

        [Fact]
        public void A_failed_send_is_retried()
        {
            var sender = new PcStateSender();
            bool ok = false;
            System.Func<IMessage, bool> send = m => ok;
            PcState s = PcStateCodecTests.Sample();
            Assert.False(sender.Update(s, 1, send));
            ok = true;
            Assert.True(sender.Update(s, 1.01, send));
            Assert.Equal(1, sender.Sent);
        }
    }

    /// <summary>The PC state travels over both transports' session stacks.</summary>
    public class PcStateSessionTests
    {
        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Operator };
        }

        static void Exchange(HostSession host, GuestSession guest, ManualClock clock)
        {
            var got = new List<IMessage>();
            guest.MessageReceived += got.Add;
            for (int i = 0; i < 8 && guest.State != GuestState.Connected; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            PcState s = PcStateCodecTests.Sample();
            for (int i = 0; i < PcState.MaxSites - 2; i++) s.Sites.Add(new SiteInfo { Title = "Site " + i, Url = new string('x', 40) + ".ann", Window = (SiteWindow)(i % 6) });
            Assert.True(host.Send(new PcStateMsg { State = s }));
            for (int i = 0; i < 3; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            PcState back = Assert.IsType<PcStateMsg>(Assert.Single(got)).State;
            Assert.True(back.SameContent(s));
            Assert.Equal(PcState.MaxSites, back.Sites.Count);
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

        [Fact]
        public void Operator_mode_needs_protocol_1_4()
        {
            var ctx = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Operator };
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 4 }, ctx).Accepted);
            HandshakeDecision d = Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 3 }, ctx);
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject);
            Assert.Contains("1.4", d.Detail);
        }
    }
}
