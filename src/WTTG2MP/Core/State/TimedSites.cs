using System;
using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.State
{
    /// <summary>One timed deep-web site as the console and the Assistant list it: open or shut now, and its next change.</summary>
    public struct TimedSiteRow
    {
        public SiteInfo Site;
        public bool Open;
        /// <summary>The state flips again before the night ends (<see cref="ChangeHour"/>:<see cref="ChangeMinute"/>).</summary>
        public bool Changes;
        public int ChangeHour, ChangeMinute;
        /// <summary>Real seconds until the change (<see cref="double.MaxValue"/> when there is none).</summary>
        public double Seconds;

        /// <summary>"closes 1:15 AM (0:42)", "opens 1:30 AM (2:10)", or the end-of-night wording.</summary>
        public string When
        {
            get
            {
                if (!Changes) return Open ? "open till the end" : "shut for tonight";
                return (Open ? "closes " : "opens ") + WorldState.ClockText(ChangeHour, ChangeMinute) + " (" + PcCountdown.Clock(Seconds) + ")";
            }
        }

        /// <summary>The state changes within a minute (the lists tint it).</summary>
        public bool ChangesSoon { get { return Changes && Seconds <= 60; } }
    }

    /// <summary>
    /// The timed sites list shared by the operator console and the Assistant: the one reader is <c>PcIntelHost</c> (the game's
    /// site windows and clock) and this is its one formatting. Only the sites' hours: nothing here says which sites hold keys.
    /// </summary>
    public static class TimedSites
    {
        /// <summary>At most this many rows are listed (the game has 11).</summary>
        public const int MaxRows = 14;

        /// <summary>
        /// The rows for the state's clock: open sites first (closing soonest first), then the shut ones by how soon they open.
        /// <paramref name="carry"/> is the real time already passed since the state was read (0 when it is read live).
        /// </summary>
        public static List<TimedSiteRow> Build(PcState pc, double carry)
        {
            var rows = new List<TimedSiteRow>();
            if (pc == null) return rows;
            foreach (SiteInfo s in pc.Sites)
            {
                var r = new TimedSiteRow { Site = s, Open = SiteSchedule.IsOpen(s.Window, pc.Minute) };
                int away;
                r.Changes = SiteSchedule.NextChange(s.Window, pc.Hour, pc.Minute, out r.ChangeHour, out r.ChangeMinute, out away);
                r.Seconds = r.Changes ? Math.Max(0, SiteSchedule.SecondsAway(away, pc.IntoMinute, pc.SecondsPerMinute) - carry) : double.MaxValue;
                rows.Add(r);
            }
            rows.Sort((a, b) => a.Open != b.Open ? (a.Open ? -1 : 1) : a.Seconds.CompareTo(b.Seconds));
            return rows;
        }

        /// <summary>"game clock 12:30 AM   1 game min = 3 s".</summary>
        public static string ClockLine(PcState pc)
        {
            return "game clock " + WorldState.ClockText(pc.Hour, pc.Minute) + "   1 game min = " + pc.SecondsPerMinute.ToString("0", CultureInfo.InvariantCulture) + " s";
        }
    }
}
