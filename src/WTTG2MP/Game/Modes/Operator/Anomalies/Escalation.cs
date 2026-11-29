using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Modes.Operator.Anomalies
{
    /// <summary>
    /// The real threats the danger limit sends at the hacker (plan "At the limit", decisions R56), through the game's own entry
    /// points so they run exactly as in single player: a blackout (<c>PowerBehaviour.ForcePowerOff</c>, then the random
    /// blackout disarmed as the operator's breaker does), a hacker attack (<c>HackerManager.triggerHack</c>, the VPN still
    /// rolls), a cult figure (<c>CultManager.attemptSpawn</c> picks a spawn for the hacker's room and sets the mutex itself) and
    /// the hitman (his fire window set to 3 s; <c>stageHitmanPatrol</c> keeps his own gates). Never the police, the doll maker,
    /// the breather or the cult's dark spawn and light jump. Host only.
    /// </summary>
    internal static class Escalation
    {
        static readonly AccessTools.FieldRef<HitManManager, float> HitmanWindow = AccessTools.FieldRefAccess<HitManManager, float>("fireWindow");
        static readonly AccessTools.FieldRef<HitManManager, float> HitmanStamp = AccessTools.FieldRefAccess<HitManManager, float>("fireTimeStamp");
        static readonly AccessTools.FieldRef<HitManManager, bool> HitmanArmedWindow = AccessTools.FieldRefAccess<HitManManager, bool>("fireWindowActive");
        static readonly AccessTools.FieldRef<HitManManager, bool> HitmanActivated = AccessTools.FieldRefAccess<HitManManager, bool>("hitmanActivated");
        static readonly AccessTools.FieldRef<CultManager, Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>>> CultSpawns =
            AccessTools.FieldRefAccess<CultManager, Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>>>("normalSpawnLookUp");
        static readonly AccessTools.FieldRef<StageManager, bool> ThreatsOn = AccessTools.FieldRefAccess<StageManager, bool>("threatsActivated");
        static readonly AccessTools.FieldRef<CultManager, bool> CultWindowOn = AccessTools.FieldRefAccess<CultManager, bool>("normalSpawnFireWindowActive");
        static readonly AccessTools.FieldRef<CultManager, bool> CultActivated = AccessTools.FieldRefAccess<CultManager, bool>("normalSpawnActivated");

        /// <summary>Our escalation started a hitman visit the game had not armed itself (then his DeSpawn must not re-arm him).</summary>
        static bool ourHitmanUnarmed;
        /// <summary>The same for a cult figure: the cult's DeSpawn starts a new spawn window unconditionally (review anomalies L-1).</summary>
        static bool ourCultUnarmed;

        public static int HitmanDisarms { get; private set; }
        public static int CultDisarms { get; private set; }

        /// <summary>The game itself armed Lucas (its key count; mode B's LucasFrom = GameArmed).</summary>
        public static bool HitmanArmedByGame
        {
            get
            {
                HitManManager hm = EnemyManager.HitManManager;
                return hm != null && HitmanActivated(hm);
            }
        }

        /// <summary>The cult has a normal spawn for this location (mode B's smoke forces the hacker's location).</summary>
        public static bool CultSpawnAt(PLAYER_LOCATION loc)
        {
            Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>> spawns = EnemyManager.CultManager != null ? CultSpawns(EnemyManager.CultManager) : null;
            return spawns != null && loc != PLAYER_LOCATION.UNKNOWN && spawns.ContainsKey(loc);
        }

        public static ThreatGates ReadGates()
        {
            var g = new ThreatGates();
            g.Live = GameBridge.Phase == Core.Protocol.GamePhase.Live;
            g.MutexIdle = EnemyManager.State == ENEMY_STATE.IDLE;
            g.Locked = EnemyManager.State == ENEMY_STATE.LOCKED;
            g.BeingHacked = StateManager.BeingHacked;
            g.ThreatsActivated = GameManager.StageManager != null && ThreatsOn(GameManager.StageManager);
            g.PowerOn = EnvironmentManager.PowerState == POWER_STATE.ON;
            g.LockedOut = EnvironmentManager.PowerBehaviour != null && EnvironmentManager.PowerBehaviour.LockedOut;
            g.OpenForHacks = GameManager.HackerManager != null && GameManager.HackerManager.OpenForHacks;
            g.AtComputer = StateManager.PlayerState == PLAYER_STATE.COMPUTER;
            WifiManager wm = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.WifiManager : null;
            WifiNetworkDefinition net;
            g.Online = wm != null && wm.GetCurrentConnectedNetwork(out net) && net != null;
            Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>> spawns = EnemyManager.CultManager != null ? CultSpawns(EnemyManager.CultManager) : null;
            g.CultSpawnHere = spawns != null && StateManager.PlayerLocation != PLAYER_LOCATION.UNKNOWN && spawns.ContainsKey(StateManager.PlayerLocation);
            return g;
        }

        /// <summary>Sends <paramref name="t"/>; false when the entry point failed (the planner retries).</summary>
        public static bool Fire(EscalationThreat t, out string detail)
        {
            detail = null;
            try
            {
                switch (t)
                {
                    case EscalationThreat.Blackout:
                        EnvironmentManager.PowerBehaviour.ForcePowerOff();
                        OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour) = false; // review M3-4: no second cut while off
                        detail = "power " + EnvironmentManager.PowerState;
                        return EnvironmentManager.PowerState == POWER_STATE.OFF;
                    case EscalationThreat.Hack:
                        AccessTools.Method(typeof(HackerManager), "triggerHack").Invoke(GameManager.HackerManager, null);
                        detail = "being hacked " + StateManager.BeingHacked;
                        return true;
                    case EscalationThreat.Cult:
                    {
                        CultManager cm = EnemyManager.CultManager;
                        bool armed = CultWindowOn(cm) || CultActivated(cm);
                        if (EnvironmentManager.PowerState == POWER_STATE.ON) AccessTools.Method(typeof(CultManager), "attemptSpawn").Invoke(cm, null);
                        else SpawnCultInTheDark(cm);
                        detail = "mutex " + EnemyManager.State + " in " + StateManager.PlayerLocation + (EnvironmentManager.PowerState == POWER_STATE.ON ? "" : " (power off)");
                        bool spawned = EnemyManager.State == ENEMY_STATE.CULT;
                        if (spawned) ourCultUnarmed = !armed;
                        return spawned;
                    }
                    case EscalationThreat.Hitman:
                    {
                        HitManManager hm = EnemyManager.HitManManager;
                        ourHitmanUnarmed = !HitmanActivated(hm);
                        HitmanWindow(hm) = 3f;
                        HitmanStamp(hm) = Time.time;
                        HitmanArmedWindow(hm) = true;
                        detail = "fire window 3 s" + (ourHitmanUnarmed ? " (the game had not armed him: disarmed again after the visit)" : "");
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                detail = (e.InnerException ?? e).Message;
                MpLog.Error("escalation " + t + " failed: " + (e.InnerException ?? e));
            }
            return false;
        }

        /// <summary>
        /// The director's cult card in a blackout (owner answer 7 Nov 2026, R117). <c>attemptSpawn</c> refuses while the power is off
        /// (it halves its window and waits), so this does what its spawn branch does: the mutex, <c>LockedOut</c> and <c>LockSave</c>,
        /// then one of the hacker's room's NORMAL spawns, picked at random. The game's own dark spawns are not used (R117): their
        /// definitions live in the scene and were never read or run, and R56 rated them near-certain death. The normal spawn has the
        /// game's survivable end (60 s, or seen and looked away from, or the balcony door).
        /// </summary>
        static void SpawnCultInTheDark(CultManager cm)
        {
            Dictionary<PLAYER_LOCATION, List<CultSpawnDefinition>> spawns = CultSpawns(cm);
            PLAYER_LOCATION loc = StateManager.PlayerLocation;
            if (EnemyManager.State != ENEMY_STATE.IDLE || loc == PLAYER_LOCATION.UNKNOWN || !spawns.ContainsKey(loc)) return;
            EnemyManager.State = ENEMY_STATE.CULT;
            EnvironmentManager.PowerBehaviour.LockedOut = true;
            DataManager.LockSave = true;
            List<CultSpawnDefinition> list = spawns[loc];
            list[UnityEngine.Random.Range(0, list.Count)].InvokeSpawnEvent();
        }

        /// <summary>
        /// The hitman now (the cheat): his own private stageHitmanPatrol, as his fire window calls it (it keeps the game's gates:
        /// the mutex idle, the power on, no hack). A hitman the game had not armed is disarmed again after his visit.
        /// </summary>
        public static bool SendHitmanNow(out string detail)
        {
            HitManManager hm = EnemyManager.HitManManager;
            if (hm == null)
            {
                detail = "no hitman in this world";
                return false;
            }
            bool unarmed = !HitmanActivated(hm);
            HitmanArmedWindow(hm) = false; // as his Update does before it calls stageHitmanPatrol
            AccessTools.Method(typeof(HitManManager), "stageHitmanPatrol").Invoke(hm, null);
            bool ok = EnemyManager.State == ENEMY_STATE.HITMAN;
            if (ok) ourHitmanUnarmed = unarmed;
            detail = ok ? null : "the game held him back (" + EnemyManager.State + ")";
            return ok;
        }

        // HitManManager.DeSpawn() postfix: the game re-arms his fire window unconditionally; after a visit our escalation
        // (or a cheat) started for a hitman the game had not armed yet, disarm him again so the run does not gain a recurring
        // hitman. Single player counts too (cheats); a mirror world never starts one.
        public static void HitmanDeSpawnPostfix()
        {
            if (GuestSchedulers.Active() || !ourHitmanUnarmed) return;
            ourHitmanUnarmed = false;
            HitManManager hm = EnemyManager.HitManManager;
            if (hm == null || HitmanActivated(hm)) return;
            HitmanArmedWindow(hm) = false;
            HitmanDisarms++;
            MpLog.Info("escalation: the hitman's visit is over; his fire window is disarmed again (the game had not armed him)");
        }

        // CultManager.DeSpawn() postfix: the same for a cult figure the game had not armed (its DeSpawn always starts a new
        // spawn window), unless the game armed the cult's normal spawns meanwhile.
        public static void CultDeSpawnPostfix()
        {
            if (GuestSchedulers.Active() || !ourCultUnarmed) return;
            ourCultUnarmed = false;
            CultManager cm = EnemyManager.CultManager;
            if (cm == null || CultActivated(cm)) return;
            CultWindowOn(cm) = false;
            CultDisarms++;
            MpLog.Info("the cult figure we sent is gone; its spawn window is disarmed again (the game had not armed the cult)");
        }

        /// <summary>A new world: forget a pending visit.</summary>
        public static void Reset()
        {
            ourHitmanUnarmed = false;
            ourCultUnarmed = false;
        }
    }
}
