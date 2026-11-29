using System;
using System.Collections.Generic;
using Steamworks;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;

namespace WTTG2MP.Game.Steam
{
    internal enum SteamLobbyState
    {
        None,
        /// <summary>CreateLobby sent, waiting for LobbyCreated_t.</summary>
        Creating,
        /// <summary>We own a lobby and host the session over Steam P2P.</summary>
        Hosting,
        /// <summary>JoinLobby sent, waiting for LobbyEnter_t.</summary>
        Joining,
        /// <summary>We are in the host's lobby and the guest session runs over Steam P2P.</summary>
        Joined,
    }

    internal struct SteamFriend
    {
        public ulong Id;
        public string Name;
        /// <summary>Playing Welcome to the Game II right now.</summary>
        public bool InThisGame;
        /// <summary>The friend's lobby (a WTTG2MP host), 0 when none.</summary>
        public ulong Lobby;
    }

    /// <summary>
    /// The Steam side of hosting and joining:
    /// <list type="bullet">
    /// <item>Host: a friends-only lobby with 2 slots carrying <see cref="LobbyMetadata"/> (protocol, mod version, game
    /// build, mode); its members are the only peers the P2P transport accepts. Invite through the Steam overlay or
    /// from the in-mod friends list.</item>
    /// <item>Guest: joins a lobby from an accepted Steam invite (GameLobbyJoinRequested_t while running,
    /// "+connect_lobby &lt;id&gt;" when Steam started the game for the invite) or from the friends list; checks the lobby
    /// data, then connects to the lobby owner over P2P. Joining waits for the title screen, like Direct IP.</item>
    /// </list>
    /// The lobby lives exactly as long as the Steam session: when the session stops, the lobby is left.
    /// </summary>
    internal sealed class SteamLobby
    {
        const double FriendsRefreshInterval = 3.0;

        readonly MpSession session;
        readonly Func<string> playerName;
        bool callbacksReady;
        CallResult<LobbyCreated_t> createResult;
        CallResult<LobbyEnter_t> enterResult;
        Callback<LobbyChatUpdate_t> chatUpdate;
        Callback<GameLobbyJoinRequested_t> joinRequested;
        Callback<GameRichPresenceJoinRequested_t> presenceJoin;
        ulong pendingLobby;
        string pendingFrom;
        readonly List<SteamFriend> friends = new List<SteamFriend>();
        double friendsAt = -100;

        public SteamLobbyState State { get; private set; }
        public ulong LobbyId { get; private set; }
        /// <summary>Last problem (shown in red), null when none.</summary>
        public string Error { get; private set; }
        /// <summary>Last notice (invite sent, warning about versions), null when none.</summary>
        public string Notice { get; private set; }
        public ModeId Mode = ModeId.GhostTest;
        /// <summary>The host's "Operator + anomalies" settings for the lobby data (null = Classic).</summary>
        public System.Func<Core.Anomaly.AnomalySettings> Anomalies;
        string announced;
        bool announcedCheats;
        /// <summary>The host's cheat switch for the lobby data (an invite shows it).</summary>
        public System.Func<bool> Cheats;
        /// <summary>Mode B: the host's director settings for the lobby data (the budget preset).</summary>
        public System.Func<Core.Director.DirectorSettings> Director;
        string announcedDirector = "";
        /// <summary>Mode D: the host's versus settings (the lobby key <c>versus</c> shows the death rule).</summary>
        public System.Func<Core.Versus.VersusSettings> Versus;
        string announcedVersus = "";

        public SteamLobby(MpSession session, Func<string> playerName)
        {
            this.session = session;
            this.playerName = playerName;
        }

        public bool Available { get { return SteamGate.Available; } }

        /// <summary>An invite (or launch argument) waiting to be joined; 0 when none.</summary>
        public ulong PendingLobby { get { return pendingLobby; } }
        public string PendingFrom { get { return pendingFrom; } }

        public int MemberCount
        {
            get { return LobbyId == 0 ? 0 : SteamMatchmaking.GetNumLobbyMembers(new CSteamID(LobbyId)); }
        }

        /// <summary>Reads Steam's "+connect_lobby" from the command line once Steam is up.</summary>
        public void TakeLaunchArgs(string[] args)
        {
            ulong id;
            if (LobbyMetadata.TryGetConnectLobby(args, out id))
            {
                pendingLobby = id;
                pendingFrom = "the Steam invite you accepted";
                MpLog.Info("steam: started with +connect_lobby " + id + "; joining when the title screen is up");
            }
        }

        bool EnsureCallbacks()
        {
            if (callbacksReady) return true;
            if (!SteamGate.Available) return false;
            createResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
            enterResult = CallResult<LobbyEnter_t>.Create(OnLobbyEntered);
            chatUpdate = Callback<LobbyChatUpdate_t>.Create(OnChatUpdate);
            joinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnJoinRequested);
            presenceJoin = Callback<GameRichPresenceJoinRequested_t>.Create(OnPresenceJoin);
            callbacksReady = true;
            MpLog.Info("steam: available (app " + SteamGate.AppId.m_AppId + "), lobby callbacks registered");
            return true;
        }

        // ------------------------------------------------------------------ host

        /// <summary>Starts hosting over Steam and creates the friends-only lobby.</summary>
        public bool Host()
        {
            Error = null;
            Notice = null;
            if (!EnsureCallbacks())
            {
                Error = "Steam is not available: " + SteamGate.UnavailableReason;
                return false;
            }
            if (State != SteamLobbyState.None) LeaveLobby("hosting again");
            if (!session.StartHostSteam(playerName(), Mode))
            {
                Error = session.SessionError;
                return false;
            }
            createResult.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, 2));
            State = SteamLobbyState.Creating;
            MpLog.Info("steam: creating a friends-only lobby");
            return true;
        }

        void OnLobbyCreated(LobbyCreated_t r, bool ioFailure)
        {
            if (State != SteamLobbyState.Creating)
            {
                if (!ioFailure && r.m_eResult == EResult.k_EResultOK) SteamMatchmaking.LeaveLobby(new CSteamID(r.m_ulSteamIDLobby));
                return;
            }
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                State = SteamLobbyState.None;
                Error = "Steam could not create the lobby (" + (ioFailure ? "I/O failure" : r.m_eResult.ToString()) + ")";
                MpLog.Error("steam: " + Error);
                session.Stop("Steam lobby failed");
                return;
            }
            LobbyId = r.m_ulSteamIDLobby;
            var id = new CSteamID(LobbyId);
            Core.Anomaly.AnomalySettings a = Anomalies != null ? Anomalies() : null;
            announcedCheats = Cheats != null && Cheats();
            Core.Director.DirectorSettings dir = Director != null ? Director() : null;
            announcedDirector = Mode == ModeId.Director && dir != null ? dir.LobbyValue : "";
            Core.Versus.VersusSettings vs = Versus != null ? Versus() : null;
            announcedVersus = Mode == ModeId.Versus && vs != null ? vs.LobbyValue : "";
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make(Plugin.Version, GameBridge.GameBuildId, Mode, playerName(), a, announcedCheats, dir, vs))
                SteamMatchmaking.SetLobbyData(id, kv.Key, kv.Value);
            announced = a != null ? a.LobbyVariant + "|" + a.LobbyValue : "";
            SteamMatchmaking.SetLobbyJoinable(id, true);
            State = SteamLobbyState.Hosting;
            SyncMembers();
            MpLog.Info("steam: lobby " + LobbyId + " ready");
        }

        /// <summary>Opens the Steam overlay's invite dialog for our lobby.</summary>
        public void OpenInviteDialog()
        {
            Error = null;
            if (State != SteamLobbyState.Hosting) return;
            if (!SteamUtils.IsOverlayEnabled())
            {
                Notice = "The Steam overlay is off (start the game from Steam with the overlay enabled). Use the friends list below instead.";
                return;
            }
            SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(LobbyId));
            Notice = "Steam overlay opened: pick your friend there (Shift+Tab if it did not appear).";
        }

        public void Invite(SteamFriend f)
        {
            Error = null;
            if (State != SteamLobbyState.Hosting) return;
            if (SteamMatchmaking.InviteUserToLobby(new CSteamID(LobbyId), new CSteamID(f.Id)))
                Notice = "Invite sent to " + f.Name + ". They accept it in Steam (chat or overlay).";
            else
                Error = "Steam did not send the invite to " + f.Name;
            MpLog.Info("steam: invited " + f.Id);
        }

        // ------------------------------------------------------------------ guest

        /// <summary>Joins a host's lobby (from the friends list or an invite). Only from the title screen.</summary>
        public bool Join(ulong lobby, string from)
        {
            Error = null;
            Notice = null;
            if (!EnsureCallbacks())
            {
                Error = "Steam is not available: " + SteamGate.UnavailableReason;
                return false;
            }
            if (session.Active || GameBridge.Phase != GamePhase.Title)
            {
                pendingLobby = lobby;
                pendingFrom = from;
                return false;
            }
            if (State != SteamLobbyState.None) LeaveLobby("joining another lobby");
            pendingLobby = 0;
            pendingFrom = null;
            enterResult.Set(SteamMatchmaking.JoinLobby(new CSteamID(lobby)));
            State = SteamLobbyState.Joining;
            Notice = "Joining the Steam lobby of " + from + "...";
            MpLog.Info("steam: joining lobby " + lobby);
            return true;
        }

        public void DismissInvite()
        {
            pendingLobby = 0;
            pendingFrom = null;
        }

        void OnLobbyEntered(LobbyEnter_t r, bool ioFailure)
        {
            if (State != SteamLobbyState.Joining)
            {
                if (!ioFailure) SteamMatchmaking.LeaveLobby(new CSteamID(r.m_ulSteamIDLobby));
                return;
            }
            var response = (EChatRoomEnterResponse)r.m_EChatRoomEnterResponse;
            if (ioFailure || response != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                State = SteamLobbyState.None;
                Notice = null;
                Error = ioFailure ? "Steam could not join the lobby (I/O failure)" : DescribeEnter(response);
                MpLog.Info("steam: join failed: " + Error);
                return;
            }
            LobbyId = r.m_ulSteamIDLobby;
            var id = new CSteamID(LobbyId);
            ModeId hostMode;
            if (LobbyMetadata.TryReadMode(k => SteamMatchmaking.GetLobbyData(id, k), out hostMode) && hostMode != Mode)
            {
                MpLog.Info("steam: the host runs mode " + hostMode + "; joining in that mode (we had " + Mode + ")");
                Mode = hostMode; // a guest follows the host's mode, so an invite just works
            }
            LobbyCheck check = LobbyMetadata.Check(k => SteamMatchmaking.GetLobbyData(id, k), Plugin.Version, GameBridge.GameBuildId, Mode);
            if (!check.Ok)
            {
                Error = "Cannot join: " + check.Error;
                MpLog.Info("steam: lobby " + LobbyId + " refused: " + check.Error);
                LeaveLobby("lobby check failed");
                return;
            }
            ulong owner = SteamMatchmaking.GetLobbyOwner(id).m_SteamID;
            if (owner == 0 || owner == SteamGate.LocalId)
            {
                Error = "Cannot join: the lobby has no other host";
                LeaveLobby("no host");
                return;
            }
            Notice = check.Warning;
            string hostName = string.IsNullOrEmpty(check.HostName) ? SteamGate.NameOf(owner) : check.HostName;
            if (!session.StartJoinSteam(owner, hostName, playerName(), Mode))
            {
                Error = session.SessionError;
                LeaveLobby("session failed");
                return;
            }
            State = SteamLobbyState.Joined;
            MpLog.Info("steam: in lobby " + LobbyId + ", connecting to its host " + owner + (check.Warning != null ? " (" + check.Warning + ")" : ""));
        }

        static string DescribeEnter(EChatRoomEnterResponse r)
        {
            switch (r)
            {
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist: return "the lobby no longer exists (the host stopped hosting)";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseFull: return "the host already has a guest (lobby full)";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed: return "Steam does not allow you to join this lobby (friends only)";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseBanned: return "you are banned from this lobby";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseMemberBlockedYou: return "the host has blocked you on Steam";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseYouBlockedMember: return "you have blocked the host on Steam";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseLimited: return "limited Steam accounts cannot join lobbies";
                default: return "Steam could not join the lobby (" + r + ")";
            }
        }

        // ------------------------------------------------------------------ callbacks shared by both sides

        void OnChatUpdate(LobbyChatUpdate_t u)
        {
            if (u.m_ulSteamIDLobby != LobbyId || LobbyId == 0) return;
            var change = (EChatMemberStateChange)u.m_rgfChatMemberStateChange;
            ulong who = u.m_ulSteamIDUserChanged;
            bool entered = (change & EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0;
            MpLog.Info("steam: lobby member " + who + (entered ? " entered" : " left (" + change + ")"));
            SteamP2PTransport t = session.SteamTransport;
            if (State == SteamLobbyState.Hosting && t != null)
            {
                if (entered)
                {
                    t.AllowPeer(who);
                }
                else
                {
                    // "Disconnected" = the member lost its connection to Steam, not a choice to leave. Its P2P resume
                    // may still be running and Steam will not put it back into the lobby, so keep it allowed while
                    // our session holds a guest slot; Update revokes it once the slot is free.
                    const EChatMemberStateChange gone = EChatMemberStateChange.k_EChatMemberStateChangeLeft
                        | EChatMemberStateChange.k_EChatMemberStateChangeKicked | EChatMemberStateChange.k_EChatMemberStateChangeBanned;
                    bool droppedOnly = (change & EChatMemberStateChange.k_EChatMemberStateChangeDisconnected) != 0 && (change & gone) == 0;
                    bool keep = droppedOnly && HostHoldsGuest;
                    t.MemberLeft(who, keep);
                    if (keep) MpLog.Info("steam: lobby member " + who + " dropped off Steam; kept allowed while its slot is held");
                }
            }
            if (State == SteamLobbyState.Joined && !entered && t != null && who != SteamGate.LocalId)
                Notice = "The host left the Steam lobby.";
        }

        void OnJoinRequested(GameLobbyJoinRequested_t r)
        {
            string from = SteamGate.NameOf(r.m_steamIDFriend.m_SteamID);
            MpLog.Info("steam: invite accepted for lobby " + r.m_steamIDLobby.m_SteamID + " (from " + r.m_steamIDFriend.m_SteamID + ")");
            if (r.m_steamIDLobby.m_SteamID == LobbyId && State != SteamLobbyState.None) return; // already there
            if (!Join(r.m_steamIDLobby.m_SteamID, from))
                MpLog.Info("steam: invite kept until the title screen / until the current session ends");
        }

        void OnPresenceJoin(GameRichPresenceJoinRequested_t r)
        {
            ulong lobby;
            if (!LobbyMetadata.TryGetConnectLobby(r.m_rgchConnect, out lobby)) return;
            Join(lobby, SteamGate.NameOf(r.m_steamIDFriend.m_SteamID));
        }

        // ------------------------------------------------------------------ lifecycle

        /// <summary>Our host session has a guest or holds a lost guest's slot for a resume.</summary>
        bool HostHoldsGuest
        {
            get
            {
                HostSession h = session.Host;
                return h != null && (h.State == HostState.GuestConnected || h.State == HostState.GuestLost);
            }
        }

        /// <summary>Allows every current lobby member on the host's transport (member-entered may have come first).</summary>
        void SyncMembers()
        {
            SteamP2PTransport t = session.SteamTransport;
            if (t == null || LobbyId == 0) return;
            var id = new CSteamID(LobbyId);
            ulong self = SteamGate.LocalId;
            int n = SteamMatchmaking.GetNumLobbyMembers(id);
            for (int i = 0; i < n; i++)
            {
                ulong m = SteamMatchmaking.GetLobbyMemberByIndex(id, i).m_SteamID;
                if (m != self) t.AllowPeer(m);
            }
        }

        public void LeaveLobby(string reason)
        {
            if (LobbyId != 0)
            {
                SteamMatchmaking.LeaveLobby(new CSteamID(LobbyId));
                MpLog.Info("steam: left lobby " + LobbyId + " (" + reason + ")");
            }
            LobbyId = 0;
            State = SteamLobbyState.None;
        }

        /// <summary>Per frame: leave the lobby when its session ended, join a waiting invite when possible.</summary>
        public void Update()
        {
            // Register as soon as Steam is up: an invite accepted while the game runs is only delivered to a
            // registered GameLobbyJoinRequested_t callback.
            if (!callbacksReady && !EnsureCallbacks()) return;
            bool sessionAlive = session.Active && session.ViaSteam;
            if ((State == SteamLobbyState.Hosting || State == SteamLobbyState.Joined || State == SteamLobbyState.Creating) && !sessionAlive)
                LeaveLobby("the session ended");
            if (State == SteamLobbyState.Hosting && !HostHoldsGuest)
            {
                SteamP2PTransport t = session.SteamTransport;
                int n = t != null ? t.ReleaseKept() : 0;
                if (n > 0) MpLog.Info("steam: guest slot free; revoked " + n + " member(s) that had dropped off the lobby");
            }
            if (State == SteamLobbyState.Hosting && LobbyId != 0 && Anomalies != null)
            {
                // the variant changed on the title between runs: an invite shows the new one (decisions R50)
                Core.Anomaly.AnomalySettings a = Mode == ModeId.Operator ? Anomalies() : null;
                string now = a != null ? a.LobbyVariant + "|" + a.LobbyValue : "";
                if (now != announced)
                {
                    announced = now;
                    var id = new CSteamID(LobbyId);
                    Core.Anomaly.AnomalySettings s = a ?? new Core.Anomaly.AnomalySettings();
                    SteamMatchmaking.SetLobbyData(id, Core.Anomaly.AnomalySettings.KeyVariant, s.LobbyVariant);
                    SteamMatchmaking.SetLobbyData(id, Core.Anomaly.AnomalySettings.KeySettings, s.On ? s.LobbyValue : "");
                }
            }
            if (State == SteamLobbyState.Hosting && LobbyId != 0 && Director != null)
            {
                // mode B: the budget preset follows the lobby on the title (an invite shows it)
                string d = Mode == ModeId.Director ? Director().LobbyValue : "";
                if (d != announcedDirector)
                {
                    announcedDirector = d;
                    SteamMatchmaking.SetLobbyData(new CSteamID(LobbyId), LobbyMetadata.KeyDirector, d);
                }
            }
            if (State == SteamLobbyState.Hosting && LobbyId != 0 && Versus != null)
            {
                // mode D: the death rule follows the lobby on the title (an invite shows it)
                string v = Mode == ModeId.Versus ? Versus().LobbyValue : "";
                if (v != announcedVersus)
                {
                    announcedVersus = v;
                    SteamMatchmaking.SetLobbyData(new CSteamID(LobbyId), LobbyMetadata.KeyVersus, v);
                }
            }
            if (State == SteamLobbyState.Hosting && LobbyId != 0 && Cheats != null && Cheats() != announcedCheats)
            {
                announcedCheats = !announcedCheats;
                SteamMatchmaking.SetLobbyData(new CSteamID(LobbyId), LobbyMetadata.KeyCheats, LobbyMetadata.CheatsValue(announcedCheats));
            }
            if (pendingLobby != 0 && State == SteamLobbyState.None && !session.Active && GameBridge.TitleReady)
                Join(pendingLobby, pendingFrom);
        }

        /// <summary>Online friends, those playing WTTG2 first; refreshed every few seconds while asked for.</summary>
        public List<SteamFriend> Friends(bool includeNotPlaying)
        {
            if (!SteamGate.Available) return friends;
            if (MpSession.Now - friendsAt < FriendsRefreshInterval) return friends;
            friendsAt = MpSession.Now;
            friends.Clear();
            try
            {
                AppId_t app = SteamGate.AppId;
                int n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                for (int i = 0; i < n; i++)
                {
                    CSteamID id = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                    if (SteamFriends.GetFriendPersonaState(id) == EPersonaState.k_EPersonaStateOffline) continue;
                    FriendGameInfo_t info;
                    bool inGame = SteamFriends.GetFriendGamePlayed(id, out info) && info.m_gameID.AppID() == app;
                    if (!inGame && !includeNotPlaying) continue;
                    friends.Add(new SteamFriend
                    {
                        Id = id.m_SteamID,
                        Name = SteamFriends.GetFriendPersonaName(id),
                        InThisGame = inGame,
                        Lobby = inGame && info.m_steamIDLobby.IsValid() ? info.m_steamIDLobby.m_SteamID : 0,
                    });
                }
                friends.Sort((a, b) => a.InThisGame != b.InThisGame ? (a.InThisGame ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e)
            {
                MpLog.Warn("steam: friends list failed: " + e.Message);
            }
            return friends;
        }

        /// <summary>Forces the next <see cref="Friends"/> call to refresh (e.g. after toggling the filter).</summary>
        public void RefreshFriendsSoon()
        {
            friendsAt = -100;
        }
    }
}
