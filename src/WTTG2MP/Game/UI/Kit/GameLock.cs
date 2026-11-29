using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>
    /// Locks the player's controls and clicks while a mod window is open in a game world (like the game's own pause does) and
    /// frees the cursor. Shared by the windows: the game is locked while at least one holds the lock, and the state saved
    /// when the first one took it comes back when the last one lets go (two windows never restore each other's lock).
    /// </summary>
    internal static class GameLock
    {
        static readonly HashSet<object> holders = new HashSet<object>();
        static readonly List<KeyValuePair<baseController, bool[]>> savedControllers = new List<KeyValuePair<baseController, bool[]>>();
        static bool savedCursorVisible;
        static CursorLockMode savedCursorLock;
        static bool savedInteractionLock;

        public static bool Locked { get { return holders.Count > 0; } }

        /// <summary>Holds (<paramref name="on"/>) or lets go of the lock for <paramref name="owner"/>; call every frame.</summary>
        public static void Hold(object owner, bool on)
        {
            if (on)
            {
                if (holders.Add(owner) && holders.Count == 1) Lock();
            }
            else if (holders.Remove(owner) && holders.Count == 0)
            {
                Unlock();
            }
            if (holders.Count > 0)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        static void Lock()
        {
            savedCursorVisible = Cursor.visible;
            savedCursorLock = Cursor.lockState;
            savedControllers.Clear();
            foreach (baseController c in Object.FindObjectsOfType<baseController>())
            {
                if (!c.Active) continue;
                var t = Traverse.Create(c);
                savedControllers.Add(new KeyValuePair<baseController, bool[]>(c, new[] { t.Field<bool>("lockMouse").Value, t.Field<bool>("lockControl").Value }));
                t.Field<bool>("lockMouse").Value = true;
                t.Field<bool>("lockControl").Value = true;
            }
            InteractionManager im = GameManager.InteractionManager;
            if (im != null)
            {
                var t = Traverse.Create(im).Field<bool>("lockInteraction");
                savedInteractionLock = t.Value;
                t.Value = true;
            }
        }

        static void Unlock()
        {
            foreach (KeyValuePair<baseController, bool[]> kv in savedControllers)
            {
                if (kv.Key == null) continue;
                var t = Traverse.Create(kv.Key);
                t.Field<bool>("lockMouse").Value = kv.Value[0];
                t.Field<bool>("lockControl").Value = kv.Value[1];
            }
            savedControllers.Clear();
            InteractionManager im = GameManager.InteractionManager;
            if (im != null) Traverse.Create(im).Field<bool>("lockInteraction").Value = savedInteractionLock;
            if (GameBridge.Phase == Core.Protocol.GamePhase.Live)
            {
                Cursor.visible = savedCursorVisible;
                Cursor.lockState = savedCursorLock;
            }
        }
    }
}
