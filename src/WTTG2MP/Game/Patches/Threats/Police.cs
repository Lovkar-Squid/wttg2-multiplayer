using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches.Threats
{
    /// <summary>
    /// Host postfix for the police raid's visible step (plan M4). The raid's start and its branch (room, stairwell,
    /// hallway) come from the processAttack hook in OperatorFeed.
    /// </summary>
    internal static class PolicePatches
    {
        // PoliceManager.TriggerRaidRoomRoam() (private, called by the room raid's hot zones): they kick the door in.
        public static void RaidRoomRoamPostfix() { OperatorFeed.Step(ThreatKind.Police, ThreatStep.PoliceBreach); }
    }
}
