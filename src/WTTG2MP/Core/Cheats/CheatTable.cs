using System;
using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.Cheats
{
    /// <summary>Every cheat (wire values: a request carries one of these and an amount).</summary>
    public enum CheatId : byte
    {
        None = 0,
        AddCoins = 1,
        RemoveCoins = 2,
        Hitman = 10,
        Cult = 11,
        PoliceTrace = 12,
        PoliceWarning = 13,
        Blackout = 14,
        BreakerOn = 15,
        DollMaker = 16,
        Breather = 17,
        HackAttack = 18,
        Virus = 19,
        SkipTime = 30,
        FreeItem = 40,
        RevealKey = 50,
        NoThreats = 60,
        SpawnAnomaly = 70,
        ClearAnomalies = 71,
    }

    public enum CheatGroup : byte
    {
        Coins,
        Threats,
        Time,
        Items,
        Web,
        Switches,
        Anomalies,
    }

    /// <summary>World conditions a cheat needs on the host (checked by <see cref="CheatValidator"/>).</summary>
    [Flags]
    public enum CheatGate
    {
        None = 0,
        /// <summary>No threat holds the enemy mutex (a second threat would fight the first one for it).</summary>
        MutexIdle = 1,
        /// <summary>The power is on.</summary>
        PowerOn = 2,
        /// <summary>The power is off.</summary>
        PowerOff = 4,
        /// <summary>The hacker is not being hacked already.</summary>
        NotHacked = 8,
        /// <summary>The host runs "Operator + anomalies".</summary>
        Anomalies = 16,
        /// <summary>The night's threats have begun (the game's own schedulers ignore the threat before that).</summary>
        ThreatsActive = 32,
        /// <summary>The power is not locked out by an enemy.</summary>
        NotLockedOut = 64,
    }

    /// <summary>One cheat: its button text, help, gates, cooldown and amount range.</summary>
    public sealed class CheatDef
    {
        public CheatId Id;
        public CheatGroup Group;
        public string Label;
        public string Help;
        public CheatGate Gates;
        /// <summary>Seconds before the same cheat can be used again (shared by both players: the host keeps it).</summary>
        public double Cooldown;
        /// <summary>The amount must lie in [MinAmount, MaxAmount] (both 0: no amount).</summary>
        public int MinAmount, MaxAmount;
    }

    /// <summary>A shadow-market product a cheat can deliver for free (the game's own product enum value and name).</summary>
    public struct CheatItem
    {
        public int Product;
        public string Name;

        public CheatItem(int product, string name)
        {
            Product = product;
            Name = name;
        }
    }

    /// <summary>
    /// The cheat table (decisions "Cheats"): our own data, like the camera table. Which cheats exist, what each needs from
    /// the host's world and how long its cooldown is. The game side carries them out through the game's own managers.
    /// </summary>
    public static class CheatTable
    {
        public const int MaxCoins = 100000;
        public const int MaxSkipMinutes = 120;
        /// <summary>The police trace cheat leaves this much of the trace (the scanner warns at 30 s).</summary>
        public const int TraceSecondsLeft = 60;

        /// <summary>
        /// Hardware the free-delivery cheat may ship (the game's <c>HARDWARE_PRODUCTS</c> values; the game side checks each
        /// against the shop's own product list before it ships it).
        /// </summary>
        public static readonly CheatItem[] Items =
        {
            new CheatItem(2, "Motion sensor"),
            new CheatItem(4, "Police scanner"),
            new CheatItem(3, "Remote VPN"),
            new CheatItem(0, "Wifi dongle level 2"),
            new CheatItem(1, "Wifi dongle level 3"),
        };

        static readonly List<CheatDef> all = Build();
        static readonly Dictionary<CheatId, CheatDef> byId = Index(all);

        public static IList<CheatDef> All { get { return all; } }

        public static CheatDef Get(CheatId id)
        {
            CheatDef d;
            return byId.TryGetValue(id, out d) ? d : null;
        }

        public static bool Known(CheatId id) { return byId.ContainsKey(id); }

        public static bool IsItem(int product)
        {
            foreach (CheatItem i in Items) if (i.Product == product) return true;
            return false;
        }

        public static string ItemName(int product)
        {
            foreach (CheatItem i in Items) if (i.Product == product) return i.Name;
            return "product " + product.ToString(CultureInfo.InvariantCulture);
        }

        static List<CheatDef> Build()
        {
            var l = new List<CheatDef>();
            Add(l, CheatId.AddCoins, CheatGroup.Coins, "Add coins", "DOS coins for the hacker, through the game's own wallet", CheatGate.None, 0.5, 1, MaxCoins);
            Add(l, CheatId.RemoveCoins, CheatGroup.Coins, "Remove coins", "Takes DOS coins from the hacker (never below 0)", CheatGate.None, 0.5, 1, MaxCoins);

            const CheatGate threat = CheatGate.MutexIdle | CheatGate.NotLockedOut;
            Add(l, CheatId.Hitman, CheatGroup.Threats, "Hitman (Lucas)", "Lucas comes now, the way his own fire window sends him (hide, lock the door, as usual)", threat | CheatGate.PowerOn | CheatGate.NotHacked, 20, 0, 0);
            Add(l, CheatId.Cult, CheatGroup.Threats, "Cult (Noir)", "A cult figure for the hacker's room, picked by the game (needs the power on and a room the cult can spawn in)", threat | CheatGate.PowerOn, 20, 0, 0);
            Add(l, CheatId.PoliceTrace, CheatGroup.Threats, "Police trace: 60 s left", "The police trace on the hacker's wifi jumps to 60 s; at 0 the game rolls the network's chance as usual (a hit ends the run; going offline saves the hacker). Needs the hacker online and the night's threats begun", CheatGate.ThreatsActive, 20, 0, 0);
            Add(l, CheatId.PoliceWarning, CheatGroup.Threats, "Police scanner warning", "The police scanner's warning (only the scanner reacts; the trace is unchanged). Needs the scanner", CheatGate.None, 10, 0, 0);
            Add(l, CheatId.Blackout, CheatGroup.Threats, "Blackout", "Cuts the power like the game's random blackout (after the night's threats began: the breaker then arms the random blackouts)", threat | CheatGate.PowerOn | CheatGate.NotHacked | CheatGate.ThreatsActive, 10, 0, 0);
            Add(l, CheatId.BreakerOn, CheatGroup.Threats, "Breaker on", "Flips the breaker back on, with its sounds", CheatGate.PowerOff, 3, 0, 0);
            Add(l, CheatId.DollMaker, CheatGroup.Threats, "Doll maker", "Releases the doll maker (this also begins the night's threats) and sends him now; then his marker quest runs as in the game. Only before his quest has begun", threat | CheatGate.PowerOn, 60, 0, 0);
            Add(l, CheatId.Breather, CheatGroup.Threats, "Breather", "The breather wins his roll on the hacker's next visit to the dead drop (needs the night's threats and the first delivery picked up)", CheatGate.ThreatsActive, 20, 0, 0);
            Add(l, CheatId.HackAttack, CheatGroup.Threats, "Hacker attack", "A hacker attack on the PC now (the VPN still rolls; needs the night's threats and the hacker online)", CheatGate.MutexIdle | CheatGate.NotHacked, 20, 0, 0);
            Add(l, CheatId.Virus, CheatGroup.Threats, "Virus", "Puts a virus on the hacker's PC (VWIPE removes it, as in the game)", CheatGate.None, 10, 0, 0);

            Add(l, CheatId.SkipTime, CheatGroup.Time, "Skip time", "Moves the game clock forward (never past 3:59 AM: 4 AM ends the night). Timed sites follow the new time", CheatGate.None, 2, 1, MaxSkipMinutes);
            Add(l, CheatId.FreeItem, CheatGroup.Items, "Free delivery", "The drone delivers a shadow-market item for free, as after a purchase (one at a time per item; the shop's stock and requirements still count)", CheatGate.None, 1, 0, 255);
            Add(l, CheatId.RevealKey, CheatGroup.Web, "Reveal the next key", "Puts the next key file the hacker does not have yet on the PC's desktop, as a key site's click-to-file does (it counts as a found key)", CheatGate.None, 2, 0, 0);
            Add(l, CheatId.NoThreats, CheatGroup.Switches, "No threats", "Pauses the host's threat timers (hitman, cult, police trace, blackouts, hacks, doll maker and his marker, breather, the anomaly limit); a threat already running goes on, and cheats still send threats", CheatGate.None, 1, 0, 1);
            Add(l, CheatId.SpawnAnomaly, CheatGroup.Anomalies, "Spawn an anomaly", "An anomaly now, picked by the scheduler", CheatGate.Anomalies, 2, 0, 0);
            Add(l, CheatId.ClearAnomalies, CheatGroup.Anomalies, "Clear all anomalies", "Removes every anomaly (not counted as found or missed) and resets the danger", CheatGate.Anomalies, 2, 0, 0);
            return l;
        }

        static void Add(List<CheatDef> l, CheatId id, CheatGroup g, string label, string help, CheatGate gates, double cooldown, int min, int max)
        {
            l.Add(new CheatDef { Id = id, Group = g, Label = label, Help = help, Gates = gates, Cooldown = cooldown, MinAmount = min, MaxAmount = max });
        }

        static Dictionary<CheatId, CheatDef> Index(List<CheatDef> l)
        {
            var d = new Dictionary<CheatId, CheatDef>();
            foreach (CheatDef c in l) d[c.Id] = c;
            return d;
        }
    }

    /// <summary>Who used a cheat (for the log line).</summary>
    public enum CheatUser : byte
    {
        Player = 0,
        Hacker = 1,
        Operator = 2,
        Guest = 3,
    }

    /// <summary>The log lines both players see ("Cheat: +500 DOS coins by the Operator").</summary>
    public static class CheatText
    {
        public static string Who(CheatUser u)
        {
            switch (u)
            {
                case CheatUser.Hacker: return "the hacker";
                case CheatUser.Operator: return "the Operator";
                case CheatUser.Guest: return "the guest";
                default: return "the player";
            }
        }

        /// <summary>What the cheat did, without the "Cheat:" prefix and the user.</summary>
        public static string What(CheatId id, int amount)
        {
            switch (id)
            {
                case CheatId.AddCoins: return "+" + Num(amount) + " DOS coins";
                case CheatId.RemoveCoins: return "-" + Num(amount) + " DOS coins";
                case CheatId.Hitman: return "the hitman (Lucas) is coming";
                case CheatId.Cult: return "a cult figure (Noir) is coming";
                case CheatId.PoliceTrace: return "the police trace is at " + CheatTable.TraceSecondsLeft.ToString(CultureInfo.InvariantCulture) + " s";
                case CheatId.PoliceWarning: return "a police scanner warning";
                case CheatId.Blackout: return "a blackout";
                case CheatId.BreakerOn: return "the breaker is back on";
                case CheatId.DollMaker: return "the doll maker is coming";
                case CheatId.Breather: return "the breather waits for the next dead drop visit";
                case CheatId.HackAttack: return "a hacker attack";
                case CheatId.Virus: return "a virus on the PC";
                case CheatId.SkipTime: return "the clock skipped " + Minutes(amount);
                case CheatId.FreeItem: return "a free " + CheatTable.ItemName(amount);
                case CheatId.RevealKey: return "a key file on the PC";
                case CheatId.NoThreats: return amount != 0 ? "no threats ON (the threat schedulers are paused)" : "no threats OFF";
                case CheatId.SpawnAnomaly: return "an anomaly was spawned";
                case CheatId.ClearAnomalies: return "all anomalies were cleared";
                default: return "unknown cheat";
            }
        }

        /// <summary>"Cheat: +500 DOS coins by the Operator" (plus the result's detail in brackets, when there is one).</summary>
        public static string Line(CheatId id, int amount, CheatUser by, string detail)
        {
            return "Cheat: " + What(id, amount) + " by " + Who(by) + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")");
        }

        public static string Minutes(int m)
        {
            if (m == 60) return "1 h";
            if (m > 60 && m % 60 == 0) return (m / 60).ToString(CultureInfo.InvariantCulture) + " h";
            return m.ToString(CultureInfo.InvariantCulture) + " min";
        }

        static string Num(int n) { return n.ToString("#,0", CultureInfo.InvariantCulture); }
    }
}
