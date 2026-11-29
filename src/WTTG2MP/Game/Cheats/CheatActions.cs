using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Cheats
{
    /// <summary>
    /// What each cheat does in the host's world (decisions "Cheats"), always through the game's own managers and their own
    /// gates, so the game's state and its save stay what the game itself would have made of it, and the M2/M4 mirror and
    /// the PC state carry the result to the guest. Host or single player only; never called in a mirror world.
    /// "No threats" freezes the threat timers by moving their start stamps along with the clock every frame (nothing is
    /// skipped, so nothing fires late when it ends) and lets the few event-driven rolls fail while it is on.
    /// </summary>
    internal static class CheatActions
    {
        static readonly AccessTools.FieldRef<HitManManager, float> HitmanStamp = AccessTools.FieldRefAccess<HitManManager, float>("fireTimeStamp");
        static readonly AccessTools.FieldRef<HitManManager, float> HitmanWindow = AccessTools.FieldRefAccess<HitManManager, float>("fireWindow");
        static readonly AccessTools.FieldRef<CultManager, float> CultStamp = AccessTools.FieldRefAccess<CultManager, float>("normalSpawnTimeStamp");
        static readonly AccessTools.FieldRef<CultManager, float> CultWindow = AccessTools.FieldRefAccess<CultManager, float>("normalSpawnFireWindow");
        static readonly AccessTools.FieldRef<PoliceManager, float> PoliceStamp = AccessTools.FieldRefAccess<PoliceManager, float>("triggerTimeStamp");
        static readonly AccessTools.FieldRef<PoliceManager, float> PoliceWindow = AccessTools.FieldRefAccess<PoliceManager, float>("triggerTimeWindow");
        static readonly AccessTools.FieldRef<PoliceManager, bool> PoliceTraceOn = AccessTools.FieldRefAccess<PoliceManager, bool>("triggerActive");
        static readonly AccessTools.FieldRef<PoliceManager, bool> PoliceThreats = AccessTools.FieldRefAccess<PoliceManager, bool>("threatsActive");
        static readonly AccessTools.FieldRef<PoliceManager, WifiNetworkDefinition> PoliceNetwork = AccessTools.FieldRefAccess<PoliceManager, WifiNetworkDefinition>("currentActiveWifiNetwork");
        static readonly AccessTools.FieldRef<PowerBehaviour, float> PowerStamp = AccessTools.FieldRefAccess<PowerBehaviour, float>("fireWindowTimeStamp");
        static readonly AccessTools.FieldRef<PowerBehaviour, float> PowerWindow = AccessTools.FieldRefAccess<PowerBehaviour, float>("fireWindow");
        static readonly AccessTools.FieldRef<HackerManager, float> HackStamp = AccessTools.FieldRefAccess<HackerManager, float>("fireWindowTimeStamp");
        static readonly AccessTools.FieldRef<HackerManager, float> HackWindow = AccessTools.FieldRefAccess<HackerManager, float>("fireWindow");
        static readonly AccessTools.FieldRef<HackerManager, float> HackFrozen = AccessTools.FieldRefAccess<HackerManager, float>("freezeAddTime");
        static readonly AccessTools.FieldRef<HackerManager, bool> HackWindowOn = AccessTools.FieldRefAccess<HackerManager, bool>("fireWindowActive");
        static readonly AccessTools.FieldRef<DollMakerManager, float> DollStamp = AccessTools.FieldRefAccess<DollMakerManager, float>("delayTimeStamp");
        static readonly AccessTools.FieldRef<DollMakerManager, float> DollWindow = AccessTools.FieldRefAccess<DollMakerManager, float>("delayWindow");
        static readonly AccessTools.FieldRef<DollMakerManager, float> MarkerStamp = AccessTools.FieldRefAccess<DollMakerManager, float>("markerTimeStamp");
        static readonly AccessTools.FieldRef<DollMakerManager, float> MarkerWindow = AccessTools.FieldRefAccess<DollMakerManager, float>("markerWindow");
        static readonly AccessTools.FieldRef<DollMakerManager, bool> DollDelayOn = AccessTools.FieldRefAccess<DollMakerManager, bool>("delayActive");
        static readonly AccessTools.FieldRef<DollMakerManager, bool> DollReleased = AccessTools.FieldRefAccess<DollMakerManager, bool>("dollMakerReleased");
        static readonly AccessTools.FieldRef<DollMakerManager, bool> DollActivated = AccessTools.FieldRefAccess<DollMakerManager, bool>("dollMakerActivated");
        static readonly AccessTools.FieldRef<DollMakerManager, DollMakerData> DollData = AccessTools.FieldRefAccess<DollMakerManager, DollMakerData>("myDollMakerData");
        static readonly AccessTools.FieldRef<BreatherManager, bool> BreatherThreats = AccessTools.FieldRefAccess<BreatherManager, bool>("threatsActive");
        static readonly AccessTools.FieldRef<BreatherManager, bool> BreatherFirstProduct = AccessTools.FieldRefAccess<BreatherManager, bool>("firstProductWasPickedUp");
        static readonly AccessTools.FieldRef<StageManager, bool> StageThreats = AccessTools.FieldRefAccess<StageManager, bool>("threatsActivated");
        static readonly AccessTools.FieldRef<TimeKeeper, int> ClockHour = AccessTools.FieldRefAccess<TimeKeeper, int>("gameHour");
        static readonly AccessTools.FieldRef<TimeKeeper, int> ClockMin = AccessTools.FieldRefAccess<TimeKeeper, int>("gameMin");
        static readonly AccessTools.FieldRef<TimeKeeper, float> ClockStamp = AccessTools.FieldRefAccess<TimeKeeper, float>("curTimeStamp");
        static readonly AccessTools.FieldRef<TimeKeeper, TimeData> ClockData = AccessTools.FieldRefAccess<TimeKeeper, TimeData>("myTimeData");
        static readonly AccessTools.FieldRef<TheCloud, List<string>> Keys = AccessTools.FieldRefAccess<TheCloud, List<string>>("keys");
        static readonly FieldInfo TextDocIcons = AccessTools.Field(typeof(TextDocManager), "currentTextDocIcons");

        /// <summary>The last minute of the night: 4 AM (hour 16) ends it with "TIMES UP!", so a skip stops at 3:59 AM.</summary>
        const int LastMinute = 15 * 60 + 59;

        /// <summary>A new world (or the end of one): forget an armed breather and a hitman or cult visit we armed (review L-3).</summary>
        public static void Reset()
        {
            CheatPatches.Reset();
            Escalation.Reset();
        }

        /// <summary>The night's threats have begun (StageManager's own flag; in 1337 mode the game raises the event without it).</summary>
        public static bool ThreatsActive()
        {
            if (GameManager.StageManager != null && StageThreats(GameManager.StageManager)) return true;
            PoliceManager pm = EnemyManager.PoliceManager;
            return pm != null && PoliceThreats(pm);
        }

        /// <summary>The doll maker can still come this run (the cheat's and the director's gate).</summary>
        public static bool DollMakerAvailable()
        {
            DollMakerManager dm = EnemyManager.DollMakerManager;
            DollMakerData data = dm != null ? DollData(dm) : null;
            if (dm == null || data == null) return false;
            return !(data.IsSatisfied || DollActivated(dm) || data.IsActivated || (DollReleased(dm) && !DollDelayOn(dm)));
        }

        /// <summary>
        /// The hacker opened the Doll Maker's site: the page's event released him (DollMakerManager.ReleaseTheDollMaker, which
        /// also began the night's threats); a loaded game restores the flag from his data. The director's card needs it (L-4).
        /// </summary>
        public static bool DollMakerReleased()
        {
            DollMakerManager dm = EnemyManager.DollMakerManager;
            return dm != null && DollReleased(dm);
        }

        /// <summary>The director's "Doll maker" card: only a released doll maker comes sooner; the card never releases him.</summary>
        public static bool DollMakerCard(out string detail)
        {
            if (!DollMakerReleased())
            {
                detail = "the hacker has not visited the Doll Maker's site";
                return false;
            }
            return DollMaker(out detail);
        }

        /// <summary>The police trace's seconds left; false when no trace runs (offline, before the night's threats).</summary>
        public static bool TraceLeft(out double left)
        {
            left = 0;
            PoliceManager pm = EnemyManager.PoliceManager;
            if (pm == null || !PoliceThreats(pm) || !PoliceTraceOn(pm) || PoliceNetwork(pm) == null) return false;
            left = PoliceWindow(pm) - (Time.time - PoliceStamp(pm));
            return true;
        }

        /// <summary>The breather's first delivery was picked up (his rolls need it).</summary>
        public static bool BreatherFirstDelivery()
        {
            BreatherManager bm = EnemyManager.BreatherManager;
            return bm != null && BreatherFirstProduct(bm);
        }

        public static bool Run(CheatId id, int amount, out string detail)
        {
            detail = null;
            switch (id)
            {
                case CheatId.AddCoins:
                    CurrencyManager.AddCurrency(amount);
                    detail = "now " + Coins();
                    return true;
                case CheatId.RemoveCoins:
                    CurrencyManager.RemoveCurrency(amount); // the game's own removal never goes below 0
                    detail = "now " + Coins();
                    return true;
                case CheatId.Hitman: return Escalation.SendHitmanNow(out detail);
                case CheatId.Cult: return Cult(out detail);
                case CheatId.PoliceTrace: return PoliceTrace(out detail);
                case CheatId.PoliceWarning: return PoliceWarning(out detail);
                case CheatId.Blackout:
                    EnvironmentManager.PowerBehaviour.ForcePowerOff();
                    OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour) = false; // no second cut while off (review M3-4)
                    return EnvironmentManager.PowerState == POWER_STATE.OFF;
                case CheatId.BreakerOn:
                    EnvironmentManager.PowerBehaviour.SwitchPowerOn();
                    return EnvironmentManager.PowerState == POWER_STATE.ON;
                case CheatId.DollMaker: return DollMaker(out detail);
                case CheatId.Breather: return Breather(out detail);
                case CheatId.HackAttack: return Hack(out detail);
                case CheatId.Virus:
                    if (VirusManager.Ins == null)
                    {
                        detail = "no virus manager";
                        return false;
                    }
                    VirusManager.Ins.ForceVirus();
                    return true;
                case CheatId.SkipTime: return SkipTime(amount, out detail);
                case CheatId.FreeItem: return FreeItem(amount, out detail);
                case CheatId.RevealKey: return RevealKey(out detail);
            }
            detail = "not a game cheat";
            return false;
        }

        static string Coins()
        {
            return CurrencyManager.CurrentCurrency.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " DOS";
        }

        // ---------------------------------------------------------------- threats

        static bool Cult(out string detail)
        {
            ThreatGates g = Escalation.ReadGates();
            if (!g.CultSpawnHere)
            {
                detail = "the cult has no spawn where the hacker is (" + StateManager.PlayerLocation + ")";
                return false;
            }
            CheatPatches.Forcing = true;
            try
            {
                return Escalation.Fire(EscalationThreat.Cult, out detail);
            }
            finally
            {
                CheatPatches.Forcing = false;
            }
        }

        /// <summary>The trace jumps to 60 s left; the game's own Update then warns (with the scanner) and rolls at 0.</summary>
        static bool PoliceTrace(out string detail)
        {
            detail = null;
            PoliceManager pm = EnemyManager.PoliceManager;
            if (pm == null || !PoliceThreats(pm))
            {
                detail = "the trace has not begun (the night's threats)";
                return false;
            }
            if (!PoliceTraceOn(pm) || PoliceNetwork(pm) == null)
            {
                detail = "the hacker is not online, so there is no trace";
                return false;
            }
            float left = PoliceWindow(pm) - (Time.time - PoliceStamp(pm));
            if (left <= CheatTable.TraceSecondsLeft)
            {
                detail = "already at " + Mathf.CeilToInt(Mathf.Max(0f, left)) + " s";
                return false;
            }
            PoliceStamp(pm) = Time.time - (PoliceWindow(pm) - CheatTable.TraceSecondsLeft);
            detail = PoliceNetwork(pm).networkName + (CheatCenter.NoThreats ? ", held while no threats is on" : "");
            return true;
        }

        /// <summary>
        /// Mode D's police card (owner answer 10 Nov 2026, review M8 H-2): the tip-off needs a trace the game runs now; the trace
        /// time is not touched (the versus side raises the roll's chance while the engine holds the tip-off).
        /// </summary>
        public static bool PoliceTipOffCheck(out string detail)
        {
            detail = null;
            PoliceManager pm = EnemyManager.PoliceManager;
            if (pm == null || !PoliceThreats(pm))
            {
                detail = "the trace has not begun (the night's threats)";
                return false;
            }
            if (!PoliceTraceOn(pm) || PoliceNetwork(pm) == null)
            {
                detail = "the hacker is not online, so there is no trace";
                return false;
            }
            detail = "the police were tipped off"; // no network name or time: the attacker learns nothing of the rival's world
            return true;
        }

        /// <summary>The scanner's warning, raised the way the trace raises it (the game's private triggerWarning).</summary>
        static bool PoliceWarning(out string detail)
        {
            detail = null;
            if (InventoryManager.GetProductCount(HARDWARE_PRODUCTS.POLICE_SCANNER) <= 0)
            {
                detail = "the hacker has no police scanner";
                return false;
            }
            AccessTools.Method(typeof(PoliceManager), "triggerWarning").Invoke(EnemyManager.PoliceManager, null);
            return true;
        }

        /// <summary>
        /// Releases the doll maker (the game's own public entry; it also begins the night's threats) and sends him at once
        /// through his private spawn, which keeps the game's gates. Only before his marker quest began.
        /// </summary>
        static bool DollMaker(out string detail)
        {
            detail = null;
            DollMakerManager dm = EnemyManager.DollMakerManager;
            DollMakerData data = dm != null ? DollData(dm) : null;
            if (dm == null || data == null)
            {
                detail = "no doll maker in this world";
                return false;
            }
            // Once his release window has fired he came (or is waiting for the PC): his door visit and marker phase run
            // without the mutex for a while, and a second door visit then would overlap the marker timer.
            if (data.IsSatisfied || DollActivated(dm) || data.IsActivated || (DollReleased(dm) && !DollDelayOn(dm)))
            {
                detail = data.IsSatisfied ? "he is satisfied for this run" : "he already came this run (his marker quest runs)";
                return false;
            }
            if (!DollReleased(dm)) dm.ReleaseTheDollMaker();
            DollDelayOn(dm) = false;
            AccessTools.Method(typeof(DollMakerManager), "triggerDollMakerSpawn").Invoke(dm, null);
            bool ok = EnemyManager.State == ENEMY_STATE.DOLL_MAKER;
            if (!ok && DollDelayOn(dm))
            {
                // the game refused the spawn (mutex or power changed) and queued him itself: he still comes (review L-6)
                detail = "he is queued: 30 s";
                return true;
            }
            detail = ok ? (StateManager.PlayerState == PLAYER_STATE.COMPUTER ? "at the door" : "at the door once the hacker sits at the PC") : "the game held him back";
            return ok;
        }

        static bool Breather(out string detail)
        {
            detail = null;
            BreatherManager bm = EnemyManager.BreatherManager;
            if (bm == null || !BreatherThreats(bm))
            {
                detail = "his rolls have not begun (the night's threats)";
                return false;
            }
            if (!BreatherFirstProduct(bm))
            {
                detail = "he only comes after the first delivery was picked up";
                return false;
            }
            CheatPatches.BreatherArmed = true;
            detail = "he wins his roll on the next dead drop visit";
            return true;
        }

        /// <summary>A hacker attack now, through the game's private triggerHack (it keeps its gates and the VPN's roll).</summary>
        static bool Hack(out string detail)
        {
            detail = null;
            HackerManager hm = GameManager.HackerManager;
            if (hm == null || !hm.OpenForHacks)
            {
                detail = "hacks have not begun (the night's threats)";
                return false;
            }
            if (!Escalation.ReadGates().Online)
            {
                detail = "the hacker is offline (the game's hack timer stands still offline)";
                return false;
            }
            HackWindowOn(hm) = false; // as the game's Update does before it calls triggerHack
            AccessTools.Method(typeof(HackerManager), "triggerHack").Invoke(hm, null);
            detail = StateManager.BeingHacked ? "the hack is on" : "the VPN blocked it";
            return true;
        }

        // ---------------------------------------------------------------- time, items, keys

        /// <summary>
        /// Moves the clock forward like the game's own minute tick (fields, saved TimeData, the clocks' event), never past
        /// 3:59 AM. The game's other timers run on real time and do not care; timed sites read the new minute.
        /// </summary>
        static bool SkipTime(int minutes, out string detail)
        {
            TimeKeeper tk = GameManager.TimeKeeper;
            if (tk == null)
            {
                detail = "no clock";
                return false;
            }
            int now = ClockHour(tk) * 60 + ClockMin(tk);
            if (now >= LastMinute)
            {
                detail = "it is 3:59 AM; 4 AM would end the night";
                return false;
            }
            int to = Math.Min(LastMinute, now + minutes);
            ClockHour(tk) = to / 60;
            ClockMin(tk) = to % 60;
            ClockStamp(tk) = Time.time;
            TimeData td = ClockData(tk);
            if (td != null)
            {
                td.GameHour = ClockHour(tk);
                td.GameMin = ClockMin(tk);
                DataManager.Save(td);
            }
            string shown = tk.GetCurrentTimeString();
            tk.UpdateClockEvents.Execute(shown);
            detail = "now " + shown + (to - now < minutes ? ", stopped before 4 AM" : "");
            return true;
        }

        /// <summary>The drone delivers the product as after a purchase (ShipProduct with the shipped flag, as the shop's timer does).</summary>
        static bool FreeItem(int product, out string detail)
        {
            detail = null;
            ProductsManager pm = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.ProductsManager : null;
            ShadowMarketProductDefinition def = null;
            if (pm != null && pm.ShadowMarketProducts != null)
                foreach (ShadowMarketProductDefinition d in pm.ShadowMarketProducts)
                    if (d != null && (int)d.productID == product) def = d;
            if (def == null)
            {
                detail = "the shop does not sell it";
                return false;
            }
            if (def.productOwned)
            {
                detail = "already owned";
                return false;
            }
            if (def.productIsShipped || def.productIsPending)
            {
                detail = "one is already on its way";
                return false;
            }
            if (def.productRequiresOtherProduct && def.productToOwn != null && !def.productToOwn.productOwned)
            {
                detail = "needs the " + def.productToOwn.productName + " first";
                return false;
            }
            if (def.productHasLimitPurchases && InventoryManager.GetProductCount(def.productID) >= def.productMaxPurchaseAmount)
            {
                detail = "out of stock";
                return false;
            }
            def.productIsPending = false;
            def.productIsShipped = true;
            pm.ShipProduct(def);
            // an open shop page refreshes its buttons the game's way, so the item reads "shipped" and cannot be bought twice
            foreach (ShadowProductObject o in UnityEngine.Object.FindObjectsOfType<ShadowProductObject>()) o.RefreshMe();
            detail = "the drone is on its way";
            return true;
        }

        /// <summary>The first key file the PC's desktop lacks, made as a key site's click-to-file makes it.</summary>
        static bool RevealKey(out string detail)
        {
            detail = null;
            TheCloud cloud = GameManager.TheCloud;
            TextDocManager docs = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.TextDocManager : null;
            List<string> keys = cloud != null ? Keys(cloud) : null;
            IDictionary icons = docs != null ? TextDocIcons.GetValue(docs) as IDictionary : null;
            if (keys == null || keys.Count == 0 || icons == null)
            {
                detail = "no keys in this world";
                return false;
            }
            for (int n = 1; n <= keys.Count; n++)
            {
                string name = "Key" + n + ".txt";
                // a key the hacker already saw (on its site) is skipped too: the cheat gives a new key, counted as found by KeyWatch
                if (icons.Contains(name.GetHashCode()) || KeyWatch.Tally.Has(n)) continue;
                docs.CreateTextDoc(name, n + " - " + keys[n - 1]);
                KeyWatch.Quiet = true; // the cheat's own sound is not a click on the page the browser shows
                try
                {
                    if (LookUp.SoundLookUp != null && GameManager.AudioSlinger != null) GameManager.AudioSlinger.PlaySound(LookUp.SoundLookUp.KeyFound);
                }
                finally
                {
                    KeyWatch.Quiet = false;
                }
                detail = name;
                return true;
            }
            detail = "every key is already found";
            return false;
        }

        // ---------------------------------------------------------------- no threats

        /// <summary>A held timer keeps at least this much of its window (a frame hitch can never carry it over the edge).</summary>
        const float HoldMargin = 3f;

        /// <summary>
        /// Every frame while "no threats" is on: the threat timers' start stamps move with the clock, so their elapsed time
        /// stands still (hitman, cult, police trace, random blackout, hacker attack, the doll maker's release delay and his
        /// marker timer). Mode B's hold leaves the doll maker's marker timer alone (he only comes when the director sent him, and
        /// his quest must end) and the police trace (the game's own trace runs as in single player: owner answer 7 Nov 2026,
        /// decisions R106); only "no threats" holds the trace.
        /// Our update may run after the managers' in a frame, so a timer also keeps at least
        /// <see cref="HoldMargin"/> seconds of its window: one that was nearly due waits those seconds once it runs again.
        /// </summary>
        public static void HoldTimers(bool holdMarker, bool holdTrace)
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            HitManManager hm = EnemyManager.HitManManager;
            if (hm != null) HitmanStamp(hm) = Hold(HitmanStamp(hm), HitmanWindow(hm), 0f, dt);
            CultManager cm = EnemyManager.CultManager;
            if (cm != null) CultStamp(cm) = Hold(CultStamp(cm), CultWindow(cm), 0f, dt);
            PoliceManager pm = EnemyManager.PoliceManager;
            if (pm != null && holdTrace) PoliceStamp(pm) = Hold(PoliceStamp(pm), PoliceWindow(pm), 0f, dt);
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            if (pb != null) PowerStamp(pb) = Hold(PowerStamp(pb), PowerWindow(pb), 0f, dt);
            HackerManager hk = GameManager.HackerManager;
            // the game freezes its own hack timer while offline or paused (fireWindowActive false, freezeAddTime on return),
            // so holding it then too would count that time twice (review L-2)
            if (hk != null && HackWindowOn(hk)) HackStamp(hk) = Hold(HackStamp(hk), HackWindow(hk), HackFrozen(hk), dt);
            DollMakerManager dm = EnemyManager.DollMakerManager;
            if (dm != null)
            {
                DollStamp(dm) = Hold(DollStamp(dm), DollWindow(dm), 0f, dt);
                if (holdMarker) MarkerStamp(dm) = Hold(MarkerStamp(dm), MarkerWindow(dm), 0f, dt);
            }
        }

        /// <summary>
        /// Mode D (owner answer Q4: the game's own threats a bit less often): every frame, the same timers as <see cref="HoldTimers"/>
        /// (hitman, cult, random blackout, hacker attack, the doll maker's release delay; not his marker and not the police trace) run at
        /// <paramref name="rate"/> of their speed, so each wait is stretched by 1 / rate (70 % -> x1.43). 1 = single player, 0 = they stand.
        /// </summary>
        public static void SlowTimers(float rate)
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || rate >= 1f) return;
            float push = dt * (1f - Mathf.Clamp01(rate));
            HitManManager hm = EnemyManager.HitManManager;
            if (hm != null) HitmanStamp(hm) += push;
            CultManager cm = EnemyManager.CultManager;
            if (cm != null) CultStamp(cm) += push;
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            if (pb != null) PowerStamp(pb) += push;
            HackerManager hk = GameManager.HackerManager;
            if (hk != null && HackWindowOn(hk)) HackStamp(hk) += push;
            DollMakerManager dm = EnemyManager.DollMakerManager;
            if (dm != null) DollStamp(dm) += push;
        }

        /// <summary>The stamp moved on with the clock, and kept at least the margin short of the window.</summary>
        static float Hold(float stamp, float window, float extra, float dt)
        {
            stamp += dt;
            float most = Mathf.Max(0f, window - HoldMargin);
            if (Time.time - extra - stamp > most) stamp = Time.time - extra - most;
            return stamp;
        }

        public static void NoThreatsChanged(bool on)
        {
            MpLog.Info("cheats: no threats " + (on ? "on: the threat timers stand still" : "off: the threat timers run on from where they stood"));
        }
    }
}
