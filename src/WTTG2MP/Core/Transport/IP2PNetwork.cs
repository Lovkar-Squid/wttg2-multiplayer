namespace WTTG2MP.Core.Transport
{
    /// <summary>
    /// A packet network addressed by 64-bit peer ids (Steam P2P in the game, an in-memory fake in the tests).
    /// Packets are reliable and ordered per peer; there is no connection concept. Called on one thread only.
    /// </summary>
    public interface IP2PNetwork
    {
        /// <summary>Our own peer id.</summary>
        ulong LocalId { get; }

        /// <summary>Sends one reliable packet; false when the network refused it (packet too big, not running).</summary>
        bool Send(ulong peer, byte[] data, int length);

        /// <summary>Reads one waiting packet; false when there is none.</summary>
        bool TryReceive(out ulong peer, out byte[] data);

        /// <summary>We are done with this peer: release the underlying session (may linger briefly so the packets
        /// sent just before still arrive).</summary>
        void CloseSession(ulong peer);
    }
}
