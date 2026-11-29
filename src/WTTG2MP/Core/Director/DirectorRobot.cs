using System;
using System.Collections.Generic;

namespace WTTG2MP.Core.Director
{
    /// <summary>
    /// The robot director (owner answer 25 Oct 2026, "Auto mode"): plays the deck for a director who has stepped away, by the very
    /// rules a human director has. It never judges legality itself: every candidate goes through <see cref="DirectorRun.Validate"/>
    /// and the play through <see cref="DirectorRun.Play"/> (budget, costs, cooldowns, the opening grace, both respites, one threat
    /// at a time, Lucas only once the game armed him, the cue), so a rule added to the run holds for the robot at once. It adds only
    /// taste: a human-like random wait, a reserve of points, a build-up through the night (scares and knocks early, deadly cards
    /// later) and variety (never the same card twice in a row unless nothing else can be played). Deterministic for a seed (its own
    /// generator, the same on every runtime), no Unity, no clock of its own: <c>now</c> is the run clock the host feeds.
    /// </summary>
    public sealed class DirectorRobot
    {
        /// <summary>The run time over which the night builds up from scares to deadly cards.</summary>
        public const double BuildUpSeconds = 1800.0;
        /// <summary>Waits (seconds, before <see cref="Pace"/>): the first move after the switch, between plays, after a pass.</summary>
        public const double FirstMin = 4, FirstMax = 9, GapMin = 9, GapMax = 28, PassMin = 3, PassMax = 7;

        static readonly string[] Messages =
        {
            "I can see you.",
            "Nice place you have.",
            "Did you lock the door?",
            "Something is outside.",
            "Don't turn around.",
            "You are not alone tonight.",
            "Keep typing. I like the sound.",
            "Is that your real name?",
        };

        /// <summary>A saving plan lasts at most this long (a deadly card it cannot play for a while is given up).</summary>
        const double SaveSeconds = 300.0;

        uint rng;
        double nextAt;
        DirectorCard saveFor;
        double saveUntil;
        readonly List<DirectorCard> recent = new List<DirectorCard>();

        public DirectorRobot(int seed)
        {
            rng = (uint)seed * 2654435761u + 0x9E3779B9u;
            if (rng == 0) rng = 0x1234567u;
            for (int i = 0; i < 4; i++) Next();
        }

        /// <summary>Auto mode is on.</summary>
        public bool On { get; private set; }
        /// <summary>The cards the robot played (also refused ones are not counted: it only plays what the rules accept).</summary>
        public int Plays { get; private set; }
        public DirectorCard Last { get { return recent.Count > 0 ? recent[recent.Count - 1] : DirectorCard.None; } }
        /// <summary>The deadly card the robot is saving points for (None: it is spending).</summary>
        public DirectorCard SavingFor { get { return saveFor; } }
        /// <summary>Waits are multiplied by this (smoke tests run the robot fast; 1 = human-like).</summary>
        public double Pace = 1.0;
        /// <summary>Smoke/test: the robot plays only these cards (null = the whole deck).</summary>
        public DirectorCard[] Only;
        /// <summary>When the robot thinks next (run clock).</summary>
        public double NextAt { get { return nextAt; } }

        /// <summary>Switches auto mode; on: the first move comes after a human-like wait, off: it stops at once, nothing queued.</summary>
        public void SetOn(bool on, double now)
        {
            if (on == On) return;
            On = on;
            if (on) nextAt = now + Wait(FirstMin, FirstMax);
            saveFor = DirectorCard.None;
        }

        uint Next()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return rng;
        }

        /// <summary>A number in [0,1).</summary>
        double Roll() { return (Next() & 0xFFFFFF) / 16777216.0; }

        double Wait(double lo, double hi) { return (lo + (hi - lo) * Roll()) * Pace; }

        /// <summary>
        /// One frame: when its time came the robot looks at the deck and plays one card through <paramref name="run"/>. Returns true
        /// when it played. It plays only while a director is connected and the run has not ended.
        /// </summary>
        public bool Step(DirectorRun run, DirectorWorld w, double now, List<DirectorEvent> events)
        {
            if (!On || run == null || run.Ended || !w.DirectorHere) return false;
            if (now < nextAt) return false;
            DirectorCard card;
            DirectorTrigger trigger;
            string text;
            if (!Choose(run, w, now, out card, out trigger, out text))
            {
                nextAt = now + Wait(PassMin, PassMax); // nothing worth playing: look again soon
                return false;
            }
            byte trap;
            DirectorVerdict v = run.Play(card, trigger, text, w, now, events, out trap, true);
            if (!v.Accepted)
            {
                nextAt = now + Wait(PassMin, PassMax);
                return false;
            }
            Plays++;
            if (card == saveFor || DirectorDeck.Get(card).Lethal) saveFor = DirectorCard.None; // the plan is done
            recent.Add(card);
            while (recent.Count > 4) recent.RemoveAt(0);
            // a rich robot plays faster, a poor one slower, like a person watching the budget
            double fullness = run.Settings.MaxPoints > 0 ? run.Points / run.Settings.MaxPoints : 0;
            nextAt = now + Wait(GapMin, GapMax) * (1.0 - 0.4 * fullness);
            return true;
        }

        /// <summary>How far into the night the run is (0..1).</summary>
        public static double Progress(double runTime)
        {
            return Math.Max(0, Math.Min(1, runTime / BuildUpSeconds));
        }

        /// <summary>Points kept back: two early, one later, one more now and then (waived when the budget is full).</summary>
        int Reserve(double progress)
        {
            return (progress < 0.35 ? 2 : 1) + (Roll() < 0.3 ? 1 : 0);
        }

        /// <summary>How much the robot wants a card now (0 = not yet): the build-up of the night.</summary>
        public static double Appetite(CardDef d, double p)
        {
            switch (d.Card)
            {
                case DirectorCard.Knock: return 1.0 - 0.5 * p;
                case DirectorCard.Message: return 0.6 - 0.3 * p;
                case DirectorCard.FalseAlert: return 0.7 - 0.2 * p;
                case DirectorCard.Virus: return p < 0.08 ? 0 : 0.5 + 0.5 * p;
                case DirectorCard.Blackout: return p < 0.1 ? 0 : 0.5 + 0.6 * p;
                case DirectorCard.Hack: return p < 0.12 ? 0 : 0.5 + 0.6 * p;
                case DirectorCard.Wake: return p < 0.1 ? 0 : 0.5;
                case DirectorCard.Trace: return p < 0.2 ? 0 : 0.3 + 1.0 * p;
                case DirectorCard.Breather: return p < 0.3 ? 0 : 0.3 + 0.9 * p;
                case DirectorCard.Cult: return p < 0.25 ? 0 : 0.3 + 1.2 * p;
                case DirectorCard.Lucas: return p < 0.4 ? 0 : 0.4 + 1.4 * p;
                case DirectorCard.DollMaker: return p < 0.6 ? 0 : 0.3 + 1.0 * p;
                default: return 0;
            }
        }

        /// <summary>
        /// A person does not spend every point on knocks: late in the night the robot sometimes saves for a deadly card, plays
        /// only what the budget can spare above its price, and gives the plan up when the card stays out of reach.
        /// </summary>
        CardDef SavingTarget(DirectorRun run, DirectorWorld w, double now, double p)
        {
            if (saveFor != DirectorCard.None)
            {
                if (now > saveUntil || !WorthSaving(run, saveFor, w, now)) saveFor = DirectorCard.None;
                else return DirectorDeck.Get(saveFor);
            }
            if (p < 0.2 || Roll() >= 0.25 + 0.5 * p) return null;
            var picks = new List<CardDef>();
            var weights = new List<double>();
            double total = 0;
            foreach (CardDef d in DirectorDeck.All)
            {
                if (!d.Lethal || (Only != null && Array.IndexOf(Only, d.Card) < 0)) continue;
                double a = Appetite(d, p);
                if (a <= 0 || d.Cost > run.Settings.MaxPoints || !WorthSaving(run, d.Card, w, now)) continue;
                if (d.Card == DirectorCard.Breather && run.HasTrap(d.Card)) continue;
                picks.Add(d);
                weights.Add(a);
                total += a;
            }
            if (picks.Count == 0) return null;
            double r = Roll() * total;
            int k = 0;
            for (; k < weights.Count - 1; k++)
            {
                if (r < weights[k]) break;
                r -= weights[k];
            }
            saveFor = picks[k].Card;
            saveUntil = now + SaveSeconds;
            return picks[k];
        }

        /// <summary>The card is short only of points, a cooldown or a respite (not of something that may never come, like Lucas being armed).</summary>
        static bool WorthSaving(DirectorRun run, DirectorCard card, DirectorWorld w, double now)
        {
            switch (run.Status(card, w, now).Reason)
            {
                case DirectorReason.Ok:
                case DirectorReason.NoBudget:
                case DirectorReason.Cooldown:
                case DirectorReason.Respite:
                case DirectorReason.OpeningGrace:
                case DirectorReason.ThreatRunning:
                case DirectorReason.BeingHacked:
                    return true;
                default:
                    return false;
            }
        }

        bool Choose(DirectorRun run, DirectorWorld w, double now, out DirectorCard pick, out DirectorTrigger trigger, out string text)
        {
            pick = DirectorCard.None;
            trigger = DirectorTrigger.Now;
            text = null;
            double p = Progress(run.RunTime);
            bool full = run.Whole >= run.Settings.MaxPoints;
            int keep = full ? 0 : Reserve(p);

            CardDef target = SavingTarget(run, w, now, p);
            var cards = new List<DirectorCard>();
            var triggers = new List<DirectorTrigger>();
            var texts = new List<string>();
            var weights = new List<double>();
            foreach (CardDef d in DirectorDeck.All)
            {
                if (Only != null && Array.IndexOf(Only, d.Card) < 0) continue;
                double appetite = Appetite(d, p);
                if (appetite <= 0) continue;
                if (d.Cost > 0 && run.Whole < d.Cost + keep) continue;
                // saving up for a deadly card: only the surplus above its price is spent (free cards always)
                if (target != null && d.Card != target.Card && d.Cost > 0 && run.Whole - d.Cost < target.Cost) continue;
                // the card as the human would send it: now, or its one trap (the breather's dead drop)
                DirectorTrigger t = d.Triggers[0];
                string msg = d.Card == DirectorCard.Message ? Messages[(int)(Roll() * Messages.Length) % Messages.Length] : null;
                if (!run.Validate(d.Card, t, msg, w, now).Accepted) continue;
                // his trap may be armed in a respite by a human, but the robot waits for the deck's own "READY" (his roll's gates pass)
                if (d.Card == DirectorCard.Breather && (run.HasTrap(DirectorCard.Breather) || run.Status(d.Card, w, now).Reason != DirectorReason.Ok)) continue;
                double weight = appetite;
                // varied picks: what it played lately is less likely (Contains: the game's old Mono throws on LastIndexOf of an empty list)
                if (recent.Contains(d.Card)) weight *= 0.35;
                cards.Add(d.Card);
                triggers.Add(t);
                texts.Add(msg);
                weights.Add(weight);
            }
            if (cards.Count == 0) return false;
            // saving for a deadly card it does not repeat the one cheap card it could still afford: it waits instead
            if (target != null && cards.Count == 1 && cards[0] == Last) return false;
            // never the same card twice in a row, unless it is the only one it can play
            if (cards.Count > 1 && Last != DirectorCard.None)
            {
                int i = cards.IndexOf(Last);
                if (i >= 0)
                {
                    cards.RemoveAt(i);
                    triggers.RemoveAt(i);
                    texts.RemoveAt(i);
                    weights.RemoveAt(i);
                }
            }
            double total = 0;
            foreach (double x in weights) total += x;
            double r = Roll() * total;
            int k = 0;
            for (; k < weights.Count - 1; k++)
            {
                if (r < weights[k]) break;
                r -= weights[k];
            }
            pick = cards[k];
            trigger = triggers[k];
            text = texts[k];
            return true;
        }
    }
}
