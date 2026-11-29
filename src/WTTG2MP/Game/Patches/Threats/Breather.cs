using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches.Threats
{
    /// <summary>Host postfixes for the breather's visible steps (plan M4).</summary>
    internal static class BreatherPatches
    {
        // BreatherManager.triggerDoorPatrol(): the hacker braced long enough; it walks in from the alley.
        public static void DoorPatrolPostfix() { OperatorFeed.Step(ThreatKind.Breather, ThreatStep.BreatherPatrol); }

        // BreatherBehaviour.TriggerWalkToDoor(): it turns to the dead drop door and starts breathing.
        public static void WalkToDoorPostfix() { OperatorFeed.Step(ThreatKind.Breather, ThreatStep.BreatherAtDoor); }

        // BreatherManager.triggerOpenDoor(): an attempt to push the door open.
        public static void OpenDoorPostfix() { OperatorFeed.Step(ThreatKind.Breather, ThreatStep.BreatherDoorOpening); }

        // BreatherBehaviour.TriggerWalkAwayFromDoor(): the attempts are over.
        public static void WalkAwayPostfix() { OperatorFeed.Step(ThreatKind.Breather, ThreatStep.BreatherWalksAway); }

        // BreatherManager.PlayerLeftDeadDrop(): leaving the dead drop ends an armed breather without TriggerSafeDeSpawn.
        public static void LeftDeadDropPrefix(out bool __state) { __state = EnemyManager.State == ENEMY_STATE.BREATHER; }

        public static void LeftDeadDropPostfix(bool __state)
        {
            if (__state && EnemyManager.State != ENEMY_STATE.BREATHER) OperatorFeed.Add(ThreatKind.Breather, ThreatPhase.End);
        }
    }
}
