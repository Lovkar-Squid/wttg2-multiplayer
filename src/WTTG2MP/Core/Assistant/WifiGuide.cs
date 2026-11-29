using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>The game's security kinds (the same numbers as its WIFI_SECURITY enum).</summary>
    public static class WifiSecurity
    {
        public const int None = 0, Wep = 1, Wpa = 2, Wpa2 = 3;

        public static string Name(int s)
        {
            switch (s)
            {
                case Wep: return "WEP";
                case Wpa: return "WPA";
                case Wpa2: return "WPA2";
                default: return "open";
            }
        }
    }

    /// <summary>What the game's own definition says about one wifi network at one place (read at runtime, never typed in here).</summary>
    public sealed class WifiNetworkFacts
    {
        public string Name = "";
        public int Security;
        /// <summary>The definition's bars (0..3) before the dongle's boost.</summary>
        public int Strength;
        /// <summary>Seconds until the police roll on this network.</summary>
        public float TrackRate;
        /// <summary>0..1 chance that a roll sends the police.</summary>
        public float TrackProbability;
        public int Channel;
        /// <summary>WEP: the open port is drawn from [PortStart, PortEnd).</summary>
        public int PortStart, PortEnd;
        /// <summary>WPA/WPA2: the injections needed are drawn from [InjectionStart, InjectionEnd).</summary>
        public int InjectionStart, InjectionEnd;
        /// <summary>This many injections in one burst take the network offline.</summary>
        public int MaxInjection;
        /// <summary>Seconds after the last injection until a burst counts as over.</summary>
        public float InjectionCoolOff;
        /// <summary>Seconds an overloaded network stays offline.</summary>
        public float OfflineCoolOff;
        /// <summary>Where the dongle has to sit for this entry to be in range ("Main room"); "" when unknown.</summary>
        public string Spot = "";
        /// <summary>The hacker cracked it (the game's own record).</summary>
        public bool Cracked;
        /// <summary>The password; only read by the guide when <see cref="Cracked"/> is set.</summary>
        public string Password = "";
    }

    /// <summary>The numbers of one skyBREAK cracker (its scan and crack times in seconds).</summary>
    public sealed class CrackerFacts
    {
        public bool Owned;
        public float ScanMin, ScanMax, CrackMin, CrackMax;
    }

    /// <summary>Everything the Wifi helper needs from the game, gathered by the game side.</summary>
    public sealed class WifiWorld
    {
        public bool Leet;
        /// <summary>Bars the dongle adds (0..2).</summary>
        public int Boost;
        public readonly List<WifiNetworkFacts> Networks = new List<WifiNetworkFacts>();
        /// <summary>The names of the networks in range of the dongle right now.</summary>
        public readonly HashSet<string> VisibleNow = new HashSet<string>();
        /// <summary>Null when the game's cracker was not found.</summary>
        public CrackerFacts Wep, Wpa, Wpa2;
    }

    /// <summary>
    /// The rules of the game's wifi, as read from its code (PoliceManager, WifiManager, the skyBREAK crackers) with the numbers
    /// supplied by the game's own definitions at runtime, and the Wifi helper's text built from them. A password is only ever
    /// written for a network whose <see cref="WifiNetworkFacts.Cracked"/> is set.
    /// </summary>
    public static class WifiGuide
    {
        /// <summary>1337 mode runs the first police trace of a connection at this share of the network's trace time.</summary>
        public const float LeetTraceFactor = 0.7f;
        /// <summary>The WEP probe sweeps this many seconds per port.</summary>
        public const float ProbeSecondsPerPort = 0.1f;
        /// <summary>Injections go out this often.</summary>
        public const float InjectionInterval = 0.1f;

        // ---------------------------------------------------------------- rules

        /// <summary>The first police countdown after connecting (not resumed from a hot network).</summary>
        public static float FirstTraceSeconds(float trackRate, bool leet)
        {
            return leet ? trackRate * LeetTraceFactor : trackRate;
        }

        /// <summary>The game's whole percentage (the roll compares an integer, rounded to even like Mathf.RoundToInt).</summary>
        public static int ChancePercent(float probability)
        {
            return (int)Math.Round(probability * 100f, MidpointRounding.ToEven);
        }

        /// <summary>
        /// How long the police take on average: the first window plus a full window for every roll that fails. The roll draws
        /// 0..100 (101 values) and succeeds below the percentage, so a roll succeeds with pct/101. -1 when the chance is 0.
        /// </summary>
        public static float AverageTraceSeconds(float trackRate, float probability, bool leet)
        {
            int pct = ChancePercent(probability);
            if (pct <= 0) return -1f;
            float perRoll = Math.Min(1f, pct / 101f);
            return FirstTraceSeconds(trackRate, leet) + (1f / perRoll - 1f) * trackRate;
        }

        /// <summary>The bars the hacker sees with the dongle's boost (the game caps them at 3); 0 or less means out of range.</summary>
        public static int Bars(int strength, int boost)
        {
            return Math.Min(strength + boost, 3);
        }

        /// <summary>The most injections that can go out in one burst without taking the network offline.</summary>
        public static int SafeBurst(int maxInjection)
        {
            return Math.Max(1, maxInjection - 1);
        }

        /// <summary>The injections a network needs at most (the definition's range is drawn with an exclusive end).</summary>
        public static int MaxNeeded(int start, int end)
        {
            return end > start ? end - 1 : start;
        }

        /// <summary>The bursts needed for <paramref name="needed"/> injections.</summary>
        public static int Bursts(int needed, int maxInjection)
        {
            int burst = SafeBurst(maxInjection);
            return Math.Max(1, (needed + burst - 1) / burst);
        }

        /// <summary>The longest the WEP probe runs over the network's port range, in seconds.</summary>
        public static float ProbeSeconds(int portStart, int portEnd)
        {
            return Math.Max(0, MaxNeeded(portStart, portEnd) - portStart) * ProbeSecondsPerPort;
        }

        /// <summary>Whole seconds, or one decimal when it is not whole ("8", "8.5").</summary>
        public static string Secs(float s)
        {
            if (Math.Abs(s - Math.Round(s)) < 0.05f) return ((int)Math.Round(s)).ToString(CultureInfo.InvariantCulture);
            return s.ToString("0.#", CultureInfo.InvariantCulture);
        }

        static string Range(float a, float b)
        {
            return Math.Abs(a - b) < 0.05f ? Secs(a) : Secs(a) + "-" + Secs(b);
        }

        // ---------------------------------------------------------------- the text

        /// <summary>The whole Wifi helper list: passwords cracked, how to crack with skyBREAK, then every network.</summary>
        public static List<PanelLine> Build(WifiWorld w, bool onlyVisible)
        {
            var o = new PanelLines();
            if (w == null || w.Networks.Count == 0)
            {
                o.Add(LineKind.Dim, "The game's wifi list is not loaded yet.");
                return o.Lines;
            }
            AddCracked(o, w);
            AddHowTo(o, w);
            AddNetworks(o, w, onlyVisible);
            return o.Lines;
        }

        static void AddCracked(PanelLines o, WifiWorld w)
        {
            o.Add(LineKind.Heading, "Passwords you cracked");
            var seen = new HashSet<string>();
            int n = 0;
            foreach (WifiNetworkFacts f in w.Networks)
            {
                if (!f.Cracked || f.Security == WifiSecurity.None || string.IsNullOrEmpty(f.Password)) continue;
                if (!seen.Add(f.Name)) continue;
                o.Add(LineKind.Cracked, AssistantText.CrackedLine(f.Name, f.Password));
                n++;
            }
            if (n == 0) o.Add(LineKind.Dim, "None yet. The networks you crack with skyBREAK are remembered here until the game is closed.");
            o.Gap();
        }

        static void AddHowTo(PanelLines o, WifiWorld w)
        {
            o.Add(LineKind.Heading, "How to crack a network");
            o.Add(LineKind.Body, "Open skyBREAK on your desktop. Its commands: wep, wpa, wpa2 (pick the cracker), list (the crackers you own), help, clear, exit (back one level) and quit. "
                + "In a cracker, scan lists the networks of that kind that are online and in range of your dongle.");
            o.Add(LineKind.Dim, w.Leet
                ? "1337 mode: the first police trace after you connect runs at 70% of the network's trace time (shown below as the 1337 time)."
                : "Normal mode: the first police trace after you connect runs the network's full trace time.");
            if (w.Boost > 0) o.Add(LineKind.Dim, "Your dongle adds " + w.Boost + (w.Boost == 1 ? " bar" : " bars") + " (3 at most), so more networks reach you.");
            o.Gap();

            o.Add(LineKind.Title, "WEP" + OwnedNote(w.Wep, false));
            o.Add(LineKind.Mono, "1. wep");
            o.Add(LineKind.Mono, "2. scan" + ScanNote(w.Wep));
            o.Add(LineKind.Mono, "3. probe <BSSID> <first port> <last port>");
            o.Add(LineKind.Dim, "Ports run 1-1000, the last one not below the first; the probe sweeps 10 ports a second and stops at the open port. Each network below says where its open port can be.");
            o.Add(LineKind.Mono, "4. crack <BSSID> <CH> <PORT>" + CrackNote(w.Wep));
            o.Add(LineKind.Body, "The cracker prints PASSWORD FOUND. Then click the wifi icon, pick the network and type the password.");
            o.Gap();

            AddInjectionHowTo(o, w, "WPA", "wpa", w.Wpa);
            AddInjectionHowTo(o, w, "WPA2", "wpa2", w.Wpa2);
        }

        static void AddInjectionHowTo(PanelLines o, WifiWorld w, string title, string cmd, CrackerFacts c)
        {
            o.Add(LineKind.Title, title + OwnedNote(c, true));
            o.Add(LineKind.Mono, "1. " + cmd);
            o.Add(LineKind.Mono, "2. scan" + ScanNote(c));
            o.Add(LineKind.Mono, "3. inject <BSSID> <CH> <injections>");
            o.Add(LineKind.Dim, "Injections go out 10 a second until the cracker says the network is ready to crack. Too many in one burst takes the network offline for a while and you start again, so send a few at a time and wait between the bursts (each network below gives its numbers).");
            o.Add(LineKind.Mono, "4. crack <BSSID> <CH>" + CrackNote(c));
            o.Add(LineKind.Body, "The cracker prints PASSWORD FOUND. Then click the wifi icon, pick the network and type the password.");
            o.Gap();
        }

        static string OwnedNote(CrackerFacts c, bool optional)
        {
            if (c == null || !optional) return "  (you always have this cracker)";
            return c.Owned ? "  (you own this cracker)" : "  (you do not own this cracker yet: buy it in the Zero Day shop)";
        }

        static string ScanNote(CrackerFacts c)
        {
            return c != null ? "   (takes " + Range(c.ScanMin, c.ScanMax) + " s)" : "";
        }

        static string CrackNote(CrackerFacts c)
        {
            return c != null ? "   (takes " + Range(c.CrackMin, c.CrackMax) + " s)" : "";
        }

        sealed class Group
        {
            public string Name;
            public readonly List<WifiNetworkFacts> Defs = new List<WifiNetworkFacts>();
        }

        static void AddNetworks(PanelLines o, WifiWorld w, bool onlyVisible)
        {
            var groups = new List<Group>();
            var byName = new Dictionary<string, Group>();
            foreach (WifiNetworkFacts f in w.Networks)
            {
                Group g;
                if (!byName.TryGetValue(f.Name, out g))
                {
                    g = new Group { Name = f.Name };
                    byName.Add(f.Name, g);
                    groups.Add(g);
                }
                g.Defs.Add(f);
            }
            // in range first, then by kind (open, WEP, WPA, WPA2), then by name
            groups.Sort((a, b) =>
            {
                int va = w.VisibleNow.Contains(a.Name) ? 0 : 1, vb = w.VisibleNow.Contains(b.Name) ? 0 : 1;
                if (va != vb) return va.CompareTo(vb);
                int sa = a.Defs[0].Security, sb = b.Defs[0].Security;
                if (sa != sb) return sa.CompareTo(sb);
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            int inRange = 0;
            foreach (Group g in groups) if (w.VisibleNow.Contains(g.Name)) inRange++;
            o.Add(LineKind.Heading, onlyVisible ? "Networks in range now (" + inRange + ")" : "All networks (" + groups.Count + ", " + inRange + " in range now)");
            int shown = 0;
            foreach (Group g in groups)
            {
                bool visible = w.VisibleNow.Contains(g.Name);
                if (onlyVisible && !visible) continue;
                AddNetwork(o, w, g, visible);
                shown++;
            }
            if (shown == 0) o.Add(LineKind.Dim, "No network reaches your dongle right now. Move the dongle to another spot or wait for an overloaded network to come back.");
        }

        static void AddNetwork(PanelLines o, WifiWorld w, Group g, bool visible)
        {
            // the numbers come from the definition at the best spot (the same network can be listed at several spots)
            WifiNetworkFacts f = g.Defs[0];
            foreach (WifiNetworkFacts d in g.Defs) if (d.Strength > f.Strength) f = d;

            string title = g.Name + "  ·  " + WifiSecurity.Name(f.Security) + "  ·  " + (visible ? "in range now" : "out of range now");
            o.Add(LineKind.Title, title);
            o.Add(LineKind.Body, TraceLine(f, w.Leet));
            switch (f.Security)
            {
                case WifiSecurity.None:
                    o.Add(LineKind.Good, "No password: connect from the wifi menu.");
                    break;
                case WifiSecurity.Wep:
                    o.Add(LineKind.Body, "Channel " + f.Channel + ". Open port between " + f.PortStart + " and " + MaxNeeded(f.PortStart, f.PortEnd) + ": probe exactly that range ("
                        + Secs(ProbeSeconds(f.PortStart, f.PortEnd)) + " s at most)." + CrackTail(w.Wep));
                    break;
                default:
                    o.Add(LineKind.Body, InjectionLine(f) + CrackTail(f.Security == WifiSecurity.Wpa ? w.Wpa : w.Wpa2));
                    break;
            }
            if (f.Cracked && f.Security != WifiSecurity.None && !string.IsNullOrEmpty(f.Password)) o.Add(LineKind.Good, "Cracked: see the passwords above.");
            o.Add(LineKind.Dim, SpotLineOf(g.Defs, w.Boost));
            o.Gap();
        }

        static string CrackTail(CrackerFacts c)
        {
            return c != null ? " Crack: " + Range(c.CrackMin, c.CrackMax) + " s." : "";
        }

        /// <summary>"Trace 12:30 (1337: 8:45), police chance 45% per roll, on average after 27:50."</summary>
        public static string TraceLine(WifiNetworkFacts f, bool leet)
        {
            var sb = new StringBuilder("Police trace ");
            sb.Append(PcCountdown.Clock(f.TrackRate));
            if (leet) sb.Append(" (1337: first window ").Append(PcCountdown.Clock(FirstTraceSeconds(f.TrackRate, true))).Append(")");
            int pct = ChancePercent(f.TrackProbability);
            sb.Append(", then a roll: ").Append(pct).Append("% they come");
            float avg = AverageTraceSeconds(f.TrackRate, f.TrackProbability, leet);
            if (avg < 0) sb.Append(" (never)");
            else sb.Append("; a failed roll restarts the full time, on average they arrive after about ").Append(PcCountdown.Clock(avg));
            sb.Append(".");
            return sb.ToString();
        }

        /// <summary>The WPA/WPA2 numbers of a network: injections needed, the burst size, the wait between bursts.</summary>
        public static string InjectionLine(WifiNetworkFacts f)
        {
            int max = MaxNeeded(f.InjectionStart, f.InjectionEnd);
            int burst = SafeBurst(f.MaxInjection);
            string need = f.InjectionStart == max ? max.ToString(CultureInfo.InvariantCulture) : f.InjectionStart + "-" + max;
            var sb = new StringBuilder("Channel ").Append(f.Channel).Append(". Needs ").Append(need).Append(" injections in total (it differs per run). ");
            sb.Append("At most ").Append(burst).Append(" per burst, then wait ").Append(Secs(f.InjectionCoolOff)).Append(" s (");
            sb.Append(Bursts(max, f.MaxInjection)).Append(Bursts(max, f.MaxInjection) == 1 ? " burst" : " bursts").Append(" for the most it can need); ");
            sb.Append(f.MaxInjection).Append(" at once knocks it offline for ").Append(Secs(f.OfflineCoolOff)).Append(" s.");
            return sb.ToString();
        }

        /// <summary>"Reach it from: Main room (3 bars), Bathroom (1 bar)" with the dongle's boost counted.</summary>
        public static string SpotLineOf(List<WifiNetworkFacts> defs, int boost)
        {
            var spots = new List<KeyValuePair<string, int>>();
            foreach (WifiNetworkFacts d in defs)
            {
                int bars = Bars(d.Strength, boost);
                if (bars <= 0) continue;
                spots.Add(new KeyValuePair<string, int>(d.Spot.Length > 0 ? d.Spot : "an unnamed spot", bars));
            }
            if (spots.Count == 0) return "Out of reach from every dongle spot with your current dongle.";
            spots.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.Compare(a.Key, b.Key, StringComparison.Ordinal));
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> s in spots) parts.Add(s.Key + " (" + s.Value + (s.Value == 1 ? " bar" : " bars") + ")");
            return "Reach it from: " + string.Join(", ", parts.ToArray()) + ". The best signal is at the first one.";
        }

        /// <summary>
        /// Names the dongle spots after the room each one sits in; a room with several spots gets "#1", "#2" in the game's order.
        /// </summary>
        public static string[] SpotNames(IList<string> rooms)
        {
            var names = new string[rooms.Count];
            var total = new Dictionary<string, int>();
            for (int i = 0; i < rooms.Count; i++)
            {
                string r = string.IsNullOrEmpty(rooms[i]) ? "Unknown room" : rooms[i];
                int c;
                total[r] = total.TryGetValue(r, out c) ? c + 1 : 1;
            }
            var seen = new Dictionary<string, int>();
            for (int i = 0; i < rooms.Count; i++)
            {
                string r = string.IsNullOrEmpty(rooms[i]) ? "Unknown room" : rooms[i];
                int c;
                seen[r] = seen.TryGetValue(r, out c) ? c + 1 : 1;
                names[i] = total[r] > 1 ? r + " #" + seen[r] : r;
            }
            return names;
        }
    }
}
