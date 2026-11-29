using System;
using System.Collections.Generic;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Transport;

namespace WTTG2MP.Core.Session
{
    public enum HostState
    {
        Stopped,
        /// <summary>Listening, no guest.</summary>
        Listening,
        GuestConnected,
        /// <summary>The guest's connection dropped; its slot is held for a resume.</summary>
        GuestLost,
    }

    /// <summary>
    /// Host side of a session: accepts one guest after the handshake, answers pings, detects silence, holds the slot
    /// for a resume and forwards every non-session message. Drive it by calling <see cref="Tick"/> once per frame
    /// on the thread that owns it.
    /// </summary>
    public sealed class HostSession : SessionBase
    {
        public double HandshakeTimeout = 5.0;

        readonly Heartbeat heartbeat = new Heartbeat();
        readonly ResumeSlot slot = new ResumeSlot();
        readonly Dictionary<int, double> pending = new Dictionary<int, double>();
        readonly List<int> scratch = new List<int>();
        int guestConn;
        uint sessionId;

        public HostState State { get; private set; }
        public string GuestName { get; private set; }
        public string GuestModVersion { get; private set; }
        /// <summary>True once the guest reported that its world is live (Ready), reset on every (re)join.</summary>
        public bool GuestReady { get; private set; }
        public GamePhase Phase { get; private set; }
        public bool LeetMode { get; private set; }
        public bool Paused { get; private set; }

        public double RttMs { get { return heartbeat.RttMs; } }
        public ResumeSlot Slot { get { return slot; } }
        public Heartbeat Heartbeat { get { return heartbeat; } }

        /// <summary>A guest finished the handshake (true = resumed with its token).</summary>
        public event Action<bool> GuestJoined;
        /// <summary>The guest's connection dropped without Bye; the slot is held for a resume.</summary>
        public event Action<string> GuestLost;
        /// <summary>The guest left for good (Bye, or the resume window expired).</summary>
        public event Action<string> GuestLeft;
        /// <summary>The guest's world is live.</summary>
        public event Action GuestBecameReady;

        public HostSession(ITransport transport, SessionConfig config, Func<double> clock)
            : base(transport, config, clock)
        {
            Phase = GamePhase.Title;
            transport.Connected += OnConnected;
            transport.Disconnected += OnDisconnected;
            transport.Received += OnReceived;
        }

        public bool HasGuest { get { return State == HostState.GuestConnected; } }

        public void Start(int port)
        {
            if (State != HostState.Stopped) throw new InvalidOperationException("host session already started");
            Transport.Listen(port);
            sessionId = (uint)Environment.TickCount ^ (uint)port << 16;
            State = HostState.Listening;
            LastError = null;
            Info("hosting on port " + Transport.ListenPort);
        }

        public void Stop(string reason)
        {
            if (State == HostState.Stopped) return;
            if (guestConn > 0)
            {
                SendTo(guestConn, new ByeMsg { Reason = reason ?? "host stopped" });
                Transport.Disconnect(guestConn, "host stopped");
            }
            guestConn = 0;
            pending.Clear();
            slot.Clear();
            Transport.Close();
            State = HostState.Stopped;
            GuestReady = false;
            Info("host stopped: " + reason);
        }

        /// <summary>Sends to the guest when one is connected; returns false otherwise.</summary>
        public bool Send(IMessage msg)
        {
            if (State != HostState.GuestConnected || guestConn <= 0) return false;
            SendTo(guestConn, msg);
            return true;
        }

        /// <summary>
        /// The "Operator + anomalies" settings for the next Welcome and handshake check (changed on the title between runs;
        /// a connected guest gets them in the next AnomalySnapshot).
        /// </summary>
        public void SetAnomalySettings(Anomaly.AnomalySettings s)
        {
            Config.Anomalies = s != null ? s.Clone() : null;
        }

        public Anomaly.AnomalySettings AnomalySettings { get { return Config.Anomalies; } }

        /// <summary>The cheat switch for the next Welcome (a connected guest is told by a CheatState message).</summary>
        /// <summary>The director settings for the next Welcome (changed on the title between runs, like the variant).</summary>
        public Director.DirectorSettings Director
        {
            get { return Config.Director; }
            set { Config.Director = value != null ? value.Clone() : null; }
        }

        /// <summary>The mode D settings for the next Welcome (changed on the title between races).</summary>
        public Versus.VersusSettings Versus
        {
            get { return Config.Versus; }
            set { Config.Versus = value != null ? value.Clone() : null; }
        }

        public bool Cheats
        {
            get { return Config.Cheats; }
            set { Config.Cheats = value; }
        }

        /// <summary>Records the host's phase and tells the guest when it changed.</summary>
        public void SetPhase(GamePhase phase, bool leetMode, bool paused)
        {
            if (phase == Phase && leetMode == LeetMode && paused == Paused) return;
            Phase = phase;
            LeetMode = leetMode;
            Paused = paused;
            Send(new PhaseChangedMsg { Phase = phase, LeetMode = leetMode, Paused = paused });
        }

        public void Tick()
        {
            if (State == HostState.Stopped) return;
            Transport.Poll(512);
            double now = Clock();

            if (pending.Count > 0)
            {
                scratch.Clear();
                foreach (KeyValuePair<int, double> kv in pending)
                    if (now - kv.Value > HandshakeTimeout) scratch.Add(kv.Key);
                for (int i = 0; i < scratch.Count; i++)
                {
                    pending.Remove(scratch[i]);
                    Transport.Disconnect(scratch[i], "handshake timeout");
                }
            }

            if (State == HostState.GuestConnected)
            {
                if (heartbeat.IsTimedOut(now))
                {
                    int c = guestConn;
                    guestConn = 0;
                    Transport.Disconnect(c, "timeout");
                    LoseGuest("no data for " + heartbeat.Timeout + " s", now);
                }
                else
                {
                    PingMsg ping;
                    if (heartbeat.TryMakePing(now, out ping)) SendTo(guestConn, ping);
                }
            }
            else if (State == HostState.GuestLost && slot.IsExpired(now))
            {
                slot.Clear();
                State = HostState.Listening;
                Info("resume window expired; guest slot freed");
                if (GuestLeft != null) GuestLeft("did not reconnect within " + slot.Window + " s");
            }
        }

        void OnConnected(int conn)
        {
            if (State == HostState.Stopped) return;
            pending[conn] = Clock();
        }

        void OnDisconnected(int conn, string reason)
        {
            pending.Remove(conn);
            if (conn != guestConn || guestConn == 0) return;
            guestConn = 0;
            LoseGuest(reason, Clock());
        }

        void LoseGuest(string reason, double now)
        {
            slot.MarkLost(now);
            State = HostState.GuestLost;
            GuestReady = false;
            LastError = "guest connection lost: " + reason;
            Info(LastError + " (slot held " + slot.Window + " s)");
            if (GuestLost != null) GuestLost(reason);
        }

        void OnReceived(int conn, byte[] payload)
        {
            if (State == HostState.Stopped) return;
            if (conn == guestConn && guestConn > 0)
            {
                HandleGuest(conn, payload);
                return;
            }
            if (!pending.ContainsKey(conn)) return; // stale connection being closed
            IMessage msg = DecodeFrom(conn, payload);
            if (msg == null) return;
            var hello = msg as HelloMsg;
            if (hello == null)
            {
                pending.Remove(conn);
                Transport.Disconnect(conn, "expected Hello, got " + msg.Type);
                return;
            }
            HandleHello(conn, hello);
        }

        void HandleHello(int conn, HelloMsg hello)
        {
            pending.Remove(conn);
            var ctx = new HostHandshakeContext
            {
                GameBuildId = Config.GameBuildId,
                PasswordHash = PasswordHash.Compute(Config.Password),
                Mode = Config.Mode,
                Anomalies = Config.Mode == ModeId.Operator && Config.Anomalies != null && Config.Anomalies.On,
                SlotTaken = slot.Taken,
                SlotConnected = slot.Taken && !slot.Lost,
                SlotToken = slot.Token,
            };
            HandshakeDecision d = Handshake.Evaluate(hello, ctx);
            if (!d.Accepted)
            {
                Info("rejected '" + hello.PlayerName + "': " + d.Reject + (d.Detail != null ? " (" + d.Detail + ")" : ""));
                SendTo(conn, new RejectMsg { Reason = d.Reject, Detail = d.Detail ?? "" });
                Transport.Disconnect(conn, "rejected: " + d.Reject);
                return;
            }

            if (d.Resume)
            {
                if (guestConn > 0 && guestConn != conn)
                {
                    int old = guestConn;
                    guestConn = 0; // so the old connection's Disconnected event is ignored
                    Transport.Disconnect(old, "replaced by resumed connection");
                }
                slot.MarkResumed();
            }
            else
            {
                if (d.TakeOver) Info("a new join replaces the lost guest " + GuestName);
                slot.Issue();
            }

            guestConn = conn;
            GuestName = hello.PlayerName;
            GuestModVersion = hello.ModVersion;
            GuestReady = false;
            heartbeat.Reset(Clock());
            State = HostState.GuestConnected;
            LastError = null;
            if (hello.ModVersion != Config.ModVersion)
                Info("warning: guest mod version " + hello.ModVersion + " differs from host " + Config.ModVersion);

            SendTo(conn, new WelcomeMsg
            {
                SessionId = sessionId,
                ResumeToken = slot.Token,
                Mode = Config.Mode,
                YourRole = Role.Guest,
                HostName = Config.PlayerName,
                HostModVersion = Config.ModVersion,
                LeetMode = LeetMode,
                HostPhase = Phase,
                Resumed = d.Resume,
                Anomalies = Config.Anomalies != null ? Config.Anomalies.Clone() : new Anomaly.AnomalySettings(),
                Cheats = Config.Cheats,
                Director = Config.Director != null ? Config.Director.Clone() : new Director.DirectorSettings(),
                Versus = Config.Versus != null ? Config.Versus.Clone() : new Versus.VersusSettings(),
            });
            // The phase in Welcome has no pause flag; follow up when paused.
            if (Paused) SendTo(conn, new PhaseChangedMsg { Phase = Phase, LeetMode = LeetMode, Paused = true });
            Info((d.Resume ? "guest resumed: " : "guest joined: ") + hello.PlayerName);
            if (GuestJoined != null) GuestJoined(d.Resume);
        }

        void HandleGuest(int conn, byte[] payload)
        {
            double now = Clock();
            heartbeat.OnReceived(now);
            IMessage msg = DecodeFrom(conn, payload);
            if (msg == null) return;
            switch (msg.Type)
            {
                case MsgType.Ping:
                    var ping = (PingMsg)msg;
                    SendTo(conn, new PongMsg { Seq = ping.Seq, EchoMs = ping.SentMs });
                    break;
                case MsgType.Pong:
                    heartbeat.OnPong((PongMsg)msg, now);
                    break;
                case MsgType.Bye:
                    string reason = ((ByeMsg)msg).Reason;
                    guestConn = 0;
                    slot.Clear();
                    State = HostState.Listening;
                    GuestReady = false;
                    Transport.Disconnect(conn, "guest left");
                    Info("guest left: " + reason);
                    if (GuestLeft != null) GuestLeft(reason);
                    break;
                case MsgType.Ready:
                    GuestReady = true;
                    Info("guest world is live");
                    if (GuestBecameReady != null) GuestBecameReady();
                    break;
                case MsgType.Hello:
                    break; // duplicate, ignore
                default:
                    Deliver(msg);
                    break;
            }
        }
    }
}
