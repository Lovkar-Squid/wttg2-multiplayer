using System;
using System.Collections.Generic;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class CodecTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            byte[] payload = Codec.Encode(msg);
            Assert.Equal((byte)msg.Type, payload[0]);
            MsgType type;
            IMessage back = Codec.Decode(payload, out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        [Fact]
        public void Hello_round_trips()
        {
            var m = RoundTrip(new HelloMsg
            {
                ModVersion = "0.1.0", GameBuildId = "a1b2-c3", PlayerName = "Gäst ☺", PasswordHash = "ff00",
                ResumeToken = "tok", Mode = ModeId.Operator, ProtoMinor = 7,
            });
            Assert.Equal(ProtocolInfo.Magic, m.Magic);
            Assert.Equal(ProtocolInfo.ProtoMajor, m.ProtoMajor);
            Assert.Equal((ushort)7, m.ProtoMinor);
            Assert.Equal("0.1.0", m.ModVersion);
            Assert.Equal("a1b2-c3", m.GameBuildId);
            Assert.Equal("Gäst ☺", m.PlayerName);
            Assert.Equal("ff00", m.PasswordHash);
            Assert.Equal("tok", m.ResumeToken);
            Assert.Equal(ModeId.Operator, m.Mode);
        }

        [Fact]
        public void Welcome_round_trips()
        {
            var m = RoundTrip(new WelcomeMsg
            {
                SessionId = 0xDEADBEEF, ResumeToken = "abc", Mode = ModeId.GhostTest, YourRole = Role.Guest,
                HostName = "Host", HostModVersion = "0.1.0", LeetMode = true, HostPhase = GamePhase.Live, Resumed = true,
            });
            Assert.Equal(0xDEADBEEF, m.SessionId);
            Assert.Equal("abc", m.ResumeToken);
            Assert.Equal(Role.Guest, m.YourRole);
            Assert.Equal("Host", m.HostName);
            Assert.Equal("0.1.0", m.HostModVersion);
            Assert.True(m.LeetMode);
            Assert.Equal(GamePhase.Live, m.HostPhase);
            Assert.True(m.Resumed);
        }

        [Fact]
        public void Session_messages_round_trip()
        {
            var rej = RoundTrip(new RejectMsg { Reason = RejectReason.GameBuildMismatch, Detail = "x" });
            Assert.Equal(RejectReason.GameBuildMismatch, rej.Reason);
            Assert.Equal("x", rej.Detail);

            var ping = RoundTrip(new PingMsg { Seq = 42, SentMs = 1234567890123L });
            Assert.Equal(42u, ping.Seq);
            Assert.Equal(1234567890123L, ping.SentMs);

            var pong = RoundTrip(new PongMsg { Seq = 43, EchoMs = -5 });
            Assert.Equal(43u, pong.Seq);
            Assert.Equal(-5L, pong.EchoMs);

            Assert.Equal("bye", RoundTrip(new ByeMsg { Reason = "bye" }).Reason);

            var ph = RoundTrip(new PhaseChangedMsg { Phase = GamePhase.Loading, LeetMode = true, Paused = true });
            Assert.Equal(GamePhase.Loading, ph.Phase);
            Assert.True(ph.LeetMode);
            Assert.True(ph.Paused);

            RoundTrip(new ReadyMsg());
            Assert.Equal("hi", RoundTrip(new ChatMsg { Text = "hi" }).Text);
        }

        [Fact]
        public void AvatarState_round_trips()
        {
            var m = RoundTrip(new AvatarStateMsg
            {
                Seq = 9, Time = 123.456, Body = new Vec3(1.5f, 40.2f, -3f), Head = new Vec3(1.5f, 41f, -3f),
                Yaw = 359.5f, Pitch = -12f, ControllerState = 2, PlayerState = 1, Location = 13, FlashlightOn = true,
            });
            Assert.Equal(9u, m.Seq);
            Assert.Equal(123.456, m.Time);
            Assert.Equal(40.2f, m.Body.Y);
            Assert.Equal(41f, m.Head.Y);
            Assert.Equal(359.5f, m.Yaw);
            Assert.Equal(-12f, m.Pitch);
            Assert.Equal(2, m.ControllerState);
            Assert.Equal(1, m.PlayerState);
            Assert.Equal(13, m.Location);
            Assert.True(m.FlashlightOn);
        }

        [Fact]
        public void Unknown_type_decodes_to_null()
        {
            MsgType type;
            Assert.Null(Codec.Decode(new byte[] { 0xEE, 1, 2, 3 }, out type));
            Assert.Equal((MsgType)0xEE, type);
        }

        [Fact]
        public void Truncated_body_is_a_protocol_error()
        {
            byte[] p = Codec.Encode(new PingMsg { Seq = 1, SentMs = 2 });
            var cut = new byte[p.Length - 3];
            Array.Copy(p, cut, cut.Length);
            MsgType type;
            Assert.Throws<ProtocolException>(() => Codec.Decode(cut, out type));
            Assert.Throws<ProtocolException>(() => Codec.Decode(new byte[0], out type));
        }

        [Fact]
        public void Trailing_bytes_from_a_newer_minor_version_are_ignored()
        {
            byte[] p = Codec.Encode(new ChatMsg { Text = "a" });
            var longer = new byte[p.Length + 5];
            Array.Copy(p, longer, p.Length);
            MsgType type;
            var m = Assert.IsType<ChatMsg>(Codec.Decode(longer, out type));
            Assert.Equal("a", m.Text);
        }
    }

    public class FramingTests
    {
        static byte[] Payload(int n, byte seed)
        {
            var b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = (byte)(seed + i);
            return b;
        }

        [Fact]
        public void Frame_has_little_endian_length_prefix()
        {
            byte[] f = Framing.Frame(Payload(300, 1));
            Assert.Equal(304, f.Length);
            Assert.Equal(0x2C, f[0]);
            Assert.Equal(0x01, f[1]);
            Assert.Equal(0, f[2]);
            Assert.Equal(0, f[3]);
        }

        [Fact]
        public void One_byte_chunks_reassemble()
        {
            var stream = new List<byte>();
            var sent = new List<byte[]>();
            for (int i = 1; i <= 20; i++)
            {
                byte[] p = Payload(i * 37, (byte)i);
                sent.Add(p);
                stream.AddRange(Framing.Frame(p));
            }
            var dec = new FrameDecoder();
            var got = new List<byte[]>();
            byte[] all = stream.ToArray();
            for (int i = 0; i < all.Length; i++) dec.Push(all, i, 1, got);
            Assert.Equal(sent.Count, got.Count);
            for (int i = 0; i < sent.Count; i++) Assert.Equal(sent[i], got[i]);
            Assert.Equal(0, dec.Buffered);
        }

        [Fact]
        public void Coalesced_frames_and_a_split_tail()
        {
            byte[] a = Framing.Frame(Payload(5, 1));
            byte[] b = Framing.Frame(Payload(7, 2));
            byte[] c = Framing.Frame(Payload(9, 3));
            var buf = new byte[a.Length + b.Length + c.Length];
            Buffer.BlockCopy(a, 0, buf, 0, a.Length);
            Buffer.BlockCopy(b, 0, buf, a.Length, b.Length);
            Buffer.BlockCopy(c, 0, buf, a.Length + b.Length, c.Length);

            var dec = new FrameDecoder();
            var got = new List<byte[]>();
            int firstPart = a.Length + b.Length + 6; // both whole frames plus part of the third
            dec.Push(buf, 0, firstPart, got);
            Assert.Equal(2, got.Count);
            dec.Push(buf, firstPart, buf.Length - firstPart, got);
            Assert.Equal(3, got.Count);
            Assert.Equal(Payload(9, 3), got[2]);
        }

        [Fact]
        public void Oversize_frame_is_rejected()
        {
            Assert.Throws<ProtocolException>(() => Framing.Frame(new byte[ProtocolInfo.MaxFrameBytes + 1]));
            var dec = new FrameDecoder();
            int len = ProtocolInfo.MaxFrameBytes + 1;
            var header = new[] { (byte)len, (byte)(len >> 8), (byte)(len >> 16), (byte)(len >> 24) };
            Assert.Throws<ProtocolException>(() => dec.Push(header, 0, 4, new List<byte[]>()));
        }

        [Fact]
        public void Zero_length_frame_is_rejected()
        {
            var dec = new FrameDecoder();
            Assert.Throws<ProtocolException>(() => dec.Push(new byte[4], 0, 4, new List<byte[]>()));
        }

        [Fact]
        public void Max_size_frame_is_accepted()
        {
            byte[] p = Payload(ProtocolInfo.MaxFrameBytes, 0);
            byte[] f = Framing.Frame(p);
            var dec = new FrameDecoder();
            var got = new List<byte[]>();
            dec.Push(f, 0, f.Length, got);
            Assert.Single(got);
            Assert.Equal(p.Length, got[0].Length);
        }
    }
}
