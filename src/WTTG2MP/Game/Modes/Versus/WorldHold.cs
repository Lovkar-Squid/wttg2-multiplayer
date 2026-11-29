using System;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// How a versus world stands still (plan M8 + M9 "A fair start" and "Pause"; decisions R120, R121):
    /// <list type="bullet">
    /// <item><see cref="HoldKind.Start"/>: the start hold and the knock-out's out-time, set inside <c>TheGameIsLive</c>: time scale 0 and
    /// the controls locked (<see cref="GameLock"/>); the loading screen and the intro freeze with the world.</item>
    /// <item><see cref="HoldKind.Remote"/>: the rival's pause: time scale 0 and the game's own <c>GamePaused</c> event (sounds pause, the
    /// desktop's raycasters go off, the controllers lock), with the game's pause menu hidden under the mod's opaque card.</item>
    /// </list>
    /// The game's Esc is blocked while either is on (the plugin's pause gate asks <see cref="Active"/>). Re-asserted every frame.
    /// </summary>
    internal sealed class WorldHold
    {
        public enum HoldKind
        {
            None,
            Start,
            Remote,
        }

        HoldKind kind;

        public HoldKind Kind { get { return kind; } }
        public bool Active { get { return kind != HoldKind.None; } }
        /// <summary>How often the game's pause events were raised for a rival's pause (smoke).</summary>
        public int RemotePauses { get; private set; }

        public void Set(HoldKind k)
        {
            if (k != kind)
            {
                Release();
                Engage(k);
            }
            Reassert();
        }

        void Engage(HoldKind k)
        {
            kind = k;
            if (k == HoldKind.None) return;
            Time.timeScale = 0f;
            if (k == HoldKind.Start)
            {
                GameLock.Hold(this, true);
                MpLog.Info("versus: world held (start or knock-out)");
                return;
            }
            RemotePauses++;
            try
            {
                StateManager.GameState = GAME_STATE.PAUSED;
                Raise("GamePaused");
            }
            catch (Exception e)
            {
                MpLog.Warn("versus: could not raise the game's pause event: " + (e.InnerException ?? e).Message);
            }
            HideMenu();
            MpLog.Info("versus: world held by the rival's pause (the game's pause events, its menu hidden)");
        }

        /// <summary>Lifts whatever hold is on (the world runs again).</summary>
        public void Release()
        {
            HoldKind was = kind;
            kind = HoldKind.None;
            if (was == HoldKind.None) return;
            if (was == HoldKind.Start) GameLock.Hold(this, false);
            if (was == HoldKind.Remote)
            {
                try
                {
                    StateManager.GameState = GAME_STATE.LIVE;
                    Raise("GameUnPaused");
                }
                catch (Exception e)
                {
                    MpLog.Warn("versus: could not raise the game's unpause event: " + (e.InnerException ?? e).Message);
                }
            }
            Time.timeScale = 1f;
            MpLog.Info("versus: world released (" + was + ")");
        }

        /// <summary>Every frame (and in LateUpdate): the time scale stays 0, the lock stays, the game's pause menu stays hidden.</summary>
        public void Reassert()
        {
            if (kind == HoldKind.None) return;
            if (Time.timeScale != 0f) Time.timeScale = 0f;
            if (kind == HoldKind.Start) GameLock.Hold(this, true);
            else HideMenu();
        }

        /// <summary>The world was torn down while held: forget the hold without touching the next world (the scene load reset it).</summary>
        public void Forget()
        {
            if (kind == HoldKind.Start) GameLock.Hold(this, false);
            if (kind != HoldKind.None) Time.timeScale = 1f;
            kind = HoldKind.None;
        }

        static void Raise(string evt)
        {
            PauseManager pm = GameManager.PauseManager;
            if (pm == null) return;
            var d = AccessTools.Field(typeof(PauseManager), evt).GetValue(pm) as PauseManager.PauseEvents;
            if (d != null) d();
        }

        static void HideMenu()
        {
            PauseMenuHook m = PauseMenuHook.Ins;
            if (m == null) return;
            CanvasGroup cg = m.GetComponent<CanvasGroup>();
            if (cg == null) return;
            cg.alpha = 0f;
            cg.blocksRaycasts = false;
            cg.interactable = false;
        }
    }
}
