using System;
using System.Collections.Generic;
using Steamworks;
using WTTG2MP.Core.Transport;

namespace WTTG2MP.Game.Steam
{
    /// <summary>
    /// The mod's transport over Steam P2P (ISteamNetworking of the game's own Steamworks.NET): the Core
    /// <see cref="P2PTransport"/> (connection layer, same framing and codec as TCP) on <see cref="SteamNet"/>, plus the
    /// Steam session callbacks:
    /// <list type="bullet">
    /// <item>P2PSessionRequest_t: accepted only from an expected peer (<see cref="P2PTransport.Allowlist"/>: the host
    /// we connect to, or a member of our own lobby). A request that arrives before Steam told us about the new lobby
    /// member is kept and accepted when the member shows up (<see cref="AllowPeer"/>).</item>
    /// <item>P2PSessionConnectFail_t: the connection to that peer fails with a readable reason.</item>
    /// </list>
    /// Only usable while <see cref="SteamGate.Available"/>. One instance is current at a time (Steam state is global).
    /// </summary>
    internal sealed class SteamP2PTransport : ITransport
    {
        static SteamP2PTransport current;
        static Callback<P2PSessionRequest_t> sessionRequest;
        static Callback<P2PSessionConnectFail_t> connectFail;

        readonly P2PTransport inner;
        readonly Dictionary<ulong, double> heldRequests = new Dictionary<ulong, double>();

        public SteamP2PTransport()
        {
            if (!SteamGate.Available) throw new InvalidOperationException("Steam is not available: " + SteamGate.UnavailableReason);
            EnsureCallbacks();
            inner = new P2PTransport(SteamNet.Instance, () => MpSession.Now);
            current = this;
        }

        public static SteamP2PTransport Current { get { return current; } }

        public event Action<int> Connected
        {
            add { inner.Connected += value; }
            remove { inner.Connected -= value; }
        }

        public event Action<int, string> Disconnected
        {
            add { inner.Disconnected += value; }
            remove { inner.Disconnected -= value; }
        }

        public event Action<int, byte[]> Received
        {
            add { inner.Received += value; }
            remove { inner.Received -= value; }
        }

        public bool IsListening { get { return inner.IsListening; } }

        public int ListenPort { get { return inner.ListenPort; } }

        public void Listen(int port)
        {
            inner.Listen(port);
        }

        /// <summary><paramref name="host"/> is the host's SteamID64 in decimal; the port is ignored.</summary>
        public int Connect(string host, int port)
        {
            return inner.Connect(host, port);
        }

        public void Send(int connectionId, byte[] payload)
        {
            inner.Send(connectionId, payload);
        }

        public void Disconnect(int connectionId, string reason)
        {
            inner.Disconnect(connectionId, reason);
        }

        public int Poll(int maxEvents)
        {
            return inner.Poll(maxEvents);
        }

        public void Close()
        {
            inner.Close();
            inner.Allowlist.Clear();
            heldRequests.Clear();
            if (current == this) current = null;
        }

        public void Dispose()
        {
            Close();
        }

        /// <summary>Lets <paramref name="peer"/> open a session (a member that entered our lobby).</summary>
        public void AllowPeer(ulong peer)
        {
            inner.Allowlist.Allow(peer);
            if (heldRequests.Remove(peer))
            {
                bool ok = SteamNetworking.AcceptP2PSessionWithUser(new CSteamID(peer));
                MpLog.Info("steam: accepted the held P2P session request of lobby member " + peer + (ok ? "" : " (Steam refused the accept)"));
            }
        }

        public bool IsAllowed(ulong peer)
        {
            return inner.Allowlist.IsAllowed(peer);
        }

        /// <summary>A member left our lobby; see <see cref="P2PAllowlist.MemberLeft"/>.</summary>
        public void MemberLeft(ulong peer, bool keepForResume)
        {
            inner.Allowlist.MemberLeft(peer, keepForResume);
            if (!inner.Allowlist.IsAllowed(peer)) heldRequests.Remove(peer);
        }

        /// <summary>Revokes the members kept for a resume (the session freed the slot); returns how many.</summary>
        public int ReleaseKept()
        {
            return inner.Allowlist.ReleaseKept();
        }

        static void EnsureCallbacks()
        {
            if (sessionRequest != null) return;
            sessionRequest = Callback<P2PSessionRequest_t>.Create(OnSessionRequest);
            connectFail = Callback<P2PSessionConnectFail_t>.Create(OnConnectFail);
        }

        static void OnSessionRequest(P2PSessionRequest_t r)
        {
            ulong remote = r.m_steamIDRemote.m_SteamID;
            SteamP2PTransport t = current;
            if (t == null)
            {
                MpLog.Info("steam: ignored a P2P session request from " + remote + " (no Steam session active)");
                return;
            }
            P2PSessionDecision d = t.inner.Allowlist.Decide(remote, SteamGate.LocalId);
            if (d == P2PSessionDecision.Accept)
            {
                bool ok = SteamNetworking.AcceptP2PSessionWithUser(r.m_steamIDRemote);
                MpLog.Info("steam: accepted the P2P session request of " + remote + (ok ? "" : " (Steam refused the accept)"));
                return;
            }
            if (d == P2PSessionDecision.RejectUnexpected && t.inner.IsListening)
            {
                // The lobby's member-entered callback may come after the peer's first packet: hold the request for a
                // short while; AllowPeer accepts it, otherwise Steam lets it time out on the other side.
                t.heldRequests[remote] = MpSession.Now;
                MpLog.Info("steam: holding a P2P session request from " + remote + " until it shows up in the lobby");
                return;
            }
            MpLog.Info("steam: ignored a P2P session request from " + remote + " (" + d + ")");
        }

        static void OnConnectFail(P2PSessionConnectFail_t f)
        {
            ulong remote = f.m_steamIDRemote.m_SteamID;
            string why = Describe((EP2PSessionError)f.m_eP2PSessionError);
            MpLog.Info("steam: P2P session with " + remote + " failed: " + why);
            SteamP2PTransport t = current;
            if (t != null) t.inner.PeerFailed(remote, "Steam P2P: " + why);
        }

        public static string Describe(EP2PSessionError e)
        {
            switch (e)
            {
                case EP2PSessionError.k_EP2PSessionErrorNotRunningApp: return "the other player is not running Welcome to the Game II";
                case EP2PSessionError.k_EP2PSessionErrorNoRightsToApp: return "the other player does not own Welcome to the Game II";
                case EP2PSessionError.k_EP2PSessionErrorDestinationNotLoggedIn: return "the other player is not signed in to Steam";
                case EP2PSessionError.k_EP2PSessionErrorTimeout: return "Steam could not reach the other player (timeout)";
                default: return "error " + (int)e;
            }
        }

        /// <summary>Per-frame housekeeping, also when no Steam transport exists: delayed session closes, stale held
        /// requests, and packets nobody reads.</summary>
        public static void Housekeeping()
        {
            if (!SteamGate.Available) return;
            SteamNet.Instance.Update();
            SteamP2PTransport t = current;
            if (t == null)
            {
                SteamNet.Instance.Discard();
                return;
            }
            if (t.heldRequests.Count > 0)
            {
                double now = MpSession.Now;
                var stale = new List<ulong>();
                foreach (KeyValuePair<ulong, double> kv in t.heldRequests)
                    if (now - kv.Value > 30) stale.Add(kv.Key);
                foreach (ulong s in stale) t.heldRequests.Remove(s);
            }
        }
    }
}
