using System.Collections.Generic;
using Steamworks;
using WTTG2MP.Core.Transport;

namespace WTTG2MP.Game.Steam
{
    /// <summary>
    /// <see cref="IP2PNetwork"/> over the game's Steamworks.NET (ISteamNetworking P2P): reliable packets on one channel.
    /// Steam state is global, so there is one instance. Closing a session is delayed a little so the Close/Bye packets
    /// queued just before still leave; a new send to the same peer cancels the pending close.
    /// Main thread only (SteamAPI.RunCallbacks runs in the game's SteamManager.Update).
    /// </summary>
    internal sealed class SteamNet : IP2PNetwork
    {
        /// <summary>P2P channel of the mod (the game itself does not use Steam networking).</summary>
        public const int Channel = 0;
        const double CloseLinger = 2.0;

        public static readonly SteamNet Instance = new SteamNet();

        readonly Dictionary<ulong, double> pendingCloses = new Dictionary<ulong, double>();
        readonly List<ulong> due = new List<ulong>();

        SteamNet() { }

        public ulong LocalId { get { return SteamGate.LocalId; } }

        public bool Send(ulong peer, byte[] data, int length)
        {
            pendingCloses.Remove(peer);
            return SteamNetworking.SendP2PPacket(new CSteamID(peer), data, (uint)length, EP2PSend.k_EP2PSendReliable, Channel);
        }

        public bool TryReceive(out ulong peer, out byte[] data)
        {
            peer = 0;
            data = null;
            uint size;
            if (!SteamNetworking.IsP2PPacketAvailable(out size, Channel)) return false;
            var buf = new byte[size];
            uint read;
            CSteamID remote;
            if (!SteamNetworking.ReadP2PPacket(buf, size, out read, out remote, Channel)) return false;
            if (read != size)
            {
                var exact = new byte[read];
                System.Buffer.BlockCopy(buf, 0, exact, 0, (int)read);
                buf = exact;
            }
            peer = remote.m_SteamID;
            data = buf;
            return true;
        }

        public void CloseSession(ulong peer)
        {
            pendingCloses[peer] = MpSession.Now + CloseLinger;
        }

        /// <summary>Runs the delayed session closes; called every frame (also after the transport is gone).</summary>
        public void Update()
        {
            if (pendingCloses.Count == 0) return;
            double now = MpSession.Now;
            due.Clear();
            foreach (KeyValuePair<ulong, double> kv in pendingCloses)
                if (now >= kv.Value) due.Add(kv.Key);
            for (int i = 0; i < due.Count; i++)
            {
                pendingCloses.Remove(due[i]);
                if (SteamGate.Available) SteamNetworking.CloseP2PSessionWithUser(new CSteamID(due[i]));
            }
        }

        /// <summary>Drains packets nobody wants (no Steam transport active), so a stray peer cannot fill the queue.</summary>
        public int Discard()
        {
            int n = 0;
            ulong p;
            byte[] d;
            while (n < 256 && TryReceive(out p, out d)) n++;
            return n;
        }
    }
}
