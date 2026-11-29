using System.Globalization;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Core.Versus
{
    /// <summary>
    /// Mode D's attack lines (plan M8 + M9 "What each player sees of the rival"): one engine event of either world in words with the
    /// attacker's and the victim's names ("Rival sent Lucas (trap: outside the apartment)"), for the attack window's log, the mod
    /// log and the end card's timeline. Prices are DOS coins. No Unity.
    /// </summary>
    public static class VersusAttackLines
    {
        /// <summary>The line of <paramref name="e"/>; <paramref name="attacker"/> and <paramref name="victim"/> are names or "you".</summary>
        public static string Line(DirectorEvent e, string attacker, string victim)
        {
            string what = e.Card != DirectorCard.None ? Name(e.Card) : "";
            string aim = e.Trigger != DirectorTrigger.Now ? " (trap: " + DirectorDeck.TriggerText(e.Trigger) + ")" : "";
            string d = string.IsNullOrEmpty(e.Detail) ? "" : e.Detail;
            string whose = Possessive(attacker);
            switch (e.Phase)
            {
                case DirectorPhase.Sent: return attacker + " paid " + Coins(e.Points) + " for " + what;
                case DirectorPhase.Armed: return attacker + " armed " + what + aim + ", " + Coins(e.Points);
                case DirectorPhase.Fired:
                    if (e.Card == DirectorCard.Trace) return attacker + " tipped off the police" + aim + ": the trace's roll is more likely to bring them";
                    return attacker + " sent " + what + aim;
                case DirectorPhase.Refused: return whose + " " + what + aim + " was refused: " + d + (e.Points > 0 ? ", " + Coins(e.Points) + " back" : "");
                case DirectorPhase.Expired: return whose + " " + what + " trap" + aim + " expired, " + Coins(e.Points) + " back";
                case DirectorPhase.Cancelled: return whose + " " + what + " trap" + aim + " was cancelled, " + Coins(e.Points) + " back";
                case DirectorPhase.Survived: return victim + " survived " + whose + " " + what + (d.Length > 0 ? " (" + d + ")" : "");
                case DirectorPhase.Died: return whose + " " + what + " killed " + victim + (d.Length > 0 ? " (" + d + ")" : "");
                case DirectorPhase.Cue: return victim + " got a sign (" + d + ")";
                case DirectorPhase.RunEnded: return "attacks on " + victim + " are over";
                default: return what + " " + e.Phase;
            }
        }

        /// <summary>The line with the game clock and the race time ("22:41 race 14:05 Rival sent Lucas").</summary>
        public static string Full(DirectorEvent e, string attacker, string victim)
        {
            return (string.IsNullOrEmpty(e.Clock) ? "" : e.Clock + " ") + "race " + DirectorText.RunTime(e.RunTime) + " " + Line(e, attacker, victim);
        }

        /// <summary>Whether the victim may see the event in their own window: only what already happened to them (never an armed trap or a cue).</summary>
        public static bool VictimSees(DirectorPhase p)
        {
            return p == DirectorPhase.Fired || p == DirectorPhase.Survived || p == DirectorPhase.Died;
        }

        /// <summary>Mode D's police card is a tip-off (owner answer of 10 Nov 2026), not mode B's cut to 60 s.</summary>
        public const string TipOffName = "Police tip-off";
        public const string TipOffHelp = "Tips off the police about the rival's trace: the trace time stays as the game has it, but the roll at its end is"
            + " more likely to bring the police (the host's tip-off share). Going offline in time still saves the rival. Needs a trace the game runs.";

        /// <summary>A card's name in mode D (the police card is the tip-off).</summary>
        public static string Name(DirectorCard c) { return c == DirectorCard.Trace ? TipOffName : DirectorDeck.Name(c); }

        /// <summary>A card's help text in mode D.</summary>
        public static string Help(CardDef d) { return d == null ? "" : d.Card == DirectorCard.Trace ? TipOffHelp : d.Help; }

        public static string Coins(int n)
        {
            return n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " coin" : " coins");
        }

        static string Possessive(string name)
        {
            if (name == "you") return "your";
            return name + (name.EndsWith("s") ? "'" : "'s");
        }
    }
}
