using System;
using System.Reflection;
using HarmonyLib;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Versus;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// Mode D's coin guard (owner answer of 10 Nov 2026, review M8 H-1): with cheats off (always in mode D) a racer never holds more
    /// DOS coins than the game's own paths gave him. Prefixes on the game's coin methods keep Core <see cref="CoinLedger"/> in step
    /// (the stage's <c>SetCurrency</c> before the world is live, every <c>AddCurrency</c>/<c>RemoveCurrency</c>, including the mod's own
    /// payments and refunds, and the VPNs' pending coins); every frame of a race, and before each of those calls, the counter is
    /// compared with the ledger. Coins above it (a trainer or a memory editor wrote the counter) are set back with the game's own
    /// setter, the counter's text rolls back, and <see cref="Caught"/> tells <see cref="VersusSide"/> (log, toast, the rival, the card).
    /// Off outside a running race: the patches then do nothing.
    /// </summary>
    internal static class CoinGuard
    {
        public static readonly CoinLedger Ledger = new CoinLedger();
        /// <summary>A race runs in this world (set every frame by <see cref="VersusSide"/>).</summary>
        public static bool Active;
        /// <summary>Coins were taken back (the amount).</summary>
        public static Action<float> Caught;

        static bool fixing;
        static readonly FieldInfo CounterField = AccessTools.Field(typeof(CurrencyManager), "_currentCurrenyAMT");
        static readonly FieldInfo PendingField = AccessTools.Field(typeof(CurrencyManager), "_pendingCurrencyAMT");
        static readonly MethodInfo UpdateText = AccessTools.Method(typeof(CurrencyManager), "updateCurrencyText");

        /// <summary>Every frame of the race (the world is read only while live).</summary>
        public static void Step()
        {
            if (!Active || GameBridge.Phase != GamePhase.Live) return;
            if (!Ledger.Started) Ledger.Start(Counter());
            Audit();
        }

        /// <summary>Prefix on <c>CurrencyManager.SetCurrency</c>: the game sets the counter only at its stage (before the world is live).</summary>
        public static void SetPrefix(float SetAMT)
        {
            if (!Active || fixing) return;
            if (GameBridge.Phase != GamePhase.Live) Ledger.GameSet(SetAMT);
            // in a live world nothing of the game sets the counter: the next check takes back what such a set added
        }

        /// <summary>Prefix on <c>CurrencyManager.AddCurrency</c>.</summary>
        public static void AddPrefix(float SetAMT)
        {
            if (!Active) return;
            Audit();
            Ledger.GameAdd(SetAMT);
        }

        /// <summary>Prefix on <c>CurrencyManager.RemoveCurrency</c> (purchases come through it too).</summary>
        public static void RemovePrefix(float SetAMT)
        {
            if (!Active) return;
            Audit();
            Ledger.GameRemove(SetAMT);
        }

        /// <summary>Prefix on <c>CurrencyManager.AddPendingCurrency</c> (a remote VPN's earnings, paid at the game's next tick).</summary>
        public static void PendingPrefix(float SetAMT)
        {
            if (!Active) return;
            Ledger.GamePending(SetAMT);
        }

        /// <summary>Prefix on the game's private <c>processPendingCurrency</c> (it pays the pending coins).</summary>
        public static void PayPendingPrefix()
        {
            if (!Active) return;
            Audit();
            try
            {
                Ledger.GamePendingPaid((float)PendingField.GetValue(null));
            }
            catch (Exception e)
            {
                MpLog.Warn("versus: the coin guard could not read the pending coins: " + e.Message);
            }
        }

        static void Audit()
        {
            if (fixing || GameBridge.Phase != GamePhase.Live || !Ledger.Started) return;
            float taken = Ledger.Check(Counter());
            if (taken <= 0f) return;
            fixing = true;
            try
            {
                try
                {
                    UpdateText.Invoke(null, new object[] { Ledger.Expected }); // the counter's text rolls back from the written value
                }
                catch (Exception)
                {
                }
                CurrencyManager.SetCurrency(Ledger.Expected);
            }
            finally
            {
                fixing = false;
            }
            if (Caught != null) Caught(taken);
        }

        static float Counter()
        {
            try
            {
                return CurrencyManager.CurrentCurrency;
            }
            catch (Exception)
            {
                return 0f;
            }
        }

        /// <summary>Smoke: sets the coins as the game's stage would (the ledger follows).</summary>
        public static void SmokeSet(float coins)
        {
            fixing = true;
            try
            {
                CurrencyManager.SetCurrency(coins);
            }
            finally
            {
                fixing = false;
            }
            if (Ledger.Started) Ledger.GameSet(coins);
        }

        /// <summary>Smoke: writes the counter's field directly, as a trainer or a memory editor would.</summary>
        public static void SmokeTrainer(float coins)
        {
            CounterField.SetValue(null, coins);
        }
    }
}
