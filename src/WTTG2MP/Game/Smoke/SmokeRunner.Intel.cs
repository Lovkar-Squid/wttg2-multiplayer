using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "intel" (operator intel, two instances in mode Operator): the host opens the browser on a wiki, a timed
    /// deep-web site that is open and one that is shut (both untapped, so no key and no early threats), a bad address,
    /// closes and reopens the browser, switches to another wifi network, then starts the police trace with 65 s left
    /// (the threats' flag of the PoliceManager only, no other threat) and lets it run down. The guest checks that the
    /// console shows each of these, that a timed site answered exactly when the schedule says it is open, the 60/30/10 s
    /// marks in the log, the rate of the states, the pause and resume of the trace when the hacker goes offline and back,
    /// a key and coins, and a resume of the session; it saves screenshots of the console to
    /// BepInEx/wttg2mp/smoke-operator-intel-*.png. Control lines as in the "operator" smoke.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        IEnumerator IntelHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            HostWorldSync sync = plugin.HostSync;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText + ", mode " + s.Mode);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke intel host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => sync.Sending && sync.Sender.SnapshotsSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("snapshot_sent_after_guest_ready", ok, null);
            if (!ok) yield break;
            IntelRuntimeFacts();

            float giveUp = Time.realtimeSinceStartup + 480f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                TraceSafety();
                string line = inbox.Count > 0 ? inbox.Dequeue() : null;
                if (line == null)
                {
                    yield return null;
                    continue;
                }
                if (line == "smoke:done")
                {
                    done = true;
                    break;
                }
                if (!line.StartsWith("smoke:op:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:op:".Length);
                string detail = IntelCommand(cmd);
                yield return null;
                yield return null; // the PC state of this frame goes out first
                s.SendChat("smoke:ack:" + cmd + (detail != null ? ":" + detail : ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            PcIntelHost pc = plugin.OperatorHost.Pc;
            report.Fact("pc_states_sent", pc.Sent);
            report.Fact("pc_state_at_the_end", pc.State.Summary());
            report.Add("host_never_raided", EnemyManager.State != ENEMY_STATE.POILCE && !safetyDisconnect, "enemy mutex " + EnemyManager.State + (safetyDisconnect ? ", the safety disconnect had to stop the trace" : ""));
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        bool safetyDisconnect;

        /// <summary>The smoke never lets the shortened trace reach its roll (a raid would end the run).</summary>
        void TraceSafety()
        {
            PoliceManager pm = EnemyManager.PoliceManager;
            if (pm == null || safetyDisconnect) return;
            Traverse t = Traverse.Create(pm);
            if (!t.Field<bool>("threatsActive").Value || !t.Field<bool>("triggerActive").Value) return;
            float left = t.Field<float>("triggerTimeWindow").Value - (Time.time - t.Field<float>("triggerTimeStamp").Value);
            if (left > 1.5f) return;
            safetyDisconnect = true;
            GameManager.ManagerSlinger.WifiManager.DisconnectFromWifi();
            MpLog.Warn("smoke intel: safety disconnect at " + left.ToString("0.0") + " s before the police roll");
        }

        /// <summary>The game's timed sites and wifi networks of this run (runtime facts for the docs).</summary>
        void IntelRuntimeFacts()
        {
            TimeKeeper tk = GameManager.TimeKeeper;
            report.Fact("timekeeper_secondsToMin", Traverse.Create(tk).Field<float>("secondsToMin").Value);
            report.Fact("game_clock", tk.GetCurrentTimeString());
            List<WebSiteDefinition> sites = Traverse.Create(GameManager.TheCloud).Field<List<WebSiteDefinition>>("Websites").Value;
            int timed = 0;
            foreach (WebSiteDefinition d in sites)
            {
                if (!d.HasWindow) continue;
                timed++;
                report.Fact("timed_site." + timed, d.PageTitle + " = " + d.PageURL + ".ann, " + d.WindowTime + (d.isFake ? ", fake" : "") + (d.IsTapped ? ", holds a key" : "") + (d.isStatic ? ", static address" : ""));
            }
            report.Fact("websites", sites.Count + " sites, " + timed + " with a window");
            foreach (WifiNetworkDefinition n in GameManager.ManagerSlinger.WifiManager.GetAllWifiNetworks())
                report.Fact("wifi." + n.networkName, "trace " + n.networkTrackRate + " s, chance " + n.networkTrackProbability + ", security " + n.networkSecurity + ", strength " + n.networkStrength);
            WifiNetworkDefinition cur;
            report.Fact("wifi_at_start", GameManager.ManagerSlinger.WifiManager.GetCurrentConnectedNetwork(out cur) && cur != null ? cur.networkName : "offline");
        }

        WifiNetworkDefinition smokeNetwork;

        string IntelCommand(string cmd)
        {
            AnnBehaviour ann = GameManager.BehaviourManager.AnnBehaviour;
            WifiManager wm = GameManager.ManagerSlinger.WifiManager;
            try
            {
                switch (cmd)
                {
                    case "browser":
                    {
                        GameManager.ManagerSlinger.AppManager.LaunchApp(SOFTWARE_PRODUCTS.ANN);
                        string url = GameManager.TheCloud.GetWikiURL(0);
                        ann.GotoURL(url);
                        return url;
                    }
                    case "timedopen":
                    case "timedshut":
                    {
                        WebSiteDefinition d = TimedSite(cmd == "timedopen");
                        if (d == null) return "none";
                        int minute = GameManager.TimeKeeper.GetCurrentGameMin();
                        bool expect = SiteSchedule.IsOpen((SiteWindow)(byte)d.WindowTime, minute);
                        string url = d.PageURL + ".ann";
                        ann.GotoURL(url);
                        bool found = Traverse.Create(GameManager.TheCloud).Field<WebSiteDefinition>("curWebsiteDef").Value != null;
                        report.Add("host_" + cmd + "_answer_matches_the_schedule", found == expect,
                            d.PageTitle + " (" + d.WindowTime + ") at minute " + minute + ": the game answered " + (found ? "found" : "not found") + ", the schedule says " + (expect ? "open" : "shut"));
                        return url + "|" + (found ? "found" : "notfound") + "|" + d.PageTitle;
                    }
                    case "badurl":
                        ann.GotoURL("nosuchplace.ann");
                        return "nosuchplace.ann";
                    case "closebrowser":
                        // What the window's close button does (CloseWindowBehaviour): close the app, then hide the window.
                        GameManager.ManagerSlinger.AppManager.CloseApp(SOFTWARE_PRODUCTS.ANN);
                        ann.Window.SetActive(false);
                        return null;
                    case "wifi":
                    {
                        WifiNetworkDefinition cur;
                        wm.GetCurrentConnectedNetwork(out cur);
                        WifiNetworkDefinition pick = null;
                        foreach (WifiNetworkDefinition n in wm.GetCurrentWifiNetworks())
                        {
                            if (n == cur || n.networkTrackRate < 70f) continue;
                            if (pick == null || (n.networkSecurity == WIFI_SECURITY.NONE && pick.networkSecurity != WIFI_SECURITY.NONE)) pick = n;
                        }
                        if (pick == null) pick = cur;
                        wm.ConnectToWifi(pick, true);
                        smokeNetwork = pick;
                        return pick.networkName;
                    }
                    case "trace65":
                    {
                        // Only the police's own flag: the other threats stay asleep.
                        Traverse t = Traverse.Create(EnemyManager.PoliceManager);
                        t.Field("threatsActive").SetValue(true);
                        t.Field("triggerTimeWindow").SetValue(65f);
                        t.Field("triggerTimeStamp").SetValue(Time.time);
                        return t.Field<bool>("triggerActive").Value ? "running" : "not running";
                    }
                    case "offline":
                        wm.DisconnectFromWifi();
                        return null;
                    case "online":
                        wm.ConnectToWifi(smokeNetwork, true);
                        return smokeNetwork != null ? smokeNetwork.networkName : "none";
                    case "keysite":
                    {
                        // A key site opened for the first time, as the hacker's browser marks it (without the game's key event,
                        // which would start the threats): key sites visited +1, no key shown.
                        foreach (WebSiteDefinition d in SmokeSites())
                            if (d.IsTapped && !d.WasVisted)
                            {
                                d.WasVisted = true;
                                return d.PageURL;
                            }
                        return "none";
                    }
                    case "keyclick":
                    case "keymiss":
                    {
                        // The key-found sound of a click while the browser shows a tapped page (keyclick) or a page without a
                        // key (keymiss): only the first is a found key. The cloud's page and the page's mode are put back at once.
                        WebPageDefinition page = null;
                        foreach (WebSiteDefinition d in SmokeSites())
                        {
                            WebPageDefinition tp = d.HomePage != null && d.HomePage.IsTapped ? d.HomePage : d.SubPages.Find(x => x != null && x.IsTapped);
                            bool want = cmd == "keyclick";
                            if (want && tp != null && !KeyWatch.Tally.Has(tp.HashIndex + 1)) { page = tp; break; }
                            if (!want && !d.IsTapped && d.HomePage != null && !d.HomePage.IsTapped) { page = d.HomePage; break; }
                        }
                        if (page == null) return "no page";
                        Traverse cur = Traverse.Create(GameManager.TheCloud).Field("curWebPageDef");
                        object was = cur.GetValue();
                        KEY_DISCOVERY_MODES mode = page.KeyDiscoverMode;
                        int before = KeyWatch.Tally.Found;
                        try
                        {
                            cur.SetValue(page);
                            page.KeyDiscoverMode = KEY_DISCOVERY_MODES.CLICK_TO_PLAIN_SIGHT;
                            GameManager.AudioSlinger.PlaySound(LookUp.SoundLookUp.KeyFound);
                        }
                        finally
                        {
                            page.KeyDiscoverMode = mode;
                            cur.SetValue(was);
                        }
                        return (page.HashIndex + 1) + "," + (KeyWatch.Tally.Found - before);
                    }
                    case "coins":
                        CurrencyManager.AddCurrency(25f);
                        return CurrencyManager.CurrentCurrency.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    default:
                        report.Add("host_command_known", false, cmd);
                        return null;
                }
            }
            catch (Exception e)
            {
                report.Add("host_command_" + cmd, false, (e.InnerException ?? e).ToString());
                return null;
            }
        }

        /// <summary>An untapped, not fake timed site that is open (or shut) at the current game minute.</summary>
        static WebSiteDefinition TimedSite(bool open)
        {
            int minute = GameManager.TimeKeeper.GetCurrentGameMin();
            foreach (WebSiteDefinition d in Traverse.Create(GameManager.TheCloud).Field<List<WebSiteDefinition>>("Websites").Value)
                if (d.HasWindow && !d.IsTapped && !d.isFake && !d.WasVisted && SiteSchedule.IsOpen((SiteWindow)(byte)d.WindowTime, minute) == open) return d;
            return null;
        }

        // ---------------------------------------------------------------- guest

        IEnumerator IntelGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged && op.Pc != null, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on_with_the_pc_state", ok, op.Pc != null ? op.Pc.Summary() : "no PC state");
            if (!ok) yield break;
            IEnumerator d = Delay(1.5f);
            while (d.MoveNext()) yield return null;

            PcState pc = op.Pc;
            report.Add("pc_on_and_no_browser_at_the_start", pc.PcOn && !pc.BrowserOpen, pc.Summary());
            report.Add("online_at_the_start", pc.Online && pc.Network.Length > 0, pc.Network + " " + pc.Bars + " bars");
            report.Add("trace_waits_for_the_threats", pc.Trace == TraceStatus.Waiting && pc.TraceSecondsLeft > 0 && pc.TraceSecondsLeft == pc.TraceFullSeconds,
                pc.Trace + ", " + pc.TraceSecondsLeft + " s of " + pc.TraceFullSeconds + " s, chance " + pc.TraceChance + "%");
            report.Add("timed_sites_known", pc.Sites.Count > 0, pc.Sites.Count + " timed sites, clock " + WorldState.ClockText(pc.Hour, pc.Minute) + " +" + pc.IntoMinute.ToString("0.0") + " s, 1 min = " + pc.SecondsPerMinute + " s");
            for (int i = 0; i < pc.Sites.Count; i++) report.Fact("console_site." + (i + 1), pc.Sites[i].Title + " " + pc.Sites[i].Url + " " + SiteSchedule.WindowText(pc.Sites[i].Window) + (SiteSchedule.IsOpen(pc.Sites[i].Window, pc.Minute) ? " open" : " shut"));
            report.Add("clock_matches_the_mirror", gm.Mirror.Target.HasClock && gm.Mirror.Target.Hour == pc.Hour && Math.Abs(gm.Mirror.Target.Minute - pc.Minute) <= 1,
                "pc state " + pc.Hour + ":" + pc.Minute + ", mirrored clock " + gm.Mirror.Target.Hour + ":" + gm.Mirror.Target.Minute);

            // Browser
            string url = null;
            IEnumerator a = HostAsk("browser", r => url = r);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.BrowserOpen && op.Pc.Url == url, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("browser_open_on_the_wiki", ok && op.Pc.PageFound && op.Pc.Title.Length > 0 && LogHas(op, "Hacker opened"),
                "'" + op.Pc.Title + "' " + op.Pc.Url + ", found " + op.Pc.PageFound + ", since " + WorldState.ClockText(op.Pc.SinceHour, op.Pc.SinceMinute));
            foreach (string which in new[] { "timedopen", "timedshut" })
            {
                string ans = null;
                a = HostAsk(which, r => ans = r);
                while (a.MoveNext()) yield return null;
                if (ans == null || ans == "none")
                {
                    report.Fact(which, "no untapped timed site in that state right now");
                    continue;
                }
                string[] parts = ans.Split('|');
                w = Wait(() => op.Pc.Url == parts[0], 10f, r => ok = r);
                while (w.MoveNext()) yield return null;
                bool found = parts.Length > 1 && parts[1] == "found";
                bool logged = LogHas(op, found ? "Hacker opened " + (parts.Length > 2 ? parts[2] : "") : "Hacker tried " + parts[0] + ": not found");
                report.Add("console_shows_" + which, ok && op.Pc.PageFound == found && logged && (!found || op.Pc.Title.StartsWith(parts[2], StringComparison.Ordinal)),
                    "'" + op.Pc.Title + "' " + op.Pc.Url + ", found " + op.Pc.PageFound + ", logged " + logged);
            }
            a = HostAsk("badurl", r => url = r);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.Url == url, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("bad_address_not_found", ok && !op.Pc.PageFound && LogHas(op, "Hacker tried nosuchplace.ann: not found"), op.Pc.Url + ", found " + op.Pc.PageFound);
            a = HostAsk("closebrowser", null);
            while (a.MoveNext()) yield return null;
            w = Wait(() => !op.Pc.BrowserOpen, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("browser_closed_shows_the_desktop", ok && LogHas(op, "closed the browser"), op.Pc.Summary());
            a = HostAsk("browser", r => url = r);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.BrowserOpen && op.Pc.Url == url, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("visits_listed", op.Pc.Visits.Count >= 4, op.Pc.Visits.Count + " recent visits on the console");
            plugin.Console.ShowMap = false; // the left panel's PC tab (the building map is the default tab)
            IEnumerator shot = Screenshot(1280, 720, "smoke-operator-intel-browser-720.png");
            while (shot.MoveNext()) yield return null;

            // Wifi and the police trace
            string net = null;
            a = HostAsk("wifi", r => net = r);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.Online && op.Pc.Network == net && op.Pc.Trace == TraceStatus.Waiting, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_follows_the_network_switch", ok && LogHas(op, "Online on " + net), op.Pc.Summary());
            a = HostAsk("trace65", null);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.Trace == TraceStatus.Running && op.Pc.TraceSecondsLeft <= 65, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("trace_runs", ok && LogHas(op, "The threats began: police trace on " + net), op.Pc.Summary());
            if (!ok) yield break;
            shot = Screenshot(0, 0, "smoke-operator-intel-trace-720.png");
            while (shot.MoveNext()) yield return null;
            w = Wait(() => op.Pc.TraceSecondsLeft <= 58, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("log_at_60_s", ok && LogHas(op, "Police trace: 60 s left on " + net), op.Pc.TraceSecondsLeft + " s left");
            int states0 = op.PcStatesReceived;
            float t0 = Time.realtimeSinceStartup;
            w = Wait(() => op.Pc.TraceSecondsLeft <= 29, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            float rate = (op.PcStatesReceived - states0) / Mathf.Max(0.1f, Time.realtimeSinceStartup - t0);
            report.Add("states_tick_once_a_second", rate > 0.7f && rate < 1.6f, (op.PcStatesReceived - states0) + " states in " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s while only the countdowns changed");
            report.Add("log_at_30_s", ok && LogHasAlert(op, "Police trace: 30 s left on " + net), op.Pc.TraceSecondsLeft + " s left");
            shot = Screenshot(0, 0, "smoke-operator-intel-30s-720.png");
            while (shot.MoveNext()) yield return null;
            w = Wait(() => op.Pc.TraceSecondsLeft <= 9, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("log_at_10_s", ok && LogHasAlert(op, "Police trace: 10 s left on " + net), op.Pc.TraceSecondsLeft + " s left, level " + PcCountdown.Level(op.Pc.TraceSecondsLeft));
            shot = Screenshot(0, 0, "smoke-operator-intel-10s-720.png");
            while (shot.MoveNext()) yield return null;
            a = HostAsk("offline", null);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.Trace == TraceStatus.Offline && op.Pc.HasHotNetwork, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            int kept = op.Pc.HotSecondsLeft;
            report.Add("offline_pauses_the_trace", ok && kept > 0 && kept <= 9 && op.Pc.HotNetwork == net && LogHas(op, "Offline: trace paused"),
                op.Pc.HotNetwork + " keeps " + kept + " s for " + op.Pc.HotExpiresIn + " s");
            shot = Screenshot(1920, 1080, "smoke-operator-intel-offline-1080.png");
            while (shot.MoveNext()) yield return null;
            a = HostAsk("online", null);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.Trace == TraceStatus.Running, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            int resumedAt = op.Pc.TraceSecondsLeft;
            a = HostAsk("offline", null); // before the roll
            while (a.MoveNext()) yield return null;
            report.Add("reconnect_resumes_the_trace", ok && resumedAt <= kept && LogHas(op, "Back on " + net + ": the trace resumes"), "resumed at " + resumedAt + " s (kept " + kept + " s)");

            // Keys (0.13.3): a first visit of a key site is not a found key; the key sound of a click on it is.
            float coins = op.Pc.Coins;
            int keys = op.Pc.KeysFound, sites = op.Pc.KeySites;
            string site = null, click = null, miss = null;
            a = HostAsk("keysite", x => site = x);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.KeySites == sites + 1, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            string lineVisit = plugin.Console.PcKeyLineText;
            bool visitOk = ok && op.Pc.KeysFound == keys && !LogHas(op, "The hacker found a key") && lineVisit == KeyTally.Line(keys, sites + 1);
            a = HostAsk("keymiss", x => miss = x);
            while (a.MoveNext()) yield return null;
            a = HostAsk("keyclick", x => click = x);
            while (a.MoveNext()) yield return null;
            a = HostAsk("coins", null);
            while (a.MoveNext()) yield return null;
            w = Wait(() => op.Pc.KeysFound == keys + 1 && Mathf.Abs(op.Pc.Coins - coins - 25f) < 0.01f, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            string lineFound = plugin.Console.PcKeyLineText;
            report.Add("key_site_visit_is_not_a_found_key", visitOk && site != "none" && miss != null && miss.EndsWith(",0"),
                "site " + (site != null && site.Length > 0 ? "(a tapped site)" : "-") + ", sites " + sites + " -> " + op.Pc.KeySites + ", line '" + lineVisit + "', sound on a page without a key: " + miss);
            report.Add("keys_and_coins", ok && click != null && click.EndsWith(",1") && LogHas(op, "The hacker found a key (" + (keys + 1) + " of 8)")
                && lineFound == KeyTally.Line(keys + 1, sites + 1),
                "click " + click + ", keys " + keys + " -> " + op.Pc.KeysFound + ", line '" + lineFound + "', coins " + coins + " -> " + op.Pc.Coins);

            // A connection drop: the console keeps its log and gets a fresh PC state, no visit is logged twice.
            int opened = LogCount(op, "Hacker opened");
            int before = op.PcStatesReceived;
            s.SimulateLoss("smoke: simulated network loss");
            w = Wait(() => s.Guest != null && s.Guest.IsConnected && s.Guest.Welcome.Resumed && op.PcStatesReceived > before, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            report.Add("pc_state_after_a_resume", ok && op.Pc != null && op.Pc.BrowserOpen && LogCount(op, "Hacker opened") == opened,
                "states " + before + " -> " + op.PcStatesReceived + ", 'Hacker opened' lines " + opened + " -> " + LogCount(op, "Hacker opened"));

            shot = Screenshot(0, 0, "smoke-operator-intel-1080.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1280, 720, "smoke-operator-intel-720.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(960, 540, false);

            report.Fact("pc_states_received", op.PcStatesReceived);
            report.Fact("log_lines", op.Log.Count);
            for (int i = 0; i < op.Log.Count; i++) report.Fact("log." + i, op.Log[i].Clock + " " + op.Log[i].Text);
            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());

            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        /// <summary>Asks the host to do a step and hands the ack's detail (null without one) to <paramref name="answer"/>.</summary>
        IEnumerator HostAsk(string cmd, Action<string> answer)
        {
            plugin.Session.SendChat("smoke:op:" + cmd);
            string line = null;
            bool ok = false;
            IEnumerator w = Wait(() => (line = TakeInbox("smoke:ack:" + cmd)) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok) report.Add("host_did_" + cmd, false, "no ack");
            string prefix = "smoke:ack:" + cmd + ":";
            if (answer != null) answer(ok && line.StartsWith(prefix, StringComparison.Ordinal) ? line.Substring(prefix.Length) : null);
        }

        /// <summary>The host's websites (none when the cloud is not there).</summary>
        static IEnumerable<WebSiteDefinition> SmokeSites()
        {
            List<WebSiteDefinition> all = GameManager.TheCloud != null ? Traverse.Create(GameManager.TheCloud).Field<List<WebSiteDefinition>>("Websites").Value : null;
            if (all == null) yield break;
            foreach (WebSiteDefinition d in all) if (d != null) yield return d;
        }

        static bool LogHasAlert(OperatorGuest op, string part)
        {
            foreach (OperatorGuest.LogLine l in op.Log) if (l.Alert && l.Text.Contains(part)) return true;
            return false;
        }

        static int LogCount(OperatorGuest op, string part)
        {
            int n = 0;
            foreach (OperatorGuest.LogLine l in op.Log) if (l.Text.Contains(part)) n++;
            return n;
        }
    }
}
