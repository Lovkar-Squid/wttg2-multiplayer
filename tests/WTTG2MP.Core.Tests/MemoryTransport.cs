using System;
using System.Collections.Generic;
using WTTG2MP.Core.Transport;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Deterministic in-process network for session tests: no threads, events queue until Poll.</summary>
    public sealed class MemoryNetwork
    {
        internal readonly Dictionary<int, MemoryTransport> Listeners = new Dictionary<int, MemoryTransport>();
        internal readonly List<Link> Links = new List<Link>();

        internal sealed class Link
        {
            public MemoryTransport A; public int AId;
            public MemoryTransport B; public int BId;
            /// <summary>Simulates a pulled cable: traffic vanishes, nobody gets a Disconnected event.</summary>
            public bool Cut;
            public bool Closed;
        }

        /// <summary>Silently drops all traffic on every open link (like `tailscale down`).</summary>
        public void CutAll()
        {
            foreach (Link l in Links) l.Cut = true;
        }

        /// <summary>Lets the OS notice the dead links: both ends get Disconnected.</summary>
        public void ResetCutLinks()
        {
            foreach (Link l in Links)
            {
                if (!l.Cut || l.Closed) continue;
                l.Closed = true;
                l.A.Enqueue(MemoryTransport.Kind.Disconnected, l.AId, null, "connection reset");
                l.B.Enqueue(MemoryTransport.Kind.Disconnected, l.BId, null, "connection reset");
            }
        }
    }

    public sealed class MemoryTransport : ITransport
    {
        internal enum Kind { Connected, Data, Disconnected }

        struct Evt { public Kind K; public int Id; public byte[] P; public string R; }

        readonly MemoryNetwork net;
        readonly Queue<Evt> q = new Queue<Evt>();
        readonly Dictionary<int, MemoryNetwork.Link> links = new Dictionary<int, MemoryNetwork.Link>();
        int nextId;
        int port;

        public MemoryTransport(MemoryNetwork network) { net = network; }

        public event Action<int> Connected;
        public event Action<int, string> Disconnected;
        public event Action<int, byte[]> Received;

        public bool IsListening { get { return port != 0; } }
        public int ListenPort { get { return port; } }

        internal void Enqueue(Kind k, int id, byte[] p, string r) { q.Enqueue(new Evt { K = k, Id = id, P = p, R = r }); }

        public void Listen(int p)
        {
            if (net.Listeners.ContainsKey(p)) throw new InvalidOperationException("port in use");
            port = p;
            net.Listeners[p] = this;
        }

        public int Connect(string host, int p)
        {
            int id = ++nextId;
            MemoryTransport server;
            if (!net.Listeners.TryGetValue(p, out server))
            {
                Enqueue(Kind.Disconnected, id, null, "connect failed: refused");
                return id;
            }
            int sid = ++server.nextId;
            var link = new MemoryNetwork.Link { A = this, AId = id, B = server, BId = sid };
            net.Links.Add(link);
            links[id] = link;
            server.links[sid] = link;
            Enqueue(Kind.Connected, id, null, null);
            server.Enqueue(Kind.Connected, sid, null, null);
            return id;
        }

        public void Send(int id, byte[] payload)
        {
            MemoryNetwork.Link l;
            if (!links.TryGetValue(id, out l) || l.Closed || l.Cut) return;
            if (l.A == this) l.B.Enqueue(Kind.Data, l.BId, payload, null);
            else l.A.Enqueue(Kind.Data, l.AId, payload, null);
        }

        public void Disconnect(int id, string reason)
        {
            MemoryNetwork.Link l;
            if (!links.TryGetValue(id, out l)) return;
            links.Remove(id);
            if (l.Closed) return;
            l.Closed = true;
            Enqueue(Kind.Disconnected, id, null, reason);
            if (l.Cut) return; // the peer cannot hear about it
            if (l.A == this) l.B.Enqueue(Kind.Disconnected, l.BId, null, "closed by peer");
            else l.A.Enqueue(Kind.Disconnected, l.AId, null, "closed by peer");
        }

        public int Poll(int max)
        {
            int n = 0;
            while (q.Count > 0 && n < max)
            {
                Evt e = q.Dequeue();
                n++;
                if (e.K == Kind.Connected) { if (Connected != null) Connected(e.Id); }
                else if (e.K == Kind.Data) { if (Received != null) Received(e.Id, e.P); }
                else
                {
                    links.Remove(e.Id);
                    if (Disconnected != null) Disconnected(e.Id, e.R);
                }
            }
            return n;
        }

        public void Close()
        {
            foreach (int id in new List<int>(links.Keys)) Disconnect(id, "closed");
            if (port != 0) net.Listeners.Remove(port);
            port = 0;
            q.Clear();
        }

        public void Dispose() { Close(); }
    }

    public sealed class ManualClock
    {
        public double Now;

        public double Get() { return Now; }
    }
}
