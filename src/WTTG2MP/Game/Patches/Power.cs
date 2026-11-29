using WTTG2MP.Game.Mirror;

namespace WTTG2MP.Game.Patches
{
    internal static class PowerPatches
    {
        /// <summary>Times the breaker was flipped back on (PowerBehaviour.SwitchPowerOn) in this process.</summary>
        public static int BreakerFlips;

        /// <summary>Postfix on PowerBehaviour.SwitchPowerOn: the host's next power-on delta says "by the breaker".</summary>
        public static void SwitchPowerOnPostfix()
        {
            if (!Replay.Active) BreakerFlips++;
        }
    }
}
