using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Assistant;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "assistant" (one instance, single player, 0.14.0): the in-game Assistant panel on a new game. F6 opens it; nothing the
    /// hacker could not know is on any tab (no key hash, no password, no key-site mark before the game showed it); sites he opens
    /// are listed; the key cue marks a key site only when he owns the cue; a cracked network shows its password; the reveal-key
    /// cheat's keys show with number and hash and the copy button puts them on the clipboard; the notes are written to our own
    /// file, never to the game's save; screenshots at 720p and 1080p in BepInEx/wttg2mp/smoke-assistant-*.png.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly AccessTools.FieldRef<TheCloud, List<string>> AssistantKeys = AccessTools.FieldRefAccess<TheCloud, List<string>>("keys");

        /// <summary>The text of every visible element of the panel (what the player could read).</summary>
        string AssistantPanelText()
        {
            var sb = new StringBuilder();
            AssistantPanel p = plugin.AssistantPanel;
            if (p.Layer == null) return "";
            foreach (Text t in p.Layer.GetComponentsInChildren<Text>(false)) sb.Append(t.text).Append('\n');
            return sb.ToString();
        }

        IEnumerator AssistantTab(int tab)
        {
            AssistantPanel p = plugin.AssistantPanel;
            if (!p.Open)
            {
                Plugin.SmokeAssistantKey = true;
                yield return null;
                yield return null;
            }
            p.SelectTab(tab);
            IEnumerator d = Delay(0.4f); // the panel refreshes ten times a second
            while (d.MoveNext()) yield return null;
        }

        /// <summary>The first text of <paramref name="secrets"/> found in <paramref name="text"/>, or null.</summary>
        static string FirstLeak(string text, IEnumerable<string> secrets)
        {
            // a whole word: the game's wifi passwords are plain words ("star", "mark") that the panel's own text contains inside
            // other words ("start", "key mark"), which made this check fail on some random webs (10 Nov 2026)
            foreach (string s in secrets)
            {
                if (string.IsNullOrEmpty(s)) continue;
                for (int at = text.IndexOf(s, StringComparison.Ordinal); at >= 0; at = text.IndexOf(s, at + 1, StringComparison.Ordinal))
                {
                    bool before = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
                    int end = at + s.Length;
                    bool after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                    if (before && after) return s;
                }
            }
            return null;
        }

        IEnumerator AssistantSmoke()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke assistant"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("reached_TheGameIsLive", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(4f);
            while (d.MoveNext()) yield return null;

            AssistantPanel panel = plugin.AssistantPanel;
            Assistant.AssistantData data = plugin.AssistantData;
            WifiManager wm = GameManager.ManagerSlinger.WifiManager;
            AnnBehaviour ann = GameManager.BehaviourManager.AnnBehaviour;
            List<string> keys = AssistantKeys(GameManager.TheCloud);
            var passwords = new List<string>();
            foreach (WifiNetworkDefinition n in wm.GetAllWifiNetworks())
                if (n.networkSecurity != WIFI_SECURITY.NONE && !string.IsNullOrEmpty(n.networkPassword)) passwords.Add(n.networkPassword);
            report.Fact("world", keys.Count + " keys, " + passwords.Count + " secured networks, run id " + data.RunId);
            report.Add("world_has_a_run_id", data.Live && data.RunId.Length == 12 && keys.Count == 8, "live " + data.Live + ", run id '" + data.RunId + "', " + keys.Count + " keys");

            // ---- F6 opens the panel; nothing hidden is on any tab
            Plugin.SmokeAssistantKey = true;
            yield return null;
            yield return null;
            w = Wait(() => panel.Open && panel.Layer != null && panel.Layer.gameObject.activeSelf, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("f6_opens_the_panel", ok && UI.Kit.GameLock.Locked, "open " + panel.Open + ", controls locked " + UI.Kit.GameLock.Locked);
            string all = "", wifiTab = "";
            for (int tab = 0; tab < AssistantPanel.Tabs; tab++)
            {
                IEnumerator t = AssistantTab(tab);
                while (t.MoveNext()) yield return null;
                string tabText = AssistantPanelText();
                all += tabText;
                if (tab == AssistantPanel.TabWifi) wifiTab = tabText;
                if (tab == 0) report.Add("keys_empty_at_the_start", panel.KeyRowsShown == 0 && all.Contains("No key shown"), panel.KeyRowsShown + " rows");
            }
            // passwords only where the panel could show one (the Wifi tab): they are plain words ("hitman", "black") that the
            // threat guide and the tenants' notes contain as words of their own (random-web flake, 0.15.2 series)
            string leak = FirstLeak(all, keys) ?? FirstLeak(wifiTab, passwords);
            report.Add("no_hash_or_password_on_any_tab_at_the_start", leak == null, leak == null ? "checked " + keys.Count + " hashes and " + passwords.Count + " passwords" : "found '" + leak + "'");
            report.Add("notes_start_empty_with_an_own_file", panel.Notes.Text.Length == 0 && panel.Notes.FilePath != null && panel.Notes.FilePath.StartsWith(Plugin.DataDir, StringComparison.Ordinal),
                "file " + (panel.Notes.FilePath != null ? Path.GetFileName(panel.Notes.FilePath) : "none"));

            // ---- sites: the wiki, then a key site without the cue
            GameManager.ManagerSlinger.AppManager.LaunchApp(SOFTWARE_PRODUCTS.ANN);
            ann.GotoURL(GameManager.TheCloud.GetWikiURL(0));
            w = Wait(() => data.Visited.Count >= 1, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            WebSiteDefinition keySite = null;
            foreach (WebSiteDefinition s in Traverse.Create(GameManager.TheCloud).Field<List<WebSiteDefinition>>("Websites").Value)
                if (s != null && s.IsTapped && !s.isFake && !s.HasWindow && s.HomePage != null && s.HomePage.IsTapped && !s.WasVisted) { keySite = s; break; }
            report.Fact("key_site_used", keySite != null ? keySite.PageTitle + " = " + keySite.PageURL + ".ann" : "none with a tapped home page and no window");
            // since 0.15.2 a plain-sight key is found by the visit itself: this site's key hides in the source meanwhile (put back below)
            KEY_DISCOVERY_MODES keySiteMode = keySite != null ? keySite.HomePage.KeyDiscoverMode : KEY_DISCOVERY_MODES.SOURCE_CODE;
            if (keySite != null && keySiteMode == KEY_DISCOVERY_MODES.PLAIN_SIGHT) keySite.HomePage.KeyDiscoverMode = KEY_DISCOVERY_MODES.SOURCE_CODE;
            string wikiAddress = GameManager.TheCloud.GetWikiURL(0);
            if (keySite != null)
            {
                ann.GotoURL(keySite.PageURL + ".ann");
                w = Wait(() => data.Visited.Count >= 2, 5f, r => ok = r);
                while (w.MoveNext()) yield return null;
            }
            IEnumerator tabSites = AssistantTab(1);
            while (tabSites.MoveNext()) yield return null;
            string sitesText = AssistantPanelText();
            int expectSites = keySite != null ? 2 : 1;
            report.Add("sites_lists_the_visits_unmarked_without_the_cue", panel.SiteRowsShown == expectSites && panel.SiteRowsMarked == 0 && !data.OwnsKeyCue
                && (keySite == null || sitesText.Contains(keySite.PageURL + ".ann")) && FirstLeak(sitesText, keys) == null,
                panel.SiteRowsShown + " rows (" + expectSites + " expected), " + panel.SiteRowsMarked + " marked, owns cue " + data.OwnsKeyCue + "; row 0: " + panel.SiteRowText(0) + "; row 1: " + panel.SiteRowText(1));
            int timedExpect = System.Math.Min(TimedSites.MaxRows, data.Pc.Sites.Count);
            string timedFirst = panel.TimedRowText(0) ?? "";
            report.Add("sites_tab_lists_the_timed_sites_with_their_hours", timedExpect > 0 && panel.TimedRowsShown == timedExpect
                && (timedFirst.Contains("closes") || timedFirst.Contains("opens") || timedFirst.Contains("open till") || timedFirst.Contains("shut for")),
                panel.TimedRowsShown + " timed rows (" + timedExpect + " expected); row 0: " + timedFirst);
            report.Add("key_sites_visited_counts_but_no_key_is_found", data.KeysFound.Count == 0 && (keySite == null || data.KeySitesVisited >= 1),
                "key sites visited " + data.KeySitesVisited + ", keys found " + data.KeysFound.Count);

            // ---- the key cue marks the site once the hacker owns it
            if (keySite != null)
            {
                InventoryManager.OwnsKeyCue = true;
                ann.GotoURL(keySite.PageURL + ".ann");
                w = Wait(() => data.Visited.KeyCueCount >= 1, 10f, r => ok = r);
                while (w.MoveNext()) yield return null;
                IEnumerator t = AssistantTab(1);
                while (t.MoveNext()) yield return null;
                report.Add("key_cue_marks_the_key_site_only", ok && panel.SiteRowsMarked == 1 && data.Visited.KeyCueCount == 1 && data.Visited.Sites[0].KeyCue == false,
                    "cue marks " + data.Visited.KeyCueCount + ", marked rows " + panel.SiteRowsMarked + ", wiki marked " + data.Visited.Sites[0].KeyCue);
                // the browser closed: a cue the hacker cannot see marks nothing new (the site list stays as it is)
                IEnumerator shot0 = Screenshot(1280, 720, "smoke-assistant-sites-720.png");
                while (shot0.MoveNext()) yield return null;
            }
            InventoryManager.OwnsKeyCue = false;
            if (keySite != null) keySite.HomePage.KeyDiscoverMode = keySiteMode;
            ann.GotoURL(wikiAddress);

            // ---- wifi: the network, the trace, a cracked password
            IEnumerator tabWifi = AssistantTab(2);
            while (tabWifi.MoveNext()) yield return null;
            WifiNetworkDefinition cur;
            bool online = wm.GetCurrentConnectedNetwork(out cur) && cur != null;
            string wifiText = AssistantPanelText();
            report.Add("wifi_shows_the_network_and_the_trace", online && wifiText.Contains(cur.networkName) && !string.IsNullOrEmpty(panel.TraceText) && panel.CrackedRowsShown == 0,
                "network " + (online ? cur.networkName : "offline") + ", trace '" + panel.TraceText + "', cracked rows " + panel.CrackedRowsShown);
            WifiNetworkDefinition target = null;
            foreach (WifiNetworkDefinition n in wm.GetAllWifiNetworks())
                if (n.networkSecurity != WIFI_SECURITY.NONE && !string.IsNullOrEmpty(n.networkPassword)) { target = n; break; }
            if (target != null)
            {
                SteamSlinger.Ins.CrackWifiNetwork(target.GetHashCode()); // what the cracker calls when it prints "PASSWORD FOUND"
                w = Wait(() => panel.CrackedRowsShown == 1, 5f, r => ok = r);
                while (w.MoveNext()) yield return null;
                wifiText = AssistantPanelText();
                var others = new List<string>(passwords);
                others.Remove(target.networkPassword);
                string otherLeak = FirstLeak(wifiText, others);
                report.Add("cracked_network_shows_its_password_and_no_other", ok && panel.CrackedRowText(0) != null && panel.CrackedRowText(0).Contains(target.networkPassword) && otherLeak == null,
                    "row: " + panel.CrackedRowText(0) + (otherLeak != null ? "; another password shown: " + otherLeak : ""));
            }
            else report.Fact("cracked_network", "no secured network in this world");
            IEnumerator shotW = Screenshot(1920, 1080, "smoke-assistant-wifi-1080.png");
            while (shotW.MoveNext()) yield return null;

            // ---- keys: two reveals by the cheat, copy
            string detail;
            bool r1 = CheatActions.Run(CheatId.RevealKey, 0, out detail);
            bool r2 = CheatActions.Run(CheatId.RevealKey, 0, out detail);
            report.Add("reveal_key_cheat_ran_twice", r1 && r2, detail);
            IEnumerator tabKeys = AssistantTab(0);
            while (tabKeys.MoveNext()) yield return null;
            w = Wait(() => panel.KeyRowsShown == 2, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string keysText = AssistantPanelText();
            string rest = FirstLeak(keysText, new List<string>(keys.GetRange(2, keys.Count - 2)));
            report.Add("keys_tab_shows_the_revealed_keys_with_number_and_hash", ok && panel.KeyRowText(0) == "KEY 1 " + keys[0] && panel.KeyRowText(1) == "KEY 2 " + keys[1] && rest == null
                && keysText.Contains(KeyTallyLine(2)),
                "rows " + panel.KeyRowsShown + ": '" + panel.KeyRowText(0) + "', '" + panel.KeyRowText(1) + "'" + (rest != null ? "; an unrevealed hash is shown: " + rest : ""));
            panel.CopyButton.Button.onClick.Invoke();
            yield return null;
            string expectCopy = "1 - " + keys[0] + "\n2 - " + keys[1];
            report.Add("copy_button_puts_the_keys_on_the_clipboard", panel.LastCopied == expectCopy && GUIUtility.systemCopyBuffer == expectCopy,
                "clipboard " + GUIUtility.systemCopyBuffer.Replace("\n", " | "));
            IEnumerator shotK = Screenshot(1280, 720, "smoke-assistant-keys-720.png");
            while (shotK.MoveNext()) yield return null;
            shotK = Screenshot(1920, 1080, "smoke-assistant-keys-1080.png");
            while (shotK.MoveNext()) yield return null;

            // ---- 0.15.2: the keys that need no click (owner report 10 Nov 2026)
            IEnumerator noClick = AssistantKeysWithoutAClick(panel, ann, keys);
            while (noClick.MoveNext()) yield return null;

            // ---- 0.14.1: the Wifi helper, Tenants, Threats and Lucas trainer tabs
            IEnumerator newTabs = AssistantNewTabs(panel, data, wm, keys);
            while (newTabs.MoveNext()) yield return null;

            // ---- notes: our own file, not the game's save
            IEnumerator tabNotes = AssistantTab(AssistantPanel.TabNotes);
            while (tabNotes.MoveNext()) yield return null;
            var field = Traverse.Create(panel).Field("notesField").GetValue<InputField>();
            field.text = "smoke note: key 1 is " + keys[0].Substring(0, 4) + "..";
            string file = panel.Notes.FilePath;
            w = Wait(() => file != null && File.Exists(file) && !panel.Notes.Dirty, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string onDisk = ok ? File.ReadAllText(file) : "";
            report.Add("notes_are_saved_to_our_own_file", ok && onDisk == field.text && file.StartsWith(Plugin.DataDir, StringComparison.Ordinal),
                (file != null ? Path.GetFileName(file) : "no file") + ": '" + onDisk + "'");
            IEnumerator shotN = Screenshot(1280, 720, "smoke-assistant-notes-720.png");
            while (shotN.MoveNext()) yield return null;

            // ---- F6 closes it; the game's save is as before
            Plugin.SmokeAssistantKey = true;
            yield return null;
            yield return null;
            report.Add("f6_closes_the_panel_and_gives_the_controls_back", !panel.Open && !UI.Kit.GameLock.Locked, "open " + panel.Open + ", locked " + UI.Kit.GameLock.Locked);
            if (file != null && File.Exists(file)) File.Delete(file); // the smoke's own note
            GameBridge.SaveFileState saveAfter = GameBridge.ProbeSaveFile();
            report.Add("save_file_untouched", saveBefore.SameAs(saveAfter), saveBefore + " -> " + saveAfter);
        }

        /// <summary>
        /// A plain-sight key counts when the browser shows its tapped page, a source-code key when the hacker opens that page's
        /// source (the browser's code button), each through the game's own path. Two key home pages not found yet get those modes
        /// for the test (the webs are random) and have them put back afterwards. Keys 1 and 2 are found by the cheat before.
        /// </summary>
        IEnumerator AssistantKeysWithoutAClick(AssistantPanel panel, AnnBehaviour ann, List<string> keys)
        {
            // any tapped page of a site without a time window: the home page ("<site>.ann") or a sub page ("<site>.ann/<file>")
            var pages = new List<WebPageDefinition>();
            var urls = new List<string>();
            foreach (WebSiteDefinition s in Traverse.Create(GameManager.TheCloud).Field<List<WebSiteDefinition>>("Websites").Value)
            {
                if (s == null || !s.IsTapped || s.isFake || s.HasWindow || pages.Count == 2) continue;
                var all = new List<WebPageDefinition> { s.HomePage };
                if (s.SubPages != null) all.AddRange(s.SubPages);
                foreach (WebPageDefinition pg in all)
                {
                    if (pg == null || !pg.IsTapped || KeyWatch.Tally.Has(pg.HashIndex + 1) || pages.Count == 2) continue;
                    pages.Add(pg);
                    urls.Add(pg == s.HomePage ? s.PageURL + ".ann" : s.PageURL + ".ann/" + pg.FileName);
                }
            }
            if (pages.Count < 2)
            {
                report.Fact("keys_without_a_click", "fewer than two key pages without a found key in this world");
                yield break;
            }
            WebPageDefinition plain = pages[0], source = pages[1];
            KEY_DISCOVERY_MODES plainWas = plain.KeyDiscoverMode, sourceWas = source.KeyDiscoverMode;
            plain.KeyDiscoverMode = KEY_DISCOVERY_MODES.PLAIN_SIGHT;
            source.KeyDiscoverMode = KEY_DISCOVERY_MODES.SOURCE_CODE;
            int before = KeyWatch.Tally.Found;
            bool ok = false;
            ann.GotoURL(urls[0]);
            IEnumerator w = Wait(() => KeyWatch.Tally.Has(plain.HashIndex + 1), 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("plain_sight_key_found_when_the_browser_shows_its_page", ok && KeyWatch.Tally.Found == before + 1,
                "key " + (plain.HashIndex + 1) + " on " + urls[0] + "; keys found " + before + " -> " + KeyWatch.Tally.Found);

            ann.GotoURL(urls[1]);
            Traverse loading = Traverse.Create(ann).Field("loadingPage");
            // the game's page loading time depends on the wifi signal and can pass 10 s (0.15.2 series)
            w = Wait(() => GameManager.TheCloud.GetCurrentWebPageDef() == source && !loading.GetValue<bool>(), 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            bool loaded = ok;
            float settle = Time.realtimeSinceStartup + 0.5f; // the page's own load has run its tapped check (a visit finds nothing here)
            while (Time.realtimeSinceStartup < settle) yield return null;
            int afterVisit = KeyWatch.Tally.Found;
            ann.AnnBTNAction(ANN_BTN_ACTIONS.CODE);
            yield return null;
            SourceViewerBehaviour viewer = GameManager.BehaviourManager.SourceViewerBehaviour;
            bool viewerOpen = viewer != null && viewer.Window != null && viewer.Window.activeSelf;
            report.Add("source_code_key_found_when_its_source_is_opened_not_by_the_visit", loaded && afterVisit == before + 1 && viewerOpen
                && KeyWatch.Tally.Has(source.HashIndex + 1) && KeyWatch.Tally.Found == before + 2,
                "key " + (source.HashIndex + 1) + " on " + urls[1] + "; keys found after the visit " + afterVisit + ", after the code button "
                + KeyWatch.Tally.Found + "; source viewer open " + viewerOpen + "; page loaded " + loaded + " (current page " + (GameManager.TheCloud.GetCurrentWebPageDef() == source) + ", loading " + loading.GetValue<bool>() + ")");
            if (viewerOpen) viewer.Close();
            plain.KeyDiscoverMode = plainWas;
            source.KeyDiscoverMode = sourceWas;

            IEnumerator tab = AssistantTab(0);
            while (tab.MoveNext()) yield return null;
            int expectRows = KeyWatch.Tally.Found;
            w = Wait(() => panel.KeyRowsShown == expectRows, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string text = AssistantPanelText();
            var unfound = new List<string>();
            for (int i = 0; i < keys.Count; i++) if (!KeyWatch.Tally.Has(i + 1)) unfound.Add(keys[i]);
            string leak = FirstLeak(text, unfound);
            report.Add("keys_tab_lists_the_keys_found_without_a_click_and_no_other", ok && text.Contains(keys[plain.HashIndex]) && text.Contains(keys[source.HashIndex])
                && text.Contains(KeyTallyLine(expectRows)) && leak == null,
                panel.KeyRowsShown + " rows (" + expectRows + " expected)" + (leak != null ? "; an unfound hash is shown: " + leak : ""));
        }

        IEnumerator AssistantNewTabs(AssistantPanel panel, Assistant.AssistantData data, WifiManager wm, List<string> keys)
        {
            bool ok = false;
            IEnumerator w, d;

            // ---- Wifi helper: every network, the in-range filter, the game's own cracker numbers, the difficulty
            IEnumerator tw = AssistantTab(AssistantPanel.TabWifi);
            while (tw.MoveNext()) yield return null;
            var names = new List<string>();
            foreach (WifiNetworkDefinition n in wm.GetAllWifiNetworks())
                if (n != null && !names.Contains(n.networkName)) names.Add(n.networkName);
            var inRange = new List<string>();
            foreach (WifiNetworkDefinition n in wm.GetCurrentWifiNetworks())
                if (n != null && !inRange.Contains(n.networkName)) inRange.Add(n.networkName);
            w = Wait(() => WifiNetworkTitles(panel, false) == names.Count, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string missing = null;
            foreach (string n in names) if (!panel.WifiList.Contains(n)) { missing = n; break; }
            report.Add("wifi_helper_lists_every_network_the_game_has", ok && missing == null, names.Count + " networks, list shows " + WifiNetworkTitles(panel, false) + (missing != null ? "; missing " + missing : ""));
            report.Add("wifi_helper_marks_the_networks_in_range", WifiNetworkTitles(panel, true) == inRange.Count, inRange.Count + " in range in the game, " + WifiNetworkTitles(panel, true) + " marked");
            skyBreakWEPBehavior wep = null;
            foreach (skyBreakWEPBehavior b in Resources.FindObjectsOfTypeAll<skyBreakWEPBehavior>())
                if (b != null && b.gameObject.scene.IsValid()) { wep = b; break; }
            string wepRange = wep != null ? (Mathf.Abs(wep.minCrackTime - wep.maxCrackTime) < 0.05f ? WifiGuide.Secs(wep.minCrackTime) : WifiGuide.Secs(wep.minCrackTime) + "-" + WifiGuide.Secs(wep.maxCrackTime)) : "?";
            report.Add("wifi_helper_crack_times_are_the_games_own", wep != null && panel.WifiList.Contains("takes " + wepRange + " s"), "WEP crack " + wepRange + " s");
            bool leet = DataManager.LeetMode;
            report.Add("wifi_helper_names_the_difficulty", panel.WifiList.Contains(leet ? "1337 mode" : "Normal mode"), leet ? "1337" : "normal");
            panel.WifiFilterButton.Button.onClick.Invoke();
            w = Wait(() => WifiNetworkTitles(panel, false) == inRange.Count, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("wifi_filter_shows_only_the_networks_in_range", ok, "list " + WifiNetworkTitles(panel, false) + ", in range " + inRange.Count);
            IEnumerator shotWifi = Screenshot(1280, 720, "smoke-assistant-wifi-720.png");
            while (shotWifi.MoveNext()) yield return null;
            panel.WifiFilterButton.Button.onClick.Invoke();
            w = Wait(() => WifiNetworkTitles(panel, false) == names.Count, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;

            // ---- Tenants: all at once, the doll maker rule as the game computes it, the search
            IEnumerator tt = AssistantTab(AssistantPanel.TabTenants);
            while (tt.MoveNext()) yield return null;
            TenantTrackManager tm = GameManager.ManagerSlinger.TenantTrackManager;
            var map = Traverse.Create(tm).Field<Dictionary<int, List<TenantData>>>("tenantData").Value;
            int total = 0, targets = 0;
            string missingTenant = null;
            foreach (KeyValuePair<int, List<TenantData>> floor in map)
                foreach (TenantData t in floor.Value)
                {
                    total++;
                    if (t.tenantSex == 1 || t.canBeTagged) targets++;
                    if (missingTenant == null && !panel.TenantList.Contains(t.tenantName)) missingTenant = t.tenantName;
                }
            w = Wait(() => panel.TenantList.Count(LineKind.Title) == total, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("tenants_are_listed_all_at_once", ok && total >= 30, total + " tenants in the game, " + panel.TenantList.Count(LineKind.Title) + " listed");
            string wrongRule = null;
            foreach (TenantFact t in data.Tenants)
                if (t.DollMakerTarget != tm.CheckIfFemaleTenant(t.Unit)) { wrongRule = t.Unit.ToString(); break; }
            report.Add("tenants_doll_maker_targets_match_the_games_own_test", wrongRule == null && panel.TenantList.Count(LineKind.Good) == targets,
                targets + " targets by the game's CheckIfFemaleTenant, " + panel.TenantList.Count(LineKind.Good) + " marked" + (wrongRule != null ? "; differs at unit " + wrongRule : ""));
            // the lobby computer's data is shown (name, age, notes of the first tenant)
            TenantFact first = data.Tenants.Count > 0 ? data.Tenants[0] : null;
            report.Add("tenants_show_name_age_and_notes", first != null && panel.TenantList.Contains(first.Name) && panel.TenantList.Contains("age " + first.Age)
                && (first.Notes.Length == 0 || panel.TenantList.Contains(first.Notes)), first != null ? first.Unit + " " + first.Name : "no tenant");
            string word = first != null ? first.Name.Split(' ')[0] : "x";
            int expected = 0;
            foreach (TenantFact t in data.Tenants) if (TenantBook.Matches(t, word)) expected++;
            panel.TenantSearch.text = word;
            w = Wait(() => panel.TenantList.Count(LineKind.Title) == expected, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("tenants_search_narrows_the_list", ok && expected >= 1 && expected < total, "search '" + word + "': " + expected + " of " + total + ", listed " + panel.TenantList.Count(LineKind.Title));
            panel.TenantSearch.text = "";
            w = Wait(() => panel.TenantList.Count(LineKind.Title) == total, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string tenantText = AssistantPanelText();
            IEnumerator shotT1 = Screenshot(1280, 720, "smoke-assistant-tenants-720.png");
            while (shotT1.MoveNext()) yield return null;
            IEnumerator shotT2 = Screenshot(1920, 1080, "smoke-assistant-tenants-1080.png");
            while (shotT2.MoveNext()) yield return null;

            // ---- Threats: one entry per threat, Lucas's numbers from the game's definition
            IEnumerator th = AssistantTab(AssistantPanel.TabThreats);
            while (th.MoveNext()) yield return null;
            string missingThreat = null;
            foreach (string n in ThreatGuide.Names) if (!panel.ThreatList.Contains(n)) { missingThreat = n; break; }
            HitmanDataDefinition hit = EnemyManager.HitManManager.Data;
            report.Add("threats_has_one_entry_per_threat", missingThreat == null && panel.ThreatList.Count(LineKind.Title) == ThreatGuide.Names.Length,
                panel.ThreatList.Count(LineKind.Title) + " entries" + (missingThreat != null ? "; missing " + missingThreat : ""));
            report.Add("threats_lucas_numbers_are_the_games_own", panel.ThreatList.Contains("found " + hit.KeysRequiredToTrigger + " keys") && panel.ThreatList.Contains("takes him " + WifiGuide.Secs(hit.LockPickingTime) + " s"),
                hit.KeysRequiredToTrigger + " keys, lock pick " + hit.LockPickingTime + " s, window " + hit.FireWindowMin + "-" + hit.FireWindowMax);
            report.Add("threats_names_the_difficulty", panel.ThreatList.Shown.Count > 0 && panel.ThreatList.Shown[0].Text.StartsWith(leet ? "1337 mode" : "Normal mode", StringComparison.Ordinal), leet ? "1337" : "normal");
            IEnumerator shotH1 = Screenshot(1280, 720, "smoke-assistant-threats-720.png");
            while (shotH1.MoveNext()) yield return null;
            IEnumerator shotH2 = Screenshot(1920, 1080, "smoke-assistant-threats-1080.png");
            while (shotH2.MoveNext()) yield return null;
            string threatText = AssistantPanelText();

            // ---- Lucas trainer: the game's own sounds, a round, the score
            IEnumerator lu = AssistantTab(AssistantPanel.TabLucas);
            while (lu.MoveNext()) yield return null;
            w = Wait(() => panel.Trainer != null && panel.Trainer.Ready, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            List<string> have = Assistant.TrainerAudio.Available();
            report.Add("lucas_trainer_finds_the_games_lock_pick_among_similar_sounds", ok && have.Contains(LucasTrainer.LockPickId) && have.Count >= 3,
                have.Count + " sounds of the game's table: " + string.Join(", ", have.ToArray()));
            if (ok)
            {
                panel.TrainerPlayButton.Button.onClick.Invoke();
                yield return null;
                report.Add("lucas_trainer_plays_a_sound_and_waits_for_the_answer", panel.Trainer.RoundOpen && panel.TrainerSound.LastPlayed == panel.Trainer.Current,
                    "sound " + panel.Trainer.Current + ", played " + panel.TrainerSound.LastPlayed);
                bool isPick = panel.Trainer.Current == LucasTrainer.LockPickId;
                (isPick ? panel.TrainerYesButton : panel.TrainerNoButton).Button.onClick.Invoke(); // the right answer
                d = Delay(0.4f);
                while (d.MoveNext()) yield return null;
                report.Add("lucas_trainer_scores_a_right_answer", panel.Trainer.Rounds == 1 && panel.Trainer.Correct == 1 && panel.TrainerFeedbackText.StartsWith("Right", StringComparison.Ordinal)
                    && panel.TrainerScoreText.Contains("right 1 (100%)"), "feedback '" + panel.TrainerFeedbackText + "', score '" + panel.TrainerScoreText + "'");
                panel.TrainerPlayButton.Button.onClick.Invoke();
                yield return null;
                isPick = panel.Trainer.Current == LucasTrainer.LockPickId;
                (isPick ? panel.TrainerNoButton : panel.TrainerYesButton).Button.onClick.Invoke(); // the wrong answer
                d = Delay(0.4f);
                while (d.MoveNext()) yield return null;
                report.Add("lucas_trainer_scores_a_wrong_answer_and_breaks_the_streak", panel.Trainer.Rounds == 2 && panel.Trainer.Correct == 1 && panel.Trainer.Streak == 0
                    && panel.TrainerFeedbackText.StartsWith("Wrong", StringComparison.Ordinal), "feedback '" + panel.TrainerFeedbackText + "', score '" + panel.TrainerScoreText + "'");
            }
            IEnumerator shotL1 = Screenshot(1280, 720, "smoke-assistant-lucas-720.png");
            while (shotL1.MoveNext()) yield return null;
            IEnumerator shotL2 = Screenshot(1920, 1080, "smoke-assistant-lucas-1080.png");
            while (shotL2.MoveNext()) yield return null;
            string lucasText = AssistantPanelText();
            if (ok) Traverse.Create(panel).Field<UI.Kit.UButton>("trainerReset").Value.Button.onClick.Invoke();
            panel.TrainerSound.Stop();

            // ---- none of the new text lists a key hash
            string leak = FirstLeak(tenantText + threatText + lucasText, keys);
            report.Add("tenants_threats_lucas_show_no_key_hash", leak == null, leak == null ? "checked " + keys.Count + " hashes" : "found '" + leak + "'");
        }

        /// <summary>The network entries of the Wifi list (their titles hold "  ·  "); only those marked in range when asked.</summary>
        static int WifiNetworkTitles(AssistantPanel panel, bool inRangeOnly)
        {
            int n = 0;
            foreach (PanelLine l in panel.WifiList.Shown)
            {
                if (l.Kind != LineKind.Title || l.Text.IndexOf("  ·  ", StringComparison.Ordinal) < 0) continue;
                if (inRangeOnly && !l.Text.EndsWith("  ·  in range now", StringComparison.Ordinal)) continue;
                n++;
            }
            return n;
        }

        static string KeyTallyLine(int found)
        {
            return Core.State.KeyTally.Line(found, Math.Max(0, KeyWatch.Tally.SitesVisited));
        }
    }
}
