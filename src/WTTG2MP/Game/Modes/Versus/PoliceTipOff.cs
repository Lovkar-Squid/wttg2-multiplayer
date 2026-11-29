using System;
using System.Globalization;
using HarmonyLib;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// Mode D's police card (owner answer of 10 Nov 2026, later; review M8 H-2): a tip-off. The victim's trace time stays as the game
    /// has it; while the victim's engine holds the tip-off for the running trace (<see cref="Active"/>, set every frame by
    /// <see cref="VersusSide"/>), a prefix on the game's private <c>PoliceManager.attemptAttack</c> (its roll at the trace's end)
    /// raises the network's chance for that one roll (Core <c>VersusSettings.TippedOffChance</c>) and the postfix puts it back, so
    /// the game's own roll, raid and retries run unchanged. Going offline before the end stops the trace and the tip-off with it.
    /// </summary>
    internal static class PoliceTipOff
    {
        /// <summary>The victim's engine holds a tip-off for the running trace.</summary>
        public static bool Active;
        /// <summary>The roll's chance with the tip-off (the host's share).</summary>
        public static Func<float, float> Chance = p => p;
        public static int Rolls;
        public static string LastRoll = "";

        static readonly AccessTools.FieldRef<PoliceManager, WifiNetworkDefinition> Network =
            AccessTools.FieldRefAccess<PoliceManager, WifiNetworkDefinition>("currentActiveWifiNetwork");
        static WifiNetworkDefinition raised;
        static float raisedFrom;

        /// <summary>Prefix on <c>PoliceManager.attemptAttack</c>.</summary>
        public static void AttemptPrefix(PoliceManager __instance)
        {
            Restore();
            if (!Active || __instance == null) return;
            WifiNetworkDefinition n = Network(__instance);
            if (n == null) return;
            float p = n.networkTrackProbability;
            float q = Chance(p);
            if (!(q > p)) return;
            raised = n;
            raisedFrom = p;
            n.networkTrackProbability = q;
            Rolls++;
            LastRoll = Pct(p) + " -> " + Pct(q);
            MpLog.Info("versus: the police were tipped off: the roll at the trace's end hits " + LastRoll + " (" + n.networkName + ")");
        }

        /// <summary>Postfix on <c>PoliceManager.attemptAttack</c>: the network's own chance again.</summary>
        public static void AttemptPostfix()
        {
            Restore();
        }

        /// <summary>Puts a raised chance back (the postfix; also every frame, should the game's call have thrown).</summary>
        public static void Restore()
        {
            if (raised == null) return;
            try
            {
                raised.networkTrackProbability = raisedFrom;
            }
            catch (Exception)
            {
            }
            raised = null;
        }

        /// <summary>Smoke: the running trace's network chance and the chance its roll would have now ("30% -> 65%"), or "" offline.</summary>
        public static string Preview()
        {
            PoliceManager pm = EnemyManager.PoliceManager;
            WifiNetworkDefinition n = pm != null ? Network(pm) : null;
            if (n == null) return "";
            float p = n.networkTrackProbability;
            return Pct(p) + " -> " + Pct(Active ? Chance(p) : p);
        }

        static string Pct(float p)
        {
            return Math.Round(p * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        }
    }
}
