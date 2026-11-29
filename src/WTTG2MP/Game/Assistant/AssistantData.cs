using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Assistant;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Assistant
{
    /// <summary>
    /// What the Assistant panel (0.14.0) shows, read from the player's own game every frame while a world of his own is live
    /// (single player or a host: not the guest's mirror of the host's world): the keys the hacker was really shown
    /// (<see cref="KeyWatch.Tally"/>, with the hashes from the world's key list), the sites he opened (the browser's visits and
    /// the game's "was visited" flags), the sites where the game's key cue lit up while he looked at them (only when he owns the
    /// key cue), the wifi network with the police trace (our own <see cref="PcIntelHost"/>, the one the operator console uses)
    /// and the networks he cracked (the game's own list, kept until the game is closed). Nothing is read that the hacker has not
    /// been shown: key hashes only of found keys, passwords only of cracked networks.
    /// </summary>
    internal sealed class AssistantData
    {
        static readonly AccessTools.FieldRef<TheCloud, List<string>> KeyList = AccessTools.FieldRefAccess<TheCloud, List<string>>("keys");
        static readonly AccessTools.FieldRef<TheCloud, WebSiteDefinition> CurrentSite = AccessTools.FieldRefAccess<TheCloud, WebSiteDefinition>("curWebsiteDef");
        static readonly AccessTools.FieldRef<TheCloud, List<WebSiteDefinition>> Websites = AccessTools.FieldRefAccess<TheCloud, List<WebSiteDefinition>>("Websites");
        static readonly AccessTools.FieldRef<SteamSlinger, Dictionary<int, bool>> CrackedMap = AccessTools.FieldRefAccess<SteamSlinger, Dictionary<int, bool>>("crackedWifiNetworks");

        static readonly AccessTools.FieldRef<WifiManager, List<WifiHotspotObject>> HotSpots = AccessTools.FieldRefAccess<WifiManager, List<WifiHotspotObject>>("wifiHotSpots");

        static readonly AccessTools.FieldRef<TenantTrackManager, Dictionary<int, List<TenantData>>> TenantMap =
            AccessTools.FieldRefAccess<TenantTrackManager, Dictionary<int, List<TenantData>>>("tenantData");

        const float SitesEvery = 1f;

        readonly PcIntelHost intel = new PcIntelHost();
        readonly VisitedSites visited = new VisitedSites();
        readonly List<string> cracked = new List<string>();
        List<KeyEntry> keysFound = new List<KeyEntry>();
        string runId = "";
        int keysShown = -1;
        int keysListed = -1;
        ushort lastVisitSeq;
        float sitesAt = -100f;
        bool live;
        int readErrors;
        WifiWorld wifi = new WifiWorld();
        LucasFacts lucas;
        readonly List<TenantFact> tenants = new List<TenantFact>();
        List<Rooms.Volume> roomVolumes;
        skyBreakWEPBehavior wepCracker;
        skyBreakWPABehavior wpaCracker;
        skyBreakWPA2Behavior wpa2Cracker;
        skyBreakBehavior skyBreak;

        public AssistantData()
        {
            GameBridge.PhaseChanged += p => { if (p != GamePhase.Live) EndWorld(); };
        }

        /// <summary>The player's own world is running and read (false on the title screen and in a guest's mirror).</summary>
        public bool Live { get { return live; } }

        /// <summary>Lucas's numbers from the game's own hitman definition (null until read in a world).</summary>
        public LucasFacts Lucas { get { return lucas; } }

        /// <summary>The game's difficulty is 1337 (only meaningful in an own world).</summary>
        public bool Leet
        {
            get
            {
                try { return live && DataManager.LeetMode; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>The building's tenants from the game's own tenant data (<see cref="RefreshTenants"/>).</summary>
        public IList<TenantFact> Tenants { get { return tenants; } }

        /// <summary>The game's wifi networks with their rules (read by <see cref="RefreshWifi"/>; no password unless it was cracked).</summary>
        public WifiWorld Wifi { get { return wifi; } }

        /// <summary>The wifi, trace and clock state (the operator intel's reader, never sent anywhere).</summary>
        public PcState Pc { get { return intel.State; } }

        public IList<KeyEntry> KeysFound { get { return keysFound; } }
        public int KeySitesVisited { get { return KeyWatch.Tally.SitesVisited; } }
        public VisitedSites Visited { get { return visited; } }

        /// <summary>"Network  ·  password: xyz" lines of the networks the hacker cracked (<see cref="RefreshCracked"/>).</summary>
        public IList<string> Cracked { get { return cracked; } }

        /// <summary>A short hash of the world's keys that tells one run from another ("" until the world has its keys).</summary>
        public string RunId { get { return runId; } }

        /// <summary>The hacker owns the shop's key cue (the marks on the sites list only exist with it).</summary>
        public bool OwnsKeyCue
        {
            get
            {
                try { return live && InventoryManager.OwnsKeyCue; }
                catch (Exception) { return false; }
            }
        }

        /// <param name="ownWorld">The process runs its own world (not the guest's mirror).</param>
        public void Update(bool ownWorld)
        {
            bool now = ownWorld && GameBridge.Phase == GamePhase.Live;
            if (!now)
            {
                if (live) EndWorld();
                return;
            }
            live = true;
            try
            {
                intel.Update(null, false);
                ReadKeys();
                ReadVisits();
                ReadCue();
            }
            catch (Exception e)
            {
                // Reading must never break the frame; a game update that moves a member shows in the hook audit.
                if (readErrors++ < 5) MpLog.Warn("assistant: could not read the game: " + e.Message);
            }
        }

        void EndWorld()
        {
            live = false;
            intel.Reset();
            visited.Clear();
            cracked.Clear();
            wifi = new WifiWorld();
            lucas = null;
            tenants.Clear();
            roomVolumes = null;
            wepCracker = null;
            wpaCracker = null;
            wpa2Cracker = null;
            skyBreak = null;
            keysFound = new List<KeyEntry>();
            keysShown = keysListed = -1;
            runId = "";
            lastVisitSeq = 0;
            sitesAt = -100f;
        }

        void ReadKeys()
        {
            TheCloud cloud = GameManager.TheCloud;
            List<string> keys = cloud != null ? KeyList(cloud) : null;
            int count = keys != null ? keys.Count : 0;
            if (runId.Length == 0 && count > 0) runId = NoteBook.RunId(keys);
            int found = KeyWatch.Tally.Found;
            if (found == keysShown && count == keysListed) return;
            keysShown = found;
            keysListed = count;
            keysFound = KeyBook.Found(keys, KeyWatch.Tally);
        }

        void ReadVisits()
        {
            PcState pc = intel.State;
            foreach (SiteVisit v in pc.Visits)
            {
                if (v.Seq <= lastVisitSeq) continue;
                lastVisitSeq = v.Seq;
                if (!v.Found) continue;
                int cut = v.Title.IndexOf(" / ", StringComparison.Ordinal); // the state's title is "site / page"
                visited.Add(v.Url, cut > 0 ? v.Title.Substring(0, cut) : v.Title);
            }
            if (Time.realtimeSinceStartup - sitesAt < SitesEvery) return;
            sitesAt = Time.realtimeSinceStartup;
            // a loaded game: the sites the save says were visited before this session
            TheCloud cloud = GameManager.TheCloud;
            List<WebSiteDefinition> all = cloud != null ? Websites(cloud) : null;
            if (all == null) return;
            foreach (WebSiteDefinition d in all)
                if (d != null && d.WasVisted && !string.IsNullOrEmpty(d.PageURL)) visited.Add(d.PageURL + ".ann", d.PageTitle);
        }

        /// <summary>
        /// The game turns the cue's icon on in the browser window for a page that holds a key, when the hacker owns the cue
        /// (AnnBehaviour.checkToSeeIfPageIsTapped). Only a cue he can see counts: the browser open and not minimized.
        /// </summary>
        void ReadCue()
        {
            PcState pc = intel.State;
            if (!pc.PcOn || !pc.BrowserOpen || pc.BrowserMinimized || !InventoryManager.OwnsKeyCue) return;
            DesktopUI ui = LookUp.DesktopUI;
            if (ui == null || ui.ANN_KEY_CUE == null || !ui.ANN_KEY_CUE.enabled) return;
            TheCloud cloud = GameManager.TheCloud;
            WebSiteDefinition site = cloud != null ? CurrentSite(cloud) : null;
            if (site == null || string.IsNullOrEmpty(site.PageURL)) return;
            if (visited.MarkKeyCue(site.PageURL + ".ann", site.PageTitle)) MpLog.Info("assistant: the key cue lit up on '" + site.PageTitle + "'");
        }

        /// <summary>
        /// Reads every network the game has, each with its definition's numbers, where it can be reached (the room of each dongle
        /// spot), which ones reach the dongle now, and the crackers' times. A password is read only for a network the game's own
        /// record says the hacker cracked. Read on demand: the panel asks while it shows the wifi section.
        /// </summary>
        public void RefreshWifi()
        {
            var w = new WifiWorld();
            wifi = w;
            if (!live) return;
            WifiManager wm = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.WifiManager : null;
            List<WifiHotspotObject> spots = wm != null ? HotSpots(wm) : null;
            if (spots == null) return;
            w.Leet = DataManager.LeetMode;
            w.Boost = InventoryManager.GetWifiBoostLevel();
            if (roomVolumes == null) roomVolumes = Rooms.ReadVolumes();
            var rooms = new List<string>();
            foreach (WifiHotspotObject hs in spots)
            {
                if (hs == null)
                {
                    rooms.Add("");
                    continue;
                }
                Transform at = hs.HighlightBase != null ? hs.HighlightBase.transform : hs.transform;
                PLAYER_LOCATION loc = Rooms.LocationOf(at.position, roomVolumes);
                rooms.Add(loc == PLAYER_LOCATION.UNKNOWN ? "" : Rooms.Name(loc));
            }
            string[] names = WifiGuide.SpotNames(rooms);
            SteamSlinger steam = SteamSlinger.Ins;
            Dictionary<int, bool> map = steam != null ? CrackedMap(steam) : null;
            for (int i = 0; i < spots.Count; i++)
            {
                if (spots[i] == null || spots[i].myWifiNetworks == null) continue;
                foreach (WifiNetworkDefinition net in spots[i].myWifiNetworks)
                {
                    if (net == null) continue;
                    var f = new WifiNetworkFacts
                    {
                        Name = net.networkName ?? "",
                        Security = (int)net.networkSecurity,
                        Strength = net.networkStrength,
                        TrackRate = net.networkTrackRate,
                        TrackProbability = net.networkTrackProbability,
                        Channel = net.networkChannel,
                        PortStart = net.networkRandPortStart,
                        PortEnd = net.networkRandPortEnd,
                        InjectionStart = net.networkInjectionRandStart,
                        InjectionEnd = net.networkInjectionRandEnd,
                        MaxInjection = net.networkMaxInjectionAmount,
                        InjectionCoolOff = net.networkInjectionCoolOffTime,
                        OfflineCoolOff = net.networkCoolOffTime,
                        Spot = names[i]
                    };
                    bool done;
                    if (map != null && map.TryGetValue(net.GetHashCode(), out done) && done)
                    {
                        // the only place a password is read: the game says the hacker's cracker already printed it
                        f.Cracked = true;
                        f.Password = net.networkPassword ?? "";
                    }
                    w.Networks.Add(f);
                }
            }
            foreach (WifiNetworkDefinition net in wm.GetCurrentWifiNetworks())
                if (net != null && net.networkName != null) w.VisibleNow.Add(net.networkName);
            FindCrackers();
            if (skyBreak != null)
            {
                if (wepCracker != null) w.Wep = new CrackerFacts { Owned = true, ScanMin = wepCracker.minScanTime, ScanMax = wepCracker.maxScanTime, CrackMin = wepCracker.minCrackTime, CrackMax = wepCracker.maxCrackTime };
                if (wpaCracker != null) w.Wpa = new CrackerFacts { Owned = skyBreak.wpaCracking != null && skyBreak.wpaCracking.productOwned, ScanMin = wpaCracker.minScanTime, ScanMax = wpaCracker.maxScanTime, CrackMin = wpaCracker.minCrackTime, CrackMax = wpaCracker.maxCrackTime };
                if (wpa2Cracker != null) w.Wpa2 = new CrackerFacts { Owned = skyBreak.wpa2Cracking != null && skyBreak.wpa2Cracking.productOwned, ScanMin = wpa2Cracker.minScanTime, ScanMax = wpa2Cracker.maxScanTime, CrackMin = wpa2Cracker.minCrackTime, CrackMax = wpa2Cracker.maxCrackTime };
            }
        }

        /// <summary>
        /// Reads the tenants of the building (name, age, notes, unit, the sex and tag flags the doll maker's marker test uses).
        /// The game draws them once when the world is staged, so this reads them once per world.
        /// </summary>
        public void RefreshTenants()
        {
            if (!live || tenants.Count > 0) return;
            TenantTrackManager mgr = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.TenantTrackManager : null;
            Dictionary<int, List<TenantData>> map = mgr != null ? TenantMap(mgr) : null;
            if (map == null) return;
            foreach (KeyValuePair<int, List<TenantData>> floor in map)
            {
                if (floor.Value == null) continue;
                foreach (TenantData t in floor.Value)
                {
                    if (t == null || t.tenantUnit <= 0) continue;
                    tenants.Add(new TenantFact
                    {
                        Unit = t.tenantUnit,
                        Name = t.tenantName ?? "",
                        Age = t.tenantAge,
                        Notes = t.tenantNotes ?? "",
                        Female = t.tenantSex == (int)SEX.FEMALE,
                        CanBeTagged = t.canBeTagged
                    });
                }
            }
        }

        /// <summary>Reads the hitman's definition once per world (the public data the game's HitManManager works from).</summary>
        public void RefreshLucas()
        {
            if (!live || lucas != null) return;
            HitManManager hm = EnemyManager.HitManManager;
            HitmanDataDefinition def = hm != null ? hm.Data : null;
            if (def == null) return;
            lucas = new LucasFacts
            {
                KeysRequired = def.KeysRequiredToTrigger,
                WindowMin = def.FireWindowMin,
                WindowMax = def.FireWindowMax,
                LockPickSeconds = def.LockPickingTime,
                MaxPeeks = def.MaxPeakCount,
                PeekCheckSeconds = def.CheckPeakingInterval
            };
        }

        /// <summary>The cracker components live on the skyBREAK window's object (found once per world, also when it is inactive).</summary>
        void FindCrackers()
        {
            if (skyBreak != null) return;
            foreach (skyBreakBehavior b in Resources.FindObjectsOfTypeAll<skyBreakBehavior>())
            {
                if (b == null || !b.gameObject.scene.IsValid()) continue;
                skyBreak = b;
                wepCracker = b.GetComponent<skyBreakWEPBehavior>();
                wpaCracker = b.GetComponent<skyBreakWPABehavior>();
                wpa2Cracker = b.GetComponent<skyBreakWPA2Behavior>();
                break;
            }
        }

        /// <summary>
        /// The networks the hacker cracked (the game's own record, set when the cracker prints "PASSWORD FOUND") with the password
        /// the cracker showed him. Read on demand: the panel asks while it shows the wifi section.
        /// </summary>
        public void RefreshCracked()
        {
            cracked.Clear();
            if (!live) return;
            WifiManager wm = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.WifiManager : null;
            SteamSlinger steam = SteamSlinger.Ins;
            Dictionary<int, bool> map = steam != null ? CrackedMap(steam) : null;
            if (wm == null || map == null) return;
            foreach (WifiNetworkDefinition net in wm.GetAllWifiNetworks())
            {
                bool done;
                if (net == null || net.networkSecurity == WIFI_SECURITY.NONE || string.IsNullOrEmpty(net.networkPassword)) continue;
                if (!map.TryGetValue(net.GetHashCode(), out done) || !done) continue;
                string line = AssistantText.CrackedLine(net.networkName, net.networkPassword);
                if (!cracked.Contains(line)) cracked.Add(line);
            }
        }
    }
}
