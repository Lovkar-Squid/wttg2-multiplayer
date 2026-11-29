using System.Collections.Generic;

namespace WTTG2MP.Core.Transport
{
    public enum P2PSessionDecision
    {
        Accept,
        /// <summary>Id 0 (or otherwise unusable).</summary>
        RejectInvalid,
        /// <summary>Our own id (cannot talk to ourselves).</summary>
        RejectSelf,
        /// <summary>Not a peer we expect: not the host we connect to, not a member of our lobby.</summary>
        RejectUnexpected,
    }

    /// <summary>
    /// Which remote peers may open a P2P session with us. The guest expects only the host it connects to; the host
    /// expects only the members of its own lobby. Everybody else is ignored: Steam then never delivers their packets.
    /// A member that only lost its connection to Steam can be kept for a resume (<see cref="MemberLeft"/>) until the
    /// session frees its slot (<see cref="ReleaseKept"/>).
    /// </summary>
    public sealed class P2PAllowlist
    {
        readonly HashSet<ulong> allowed = new HashSet<ulong>();
        readonly HashSet<ulong> kept = new HashSet<ulong>();

        public void Allow(ulong peer)
        {
            if (peer == 0) return;
            allowed.Add(peer);
            kept.Remove(peer);
        }

        public void Revoke(ulong peer)
        {
            allowed.Remove(peer);
            kept.Remove(peer);
        }

        /// <summary>
        /// A member is no longer in our lobby. <paramref name="keepForResume"/>: it only dropped off Steam
        /// ("Disconnected") while our session still holds its slot, so it stays allowed (Steam does not put it back
        /// into the lobby when its network returns) until <see cref="ReleaseKept"/> or until it enters again.
        /// Otherwise it is revoked at once.
        /// </summary>
        public void MemberLeft(ulong peer, bool keepForResume)
        {
            if (keepForResume && allowed.Contains(peer)) kept.Add(peer);
            else Revoke(peer);
        }

        /// <summary>Revokes every peer kept by <see cref="MemberLeft"/>; returns how many.</summary>
        public int ReleaseKept()
        {
            int n = kept.Count;
            foreach (ulong p in kept) allowed.Remove(p);
            kept.Clear();
            return n;
        }

        public void Clear()
        {
            allowed.Clear();
            kept.Clear();
        }

        public int Count { get { return allowed.Count; } }

        /// <summary>Peers allowed only because they are kept for a resume.</summary>
        public int KeptCount { get { return kept.Count; } }

        public bool IsAllowed(ulong peer)
        {
            return peer != 0 && allowed.Contains(peer);
        }

        /// <summary>Decision for an incoming session request from <paramref name="remote"/>.</summary>
        public P2PSessionDecision Decide(ulong remote, ulong local)
        {
            if (remote == 0) return P2PSessionDecision.RejectInvalid;
            if (remote == local) return P2PSessionDecision.RejectSelf;
            return allowed.Contains(remote) ? P2PSessionDecision.Accept : P2PSessionDecision.RejectUnexpected;
        }
    }
}
