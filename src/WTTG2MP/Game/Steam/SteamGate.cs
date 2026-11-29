using System;
using System.Reflection;
using HarmonyLib;
using Steamworks;

namespace WTTG2MP.Game.Steam
{
    /// <summary>
    /// Whether the game's own Steamworks.NET is usable. The game's SteamManager initialises Steam once at start-up; when
    /// that failed (game not started through Steam, Steam not running, a second copy of the game) everything Steam in
    /// the mod is off and the lobby offers Direct IP / Tailscale instead.
    /// </summary>
    internal static class SteamGate
    {
        static readonly FieldInfo InstanceField = AccessTools.Field(typeof(SteamManager), "s_instance");

        /// <summary>Steam is initialised in this process. Never creates the game's SteamManager itself (its getter
        /// would, and a second SteamAPI.Init attempt is the game's business, not ours).</summary>
        public static bool Available
        {
            get
            {
                try
                {
                    if (InstanceField == null || InstanceField.GetValue(null) == null) return false;
                    return SteamManager.Initialized;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        public static string UnavailableReason
        {
            get
            {
                if (InstanceField == null) return "the game's SteamManager changed (mod update needed)";
                try
                {
                    if (InstanceField.GetValue(null) == null) return "Steam is still starting";
                }
                catch (Exception e)
                {
                    return "Steam check failed: " + e.Message;
                }
                return "Steam is not running for this game (start Welcome to the Game II from Steam, with Steam signed in)";
            }
        }

        public static ulong LocalId { get { return SteamUser.GetSteamID().m_SteamID; } }

        public static AppId_t AppId { get { return SteamUtils.GetAppID(); } }

        public static string LocalName { get { return SteamFriends.GetPersonaName(); } }

        public static string NameOf(ulong id)
        {
            try
            {
                string n = SteamFriends.GetFriendPersonaName(new CSteamID(id));
                return string.IsNullOrEmpty(n) || n == "[unknown]" ? id.ToString() : n;
            }
            catch (Exception)
            {
                return id.ToString();
            }
        }
    }
}
