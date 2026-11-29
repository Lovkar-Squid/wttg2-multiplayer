using System;

namespace WTTG2MP.Game.Patches
{
    internal static class CursorPatches
    {
        /// <summary>True while the cursor must stay free (the operator console, the lobby or the cheat panel is on screen).</summary>
        public static Func<bool> KeepFree = () => false;

        /// <summary>
        /// Prefix on CursorManager.DisableCursor: outside the PC the game's CursorManager.Update locks the cursor every
        /// frame. With the console up that lock and our unlock alternated each frame, and every lock warped the mouse
        /// back to the screen centre (a real mouse could not move; scripted smoke clicks did not notice).
        /// </summary>
        public static bool DisableCursorPrefix()
        {
            return !KeepFree();
        }
    }
}
