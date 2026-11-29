using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WTTG2MP.Core.State
{
    /// <summary>
    /// When a timed deep-web site answers (the game's WEBSITE_WINDOW_TIME, same values): a part of every in-game hour.
    /// </summary>
    public enum SiteWindow : byte
    {
        FirstQuarter = 0,
        SecondQuarter = 1,
        ThirdQuarter = 2,
        FourthQuarter = 3,
        FirstHalf = 4,
        SecondHalf = 5,
    }

    /// <summary>The police trace on the hacker's wifi, as the host's PoliceManager has it.</summary>
    public enum TraceStatus : byte
    {
        /// <summary>Not connected: no trace runs (the last network may still be "hot", see <see cref="PcState.HotNetwork"/>).</summary>
        Offline = 0,
        /// <summary>Online, but the night's threats have not begun: the game's timer stands still and restarts with them.</summary>
        Waiting = 1,
        /// <summary>The countdown to the police roll runs.</summary>
        Running = 2,
        /// <summary>The trace completed and the police are on their way (the enemy mutex is POLICE).</summary>
        Raid = 3,
    }

    /// <summary>A deep-web site that only answers during a part of each in-game hour (host's rolled address).</summary>
    public struct SiteInfo
    {
        public string Title;
        /// <summary>The address as the hacker types it, e.g. "a1b2c3.ann".</summary>
        public string Url;
        public SiteWindow Window;
        public bool Visited;

        public bool SameAs(SiteInfo o)
        {
            return Title == o.Title && Url == o.Url && Window == o.Window && Visited == o.Visited;
        }
    }

    /// <summary>One navigation of the hacker's browser.</summary>
    public struct SiteVisit
    {
        /// <summary>Counts up per world on the host; the console logs a visit once.</summary>
        public ushort Seq;
        public byte Hour;
        public byte Minute;
        public string Url;
        /// <summary>The site's title (and page), empty when unknown.</summary>
        public string Title;
        /// <summary>False when the game answered "not found" (wrong address, closed window, offline).</summary>
        public bool Found;

        public bool SameAs(SiteVisit o)
        {
            return Seq == o.Seq && Hour == o.Hour && Minute == o.Minute && Url == o.Url && Title == o.Title && Found == o.Found;
        }
    }

    /// <summary>
    /// The operator's view of the hacker's PC ("operator intel"): the open site, recent visits, the timed deep-web sites
    /// with the host's game clock, the wifi network with the police trace, keys and coins. The host reads it every frame
    /// from its own game; <see cref="PcStateSender"/> sends it on change and once a second while a countdown runs.
    /// Countdowns are the host's values at the time of sending; the console counts on from there for at most
    /// <see cref="PcCountdown.MaxCarry"/> seconds.
    /// </summary>
    public sealed class PcState
    {
        public const byte FormatVersion = 2;
        public const int MaxSites = 32;
        public const int MaxVisits = 8;
        public const int MaxUrl = 200;
        public const int MaxTitle = 80;
        public const int MaxNetwork = 40;
        public const int TotalKeys = 8;

        // PC and browser
        public bool PcOn;
        public bool BrowserOpen;
        public bool BrowserMinimized;
        /// <summary>The address in the browser's bar after the last navigation; empty = no page.</summary>
        public string Url = "";
        public string Title = "";
        public bool PageFound;
        /// <summary>Game clock when the current page was opened.</summary>
        public byte SinceHour, SinceMinute;
        /// <summary>Seconds since the current page was opened (counter).</summary>
        public int OpenSeconds;
        public readonly List<SiteVisit> Visits = new List<SiteVisit>();

        // Game clock (for the site windows)
        public byte Hour, Minute;
        /// <summary>Seconds into the current game minute (counter).</summary>
        public float IntoMinute;
        public float SecondsPerMinute = 30f;
        public readonly List<SiteInfo> Sites = new List<SiteInfo>();

        // Wifi and the police trace
        public bool Online;
        public string Network = "";
        /// <summary>Signal bars 0..3 as the game shows them.</summary>
        public byte Bars;
        public TraceStatus Trace;
        /// <summary>Seconds until the police roll (counter; Running and Waiting).</summary>
        public int TraceSecondsLeft;
        /// <summary>The network's full trace time (networkTrackRate, x0.7 in 1337 mode).</summary>
        public int TraceFullSeconds;
        /// <summary>Chance in percent that the roll at 0 sends the police (networkTrackProbability).</summary>
        public byte TraceChance;
        /// <summary>Offline: the network the hacker left, whose remaining trace time the game keeps for a while.</summary>
        public string HotNetwork = "";
        public int HotSecondsLeft;
        /// <summary>Seconds until the game forgets the hot network (counter).</summary>
        public int HotExpiresIn;

        // Progress
        /// <summary>Keys the game really showed the hacker (<see cref="KeyTally.Found"/>; 0.13.3, before: the game's key counter).</summary>
        public byte KeysFound;
        /// <summary>Key holding sites the hacker opened at least once (<see cref="KeyTally.SitesVisited"/>; format 2).</summary>
        public byte KeySites;
        public float Coins;

        public bool HasHotNetwork { get { return !Online && HotNetwork.Length > 0 && HotExpiresIn > 0; } }

        public PcState Clone()
        {
            var c = new PcState();
            c.CopyFrom(this);
            return c;
        }

        public void CopyFrom(PcState o)
        {
            PcOn = o.PcOn;
            BrowserOpen = o.BrowserOpen;
            BrowserMinimized = o.BrowserMinimized;
            Url = o.Url;
            Title = o.Title;
            PageFound = o.PageFound;
            SinceHour = o.SinceHour;
            SinceMinute = o.SinceMinute;
            OpenSeconds = o.OpenSeconds;
            Visits.Clear();
            Visits.AddRange(o.Visits);
            Hour = o.Hour;
            Minute = o.Minute;
            IntoMinute = o.IntoMinute;
            SecondsPerMinute = o.SecondsPerMinute;
            Sites.Clear();
            Sites.AddRange(o.Sites);
            Online = o.Online;
            Network = o.Network;
            Bars = o.Bars;
            Trace = o.Trace;
            TraceSecondsLeft = o.TraceSecondsLeft;
            TraceFullSeconds = o.TraceFullSeconds;
            TraceChance = o.TraceChance;
            HotNetwork = o.HotNetwork;
            HotSecondsLeft = o.HotSecondsLeft;
            HotExpiresIn = o.HotExpiresIn;
            KeysFound = o.KeysFound;
            KeySites = o.KeySites;
            Coins = o.Coins;
        }

        /// <summary>Everything except the countdowns: a difference here is sent at once.</summary>
        public bool SameContent(PcState o)
        {
            if (o == null || PcOn != o.PcOn || BrowserOpen != o.BrowserOpen || BrowserMinimized != o.BrowserMinimized || Url != o.Url
                || Title != o.Title || PageFound != o.PageFound || SinceHour != o.SinceHour || SinceMinute != o.SinceMinute
                || Hour != o.Hour || Minute != o.Minute || SecondsPerMinute != o.SecondsPerMinute || Online != o.Online
                || Network != o.Network || Bars != o.Bars || Trace != o.Trace || TraceFullSeconds != o.TraceFullSeconds
                || TraceChance != o.TraceChance || HotNetwork != o.HotNetwork || HotSecondsLeft != o.HotSecondsLeft
                || KeysFound != o.KeysFound || KeySites != o.KeySites || Coins != o.Coins || Visits.Count != o.Visits.Count || Sites.Count != o.Sites.Count) return false;
            for (int i = 0; i < Visits.Count; i++) if (!Visits[i].SameAs(o.Visits[i])) return false;
            for (int i = 0; i < Sites.Count; i++) if (!Sites[i].SameAs(o.Sites[i])) return false;
            return true;
        }

        /// <summary>The countdowns (whole seconds), sent at most once a second when nothing else changed.</summary>
        public bool SameCounters(PcState o)
        {
            return o != null && OpenSeconds == o.OpenSeconds && TraceSecondsLeft == o.TraceSecondsLeft && HotExpiresIn == o.HotExpiresIn
                && (int)IntoMinute == (int)o.IntoMinute;
        }

        /// <summary>A visit for the log (the newest are kept).</summary>
        public void AddVisit(SiteVisit v)
        {
            Visits.Add(v);
            while (Visits.Count > MaxVisits) Visits.RemoveAt(0);
        }

        public void Write(BinaryWriter w)
        {
            if (Sites.Count > MaxSites) throw new InvalidOperationException("too many sites");
            if (Visits.Count > MaxVisits) throw new InvalidOperationException("too many visits");
            w.Write(FormatVersion);
            w.Write(PcOn);
            w.Write(BrowserOpen);
            w.Write(BrowserMinimized);
            w.Write(Cut(Url, MaxUrl));
            w.Write(Cut(Title, MaxTitle));
            w.Write(PageFound);
            w.Write(SinceHour);
            w.Write(SinceMinute);
            w.Write(OpenSeconds);
            w.Write((byte)Visits.Count);
            foreach (SiteVisit v in Visits)
            {
                w.Write(v.Seq);
                w.Write(v.Hour);
                w.Write(v.Minute);
                w.Write(Cut(v.Url, MaxUrl));
                w.Write(Cut(v.Title, MaxTitle));
                w.Write(v.Found);
            }
            w.Write(Hour);
            w.Write(Minute);
            w.Write(IntoMinute);
            w.Write(SecondsPerMinute);
            w.Write((byte)Sites.Count);
            foreach (SiteInfo s in Sites)
            {
                w.Write(Cut(s.Title, MaxTitle));
                w.Write(Cut(s.Url, MaxUrl));
                w.Write((byte)s.Window);
                w.Write(s.Visited);
            }
            w.Write(Online);
            w.Write(Cut(Network, MaxNetwork));
            w.Write(Bars);
            w.Write((byte)Trace);
            w.Write(TraceSecondsLeft);
            w.Write(TraceFullSeconds);
            w.Write(TraceChance);
            w.Write(Cut(HotNetwork, MaxNetwork));
            w.Write(HotSecondsLeft);
            w.Write(HotExpiresIn);
            w.Write(KeysFound);
            w.Write(Coins);
            w.Write(KeySites);
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad pc state format " + v);
            PcOn = r.ReadBoolean();
            BrowserOpen = r.ReadBoolean();
            BrowserMinimized = r.ReadBoolean();
            Url = Cut(r.ReadString(), MaxUrl);
            Title = Cut(r.ReadString(), MaxTitle);
            PageFound = r.ReadBoolean();
            SinceHour = r.ReadByte();
            SinceMinute = r.ReadByte();
            OpenSeconds = NonNegative(r.ReadInt32());
            int n = r.ReadByte();
            if (n > MaxVisits) throw new IOException("too many visits: " + n);
            Visits.Clear();
            for (int i = 0; i < n; i++)
            {
                var s = new SiteVisit { Seq = r.ReadUInt16(), Hour = r.ReadByte(), Minute = r.ReadByte() };
                s.Url = Cut(r.ReadString(), MaxUrl);
                s.Title = Cut(r.ReadString(), MaxTitle);
                s.Found = r.ReadBoolean();
                Visits.Add(s);
            }
            Hour = r.ReadByte();
            Minute = r.ReadByte();
            if (Minute > 59 || Hour > 24) throw new IOException("bad clock " + Hour + ":" + Minute);
            float into = r.ReadSingle();
            float spm = r.ReadSingle();
            if (!Finite(into) || !Finite(spm) || spm < 1f || spm > 600f) throw new IOException("bad clock speed");
            SecondsPerMinute = spm;
            IntoMinute = Math.Max(0f, Math.Min(into, spm));
            n = r.ReadByte();
            if (n > MaxSites) throw new IOException("too many sites: " + n);
            Sites.Clear();
            for (int i = 0; i < n; i++)
            {
                var s = new SiteInfo { Title = Cut(r.ReadString(), MaxTitle), Url = Cut(r.ReadString(), MaxUrl) };
                byte win = r.ReadByte();
                if (win > (byte)SiteWindow.SecondHalf) throw new IOException("bad site window " + win);
                s.Window = (SiteWindow)win;
                s.Visited = r.ReadBoolean();
                Sites.Add(s);
            }
            Online = r.ReadBoolean();
            Network = Cut(r.ReadString(), MaxNetwork);
            Bars = Math.Min(r.ReadByte(), (byte)3);
            byte t = r.ReadByte();
            if (t > (byte)TraceStatus.Raid) throw new IOException("bad trace status " + t);
            Trace = (TraceStatus)t;
            TraceSecondsLeft = NonNegative(r.ReadInt32());
            TraceFullSeconds = NonNegative(r.ReadInt32());
            TraceChance = Math.Min(r.ReadByte(), (byte)100);
            HotNetwork = Cut(r.ReadString(), MaxNetwork);
            HotSecondsLeft = NonNegative(r.ReadInt32());
            HotExpiresIn = NonNegative(r.ReadInt32());
            KeysFound = Math.Min(r.ReadByte(), (byte)TotalKeys);
            float coins = r.ReadSingle();
            if (!Finite(coins)) throw new IOException("bad coin amount");
            Coins = coins;
            KeySites = v >= 2 && r.BaseStream.Position < r.BaseStream.Length ? Math.Min(r.ReadByte(), (byte)TotalKeys) : (byte)0;
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append(PcOn ? "pc on" : "pc off");
            sb.Append(BrowserOpen ? ", browser '" + Url + "'" : ", no browser");
            sb.Append(", ").Append(Sites.Count).Append(" timed sites, ").Append(Visits.Count).Append(" visits");
            sb.Append(Online ? ", online on '" + Network + "'" : ", offline");
            sb.Append(", trace ").Append(Trace);
            if (Trace == TraceStatus.Running || Trace == TraceStatus.Waiting) sb.Append(' ').Append(TraceSecondsLeft).Append(" s");
            sb.Append(", keys ").Append(KeysFound).Append(", key sites ").Append(KeySites).Append(", coins ").Append(Coins.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        static string Cut(string s, int max)
        {
            if (s == null) return "";
            return s.Length > max ? s.Substring(0, max) : s;
        }

        static int NonNegative(int v) { return v < 0 ? 0 : v; }

        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
    }

    /// <summary>
    /// Host side: sends the PC state the first time and after <see cref="RequestFull"/> (guest Ready), a changed content
    /// at most every <see cref="MinInterval"/> seconds, and a changed countdown at most every <see cref="TickInterval"/>
    /// seconds; nothing while nothing changes (also while the host is paused, the game's timers stand still).
    /// </summary>
    public sealed class PcStateSender
    {
        public double MinInterval = 0.25;
        public double TickInterval = 1.0;

        PcState lastSent;
        double lastAt = double.MinValue;
        bool needFull = true;

        public int Sent { get; private set; }

        public void RequestFull() { needFull = true; }

        public void Reset()
        {
            lastSent = null;
            lastAt = double.MinValue;
            needFull = true;
        }

        /// <summary>True when a message was sent.</summary>
        public bool Update(PcState current, double now, Func<Protocol.IMessage, bool> send)
        {
            bool full = needFull || lastSent == null;
            bool content = full || !lastSent.SameContent(current);
            if (!content && lastSent.SameCounters(current)) return false;
            if (!full && now - lastAt < (content ? MinInterval : TickInterval)) return false;
            if (!send(new Protocol.PcStateMsg { State = current.Clone() })) return false;
            if (lastSent == null) lastSent = current.Clone();
            else lastSent.CopyFrom(current);
            lastAt = now;
            needFull = false;
            Sent++;
            return true;
        }
    }

    /// <summary>The game's site windows (TheCloud.ValidateURL) and when they change, in game and in real time.</summary>
    public static class SiteSchedule
    {
        /// <summary>The game ends the night when the hour reaches 16 (4 AM).</summary>
        public const int LastHour = 16;

        /// <summary>
        /// The game's own check: the site answers when the current game minute is inside its window, bounds included
        /// (minute 15 belongs to the first and the second quarter, 30 to both halves).
        /// </summary>
        public static bool IsOpen(SiteWindow w, int minute)
        {
            switch (w)
            {
                case SiteWindow.FirstQuarter: return minute >= 0 && minute <= 15;
                case SiteWindow.SecondQuarter: return minute >= 15 && minute <= 30;
                case SiteWindow.ThirdQuarter: return minute >= 30 && minute <= 45;
                case SiteWindow.FourthQuarter: return minute >= 45 && minute <= 60;
                case SiteWindow.FirstHalf: return minute >= 0 && minute <= 30;
                case SiteWindow.SecondHalf: return minute >= 30 && minute <= 60;
                default: return false;
            }
        }

        /// <summary>
        /// The next game minute at which the site's state flips (opens when closed, closes when open). False when that
        /// would be after the night ends.
        /// </summary>
        public static bool NextChange(SiteWindow w, int hour, int minute, out int changeHour, out int changeMinute, out int minutesAway)
        {
            bool open = IsOpen(w, minute);
            for (int k = 1; k <= 60; k++)
            {
                int m = minute + k;
                int h = hour + m / 60;
                m %= 60;
                if (h >= LastHour) break;
                if (IsOpen(w, m) != open)
                {
                    changeHour = h;
                    changeMinute = m;
                    minutesAway = k;
                    return true;
                }
            }
            changeHour = changeMinute = minutesAway = 0;
            return false;
        }

        /// <summary>Real seconds until a change <paramref name="minutesAway"/> game minutes ahead, given the seconds already into this minute.</summary>
        public static float SecondsAway(int minutesAway, float intoMinute, float secondsPerMinute)
        {
            return Math.Max(0f, minutesAway * secondsPerMinute - intoMinute);
        }

        public static string WindowText(SiteWindow w)
        {
            switch (w)
            {
                case SiteWindow.FirstQuarter: return ":00-:15";
                case SiteWindow.SecondQuarter: return ":15-:30";
                case SiteWindow.ThirdQuarter: return ":30-:45";
                case SiteWindow.FourthQuarter: return ":45-:59";
                case SiteWindow.FirstHalf: return ":00-:30";
                case SiteWindow.SecondHalf: return ":30-:59";
                default: return "?";
            }
        }
    }

    /// <summary>How the console counts on between the host's ticks.</summary>
    public static class PcCountdown
    {
        /// <summary>The console counts down by itself for at most this long after the last state (so a paused host freezes it).</summary>
        public const double MaxCarry = 1.5;

        /// <summary>A countdown as shown <paramref name="age"/> seconds after the host sent <paramref name="left"/>.</summary>
        public static double Shown(double left, double age, bool hostPaused)
        {
            if (hostPaused || age < 0) age = 0;
            if (age > MaxCarry) age = MaxCarry;
            return Math.Max(0, left - age);
        }

        /// <summary>"1:05", "0:09", "12:00".</summary>
        public static string Clock(double seconds)
        {
            int s = (int)Math.Ceiling(Math.Max(0, seconds));
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        /// <summary>The countdown's urgency: 0 calm, 1 at 60 s or less, 2 at 30 s or less, 3 at 10 s or less.</summary>
        public static int Level(double secondsLeft)
        {
            if (secondsLeft <= TraceWatch.Thresholds[2]) return 3;
            if (secondsLeft <= TraceWatch.Thresholds[1]) return 2;
            if (secondsLeft <= TraceWatch.Thresholds[0]) return 1;
            return 0;
        }
    }

    /// <summary>What happened to the police trace between two PC states (for the console's log).</summary>
    public enum TraceNoteKind : byte
    {
        Started,
        Resumed,
        Waiting,
        Began,
        Threshold,
        Reset,
        Paused,
        Completed,
    }

    public struct TraceNote
    {
        public TraceNoteKind Kind;
        public string Network;
        public int SecondsLeft;
        /// <summary>For a threshold: 60, 30 or 10.</summary>
        public int Threshold;
        public byte Chance;
        public bool Alert;

        public string Text()
        {
            switch (Kind)
            {
                case TraceNoteKind.Started: return "Online on " + Network + ": police trace " + PcCountdown.Clock(SecondsLeft) + " (then a " + Chance + "% roll)";
                case TraceNoteKind.Resumed: return "Back on " + Network + ": the trace resumes at " + PcCountdown.Clock(SecondsLeft);
                case TraceNoteKind.Waiting: return "Online on " + Network + ": the police trace starts when the night's threats begin";
                case TraceNoteKind.Began: return "The threats began: police trace on " + Network + " " + PcCountdown.Clock(SecondsLeft);
                case TraceNoteKind.Threshold: return "Police trace: " + Threshold + " s left on " + Network;
                case TraceNoteKind.Reset: return "Police trace on " + Network + " restarted: next roll in " + PcCountdown.Clock(SecondsLeft);
                case TraceNoteKind.Paused: return "Offline: trace paused with " + PcCountdown.Clock(SecondsLeft) + " left on " + Network;
                case TraceNoteKind.Completed: return "Police trace complete: the police are coming";
                default: return Kind.ToString();
            }
        }
    }

    /// <summary>
    /// Guest side: compares successive PC states and reports the trace's starts, resets, pauses and the 60/30/10 s
    /// thresholds once each. The first state after the console starts (or after <see cref="Reset"/>) only sets the
    /// baseline.
    /// </summary>
    public sealed class TraceWatch
    {
        public static readonly int[] Thresholds = { 60, 30, 10 };
        /// <summary>A countdown that goes up by more than this between two states was restarted by the game.</summary>
        const int ResetJump = 2;

        bool have;
        TraceStatus status;
        string network = "";
        int left;

        public void Reset() { have = false; }

        public void Observe(PcState s, List<TraceNote> notes)
        {
            if (!have)
            {
                Remember(s);
                return;
            }
            bool sameNet = s.Network == network;
            switch (s.Trace)
            {
                case TraceStatus.Raid:
                    if (status != TraceStatus.Raid) notes.Add(new TraceNote { Kind = TraceNoteKind.Completed, Network = network, Alert = true });
                    break;
                case TraceStatus.Offline:
                    if (status == TraceStatus.Running || status == TraceStatus.Waiting)
                        notes.Add(new TraceNote { Kind = TraceNoteKind.Paused, Network = network, SecondsLeft = left });
                    break;
                case TraceStatus.Waiting:
                    if (status != TraceStatus.Waiting || !sameNet)
                        notes.Add(new TraceNote { Kind = TraceNoteKind.Waiting, Network = s.Network, SecondsLeft = s.TraceSecondsLeft });
                    break;
                case TraceStatus.Running:
                    if (status == TraceStatus.Waiting && sameNet)
                        notes.Add(new TraceNote { Kind = TraceNoteKind.Began, Network = s.Network, SecondsLeft = s.TraceSecondsLeft, Chance = s.TraceChance });
                    else if (status != TraceStatus.Running || !sameNet)
                    {
                        bool resumed = s.TraceFullSeconds > 0 && s.TraceSecondsLeft < s.TraceFullSeconds - ResetJump;
                        notes.Add(new TraceNote { Kind = resumed ? TraceNoteKind.Resumed : TraceNoteKind.Started, Network = s.Network, SecondsLeft = s.TraceSecondsLeft, Chance = s.TraceChance });
                    }
                    else if (s.TraceSecondsLeft > left + ResetJump)
                        notes.Add(new TraceNote { Kind = TraceNoteKind.Reset, Network = s.Network, SecondsLeft = s.TraceSecondsLeft, Chance = s.TraceChance });
                    else
                    {
                        // Only the lowest threshold crossed since the last state is reported.
                        for (int i = Thresholds.Length - 1; i >= 0; i--)
                        {
                            int t = Thresholds[i];
                            if (left > t && s.TraceSecondsLeft <= t)
                            {
                                notes.Add(new TraceNote { Kind = TraceNoteKind.Threshold, Network = s.Network, SecondsLeft = s.TraceSecondsLeft, Threshold = t, Alert = t <= 30 });
                                break;
                            }
                        }
                    }
                    break;
            }
            Remember(s);
        }

        void Remember(PcState s)
        {
            have = true;
            status = s.Trace;
            network = s.Network ?? "";
            left = s.TraceSecondsLeft;
        }
    }
}
