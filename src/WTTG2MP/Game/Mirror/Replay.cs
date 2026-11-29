namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// Set while the guest's mirror calls game methods to apply a host event (plan 1.1, "replay guard"). Patches that
    /// would react to a game call (broadcasts, achievements) check it, so replayed calls do not echo or count.
    /// </summary>
    internal static class Replay
    {
        static int depth;

        public static bool Active { get { return depth > 0; } }

        public static void Begin() { depth++; }

        public static void End()
        {
            if (depth > 0) depth--;
        }
    }
}
