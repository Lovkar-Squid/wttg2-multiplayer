using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Real sockets on 127.0.0.1 (port 0 = any free port), two transports in one process.</summary>
    public class TcpLoopbackTests
    {
        static readonly Stopwatch Watch = Stopwatch.StartNew();

        static double Now() { return Watch.Elapsed.TotalSeconds; }

        static void PumpUntil(Func<bool> done, double seconds, params Action[] ticks)
        {
            double end = Now() + seconds;
            while (!done())
            {
                if (Now() > end) throw new TimeoutException("condition not reached in " + seconds + " s");
                foreach (Action t in ticks) t();
                Thread.Sleep(2);
            }
        }

        [Fact]
        public void Raw_transports_exchange_1000_messages_in_order_both_ways()
        {
            using (var server = new TcpTransport())
            using (var client = new TcpTransport())
            {
                int serverConn = 0, clientConn = 0;
                var atServer = new List<byte[]>();
                var atClient = new List<byte[]>();
                server.Connected += id => serverConn = id;
                server.Received += (id, p) => atServer.Add(p);
                client.Connected += id => clientConn = id;
                client.Received += (id, p) => atClient.Add(p);

                server.Listen(0);
                client.Connect("127.0.0.1", server.ListenPort);
                PumpUntil(() => serverConn > 0 && clientConn > 0, 10, () => server.Poll(100), () => client.Poll(100));

                for (int i = 0; i < 1000; i++)
                {
                    client.Send(clientConn, Codec.Encode(new ChatMsg { Text = "c" + i }));
                    server.Send(serverConn, Codec.Encode(new ChatMsg { Text = "s" + i }));
                }
                PumpUntil(() => atServer.Count == 1000 && atClient.Count == 1000, 20, () => server.Poll(1000), () => client.Poll(1000));

                MsgType t;
                for (int i = 0; i < 1000; i++)
                {
                    Assert.Equal("c" + i, ((ChatMsg)Codec.Decode(atServer[i], out t)).Text);
                    Assert.Equal("s" + i, ((ChatMsg)Codec.Decode(atClient[i], out t)).Text);
                }
            }
        }

        [Fact]
        public void Disconnect_flushes_queued_data_first()
        {
            using (var server = new TcpTransport())
            using (var client = new TcpTransport())
            {
                int serverConn = 0, clientConn = 0;
                var got = new List<byte[]>();
                string closed = null;
                server.Connected += id => serverConn = id;
                client.Connected += id => clientConn = id;
                client.Received += (id, p) => got.Add(p);
                client.Disconnected += (id, r) => closed = r;
                server.Listen(0);
                client.Connect("127.0.0.1", server.ListenPort);
                PumpUntil(() => serverConn > 0 && clientConn > 0, 10, () => server.Poll(100), () => client.Poll(100));

                // The client keeps talking while the server closes: the server's last message must still arrive.
                for (int i = 0; i < 50; i++) client.Send(clientConn, new byte[] { 1, 2, 3 });
                server.Send(serverConn, Codec.Encode(new RejectMsg { Reason = RejectReason.WrongPassword }));
                server.Disconnect(serverConn, "rejected");
                PumpUntil(() => closed != null, 10, () => server.Poll(100), () => client.Poll(100));
                Assert.Single(got);
            }
        }

        [Fact]
        public void Connect_to_a_closed_port_reports_a_failure()
        {
            using (var probe = new TcpTransport())
            using (var client = new TcpTransport())
            {
                probe.Listen(0);
                int port = probe.ListenPort;
                probe.Close();
                string why = null;
                client.Disconnected += (id, r) => why = r;
                client.Connect("127.0.0.1", port);
                PumpUntil(() => why != null, 10, () => client.Poll(10));
                Assert.Contains("connect", why);
            }
        }

        [Fact]
        public void Garbage_bytes_close_the_connection()
        {
            using (var server = new TcpTransport())
            {
                string why = null;
                server.Disconnected += (id, r) => why = r;
                server.Listen(0);
                using (var raw = new System.Net.Sockets.TcpClient())
                {
                    raw.Connect("127.0.0.1", server.ListenPort);
                    raw.GetStream().Write(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, 0, 0 }, 0, 6); // 2 GB frame
                    PumpUntil(() => why != null, 10, () => server.Poll(10));
                }
                Assert.Contains("protocol error", why);
            }
        }

        [Fact]
        public void Host_stop_reaches_the_guest_as_bye_over_tcp()
        {
            using (var ht = new TcpTransport())
            using (var gt = new TcpTransport())
            {
                var host = new HostSession(ht, new SessionConfig { GameBuildId = "b" }, Now);
                host.Start(0);
                var guest = new GuestSession(gt, new SessionConfig { GameBuildId = "b" }, Now);
                guest.Connect("127.0.0.1", ht.ListenPort);
                PumpUntil(() => guest.IsConnected && host.HasGuest, 10, host.Tick, guest.Tick);
                host.Stop("host quit");
                PumpUntil(() => guest.State == GuestState.Failed, 10, guest.Tick);
                Assert.Contains("host ended the session", guest.LastError);
            }
        }

        [Fact]
        public void Guest_resumes_after_the_host_drops_the_socket()
        {
            using (var ht = new TcpTransport())
            using (var gt = new TcpTransport())
            {
                var host = new HostSession(ht, new SessionConfig { GameBuildId = "b" }, Now);
                host.Start(0);
                var guest = new GuestSession(gt, new SessionConfig { GameBuildId = "b" }, Now) { RetryInterval = 0.2 };
                guest.Connect("127.0.0.1", ht.ListenPort);
                PumpUntil(() => guest.IsConnected && host.HasGuest, 10, host.Tick, guest.Tick);
                string token = guest.ResumeToken;

                // Simulate a network fault: the host's socket to the guest dies without a Bye.
                var f = typeof(HostSession).GetField("guestConn", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                ht.Disconnect((int)f.GetValue(host), "fault injection");
                PumpUntil(() => guest.State == GuestState.Reconnecting || host.State == HostState.GuestLost, 10, host.Tick, guest.Tick);
                PumpUntil(() => guest.IsConnected && host.HasGuest, 15, host.Tick, guest.Tick);
                Assert.True(guest.Welcome.Resumed);
                Assert.Equal(token, guest.ResumeToken);
                host.Stop("end");
            }
        }

        [Fact]
        public void Sessions_handshake_and_reject_over_tcp()
        {
            var hostCfg = new SessionConfig { PlayerName = "H", ModVersion = "0.1.0", GameBuildId = "b", Password = "pw" };
            using (var ht = new TcpTransport())
            using (var gt = new TcpTransport())
            using (var bt = new TcpTransport())
            {
                var host = new HostSession(ht, hostCfg, Now);
                host.Start(0);
                var guest = new GuestSession(gt, new SessionConfig { PlayerName = "G", ModVersion = "0.1.0", GameBuildId = "b", Password = "pw" }, Now);
                var bad = new GuestSession(bt, new SessionConfig { PlayerName = "B", ModVersion = "0.1.0", GameBuildId = "b", Password = "x" }, Now);
                guest.Connect("127.0.0.1", ht.ListenPort);
                PumpUntil(() => guest.IsConnected && host.HasGuest, 10, host.Tick, guest.Tick);

                bad.Connect("127.0.0.1", ht.ListenPort);
                PumpUntil(() => bad.State == GuestState.Failed, 10, host.Tick, guest.Tick, bad.Tick);
                Assert.Contains("wrong password", bad.LastError);

                var got = new List<IMessage>();
                host.MessageReceived += got.Add;
                for (int i = 0; i < 1000; i++) guest.Send(new ChatMsg { Text = i.ToString() });
                PumpUntil(() => got.Count == 1000, 20, host.Tick, guest.Tick);
                for (int i = 0; i < 1000; i++) Assert.Equal(i.ToString(), ((ChatMsg)got[i]).Text);

                PumpUntil(() => host.RttMs >= 0 && guest.RttMs >= 0, 5, host.Tick, guest.Tick);
                guest.Leave("done");
                PumpUntil(() => host.State == HostState.Listening, 10, host.Tick);
                host.Stop("end");
            }
        }
    }
}
