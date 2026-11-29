using System;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Game.Modes.Director
{
    /// <summary>
    /// The other side of a director engine or a deck client (plan M8 + M9 step 3): in mode B the host's link to its director
    /// (<c>Session.Host</c>), in mode D the link to the rival (either role). Nothing here decides; it only says who is there and sends.
    /// </summary>
    internal sealed class PeerLink
    {
        /// <summary>A peer is connected (mode B: <c>Host.HasGuest</c>).</summary>
        public Func<bool> Connected = () => false;
        /// <summary>The peer is connected and its world is ready (states and events go out).</summary>
        public Func<bool> Ready = () => false;
        /// <summary>The peer's slot is lost for good (the resume window ended, a Bye).</summary>
        public Func<bool> Gone = () => false;
        /// <summary>The peer's name (the message card's banner).</summary>
        public Func<string> Name = () => "";
        public Func<IMessage, bool> Send = m => false;
    }
}
