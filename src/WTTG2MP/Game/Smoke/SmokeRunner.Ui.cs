using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "ui" (UI overhaul, two instances in mode Operator): every mod screen is shown and captured at 1280x720 and
    /// 1920x1080 (BepInEx/wttg2mp/smoke-ui-*.png): the host's lobby on the title, the guest's console with a normal feed, an
    /// IR feed (the host's lights off), a blackout (NO SIGNAL), a threat (the doll maker: banner and glitch), the building map
    /// with the threat on it, the hacker's PC tab, the F8 lobby on both tabs, and on the host the operator's ping banner and
    /// toast. The guest also checks the click path (an EventSystem raycast at a thumbnail and at a map icon finds the mod's
    /// button, and a click on it selects that camera) and measures its frame rate with the console UI shown and hidden.
    /// Host commands: "smoke:op:", "smoke:th:" as in the building smoke, plus "smoke:ui:hostshots".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        IEnumerator UiHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            w = Wait(() => plugin.Lobby.TabShown != null, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            IEnumerator shot = Screenshot(1280, 720, "smoke-ui-lobby-title-host-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-lobby-title-host-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            report.Add("lobby_on_the_title", plugin.Lobby.Visible && plugin.Lobby.TabShown != null, "tab " + plugin.Lobby.TabShown + ", " + UiTheme.FontSummary);
            report.Fact("ui_fonts_loaded_on_title", UiTheme.LoadedFonts);
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke ui host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            w = Wait(() => plugin.HostSync.Sending && plugin.ActorsHost.Sender.FullSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("world_and_actors_sent", ok, plugin.ActorsHost.Registry.Count + " actors");
            if (!ok) yield break;
            report.Fact("ui_fonts_host_live", UiTheme.FontSummary);

            float giveUp = Time.realtimeSinceStartup + 900f;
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
                if (line.StartsWith("smoke:op:", StringComparison.Ordinal))
                {
                    string cmd = line.Substring("smoke:op:".Length);
                    string detail = cmd == "lightsoff" || cmd == "lightson" ? SwitchApartmentLights(cmd == "lightson") : HostCommand(cmd);
                    yield return null;
                    yield return null;
                    s.SendChat("smoke:ack:" + cmd + (detail != null ? ":" + detail : ""));
                }
                else if (line.StartsWith("smoke:th:", StringComparison.Ordinal))
                {
                    string cmd = line.Substring("smoke:th:".Length);
                    string detail = ThreatCommand(cmd);
                    yield return null;
                    yield return null;
                    s.SendChat("smoke:tack:" + cmd + ":" + (detail ?? ""));
                }
                else if (line.StartsWith("smoke:pc:", StringComparison.Ordinal))
                {
                    string cmd = line.Substring("smoke:pc:".Length);
                    string detail = IntelCommand(cmd);
                    yield return null;
                    yield return null; // the PC state of this frame goes out first
                    s.SendChat("smoke:ack:" + cmd + (detail != null ? ":" + detail : ""));
                }
                else if (line == "smoke:ui:hostshots")
                {
                    // The operator's ping (5 s) and the toast of the applied action, at both sizes.
                    bool pingAt720 = plugin.Toasts.PingVisible;
                    shot = Screenshot(1280, 720, "smoke-ui-host-ping-720.png");
                    while (shot.MoveNext()) yield return null;
                    bool pingStill = plugin.Toasts.PingVisible;
                    shot = Screenshot(1920, 1080, "smoke-ui-host-ping-1080.png");
                    while (shot.MoveNext()) yield return null;
                    report.Add("host_ping_banner_and_toast_shown", pingAt720 && pingStill && plugin.Toasts.Shown > 0,
                        "ping visible " + pingAt720 + "/" + pingStill + ", last ping '" + plugin.Toasts.LastPing + "', toasts " + plugin.Toasts.Shown + " (last '" + plugin.Toasts.LastToast + "')");
                    Screen.SetResolution(1280, 720, false);
                    s.SendChat("smoke:ack:hostshots");
                }
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Add("host_never_raided", EnemyManager.State != ENEMY_STATE.POILCE && !safetyDisconnect, "enemy mutex " + EnemyManager.State);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        // ---------------------------------------------------------------- guest

        IEnumerator UiGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            UI.OperatorConsole con = plugin.Console;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            // The guest's lobby on the title, joined and waiting for the host's game (a fact: the host may already be loading).
            foreach (int height in new[] { 720, 1080 })
            {
                if (GameBridge.Phase != GamePhase.Title || !plugin.Lobby.Visible) break;
                IEnumerator t = Screenshot(height == 720 ? 1280 : 1920, height, "smoke-ui-lobby-title-guest-" + height + ".png");
                while (t.MoveNext()) yield return null;
                report.Fact("lobby_title_guest_" + height, GameBridge.Phase + ", lobby " + (plugin.Lobby.Visible ? "shown" : "hidden"));
            }
            Screen.SetResolution(1280, 720, false);
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged && con.Visible && op.HostAvatar != null && op.Pc != null, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_ui_on", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(2.5f);
            while (d.MoveNext()) yield return null;

            UiRoot root = UiRoot.Get();
            report.Fact("ui_fonts", UiTheme.FontSummary);
            report.Fact("ui_fonts_loaded", UiTheme.LoadedFonts);
            report.Fact("ui_canvas", root.Width.ToString("0") + "x" + root.Height.ToString("0") + " at scale " + root.Scale.ToString("0.00") + " for " + Screen.width + "x" + Screen.height);
            EventSystem es = EventSystem.current;
            report.Add("event_system_ready", es != null && es.currentInputModule != null,
                (es != null ? es.name + " / " + (es.currentInputModule != null ? es.currentInputModule.GetType().Name : "no input module") : "none") + (root.OwnEventSystemActive ? " (the mod's own)" : " (the game's)"));
            report.Add("big_view_glitch_ready", con.BigViewGlitch.Available, "the game's effects: " + con.BigViewGlitch.Effects);

            // Click path: the EventSystem's own raycast finds the mod's buttons, and a click selects the camera.
            op.ShowPage(0);
            op.Select(0);
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            IEnumerator c = ClickCheck("thumbnail_click_selects_camera", con.ThumbScreenPoint(2), op, op.Board.PageCameras(0)[2], "Thumb2");
            while (c.MoveNext()) yield return null;
            int mapCam = op.Board.PageCameras(1).Count > 0 ? op.Board.PageCameras(1)[0] : 5;
            c = ClickCheck("map_icon_click_selects_camera", con.MapIconScreenPoint(mapCam), op, mapCam, "Cam" + (mapCam + 1));
            while (c.MoveNext()) yield return null;

            // 1. The console with a normal feed.
            op.Select(0);
            d = Delay(1.6f);
            while (d.MoveNext()) yield return null;
            report.Add("main_room_live", op.SignalOf(0) == FeedSignal.Live, "main room " + op.SignalOf(0));
            IEnumerator shot = Screenshot(1280, 720, "smoke-ui-console-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-console-1080.png");
            while (shot.MoveNext()) yield return null;

            // Frame rate with the console UI shown and hidden (1280x720, vsync off), four pairs, alternating.
            Screen.SetResolution(1280, 720, false);
            IEnumerator f = MeasureUiFps(con);
            while (f.MoveNext()) yield return null;

            // 2. IR: the host's apartment lights off.
            c = HostDoes("lightsoff");
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.SignalOf(0) == FeedSignal.Infrared && op.SignalOf(1) == FeedSignal.Infrared, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            op.Select(1);
            d = Delay(1.6f);
            while (d.MoveNext()) yield return null;
            report.Add("ir_feed_shown", ok && op.SignalOf(1) == FeedSignal.Infrared && op.NightVision.MainActive, "desk " + op.SignalOf(1) + ", big view IR " + op.NightVision.MainActive);
            shot = Screenshot(1280, 720, "smoke-ui-ir-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-ir-1080.png");
            while (shot.MoveNext()) yield return null;
            c = HostDoes("lightson");
            while (c.MoveNext()) yield return null;
            op.Select(0);
            w = Wait(() => op.SignalOf(0) == FeedSignal.Live, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;

            // 3. Blackout: NO SIGNAL on the breaker cameras.
            IEnumerator q = Req("ui_breaker_off", RemoteAction.BreakerOff, 0, RequestReason.Ok, () => !gm.Actual.PowerOn && op.FeedsDark, "the guest's power is off");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            report.Add("no_signal_shown", op.SignalOf(op.Selected) == FeedSignal.NoSignal, "big view " + op.SignalOf(op.Selected));
            shot = Screenshot(1280, 720, "smoke-ui-blackout-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-blackout-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            q = Req("ui_breaker_on", RemoteAction.BreakerOn, 0, RequestReason.Ok, () => gm.Actual.PowerOn && op.SignalOf(0) != FeedSignal.NoSignal, "power back");
            while (q.MoveNext()) yield return null;

            // 4. A threat: the doll maker at the door; the banner and the glitch.
            string info = null;
            int pulses = con.Glitch.Pulses, glitchFrames = con.BigViewGlitch.Frames;
            c = Th("dollmaker", r => info = r);
            while (c.MoveNext()) yield return null;
            op.Select(3); // the main door from the corridor
            w = Wait(() => op.Banner != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(0.4f);
            while (d.MoveNext()) yield return null;
            report.Add("threat_banner_and_glitch", ok && con.Glitch.Pulses > pulses && (!con.BigViewGlitch.Available || con.BigViewGlitch.Frames > glitchFrames),
                "banner '" + op.Banner + "', glitch pulses " + (con.Glitch.Pulses - pulses) + ", big-view glitch frames " + (con.BigViewGlitch.Frames - glitchFrames) + "; host: " + info);
            shot = GlitchShot(con, 1280, 720, "smoke-ui-threat-720.png");
            while (shot.MoveNext()) yield return null;
            shot = GlitchShot(con, 1920, 1080, "smoke-ui-threat-1080.png");
            while (shot.MoveNext()) yield return null;

            // 5. The building map with the threat on it (the glitch settled).
            w = Wait(() => HasMarker(op, MarkerKind.DollMaker), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("map_shows_the_threat", ok, MarkerText(op));
            d = Delay(GlitchModel.PulseSeconds);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(1280, 720, "smoke-ui-map-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-map-1080.png");
            while (shot.MoveNext()) yield return null;
            // The second page of feeds (the review saw only MAIN).
            op.ShowPage(1);
            shot = Screenshot(1280, 720, "smoke-ui-floors-720.png");
            while (shot.MoveNext()) yield return null;
            report.Add("page_two_shown", op.Board.Page == 1, op.Board.PageName(op.Board.Page) + ", " + op.Board.Visible.Count + " feeds");
            op.ShowPage(0);
            c = Th("dollmakerend", null);
            while (c.MoveNext()) yield return null;

            // 6. The hacker's PC tab, with a page open and the police trace counting down.
            foreach (string cmd in new[] { "browser", "wifi", "trace65" })
            {
                c = PcDoes(cmd);
                while (c.MoveNext()) yield return null;
            }
            w = Wait(() => op.Pc != null && op.Pc.Trace == TraceStatus.Running && op.Pc.BrowserOpen, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("pc_trace_counting", ok, op.Pc != null ? op.Pc.Summary() : "no PC state");
            con.ShowMap = false;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(1280, 720, "smoke-ui-pc-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-pc-1080.png");
            while (shot.MoveNext()) yield return null;
            con.ShowSiteUrls = true;
            shot = Screenshot(1280, 720, "smoke-ui-pc-urls-720.png");
            while (shot.MoveNext()) yield return null;
            con.ShowSiteUrls = false;
            con.ShowMap = true;
            Screen.SetResolution(1280, 720, false);
            c = PcDoes("offline");
            while (c.MoveNext()) yield return null;

            // 7. The operator switches a light (a toast on the host) and pings the hacker: the host captures both.
            if (op.LightOrder.Count > 0)
            {
                q = Req("ui_light_for_the_toast", RemoteAction.ToggleLight, op.LightOrder[0], RequestReason.Ok, null, null);
                while (q.MoveNext()) yield return null;
            }
            q = Req("ui_ping", RemoteAction.PingHacker, 0, RequestReason.Ok, null, null);
            while (q.MoveNext()) yield return null;
            plugin.Session.SendChat("smoke:ui:hostshots");
            w = Wait(() => TakeInbox("smoke:ack:hostshots") != null, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_captured_the_ping", ok, null);

            // 8. The F8 lobby, both tabs.
            plugin.Lobby.ShowTab("steam");
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            report.Add("lobby_open_on_the_steam_tab", plugin.Lobby.Visible && plugin.Lobby.TabShown == "steam", "tab " + plugin.Lobby.TabShown + ", Steam " + (Steam.SteamGate.Available ? "available" : "not available (" + Steam.SteamGate.UnavailableReason + ")"));
            shot = Screenshot(1280, 720, "smoke-ui-lobby-steam-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-ui-lobby-steam-1080.png");
            while (shot.MoveNext()) yield return null;
            plugin.Lobby.ShowTab("direct");
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            report.Add("lobby_direct_tab", plugin.Lobby.TabShown == "direct", null);
            shot = Screenshot(1920, 1080, "smoke-ui-lobby-direct-1080.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1280, 720, "smoke-ui-lobby-direct-720.png");
            while (shot.MoveNext()) yield return null;
            if (plugin.Lobby.Open) plugin.Lobby.Toggle();
            d = Delay(0.3f);
            while (d.MoveNext()) yield return null;
            report.Add("lobby_closes", !plugin.Lobby.Visible, null);

            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);

            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
            report.Add("console_ui_off_on_the_title", !op.Engaged && !con.Visible, null);
        }

        /// <summary>A PC command on the host (the intel smoke's: browser, wifi, trace65, offline), waits for its ack.</summary>
        IEnumerator PcDoes(string cmd)
        {
            plugin.Session.SendChat("smoke:pc:" + cmd);
            bool ok = false;
            IEnumerator w = Wait(() => TakeInbox("smoke:ack:" + cmd) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok) report.Add("host_did_pc_" + cmd, false, "no ack");
        }

        /// <summary>
        /// Raycasts like the EventSystem at <paramref name="screen"/>: the hit must be the expected button (or inside it); then
        /// sends it a pointer click and checks that the camera is selected.
        /// </summary>
        IEnumerator ClickCheck(string name, Vector2 screen, OperatorGuest op, int expectCamera, string expectObject)
        {
            GameObject hit = UiRoot.Hit(screen);
            GameObject button = hit;
            while (button != null && button.GetComponent<UnityEngine.UI.Button>() == null) button = button.transform.parent != null ? button.transform.parent.gameObject : null;
            bool found = button != null && button.name.IndexOf(expectObject, StringComparison.Ordinal) >= 0;
            if (found)
            {
                var data = new PointerEventData(EventSystem.current) { position = screen, button = PointerEventData.InputButton.Left };
                ExecuteEvents.Execute(button, data, ExecuteEvents.pointerClickHandler);
            }
            yield return null;
            report.Add(name, found && op.Selected == expectCamera,
                "at " + screen.x.ToString("0") + "," + screen.y.ToString("0") + " hit '" + (hit != null ? hit.name : "nothing") + "' button '" + (button != null ? button.name : "none") + "', selected " + (op.Selected + 1) + " (expected " + (expectCamera + 1) + ")");
        }

        /// <summary>Resizes, re-fires the threat glitch and captures while it runs.</summary>
        IEnumerator GlitchShot(UI.OperatorConsole con, int width, int height, string file)
        {
            Screen.SetResolution(width, height, false);
            IEnumerator d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            con.PulseGlitch();
            d = Delay(0.18f);
            while (d.MoveNext()) yield return null;
            report.Fact("glitch_at." + file, con.BigViewGlitch.Intensity.ToString("0.00", Inv));
            IEnumerator shot = Screenshot(0, 0, file);
            while (shot.MoveNext()) yield return null;
        }

        /// <summary>
        /// Frames per second with the console UI shown and hidden, 3 s each, four pairs, alternating (vsync off); the check is the
        /// median of the pairs' extra milliseconds per frame against <see cref="FrameCost.BudgetMs"/> (a share of the frame
        /// is noise at the smoke's 160-220 fps, see FrameCost). The feeds render in both modes; their rate and CPU time per
        /// window and the LOD groups each shown feed switches on are facts.
        /// </summary>
        IEnumerator MeasureUiFps(UI.OperatorConsole con)
        {
            OperatorGuest op = plugin.OperatorGuest;
            // the game's DistanceLOD groups each feed of the shown page switches on: the camera fixes' rule (ViewLods.Shows) and
            // the spot-only rule before them
            var lodNotes = new List<string>();
            DistanceLOD[] lods = UnityEngine.Object.FindObjectsOfType<DistanceLOD>();
            foreach (int i in op.Board.PageCameras(op.Board.Page))
            {
                Vector3 p = CameraAnchors.Position(op.Anchors[i]);
                int spot = 0;
                foreach (DistanceLOD l in lods) if (ViewLods.BoxDistance(l, p) < ViewLods.CullDistance(l)) spot++;
                lodNotes.Add(op.Anchors[i].Name + " " + op.Feeds.NearLodCount(i) + " (spot only " + spot + ")");
            }
            report.Fact("fps.feed_lod_groups", string.Join("; ", lodNotes.ToArray()));
            int vsync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            const int Pairs = 4;
            var sums = new Dictionary<string, float> { { "ui shown", 0f }, { "ui hidden", 0f } };
            var pairCost = new List<double>();
            float pairShown = 0f;
            try
            {
                IEnumerator d = Delay(1.5f);
                while (d.MoveNext()) yield return null;
                for (int round = 0; round < Pairs; round++)
                    foreach (string mode in new[] { "ui shown", "ui hidden" })
                    {
                        con.Hidden = mode == "ui hidden";
                        d = Delay(1f);
                        while (d.MoveNext()) yield return null;
                        int frames = 0, renders0 = op.Feeds.TotalRenders;
                        double ms0 = op.Feeds.RenderMs;
                        float worst = 0f, t0 = Time.realtimeSinceStartup, last = t0;
                        while (Time.realtimeSinceStartup - t0 < 3f)
                        {
                            yield return null;
                            float now = Time.realtimeSinceStartup;
                            worst = Mathf.Max(worst, now - last);
                            last = now;
                            frames++;
                        }
                        float fps = frames / (Time.realtimeSinceStartup - t0);
                        sums[mode] += fps / Pairs;
                        if (mode == "ui shown") pairShown = fps;
                        else pairCost.Add(FrameCost.MsPerFrame(pairShown, fps));
                        float span = Time.realtimeSinceStartup - t0;
                        int feedRenders = op.Feeds.TotalRenders - renders0;
                        double feedMs = op.Feeds.RenderMs - ms0;
                        report.Fact("fps." + mode + "." + (round + 1), fps.ToString("0.0", Inv) + " fps, worst frame " + (worst * 1000f).ToString("0", Inv) + " ms; feeds "
                            + (feedRenders / span).ToString("0.0", Inv) + " renders/s, " + (feedRenders > 0 ? feedMs / feedRenders : 0).ToString("0.00", Inv) + " ms CPU each, "
                            + (feedMs / span).ToString("0.0", Inv) + " ms/s");
                    }
            }
            finally
            {
                con.Hidden = false;
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = target;
            }
            float shown = sums["ui shown"], hidden = sums["ui hidden"];
            report.Fact("fps.ui_cost", ((1f - shown / Mathf.Max(1f, hidden)) * 100f).ToString("0.0", Inv) + " % (shown " + shown.ToString("0.0", Inv) + " vs hidden " + hidden.ToString("0.0", Inv) + " fps)");
            double cost = FrameCost.Median(pairCost);
            var each = new List<string>();
            foreach (double c in pairCost) each.Add(c.ToString("0.00", Inv));
            report.Add("ui_costs_under_a_tenth_of_a_60_fps_frame", cost <= FrameCost.BudgetMs, "median " + cost.ToString("0.00", Inv) + " ms per frame (pairs " + string.Join(", ", each.ToArray())
                + " ms; budget " + FrameCost.BudgetMs.ToString("0.00", Inv) + " ms); shown " + shown.ToString("0.0", Inv) + " fps, hidden " + hidden.ToString("0.0", Inv) + " fps");
        }
    }
}
