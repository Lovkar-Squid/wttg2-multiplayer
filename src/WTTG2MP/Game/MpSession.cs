using System;
using System.Diagnostics;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using WTTG2MP.Game.Steam;

namespace WTTG2MP.Game
{
    /// <summary>
    /// The game-side session: owns the transport and the Core host/guest session, follows the host's phase on the
    /// guest (auto New Game, return to title), sends Ready and streams AvatarState in both directions.
    /// The transport is TCP (Direct IP / Tailscale) or Steam P2P; the sessions above it are the same.
    /// Everything runs on the Unity main thread from <see cref="Tick"/>.
    /// </summary>
    internal sealed class MpSession
    {
        public const double AvatarFastInterval = 1.0 / 15.0;
        public const double AvatarKeepAliveInterval = 0.5;

        static readonly Stopwatch Watch = Stopwatch.StartNew();

        ITransport transport;
        HostSession host;
        GuestSession guest;
        readonly AvatarStateMsg outAvatar = new AvatarStateMsg();
        AvatarStateMsg lastSentAvatar;
        double lastAvatarSent = -10;
        uint avatarSeq;
        bool readySent;
        double hostTitleSince = -1;

        public Role Role { get; private set; }
        public ModeId Mode { get; private set; }
        /// <summary>The session runs over Steam P2P (otherwise TCP).</summary>
        public bool ViaSteam { get; private set; }
        /// <summary>Display name of the host the guest joins through Steam (the guest has no address to show).</summary>
        public string SteamHostName { get; private set; }
        public string LastError { get; private set; }
        public int AvatarsSent { get; private set; }
        public int AvatarsReceived { get; private set; }

        public event Action<AvatarStateMsg> AvatarReceived;
        public event Action PeerGone;
        /// <summary>Host: the guest's world is live (Ready), also after every resume.</summary>
        public event Action GuestReady;
        /// <summary>Any other message from the peer (world state, later modes).</summary>
        public event Action<IMessage> OtherMessage;

        public static double Now { get { return Watch.Elapsed.TotalSeconds; } }

        public HostSession Host { get { return host; } }

        /// <summary>The Steam transport of the current session, null for TCP or no session.</summary>
        public SteamP2PTransport SteamTransport { get { return transport as SteamP2PTransport; } }
        public GuestSession Guest { get { return guest; } }

        /// <summary>A guest session exists (connecting, connected or reconnecting).</summary>
        public bool IsGuestActive { get { return Role == Role.Guest && guest != null && guest.IsActive; } }

        public bool IsHosting { get { return Role == Role.Host && host != null && host.State != HostState.Stopped; } }

        public bool Active { get { return IsHosting || IsGuestActive; } }

        /// <summary>A mode D session ("Hacker vs Hacker"): two own worlds, nothing mirrored.</summary>
        public bool Versus { get { return Active && Mode == ModeId.Versus; } }

        /// <summary>
        /// This process runs its own simulation (mode D switch list): single player, a host, and a guest in mode D. A mirroring guest
        /// (modes E, A, B and the ghost test) does not.
        /// </summary>
        public bool OwnsWorld { get { return !IsGuestActive || Mode == ModeId.Versus; } }

        /// <summary>This process sends its world to a guest that mirrors it (the host in modes E, A, B and the ghost test; never in mode D).</summary>
        public bool SendsWorld { get { return IsHosting && Mode != ModeId.Versus; } }

        /// <summary>Mode D: the guest may start its New Game now (the versus side waits for the host's web seed first).</summary>
        public Func<bool> VersusMayFollow = () => true;
        /// <summary>Mode D: the guest follows the host back to the title only after the race was decided.</summary>
        public Func<bool> VersusRaceOver = () => true;

        /// <summary>The peer is connected and handshaken right now.</summary>
        public bool PeerConnected
        {
            get { return (Role == Role.Host && host != null && host.HasGuest) || (Role == Role.Guest && guest != null && guest.IsConnected); }
        }

        public double RttMs
        {
            get
            {
                if (Role == Role.Host && host != null) return host.RttMs;
                if (Role == Role.Guest && guest != null) return guest.RttMs;
                return -1;
            }
        }

        public string PeerName
        {
            get
            {
                if (Role == Role.Host && host != null && host.State != HostState.Listening) return host.GuestName;
                if (Role == Role.Guest && guest != null && guest.Welcome != null) return guest.Welcome.HostName;
                return null;
            }
        }

        static SessionConfig MakeConfig(string name, string password, ModeId mode)
        {
            return new SessionConfig
            {
                PlayerName = string.IsNullOrEmpty(name) ? "Player" : name,
                Password = password ?? "",
                ModVersion = Plugin.Version,
                GameBuildId = GameBridge.GameBuildId,
                Mode = mode,
            };
        }

        public bool StartHost(int port, string password, string name, ModeId mode)
        {
            Stop("restart");
            return StartHostOn(new TcpTransport(), port, password, name, mode);
        }

        /// <summary>Hosts over Steam P2P. Who may connect is decided by the Steam lobby (its members are allowed).</summary>
        public bool StartHostSteam(string name, ModeId mode)
        {
            Stop("restart");
            SteamP2PTransport t;
            try
            {
                t = new SteamP2PTransport();
            }
            catch (Exception e)
            {
                LastError = e.Message;
                MpLog.Error(LastError);
                return false;
            }
            if (!StartHostOn(t, 0, "", name, mode)) return false;
            ViaSteam = true;
            return true;
        }

        bool StartHostOn(ITransport t, int port, string password, string name, ModeId mode)
        {
            transport = t;
            SessionConfig cfg = MakeConfig(name, password, mode);
            cfg.Anomalies = mode == ModeId.Operator ? Plugin.Instance.AnomalySettingsNow : null;
            cfg.Cheats = mode != ModeId.Director && mode != ModeId.Versus && Plugin.Instance.HostCheatsNow;
            cfg.Director = mode == ModeId.Director ? Plugin.Instance.DirectorSettingsNow : null;
            cfg.Versus = mode == ModeId.Versus ? Plugin.Instance.VersusSettingsNow : null;
            host = new HostSession(transport, cfg, () => Now);
            host.Log += m => MpLog.Info("[host] " + m);
            host.MessageReceived += OnMessage;
            host.GuestJoined += resumed => { if (!resumed) NewPeer(); };
            host.GuestLeft += r => { if (PeerGone != null) PeerGone(); };
            host.GuestBecameReady += () => { if (GuestReady != null) GuestReady(); };
            try
            {
                host.Start(port);
            }
            catch (Exception e)
            {
                LastError = "could not listen on port " + port + ": " + e.Message;
                MpLog.Error(LastError);
                host = null;
                transport.Close();
                transport = null;
                return false;
            }
            Role = Role.Host;
            Mode = mode;
            LastError = null;
            return true;
        }

        public bool StartJoin(string address, string password, string name, ModeId mode, double initialWindow)
        {
            string h;
            int port;
            if (!Address.TrySplit(address, ProtocolInfo.DefaultPort, out h, out port))
            {
                LastError = "bad address '" + address + "' (use host:port, e.g. 100.64.0.1:" + ProtocolInfo.DefaultPort + ")";
                return false;
            }
            Stop("restart");
            StartGuestOn(new TcpTransport(), h, port, password, name, mode, initialWindow);
            return true;
        }

        /// <summary>Joins the host with SteamID64 <paramref name="hostId"/> over Steam P2P (after its lobby was checked).</summary>
        public bool StartJoinSteam(ulong hostId, string hostName, string name, ModeId mode)
        {
            Stop("restart");
            SteamP2PTransport t;
            try
            {
                t = new SteamP2PTransport();
            }
            catch (Exception e)
            {
                LastError = e.Message;
                MpLog.Error(LastError);
                return false;
            }
            ViaSteam = true;
            SteamHostName = hostName;
            // Steam may need a few seconds to set up the route (relay): keep retrying the first connect for 30 s.
            StartGuestOn(t, hostId.ToString(), 0, "", name, mode, 30);
            return true;
        }

        void StartGuestOn(ITransport t, string h, int port, string password, string name, ModeId mode, double initialWindow)
        {
            transport = t;
            guest = new GuestSession(transport, MakeConfig(name, password, mode), () => Now);
            guest.InitialConnectWindow = initialWindow;
            guest.Log += m => MpLog.Info("[guest] " + m);
            guest.MessageReceived += OnMessage;
            guest.Welcomed += w =>
            {
                readySent = false; // (re)send Ready for the current world
                if (!w.Resumed) NewPeer();
            };
            guest.Failed += r => { if (PeerGone != null) PeerGone(); };
            Role = Role.Guest;
            Mode = mode;
            LastError = null;
            guest.Connect(h, port);
        }

        /// <summary>Guest only: drop the connection like a network failure; the session then resumes by itself.</summary>
        public void SimulateLoss(string reason)
        {
            if (Role == Role.Guest && guest != null) guest.SimulateLoss(reason);
        }

        /// <summary>Sends a chat line to the peer (also the smoke runners' control channel).</summary>
        public bool SendChat(string text)
        {
            return SendToPeer(new ChatMsg { Text = text });
        }

        /// <summary>Sends any message to the peer, from either role (mode D's symmetric messages); false when it could not be queued.</summary>
        public bool SendToPeer(IMessage m)
        {
            if (Role == Role.Host && host != null) return host.HasGuest && host.Send(m);
            if (Role == Role.Guest && guest != null) return guest.IsConnected && guest.Send(m);
            return false;
        }

        public void Stop(string reason)
        {
            if (host != null) host.Stop(reason);
            if (guest != null && guest.IsActive) guest.Leave(reason);
            if (transport != null) transport.Close(); // graceful: a queued Bye is still written
            transport = null;
            if (host != null || guest != null) MpLog.Info("session stopped: " + reason);
            host = null;
            guest = null;
            Role = Role.None;
            ViaSteam = false;
            SteamHostName = null;
            ResetPeerState();
            if (PeerGone != null) PeerGone();
        }

        /// <summary>
        /// A fresh (not resumed) join: the peer may be a restarted process whose clock began again at 0, so the
        /// old ghost and its buffered samples must go (review M1-1).
        /// </summary>
        void NewPeer()
        {
            ResetPeerState();
            if (PeerGone != null) PeerGone();
        }

        void ResetPeerState()
        {
            lastSentAvatar = null;
            lastAvatarSent = -10;
        }

        public void Tick()
        {
            if (host != null) host.Tick();
            if (guest != null) guest.Tick();
            double now = Now;
            GamePhase myPhase = GameBridge.Phase;

            if (Role == Role.Host && host != null)
            {
                bool paused = myPhase == GamePhase.Live && GameManager.PauseManager.Paused;
                host.SetPhase(myPhase, GameBridge.LeetMode, paused);
            }
            else if (Role == Role.Guest && guest != null && guest.IsConnected)
            {
                FollowHost(now, myPhase);
            }

            if (myPhase != GamePhase.Live) readySent = false;
            // The operator (mode E) and the director (mode B) have no avatar: the guest sends no pose, so the host shows no ghost.
            // Neither does a guard who is down or respawning (mode A, M6).
            bool operatorGuest = Role == Role.Guest && (Mode == ModeId.Operator || Mode == ModeId.Director || (Mode == ModeId.Guard && !Plugin.Instance.CoopGuest.InWorld));
            // mode D: two apartments, neither side sends a pose (no ghost, no blur)
            if (PeerConnected && myPhase == GamePhase.Live && !operatorGuest && Mode != ModeId.Versus) SendAvatar(now);
        }

        void FollowHost(double now, GamePhase myPhase)
        {
            GamePhase hp = guest.HostPhase;
            bool versus = Mode == ModeId.Versus;
            // mode D: the versus side decides when the guest starts (after the host's web seed, decisions R119)
            if ((hp == GamePhase.Loading || hp == GamePhase.Live) && myPhase == GamePhase.Title && GameBridge.TitleReady && (!versus || VersusMayFollow()))
                GameBridge.StartIsolatedNewGame(guest.HostLeetMode, versus ? "the next race (mode D)" : "following the host into its game");

            if (myPhase == GamePhase.Live && !readySent)
            {
                readySent = guest.Send(new ReadyMsg());
                if (readySent) MpLog.Info("sent Ready");
            }

            // Host went back to the title (exit or after its game-over screen): follow after a short grace.
            if (hp == GamePhase.Title && myPhase == GamePhase.Live && (!versus || VersusRaceOver()))
            {
                if (hostTitleSince < 0) hostTitleSince = now;
                else if (now - hostTitleSince > 2.0)
                {
                    hostTitleSince = -1;
                    GameBridge.ReturnToTitle("the host returned to the title screen");
                }
            }
            else
            {
                hostTitleSince = -1;
            }
        }

        void SendAvatar(double now)
        {
            if (!GameBridge.TrySampleAvatar(outAvatar)) return;
            bool changed = lastSentAvatar == null || Changed(lastSentAvatar, outAvatar);
            double interval = changed ? AvatarFastInterval : AvatarKeepAliveInterval;
            if (now - lastAvatarSent < interval) return;
            outAvatar.Seq = ++avatarSeq;
            outAvatar.Time = now;
            bool sent = Role == Role.Host ? host.Send(outAvatar) : guest.Send(outAvatar);
            if (!sent) return;
            AvatarsSent++;
            lastAvatarSent = now;
            if (lastSentAvatar == null) lastSentAvatar = new AvatarStateMsg();
            Copy(outAvatar, lastSentAvatar);
        }

        static bool Changed(AvatarStateMsg a, AvatarStateMsg b)
        {
            return Math.Abs(a.Body.X - b.Body.X) > 0.01f || Math.Abs(a.Body.Y - b.Body.Y) > 0.01f || Math.Abs(a.Body.Z - b.Body.Z) > 0.01f
                || Math.Abs(a.Head.Y - b.Head.Y) > 0.01f
                || Math.Abs(a.Yaw - b.Yaw) > 0.5f || Math.Abs(a.Pitch - b.Pitch) > 0.5f
                || a.PlayerState != b.PlayerState || a.ControllerState != b.ControllerState
                || a.Location != b.Location || a.FlashlightOn != b.FlashlightOn;
        }

        static void Copy(AvatarStateMsg from, AvatarStateMsg to)
        {
            to.Body = from.Body;
            to.Head = from.Head;
            to.Yaw = from.Yaw;
            to.Pitch = from.Pitch;
            to.PlayerState = from.PlayerState;
            to.ControllerState = from.ControllerState;
            to.Location = from.Location;
            to.FlashlightOn = from.FlashlightOn;
        }

        void OnMessage(IMessage msg)
        {
            var av = msg as AvatarStateMsg;
            if (av != null)
            {
                AvatarsReceived++;
                if (AvatarReceived != null) AvatarReceived(av);
                return;
            }
            var chat = msg as ChatMsg;
            if (chat != null) MpLog.Info("chat from " + PeerName + ": " + (chat.Text.Length > 160 ? chat.Text.Substring(0, 160) + "..." : chat.Text));
            if (OtherMessage != null) OtherMessage(msg);
        }

        public string StatusText
        {
            get
            {
                if (Role == Role.Host && host != null)
                {
                    switch (host.State)
                    {
                        case HostState.Listening:
                            return ViaSteam ? "Hosting via Steam, waiting for your friend" : "Hosting on port " + transport.ListenPort + ", waiting for a guest";
                        case HostState.GuestConnected: return "Hosting: " + host.GuestName + " connected" + (host.GuestReady ? " (in game)" : "");
                        case HostState.GuestLost: return "Hosting: " + host.GuestName + " lost, holding the slot " + (int)host.Slot.SecondsLeft(Now) + " s";
                    }
                }
                if (Role == Role.Guest && guest != null)
                {
                    switch (guest.State)
                    {
                        case GuestState.Connecting: return "Connecting to " + GuestTarget + "...";
                        case GuestState.Handshaking: return "Handshake with " + GuestTarget + "...";
                        case GuestState.Connected: return "Joined " + guest.Welcome.HostName + " (host: " + guest.HostPhase + (guest.HostPaused ? ", paused" : "") + ")";
                        case GuestState.Reconnecting: return "Connection lost, reconnecting (attempt " + guest.Attempts + ")";
                        case GuestState.Failed: return "Not connected";
                    }
                }
                return "Not connected";
            }
        }

        string GuestTarget { get { return ViaSteam ? (SteamHostName ?? "the host") + " via Steam" : guest.Address; } }

        public string SessionError
        {
            get
            {
                if (LastError != null) return LastError;
                if (Role == Role.Host && host != null) return host.LastError;
                if (Role == Role.Guest && guest != null) return guest.LastError;
                return null;
            }
        }
    }
}
