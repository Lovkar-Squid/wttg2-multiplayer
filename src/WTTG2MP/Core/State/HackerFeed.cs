using System;
using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.State
{
    /// <summary>One line of the guard's hacker feed.</summary>
    public struct FeedLine
    {
        /// <summary>The game clock when it happened ("01:23"), empty before the first PC state.</summary>
        public string Clock;
        public string Text;
        /// <summary>Danger for the hacker (shown in the warning colour).</summary>
        public bool Alert;

        public override string ToString() { return (Clock.Length > 0 ? Clock + "  " : "") + Text; }
    }

    /// <summary>
    /// Mode A (plan M5): the guard's live feed of what the hacker does, made from the states the host already sends for the
    /// operator console (the PC: address visits, coins, keys, wifi, the police trace; the operator state: a hack, the police
    /// scanner's warning) and the guard world (deliveries). Each state is compared with the one before; the first of each
    /// kind only sets the baseline. The browser itself is not synced (plan M5): the feed shows addresses only. Unit-tested.
    /// </summary>
    public sealed class HackerFeed
    {
        public const int MaxLines = 40;

        readonly List<FeedLine> lines = new List<FeedLine>();
        readonly TraceWatch traceWatch = new TraceWatch();
        readonly List<TraceNote> notes = new List<TraceNote>();
        PcState lastPc;
        OperatorState lastOp;
        GuardWorldState lastWorld;
        string clock = "";

        /// <summary>Oldest first.</summary>
        public IList<FeedLine> Lines { get { return lines; } }
        public int Added { get; private set; }
        /// <summary>The latest PC state (null before the first).</summary>
        public PcState Pc { get { return lastPc; } }
        public OperatorState Operator { get { return lastOp; } }

        public void Reset()
        {
            lines.Clear();
            traceWatch.Reset();
            lastPc = null;
            lastOp = null;
            lastWorld = null;
            clock = "";
        }

        public void Add(string text, bool alert)
        {
            lines.Add(new FeedLine { Clock = clock, Text = text, Alert = alert });
            while (lines.Count > MaxLines) lines.RemoveAt(0);
            Added++;
        }

        public void OnPc(PcState n)
        {
            if (n == null) return;
            clock = n.Hour.ToString("00", CultureInfo.InvariantCulture) + ":" + n.Minute.ToString("00", CultureInfo.InvariantCulture);
            notes.Clear();
            traceWatch.Observe(n, notes);
            foreach (TraceNote t in notes) Add(t.Text(), t.Alert);
            PcState o = lastPc;
            lastPc = n.Clone();
            if (o == null) return;
            if (n.PcOn != o.PcOn) Add(n.PcOn ? "The hacker turned the PC on" : "The hacker's PC is off", false);
            else if (n.BrowserOpen != o.BrowserOpen) Add(n.BrowserOpen ? "The hacker opened the browser" : "The hacker closed the browser", false);
            ushort lastSeq = o.Visits.Count > 0 ? o.Visits[o.Visits.Count - 1].Seq : (ushort)0;
            foreach (SiteVisit v in n.Visits)
            {
                int ahead = (ushort)(v.Seq - lastSeq);
                if (ahead < 1 || ahead > 1000) continue;
                Add(v.Found ? "Visited " + (v.Title.Length > 0 ? v.Title + " (" + v.Url + ")" : v.Url) : "Tried " + v.Url + " (not found)", false);
            }
            float d = n.Coins - o.Coins;
            if (Math.Abs(d) >= 0.5f)
                Add((d > 0 ? "+" + Coins(d) + " DOS coins" : "Spent " + Coins(-d) + " DOS coins") + " (now " + Coins(n.Coins) + ")", false);
            if (n.KeysFound > o.KeysFound) Add("Found a key (" + n.KeysFound + " of " + PcState.TotalKeys + ")", false);
            if (n.Online != o.Online) Add(n.Online ? "Online on " + Net(n.Network) : "Went offline", false);
            else if (n.Online && n.Network != o.Network) Add("Switched to " + Net(n.Network), false);
        }

        public void OnOperator(OperatorState n)
        {
            if (n == null) return;
            OperatorState o = lastOp;
            lastOp = n.Clone();
            if (o == null) return;
            if (n.BeingHacked && !o.BeingHacked) Add("The hacker is being hacked!", true);
            else if (!n.BeingHacked && o.BeingHacked) Add("The hack is over", false);
            if (n.PoliceWarning && !o.PoliceWarning && n.OwnsPoliceScanner) Add("Police scanner: a trace is closing in", true);
            if (n.OwnsPoliceScanner && !o.OwnsPoliceScanner) Add("The hacker has a police scanner now", false);
        }

        public void OnWorld(GuardWorldState n)
        {
            if (n == null) return;
            GuardWorldState o = lastWorld;
            lastWorld = n.Clone();
            if (o == null) return;
            foreach (PackageInfo p in n.Packages)
            {
                PackageInfo before;
                if (!o.TryPackage(p.Id, out before))
                    Add(p.Landed ? "A box is at the drop spot (" + Product(p.Product) + ")" : "A drone is bringing " + Product(p.Product), false);
                else if (p.Landed && !before.Landed) Add("The drone dropped the box (" + Product(p.Product) + ")", false);
            }
            foreach (PackageInfo p in o.Packages)
            {
                PackageInfo now;
                if (!n.TryPackage(p.Id, out now)) Add("The box was picked up (" + Product(p.Product) + ")", false);
            }
        }

        static string Coins(float c) { return c.ToString("0", CultureInfo.InvariantCulture); }

        static string Net(string n) { return string.IsNullOrEmpty(n) ? "a network" : n; }

        /// <summary>The game's HARDWARE_PRODUCTS names in plain words (display only; an unknown value prints its number).</summary>
        public static string Product(byte p)
        {
            switch (p)
            {
                case 0: return "wifi dongle level 2";
                case 1: return "wifi dongle level 3";
                case 2: return "motion sensor";
                case 3: return "remote VPN";
                case 4: return "police scanner";
                case 5: return "floppy disk";
                case 6: return "Blue Whisper";
                default: return "product " + p;
            }
        }
    }
}
