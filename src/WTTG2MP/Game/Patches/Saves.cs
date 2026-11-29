using System;

namespace WTTG2MP.Game.Patches
{
    /// <summary>
    /// When the save file must not be touched (plan 1.6, D6):
    /// - while this process is a guest in a session (connected or reconnecting);
    /// - for the rest of an isolated world (a game started for a guest or a smoke run), even after the session ends,
    ///   until the title screen loads again (by then GameManagerHook.OnDestroy has re-read the real save);
    /// - always with -mp-nosave.
    /// </summary>
    internal static class SaveGuard
    {
        public static bool NoSave;
        public static bool IsolatedWorld;
        public static Func<bool> GuestSessionActive = () => false;
        /// <summary>A mode D session (either role): both worlds are isolated.</summary>
        public static Func<bool> VersusSession = () => false;

        public static int BlockedWrites;
        public static int BlockedClears;

        public static bool Blocked
        {
            get { return NoSave || IsolatedWorld || GuestSessionActive() || VersusSession(); }
        }
    }

    internal static class SavePatches
    {
        static float lastWriteLog = -100f;

        /// <summary>Prefix on DataManager.WriteData: skip it when saves are guarded.</summary>
        public static bool WriteDataPrefix()
        {
            if (!SaveGuard.Blocked) return true;
            SaveGuard.BlockedWrites++;
            // The game's autosave calls WriteData every frame during clock minutes :20/:40; log sparingly.
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - lastWriteLog > 30f)
            {
                lastWriteLog = now;
                MpLog.Info("blocked DataManager.WriteData (save guarded; " + SaveGuard.BlockedWrites + " so far)");
            }
            return false;
        }

        /// <summary>Prefix on DataManager.ClearGameData: never delete the save while guarded.</summary>
        public static bool ClearGameDataPrefix()
        {
            if (!SaveGuard.Blocked) return true;
            SaveGuard.BlockedClears++;
            MpLog.Info("blocked DataManager.ClearGameData (save guarded)");
            return false;
        }

        /// <summary>
        /// Prefix on TitleManager.loadGame (the LoadScene(2) after DismissTitle): any game a guest starts, however it
        /// was started, gets an isolated world.
        /// </summary>
        public static void LoadGamePrefix()
        {
            if (SaveGuard.GuestSessionActive() || SaveGuard.NoSave || SaveGuard.VersusSession())
                GameBridge.ApplyIsolation("loadGame while " + (SaveGuard.NoSave ? "-mp-nosave" : SaveGuard.VersusSession() ? "a versus race" : "guest"));
        }
    }
}
