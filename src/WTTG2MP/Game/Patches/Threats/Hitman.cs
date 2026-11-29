using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches.Threats
{
    /// <summary>
    /// Host postfixes for the hitman's visible steps (plan M4). They only queue events (OperatorFeed checks that this
    /// process hosts its own world); the hitman's body itself reaches the guest through the actor mirror.
    /// </summary>
    internal static class HitmanPatches
    {
        // HitManManager.SpawnHitman(HitmanSpawnDefinition): a spawn trigger or the proxy's fail-safe sends him in.
        public static void SpawnHitmanPostfix() { OperatorFeed.Step(ThreatKind.Hitman, ThreatStep.HitmanApproach); }

        // HitmanBehaviour.TriggerAnim(string): the animator triggers are the hitman's whole vocabulary.
        public static void TriggerAnimPostfix(string SetTrigger)
        {
            switch (SetTrigger)
            {
                case "lockPick": OperatorFeed.Step(ThreatKind.Hitman, ThreatStep.HitmanLockPick); break;
                case "mainDoorOpenOutside": OperatorFeed.Step(ThreatKind.Hitman, ThreatStep.HitmanEntering); break;
                case "mainDoorOpenInside": OperatorFeed.Step(ThreatKind.Hitman, ThreatStep.HitmanLeaving); break;
            }
        }

        // HitmanPatrolBehaviour.mainRoomHunt(): he is inside and starts his search.
        public static void MainRoomHuntPostfix() { OperatorFeed.Step(ThreatKind.Hitman, ThreatStep.HitmanSearching); }

        // HitManManager.outSideMainRoomAction(): the hacker is outside the apartment; he waits at a door.
        public static void OutsideActionPostfix() { OperatorFeed.Step(ThreatKind.Hitman, ThreatStep.HitmanWaitingOutside); }
    }
}
