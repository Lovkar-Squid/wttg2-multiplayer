using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Transport
{
    /// <summary>
    /// Raw TCP transport: blocking sockets, one reader and one writer thread per connection, one accept thread when
    /// listening, a lock-protected event queue drained by <see cref="Poll"/>. Only .NET 2.0/3.5 APIs (Mono 2.0
    /// profile of the game).
    /// </summary>
    public sealed class TcpTransport : ITransport
    {
        enum Kind { Connected, Data, Disconnected }

        struct Evt
        {
            public Kind Kind;
            public int Id;
            public byte[] Payload;
            public string Reason;
        }

        public int ConnectTimeoutMs = 5000;
        /// <summary>A connection whose unsent data exceeds this is dropped (the peer stopped reading).</summary>
        public int MaxQueuedBytes = 8 * 1024 * 1024;

        readonly object sync = new object();
        readonly Queue<Evt> events = new Queue<Evt>();
        readonly Dictionary<int, Conn> conns = new Dictionary<int, Conn>();
        readonly List<Evt> pollBatch = new List<Evt>();
        TcpListener listener;
        Thread acceptThread;
        int nextId;
        int listenPort;
        bool closed;

        public event Action<int> Connected;
        public event Action<int, string> Disconnected;
        public event Action<int, byte[]> Received;

        public bool IsListening { get { lock (sync) return listener != null; } }

        public int ListenPort { get { lock (sync) return listenPort; } }

        public void Listen(int port)
        {
            TcpListener l;
            lock (sync)
            {
                if (listener != null) throw new InvalidOperationException("already listening");
                closed = false;
                l = new TcpListener(IPAddress.Any, port);
                l.Start(); // throws SocketException when the port is taken
                listener = l;
                listenPort = ((IPEndPoint)l.LocalEndpoint).Port;
            }
            var t = new Thread(() => AcceptLoop(l));
            t.IsBackground = true;
            t.Name = "WTTG2MP accept";
            acceptThread = t;
            t.Start();
        }

        public int Connect(string host, int port)
        {
            int id;
            lock (sync)
            {
                closed = false;
                id = ++nextId;
            }
            var t = new Thread(() => ConnectWorker(id, host, port));
            t.IsBackground = true;
            t.Name = "WTTG2MP connect";
            t.Start();
            return id;
        }

        public void Send(int connectionId, byte[] payload)
        {
            Conn c;
            lock (sync)
            {
                if (!conns.TryGetValue(connectionId, out c)) return;
            }
            c.Enqueue(Framing.Frame(payload));
        }

        public void Disconnect(int connectionId, string reason)
        {
            Conn c;
            lock (sync)
            {
                if (!conns.TryGetValue(connectionId, out c)) return;
            }
            c.CloseAfterFlush(reason);
        }

        public int Poll(int maxEvents)
        {
            pollBatch.Clear();
            lock (sync)
            {
                while (events.Count > 0 && pollBatch.Count < maxEvents) pollBatch.Add(events.Dequeue());
            }
            // A throwing handler must not drop the rest of the batch: deliver every event, then report the first error.
            Exception first = null;
            for (int i = 0; i < pollBatch.Count; i++)
            {
                Evt e = pollBatch[i];
                try
                {
                    switch (e.Kind)
                    {
                        case Kind.Connected:
                            if (Connected != null) Connected(e.Id);
                            break;
                        case Kind.Data:
                            if (Received != null) Received(e.Id, e.Payload);
                            break;
                        case Kind.Disconnected:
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
            TcpListener l;
            List<Conn> all;
            lock (sync)
            {
                closed = true;
                l = listener;
                listener = null;
                listenPort = 0;
                all = new List<Conn>(conns.Values);
                conns.Clear();
                events.Clear();
            }
            if (l != null)
            {
                try { l.Stop(); } catch (Exception) { }
            }
            // Graceful: what was queued (e.g. a Bye) is still written; the closes finish on the writer threads.
            for (int i = 0; i < all.Count; i++) all[i].CloseAfterFlush("transport closed");
        }

        public void Dispose()
        {
            Close();
        }

        void Push(Evt e)
        {
            lock (sync)
            {
                if (closed) return;
                events.Enqueue(e);
            }
        }

        void AcceptLoop(TcpListener l)
        {
            while (true)
            {
                Socket s;
                try
                {
                    s = l.AcceptSocket();
                }
                catch (Exception)
                {
                    return; // listener stopped
                }
                int id;
                lock (sync)
                {
                    if (closed || listener != l)
                    {
                        SafeClose(s);
                        return;
                    }
                    id = ++nextId;
                }
                Start(id, s);
            }
        }

        void ConnectWorker(int id, string host, int port)
        {
            Socket s = null;
            try
            {
                IPAddress addr = Resolve(host);
                s = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                IAsyncResult ar = s.BeginConnect(new IPEndPoint(addr, port), null, null);
                if (!ar.AsyncWaitHandle.WaitOne(ConnectTimeoutMs, false))
                {
                    SafeClose(s);
                    Push(new Evt { Kind = Kind.Disconnected, Id = id, Reason = "connect timed out (" + host + ":" + port + ")" });
                    return;
                }
                s.EndConnect(ar);
            }
            catch (Exception e)
            {
                if (s != null) SafeClose(s);
                Push(new Evt { Kind = Kind.Disconnected, Id = id, Reason = "connect failed: " + Short(e) });
                return;
            }
            Start(id, s);
        }

        static IPAddress Resolve(string host)
        {
            IPAddress ip;
            if (TryParseIp(host, out ip)) return ip;
            IPAddress[] all = Dns.GetHostAddresses(host);
            for (int i = 0; i < all.Length; i++)
                if (all[i].AddressFamily == AddressFamily.InterNetwork) return all[i];
            if (all.Length > 0) return all[0];
            throw new SocketException((int)SocketError.HostNotFound);
        }

        static bool TryParseIp(string host, out IPAddress ip)
        {
            ip = null;
            try
            {
                ip = IPAddress.Parse(host);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        void Start(int id, Socket s)
        {
            try
            {
                s.NoDelay = true;
            }
            catch (Exception) { }
            var c = new Conn(this, id, s);
            lock (sync)
            {
                if (closed)
                {
                    SafeClose(s);
                    return;
                }
                conns[id] = c;
                events.Enqueue(new Evt { Kind = Kind.Connected, Id = id });
            }
            c.StartThreads();
        }

        void OnConnClosed(Conn c, string reason)
        {
            lock (sync)
            {
                Conn cur;
                if (!conns.TryGetValue(c.Id, out cur) || cur != c) return; // already removed by Close()
                conns.Remove(c.Id);
                if (!closed) events.Enqueue(new Evt { Kind = Kind.Disconnected, Id = c.Id, Reason = reason });
            }
        }

        static void SafeClose(Socket s)
        {
            try { s.Close(); } catch (Exception) { }
        }

        static string Short(Exception e)
        {
            var se = e as SocketException;
            if (se != null) return se.SocketErrorCode + " (" + se.Message + ")";
            return e.GetType().Name + ": " + e.Message;
        }

        sealed class Conn
        {
            readonly TcpTransport owner;
            public readonly int Id;
            readonly Socket socket;
            readonly object qlock = new object();
            readonly Queue<byte[]> outQ = new Queue<byte[]>();
            readonly ManualResetEvent readerDone = new ManualResetEvent(false);
            int queuedBytes;
            bool closeRequested;
            string closeReason;
            int finished; // 0 = open, 1 = closed (reported); written with Interlocked, read through IsFinished

            bool IsFinished { get { return Thread.VolatileRead(ref finished) != 0; } }

            public Conn(TcpTransport owner, int id, Socket socket)
            {
                this.owner = owner;
                Id = id;
                this.socket = socket;
            }

            public void StartThreads()
            {
                var r = new Thread(ReadLoop);
                r.IsBackground = true;
                r.Name = "WTTG2MP read " + Id;
                var w = new Thread(WriteLoop);
                w.IsBackground = true;
                w.Name = "WTTG2MP write " + Id;
                r.Start();
                w.Start();
            }

            public void Enqueue(byte[] frame)
            {
                bool overflow = false;
                lock (qlock)
                {
                    if (closeRequested) return;
                    outQ.Enqueue(frame);
                    queuedBytes += frame.Length;
                    if (queuedBytes > owner.MaxQueuedBytes) overflow = true;
                    Monitor.PulseAll(qlock);
                }
                if (overflow) Kill("send queue overflow");
            }

            public void CloseAfterFlush(string reason)
            {
                lock (qlock)
                {
                    if (closeRequested) return;
                    closeRequested = true;
                    closeReason = reason;
                    Monitor.PulseAll(qlock);
                }
            }

            /// <summary>Immediate close without flushing.</summary>
            public void Kill(string reason)
            {
                lock (qlock)
                {
                    closeRequested = true;
                    if (closeReason == null) closeReason = reason;
                    outQ.Clear();
                    queuedBytes = 0;
                    Monitor.PulseAll(qlock);
                }
                Finish(reason);
            }

            void Finish(string reason)
            {
                if (Interlocked.Exchange(ref finished, 1) != 0) return;
                try { socket.Shutdown(SocketShutdown.Both); } catch (Exception) { }
                SafeClose(socket);
                lock (qlock) Monitor.PulseAll(qlock);
                owner.OnConnClosed(this, reason);
            }

            void ReadLoop()
            {
                var decoder = new FrameDecoder();
                var buf = new byte[16384];
                var frames = new List<byte[]>();
                string reason;
                try
                {
                    while (true)
                    {
                        int n = socket.Receive(buf, 0, buf.Length, SocketFlags.None);
                        if (n <= 0)
                        {
                            reason = "closed by peer";
                            break;
                        }
                        frames.Clear();
                        decoder.Push(buf, 0, n, frames);
                        for (int i = 0; i < frames.Count; i++)
                            owner.Push(new Evt { Kind = Kind.Data, Id = Id, Payload = frames[i] });
                    }
                }
                catch (ProtocolException e)
                {
                    reason = "protocol error: " + e.Message;
                }
                catch (Exception e)
                {
                    reason = IsFinished ? null : "connection lost: " + Short(e);
                }
                bool graceful;
                lock (qlock)
                {
                    if (closeRequested && closeReason != null) reason = closeReason;
                    graceful = closeRequested;
                }
                readerDone.Set();
                if (!graceful) Finish(reason ?? "closed"); // a requested close is finished by the writer
            }

            void WriteLoop()
            {
                var batch = new List<byte[]>();
                try
                {
                    while (true)
                    {
                        bool closeNow = false;
                        lock (qlock)
                        {
                            while (outQ.Count == 0 && !closeRequested && !IsFinished) Monitor.Wait(qlock);
                            if (IsFinished) return;
                            while (outQ.Count > 0) batch.Add(outQ.Dequeue());
                            queuedBytes = 0;
                            if (closeRequested) closeNow = true;
                        }
                        for (int i = 0; i < batch.Count; i++) SendAll(batch[i]);
                        batch.Clear();
                        if (closeNow)
                        {
                            // Graceful close: half-close so the peer reads everything sent (a hard close with
                            // unread incoming data would send RST and could discard e.g. a Reject on the peer),
                            // then give the reader a moment to see the peer's FIN.
                            try { socket.Shutdown(SocketShutdown.Send); } catch (Exception) { }
                            readerDone.WaitOne(2000, false);
                            string reason;
                            lock (qlock) reason = closeReason;
                            Finish(reason ?? "closed");
                            return;
                        }
                    }
                }
                catch (Exception e)
                {
                    Finish(IsFinished ? "closed" : "send failed: " + Short(e));
                }
            }

            void SendAll(byte[] data)
            {
                int off = 0;
                while (off < data.Length)
                {
                    int n = socket.Send(data, off, data.Length - off, SocketFlags.None);
                    if (n <= 0) throw new SocketException((int)SocketError.ConnectionReset);
                    off += n;
                }
            }
        }
    }
}
