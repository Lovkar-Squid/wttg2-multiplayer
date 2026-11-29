using WTTG2MP.Core.Session;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The game's microphone check in a session (owner answer 23 Oct 2026).</summary>
    public class GameMicTests
    {
        [Fact]
        public void Single_player_keeps_the_players_option()
        {
            Assert.False(GameMic.ForcedOff(false, false, false));
            Assert.False(GameMic.ForcedOff(false, true, false));
            Assert.True(GameMic.Listens(false, false, false, true));
            Assert.False(GameMic.Listens(false, false, false, false));
        }

        [Fact]
        public void A_session_turns_the_check_off_by_default()
        {
            Assert.True(GameMic.ForcedOff(true, true, false));
            Assert.False(GameMic.Listens(true, true, false, true));
        }

        [Fact]
        public void The_host_switch_gives_the_host_the_players_option_back()
        {
            Assert.False(GameMic.ForcedOff(true, true, true));
            Assert.True(GameMic.Listens(true, true, true, true));
            Assert.False(GameMic.Listens(true, true, true, false)); // the switch never turns on a mic the player turned off
        }

        [Fact]
        public void A_guest_never_listens()
        {
            Assert.True(GameMic.ForcedOff(true, false, false));
            Assert.True(GameMic.ForcedOff(true, false, true));
            Assert.False(GameMic.Listens(true, false, true, true));
        }

        [Fact]
        public void The_override_reads_off_and_gives_the_players_value_back()
        {
            var o = new MicOverride();
            bool mic = true;
            mic = o.Step(true, mic);
            Assert.False(mic);
            Assert.True(o.Active);
            Assert.True(o.PlayerValue);
            mic = o.Step(true, mic); // later frames keep it off and remember the player's value, not our own false
            Assert.False(mic);
            Assert.True(o.PlayerValue);
            mic = o.Step(false, mic);
            Assert.True(mic);
            Assert.False(o.Active);
        }

        [Fact]
        public void A_player_whose_mic_is_off_stays_off()
        {
            var o = new MicOverride();
            bool mic = o.Step(true, false);
            Assert.False(mic);
            Assert.False(o.PlayerValue);
            Assert.False(o.Step(false, mic));
        }

        [Fact]
        public void Without_a_session_the_override_changes_nothing()
        {
            var o = new MicOverride();
            Assert.True(o.Step(false, true));
            Assert.False(o.Step(false, false));
            Assert.False(o.Active);
            Assert.True(o.BeforeWrite(true));
            Assert.True(o.AfterWrite(true));
        }

        [Fact]
        public void A_write_to_disk_gets_the_players_own_value()
        {
            var o = new MicOverride();
            bool mic = o.Step(true, true);
            mic = o.BeforeWrite(mic);
            Assert.True(mic); // what the options file gets
            mic = o.AfterWrite(mic);
            Assert.False(mic); // the game reads off again
            Assert.True(o.Active);
        }
    }
}
