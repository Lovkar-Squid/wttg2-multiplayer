using System;
using System.Collections.Generic;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches
{
    /// <summary>
    /// Host postfixes for the operator console (plan M3): motion sensor trips and threat starts, warnings and ends.
    /// They only queue events; <see cref="Modes.Operator.OperatorHost"/> drains the queue on the main thread and sends
    /// it. A postfix also runs when a prefix skipped the original (the guest's kill-switch), so every postfix checks
    /// <see cref="HostActive"/>: only a host's own world reports.
    /// </summary>
    internal static class OperatorFeed
    {
        /// <summary>True while this process hosts a session in its own (not mirrored) world.</summary>
        public static Func<bool> HostActive = () => false;

        public static readonly Queue<ThreatEvent> Threats = new Queue<ThreatEvent>();
        /// <summary>Tripped sensors (the MotionSensorObject); debounced by the host before sending.</summary>
        public static readonly Queue<MotionSensorObject> Trips = new Queue<MotionSensorObject>();
        public static int ThreatEvents { get; private set; }
        public static int TripCalls { get; private set; }

        public static void Clear()
        {
            Threats.Clear();
            Trips.Clear();
        }

        public static void Add(ThreatKind kind, ThreatPhase phase)
        {
            Add(kind, phase, ThreatStep.None, null);
        }

        public static void Add(ThreatKind kind, ThreatPhase phase, ThreatStep step, string detail)
        {
            if (!HostActive()) return;
            ThreatEvents++;
            if (Threats.Count < 64) Threats.Enqueue(new ThreatEvent { Kind = kind, Phase = phase, Step = step, Detail = detail });
        }

        /// <summary>A visible step of a running threat (M4, Patches/Threats).</summary>
        public static void Step(ThreatKind kind, ThreatStep step, string detail = null)
        {
            Add(kind, ThreatPhase.Step, step, detail);
        }

        // MotionSensorManager.motionSensorWasTripped(MotionSensorObject): fires every physics frame while tripped.
        public static void SensorTrippedPostfix(MotionSensorObject TheMotionSensor)
        {
            if (!HostActive() || TheMotionSensor == null) return;
            TripCalls++;
            if (Trips.Count < 64) Trips.Enqueue(TheMotionSensor);
        }

        // Starts. Each method below runs only after its own gate passed, except where the enemy mutex is checked.
        public static void HitmanPatrolPostfix() { Add(ThreatKind.Hitman, ThreatPhase.Start); }

        public static void CultSpawnPostfix() { Add(ThreatKind.Cult, ThreatPhase.Start); }

        public static void DollMakerDoorPostfix() { Add(ThreatKind.DollMaker, ThreatPhase.Start); }

        /// <summary>
        /// PoliceManager.processAttack re-arms itself when the player is busy; only a real raid sets the mutex. M4: the
        /// branch the raid took (by the hacker's location at that moment) is the first step.
        /// </summary>
        public static void PoliceAttackPrefix(out bool __state)
        {
            __state = EnemyManager.State == ENEMY_STATE.POILCE;
        }

        public static void PoliceAttackPostfix(bool __state)
        {
            if (__state || EnemyManager.State != ENEMY_STATE.POILCE) return;
            Add(ThreatKind.Police, ThreatPhase.Start);
            switch (StateManager.PlayerLocation)
            {
                case PLAYER_LOCATION.MAIN_ROON:
                case PLAYER_LOCATION.OUTSIDE:
                case PLAYER_LOCATION.BATH_ROOM:
                    Step(ThreatKind.Police, ThreatStep.PoliceRoomRaid);
                    break;
                case PLAYER_LOCATION.HALL_WAY8:
                    Step(ThreatKind.Police, ThreatStep.PoliceStairway);
                    break;
                default:
                    Step(ThreatKind.Police, ThreatStep.PoliceHallway);
                    break;
            }
        }

        public static void PoliceWarningPostfix() { Add(ThreatKind.Police, ThreatPhase.Warning); }

        /// <summary>BreatherManager.PlayerSpawnedToDeadDrop rolls; only a won roll sets the mutex (plan: "with state check").</summary>
        public static void BreatherRollPrefix(out bool __state)
        {
            __state = EnemyManager.State == ENEMY_STATE.BREATHER;
        }

        public static void BreatherRollPostfix(bool __state)
        {
            if (!__state && EnemyManager.State == ENEMY_STATE.BREATHER) Add(ThreatKind.Breather, ThreatPhase.Start);
        }

        // Ends.
        public static void HitmanDeSpawnPostfix() { Add(ThreatKind.Hitman, ThreatPhase.End); }

        public static void CultDeSpawnPostfix() { Add(ThreatKind.Cult, ThreatPhase.End); }

        public static void DollMakerClearPostfix() { Add(ThreatKind.DollMaker, ThreatPhase.End); }

        public static void BreatherSafeDeSpawnPostfix() { Add(ThreatKind.Breather, ThreatPhase.End); }
    }
}
