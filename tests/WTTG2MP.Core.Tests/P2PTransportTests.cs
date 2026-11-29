using System.Collections.Generic;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>In-memory packet network with peer ids, standing in for Steam P2P: reliable, ordered, no threads.</summary>
    public sealed class FakeP2PHub
    {
        internal readonly Dictionary<ulong, FakeP2PNode> Nodes = new Dictionary<ulong, FakeP2PNode>();

        public FakeP2PNode Node(ulong id)
        {
            var n = new FakeP2PNode(this, id);
            Nodes[id] = n; // a new node with an old id = that player's restarted game
            return n;
        }
    }

    public sealed class FakeP2PNode : IP2PNetwork
    {
        readonly FakeP2PHub hub;
        readonly Queue<KeyValuePair<ulong, byte[]>> inbox = new Queue<KeyValuePair<ulong, byte[]>>();
        public readonly List<ulong> ClosedSessions = new List<ulong>();
        public readonly List<byte[]> Sent = new List<byte[]>();
        /// <summary>Drops everything this node sends (peer offline).</summary>
        public bool Mute;

        public FakeP2PNode(FakeP2PHub hub, ulong id)
        {
            this.hub = hub;
            LocalId = id;
        }

        public ulong LocalId { get; private set; }

        public bool Send(ulong peer, byte[] data, int length)
        {
            if (length > 1024 * 1024) return false;
            var copy = new byte[length];
            System.Buffer.BlockCopy(data, 0, copy, 0, length);
            Sent.Add(copy);
            FakeP2PNode to;
            if (!Mute && hub.Nodes.TryGetValue(peer, out to)) to.inbox.Enqueue(new KeyValuePair<ulong, byte[]>(LocalId, copy));
            return true;
        }

        public bool TryReceive(out ulong peer, out byte[] data)
        {
            peer = 0;
            data = null;
            if (inbox.Count == 0) return false;
            KeyValuePair<ulong, byte[]> p = inbox.Dequeue();
            peer = p.Key;
            data = p.Value;
            return true;
        }

        public void CloseSession(ulong peer)
        {
            ClosedSessions.Add(peer);
        }

        /// <summary>Puts a raw packet into this node's inbox as if <paramref name="from"/> sent it.</summary>
        public void Inject(ulong from, byte[] packet)
        {
            inbox.Enqueue(new KeyValuePair<ulong, byte[]>(from, packet));
        }
    }

    public class P2PTransportTests
    {
        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;
        const ulong StrangerId = 76561198000000003;

        readonly FakeP2PHub hub = new FakeP2PHub();
        readonly ManualClock clock = new ManualClock { Now = 10 };

        sealed class Probe
        {
            public readonly P2PTransport T;
            public readonly List<int> Connected = new List<int>();
            public readonly List<KeyValuePair<int, string>> Disconnected = new List<KeyValuePair<int, string>>();
            public readonly List<byte[]> Received = new List<byte[]>();

            public Probe(P2PTransport t)
            {
                T = t;
                t.Connected += Connected.Add;
                t.Disconnected += (id, r) => Disconnected.Add(new KeyValuePair<int, string>(id, r));
                t.Received += (id, p) => Received.Add(p);
            }
        }

        Probe NewHost(ulong id = HostId, params ulong[] lobbyMembers)
        {
            var p = new Probe(new P2PTransport(hub.Node(id), clock.Get));
            p.T.Listen(0);
            foreach (ulong m in lobbyMembers) p.T.Allowlist.Allow(m);
            return p;
        }

        Probe NewGuest(ulong id = GuestId)
        {
            return new Probe(new P2PTransport(hub.Node(id), clock.Get));
        }

        void Pump(params Probe[] ps)
        {
            for (int i = 0; i < 4; i++)
            {
                clock.Now += 0.05;
                foreach (Probe p in ps) p.T.Poll(10000);
            }
        }

        [Fact]
        public void Connect_accept_and_exchange_1000_messages_in_order_both_ways()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            int g = guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            Assert.Equal(new[] { g }, guest.Connected.ToArray());
            int h = Assert.Single(host.Connected);
            Assert.Equal(GuestId, host.T.PeerOf(h));

            for (int i = 0; i < 1000; i++)
            {
                guest.T.Send(g, Codec.Encode(new ChatMsg { Text = "c" + i }));
                host.T.Send(h, Codec.Encode(new ChatMsg { Text = "s" + i }));
            }
            Pump(host, guest);
            Assert.Equal(1000, host.Received.Count);
            Assert.Equal(1000, guest.Received.Count);
            MsgType t;
            for (int i = 0; i < 1000; i++)
            {
                Assert.Equal("c" + i, ((ChatMsg)Codec.Decode(host.Received[i], out t)).Text);
                Assert.Equal("s" + i, ((ChatMsg)Codec.Decode(guest.Received[i], out t)).Text);
            }
        }

        [Fact]
        public void Large_message_is_split_into_chunks_and_reassembled()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            int g = guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            var big = new byte[P2PTransport.MaxChunk * 3 + 123];
            for (int i = 0; i < big.Length; i++) big[i] = (byte)(i * 7);
            big[0] = (byte)MsgType.Chat;
            int before = hub.Nodes[GuestId].Sent.Count;
            guest.T.Send(g, big);
            Assert.Equal(4, hub.Nodes[GuestId].Sent.Count - before);
            Pump(host, guest);
            Assert.Equal(big, Assert.Single(host.Received));
        }

        [Fact]
        public void Host_ignores_peers_outside_its_lobby()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe stranger = NewGuest(StrangerId);
            stranger.T.ConnectTimeout = 1.0;
            stranger.T.Connect(HostId.ToString(), 0);
            Pump(host, stranger);
            Assert.Empty(host.Connected);
            Assert.Empty(stranger.Connected);
            clock.Now += 2;
            Pump(host, stranger);
            Assert.Contains("connect timed out", Assert.Single(stranger.Disconnected).Value);
        }

        [Fact]
        public void Guest_ignores_packets_from_anyone_but_its_host()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            int g = guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            // a stranger forges a Close for the guest's connection: it must have no effect
            var forged = new byte[P2PTransport.HeaderBytes];
            forged[0] = P2PTransport.KindClose;
            hub.Nodes[GuestId].Inject(StrangerId, forged);
            Pump(host, guest);
            Assert.Empty(guest.Disconnected);
            Assert.Equal(new[] { g }, guest.Connected.ToArray());
        }

        [Fact]
        public void Not_listening_answers_with_a_close()
        {
            var notHost = new Probe(new P2PTransport(hub.Node(HostId), clock.Get));
            notHost.T.Allowlist.Allow(GuestId);
            Probe guest = NewGuest();
            guest.T.Connect(HostId.ToString(), 0);
            Pump(notHost, guest);
            Assert.Contains("not hosting", Assert.Single(guest.Disconnected).Value);
        }

        [Fact]
        public void Connect_times_out_when_the_host_is_offline()
        {
            Probe guest = NewGuest();
            guest.T.ConnectTimeout = 3;
            guest.T.Connect(HostId.ToString(), 0); // no node with that id
            Pump(guest);
            Assert.Empty(guest.Disconnected);
            clock.Now += 4;
            Pump(guest);
            Assert.Contains("connect timed out", Assert.Single(guest.Disconnected).Value);
            Assert.Contains(HostId, hub.Nodes[GuestId].ClosedSessions);
        }

        [Fact]
        public void Bad_peer_ids_and_self_fail_at_once()
        {
            Probe guest = NewGuest();
            guest.T.Connect("100.64.0.1", 26950);
            guest.T.Connect(GuestId.ToString(), 0);
            Pump(guest);
            Assert.Equal(2, guest.Disconnected.Count);
            Assert.Contains("bad peer id", guest.Disconnected[0].Value);
            Assert.Contains("yourself", guest.Disconnected[1].Value);
        }

        [Fact]
        public void Disconnect_reaches_the_peer_with_its_reason()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            int g = guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            int h = host.Connected[0];
            host.T.Send(h, Codec.Encode(new ByeMsg { Reason = "bye" }));
            host.T.Disconnect(h, "host stopped");
            Pump(host, guest);
            Assert.Single(guest.Received); // data sent before the close still arrives
            Assert.Equal(g, guest.Disconnected[0].Key);
            Assert.Contains("host stopped", guest.Disconnected[0].Value);
            Assert.Equal("host stopped", Assert.Single(host.Disconnected).Value);
        }

        [Fact]
        public void Restarted_guest_replaces_its_old_connection()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            int first = host.Connected[0];

            Probe again = NewGuest(); // same Steam id, new process, new token
            again.T.Connect(HostId.ToString(), 0);
            Pump(host, again);
            Assert.Equal(2, host.Connected.Count);
            Assert.Equal(first, Assert.Single(host.Disconnected).Key);
            Assert.Single(again.Connected);
        }

        [Fact]
        public void Data_on_an_unknown_connection_gets_a_close_so_the_peer_notices_a_restarted_host()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            int g = guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);

            Probe restarted = NewHost(HostId, GuestId); // the host's game restarted: no connections
            guest.T.Send(g, Codec.Encode(new ChatMsg { Text = "hello?" }));
            Pump(restarted, guest);
            Assert.Empty(restarted.Received);
            Assert.Contains("no such connection", Assert.Single(guest.Disconnected).Value);
        }

        [Fact]
        public void Oversized_frame_is_a_protocol_error()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            // forge a Data packet with the guest's token whose frame header claims 2 MiB
            byte[] connect = hub.Nodes[GuestId].Sent[0];
            var data = new byte[P2PTransport.HeaderBytes + 4];
            data[0] = P2PTransport.KindData;
            System.Buffer.BlockCopy(connect, 1, data, 1, 4);
            data[P2PTransport.HeaderBytes + 2] = 0x20; // 0x00200000 = 2 MiB
            hub.Nodes[HostId].Inject(GuestId, data);
            Pump(host, guest);
            Assert.Contains("protocol error", Assert.Single(host.Disconnected).Value);
            Assert.Single(guest.Disconnected);
        }

        [Fact]
        public void Wrong_magic_or_version_is_refused()
        {
            Probe host = NewHost(HostId, GuestId);
            FakeP2PNode guestNode = hub.Node(GuestId); // raw node: the test reads the host's answer itself
            var bad = new byte[P2PTransport.HeaderBytes + 5];
            bad[0] = P2PTransport.KindConnect;
            bad[1] = 7;
            hub.Nodes[HostId].Inject(GuestId, bad);
            Pump(host);
            Assert.Empty(host.Connected);
            ulong from;
            byte[] reply;
            Assert.True(guestNode.TryReceive(out from, out reply));
            Assert.Equal(P2PTransport.KindClose, reply[0]);
        }

        [Fact]
        public void Session_failure_from_the_network_closes_the_connection()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            int g = guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            guest.T.PeerFailed(HostId, "Steam: the host is not logged in");
            guest.T.PeerFailed(StrangerId, "ignored");
            Pump(guest);
            KeyValuePair<int, string> d = Assert.Single(guest.Disconnected);
            Assert.Equal(g, d.Key);
            Assert.Contains("not logged in", d.Value);
        }

        [Fact]
        public void Close_tells_peers_and_discards_later_events()
        {
            Probe host = NewHost(HostId, GuestId);
            Probe guest = NewGuest();
            guest.T.Connect(HostId.ToString(), 0);
            Pump(host, guest);
            host.T.Close();
            Assert.False(host.T.IsListening);
            Pump(host, guest);
            Assert.Empty(host.Disconnected);
            Assert.Single(guest.Disconnected);
            Assert.Contains(GuestId, hub.Nodes[HostId].ClosedSessions);
        }

        [Fact]
        public void Sessions_handshake_and_resume_over_p2p()
        {
            var hostT = new P2PTransport(hub.Node(HostId), clock.Get);
            hostT.Allowlist.Allow(GuestId);
            var host = new HostSession(hostT, new SessionConfig { PlayerName = "Host", GameBuildId = "b1" }, clock.Get);
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), new SessionConfig { PlayerName = "Guest", GameBuildId = "b1" }, clock.Get);
            var hostGot = new List<IMessage>();
            host.MessageReceived += hostGot.Add;
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            for (int i = 0; i < 6; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.Equal(HostState.GuestConnected, host.State);
            Assert.Equal("Guest", host.GuestName);
            guest.Send(new ChatMsg { Text = "hi" });
            clock.Now += 0.05;
            guest.Tick();
            host.Tick();
            Assert.Equal("hi", Assert.IsType<ChatMsg>(Assert.Single(hostGot)).Text);

            // the link goes silent: both sides time out, the guest resumes with its token
            hub.Nodes[GuestId].Mute = true;
            hub.Nodes[HostId].Mute = true;
            for (int i = 0; i < 140; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(HostState.GuestLost, host.State);
            Assert.Equal(GuestState.Reconnecting, guest.State);
            hub.Nodes[GuestId].Mute = false;
            hub.Nodes[HostId].Mute = false;
            for (int i = 0; i < 300; i++) // the Connect sent while muted was lost: it times out (10 s), then a retry gets through
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.True(guest.Welcome.Resumed);
            Assert.Equal(HostState.GuestConnected, host.State);
        }

        // Review P2P-1: Steam reports a guest whose network is gone as "Disconnected" from the lobby while its P2P
        // resume is still running; revoking it then made the resume impossible.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Guest_that_dropped_off_the_lobby_can_resume_only_while_kept(bool keep)
        {
            var hostT = new P2PTransport(hub.Node(HostId), clock.Get);
            hostT.Allowlist.Allow(GuestId);
            var host = new HostSession(hostT, new SessionConfig { PlayerName = "Host", GameBuildId = "b1" }, clock.Get);
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), new SessionConfig { PlayerName = "Guest", GameBuildId = "b1" }, clock.Get);
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            for (int i = 0; i < 6; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(HostState.GuestConnected, host.State);

            hub.Nodes[GuestId].Mute = true;
            hub.Nodes[HostId].Mute = true;
            hostT.Allowlist.MemberLeft(GuestId, keep); // the lobby's "Disconnected" arrives during the outage
            for (int i = 0; i < 140; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(HostState.GuestLost, host.State);
            hub.Nodes[GuestId].Mute = false;
            hub.Nodes[HostId].Mute = false;
            for (int i = 0; i < 300; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            if (keep)
            {
                Assert.Equal(GuestState.Connected, guest.State);
                Assert.True(guest.Welcome.Resumed);
                Assert.Equal(HostState.GuestConnected, host.State);
            }
            else
            {
                Assert.Equal(GuestState.Reconnecting, guest.State);
                Assert.Equal(HostState.GuestLost, host.State);
            }
        }
    }

    public class P2PAllowlistTests
    {
        [Fact]
        public void Accepts_only_expected_peers()
        {
            var a = new P2PAllowlist();
            a.Allow(42);
            Assert.Equal(P2PSessionDecision.Accept, a.Decide(42, 1));
            Assert.Equal(P2PSessionDecision.RejectUnexpected, a.Decide(43, 1));
        }

        [Fact]
        public void Rejects_zero_and_self_even_when_listed()
        {
            var a = new P2PAllowlist();
            a.Allow(0);
            a.Allow(1);
            Assert.Equal(1, a.Count); // 0 is never stored
            Assert.Equal(P2PSessionDecision.RejectInvalid, a.Decide(0, 1));
            Assert.Equal(P2PSessionDecision.RejectSelf, a.Decide(1, 1));
            Assert.False(a.IsAllowed(0));
        }

        [Fact]
        public void Revoke_and_clear()
        {
            var a = new P2PAllowlist();
            a.Allow(5);
            a.Allow(6);
            a.Revoke(5);
            Assert.Equal(P2PSessionDecision.RejectUnexpected, a.Decide(5, 1));
            Assert.Equal(P2PSessionDecision.Accept, a.Decide(6, 1));
            a.Clear();
            Assert.Equal(P2PSessionDecision.RejectUnexpected, a.Decide(6, 1));
        }

        [Fact]
        public void Member_kept_for_resume_stays_allowed_until_released()
        {
            var a = new P2PAllowlist();
            a.Allow(5);
            a.Allow(6);
            a.MemberLeft(5, true);
            a.MemberLeft(6, false);
            Assert.True(a.IsAllowed(5));
            Assert.False(a.IsAllowed(6));
            Assert.Equal(1, a.KeptCount);
            Assert.Equal(1, a.ReleaseKept());
            Assert.False(a.IsAllowed(5));
            Assert.Equal(0, a.ReleaseKept());
        }

        [Fact]
        public void Kept_member_that_enters_again_is_no_longer_released()
        {
            var a = new P2PAllowlist();
            a.Allow(5);
            a.MemberLeft(5, true);
            a.Allow(5); // back in the lobby
            Assert.Equal(0, a.ReleaseKept());
            Assert.True(a.IsAllowed(5));
            a.MemberLeft(7, true); // never allowed: nothing to keep
            Assert.False(a.IsAllowed(7));
            Assert.Equal(0, a.KeptCount);
        }

        [Fact]
        public void Peer_ids_parse_as_unsigned_decimal_only()
        {
            ulong id;
            Assert.True(P2PTransport.TryParsePeer("76561198000000001", out id));
            Assert.Equal(76561198000000001UL, id);
            Assert.True(P2PTransport.TryParsePeer(" 18446744073709551615 ", out id));
            Assert.False(P2PTransport.TryParsePeer("0", out id));
            Assert.False(P2PTransport.TryParsePeer("-5", out id));
            Assert.False(P2PTransport.TryParsePeer("100.64.0.1", out id));
            Assert.False(P2PTransport.TryParsePeer("18446744073709551616", out id));
            Assert.False(P2PTransport.TryParsePeer("", out id));
        }
    }
}
