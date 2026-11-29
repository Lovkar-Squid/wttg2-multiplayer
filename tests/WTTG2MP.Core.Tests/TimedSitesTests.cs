using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The timed sites list shared by the operator console and the Assistant's Sites tab (0.14.4).</summary>
    public class TimedSitesTests
    {
        static PcState State(int hour, int minute, float into = 0f, float spm = 3f, params SiteInfo[] sites)
        {
            var pc = new PcState { Hour = (byte)hour, Minute = (byte)minute, IntoMinute = into, SecondsPerMinute = spm };
            foreach (SiteInfo s in sites) pc.Sites.Add(s);
            return pc;
        }

        static SiteInfo Site(string title, SiteWindow w)
        {
            return new SiteInfo { Title = title, Url = title.ToLowerInvariant() + ".ann", Window = w };
        }

        [Fact]
        public void An_open_site_says_when_it_closes_and_a_shut_one_when_it_opens()
        {
            var rows = TimedSites.Build(State(12, 5, 0f, 3f, Site("A", SiteWindow.FirstQuarter), Site("B", SiteWindow.SecondQuarter)), 0);
            Assert.Equal("A", rows[0].Site.Title);
            Assert.True(rows[0].Open);
            Assert.Equal("closes 12:16 AM (0:33)", rows[0].When);
            Assert.Equal("B", rows[1].Site.Title);
            Assert.False(rows[1].Open);
            Assert.Equal("opens 12:15 AM (0:30)", rows[1].When);
        }

        [Fact]
        public void The_seconds_into_the_minute_and_the_carry_count_down_and_never_go_below_zero()
        {
            PcState pc = State(12, 5, 1f, 3f, Site("A", SiteWindow.SecondQuarter));
            Assert.Equal("opens 12:15 AM (0:29)", TimedSites.Build(pc, 0)[0].When);
            Assert.Equal("opens 12:15 AM (0:28)", TimedSites.Build(pc, 1)[0].When);
            Assert.Equal("opens 12:15 AM (0:00)", TimedSites.Build(pc, 99)[0].When);
        }

        [Fact]
        public void Open_sites_come_first_closing_soonest_first_then_the_shut_ones_by_how_soon_they_open()
        {
            PcState pc = State(12, 5, 0f, 3f,
                Site("OpenHalf", SiteWindow.FirstHalf),
                Site("ShutThird", SiteWindow.ThirdQuarter),
                Site("OpenQuarter", SiteWindow.FirstQuarter),
                Site("ShutSecond", SiteWindow.SecondQuarter));
            var rows = TimedSites.Build(pc, 0);
            Assert.Equal(new[] { "OpenQuarter", "OpenHalf", "ShutSecond", "ShutThird" }, new[] { rows[0].Site.Title, rows[1].Site.Title, rows[2].Site.Title, rows[3].Site.Title });
        }

        [Fact]
        public void Nothing_changes_after_the_night_ends()
        {
            var rows = TimedSites.Build(State(15, 50, 0f, 3f, Site("Late", SiteWindow.FourthQuarter), Site("Early", SiteWindow.FirstQuarter)), 0);
            Assert.Equal("open till the end", rows[0].When);
            Assert.False(rows[0].Changes);
            Assert.Equal("shut for tonight", rows[1].When);
        }

        [Fact]
        public void A_change_within_a_minute_is_flagged_soon_and_a_later_one_is_not()
        {
            var rows = TimedSites.Build(State(12, 5, 0f, 3f, Site("Soon", SiteWindow.FirstQuarter), Site("Later", SiteWindow.FirstHalf)), 0);
            Assert.True(rows[0].ChangesSoon);
            Assert.False(rows[1].ChangesSoon);
            Assert.False(TimedSites.Build(State(15, 50, 0f, 3f, Site("Late", SiteWindow.FourthQuarter)), 0)[0].ChangesSoon);
        }

        [Fact]
        public void The_clock_line_gives_the_game_clock_and_the_speed()
        {
            Assert.Equal("game clock 12:05 AM   1 game min = 3 s", TimedSites.ClockLine(State(12, 5)));
            Assert.Equal("game clock 9:30 PM   1 game min = 5 s", TimedSites.ClockLine(State(9, 30, 0f, 5f)));
        }

        [Fact]
        public void No_state_or_no_sites_give_an_empty_list()
        {
            Assert.Empty(TimedSites.Build(null, 0));
            Assert.Empty(TimedSites.Build(new PcState(), 0));
        }
    }
}
