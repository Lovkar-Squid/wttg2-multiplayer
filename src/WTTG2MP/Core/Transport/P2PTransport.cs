using System;
using System.Collections.Generic;
using System.Text;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Transport
{
    /// <summary>
    /// <see cref="ITransport"/> over a packet network with peer ids (<see cref="IP2PNetwork"/>, Steam P2P in the game).
    /// The packet network has no connections, so this class adds a tiny connection layer on top:
    /// <code>
    ///   packet = u8 kind + u32 token (little endian) + body
    ///   Connect (guest -> host)  body = u32 magic "W2P2" + u8 version
    ///   Accept  (host -> guest)  body = empty
    ///   Data    (both)           body = a slice of the framed byte stream (Framing: u32 length + payload)
    ///   Close   (both)           body = UTF-8 reason
    /// </code>
    /// The token is chosen by the connecting side per attempt, so packets of an old connection (a restarted process,
    /// an earlier attempt) never mix with a new one. Data packets carry the same frames as the TCP transport and are
    /// reassembled with <see cref="FrameDecoder"/>, so the message size limit and protocol errors are identical.
    /// Only peers in <see cref="Allowlist"/> are heard; everything else is dropped.
    /// No threads: the network is read in <see cref="Poll"/> on the caller's thread.
    /// </summary>
    public sealed class P2PTransport : ITransport
    {
        public const uint Magic = 0x32503257; // "W2P2" little endian
        public const byte Version = 1;
        public const int HeaderBytes = 5;
        /// <summary>Largest slice of the framed stream per Data packet (Steam's reliable limit is 1 MiB).</summary>
        public const int MaxChunk = 16 * 1024;

        public const byte KindConnect = 1;
        public const byte KindAccept = 2;
        public const byte KindData = 3;
        public const byte KindClose = 4;

        enum EvtKind { Connected, Data, Disconnected }

        struct Evt
        {
            public EvtKind Kind;
            public int Id;
            public byte[] Payload;
            public string Reason;
        }

        sealed class Conn
        {
            public int Id;
            public ulong Peer;
            public uint Token;
            public bool Open;
            public double StartedAt;
            public FrameDecoder Decoder;
        }

        public double ConnectTimeout = 10.0;
        /// <summary>Packets read from the network per Poll at most.</summary>
        public int MaxPacketsPerPoll = 1024;

        readonly IP2PNetwork net;
        readonly Func<double> clock;
        readonly P2PAllowlist allowlist = new P2PAllowlist();
        readonly Queue<Evt> events = new Queue<Evt>();
        readonly Dictionary<int, Conn> conns = new Dictionary<int, Conn>();
        readonly Dictionary<ulong, Conn> byPeer = new Dictionary<ulong, Conn>();
        readonly Dictionary<ulong, double> lastStrayReply = new Dictionary<ulong, double>();
        readonly List<Evt> pollBatch = new List<Evt>();
        readonly List<Conn> scratch = new List<Conn>();
        bool listening;
        int listenPort;
        int nextId;
        bool closed;

        public event Action<int> Connected;
        public event Action<int, string> Disconnected;
        public event Action<int, byte[]> Received;

        public P2PTransport(IP2PNetwork network, Func<double> clock)
        {
            net = network;
            this.clock = clock;
        }

        /// <summary>Peers that may talk to us (see <see cref="P2PAllowlist"/>). Connect adds its target.</summary>
        public P2PAllowlist Allowlist { get { return allowlist; } }

        public bool IsListening { get { return listening; } }

        /// <summary>The value given to <see cref="Listen"/> (P2P has no ports; kept for status texts).</summary>
        public int ListenPort { get { return listenPort; } }

        /// <summary>The peer behind a connection id, 0 when unknown.</summary>
        public ulong PeerOf(int connectionId)
        {
            Conn c;
            return conns.TryGetValue(connectionId, out c) ? c.Peer : 0;
        }

        public void Listen(int port)
        {
            if (listening) throw new InvalidOperationException("already listening");
            closed = false;
            listening = true;
            listenPort = port;
        }

        /// <summary>Connects to the peer whose id is <paramref name="host"/> (decimal); the port is ignored.</summary>
        public int Connect(string host, int port)
        {
            closed = false;
            int id = ++nextId;
            ulong peer;
            if (!TryParsePeer(host, out peer) || peer == net.LocalId)
            {
                Push(EvtKind.Disconnected, id, null, peer == net.LocalId && peer != 0 ? "cannot connect to yourself" : "bad peer id '" + host + "'");
                return id;
            }
            allowlist.Allow(peer);
            Conn old;
            if (byPeer.TryGetValue(peer, out old)) Drop(old, "replaced by a new connection", true);
            var c = new Conn { Id = id, Peer = peer, Token = NewToken(), StartedAt = clock() };
            conns[id] = c;
            byPeer[peer] = c;
            var body = new byte[5];
            WriteU32(body, 0, Magic);
            body[4] = Version;
            if (!SendPacket(peer, KindConnect, c.Token, body, 0, body.Length))
                Drop(c, "connect failed: the network refused the packet", false);
            return id;
        }

        public void Send(int connectionId, byte[] payload)
        {
            Conn c;
            if (!conns.TryGetValue(connectionId, out c) || !c.Open) return;
            byte[] frame = Framing.Frame(payload);
            for (int off = 0; off < frame.Length; off += MaxChunk)
            {
                int n = Math.Min(MaxChunk, frame.Length - off);
                if (!SendPacket(c.Peer, KindData, c.Token, frame, off, n))
                {
                    Drop(c, "send failed: the network refused a packet", true);
                    return;
                }
            }
        }

        public void Disconnect(int connectionId, string reason)
        {
            Conn c;
            if (!conns.TryGetValue(connectionId, out c)) return;
            Drop(c, reason ?? "closed", true);
        }

        /// <summary>The network reports that the session with <paramref name="peer"/> failed (Steam:
        /// P2PSessionConnectFail_t). Its connection is closed with <paramref name="reason"/>.</summary>
        public void PeerFailed(ulong peer, string reason)
        {
            Conn c;
            if (!byPeer.TryGetValue(peer, out c)) return;
            Drop(c, reason, false);
        }

        public int Poll(int maxEvents)
        {
            ReadNetwork();
            CheckTimeouts();

            pollBatch.Clear();
            while (events.Count > 0 && pollBatch.Count < maxEvents) pollBatch.Add(events.Dequeue());
            // Same contract as TcpTransport: a throwing handler does not drop the rest of the batch.
            Exception first = null;
            for (int i = 0; i < pollBatch.Count; i++)
            {
                Evt e = pollBatch[i];
                try
                {
                    switch (e.Kind)
                    {
                        case EvtKind.Connected:
                            if (Connected != null) Connected(e.Id);
                            break;
                        case EvtKind.Data:
                            if (Received != null) Received(e.Id, e.Payload);
                            break;
                        case EvtKind.Disconnected:
                            if (Disconnected != null) Disconnected(e.Id, e.Reason);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    if (first == null) first = ex;
                }
            }
            int n = pollBatch.Count;
            pollBatch.Clear();
            if (first != null) throw new InvalidOperationException("transport event handler failed: " + first.Message, first);
            return n;
        }

        public void Close()
        {
            scratch.Clear();
            scratch.AddRange(conns.Values);
            for (int i = 0; i < scratch.Count; i++)
            {
                Conn c = scratch[i];
                SendClose(c.Peer, c.Token, "transport closed");
                net.CloseSession(c.Peer);
            }
            scratch.Clear();
            conns.Clear();
            byPeer.Clear();
            events.Clear();
            listening = false;
            listenPort = 0;
            closed = true;
        }

        public void Dispose()
        {
            Close();
        }

        void ReadNetwork()
        {
            for (int i = 0; i < MaxPacketsPerPoll; i++)
            {
                ulong peer;
                byte[] data;
                if (!net.TryReceive(out peer, out data)) return;
                if (closed || data == null || data.Length < HeaderBytes) continue;
                if (!allowlist.IsAllowed(peer)) continue; // not our host / not in our lobby
                byte kind = data[0];
                uint token = ReadU32(data, 1);
                switch (kind)
                {
                    case KindConnect: OnConnectPacket(peer, token, data); break;
                    case KindAccept: OnAcceptPacket(peer, token); break;
                    case KindData: OnDataPacket(peer, token, data); break;
                    case KindClose: OnClosePacket(peer, token, data); break;
                }
            }
        }

        void OnConnectPacket(ulong peer, uint token, byte[] data)
        {
            if (data.Length < HeaderBytes + 5 || ReadU32(data, HeaderBytes) != Magic)
            {
                SendClose(peer, token, "not a WTTG2MP connection");
                return;
            }
            if (data[HeaderBytes + 4] != Version)
            {
                SendClose(peer, token, "transport version " + data[HeaderBytes + 4] + ", expected " + Version + " (update the mod)");
                return;
            }
            if (!listening)
            {
                SendClose(peer, token, "not hosting");
                return;
            }
            Conn c;
            if (byPeer.TryGetValue(peer, out c))
            {
                if (c.Token == token && c.Open)
                {
                    SendPacket(peer, KindAccept, token, null, 0, 0); // duplicate Connect
                    return;
                }
                // The peer started over (restart, retry): its old connection is dead.
                Drop(c, "replaced by a new connection from the same peer", false);
            }
            c = new Conn { Id = ++nextId, Peer = peer, Token = token, Open = true, StartedAt = clock(), Decoder = new FrameDecoder() };
            conns[c.Id] = c;
            byPeer[peer] = c;
            SendPacket(peer, KindAccept, token, null, 0, 0);
            Push(EvtKind.Connected, c.Id, null, null);
        }

        void OnAcceptPacket(ulong peer, uint token)
        {
            Conn c;
            if (!byPeer.TryGetValue(peer, out c) || c.Token != token || c.Open) return;
            c.Open = true;
            c.Decoder = new FrameDecoder();
            Push(EvtKind.Connected, c.Id, null, null);
        }

        void OnDataPacket(ulong peer, uint token, byte[] data)
        {
            Conn c;
            if (!byPeer.TryGetValue(peer, out c) || c.Token != token || !c.Open)
            {
                // A connection we do not know (we restarted, or already closed it): tell the peer once a second
                // so it notices at once instead of waiting for its heartbeat timeout.
                double now = clock();
                double last;
                if (!lastStrayReply.TryGetValue(peer, out last) || now - last >= 1.0)
                {
                    lastStrayReply[peer] = now;
                    SendClose(peer, token, "no such connection");
                }
                return;
            }
            var frames = new List<byte[]>();
            try
            {
                c.Decoder.Push(data, HeaderBytes, data.Length - HeaderBytes, frames);
            }
            catch (ProtocolException e)
            {
                Drop(c, "protocol error: " + e.Message, true);
                return;
            }
            for (int i = 0; i < frames.Count; i++) Push(EvtKind.Data, c.Id, frames[i], null);
        }

        void OnClosePacket(ulong peer, uint token, byte[] data)
        {
            Conn c;
            if (!byPeer.TryGetValue(peer, out c) || c.Token != token) return;
            string why = data.Length > HeaderBytes ? Encoding.UTF8.GetString(data, HeaderBytes, data.Length - HeaderBytes) : "";
            Drop(c, why.Length > 0 ? "closed by peer (" + why + ")" : "closed by peer", false);
        }

        void CheckTimeouts()
        {
            if (conns.Count == 0) return;
            double now = clock();
            scratch.Clear();
            foreach (Conn c in conns.Values)
                if (!c.Open && now - c.StartedAt > ConnectTimeout) scratch.Add(c);
            for (int i = 0; i < scratch.Count; i++)
                Drop(scratch[i], "connect timed out (no answer within " + ConnectTimeout + " s)", true);
            scratch.Clear();
        }

        /// <summary>Removes a connection and reports it; <paramref name="tellPeer"/> sends a Close packet first.</summary>
        void Drop(Conn c, string reason, bool tellPeer)
        {
            Conn cur;
            if (!conns.TryGetValue(c.Id, out cur) || cur != c) return;
            conns.Remove(c.Id);
            Conn p;
            if (byPeer.TryGetValue(c.Peer, out p) && p == c)
            {
                byPeer.Remove(c.Peer);
                if (tellPeer) SendClose(c.Peer, c.Token, reason);
                net.CloseSession(c.Peer);
            }
            Push(EvtKind.Disconnected, c.Id, null, reason);
        }

        void SendClose(ulong peer, uint token, string reason)
        {
            byte[] r = Encoding.UTF8.GetBytes(reason ?? "");
            int n = Math.Min(r.Length, 200);
            SendPacket(peer, KindClose, token, r, 0, n);
        }

        bool SendPacket(ulong peer, byte kind, uint token, byte[] body, int offset, int count)
        {
            var p = new byte[HeaderBytes + count];
            p[0] = kind;
            WriteU32(p, 1, token);
            if (count > 0) Buffer.BlockCopy(body, offset, p, HeaderBytes, count);
            return net.Send(peer, p, p.Length);
        }

        void Push(EvtKind kind, int id, byte[] payload, string reason)
        {
            if (closed) return;
            events.Enqueue(new Evt { Kind = kind, Id = id, Payload = payload, Reason = reason });
        }

        /// <summary>A fresh random token per connection (Guid-based: two Random instances made in the same tick, or in
        /// two processes started together, would share a seed).</summary>
        static uint NewToken()
        {
            uint t;
            do t = ReadU32(Guid.NewGuid().ToByteArray(), 0);
            while (t == 0);
            return t;
        }

        public static bool TryParsePeer(string text, out ulong peer)
        {
            peer = 0;
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                peer = ulong.Parse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
                return peer != 0;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        static void WriteU32(byte[] b, int at, uint v)
        {
            b[at] = (byte)v;
            b[at + 1] = (byte)(v >> 8);
            b[at + 2] = (byte)(v >> 16);
            b[at + 3] = (byte)(v >> 24);
        }

        static uint ReadU32(byte[] b, int at)
        {
            return (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));
        }
    }
}
