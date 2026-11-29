using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Session
{
    /// <summary>Ping every <see cref="Interval"/> s; silence for <see cref="Timeout"/> s = connection lost.</summary>
    public sealed class Heartbeat
    {
        public double Interval = 1.0;
        public double Timeout = 5.0;

        double lastSent;
        double lastReceived;
        uint seq;

        /// <summary>Smoothed round-trip time in ms, or -1 before the first Pong.</summary>
        public double RttMs = -1;

        public double LastReceived { get { return lastReceived; } }

        public void Reset(double now)
        {
            lastReceived = now;
            lastSent = now - Interval; // ping right away
            RttMs = -1;
        }

        /// <summary>Any message from the peer counts as a sign of life.</summary>
        public void OnReceived(double now)
        {
            lastReceived = now;
        }

        public bool TryMakePing(double now, out PingMsg ping)
        {
            ping = null;
            if (now - lastSent < Interval) return false;
            lastSent = now;
            ping = new PingMsg { Seq = ++seq, SentMs = ToMs(now) };
            return true;
        }

        public void OnPong(PongMsg pong, double now)
        {
            double rtt = ToMs(now) - pong.EchoMs;
            if (rtt < 0) return;
            RttMs = RttMs < 0 ? rtt : RttMs + (rtt - RttMs) * 0.25;
        }

        public bool IsTimedOut(double now)
        {
            return now - lastReceived > Timeout;
        }

        public static long ToMs(double seconds)
        {
            return (long)(seconds * 1000.0);
        }
    }
}
