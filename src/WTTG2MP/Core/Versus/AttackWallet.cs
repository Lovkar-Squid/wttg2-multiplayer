using System;
using System.Collections.Generic;
using System.Globalization;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Versus
{
    /// <summary>
    /// The attacker's side of the coin prices (owner answer Q3 b, 10 Nov 2026): SEND holds a card's price and the game side takes
    /// it from the game's counter at once (0.15.2, review M8 L-2: before, the price was taken only at the answer, so gear bought
    /// meanwhile made a play cheaper or free); the rival's answer settles it (sent or armed: kept; refused: given back), and the
    /// rival engine's refund events give coins back. The game side applies the returned amounts with the game's CurrencyManager. No Unity.
    /// Refunds come only from the events (every refund has one: refused after paying, expired trap, cancelled trap), never from
    /// the answer to a cancel, so nothing is given back twice.
    /// </summary>
    public sealed class AttackWallet
    {
        readonly VersusPrices prices;
        readonly Dictionary<ushort, int> reserved = new Dictionary<ushort, int>();

        public AttackWallet(VersusPrices prices)
        {
            this.prices = (prices ?? new VersusPrices()).Clone();
        }

        /// <summary>Coins held for plays that wait for the rival's answer (already taken from the game's counter).</summary>
        public int Reserved
        {
            get
            {
                int n = 0;
                foreach (int v in reserved.Values) n += v;
                return n;
            }
        }

        public int Spent { get; private set; }
        public int Refunded { get; private set; }
        /// <summary>A settle where the rival's engine charged more than was held and the counter could not cover it: the shortfall, never taken.</summary>
        public float Shortfall { get; private set; }

        public int PriceOf(DirectorCard c) { return prices.Of(c); }

        /// <summary>The coins free for a new play: the game's coins (the held prices have left the counter already).</summary>
        public float Free(float coins) { return Math.Max(0f, float.IsNaN(coins) ? 0f : coins); }

        /// <summary>A coin amount as the window shows it: rounded down to a tenth, so "60 free" is never shown for 59.96.</summary>
        public static string Show(float coins)
        {
            double tenth = Math.Floor(Math.Max(0f, coins) * 10.0 + 1e-3) / 10.0;
            return tenth.ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>Whether the card can be paid now; the reason (the window's status line) when not.</summary>
        public bool CanPay(DirectorCard c, float coins, out string why)
        {
            int p = prices.Of(c);
            if (p < 0)
            {
                why = "not in the deck";
                return false;
            }
            float free = Free(coins);
            if (free + 1e-4f < p)
            {
                why = "needs " + p + " coins (" + Show(free) + " free)";
                return false;
            }
            why = null;
            return true;
        }

        /// <summary>
        /// SEND: holds the price for request <paramref name="id"/> (<see cref="HeldFor"/>; the game side takes it from the counter
        /// now). False (and nothing held) when it cannot be paid.
        /// </summary>
        public bool Reserve(ushort id, DirectorCard c, float coins, out string why)
        {
            if (reserved.ContainsKey(id))
            {
                why = "already waiting";
                return false;
            }
            if (!CanPay(c, coins, out why)) return false;
            reserved[id] = prices.Of(c);
            return true;
        }

        /// <summary>The coins held for request <paramref name="id"/> (0 when none).</summary>
        public int HeldFor(ushort id)
        {
            int held;
            return reserved.TryGetValue(id, out held) ? held : 0;
        }

        /// <summary>
        /// The rival's answer: returns the change to the game's counter now. Sent or armed: the held price is kept, and what the
        /// rival's engine charged differently is settled (charged less: a positive amount to give back; charged more: a negative
        /// amount to take, at most the <paramref name="coins"/> there are). Refused or cancelled: the held price, given back. The
        /// reservation is released either way; an unknown id (answered twice, or after <see cref="Expire"/>/<see cref="DropAll"/>) changes nothing.
        /// </summary>
        public float Settle(ushort id, PlayOutcome outcome, int paid, float coins)
        {
            int held;
            if (!reserved.TryGetValue(id, out held)) return 0f;
            reserved.Remove(id);
            if (outcome != PlayOutcome.Sent && outcome != PlayOutcome.Armed) return held;
            int charge = Math.Max(0, paid);
            if (charge <= held)
            {
                Spent += charge;
                return held - charge;
            }
            float have = float.IsNaN(coins) ? 0f : Math.Max(0f, coins);
            float more = charge - held;
            if (more > have)
            {
                Shortfall += more - have;
                more = have;
            }
            Spent += held + (int)Math.Round(more);
            return -more;
        }

        /// <summary>The coins one of the rival engine's events gives back (0 for every other event).</summary>
        public int RefundOf(DirectorEvent e)
        {
            if (e.Points <= 0) return 0;
            if (e.Phase != DirectorPhase.Refused && e.Phase != DirectorPhase.Expired && e.Phase != DirectorPhase.Cancelled) return 0;
            Refunded += e.Points;
            return e.Points;
        }

        /// <summary>
        /// A play got no answer in time (the deck client's timeout): its reservation is released and the held price is returned to
        /// be given back (an answer that still comes later settles nothing). A lost link alone keeps the reservations: the answers
        /// may come after the resume.
        /// </summary>
        public int Expire(ushort id)
        {
            int held;
            if (!reserved.TryGetValue(id, out held)) return 0;
            reserved.Remove(id);
            return held;
        }

        /// <summary>The race ended or the rival is gone for good: every open reservation is released; returns the coins to give back.</summary>
        public int DropAll()
        {
            int back = Reserved;
            reserved.Clear();
            return back;
        }
    }
}
