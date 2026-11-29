using System.Collections.Generic;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class LobbyMetadataTests
    {
        const string Build = "92d04715-079c-4ec0-8f92-c68fa75ccbf8";

        static Dictionary<string, string> HostLobby(string mod = "0.2.0", string build = Build, ModeId mode = ModeId.GhostTest)
        {
            var d = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make(mod, build, mode, "Host")) d[kv.Key] = kv.Value;
            return d;
        }

        static LobbyCheck Check(Dictionary<string, string> lobby, string mod = "0.2.0", string build = Build, ModeId mode = ModeId.GhostTest)
        {
            // Steam's GetLobbyData returns "" for a missing key
            return LobbyMetadata.Check(k => lobby.ContainsKey(k) ? lobby[k] : "", mod, build, mode);
        }

        [Fact]
        public void Same_mod_and_build_is_ok()
        {
            LobbyCheck c = Check(HostLobby());
            Assert.True(c.Ok);
            Assert.Null(c.Error);
            Assert.Null(c.Warning);
            Assert.Equal("Host", c.HostName);
        }

        [Fact]
        public void Lobby_without_marker_is_refused()
        {
            LobbyCheck c = Check(new Dictionary<string, string>());
            Assert.False(c.Ok);
            Assert.Contains("not a WTTG2 Multiplayer session", c.Error);
        }

        [Fact]
        public void Protocol_major_mismatch_is_refused_and_names_both_versions()
        {
            Dictionary<string, string> l = HostLobby("0.9.0");
            l[LobbyMetadata.KeyProto] = (ProtocolInfo.ProtoMajor + 1).ToString();
            LobbyCheck c = Check(l);
            Assert.False(c.Ok);
            Assert.Contains("protocol " + (ProtocolInfo.ProtoMajor + 1), c.Error);
            Assert.Contains("0.9.0", c.Error);
            Assert.Contains("same WTTG2MP version", c.Error);
        }

        [Fact]
        public void Missing_or_garbage_protocol_is_refused()
        {
            Dictionary<string, string> l = HostLobby();
            l[LobbyMetadata.KeyProto] = "one";
            Assert.False(Check(l).Ok);
            l.Remove(LobbyMetadata.KeyProto);
            Assert.Contains("(none)", Check(l).Error);
        }

        [Fact]
        public void Build_mismatch_is_refused()
        {
            LobbyCheck c = Check(HostLobby(build: "11111111-0000-0000-0000-000000000000"));
            Assert.False(c.Ok);
            Assert.Contains("game builds differ", c.Error);
            Assert.Contains("11111111", c.Error);
            Assert.Contains("92d04715", c.Error);
        }

        [Fact]
        public void Build_ids_compare_case_insensitively()
        {
            Assert.True(Check(HostLobby(build: Build.ToUpperInvariant())).Ok);
        }

        [Fact]
        public void Empty_build_on_either_side_fails_closed()
        {
            Assert.False(Check(HostLobby(build: "")).Ok);
            Assert.False(Check(HostLobby(), build: "").Ok);
            Assert.False(Check(HostLobby(), build: null).Ok);
        }

        [Fact]
        public void Mode_mismatch_is_refused()
        {
            LobbyCheck c = Check(HostLobby(mode: ModeId.Operator));
            Assert.False(c.Ok);
            Assert.Contains("Operator", c.Error);
        }

        [Fact]
        public void Other_mod_version_with_the_same_protocol_only_warns()
        {
            LobbyCheck c = Check(HostLobby("0.2.1"));
            Assert.True(c.Ok);
            Assert.Contains("0.2.1", c.Warning);
        }

        [Fact]
        public void Connect_lobby_from_the_command_line()
        {
            ulong id;
            Assert.True(LobbyMetadata.TryGetConnectLobby(new[] { "WTTG2.exe", "+connect_lobby", "109775241058543776" }, out id));
            Assert.Equal(109775241058543776UL, id);
            Assert.True(LobbyMetadata.TryGetConnectLobby(new[] { "WTTG2.exe", "-screen-fullscreen", "0", "+connect_lobby=109775241058543777" }, out id));
            Assert.Equal(109775241058543777UL, id);
            Assert.True(LobbyMetadata.TryGetConnectLobby("+connect_lobby 109775241058543778", out id));
            Assert.Equal(109775241058543778UL, id);
        }

        [Fact]
        public void Connect_lobby_absent_or_broken()
        {
            ulong id;
            Assert.False(LobbyMetadata.TryGetConnectLobby(new[] { "WTTG2.exe" }, out id));
            Assert.False(LobbyMetadata.TryGetConnectLobby(new[] { "WTTG2.exe", "+connect_lobby" }, out id));
            Assert.False(LobbyMetadata.TryGetConnectLobby(new[] { "+connect_lobby", "abc" }, out id));
            Assert.False(LobbyMetadata.TryGetConnectLobby(new[] { "+connect_lobby", "0" }, out id));
            Assert.False(LobbyMetadata.TryGetConnectLobby((string[])null, out id));
            Assert.False(LobbyMetadata.TryGetConnectLobby("", out id));
            Assert.Equal(0UL, id);
        }

        [Fact]
        public void A_guest_adopts_a_known_mode_of_the_lobby()
        {
            var d = new Dictionary<string, string> { { LobbyMetadata.KeyMode, "1" } };
            ModeId m;
            Assert.True(LobbyMetadata.TryReadMode(k => d.ContainsKey(k) ? d[k] : "", out m));
            Assert.Equal(ModeId.Operator, m);
            d[LobbyMetadata.KeyMode] = "4"; // Versus (mode D, since step 2 of plan M8 + M9)
            Assert.True(LobbyMetadata.TryReadMode(k => d.ContainsKey(k) ? d[k] : "", out m));
            Assert.Equal(ModeId.Versus, m);
            d[LobbyMetadata.KeyMode] = "5"; // a mode this build does not know
            Assert.False(LobbyMetadata.TryReadMode(k => d.ContainsKey(k) ? d[k] : "", out m));
            d[LobbyMetadata.KeyMode] = "x";
            Assert.False(LobbyMetadata.TryReadMode(k => d.ContainsKey(k) ? d[k] : "", out m));
        }
    }
}
