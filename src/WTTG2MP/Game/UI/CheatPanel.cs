using System.Globalization;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// The cheat window ("Cheats.exe", F9 by default) for the player with a body: the hacker (host), the ghost-test guest and
    /// the single player. The operator has the same controls in the console's CHEATS tab (F9 shows that tab). While the window
    /// is open in a game world the player's controls are locked and the cursor is free, as with the F8 menu.
    /// </summary>
    internal sealed class CheatPanel
    {
        const float WinW = 520f;

        readonly MpConfig cfg;
        readonly CheatCenter cheats;
        RectTransform layer;
        UWindow win;
        CheatView view;
        bool open;
        int lastThreat = -1;
        float nextRefresh;

        public CheatPanel(MpConfig cfg, CheatCenter cheats)
        {
            this.cfg = cfg;
            this.cheats = cheats;
        }

        public bool Open { get { return open; } }

        /// <summary>The operator: F9 shows the console's cheats tab instead of this window.</summary>
        public System.Action OperatorKey;

        public void Update()
        {
            bool live = GameBridge.Phase == GamePhase.Live;
            if (live && !UiRoot.Typing && Input.GetKeyDown(cfg.CheatsKey.Value))
            {
                if (Plugin.Instance.OperatorGuest.Engaged)
                {
                    if (OperatorKey != null) OperatorKey();
                }
                else open = !open;
            }
            if (!live || Plugin.Instance.OperatorGuest.Engaged) open = false;
            // A threat, its end or a hack may take the player's controls and camera; the window closes on every change so its
            // lock (restored when the last mod window closes) never undoes a lock the game took meanwhile.
            int threat = live ? ThreatState() : -1;
            if (open && threat != lastThreat && lastThreat >= 0 && threat >= 0)
            {
                open = false;
                MpLog.Info("cheat window closed: the threat state changed");
            }
            lastThreat = threat;
            GameLock.Hold(this, open);
        }

        public void Toggle(bool on) { open = on; }

        /// <summary>The enemy mutex and the hack as one number (-1 when it cannot be read).</summary>
        static int ThreatState()
        {
            try
            {
                return (int)EnemyManager.State * 2 + (StateManager.BeingHacked ? 1 : 0);
            }
            catch (System.Exception)
            {
                return -1;
            }
        }

        public void Tick()
        {
            if (!open)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (win == null) Build();
            if (!layer.gameObject.activeSelf)
            {
                layer.gameObject.SetActive(true);
                nextRefresh = 0f;
            }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            win.SetTitle("Cheats.exe  ·  " + (cheats.Local ? "runs in your game" : "the host runs them") + "   [" + cfg.CheatsKey.Value + "]");
            view.Refresh();
        }

        void Build()
        {
            UiRoot root = UiRoot.Get();
            layer = root.Layer("Cheats", 31);
            float h = Mathf.Min(700f, root.Height - 40f);
            win = new UWindow(layer, "Cheats.exe", UiIcon.Gear, root.Width - WinW - 16f, 16f, WinW, h, () => open = false);
            view = new CheatView(win.Body, WinW - 24f, cheats, Coins);
        }

        static string Coins()
        {
            try
            {
                if (Plugin.Instance.Session.Role == Role.Guest) return null; // the ghost-test guest has no wallet of the host's
                return CurrencyManager.CurrentCurrency.ToString("0.0", CultureInfo.InvariantCulture) + " DOS";
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }
}
