using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "building" (building cameras, two instances in mode Operator): the guest's console comes up with every
    /// building camera on its pages; the guest measures its frame rate with the thumbnails as 0.6.0 refreshed them (one
    /// per frame), at the new low rate, with none, and with every camera rendered every frame; it cycles every camera
    /// (a screenshot each, smoke-building-cam-NN.png, the building map beside it) and checks that a click on each map
    /// icon picks its camera and that only the visible page's thumbnails refresh. The host switches its apartment's lights
    /// off (the apartment cameras go infrared), cuts the breaker (the apartment cameras go "no signal", the building's
    /// stay on), places a motion sensor and calls the doll maker and a cult figure, which must show on the map. Host
    /// commands: "smoke:op:" (operator smoke commands plus lightsoff/lightson) and "smoke:th:" (threat smoke commands).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        IEnumerator BuildingHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke building host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            // No threats of the game's own during the run.
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            w = Wait(() => plugin.HostSync.Sending && plugin.ActorsHost.Sender.FullSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("world_and_actors_sent", ok, plugin.ActorsHost.Registry.Count + " actors");
            if (!ok) yield break;

            float giveUp = Time.realtimeSinceStartup + 900f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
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
                    yield return null; // this frame's world deltas go out first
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
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("operator_requests_applied", plugin.OperatorHost.Applied);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        /// <summary>Every wall switch of the host's world to on or off (power stays on); returns how many were flipped.</summary>
        string SwitchApartmentLights(bool on)
        {
            int n = 0;
            foreach (LightTrigger t in UnityEngine.Object.FindObjectsOfType<LightTrigger>())
                if (t.LightsAreOn != on)
                {
                    AccessTools.Method(typeof(LightTrigger), "triggerLights").Invoke(t, null);
                    n++;
                }
            return n + " switches " + (on ? "on" : "off") + ", power " + EnvironmentManager.PowerState;
        }

        // ---------------------------------------------------------------- guest

        IEnumerator BuildingGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            // The pictures of an earlier run (another camera count leaves stale numbers behind, review camfix I-3).
            foreach (string old in Directory.GetFiles(Plugin.DataDir, "smoke-building-cam-*.png")) File.Delete(old);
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
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged && op.HostAvatar != null, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(2f);
            while (d.MoveNext()) yield return null;

            CameraBoard board = op.Board;
            long cap = Math.Max(1, plugin.Cfg.FeedMemoryMB.Value) * 1024L * 1024L;
            report.Add("building_cameras_loaded", board.Count == CameraTable.Defaults().Count && board.PageCount == 3,
                board.Count + " cameras on " + board.PageCount + " pages (" + board.PageName(0) + " " + board.PageCameras(0).Count + ", " + board.PageName(1) + " "
                + board.PageCameras(1).Count + ", " + board.PageName(2) + " " + board.PageCameras(2).Count + ")");
            report.Add("thumbnail_memory_under_the_cap", op.Feeds.TextureBytes <= cap, op.Feeds.ThumbWidth + "x" + op.Feeds.ThumbHeight + " x " + AnchorFile.PageSize
                + " slots = " + (op.Feeds.TextureBytes / 1024) + " KB, cap " + (cap / 1024) + " KB");
            report.Add("night_vision_ready", op.NightVision.Available, op.NightVision.Problem ?? "the game's Colorful effects and UI/Default found");

            // The map: an icon per camera, and a click on each picks that camera.
            List<MapCameraIcon> icons = op.CameraIcons;
            var missed = new List<string>();
            foreach (MapCameraIcon ic in icons)
                if (BuildingMapLayout.CameraAt(icons, ic.U, ic.V, 8f) != ic.Camera) missed.Add(op.Anchors[ic.Camera].Name);
            report.Add("map_icon_per_camera_and_clicks_pick_it", icons.Count == board.Count && missed.Count == 0,
                icons.Count + " icons" + (missed.Count > 0 ? ", a click misses: " + string.Join(", ", missed.ToArray()) : ""));
            report.Add("map_shows_the_hacker", HasMarker(op, MarkerKind.Hacker), MarkerText(op));

            IEnumerator shot = Screenshot(1280, 720, "smoke-building-map-720.png");
            while (shot.MoveNext()) yield return null;

            // Frame rate, 1280x720, vsync off: the thumbnails as 0.6.0 did them, the new rate, none, every camera every frame.
            IEnumerator f = MeasureFps(op);
            while (f.MoveNext()) yield return null;

            // Only the visible page refreshes.
            op.Select(0);
            op.ShowPage(1);
            int[] before = RenderCounts(op);
            d = Delay(3f);
            while (d.MoveNext()) yield return null;
            int[] after = RenderCounts(op);
            int other = 0, visible = 0;
            for (int i = 0; i < board.Count; i++)
                if (board.PageOf(i) == 1) visible += after[i] - before[i];
                else other += after[i] - before[i];
            float rate = Mathf.Clamp(plugin.Cfg.ThumbnailsPerSecond.Value, 0.5f, 60f);
            report.Add("only_the_visible_page_refreshes", other == 0 && visible >= rate * 1.5f && visible <= rate * 3.75f + 3,
                visible + " renders of page '" + board.PageName(1) + "' in 3 s (set " + rate + "/s), " + other + " of the other pages");
            shot = Screenshot(0, 0, "smoke-building-page-floors.png");
            while (shot.MoveNext()) yield return null;
            op.ShowPage(2);
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-building-page-ground.png");
            while (shot.MoveNext()) yield return null;

            // Every camera inside the space it names (CameraCheck: not in a wall, floor or ceiling, no wall seen from behind,
            // nothing in the near clip, indoors not open to the sky, not just outside a DistanceLOD box its spot leaves off),
            // and the check really catches the three spots of 0.9.3 (in a ceiling, behind the street's walls, outside the
            // balcony's box).
            var misfits = new List<string>();
            foreach (AnchorSpec a in op.Anchors)
            {
                CameraFit fit = CameraCheck.Measure(a, 16f / 9f);
                report.Fact("fit." + a.Name, fit.Summary());
                if (!fit.Fits) misfits.Add(a.Name + ": " + fit.Problem);
            }
            report.Add("every_camera_inside_its_space", misfits.Count == 0, misfits.Count == 0 ? op.Anchors.Count + " cameras clear of walls, floors and ceilings, no wall seen from behind, none just outside a culled area"
                : string.Join("; ", misfits.ToArray()));
            var caught = new List<string>();
            foreach (KeyValuePair<AnchorSpec, AnchorSpec> r in CameraTable.Replaced())
            {
                CameraFit old = CameraCheck.Measure(r.Key, 16f / 9f);
                caught.Add(r.Key.Name + " " + (old.Fits ? "NOT CAUGHT" : "caught (" + old.Problem + ")"));
            }
            report.Add("camera_check_catches_the_old_spots", caught.Count == 3 && caught.TrueForAll(x => x.Contains(" caught (")), string.Join("; ", caught.ToArray()));

            // Every camera on the big screen at 1080p, with the map beside it.
            Screen.SetResolution(1920, 1080, false);
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            var dark = new List<string>();
            var irAtStart = new List<string>();
            for (int i = 0; i < board.Count; i++)
            {
                op.Select(i);
                d = Delay(1.6f); // the probe of the big view runs three times a second; the IR switch holds 1.5 s
                while (d.MoveNext()) yield return null;
                if (op.SignalOf(i) == FeedSignal.Infrared) irAtStart.Add(op.Anchors[i].Name);
                shot = Screenshot(0, 0, "smoke-building-cam-" + (i + 1).ToString("00") + ".png");
                while (shot.MoveNext()) yield return null;
                float mean;
                int lit = op.Feeds.Capture(i, false, null, out mean);
                report.Fact("cam." + (i + 1).ToString("00") + "." + op.Anchors[i].Name, FloorName(op.Anchors[i].Floor) + ", " + op.Anchors[i].PowerOrBuilding + ", " + op.SignalOf(i)
                    + ", " + lit + " lit px, mean " + mean.ToString("0.000", Inv) + ", " + board.Signal(i).LastMean.ToString("0.000", Inv) + " probed");
                if (lit < FeedRig.Width * FeedRig.Height / 50) dark.Add(op.Anchors[i].Name);
            }
            report.Add("every_camera_cycled_and_renders", dark.Count == 0, board.Count + " cameras on the big screen (smoke-building-cam-NN.png)" + (dark.Count > 0 ? "; dark: " + string.Join(", ", dark.ToArray()) : ""));
            IEnumerator fix = CameraFixShots(op);
            while (fix.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            report.Fact("infrared_with_the_lights_as_they_are", irAtStart.Count == 0 ? "none" : string.Join(", ", irAtStart.ToArray()));

            // Night vision: the apartment's lights off, power on.
            op.Select(0);
            IEnumerator c = HostDoes("lightsoff");
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.SignalOf(0) == FeedSignal.Infrared && op.SignalOf(1) == FeedSignal.Infrared, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            report.Add("lights_off_switches_to_infrared", ok && op.NightVision.MainActive && gm.Actual.PowerOn,
                "main room " + op.SignalOf(0) + " (probe " + board.Signal(0).LastMean.ToString("0.000", Inv) + ", lit baseline " + board.Signal(0).Baseline.ToString("0.000", Inv)
                + "), desk " + op.SignalOf(1) + ", big view IR " + op.NightVision.MainActive + ", power " + (gm.Actual.PowerOn ? "on" : "off"));
            shot = Screenshot(0, 0, "smoke-building-ir-720.png");
            while (shot.MoveNext()) yield return null;
            // Lights off: the breaker cameras at 1080p (the building's own cameras do not change with the switches).
            Screen.SetResolution(1920, 1080, false);
            for (int i = 0; i < board.Count; i++)
            {
                if (op.Anchors[i].PowerOrBuilding != CameraPower.Breaker) continue;
                op.Select(i);
                d = Delay(1.6f);
                while (d.MoveNext()) yield return null;
                shot = Screenshot(0, 0, "smoke-building-cam-" + (i + 1).ToString("00") + "-lights-off.png");
                while (shot.MoveNext()) yield return null;
            }
            Screen.SetResolution(1280, 720, false);
            op.Select(0);
            op.Select(1);
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-building-ir-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            foreach (int i in new[] { 0, 1, 2 })
            {
                float m1, m2;
                string tag = op.Anchors[i].Name.Replace(' ', '-').ToLowerInvariant();
                op.Feeds.Capture(i, false, Path.Combine(Plugin.DataDir, "smoke-building-ir-feed-" + tag + "-normal.png"), out m1);
                op.Feeds.Capture(i, true, Path.Combine(Plugin.DataDir, "smoke-building-ir-feed-" + tag + ".png"), out m2);
                report.Fact("ir_feed." + tag, "normal mean " + m1.ToString("0.000", Inv) + ", IR mean " + m2.ToString("0.000", Inv));
            }
            c = HostDoes("lightson");
            while (c.MoveNext()) yield return null;
            op.Select(0);
            w = Wait(() => op.SignalOf(0) == FeedSignal.Live, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("lights_on_ends_infrared", ok && !op.NightVision.MainActive, "main room " + op.SignalOf(0) + ", probe " + board.Signal(0).LastMean.ToString("0.000", Inv));

            // Blackout: the breaker cameras lose their picture, the building's stay on and keep refreshing.
            IEnumerator q = Req("breaker_off", RemoteAction.BreakerOff, 0, RequestReason.Ok, () => !gm.Actual.PowerOn && op.FeedsDark, "the guest's power is off");
            while (q.MoveNext()) yield return null;
            before = RenderCounts(op);
            d = Delay(2.5f);
            while (d.MoveNext()) yield return null;
            after = RenderCounts(op);
            int breakerRenders = 0, buildingRenders = 0, noSignal = 0, breakerCams = 0, buildingDead = 0;
            for (int i = 0; i < board.Count; i++)
            {
                bool breaker = op.Anchors[i].PowerOrBuilding == CameraPower.Breaker;
                if (breaker)
                {
                    breakerCams++;
                    breakerRenders += after[i] - before[i];
                    if (op.SignalOf(i) == FeedSignal.NoSignal) noSignal++;
                }
                else
                {
                    buildingRenders += after[i] - before[i];
                    if (op.SignalOf(i) == FeedSignal.NoSignal) buildingDead++;
                }
            }
            report.Add("blackout_cuts_the_breaker_cameras_only", noSignal == breakerCams && breakerRenders == 0 && buildingDead == 0 && buildingRenders > 0,
                noSignal + " of " + breakerCams + " breaker cameras no signal (" + breakerRenders + " renders), building cameras: " + buildingDead + " without signal, " + buildingRenders + " renders in 2.5 s");
            shot = Screenshot(0, 0, "smoke-building-blackout.png");
            while (shot.MoveNext()) yield return null;
            op.Select(5);
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-building-blackout-stairwell.png");
            while (shot.MoveNext()) yield return null;
            q = Req("breaker_on", RemoteAction.BreakerOn, 0, RequestReason.Ok, () => gm.Actual.PowerOn && op.SignalOf(0) != FeedSignal.NoSignal, "power and the apartment cameras back");
            while (q.MoveNext()) yield return null;

            // Markers: a motion sensor, then the doll maker at the door and a cult figure in the apartment.
            c = HostDoes("sensor");
            while (c.MoveNext()) yield return null;
            w = Wait(() => HasMarker(op, MarkerKind.Sensor), 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("map_shows_the_sensor", ok, MarkerText(op));

            string info = null;
            c = Th("dollmaker", r => info = r);
            while (c.MoveNext()) yield return null;
            op.Select(3); // the main door from the corridor
            w = Wait(() => HasMarker(op, MarkerKind.DollMaker), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            report.Add("map_shows_the_doll_maker", ok && MarkerOnFloor(op, MarkerKind.DollMaker, 8), "host: " + info + "; " + MarkerText(op));
            shot = Screenshot(1280, 720, "smoke-building-map-threat-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-building-map-threat-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            c = Th("dollmakerend", null);
            while (c.MoveNext()) yield return null;
            // The doll maker's threat runs on until the game's marker check (ThreatTracker.Reconcile), and the smoke does not
            // walk him away, so he still stands at the door: his marker stays.
            report.Fact("doll_maker_after_power_on", MarkerText(op));

            c = Th("cult", r => info = r);
            while (c.MoveNext()) yield return null;
            op.Select(0);
            w = Wait(() => HasMarker(op, MarkerKind.Cult), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            report.Add("map_shows_the_cult", ok, "host: " + info + "; " + MarkerText(op));
            shot = Screenshot(0, 0, "smoke-building-map-cult.png");
            while (shot.MoveNext()) yield return null;
            c = Th("cultend", null);
            while (c.MoveNext()) yield return null;

            // The hacker's PC tab still works (key M flips the left panel).
            plugin.Console.ShowMap = false;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-building-pc-tab.png");
            while (shot.MoveNext()) yield return null;
            plugin.Console.ShowMap = true;

            report.Fact("feed_renders_total", op.Feeds.TotalRenders);
            report.Fact("feed_probes_total", op.Feeds.Probes);
            report.Fact("feed_ir_renders_total", op.Feeds.IrRenders);
            report.Fact("ir_passes_total", op.NightVision.Passes);
            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);

            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
            report.Add("console_off_on_the_title", !op.Engaged && op.Feeds.Count == 0, null);
        }

        /// <summary>
        /// Frames per second over 5 s in four feed modes (vsync and the frame cap off for the measurement): "0.6.0" one
        /// thumbnail per frame (60/s, as 0.6.0 refreshed its strip), "new" the default rate, "none" (0.5/s), and "all
        /// live" every one of the cameras rendered each frame on top of the default (the cost the paging avoids).
        /// </summary>
        IEnumerator MeasureFps(OperatorGuest op)
        {
            int vsync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            float rate = plugin.Cfg.ThumbnailsPerSecond.Value;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            op.Select(0);
            op.ShowPage(0);
            var results = new Dictionary<string, float>();
            var scratch = new RenderTexture(FeedRig.Width, FeedRig.Height, 16, RenderTextureFormat.ARGB32);
            scratch.Create();
            try
            {
                string[] modes = { "0.6.0", "new", "none", "all live" };
                foreach (string mode in modes)
                {
                    plugin.Cfg.ThumbnailsPerSecond.Value = mode == "0.6.0" ? 60f : mode == "none" ? 0.5f : rate;
                    IEnumerator d = Delay(1.5f);
                    while (d.MoveNext()) yield return null;
                    int frames = 0, renders0 = op.Feeds.TotalRenders;
                    float worst = 0f, t0 = Time.realtimeSinceStartup, last = t0;
                    while (Time.realtimeSinceStartup - t0 < 5f)
                    {
                        if (mode == "all live") op.Feeds.RenderAllOnce(scratch);
                        yield return null;
                        float now = Time.realtimeSinceStartup;
                        worst = Mathf.Max(worst, now - last);
                        last = now;
                        frames++;
                    }
                    float fps = frames / (Time.realtimeSinceStartup - t0);
                    results[mode] = fps;
                    report.Fact("fps." + mode, fps.ToString("0.0", Inv) + " fps, worst frame " + (worst * 1000f).ToString("0", Inv) + " ms, " + (op.Feeds.TotalRenders - renders0) + " feed renders in 5 s");
                }
            }
            finally
            {
                plugin.Cfg.ThumbnailsPerSecond.Value = rate;
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = target;
                scratch.Release();
                UnityEngine.Object.Destroy(scratch);
            }
            report.Add("fps_new_rate_not_below_0_6_0", results["new"] >= results["0.6.0"] * 0.97f,
                "new " + results["new"].ToString("0.0", Inv) + " vs 0.6.0 " + results["0.6.0"].ToString("0.0", Inv) + " vs none " + results["none"].ToString("0.0", Inv)
                + " vs all " + op.Anchors.Count + " live " + results["all live"].ToString("0.0", Inv) + " fps");
        }

        /// <summary>
        /// The cameras 0.9.4 moved, on the big screen at their old spot and at the new one (smoke-camfix-NAME-before/after.png,
        /// 1080p); the dropped street camera's old spot is shown on the alley camera. The anchor is moved for the shot and put back.
        /// </summary>
        IEnumerator CameraFixShots(OperatorGuest op)
        {
            foreach (KeyValuePair<AnchorSpec, AnchorSpec> r in CameraTable.Replaced())
            {
                string name = r.Value != null ? r.Value.Name : "Alley (from the street)";
                int i = -1;
                for (int k = 0; k < op.Anchors.Count && i < 0; k++) if (op.Anchors[k].Name == name) i = k;
                if (i < 0) continue;
                AnchorSpec a = op.Anchors[i];
                float[] keep = { a.X, a.Y, a.Z, a.Pitch, a.Yaw, a.Roll, a.Fov };
                string tag = r.Key.Name.Replace(' ', '-').ToLowerInvariant();
                op.Select(i);
                for (int pass = 0; pass < 2; pass++)
                {
                    AnchorSpec from = pass == 0 ? r.Key : a;
                    if (pass == 0)
                    {
                        a.X = from.X; a.Y = from.Y; a.Z = from.Z; a.Pitch = from.Pitch; a.Yaw = from.Yaw; a.Roll = from.Roll; a.Fov = from.Fov;
                    }
                    else
                    {
                        a.X = keep[0]; a.Y = keep[1]; a.Z = keep[2]; a.Pitch = keep[3]; a.Yaw = keep[4]; a.Roll = keep[5]; a.Fov = keep[6];
                    }
                    IEnumerator d = Delay(1.6f);
                    while (d.MoveNext()) yield return null;
                    IEnumerator shot = Screenshot(0, 0, "smoke-camfix-" + tag + (pass == 0 ? "-before" : "-after") + ".png");
                    while (shot.MoveNext()) yield return null;
                }
            }
        }

        static int[] RenderCounts(OperatorGuest op)
        {
            var n = new int[op.Anchors.Count];
            for (int i = 0; i < n.Length; i++) n[i] = op.Feeds.RenderCount(i);
            return n;
        }

        static bool HasMarker(OperatorGuest op, MarkerKind k)
        {
            foreach (MapMarker m in op.Markers) if (m.Kind == k) return true;
            return false;
        }

        /// <summary>The marker of this kind sits in the given floor's map row.</summary>
        static bool MarkerOnFloor(OperatorGuest op, MarkerKind k, int floor)
        {
            MapRow row = op.Map.RowOf(floor);
            foreach (MapMarker m in op.Markers) if (m.Kind == k && row != null && row.Rect.Contains(m.U, m.V)) return true;
            return false;
        }

        static string MarkerText(OperatorGuest op)
        {
            var parts = new List<string>();
            foreach (MapMarker m in op.Markers) parts.Add(m.Label + " at " + m.U.ToString("0", Inv) + "," + m.V.ToString("0", Inv));
            return parts.Count == 0 ? "no markers" : string.Join("; ", parts.ToArray());
        }

        static string FloorName(int floor) { return floor == 0 ? "street" : "floor " + floor; }
    }
}
