using System;

namespace WTTG2MP.Core.Transport
{
    /// <summary>
    /// A message transport between the host and its guest(s). Payloads are whole messages (framing is the
    /// transport's job). Network work may happen on background threads, but every event is raised from
    /// <see cref="Poll"/> on the caller's thread (the Unity main thread in the game).
    /// </summary>
    public interface ITransport : IDisposable
    {
        /// <summary>A connection is open (accepted by a listener, or an outgoing connect succeeded).</summary>
        event Action<int> Connected;

        /// <summary>A connection closed or an outgoing connect failed; raised once per connection id.</summary>
        event Action<int, string> Disconnected;

        /// <summary>A complete payload arrived on a connection.</summary>
        event Action<int, byte[]> Received;

        /// <summary>Starts accepting connections on all IPv4 interfaces. Throws when the port cannot be bound.</summary>
        void Listen(int port);

        /// <summary>Starts an outgoing connection and returns its id; Connected or Disconnected follows.</summary>
        int Connect(string host, int port);

        /// <summary>Queues a payload; silently dropped when the connection is gone.</summary>
        void Send(int connectionId, byte[] payload);

        /// <summary>Closes a connection after the payloads queued so far are written.</summary>
        void Disconnect(int connectionId, string reason);

        /// <summary>Raises up to <paramref name="maxEvents"/> queued events; returns how many were raised.</summary>
        int Poll(int maxEvents);

        /// <summary>Stops listening and closes every connection after its queued payloads are written. Pending and
        /// later events are discarded.</summary>
        void Close();

        bool IsListening { get; }

        /// <summary>The bound port while listening (useful when listening on port 0 in tests).</summary>
        int ListenPort { get; }
    }
}
