using System;

namespace WTTG2MP.Core.Versus
{
    /// <summary>
    /// Mode D's coin guard (owner answer of 10 Nov 2026, added the same day): with cheats off a racer can never hold more DOS coins
    /// than the game's own paths gave him. The ledger follows those paths (the game side calls it from prefixes on the game's coin
    /// methods: a stage's set, every add and removal, the VPNs' pending coins), so it is what the counter should hold; a counter
    /// above it (a trainer or a memory editor wrote it) is set back to the ledger, and the amount is counted for the log, both
    /// screens and the end card. A counter below the ledger is followed down (losing coins gains nothing). No Unity.
    /// </summary>
    public sealed class CoinLedger
    {
        /// <summary>Float noise the game's own arithmetic may leave (the counter and the ledger add the same floats).</summary>
        public const float Epsilon = 0.01f;

        float expected;
        float pending;

        /// <summary>The ledger follows a world (a race runs in it); false before the first <see cref="Start"/> or after <see cref="Stop"/>.</summary>
        public bool Started { get; private set; }
        /// <summary>The coins the game's own paths account for.</summary>
        public float Expected { get { return expected; } }
        /// <summary>VPN coins the game holds back until its next 5 s tick (paid through the ledger then).</summary>
        public float Pending { get { return pending; } }
        /// <summary>Coins taken back since the last <see cref="Reset"/> (one race).</summary>
        public float TakenBack { get; private set; }
        public int Catches { get; private set; }
        /// <summary>The amount of the last catch.</summary>
        public float LastTaken { get; private set; }

        /// <summary>A new race: no catches yet, the ledger stops until the world's coins are known.</summary>
        public void Reset()
        {
            Started = false;
            expected = pending = 0f;
            TakenBack = LastTaken = 0f;
            Catches = 0;
        }

        /// <summary>Starts following from the counter as it is now (the race's world is staged, or the guard was switched on).</summary>
        public void Start(float coins)
        {
            Started = true;
            expected = Clean(coins);
            pending = 0f;
        }

        public void Stop() { Started = false; }

        /// <summary>The game set the counter (its stage: a new world or a continued one, before the world is live).</summary>
        public void GameSet(float coins)
        {
            Started = true;
            expected = Clean(coins);
            pending = 0f;
        }

        /// <summary>The game (or the mod's own refund) added coins with the game's AddCurrency.</summary>
        public void GameAdd(float amount)
        {
            if (!Started) return;
            expected = Clean(expected + Clean(amount));
        }

        /// <summary>The game (or the mod's own payment) removed coins with the game's RemoveCurrency (never below 0, as the game).</summary>
        public void GameRemove(float amount)
        {
            if (!Started) return;
            expected = Math.Max(0f, expected - Clean(amount));
        }

        /// <summary>The game holds coins back for its next tick (a remote VPN's earnings).</summary>
        public void GamePending(float amount)
        {
            if (!Started) return;
            pending = Clean(pending + Clean(amount));
        }

        /// <summary>
        /// The game's tick pays its pending coins (<paramref name="paying"/> = its pending amount now): at most what the ledger saw
        /// being held back is accounted for, so a pending amount written from outside is taken back like any other.
        /// </summary>
        public void GamePendingPaid(float paying)
        {
            if (!Started) return;
            float p = Clean(paying);
            if (p <= 0f) return;
            expected = Clean(expected + Math.Min(p, pending));
            pending = 0f;
        }

        /// <summary>
        /// Compares the counter with the ledger: returns the coins to take back (the counter is above the ledger by more than
        /// <see cref="Epsilon"/>), else 0; a counter below the ledger is followed down.
        /// </summary>
        public float Check(float coins)
        {
            if (!Started) return 0f;
            float c = float.IsNaN(coins) || float.IsInfinity(coins) ? float.MaxValue : coins;
            if (c > expected + Epsilon)
            {
                float taken = c - expected;
                TakenBack += taken;
                LastTaken = taken;
                Catches++;
                return taken;
            }
            if (c < expected) expected = Math.Max(0f, c);
            return 0f;
        }

        /// <summary>The coins a play may count on: the counter, but never more than the ledger.</summary>
        public float Trusted(float coins)
        {
            float c = float.IsNaN(coins) ? 0f : Math.Max(0f, coins);
            return Started ? Math.Min(c, expected) : c;
        }

        static float Clean(float v)
        {
            return float.IsNaN(v) || float.IsInfinity(v) ? 0f : Math.Max(0f, v);
        }
    }
}
