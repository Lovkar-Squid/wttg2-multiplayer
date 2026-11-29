using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches.Threats
{
    /// <summary>Host postfix for the cult's visible step (plan M4): a figure became visible.</summary>
    internal static class CultPatches
    {
        // CultSpawner.Spawn(Vector3, Vector3): the spawn definition fired earlier (Start); this is when he appears.
        public static void SpawnPostfix()
        {
            if (EnemyManager.State == ENEMY_STATE.CULT) OperatorFeed.Step(ThreatKind.Cult, ThreatStep.CultAppeared);
        }
    }
}
