using System;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches.Threats
{
    /// <summary>Host postfixes for the doll maker's visible steps (plan M4).</summary>
    internal static class DollMakerPatches
    {
        static readonly AccessTools.FieldRef<DollMakerManager, float> DelayStamp = AccessTools.FieldRefAccess<DollMakerManager, float>("delayTimeStamp");
        static readonly AccessTools.FieldRef<DollMakerManager, float> DelayWindow = AccessTools.FieldRefAccess<DollMakerManager, float>("delayWindow");
        static readonly AccessTools.FieldRef<DollMakerManager, bool> DelayOn = AccessTools.FieldRefAccess<DollMakerManager, bool>("delayActive");

        /// <summary>The game's own retry of a visit it could not start (mutex taken or power off).</summary>
        public const float RetrySeconds = 30f;

        public static int Deferred { get; private set; }

        /// <summary>
        /// DollMakerManager.triggerDollMakerSpawn(), host in a session. The game takes the enemy mutex and locks the breaker
        /// out at once, but stages him at the door only when the hacker next sits at the PC; a hacker who is out (the dead
        /// drop, the hallway) left the game holding both with nobody at the door, so the operator's console said "someone is
        /// at the door" and refused every power action for good (11 Oct 2026). While the hacker is not at the PC the visit
        /// waits on the game's own 30 s retry instead (the branch it takes when the mutex is busy), so the visit starts with
        /// the hacker at the PC as before and nothing is held meanwhile.
        /// </summary>
        public static bool SpawnPrefix(DollMakerManager __instance)
        {
            if (!OperatorFeed.HostActive() || __instance == null) return true;
            if (EnemyManager.State != ENEMY_STATE.IDLE || EnvironmentManager.PowerState != POWER_STATE.ON) return true; // the game retries itself
            if (StateManager.PlayerState == PLAYER_STATE.COMPUTER) return true;
            DelayWindow(__instance) = RetrySeconds;
            DelayStamp(__instance) = Time.time;
            DelayOn(__instance) = true;
            Deferred++;
            if (Deferred <= 3 || Deferred % 20 == 0)
                MpLog.Info("doll maker: the hacker is away from the PC (" + StateManager.PlayerState + ", " + StateManager.PlayerLocation + "), his visit waits " + RetrySeconds + " s (" + Deferred + ")");
            return false;
        }

        // DollMakerManager.forcePowerTrip() (nobody looked) and DoorPowerTrip() (the anim event after the peephole grab).
        public static void PowerTripPostfix() { OperatorFeed.Step(ThreatKind.DollMaker, ThreatStep.DollMakerPowerTrip); }

        // DollMakerManager.PlayerHitWarningTrigger(): he stands behind the hacker and gives the talk.
        public static void TalkPostfix() { OperatorFeed.Step(ThreatKind.DollMaker, ThreatStep.DollMakerTalk); }

        // DollMakerManager.MarkerWasPlaced(int, Vector3, Vector3)
        public static void MarkerPlacedPostfix(int UnitNumber)
        {
            OperatorFeed.Step(ThreatKind.DollMaker, ThreatStep.DollMakerMarkerPlaced, UnitNumber.ToString());
        }
    }

    /// <summary>
    /// What the host's watchdog (<see cref="ThreatWatchdog"/>) needs from the game: is any threat in the world, is the game
    /// waiting for the hacker, and the release of a stale hold.
    /// </summary>
    internal static class ThreatHold
    {
        static readonly AccessTools.FieldRef<DollMakerManager, Light> DoorLight = AccessTools.FieldRefAccess<DollMakerManager, Light>("dollMakerDoorHelperLight");
        static readonly AccessTools.FieldRef<DollMakerManager, EnemyHotZoneTrigger> WarningTrigger = AccessTools.FieldRefAccess<DollMakerManager, EnemyHotZoneTrigger>("warningTrigger");
        static readonly AccessTools.FieldRef<EnemyHotZoneTrigger, bool> TriggerArmed = AccessTools.FieldRefAccess<EnemyHotZoneTrigger, bool>("isActive");
        static readonly AccessTools.FieldRef<DollMakerManager, float> DelayStamp = AccessTools.FieldRefAccess<DollMakerManager, float>("delayTimeStamp");
        static readonly AccessTools.FieldRef<DollMakerManager, float> DelayWindow = AccessTools.FieldRefAccess<DollMakerManager, float>("delayWindow");
        static readonly AccessTools.FieldRef<DollMakerManager, bool> DelayOn = AccessTools.FieldRefAccess<DollMakerManager, bool>("delayActive");

        static readonly Type[] HitmanFigures = { typeof(HitmanBehaviour), typeof(HitmanProxyBehaviour) };
        static readonly Type[] CultFigures = { typeof(CultMaleBehaviour), typeof(CultFemaleBehaviour) };
        static readonly Type[] DollMakerFigures = { typeof(DollMakerBehaviour) };
        static readonly Type[] BreatherFigures = { typeof(BreatherBehaviour), typeof(BreatherPatrolBehaviour) };
        static readonly Type[] PoliceFigures = { typeof(SwatManBehaviour) };
        static readonly Type[] AllFigures =
        {
            typeof(HitmanBehaviour), typeof(HitmanProxyBehaviour), typeof(CultMaleBehaviour), typeof(CultFemaleBehaviour),
            typeof(DollMakerBehaviour), typeof(SwatManBehaviour), typeof(BreatherBehaviour), typeof(BreatherPatrolBehaviour),
        };

        /// <summary>
        /// The game parks every figure it despawns at the world origin (DeSpawn sets the position to zero), far below the
        /// building (y 39 and up) and the alley (z 200); some keep a renderer on there (the hitman has one).
        /// </summary>
        const float ParkedRadius = 5f;

        /// <summary>The figures that can back a hold of the mutex in this state; every figure for a lock-out alone.</summary>
        static Type[] FiguresOf(ENEMY_STATE state)
        {
            switch (state)
            {
                case ENEMY_STATE.HITMAN: return HitmanFigures;
                case ENEMY_STATE.CULT: return CultFigures;
                case ENEMY_STATE.DOLL_MAKER: return DollMakerFigures;
                case ENEMY_STATE.BREATHER: return BreatherFigures;
                case ENEMY_STATE.POILCE: return PoliceFigures;
                default: return AllFigures;
            }
        }

        /// <summary>
        /// What backs a hold of the mutex in <paramref name="state"/> (null when nothing): a figure of that threat shown
        /// away from the parking spot, the doll maker's door light, or the game waiting for the hacker. Only the held
        /// threat's figures count: the parked hitman's renderer made every hold look backed, so the watchdog never
        /// released the doll maker's stuck visit (threats smoke, 11 Oct 2026).
        /// </summary>
        public static string Backing(ENEMY_STATE state)
        {
            DollMakerManager dm = EnemyManager.DollMakerManager;
            if ((state == ENEMY_STATE.DOLL_MAKER || state == ENEMY_STATE.IDLE) && dm != null && DoorLight(dm) != null && DoorLight(dm).enabled)
                return "the doll maker's door light";
            foreach (Type t in FiguresOf(state))
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                {
                    var c = o as Component;
                    if (c == null || !c.gameObject.activeInHierarchy) continue;
                    foreach (Renderer r in c.GetComponentsInChildren<Renderer>())
                        if (r.enabled && r.gameObject.activeInHierarchy && r.transform.position.sqrMagnitude > ParkedRadius * ParkedRadius)
                            return t.Name + " at " + r.transform.position;
                }
            return WaitingOnHacker();
        }

        /// <summary>
        /// The game waits for the hacker: the power is off (a trip), the doll maker's trigger in the apartment is armed, or
        /// his marker visit holds the mutex until the hacker leaves the dead drop (triggerMarkerTimesUp, review camfix L-3).
        /// </summary>
        static string WaitingOnHacker()
        {
            if (EnvironmentManager.PowerState != POWER_STATE.ON) return "the power is off";
            if (EnemyManager.State == ENEMY_STATE.DOLL_MAKER
                && (StateManager.PlayerLocation == PLAYER_LOCATION.DEAD_DROP || StateManager.PlayerLocation == PLAYER_LOCATION.DEAD_DROP_ROOM)) return "the doll maker's marker visit at the dead drop";
            DollMakerManager dm = EnemyManager.DollMakerManager;
            EnemyHotZoneTrigger trigger = dm != null ? WarningTrigger(dm) : null;
            return trigger != null && TriggerArmed(trigger) ? "the doll maker's trigger in the apartment" : null;
        }

        /// <summary>
        /// Releases a stale hold: the doll maker's pending visit is unhooked from the PC and re-armed on the game's retry,
        /// the mutex goes idle, the breaker lock-out and the save lock go. Returns what was released (for the log).
        /// </summary>
        public static string Release()
        {
            string what = "enemy state " + EnemyManager.State + ", lock-out " + EnvironmentManager.PowerBehaviour.LockedOut + ", save lock " + DataManager.LockSave;
            DollMakerManager dm = EnemyManager.DollMakerManager;
            if (dm != null && EnemyManager.State == ENEMY_STATE.DOLL_MAKER && computerController.Ins != null)
            {
                CustomEvent enter = computerController.Ins.EnterEvents;
                int before = enter.Count;
                try
                {
                    enter.Event -= (Action)Delegate.CreateDelegate(typeof(Action), dm, "stageDoorSpawn");
                }
                catch (Exception e)
                {
                    MpLog.Warn("threat watchdog: could not unhook the doll maker's visit: " + e.Message);
                }
                if (enter.Count < before)
                {
                    // His visit was waiting for the PC: it comes again through the game's retry (and SpawnPrefix).
                    DelayWindow(dm) = DollMakerPatches.RetrySeconds;
                    DelayStamp(dm) = Time.time;
                    DelayOn(dm) = true;
                    what += ", his visit re-armed";
                }
            }
            EnemyManager.State = ENEMY_STATE.IDLE;
            EnvironmentManager.PowerBehaviour.LockedOut = false;
            DataManager.LockSave = false;
            return what;
        }
    }
}
