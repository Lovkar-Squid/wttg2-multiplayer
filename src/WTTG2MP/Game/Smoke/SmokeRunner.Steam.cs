using System.Collections;
using Steamworks;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Game.Steam;

namespace WTTG2MP.Game.Smoke
{
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- steam
        // One instance with Steam up (tools/smoke.ps1 -Scenario steam sets SteamAppId so SteamAPI_Init succeeds
        // outside the Steam client): Steam reported, Steam tab is the default, Host via Steam creates a friends-only
        // 2-slot lobby whose data passes the guest's check, leaving works, and joining the gone lobby is refused with
        // a message. A real P2P connection needs a second Steam account (human checklist in docs/playtests.md).
        // No Steam ids or names go into the report.

        IEnumerator SteamLobbySmoke()
        {
            CommonFacts();
            report.Add("plugin_loaded", true, "WTTG2MP " + Plugin.Version);
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_screen_detected", ok, "phase " + GameBridge.Phase);
            if (!ok) yield break;

            w = Wait(() => SteamGate.Available, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("steam_initialized", ok, ok ? "SteamManager.Initialized = true" : SteamGate.UnavailableReason);
            if (!ok) yield break;
            report.Fact("steam_app_id", SteamGate.AppId.m_AppId);
            report.Add("steam_user_signed_in", SteamGate.LocalId != 0 && SteamUser.BLoggedOn(), null);
            report.Fact("steam_overlay_enabled", SteamUtils.IsOverlayEnabled());

            // the lobby window draws on the title screen; its first draw picks the tab
            w = Wait(() => plugin.Lobby.TabShown != null, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("steam_tab_is_default", plugin.Lobby.TabShown == "steam", "tab shown: " + (plugin.Lobby.TabShown ?? "none"));
            report.Fact("friends_online_in_wttg2", plugin.SteamLobby.Friends(false).Count);

            SteamLobby sl = plugin.SteamLobby;
            report.Add("host_via_steam_started", sl.Host(), sl.Error);
            w = Wait(() => sl.State == SteamLobbyState.Hosting || sl.State == SteamLobbyState.None, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("lobby_created", sl.State == SteamLobbyState.Hosting, sl.State + (sl.Error != null ? ": " + sl.Error : ""));
            if (sl.State != SteamLobbyState.Hosting) yield break;
            ulong lobby = sl.LobbyId;
            var id = new CSteamID(lobby);
            report.Add("session_hosting_via_steam", plugin.Session.IsHosting && plugin.Session.ViaSteam && plugin.Session.SteamTransport != null, plugin.Session.StatusText);
            report.Add("lobby_is_a_lobby_id", id.IsLobby(), null);
            report.Add("lobby_one_member_limit_two", sl.MemberCount == 1 && SteamMatchmaking.GetLobbyMemberLimit(id) == 2,
                "members " + sl.MemberCount + ", limit " + SteamMatchmaking.GetLobbyMemberLimit(id));
            report.Add("lobby_owner_is_us", SteamMatchmaking.GetLobbyOwner(id).m_SteamID == SteamGate.LocalId, null);
            // A guest follows the host's mode before it checks the lobby (SteamLobby.Join); the host's mode is the shared config's.
            LobbyCheck check = LobbyMetadata.Check(k => SteamMatchmaking.GetLobbyData(id, k), Plugin.Version, GameBridge.GameBuildId, sl.Mode);
            report.Add("lobby_data_passes_guest_check", check.Ok, check.Ok ? "proto " + SteamMatchmaking.GetLobbyData(id, LobbyMetadata.KeyProto) + ", mod " + SteamMatchmaking.GetLobbyData(id, LobbyMetadata.KeyMod) + ", build " + SteamMatchmaking.GetLobbyData(id, LobbyMetadata.KeyBuild) : check.Error);
            LobbyCheck wrongBuild = LobbyMetadata.Check(k => SteamMatchmaking.GetLobbyData(id, k), Plugin.Version, "00000000-0000-0000-0000-000000000000", sl.Mode);
            report.Add("lobby_data_refuses_other_build", !wrongBuild.Ok, wrongBuild.Error);
            report.Add("transport_allows_nobody_yet", plugin.Session.SteamTransport != null && !plugin.Session.SteamTransport.IsAllowed(SteamGate.LocalId), null);

            IEnumerator d = Delay(2f);
            while (d.MoveNext()) yield return null;

            plugin.Session.Stop("smoke: stop hosting");
            w = Wait(() => sl.State == SteamLobbyState.None && sl.LobbyId == 0, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("lobby_left_when_session_stopped", ok, "state " + sl.State);
            report.Add("no_steam_transport_after_stop", SteamP2PTransport.Current == null && !plugin.Session.Active, null);

            // The lobby is empty now, so Steam deletes it: joining it again must fail with a readable message.
            d = Delay(3f);
            while (d.MoveNext()) yield return null;
            bool started = sl.Join(lobby, "smoke");
            report.Add("join_of_gone_lobby_sent", started, sl.Error);
            if (!started) yield break;
            w = Wait(() => sl.State == SteamLobbyState.None, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("join_of_gone_lobby_refused", ok && sl.Error != null && !plugin.Session.Active, sl.Error ?? ("state " + sl.State));
            if (sl.LobbyId != 0) sl.LeaveLobby("smoke cleanup");
        }
    }
}
