using System;
using UnityEngine;

namespace WTTG2MP.Game.Patches
{
    internal static class PausePatches
    {
        /// <summary>True while this process is a guest in a live session world.</summary>
        public static Func<bool> BlockPause = () => false;

        /// <summary>Raised instead of pausing (the guest's Esc opens the mod menu).</summary>
        public static Action EscapeInstead;

        /// <summary>Prefix on PauseManager.Update: the guest cannot pause (Time.timeScale = 0 would freeze one side only).</summary>
        public static bool UpdatePrefix()
        {
            if (!BlockPause()) return true;
            if (Input.GetKeyDown(KeyCode.Escape) && EscapeInstead != null) EscapeInstead();
            return false;
        }
    }

    internal static class LifecyclePatches
    {
        public static Action WorldDestroyed;

        /// <summary>Postfix on GameManagerHook.OnDestroy: the game world was torn down (death, exit, ending).</summary>
        public static void GameManagerHookOnDestroyPostfix()
        {
            if (WorldDestroyed != null) WorldDestroyed();
        }
    }
}
