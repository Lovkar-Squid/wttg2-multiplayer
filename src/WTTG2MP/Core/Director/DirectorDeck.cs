using System;
using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.Director
{
    /// <summary>One card of the deck: cost, cooldown, kind, triggers and texts (our data, like the cheat table).</summary>
    public sealed class CardDef
    {
        public DirectorCard Card;
        public string Name;
        public int Cost;
        /// <summary>Seconds after the card fired before it can be played again.</summary>
        public double Cooldown;
        public CardKind Kind;
        public bool OncePerRun;
        public DirectorTrigger[] Triggers;
        public string Help;
        /// <summary>A key for the console's icon (the game side maps it to a drawn icon).</summary>
        public string Icon;

        public bool Lethal { get { return Kind == CardKind.Lethal; } }
        /// <summary>A threat card: one at a time, needs the mutex idle and the hacker not being hacked.</summary>
        public bool Threat { get { return Kind == CardKind.Lethal || Card == DirectorCard.Blackout || Card == DirectorCard.Hack; } }
        public bool Allows(DirectorTrigger t) { return Array.IndexOf(Triggers, t) >= 0; }
    }

    /// <summary>The deck (plan M7 table). Card costs and cooldowns are data, not config, in v1.</summary>
    public static class DirectorDeck
    {
        public const int MaxMessage = 80;
        /// <summary>Lethal cards: the cue comes this long before they fire (owner answer 4a).</summary>
        public const double CueSeconds = 3.0;
        /// <summary>A trap's trigger must hold this long (location volumes flicker at their borders).</summary>
        public const double TriggerHold = 1.0;
        public const int MaxTraps = 2;
        /// <summary>The police trace card leaves the trace this many seconds.</summary>
        public const double TraceSeconds = 60.0;
        /// <summary>No hacker attack while the trace has less than this left (fairness rule 5).</summary>
        public const double HackTraceMargin = 90.0;

        static readonly DirectorTrigger[] Now = { DirectorTrigger.Now };

        public static readonly CardDef[] All =
        {
            Def(DirectorCard.Knock, "Knock", 1, 20, CardKind.Scare, false, Now, "knock", "Three loud bangs on the hacker's main door."),
            Def(DirectorCard.Message, "Message", 0, 30, CardKind.Scare, false, Now, "message", "A message on the hacker's screen (80 characters)."),
            Def(DirectorCard.FalseAlert, "False police alert", 1, 60, CardKind.Scare, false, Now, "scanner", "The police scanner's warning; the trace itself is unchanged. Needs the hacker's scanner."),
            Def(DirectorCard.Virus, "Virus", 2, 300, CardKind.Nuisance, false, new[] { DirectorTrigger.Now, DirectorTrigger.AtPc }, "virus", "A virus on the hacker's PC (VWIPE removes it)."),
            Def(DirectorCard.Blackout, "Blackout", 3, 120, CardKind.Nuisance, false, new[] { DirectorTrigger.Now, DirectorTrigger.AtPc, DirectorTrigger.Outside }, "blackout", "The power goes off; the hacker must flip the breaker."),
            Def(DirectorCard.Hack, "Hacker attack", 3, 180, CardKind.Nuisance, false, new[] { DirectorTrigger.Now, DirectorTrigger.AtPc }, "hack", "A hacker attack on the PC (the VPN still rolls). Needs the hacker online at the PC."),
            Def(DirectorCard.Trace, "Police trace", 4, 300, CardKind.Lethal, false, new[] { DirectorTrigger.Now, DirectorTrigger.Online }, "police", "The trace jumps to 60 s; at 0 the game rolls the network's chance. Going offline saves the hacker."),
            Def(DirectorCard.Breather, "Breather", 3, 240, CardKind.Lethal, false, new[] { DirectorTrigger.DeadDrop }, "breather", "He wins his roll at the hacker's next dead drop visit (bracing the door saves the hacker). His vague cue comes at that roll, not 3 s before: the roll is the moment he is sent."),
            Def(DirectorCard.Cult, "Cult (Noir)", 5, 180, CardKind.Lethal, false, new[] { DirectorTrigger.Now, DirectorTrigger.AtPc, DirectorTrigger.AwayFromPc, DirectorTrigger.Bathroom, DirectorTrigger.MainRoom }, "cult", "A cult figure in the hacker's room (the game picks the spot); also in a blackout."),
            Def(DirectorCard.Lucas, "Lucas", 6, 300, CardKind.Lethal, false, new[] { DirectorTrigger.Now, DirectorTrigger.AtPc, DirectorTrigger.Outside, DirectorTrigger.Bathroom }, "hitman", "Lucas comes for the hacker (hide, or wait him out outside)."),
            Def(DirectorCard.DollMaker, "Doll maker", 8, 0, CardKind.Lethal, true, Now, "dollmaker", "Once the hacker has visited the Doll Maker's site (the game then starts his quest and the night's threats), he comes to the door now instead of later, then his marker quest. Once per run."),
            Def(DirectorCard.Wake, "Wake the building", 4, 0, CardKind.Wake, true, Now, "wake", "Begins the night's threats now (as the first key would). Once per run."),
        };

        static CardDef Def(DirectorCard c, string name, int cost, double cooldown, CardKind kind, bool once, DirectorTrigger[] triggers, string icon, string help)
        {
            return new CardDef { Card = c, Name = name, Cost = cost, Cooldown = cooldown, Kind = kind, OncePerRun = once, Triggers = triggers, Icon = icon, Help = help };
        }

        static readonly Dictionary<DirectorCard, CardDef> ById = Index();

        static Dictionary<DirectorCard, CardDef> Index()
        {
            var d = new Dictionary<DirectorCard, CardDef>();
            foreach (CardDef c in All) d[c.Card] = c;
            return d;
        }

        public static CardDef Get(DirectorCard c)
        {
            CardDef d;
            return ById.TryGetValue(c, out d) ? d : null;
        }

        public static bool Known(DirectorCard c) { return ById.ContainsKey(c); }

        public static string TriggerText(DirectorTrigger t)
        {
            switch (t)
            {
                case DirectorTrigger.Now: return "now";
                case DirectorTrigger.AtPc: return "at the PC";
                case DirectorTrigger.AwayFromPc: return "away from the PC";
                case DirectorTrigger.Outside: return "outside the apartment";
                case DirectorTrigger.Bathroom: return "in the bathroom";
                case DirectorTrigger.MainRoom: return "in the main room";
                case DirectorTrigger.Online: return "online";
                case DirectorTrigger.DeadDrop: return "at the next dead drop visit";
                default: return "?";
            }
        }

        /// <summary>The aim row's short button text.</summary>
        public static string TriggerButton(DirectorTrigger t)
        {
            switch (t)
            {
                case DirectorTrigger.Now: return "Now";
                case DirectorTrigger.AtPc: return "At PC";
                case DirectorTrigger.AwayFromPc: return "Away";
                case DirectorTrigger.Outside: return "Outside";
                case DirectorTrigger.Bathroom: return "Bath";
                case DirectorTrigger.MainRoom: return "Main";
                case DirectorTrigger.Online: return "Online";
                case DirectorTrigger.DeadDrop: return "Dead drop";
                default: return "?";
            }
        }

        public static string Name(DirectorCard c)
        {
            CardDef d = Get(c);
            return d != null ? d.Name : c.ToString();
        }
    }

    /// <summary>The director's texts, built the same way on both sides (like CheatText).</summary>
    public static class DirectorText
    {
        /// <summary>"1:05" for seconds (rounded up, never negative).</summary>
        public static string Clock(double seconds)
        {
            int s = (int)Math.Ceiling(Math.Max(0, seconds) - 1e-6);
            return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>"14:05" run time (minutes:seconds, rounded down).</summary>
        public static string RunTime(double seconds)
        {
            int s = (int)Math.Floor(Math.Max(0, seconds));
            return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static string Points(int n) { return n == 1 ? "1 point" : n + " points"; }

        /// <summary>The deck's status line for a reason and its detail ("needs 5 points (3.4)", "cooling 1:10").</summary>
        public static string Status(DirectorReason r, string detail)
        {
            string d = string.IsNullOrEmpty(detail) ? null : detail;
            switch (r)
            {
                case DirectorReason.Ok: return "READY";
                case DirectorReason.NotLive: return "the hacker's game is not running";
                case DirectorReason.Paused: return "the hacker paused the game";
                case DirectorReason.NightOver: return "the night is over";
                case DirectorReason.UnknownCard: return "not a card";
                case DirectorReason.BadTrigger: return "this card cannot be aimed like that";
                case DirectorReason.BadText: return "the message is empty or too long";
                case DirectorReason.NoBudget: return "needs " + (d ?? "more points");
                case DirectorReason.Cooldown: return "cooling " + (d ?? "");
                case DirectorReason.UsedUp: return "once per run: used";
                case DirectorReason.AlreadyArmed: return "already armed";
                case DirectorReason.TrapsFull: return "two traps are armed";
                case DirectorReason.LethalTrapArmed: return "a deadly trap is armed already";
                case DirectorReason.OpeningGrace: return "opening grace " + (d ?? "") + " (only scares)";
                case DirectorReason.Respite: return "respite " + (d ?? "");
                case DirectorReason.ThreatsNotBegun: return "the night's threats have not begun";
                case DirectorReason.LucasNotArmed: return "the game has not armed Lucas yet";
                case DirectorReason.ThreatRunning: return "a threat is running";
                case DirectorReason.BeingHacked: return "the hacker is being hacked";
                case DirectorReason.Offline: return "the hacker is offline";
                case DirectorReason.NotAtPc: return "the hacker is not at the PC";
                case DirectorReason.NoScanner: return "the hacker has no police scanner";
                case DirectorReason.NoTrace: return "no trace above 1:00" + (d != null ? " (" + d + ")" : "");
                case DirectorReason.TraceShort: return "the trace is under 1:30";
                case DirectorReason.NoFirstDelivery: return "no delivery picked up yet";
                case DirectorReason.NoCultSpawn: return "the cult has no spawn where the hacker is" + (d != null ? " (" + d + ")" : "");
                case DirectorReason.PowerOff: return "the power is off";
                case DirectorReason.LockedOut: return "the breaker is locked out";
                case DirectorReason.DollMakerDone: return "the doll maker already came";
                case DirectorReason.DollMakerNotReleased: return "the hacker has not visited the Doll Maker's site yet";
                case DirectorReason.AlreadyAwake: return "the threats are already awake";
                case DirectorReason.HacksNotBegun: return "hacks have not begun";
                case DirectorReason.Failed: return "the game refused it" + (d != null ? " (" + d + ")" : "");
                case DirectorReason.NoAnswer: return "no answer from the host";
                case DirectorReason.Busy: return "waiting for the host";
                case DirectorReason.NoTrap: return "no such trap";
                case DirectorReason.AutoMode: return "auto mode is on: switch it off to play";
                case DirectorReason.KnockedOut: return "the rival is knocked out";
                default: return r.ToString();
            }
        }

        /// <summary>The deck row's one-line status (the long form goes to the answers and the log).</summary>
        public static string Short(DirectorReason r, string detail)
        {
            string d = string.IsNullOrEmpty(detail) ? "" : detail;
            switch (r)
            {
                case DirectorReason.Ok: return "READY";
                case DirectorReason.NotLive: return "not live";
                case DirectorReason.Paused: return "paused";
                case DirectorReason.NightOver: return "night over";
                case DirectorReason.NoBudget: return "needs " + d.Replace(" points", "").Replace(" point", "");
                case DirectorReason.Cooldown: return "cooling " + d;
                case DirectorReason.UsedUp: return "used";
                case DirectorReason.AlreadyArmed: return "armed";
                case DirectorReason.TrapsFull: return "traps full";
                case DirectorReason.LethalTrapArmed: return "deadly trap set";
                case DirectorReason.OpeningGrace: return "grace " + d;
                case DirectorReason.Respite: return "respite " + d;
                case DirectorReason.ThreatsNotBegun: return "threats not begun";
                case DirectorReason.LucasNotArmed: return "not armed yet";
                case DirectorReason.ThreatRunning: return "threat running";
                case DirectorReason.BeingHacked: return "being hacked";
                case DirectorReason.Offline: return "offline";
                case DirectorReason.NotAtPc: return "not at the PC";
                case DirectorReason.NoScanner: return "no scanner";
                case DirectorReason.NoTrace: return "no trace > 1:00";
                case DirectorReason.TraceShort: return "trace < 1:30";
                case DirectorReason.NoFirstDelivery: return "no delivery yet";
                case DirectorReason.NoCultSpawn: return "no spawn here";
                case DirectorReason.PowerOff: return "power off";
                case DirectorReason.LockedOut: return "locked out";
                case DirectorReason.DollMakerDone: return "he came";
                case DirectorReason.DollMakerNotReleased: return "site not visited";
                case DirectorReason.AlreadyAwake: return "awake";
                case DirectorReason.HacksNotBegun: return "hacks not begun";
                case DirectorReason.Failed: return "refused";
                case DirectorReason.NoAnswer: return "no answer";
                case DirectorReason.Busy: return "waiting";
                case DirectorReason.KnockedOut: return "knocked out";
                case DirectorReason.AutoMode: return "auto mode";
                default: return r.ToString();
            }
        }

        /// <summary>A trap or now: "Lucas (outside the apartment)" / "Lucas (now)".</summary>
        public static string What(DirectorCard c, DirectorTrigger t)
        {
            return DirectorDeck.Name(c) + " (" + DirectorDeck.TriggerText(t) + ")";
        }
    }
}
