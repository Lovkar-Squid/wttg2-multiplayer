using System;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Transport;

namespace WTTG2MP.Core.Session
{
    public enum GuestState
    {
        Idle,
        /// <summary>First connection attempt (or retries inside <see cref="GuestSession.InitialConnectWindow"/>).</summary>
        Connecting,
        /// <summary>TCP connected, Hello sent, waiting for Welcome/Reject.</summary>
        Handshaking,
        Connected,
        /// <summary>Lost after a Welcome; retrying with the resume token.</summary>
        Reconnecting,
        /// <summary>Rejected, the host ended the session, or reconnecting gave up. See LastError.</summary>
        Failed,
    }

    /// <summary>
    /// Guest side of a session: connects, sends Hello, follows the host's phase, answers pings, and after a loss
    /// retries every <see cref="RetryInterval"/> s for <see cref="ResumeWindow"/> s with the resume token.
    /// </summary>
    public sealed class GuestSession : SessionBase
    {
        public double RetryInterval = 2.0;
        public double ResumeWindow = 120.0;
        public double HandshakeTimeout = 5.0;
        /// <summary>How long the very first connect keeps retrying (0 = one attempt). Handy when both start together.</summary>
        public double InitialConnectWindow;

        readonly Heartbeat heartbeat = new Heartbeat();
        int conn;
        string host;
        int port;
        string token;
        bool everWelcomed;
        double firstAttemptAt;
        double attemptAt;
        double lostAt;
        double nextAttemptAt;

        public GuestState State { get; private set; }
        public WelcomeMsg Welcome { get; private set; }
        public GamePhase HostPhase { get; private set; }
        public bool HostLeetMode { get; private set; }
        public bool HostPaused { get; private set; }
        public string ResumeToken { get { return token; } }
        public double RttMs { get { return heartbeat.RttMs; } }
        public Heartbeat Heartbeat { get { return heartbeat; } }
        public string Address { get { return host + ":" + port; } }
        public int Attempts { get; private set; }

        public event Action<WelcomeMsg> Welcomed;
        public event Action<RejectMsg> Rejected;
        /// <summary>The connection dropped after a Welcome; reconnecting starts.</summary>
        public event Action<string> ConnectionLost;
        /// <summary>Gave up (rejected, host ended the session, or no reconnect within the window).</summary>
        public event Action<string> Failed;
        public event Action<PhaseChangedMsg> HostPhaseChanged;

        public GuestSession(ITransport transport, SessionConfig config, Func<double> clock)
            : base(transport, config, clock)
        {
            transport.Connected += OnConnected;
            transport.Disconnected += OnDisconnected;
            transport.Received += OnReceived;
        }

        public bool IsConnected { get { return State == GuestState.Connected; } }

        /// <summary>True from Connect until Leave or a final failure.</summary>
        public bool IsActive
        {
            get { return State != GuestState.Idle && State != GuestState.Failed; }
        }

        public void Connect(string hostName, int hostPort)
        {
            if (IsActive) throw new InvalidOperationException("guest session already active");
            host = hostName;
            port = hostPort;
            token = null;
            everWelcomed = false;
            Welcome = null;
            LastError = null;
            Attempts = 0;
            firstAttemptAt = Clock();
            State = GuestState.Connecting;
            Attempt();
        }

        /// <summary>Leaves the session (sends Bye when connected).</summary>
        public void Leave(string reason)
        {
            if (conn > 0)
            {
                if (State == GuestState.Connected) SendTo(conn, new ByeMsg { Reason = reason ?? "left" });
                Transport.Disconnect(conn, "left");
            }
            conn = 0;
            State = GuestState.Idle;
            Info("left session: " + reason);
        }

        /// <summary>Drops the connection without a Bye, as a network failure would (smoke tests of the resume path).</summary>
        public void SimulateLoss(string reason)
        {
            if (State == GuestState.Connected) DropConnection(reason);
        }

        public bool Send(IMessage msg)
        {
            if (State != GuestState.Connected || conn <= 0) return false;
            SendTo(conn, msg);
            return true;
        }

        public void Tick()
        {
            if (State == GuestState.Idle || State == GuestState.Failed) return;
            Transport.Poll(512);
            double now = Clock();

            if (State == GuestState.Connected)
            {
                if (heartbeat.IsTimedOut(now))
                {
                    DropConnection("no data for " + heartbeat.Timeout + " s");
                }
                else
                {
                    PingMsg ping;
                    if (heartbeat.TryMakePing(now, out ping)) SendTo(conn, ping);
                }
            }
            else if (State == GuestState.Handshaking)
            {
                if (now - attemptAt > HandshakeTimeout) DropConnection("handshake timed out");
            }
            else if ((State == GuestState.Reconnecting || State == GuestState.Connecting) && conn == 0 && now >= nextAttemptAt)
            {
                if (State == GuestState.Reconnecting && now - lostAt > ResumeWindow)
                {
                    Fail("could not reconnect within " + ResumeWindow + " s");
                    return;
                }
                if (State == GuestState.Connecting && now - firstAttemptAt > InitialConnectWindow)
                {
                    Fail(LastError ?? "could not connect");
                    return;
                }
                Attempt();
            }
        }

        void Attempt()
        {
            Attempts++;
            attemptAt = Clock();
            conn = Transport.Connect(host, port);
        }

        /// <summary>Closes the current connection ourselves and treats it as lost.</summary>
        void DropConnection(string reason)
        {
            int c = conn;
            conn = 0;
            if (c > 0) Transport.Disconnect(c, reason);
            HandleLoss(reason);
        }

        void HandleLoss(string reason)
        {
            double now = Clock();
            LastError = reason;
            if (everWelcomed)
            {
                if (State == GuestState.Connected)
                {
                    lostAt = now;
                    Info("connection lost (" + reason + "), reconnecting");
                    State = GuestState.Reconnecting;
                    nextAttemptAt = now + RetryInterval;
                    if (ConnectionLost != null) ConnectionLost(reason);
                    return;
                }
                State = GuestState.Reconnecting;
                nextAttemptAt = now + RetryInterval;
                return;
            }
            if (now - firstAttemptAt < InitialConnectWindow)
            {
                State = GuestState.Connecting;
                nextAttemptAt = now + RetryInterval;
                return;
            }
            Fail(reason);
        }

        void Fail(string reason)
        {
            if (conn > 0) Transport.Disconnect(conn, reason);
            conn = 0;
            State = GuestState.Failed;
            LastError = reason;
            Info("session failed: " + reason);
            if (Failed != null) Failed(reason);
        }

        void OnConnected(int c)
        {
            if (c != conn || conn == 0)
            {
                Transport.Disconnect(c, "stale");
                return;
            }
            State = GuestState.Handshaking;
            attemptAt = Clock();
            heartbeat.Reset(attemptAt);
            SendTo(c, new HelloMsg
            {
                ModVersion = Config.ModVersion,
                GameBuildId = Config.GameBuildId,
                PlayerName = Config.PlayerName,
                PasswordHash = PasswordHash.Compute(Config.Password),
                ResumeToken = token ?? "",
                Mode = Config.Mode,
            });
        }

        void OnDisconnected(int c, string reason)
        {
            if (c != conn || conn == 0) return;
            conn = 0;
            if (State == GuestState.Idle || State == GuestState.Failed) return;
            HandleLoss(reason);
        }

        void OnReceived(int c, byte[] payload)
        {
            if (c != conn || conn == 0) return;
            double now = Clock();
            heartbeat.OnReceived(now);
            IMessage msg = DecodeFrom(c, payload);
            if (msg == null) return;
            switch (msg.Type)
            {
                case MsgType.Welcome:
                    var w = (WelcomeMsg)msg;
                    Welcome = w;
                    token = w.ResumeToken;
                    HostPhase = w.HostPhase;
                    HostLeetMode = w.LeetMode;
                    HostPaused = false;
                    everWelcomed = true;
                    State = GuestState.Connected;
                    LastError = null;
                    heartbeat.Reset(now);
                    if (w.HostModVersion != Config.ModVersion)
                        Info("warning: host mod version " + w.HostModVersion + " differs from ours " + Config.ModVersion);
                    Info((w.Resumed ? "resumed session with " : "joined session of ") + w.HostName + ", host phase " + w.HostPhase);
                    if (Welcomed != null) Welcomed(w);
                    break;
                case MsgType.Reject:
                    var r = (RejectMsg)msg;
                    string text = ProtocolInfo.Describe(r.Reason) + (string.IsNullOrEmpty(r.Detail) ? "" : " (" + r.Detail + ")");
                    Fail("rejected: " + text);
                    if (Rejected != null) Rejected(r);
                    break;
                case MsgType.Ping:
                    var ping = (PingMsg)msg;
                    SendTo(c, new PongMsg { Seq = ping.Seq, EchoMs = ping.SentMs });
                    break;
                case MsgType.Pong:
                    heartbeat.OnPong((PongMsg)msg, now);
                    break;
                case MsgType.Bye:
                    Fail("host ended the session: " + ((ByeMsg)msg).Reason);
                    break;
                case MsgType.PhaseChanged:
                    var p = (PhaseChangedMsg)msg;
                    HostPhase = p.Phase;
                    HostLeetMode = p.LeetMode;
                    HostPaused = p.Paused;
                    if (HostPhaseChanged != null) HostPhaseChanged(p);
                    break;
                default:
                    if (State == GuestState.Connected) Deliver(msg);
                    break;
            }
        }
    }
}
