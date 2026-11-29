using System;
using System.Collections.Generic;
using System.Globalization;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Session
{
    /// <summary>Result of checking a host's lobby data against our own mod and game.</summary>
    public struct LobbyCheck
    {
        public bool Ok;
        /// <summary>Why joining is refused (null when Ok).</summary>
        public string Error;
        /// <summary>A difference that does not stop the join (e.g. another mod version with the same protocol).</summary>
        public string Warning;
        public string HostName;
        /// <summary>The host's "Operator + anomalies" settings as its lobby announces them (Classic when it says nothing).</summary>
        public AnomalySettings Anomalies;
        /// <summary>The host announces cheats.</summary>
        public bool Cheats;
        /// <summary>Mode B: the host's budget preset (empty for other modes or an older host).</summary>
        public string DirectorBudget;
        /// <summary>Mode D: the host's death rule ("loses", "knockout"; empty for other modes or an older host).</summary>
        public string VersusRule;
    }

    /// <summary>
    /// The key/value data a host puts on its Steam lobby, and the check a guest runs before it opens a connection.
    /// The same rules as the handshake (plan 1.4): protocol major and game build must match (an empty build id on
    /// either side fails closed), the mode must match, a different mod version with the same protocol only warns.
    /// Checking before the connection gives the guest a clear message even when the host's mod is too old to answer.
    /// </summary>
    public static class LobbyMetadata
    {
        public const string KeyMarker = "wttg2mp";
        public const string MarkerValue = "1";
        public const string KeyProto = "proto";
        public const string KeyProtoMinor = "proto_minor";
        public const string KeyMod = "mod";
        public const string KeyBuild = "build";
        public const string KeyMode = "mode";
        public const string KeyHostName = "host_name";
        /// <summary>"1" when the host allows cheats (an invite shows it before joining).</summary>
        public const string KeyCheats = "cheats";
        /// <summary>Mode B: the director's budget preset ("slow", "normal", "fast"; an invite shows it).</summary>
        public const string KeyDirector = "director";
        /// <summary>Mode D: the death rule ("loses", "knockout"; an invite shows it).</summary>
        public const string KeyVersus = "versus";

        public static List<KeyValuePair<string, string>> Make(string modVersion, string gameBuildId, ModeId mode, string hostName)
        {
            return Make(modVersion, gameBuildId, mode, hostName, null);
        }

        /// <summary>The lobby data with the variant keys (decisions R50: an invite shows "Operator + anomalies" before joining).</summary>
        public static List<KeyValuePair<string, string>> Make(string modVersion, string gameBuildId, ModeId mode, string hostName, AnomalySettings anomalies)
        {
            return Make(modVersion, gameBuildId, mode, hostName, anomalies, false);
        }

        /// <summary>The lobby data with the variant keys and the cheat switch.</summary>
        public static List<KeyValuePair<string, string>> Make(string modVersion, string gameBuildId, ModeId mode, string hostName, AnomalySettings anomalies, bool cheats)
        {
            return Make(modVersion, gameBuildId, mode, hostName, anomalies, cheats, null);
        }

        /// <summary>The lobby data with the variant keys, the cheat switch and (mode B) the director's budget preset.</summary>
        public static List<KeyValuePair<string, string>> Make(string modVersion, string gameBuildId, ModeId mode, string hostName, AnomalySettings anomalies, bool cheats,
            Director.DirectorSettings director)
        {
            return Make(modVersion, gameBuildId, mode, hostName, anomalies, cheats, director, null);
        }

        /// <summary>The lobby data with every variant key: (mode B) the director's budget preset, (mode D) the death rule.</summary>
        public static List<KeyValuePair<string, string>> Make(string modVersion, string gameBuildId, ModeId mode, string hostName, AnomalySettings anomalies, bool cheats,
            Director.DirectorSettings director, Versus.VersusSettings versus)
        {
            var l = new List<KeyValuePair<string, string>>();
            l.Add(new KeyValuePair<string, string>(KeyMarker, MarkerValue));
            l.Add(new KeyValuePair<string, string>(KeyProto, ProtocolInfo.ProtoMajor.ToString(CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>(KeyProtoMinor, ProtocolInfo.ProtoMinor.ToString(CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>(KeyMod, modVersion ?? ""));
            l.Add(new KeyValuePair<string, string>(KeyBuild, gameBuildId ?? ""));
            l.Add(new KeyValuePair<string, string>(KeyMode, ((int)mode).ToString(CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>(KeyHostName, hostName ?? ""));
            AnomalySettings a = mode == ModeId.Operator && anomalies != null ? anomalies : new AnomalySettings();
            l.Add(new KeyValuePair<string, string>(AnomalySettings.KeyVariant, a.LobbyVariant));
            l.Add(new KeyValuePair<string, string>(AnomalySettings.KeySettings, a.On ? a.LobbyValue : ""));
            l.Add(new KeyValuePair<string, string>(KeyCheats, CheatsValue(cheats)));
            l.Add(new KeyValuePair<string, string>(KeyDirector, mode == ModeId.Director ? (director ?? new Director.DirectorSettings()).LobbyValue : ""));
            l.Add(new KeyValuePair<string, string>(KeyVersus, mode == ModeId.Versus ? (versus ?? new Versus.VersusSettings()).LobbyValue : ""));
            return l;
        }

        public static string CheatsValue(bool cheats) { return cheats ? "1" : "0"; }

        /// <summary>The cheat switch a lobby announces (off for an older host without the key).</summary>
        public static bool ReadCheats(Func<string, string> get)
        {
            return Value(get, KeyCheats) == "1";
        }

        /// <summary>The variant a lobby announces (Classic for an older host without the keys).</summary>
        public static AnomalySettings ReadAnomalies(Func<string, string> get)
        {
            AnomalySettings s;
            if (!AnomalySettings.TryParseLobby(Value(get, AnomalySettings.KeyVariant), Value(get, AnomalySettings.KeySettings), out s)) s = new AnomalySettings();
            return s;
        }

        /// <summary>The mode a lobby announces, when it is one this build knows (a guest adopts the host's mode).</summary>
        public static bool TryReadMode(Func<string, string> get, out ModeId mode)
        {
            mode = ModeId.GhostTest;
            int m;
            if (!int.TryParse(Value(get, KeyMode), NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
            // Versus (mode D) is adopted since step 2 of plan M8 + M9 (the game side runs it)
            if (m != (int)ModeId.GhostTest && m != (int)ModeId.Operator && m != (int)ModeId.Guard && m != (int)ModeId.Director && m != (int)ModeId.Versus) return false;
            mode = (ModeId)m;
            return true;
        }

        /// <summary>
        /// Checks a lobby. <paramref name="get"/> returns a key's value, or "" / null when the key is missing (Steam's
        /// GetLobbyData returns "").
        /// </summary>
        public static LobbyCheck Check(Func<string, string> get, string localModVersion, string localBuildId, ModeId localMode)
        {
            return Check(get, localModVersion, localBuildId, localMode, ProtocolInfo.ProtoMinor);
        }

        /// <summary>The same check for a guest speaking protocol 1.<paramref name="localMinor"/> (the host's variant may need more).</summary>
        public static LobbyCheck Check(Func<string, string> get, string localModVersion, string localBuildId, ModeId localMode, ushort localMinor)
        {
            var r = new LobbyCheck();
            r.HostName = Value(get, KeyHostName);
            r.Anomalies = ReadAnomalies(get);
            r.Cheats = ReadCheats(get);
            r.DirectorBudget = Value(get, KeyDirector);
            r.VersusRule = Value(get, KeyVersus);
            if (Value(get, KeyMarker) != MarkerValue)
            {
                r.Error = "this Steam lobby is not a WTTG2 Multiplayer session";
                return r;
            }
            string hostMod = Value(get, KeyMod);
            int proto;
            if (!int.TryParse(Value(get, KeyProto), NumberStyles.None, CultureInfo.InvariantCulture, out proto) || proto != ProtocolInfo.ProtoMajor)
            {
                r.Error = "the host's mod speaks protocol " + Shown(Value(get, KeyProto)) + ", yours " + ProtocolInfo.ProtoMajor
                    + " (host mod " + Shown(hostMod) + ", yours " + localModVersion + "): use the same WTTG2MP version on both PCs";
                return r;
            }
            string hostBuild = Value(get, KeyBuild);
            if (hostBuild.Length == 0 || string.IsNullOrEmpty(localBuildId)
                || !string.Equals(hostBuild, localBuildId, StringComparison.OrdinalIgnoreCase))
            {
                r.Error = "the game builds differ (host " + ShortId(hostBuild) + ", yours " + ShortId(localBuildId)
                    + "): let Steam update Welcome to the Game II on both PCs";
                return r;
            }
            int mode;
            if (!int.TryParse(Value(get, KeyMode), NumberStyles.None, CultureInfo.InvariantCulture, out mode) || mode != (int)localMode)
            {
                r.Error = "the host runs mode " + ModeName(Value(get, KeyMode)) + ", you chose " + localMode;
                return r;
            }
            ushort needed = ProtocolInfo.RequiredGuestMinor(localMode, r.Anomalies.On);
            if (localMinor < needed)
            {
                r.Error = "the host runs " + ProtocolInfo.ModeName(localMode, r.Anomalies.On) + ", which needs protocol 1." + needed + " (you have 1." + localMinor
                    + ", host mod " + Shown(hostMod) + "): update WTTG2MP";
                return r;
            }
            if (!string.Equals(hostMod, localModVersion ?? "", StringComparison.Ordinal))
                r.Warning = "the host has mod version " + Shown(hostMod) + ", you have " + localModVersion + " (same protocol, so it works; better update both)";
            r.Ok = true;
            return r;
        }

        /// <summary>
        /// Finds Steam's "+connect_lobby &lt;id&gt;" in the command line (Steam starts the game that way when a friend's
        /// invite is accepted while the game is not running). Also accepts "+connect_lobby=&lt;id&gt;".
        /// </summary>
        public static bool TryGetConnectLobby(string[] args, out ulong lobby)
        {
            lobby = 0;
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] == null ? "" : args[i].Trim();
                string value = null;
                if (string.Equals(a, "+connect_lobby", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Length) value = args[i + 1];
                }
                else if (a.StartsWith("+connect_lobby=", StringComparison.OrdinalIgnoreCase))
                {
                    value = a.Substring("+connect_lobby=".Length);
                }
                if (value == null) continue;
                ulong id;
                if (ulong.TryParse(value.Trim().Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0)
                {
                    lobby = id;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Same as <see cref="TryGetConnectLobby(string[], out ulong)"/> for a single connect string
        /// (Steam's rich-presence join passes "+connect_lobby 1234").</summary>
        public static bool TryGetConnectLobby(string connect, out ulong lobby)
        {
            lobby = 0;
            if (string.IsNullOrEmpty(connect)) return false;
            return TryGetConnectLobby(connect.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries), out lobby);
        }

        static string Value(Func<string, string> get, string key)
        {
            string v = get(key);
            return v == null ? "" : v.Trim();
        }

        static string Shown(string v)
        {
            return v.Length == 0 ? "(none)" : v;
        }

        static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "(unknown)";
            return id.Length > 8 ? id.Substring(0, 8) : id;
        }

        static string ModeName(string v)
        {
            int m;
            if (int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out m) && m <= 255 && Enum.IsDefined(typeof(ModeId), (byte)m))
                return ((ModeId)(byte)m).ToString();
            return Shown(v);
        }
    }
}
