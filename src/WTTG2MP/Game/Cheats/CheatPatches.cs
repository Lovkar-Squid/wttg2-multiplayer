using System;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Cheats
{
    /// <summary>
    /// The Harmony prefixes of the cheats (decisions R73): no cult roll while "no threats" is on, and the breather's roll
    /// won (an armed breather) or lost ("no threats"). They run on the game's own methods even with cheats off, so they touch
    /// nothing but a few flags until a cheat is in play, and a failure inside them leaves the game's method untouched.
    /// </summary>
    internal static class CheatPatches
    {
        /// <summary>A cheat is calling a scheduler method itself (the prefixes let it through).</summary>
        public static bool Forcing;
        /// <summary>The breather wins his next roll (armed by the cheat, used up by the first roll the game makes).</summary>
        public static bool BreatherArmed;
        /// <summary>Mode B: the armed breather may win the roll the game makes now (the director's respites and gates).</summary>
        public static Func<bool> BreatherMayWin = () => true;
        /// <summary>Rolls an armed breather won (the director's host counts them).</summary>
        public static int BreatherWins { get; private set; }

        static int winSeed = -1, loseSeed = -1;
        static bool randomSaved;
        static UnityEngine.Random.State savedRandom;

        /// <summary>Prefix on CultManager.powerWentOff / attemptLightJump: no cult roll while "no threats" is on.</summary>
        public static bool CultRollPrefix()
        {
            return Forcing || !CheatCenter.Held || GuestSchedulers.Active();
        }

        /// <summary>
        /// Prefix on CultManager.attemptSpawn: skipped while "no threats" is on, and the spawn window armed again (its Update
        /// cleared the flag before the call; without this the cult's normal spawns would be gone for the run). The window is
        /// held with the others and runs on when the switch ends.
        /// </summary>
        public static bool CultSpawnPrefix(CultManager __instance)
        {
            if (CultRollPrefix()) return true;
            try
            {
                var t = Traverse.Create(__instance);
                t.Field("normalSpawnTimeStamp").SetValue(Time.time);
                t.Field("normalSpawnFireWindowActive").SetValue(true);
            }
            catch (Exception e)
            {
                MpLog.Warn("cheats: could not re-arm the cult's window: " + e.Message);
            }
            return false;
        }

        /// <summary>
        /// Prefix on BreatherManager.PlayerSpawnedToDeadDrop: the game's roll is the first Random.Range(0, 100) of the method.
        /// An armed breather gets a seed whose first roll is below 20 (he wins at every key count), "no threats" one whose roll
        /// is 99 (he never wins); the postfix gives the game its random state back. Untouched otherwise and in a mirror world.
        /// </summary>
        public static void BreatherRollPrefix()
        {
            randomSaved = false;
            // "no threats" always loses; mode B's hold loses too, unless the director armed him and his gates pass now (the armed
            // seed must win over the hold's, plan M7 step 0)
            bool armedWins = BreatherArmed && !CheatCenter.NoThreats && SafeMayWin();
            bool lose = !armedWins && CheatCenter.Held;
            if (!armedWins && !lose) return;
            try
            {
                if (GuestSchedulers.Active()) return;
                BreatherManager bm = EnemyManager.BreatherManager;
                var t = Traverse.Create(bm);
                // the game rolls only when all of these hold; otherwise an armed breather waits for the next visit
                if (bm == null || !t.Field<bool>("firstProductWasPickedUp").Value || !t.Field<bool>("threatsActive").Value || EnemyManager.State != ENEMY_STATE.IDLE) return;
                savedRandom = UnityEngine.Random.state;
                randomSaved = true;
                if (winSeed < 0) FindSeeds();
                bool win = armedWins;
                if (win)
                {
                    BreatherArmed = false;
                    BreatherWins++;
                }
                UnityEngine.Random.InitState(win ? winSeed : loseSeed);
                MpLog.Info("cheats: the breather's roll is " + (win ? "won (armed)" : "lost (" + (CheatCenter.NoThreats ? "no threats" : "the director's hold") + ")"));
            }
            catch (Exception e)
            {
                MpLog.Warn("cheats: the breather's roll was left alone: " + e.Message);
                if (randomSaved)
                {
                    UnityEngine.Random.state = savedRandom;
                    randomSaved = false;
                }
            }
        }

        static bool SafeMayWin()
        {
            try
            {
                return BreatherMayWin == null || BreatherMayWin();
            }
            catch (Exception e)
            {
                MpLog.Warn("cheats: the breather's gate failed: " + e.Message);
                return false;
            }
        }

        public static void BreatherRollPostfix()
        {
            if (!randomSaved) return;
            randomSaved = false;
            UnityEngine.Random.state = savedRandom;
        }

        /// <summary>A seed whose first Random.Range(0, 100) wins the breather's roll at every key count (mode A's guard sequence).</summary>
        public static int BreatherWinSeed
        {
            get
            {
                if (winSeed < 0)
                {
                    UnityEngine.Random.State keep = UnityEngine.Random.state;
                    FindSeeds();
                    UnityEngine.Random.state = keep;
                }
                return winSeed;
            }
        }

        static void FindSeeds()
        {
            for (int s = 1; s < 100000 && (winSeed < 0 || loseSeed < 0); s++)
            {
                UnityEngine.Random.InitState(s);
                int r = UnityEngine.Random.Range(0, 100);
                if (r < 20 && winSeed < 0) winSeed = s;
                if (r >= 99 && loseSeed < 0) loseSeed = s;
            }
        }

        /// <summary>A new world (or the end of one): forget an armed breather.</summary>
        public static void Reset()
        {
            BreatherArmed = false;
            Forcing = false;
        }
    }
}
