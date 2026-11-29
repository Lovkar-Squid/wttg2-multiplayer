using System.Collections.Generic;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class HandshakeTests
    {
        static HostHandshakeContext Host(string password = "", bool slotTaken = false, string token = null, bool connected = true)
        {
            return new HostHandshakeContext
            {
                GameBuildId = "build-1", PasswordHash = PasswordHash.Compute(password), Mode = ModeId.GhostTest,
                SlotTaken = slotTaken, SlotConnected = slotTaken && connected, SlotToken = token,
            };
        }

        static HelloMsg Hello(string password = "", string build = "build-1", string token = "")
        {
            return new HelloMsg
            {
                GameBuildId = build, PasswordHash = PasswordHash.Compute(password), ResumeToken = token,
                PlayerName = "g", ModVersion = "0.1.0", Mode = ModeId.GhostTest,
            };
        }

        [Fact]
        public void Ok()
        {
            HandshakeDecision d = Handshake.Evaluate(Hello(), Host());
            Assert.True(d.Accepted);
            Assert.False(d.Resume);
        }

        [Fact]
        public void Ok_with_password()
        {
            Assert.True(Handshake.Evaluate(Hello("pw"), Host("pw")).Accepted);
        }

        [Fact]
        public void Bad_magic()
        {
            HelloMsg h = Hello();
            h.Magic = 1;
            Assert.Equal(RejectReason.BadMagic, Handshake.Evaluate(h, Host()).Reject);
        }

        [Fact]
        public void Proto_major_mismatch()
        {
            HelloMsg h = Hello();
            h.ProtoMajor = (ushort)(ProtocolInfo.ProtoMajor + 1);
            Assert.Equal(RejectReason.ProtocolMismatch, Handshake.Evaluate(h, Host()).Reject);
        }

        [Fact]
        public void Proto_minor_difference_is_accepted()
        {
            HelloMsg h = Hello();
            h.ProtoMinor = (ushort)(ProtocolInfo.ProtoMinor + 3);
            Assert.True(Handshake.Evaluate(h, Host()).Accepted);
        }

        [Fact]
        public void Build_id_mismatch()
        {
            Assert.Equal(RejectReason.GameBuildMismatch, Handshake.Evaluate(Hello(build: "build-2"), Host()).Reject);
        }

        [Fact]
        public void Empty_build_id_on_either_side_is_rejected()
        {
            Assert.Equal(RejectReason.GameBuildMismatch, Handshake.Evaluate(Hello(build: ""), Host()).Reject);
            HostHandshakeContext h = Host();
            h.GameBuildId = "";
            Assert.Equal(RejectReason.GameBuildMismatch, Handshake.Evaluate(Hello(), h).Reject);
        }

        [Fact]
        public void Wrong_or_missing_password()
        {
            Assert.Equal(RejectReason.WrongPassword, Handshake.Evaluate(Hello("nope"), Host("pw")).Reject);
            Assert.Equal(RejectReason.WrongPassword, Handshake.Evaluate(Hello(""), Host("pw")).Reject);
        }

        [Fact]
        public void Password_given_to_a_host_without_one_is_fine()
        {
            Assert.True(Handshake.Evaluate(Hello("extra"), Host("")).Accepted);
        }

        [Fact]
        public void Mode_mismatch()
        {
            HelloMsg h = Hello();
            h.Mode = ModeId.Director;
            Assert.Equal(RejectReason.ModeMismatch, Handshake.Evaluate(h, Host()).Reject);
        }

        [Fact]
        public void Second_guest_is_rejected()
        {
            Assert.Equal(RejectReason.SessionFull, Handshake.Evaluate(Hello(), Host(slotTaken: true, token: "t1")).Reject);
            Assert.Equal(RejectReason.SessionFull, Handshake.Evaluate(Hello(token: "other"), Host(slotTaken: true, token: "t1")).Reject);
        }

        [Fact]
        public void A_new_join_takes_over_a_lost_slot()
        {
            HandshakeDecision d = Handshake.Evaluate(Hello(), Host(slotTaken: true, token: "t1", connected: false));
            Assert.True(d.Accepted);
            Assert.False(d.Resume);
            Assert.True(d.TakeOver);
        }

        [Fact]
        public void Take_over_still_needs_the_password()
        {
            Assert.Equal(RejectReason.WrongPassword, Handshake.Evaluate(Hello("bad"), Host("pw", slotTaken: true, token: "t1", connected: false)).Reject);
        }

        [Fact]
        public void Matching_token_resumes_the_slot()
        {
            HandshakeDecision d = Handshake.Evaluate(Hello(token: "t1"), Host(slotTaken: true, token: "t1"));
            Assert.True(d.Accepted);
            Assert.True(d.Resume);
        }

        [Fact]
        public void Stale_token_with_a_free_slot_is_a_fresh_join()
        {
            HandshakeDecision d = Handshake.Evaluate(Hello(token: "old"), Host());
            Assert.True(d.Accepted);
            Assert.False(d.Resume);
        }

        [Fact]
        public void Password_hash_is_stable_and_empty_for_no_password()
        {
            Assert.Equal("", PasswordHash.Compute(""));
            Assert.Equal(PasswordHash.Compute("a"), PasswordHash.Compute("a"));
            Assert.NotEqual(PasswordHash.Compute("a"), PasswordHash.Compute("b"));
            Assert.Equal(64, PasswordHash.Compute("a").Length);
        }
    }

    public class HeartbeatTests
    {
        [Fact]
        public void Pings_once_per_interval()
        {
            var hb = new Heartbeat();
            hb.Reset(10);
            PingMsg p;
            Assert.True(hb.TryMakePing(10, out p));
            Assert.False(hb.TryMakePing(10.5, out p));
            Assert.True(hb.TryMakePing(11.01, out p));
            Assert.Equal(2u, p.Seq);
        }

        [Fact]
        public void Times_out_after_five_seconds_of_silence()
        {
            var hb = new Heartbeat();
            hb.Reset(0);
            Assert.False(hb.IsTimedOut(4.9));
            hb.OnReceived(4.0);
            Assert.False(hb.IsTimedOut(8.9));
            Assert.True(hb.IsTimedOut(9.1));
        }

        [Fact]
        public void Rtt_from_pong()
        {
            var hb = new Heartbeat();
            hb.Reset(0);
            PingMsg p;
            hb.TryMakePing(1.0, out p);
            hb.OnPong(new PongMsg { Seq = p.Seq, EchoMs = p.SentMs }, 1.08);
            Assert.InRange(hb.RttMs, 79, 81);
        }
    }

    public class ResumeSlotTests
    {
        [Fact]
        public void Token_accepted_inside_the_window_and_expires_after()
        {
            var s = new ResumeSlot();
            string t = s.Issue();
            Assert.Equal(32, t.Length);
            Assert.True(s.Taken);
            s.MarkLost(100);
            Assert.False(s.IsExpired(219));
            Assert.Equal(20, s.SecondsLeft(200), 3);
            Assert.True(s.IsExpired(220.5));
            s.MarkResumed();
            Assert.False(s.IsExpired(1000));
        }

        [Fact]
        public void Tokens_are_random()
        {
            var a = new ResumeSlot();
            var b = new ResumeSlot();
            Assert.NotEqual(a.Issue(), b.Issue());
        }
    }

    /// <summary>Host + guest sessions over the deterministic in-memory transport with a manual clock.</summary>
    public class SessionFlowTests
    {
        readonly MemoryNetwork net = new MemoryNetwork();
        readonly ManualClock clock = new ManualClock { Now = 100 };
        readonly HostSession host;
        readonly GuestSession guest;
        readonly List<IMessage> hostGot = new List<IMessage>();
        readonly List<IMessage> guestGot = new List<IMessage>();

        public SessionFlowTests()
        {
            host = new HostSession(new MemoryTransport(net), new SessionConfig { PlayerName = "Host", ModVersion = "0.1.0", GameBuildId = "b1", Password = "pw" }, clock.Get);
            guest = NewGuest("pw", "b1");
            host.MessageReceived += hostGot.Add;
            host.Start(26950);
        }

        GuestSession NewGuest(string password, string build)
        {
            var g = new GuestSession(new MemoryTransport(net), new SessionConfig { PlayerName = "Guest", ModVersion = "0.1.0", GameBuildId = build, Password = password }, clock.Get);
            g.MessageReceived += guestGot.Add;
            return g;
        }

        void Pump(int frames = 4, double dt = 0.05, params GuestSession[] guests)
        {
            for (int i = 0; i < frames; i++)
            {
                clock.Now += dt;
                guest.Tick();
                foreach (GuestSession g in guests) g.Tick();
                host.Tick();
            }
        }

        void Join()
        {
            guest.Connect("127.0.0.1", 26950);
            Pump();
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.Equal(HostState.GuestConnected, host.State);
        }

        [Fact]
        public void Welcome_carries_the_hosts_cheat_switch()
        {
            Assert.False(host.Cheats);
            host.Cheats = true;
            Join();
            Assert.True(guest.Welcome.Cheats);
        }

        [Fact]
        public void Welcome_says_no_cheats_by_default()
        {
            Join();
            Assert.False(guest.Welcome.Cheats);
        }

        [Fact]
        public void Join_exchanges_welcome_and_messages()
        {
            host.SetPhase(GamePhase.Live, true, false);
            Join();
            Assert.Equal("Guest", host.GuestName);
            Assert.Equal("Host", guest.Welcome.HostName);
            Assert.Equal(GamePhase.Live, guest.HostPhase);
            Assert.True(guest.HostLeetMode);
            Assert.False(guest.Welcome.Resumed);
            Assert.False(string.IsNullOrEmpty(guest.ResumeToken));

            guest.Send(new ChatMsg { Text = "to host" });
            host.Send(new ChatMsg { Text = "to guest" });
            Pump();
            Assert.Equal("to host", Assert.IsType<ChatMsg>(Assert.Single(hostGot)).Text);
            Assert.Equal("to guest", Assert.IsType<ChatMsg>(Assert.Single(guestGot)).Text);
            Assert.True(host.RttMs >= 0);
            Assert.True(guest.RttMs >= 0);
        }

        [Fact]
        public void Phase_changes_follow_the_host()
        {
            Join();
            var seen = new List<PhaseChangedMsg>();
            guest.HostPhaseChanged += seen.Add;
            host.SetPhase(GamePhase.Loading, false, false);
            host.SetPhase(GamePhase.Live, false, false);
            host.SetPhase(GamePhase.Live, false, true);
            Pump();
            Assert.Equal(3, seen.Count);
            Assert.True(guest.HostPaused);
            Assert.Equal(GamePhase.Live, guest.HostPhase);
        }

        [Fact]
        public void Ready_marks_the_guest_ready()
        {
            Join();
            guest.Send(new ReadyMsg());
            Pump();
            Assert.True(host.GuestReady);
        }

        [Fact]
        public void Wrong_password_is_rejected_end_to_end()
        {
            GuestSession bad = NewGuest("wrong", "b1");
            RejectMsg rej = null;
            bad.Rejected += r => rej = r;
            bad.Connect("127.0.0.1", 26950);
            Pump(4, 0.05, bad);
            Assert.Equal(GuestState.Failed, bad.State);
            Assert.Equal(RejectReason.WrongPassword, rej.Reason);
            Assert.Contains("wrong password", bad.LastError);
            Assert.Equal(HostState.Listening, host.State);
        }

        [Fact]
        public void Build_mismatch_is_rejected_end_to_end()
        {
            GuestSession bad = NewGuest("pw", "other-build");
            bad.Connect("127.0.0.1", 26950);
            Pump(4, 0.05, bad);
            Assert.Equal(GuestState.Failed, bad.State);
            Assert.Contains("game builds differ", bad.LastError);
        }

        [Fact]
        public void Second_guest_is_rejected_end_to_end()
        {
            Join();
            GuestSession second = NewGuest("pw", "b1");
            second.Connect("127.0.0.1", 26950);
            Pump(4, 0.05, second);
            Assert.Equal(GuestState.Failed, second.State);
            Assert.Contains("already has a guest", second.LastError);
            Assert.Equal(GuestState.Connected, guest.State);
        }

        [Fact]
        public void Silent_link_times_out_and_the_guest_resumes_with_its_token()
        {
            Join();
            string token = guest.ResumeToken;
            bool lostOnHost = false, lostOnGuest = false;
            host.GuestLost += _ => lostOnHost = true;
            guest.ConnectionLost += _ => lostOnGuest = true;

            net.CutAll();
            Pump(60, 0.1); // 6 s of silence
            Assert.True(lostOnHost);
            Assert.True(lostOnGuest);
            Assert.Equal(HostState.GuestLost, host.State);
            Assert.Equal(GuestState.Reconnecting, guest.State);

            // The link comes back: the next retry reconnects with the same token.
            net.ResetCutLinks();
            Pump(30, 0.1);
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.True(guest.Welcome.Resumed);
            Assert.Equal(token, guest.ResumeToken);
            Assert.Equal(HostState.GuestConnected, host.State);
        }

        [Fact]
        public void Restarted_guest_takes_over_its_lost_slot_and_the_old_token_is_dead()
        {
            Join();
            string oldToken = guest.ResumeToken;
            net.CutAll();
            Pump(60, 0.1);
            Assert.Equal(HostState.GuestLost, host.State);

            // The friend's game was restarted: a fresh process without the token joins inside the window.
            GuestSession restarted = NewGuest("pw", "b1");
            restarted.Connect("127.0.0.1", 26950);
            Pump(4, 0.05, restarted);
            Assert.Equal(GuestState.Connected, restarted.State);
            Assert.False(restarted.Welcome.Resumed);
            Assert.NotEqual(oldToken, restarted.ResumeToken);
            Assert.Equal(HostState.GuestConnected, host.State);

            // The old process comes back with the old token: the slot is connected now, so it is refused.
            net.ResetCutLinks();
            Pump(40, 0.1);
            Assert.Equal(GuestState.Failed, guest.State);
            Assert.Contains("already has a guest", guest.LastError);
            Assert.Equal(GuestState.Connected, restarted.State);
        }

        [Fact]
        public void Slot_expires_after_the_window_and_a_fresh_join_works()
        {
            Join();
            string oldToken = guest.ResumeToken;
            string left = null;
            host.GuestLeft += r => left = r;
            net.CutAll();
            Pump(60, 0.1);
            guest.Leave("gave up");
            net.ResetCutLinks();
            clock.Now += 121;
            host.Tick();
            Assert.NotNull(left);
            Assert.Equal(HostState.Listening, host.State);

            GuestSession again = NewGuest("pw", "b1");
            again.Connect("127.0.0.1", 26950);
            Pump(4, 0.05, again);
            Assert.Equal(GuestState.Connected, again.State);
            Assert.False(again.Welcome.Resumed);
            Assert.NotEqual(oldToken, again.ResumeToken);
        }

        [Fact]
        public void Guest_gives_up_after_the_resume_window()
        {
            Join();
            net.CutAll();
            host.Stop("host quit"); // nothing reaches the guest: link is cut
            Pump(60, 0.1);
            Assert.Equal(GuestState.Reconnecting, guest.State);
            for (int i = 0; i < 70; i++) Pump(1, 2.0);
            Assert.Equal(GuestState.Failed, guest.State);
            Assert.Contains("could not reconnect", guest.LastError);
            Assert.True(guest.Attempts > 10);
        }

        [Fact]
        public void Bye_frees_the_slot()
        {
            Join();
            string reason = null;
            host.GuestLeft += r => reason = r;
            guest.Leave("done");
            Pump();
            Assert.Equal("done", reason);
            Assert.Equal(HostState.Listening, host.State);
            Assert.False(host.Slot.Taken);
        }

        [Fact]
        public void Host_stop_ends_the_guest_session()
        {
            Join();
            host.Stop("bye now");
            Pump();
            Assert.Equal(GuestState.Failed, guest.State);
            Assert.Contains("host ended the session", guest.LastError);
        }

        [Fact]
        public void First_connect_fails_without_a_host_unless_a_window_is_set()
        {
            var lonely = new GuestSession(new MemoryTransport(net), new SessionConfig { GameBuildId = "b" }, clock.Get);
            lonely.Connect("127.0.0.1", 1);
            lonely.Tick();
            Assert.Equal(GuestState.Failed, lonely.State);

            var patient = new GuestSession(new MemoryTransport(net), new SessionConfig { GameBuildId = "b" }, clock.Get) { InitialConnectWindow = 10 };
            patient.Connect("127.0.0.1", 2);
            patient.Tick();
            Assert.Equal(GuestState.Connecting, patient.State);
            var late = new HostSession(new MemoryTransport(net), new SessionConfig { GameBuildId = "b" }, clock.Get);
            late.Start(2);
            for (int i = 0; i < 20; i++)
            {
                clock.Now += 0.25;
                patient.Tick();
                late.Tick();
            }
            Assert.Equal(GuestState.Connected, patient.State);
        }

        [Fact]
        public void Handshake_timeout_drops_silent_connections()
        {
            var silent = new MemoryTransport(net);
            int id = silent.Connect("127.0.0.1", 26950);
            string why = null;
            silent.Disconnected += (c, r) => why = r;
            Pump(4, 2.0); // > HandshakeTimeout (5 s) after the host saw the connection
            silent.Poll(100);
            Assert.NotNull(why);
            Assert.True(id > 0);
        }
    }
}
