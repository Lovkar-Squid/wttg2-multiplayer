using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// Host side of the operator intel: reads the hacker's PC from the host's own game every frame (no patches, like the
    /// world and the actors): the browser's address and the site the game resolved it to, the timed deep-web sites with
    /// the game clock, the wifi network and the police trace's countdown, keys and coins. <see cref="OperatorHost"/> sends
    /// it through a <see cref="PcStateSender"/> (on change, countdowns once a second).
    /// </summary>
    internal sealed class PcIntelHost
    {
        static readonly AccessTools.FieldRef<AnnBehaviour, string> LastUrl = AccessTools.FieldRefAccess<AnnBehaviour, string>("lastURL");
        static readonly AccessTools.FieldRef<WindowBehaviour, bool> Minimized = AccessTools.FieldRefAccess<WindowBehaviour, bool>("IAmMinned");
        static readonly AccessTools.FieldRef<TheCloud, WebSiteDefinition> CurrentSite = AccessTools.FieldRefAccess<TheCloud, WebSiteDefinition>("curWebsiteDef");
        static readonly AccessTools.FieldRef<TheCloud, WebPageDefinition> CurrentPage = AccessTools.FieldRefAccess<TheCloud, WebPageDefinition>("curWebPageDef");
        static readonly AccessTools.FieldRef<TheCloud, List<WebSiteDefinition>> Websites = AccessTools.FieldRefAccess<TheCloud, List<WebSiteDefinition>>("Websites");
        static readonly AccessTools.FieldRef<TimeKeeper, float> SecondsToMin = AccessTools.FieldRefAccess<TimeKeeper, float>("secondsToMin");
        static readonly AccessTools.FieldRef<TimeKeeper, float> MinuteStamp = AccessTools.FieldRefAccess<TimeKeeper, float>("curTimeStamp");
        static readonly AccessTools.FieldRef<PoliceManager, bool> ThreatsActive = AccessTools.FieldRefAccess<PoliceManager, bool>("threatsActive");
        static readonly AccessTools.FieldRef<PoliceManager, bool> TriggerActive = AccessTools.FieldRefAccess<PoliceManager, bool>("triggerActive");
        static readonly AccessTools.FieldRef<PoliceManager, float> TriggerWindow = AccessTools.FieldRefAccess<PoliceManager, float>("triggerTimeWindow");
        static readonly AccessTools.FieldRef<PoliceManager, float> TriggerStamp = AccessTools.FieldRefAccess<PoliceManager, float>("triggerTimeStamp");
        static readonly AccessTools.FieldRef<PoliceManager, WifiNetworkDefinition> TraceNetwork = AccessTools.FieldRefAccess<PoliceManager, WifiNetworkDefinition>("currentActiveWifiNetwork");
        static readonly AccessTools.FieldRef<PoliceManager, Dictionary<WifiNetworkDefinition, HotWifiNetwork>> HotNetworks =
            AccessTools.FieldRefAccess<PoliceManager, Dictionary<WifiNetworkDefinition, HotWifiNetwork>>("hotNetworks");

        /// <summary>The sites list is read again this often (a site's "visited" flag can change).</summary>
        const float SitesEvery = 1f;

        readonly PcState state = new PcState();
        readonly PcStateSender sender = new PcStateSender();
        string lastUrl = "";
        float urlSince;
        ushort visitSeq;
        float sitesReadAt = -100f;
        bool keysSeeded;
        int readErrors;

        public PcState State { get { return state; } }
        public int Sent { get { return sender.Sent; } }

        /// <summary>The guest's world is live (also after a resume): send the whole state again.</summary>
        public void OnGuestReady() { sender.RequestFull(); }

        /// <summary>The host's world ended: start from scratch in the next one.</summary>
        public void Reset()
        {
            sender.Reset();
            state.CopyFrom(new PcState());
            lastUrl = "";
            visitSeq = 0;
            sitesReadAt = -100f;
            keysSeeded = false;
            KeyWatch.Reset();
        }

        public void Update(MpSession s, bool send)
        {
            try
            {
                Read();
            }
            catch (Exception e)
            {
                // Reading must never break the host's frame; a game update that moves a member shows in the hook audit.
                if (readErrors++ < 5) MpLog.Warn("operator intel: could not read the hacker's PC: " + e.Message);
                return;
            }
            if (send) sender.Update(state, MpSession.Now, m => s.Host.Send(m));
        }

        void Read()
        {
            ReadClock();
            ReadBrowser();
            if (Time.realtimeSinceStartup - sitesReadAt >= SitesEvery) ReadSites();
            ReadWifi();
            if (!keysSeeded) keysSeeded = KeyWatch.TrySeed();
            state.KeysFound = (byte)KeyWatch.Tally.Found;
            state.KeySites = (byte)KeyWatch.Tally.SitesVisited;
            state.Coins = CurrencyManager.CurrentCurrency;
        }

        void ReadClock()
        {
            TimeKeeper tk = GameManager.TimeKeeper;
            if (tk == null) return;
            state.Hour = (byte)Mathf.Clamp(tk.GetCurrentGameHour(), 0, 24);
            state.Minute = (byte)Mathf.Clamp(tk.GetCurrentGameMin(), 0, 59);
            float spm = SecondsToMin(tk);
            state.SecondsPerMinute = Mathf.Clamp(spm, 1f, 600f);
            state.IntoMinute = Mathf.Clamp(Time.time - MinuteStamp(tk), 0f, state.SecondsPerMinute);
        }

        void ReadBrowser()
        {
            state.PcOn = ComputerPowerHook.Ins != null && ComputerPowerHook.Ins.PowerOn;
            AnnBehaviour ann = GameManager.BehaviourManager != null ? GameManager.BehaviourManager.AnnBehaviour : null;
            TheCloud cloud = GameManager.TheCloud;
            if (ann == null || cloud == null) return;
            state.BrowserOpen = ann.Window != null && ann.Window.activeSelf;
            state.BrowserMinimized = state.BrowserOpen && Minimized(ann);
            string url = LastUrl(ann) ?? "";
            if (url != lastUrl)
            {
                // GotoURL sets the address and resolves it in the same call, so the site the game picked is known now.
                lastUrl = url;
                urlSince = Time.time;
                state.Url = url;
                state.SinceHour = state.Hour;
                state.SinceMinute = state.Minute;
                WebSiteDefinition site = CurrentSite(cloud);
                WebPageDefinition page = CurrentPage(cloud);
                string ignored;
                state.PageFound = site != null || (url.Length > 0 && cloud.SoftValidateURL(out ignored, url));
                state.Title = TitleOf(site, page, url);
                if (url.Length > 0)
                {
                    visitSeq++;
                    if (visitSeq == 0) visitSeq = 1;
                    state.AddVisit(new SiteVisit { Seq = visitSeq, Hour = state.Hour, Minute = state.Minute, Url = url, Title = state.Title, Found = state.PageFound });
                    MpLog.Info("operator intel: the hacker opened '" + url + "' (" + (state.PageFound ? state.Title : "not found") + ")");
                }
            }
            state.OpenSeconds = url.Length > 0 ? Mathf.Max(0, (int)(Time.time - urlSince)) : 0;
        }

        static string TitleOf(WebSiteDefinition site, WebPageDefinition page, string url)
        {
            if (site == null) return "";
            string t = site.PageTitle ?? "";
            if (page != null && site.HomePage != page && !string.IsNullOrEmpty(page.PageName)) t += " / " + page.PageName;
            return t;
        }

        void ReadSites()
        {
            sitesReadAt = Time.realtimeSinceStartup;
            TheCloud cloud = GameManager.TheCloud;
            List<WebSiteDefinition> all = cloud != null ? Websites(cloud) : null;
            state.Sites.Clear();
            if (all == null) return;
            int keySites = 0;
            foreach (WebSiteDefinition d in all)
            {
                // a tapped site opened once: the game's own key event fired then (the first visit), before any key was shown
                if (d != null && d.IsTapped && d.WasVisted) keySites++;
                if (d == null || !d.HasWindow || state.Sites.Count >= PcState.MaxSites) continue;
                state.Sites.Add(new SiteInfo
                {
                    Title = d.PageTitle ?? "",
                    Url = (d.PageURL ?? "") + ".ann",
                    Window = (SiteWindow)(byte)d.WindowTime,
                    Visited = d.WasVisted,
                });
            }
            KeyWatch.Tally.SitesVisited = keySites;
        }

        void ReadWifi()
        {
            WifiManager wm = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.WifiManager : null;
            PoliceManager pm = EnemyManager.PoliceManager;
            WifiNetworkDefinition net = null;
            state.Online = wm != null && wm.GetCurrentConnectedNetwork(out net) && net != null;
            state.Network = state.Online ? net.networkName ?? "" : "";
            state.Bars = (byte)(state.Online ? Mathf.Clamp(net.networkStrength + InventoryManager.GetWifiBoostLevel(), 0, 3) : 0);
            state.HotNetwork = "";
            state.HotSecondsLeft = 0;
            state.HotExpiresIn = 0;
            if (pm == null)
            {
                state.Trace = TraceStatus.Offline;
                return;
            }
            WifiNetworkDefinition traced = TraceNetwork(pm);
            WifiNetworkDefinition rated = state.Online ? net : traced;
            if (rated != null)
            {
                float full = rated.networkTrackRate * (DataManager.LeetMode ? 0.7f : 1f);
                state.TraceFullSeconds = Mathf.Max(0, Mathf.CeilToInt(full));
                state.TraceChance = (byte)Mathf.Clamp(Mathf.RoundToInt(rated.networkTrackProbability * 100f), 0, 100);
            }
            if (EnemyManager.State == ENEMY_STATE.POILCE)
            {
                state.Trace = TraceStatus.Raid;
                state.TraceSecondsLeft = 0;
                return;
            }
            if (!state.Online)
            {
                state.Trace = TraceStatus.Offline;
                state.TraceSecondsLeft = 0;
                HotWifiNetwork hot;
                Dictionary<WifiNetworkDefinition, HotWifiNetwork> hots = HotNetworks(pm);
                if (traced != null && hots != null && hots.TryGetValue(traced, out hot))
                {
                    state.HotNetwork = traced.networkName ?? "";
                    state.HotSecondsLeft = Mathf.Max(0, Mathf.CeilToInt(hot.TimeLeft));
                    state.HotExpiresIn = Mathf.Max(0, Mathf.CeilToInt(hot.HotTime - (Time.time - hot.TimeStamp)));
                }
                return;
            }
            float window = TriggerWindow(pm);
            if (!ThreatsActive(pm))
            {
                // The game's timer stands still until the threats begin, then it restarts with the whole window.
                state.Trace = TraceStatus.Waiting;
                state.TraceSecondsLeft = Mathf.Max(0, Mathf.CeilToInt(window));
                return;
            }
            state.Trace = TraceStatus.Running;
            float left = TriggerActive(pm) ? window - (Time.time - TriggerStamp(pm)) : 0f;
            state.TraceSecondsLeft = Mathf.Max(0, Mathf.CeilToInt(left));
        }
    }
}
