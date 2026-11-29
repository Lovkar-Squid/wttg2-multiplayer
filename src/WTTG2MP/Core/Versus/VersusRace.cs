using System;
using System.Globalization;
using System.IO;

namespace WTTG2MP.Core.Versus
{
    /// <summary>One side's own end of the race (<c>VersusEnd</c>; measured on that side's race clock).</summary>
    public sealed class VersusEnd
    {
        public const int MaxReason = 40, MaxClock = 16;

        public VersusEndKind Kind = VersusEndKind.Ending;
        /// <summary>The game's game-over text ("ASSASSINATED"), empty for an ending.</summary>
        public string Reason = "";
        public double RaceTime;
        /// <summary>The game clock ("2:14 AM").</summary>
        public string Clock = "";
        public int Keys;
        public float Coins;
        public int Knockouts;
        /// <summary>What the knock-outs cost in all ("Knocked out"; 0 with "Death loses").</summary>
        public float CoinsLost;
        public int NotesLost;
        public int KeysForgotten;

        public VersusEnd Clone() { return (VersusEnd)MemberwiseClone(); }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Kind);
            w.Write(VersusNames.Cap(Reason, MaxReason));
            w.Write((float)RaceTime);
            w.Write(VersusNames.Cap(Clock, MaxClock));
            w.Write((byte)Math.Max(0, Math.Min(State.PcState.TotalKeys, Keys)));
            w.Write(Coins);
            w.Write((byte)Math.Max(0, Math.Min(255, Knockouts)));
            w.Write(CoinsLost);
            w.Write((ushort)Math.Max(0, Math.Min(ushort.MaxValue, NotesLost)));
            w.Write((byte)Math.Max(0, Math.Min(255, KeysForgotten)));
        }

        public static VersusEnd Read(BinaryReader r)
        {
            var e = new VersusEnd();
            e.Kind = VersusNames.Checked<VersusEndKind>(r.ReadByte(), "versus end");
            e.Reason = VersusNames.Cap(r.ReadString(), MaxReason);
            e.RaceTime = Math.Max(0f, VersusNames.Finite(r.ReadSingle()));
            e.Clock = VersusNames.Cap(r.ReadString(), MaxClock);
            int keys = r.ReadByte();
            if (keys > State.PcState.TotalKeys) throw new IOException("bad key count " + keys);
            e.Keys = keys;
            e.Coins = VersusNames.Finite(r.ReadSingle());
            e.Knockouts = r.ReadByte();
            e.CoinsLost = Math.Max(0f, VersusNames.Finite(r.ReadSingle()));
            e.NotesLost = r.ReadUInt16();
            e.KeysForgotten = r.ReadByte();
            return e;
        }
    }

    /// <summary>How the referee decided (for the cause text).</summary>
    public enum VersusDecision : byte
    {
        None = 0,
        /// <summary>The winner reached the ending first.</summary>
        Ending = 1,
        /// <summary>"Death loses": the loser died.</summary>
        Death = 2,
        /// <summary>"Death loses": the loser ran out of time.</summary>
        TimesUp = 3,
        /// <summary>"Knocked out": both ran out of time; more keys won (or equal keys: a draw).</summary>
        Keys = 4,
        /// <summary>Two ends within the draw window that name different winners.</summary>
        BothWithin = 5,
        /// <summary>A player left before a result.</summary>
        Left = 6,
    }

    /// <summary>
    /// The race referee (the host's; plan M8 + M9 "Winning", owner answer Q2 of 10 Nov 2026). Each side reports its own end on its
    /// own race clock (both clocks start at GO and stand in the pause, so race times compare and the arrival time of a message
    /// never decides). A first end waits until the rival's race time passed it by <see cref="DrawWindow"/>, the rival's own end
    /// arrived, or <see cref="DecideTimeout"/> real seconds went by. A player who leaves before the decision ends the race with no
    /// result (a crash must not decide a race); a decided result stands. No Unity.
    /// </summary>
    public sealed class VersusRace
    {
        public const double DrawWindow = 1.0;
        public const double DecideTimeout = 5.0;

        readonly VersusDeath rule;
        readonly VersusEnd[] ends = new VersusEnd[2];
        readonly double[] endReal = { double.NaN, double.NaN };
        readonly double[] progress = { -1, -1 };
        readonly bool[] gone = new bool[2];

        public VersusRace(VersusDeath rule) { this.rule = rule; }

        public VersusDeath Rule { get { return rule; } }
        public VersusOutcome Outcome { get; private set; }
        /// <summary>The winner when <see cref="Outcome"/> is Win.</summary>
        public VersusSide Winner { get; private set; }
        public VersusDecision Decision { get; private set; }
        /// <summary>Who left, when the decision is Left.</summary>
        public VersusSide LeftSide { get; private set; }
        public bool Decided { get { return Outcome != VersusOutcome.None; } }

        public VersusEnd EndOf(VersusSide s) { return ends[(int)s]; }
        public bool IsGone(VersusSide s) { return gone[(int)s]; }

        /// <summary>
        /// A side's end. Only its first end counts; with "Knocked out" a death is no end (the knock-out runs in that world) and is
        /// refused. Returns whether it was taken. Ends after the decision are kept for the summary but change nothing.
        /// </summary>
        public bool Report(VersusSide side, VersusEnd e, double real)
        {
            if (e == null || e.Kind == VersusEndKind.Playing) return false; // a snapshot for the card is no end
            int i = (int)side;
            if (ends[i] != null) return false;
            if (rule == VersusDeath.KnockedOut && e.Kind == VersusEndKind.Death) return false;
            if (e.Kind == VersusEndKind.Left)
            {
                gone[i] = true; // leaving is no end of the race: it voids it unless it was decided (Update)
                return true;
            }
            ends[i] = e.Clone();
            endReal[i] = real;
            if (e.RaceTime > progress[i]) progress[i] = e.RaceTime;
            return true;
        }

        /// <summary>A side's race time as last heard (its VersusState; the host's own clock for the host).</summary>
        public void Progress(VersusSide side, double raceTime)
        {
            int i = (int)side;
            if (!double.IsNaN(raceTime) && raceTime > progress[i]) progress[i] = raceTime;
        }

        /// <summary>A side is gone for good (resume window over, Bye, closed game).</summary>
        public void Gone(VersusSide side) { gone[(int)side] = true; }

        /// <summary>
        /// Decides when it can; true in the call that decided. What the reported ends already decide stands; otherwise a side that
        /// is gone without an end of its own voids the race (no result). A side that left after its own end (a death, TIMES UP)
        /// does not: that end still counts.
        /// </summary>
        public bool Update(double real)
        {
            if (Decided) return false;
            if (rule == VersusDeath.KnockedOut ? DecideKnockedOut(real) : DecideDeathLoses(real)) return true;
            for (int i = 0; i < 2; i++)
                if (gone[i] && ends[i] == null)
                {
                    Set(VersusOutcome.NoResult, VersusSide.Host, VersusDecision.Left);
                    LeftSide = (VersusSide)i;
                    return true;
                }
            return false;
        }

        void Set(VersusOutcome o, VersusSide winner, VersusDecision how)
        {
            Outcome = o;
            Winner = winner;
            Decision = how;
        }

        /// <summary>The winner an end names under "Death loses".</summary>
        static VersusSide Claim(VersusSide side, VersusEnd e)
        {
            return e.Kind == VersusEndKind.Ending ? side : VersusNames.Other(side);
        }

        static VersusDecision HowOf(VersusEnd e)
        {
            return e.Kind == VersusEndKind.Ending ? VersusDecision.Ending : e.Kind == VersusEndKind.Death ? VersusDecision.Death : VersusDecision.TimesUp;
        }

        /// <summary>The first end may stand alone: the rival is known to be past it by the window, or it waited long enough.</summary>
        bool RivalPast(VersusSide side, double real)
        {
            int i = (int)side, o = 1 - i;
            if (progress[o] >= ends[i].RaceTime + DrawWindow) return true;
            return real - endReal[i] >= DecideTimeout;
        }

        bool DecideDeathLoses(double real)
        {
            VersusEnd h = ends[0], g = ends[1];
            if (h == null && g == null) return false;
            if (h != null && g != null)
            {
                VersusSide firstSide = h.RaceTime <= g.RaceTime ? VersusSide.Host : VersusSide.Guest;
                VersusEnd first = ends[(int)firstSide], second = ends[1 - (int)firstSide];
                VersusSide c1 = Claim(firstSide, first);
                if (second.RaceTime - first.RaceTime <= DrawWindow)
                {
                    VersusSide c2 = Claim(VersusNames.Other(firstSide), second);
                    if (c1 != c2)
                    {
                        Set(VersusOutcome.Draw, VersusSide.Host, VersusDecision.BothWithin);
                        return true;
                    }
                }
                Set(VersusOutcome.Win, c1, HowOf(first));
                return true;
            }
            VersusSide s = h != null ? VersusSide.Host : VersusSide.Guest;
            if (!RivalPast(s, real)) return false;
            Set(VersusOutcome.Win, Claim(s, ends[(int)s]), HowOf(ends[(int)s]));
            return true;
        }

        bool DecideKnockedOut(double real)
        {
            VersusEnd h = ends[0], g = ends[1];
            bool hEnd = h != null && h.Kind == VersusEndKind.Ending, gEnd = g != null && g.Kind == VersusEndKind.Ending;
            if (hEnd || gEnd)
            {
                if (hEnd && gEnd)
                {
                    if (Math.Abs(h.RaceTime - g.RaceTime) <= DrawWindow) Set(VersusOutcome.Draw, VersusSide.Host, VersusDecision.BothWithin);
                    else Set(VersusOutcome.Win, h.RaceTime < g.RaceTime ? VersusSide.Host : VersusSide.Guest, VersusDecision.Ending);
                    return true;
                }
                VersusSide s = hEnd ? VersusSide.Host : VersusSide.Guest;
                VersusEnd other = ends[1 - (int)s];
                // a rival who is out (TIMES UP) cannot reach the ending any more
                if (other == null && !RivalPast(s, real)) return false;
                Set(VersusOutcome.Win, s, VersusDecision.Ending);
                return true;
            }
            if (h == null || g == null) return false; // TIMES UP on one side: the other may still reach the ending or time out
            if (h.Keys == g.Keys) Set(VersusOutcome.Draw, VersusSide.Host, VersusDecision.Keys);
            else Set(VersusOutcome.Win, h.Keys > g.Keys ? VersusSide.Host : VersusSide.Guest, VersusDecision.Keys);
            return true;
        }

        /// <summary>The result as <paramref name="side"/> reads it.</summary>
        public VersusVerdict VerdictFor(VersusSide side)
        {
            switch (Outcome)
            {
                case VersusOutcome.Win: return Winner == side ? VersusVerdict.YouWin : VersusVerdict.YouLose;
                case VersusOutcome.Draw: return VersusVerdict.Draw;
                case VersusOutcome.NoResult: return VersusVerdict.NoResult;
                default: return VersusVerdict.None;
            }
        }

        /// <summary>The cause in words, with the players' names (the same text on both cards).</summary>
        public string Cause(string hostName, string guestName)
        {
            string[] names = { Name(hostName, "The host"), Name(guestName, "The guest") };
            string w = names[(int)Winner], l = names[1 - (int)Winner];
            VersusEnd we = ends[(int)Winner], le = ends[1 - (int)Winner];
            switch (Decision)
            {
                case VersusDecision.Ending:
                    return w + " reached the ending" + At(we) + " in " + RaceClock(we != null ? we.RaceTime : 0);
                case VersusDecision.Death:
                    return l + " died" + (le != null && le.Reason.Length > 0 ? " (" + le.Reason + ")" : "") + At(le);
                case VersusDecision.TimesUp:
                    return l + " ran out of time (TIMES UP)";
                case VersusDecision.Keys:
                    if (Outcome == VersusOutcome.Draw) return "TIMES UP for both, with " + ends[0].Keys + " keys each";
                    return "TIMES UP for both: " + w + " had " + we.Keys + " keys, " + l + " " + le.Keys;
                case VersusDecision.BothWithin:
                    return names[0] + " (" + What(ends[0]) + ") and " + names[1] + " (" + What(ends[1]) + ") within 1 s of each other";
                case VersusDecision.Left:
                    return names[(int)LeftSide] + " left the race";
                default:
                    return "";
            }
        }

        static string Name(string n, string fallback) { return string.IsNullOrEmpty(n) ? fallback : n; }

        static string At(VersusEnd e) { return e != null && e.Clock.Length > 0 ? " at " + e.Clock : ""; }

        static string What(VersusEnd e)
        {
            if (e == null) return "?";
            switch (e.Kind)
            {
                case VersusEndKind.Ending: return "the ending";
                case VersusEndKind.Death: return "died";
                case VersusEndKind.TimesUp: return "TIMES UP";
                default: return "left";
            }
        }

        /// <summary>"41:12" (or "1:02:03") for race seconds.</summary>
        public static string RaceClock(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            long t = (long)Math.Floor(seconds);
            long h = t / 3600, m = t / 60 % 60, s = t % 60;
            return h > 0
                ? h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture)
                : m.ToString(CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
