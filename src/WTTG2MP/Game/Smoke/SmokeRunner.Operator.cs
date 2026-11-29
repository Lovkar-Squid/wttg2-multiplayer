using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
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
    /// Smoke "operator" (plan M3, two instances, both started with -mp-mode=operator): the guest's console comes up
    /// (player locked, main camera on the first camera, no avatar sent), every camera feed renders, then the guest
    /// sends every remote action and checks the host's answer and that its mirrored world shows the result (light
    /// switch, main door lock/unlock/close, breaker off/on with the feeds going dark, knock, ping), plus refusals
    /// (already locked, cooldown, door open, enemy mutex LOCKED, remote actions turned off by the host). The host
    /// places and trips a motion sensor, raises a police warning and a cult mutex for the banner, and the guest drops
    /// its connection once to check that the console survives a resume. Then the hacker stands up and walks past the main
    /// room camera as the game model (M5 rerun): his face blurred on the big view, a feed, the thumbnails and in infrared,
    /// BepInEx/wttg2mp/smoke-operator-blur-*.png (the pmfeeds host commands "smoke:pm:..." move him). Control lines: the guest
    /// sends "smoke:op:&lt;command&gt;", the host does it and answers "smoke:ack:&lt;command&gt;"; "smoke:done" ends the host.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        IEnumerator OperatorHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            HostWorldSync sync = plugin.HostSync;
            OperatorHost oh = plugin.OperatorHost;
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
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke operator host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            GameMicChecks("host");
            IEnumerator f6 = AssistantKeyCheck("host");
            while (f6.MoveNext()) yield return null;
            w = Wait(() => sync.Sending && sync.Sender.SnapshotsSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("snapshot_sent_after_guest_ready", ok, null);
            if (!ok) yield break;

            int pingsSeen = 0;
            float giveUp = Time.realtimeSinceStartup + 360f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                MoveHacker(); // the blur steps walk the hacker past a camera (pmfeeds' host commands)
                if (plugin.Toasts.PingVisible && pingsSeen == 0)
                {
                    pingsSeen++;
                    ScreenCapture.CaptureScreenshot(Path.Combine(Plugin.DataDir, "smoke-operator-host-ping.png"));
                }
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
                if (line.StartsWith("smoke:pm:", StringComparison.Ordinal))
                {
                    string pm = line.Substring("smoke:pm:".Length);
                    string pmDetail;
                    try
                    {
                        pmDetail = PmCommand(pm);
                    }
                    catch (Exception e)
                    {
                        pmDetail = "error " + (e.InnerException ?? e).Message;
                        report.Add("host_pm_" + pm.Split(':')[0], false, (e.InnerException ?? e).ToString());
                    }
                    s.SendChat("smoke:pmack:" + pm.Split(':')[0] + ":" + pmDetail);
                    continue;
                }
                if (!line.StartsWith("smoke:op:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:op:".Length);
                string detail = HostCommand(cmd);
                yield return null;
                yield return null; // let this frame's world deltas go out first
                s.SendChat("smoke:ack:" + cmd + (detail != null ? ":" + detail : ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("operator_requests_applied", oh.Applied);
            report.Fact("operator_requests_refused", oh.Rejected);
            report.Fact("operator_states_sent", OperatorStatesSent());
            report.Fact("threat_events_sent", oh.ThreatEventsSent);
            report.Fact("trips_sent", oh.TripsSent);
            report.Fact("trip_calls", OperatorFeed.TripCalls);
            report.Add("host_applied_the_operator_actions", oh.Applied >= 8, oh.Applied + " applied, " + oh.Rejected + " refused");
            report.Add("host_toast_for_each_action", plugin.Toasts.Shown >= oh.Applied - oh.Pings, plugin.Toasts.Shown + " toasts (last: " + plugin.Toasts.LastToast + ")");
            report.Add("host_ping_and_knock", oh.Pings == 1 && oh.Knocks == 1 && pingsSeen == 1, "pings " + oh.Pings + " (warning shown " + pingsSeen + "), knocks " + oh.Knocks + ", ping text '" + plugin.Toasts.LastPing + "'");
            report.Add("host_shows_no_ghost_of_the_operator", plugin.Ghosts.SamplesReceived == 0 && s.AvatarsReceived == 0, plugin.Ghosts.SamplesReceived + " avatar samples from the operator");
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        /// <summary>
        /// The game's microphone check is off in a session (owner answer 23 Oct 2026; the smoke host's switch is the default, off),
        /// the player's own option is kept for the options file: a write sees the player's value, the game reads off again after it.
        /// </summary>
        void GameMicChecks(string side)
        {
            Options o = OptionDataHook.Ins != null ? OptionDataHook.Ins.Options : null;
            if (o == null)
            {
                report.Add(side + "_game_mic_off", false, "no OptionDataHook in the world");
                return;
            }
            bool overridden = MicCheck.Overridden;
            MicCheck.WriteOptionDataPrefix();
            bool forWrite = o.Mic;
            MicCheck.WriteOptionDataPostfix();
            report.Add(side + "_game_mic_off", !MicCheck.Listening && !o.Mic && overridden && forWrite == MicCheck.PlayerValue,
                "Options.Mic reads " + o.Mic + ", overridden " + overridden + ", the player's option " + MicCheck.PlayerValue + ", a write of the options file gets " + forWrite + ", host switch " + plugin.Cfg.GameMicrophone.Value);
        }

        /// <summary>
        /// F6 in a live smoke run (0.14.0): the key toggles our Assistant panel (and locks the hacker's controls while it is open) and
        /// no longer opens the web tool; the panel's web button does what F6 did before (0.13.1): resolves the configured address
        /// (http or https) and only logs it, no browser is opened, the session and the game go on untouched.
        /// </summary>
        IEnumerator AssistantKeyCheck(string side)
        {
            MpSession s = plugin.Session;
            MpConfig cfg = plugin.Cfg;
            UI.AssistantPanel panel = plugin.AssistantPanel;
            int asked = cfg.AssistantAsked;
            bool connected = s.PeerConnected;
            GamePhase phase = GameBridge.Phase;
            Plugin.SmokeAssistantKey = true;
            yield return null;
            yield return null;
            bool opened = panel.Open && panel.WebButton != null && UI.Kit.GameLock.Locked && cfg.AssistantAsked == asked && !Plugin.SmokeAssistantKey;
            report.Add(side + "_f6_opens_the_assistant_panel", opened,
                "open " + panel.Open + ", web button " + (panel.WebButton != null) + ", controls locked " + UI.Kit.GameLock.Locked + ", the web tool asked " + (cfg.AssistantAsked - asked) + "x");
            if (panel.WebButton != null) panel.WebButton.Button.onClick.Invoke();
            yield return null;
            string url = cfg.AssistantLastUrl ?? "";
            bool web = url.StartsWith("https://", StringComparison.Ordinal) || url.StartsWith("http://", StringComparison.Ordinal);
            report.Add(side + "_web_button_logs_the_assistant_url_only", cfg.AssistantAsked == asked + 1 && web && !cfg.AssistantOpenedBrowser && url == Core.Ui.AssistantLink.Resolve(cfg.AssistantUrl.Value)
                && s.PeerConnected == connected && GameBridge.Phase == phase,
                "asked " + (cfg.AssistantAsked - asked) + "x, url " + url + ", browser opened " + cfg.AssistantOpenedBrowser + ", peer " + s.PeerConnected + ", phase " + GameBridge.Phase);
            Plugin.SmokeAssistantKey = true;
            yield return null;
            yield return null;
            report.Add(side + "_f6_closes_the_assistant_panel", !panel.Open && !UI.Kit.GameLock.Locked && s.PeerConnected == connected && GameBridge.Phase == phase,
                "open " + panel.Open + ", controls locked " + UI.Kit.GameLock.Locked);
        }

        int OperatorStatesSent()
        {
            return Traverse.Create(plugin.OperatorHost).Field("sender").Property<int>("Sent").Value;
        }

        /// <summary>Does one host-side step for the guest; returns an optional detail for the ack.</summary>
        string HostCommand(string cmd)
        {
            HostWorldSync sync = plugin.HostSync;
            try
            {
                switch (cmd)
                {
                    case "locked":
                        EnemyManager.State = ENEMY_STATE.LOCKED;
                        return null;
                    case "idle":
                        EnemyManager.State = ENEMY_STATE.IDLE;
                        return null;
                    case "cult":
                        EnemyManager.State = ENEMY_STATE.CULT;
                        return null;
                    case "opendoor":
                        sync.Objects.Doors["MainDoor"].ForceOpenDoor();
                        return null;
                    case "disable":
                        plugin.Cfg.AllowRemoteActions.Value = false;
                        return null;
                    case "enable":
                        plugin.Cfg.AllowRemoteActions.Value = true;
                        return null;
                    case "policewarning":
                        AccessTools.Method(typeof(PoliceManager), "triggerWarning").Invoke(EnemyManager.PoliceManager, null);
                        return null;
                    case "sensor":
                        return PlaceAndTripSensor();
                    case "armblackout":
                        return ArmShortBlackout();
                    case "blackoutcount":
                        return powerOffs + " power-off events, random blackout armed " + OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour);
                    case "lightsoff":
                    case "lightson":
                        return SwitchApartmentLights(cmd == "lightson");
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

        /// <summary>The host gets a motion sensor, places it in its room and it trips twice (one event after debounce).</summary>
        string PlaceAndTripSensor()
        {
            MotionSensorManager msm = GameManager.ManagerSlinger.MotionSensorManager;
            var owned = Traverse.Create(msm).Field<List<MotionSensorObject>>("currentlyOwnedMotionSensors").Value;
            int before = owned.Count;
            Traverse.Create(msm).Method("spawnMotionSensor").GetValue();
            report.Add("host_sensor_spawned", owned.Count == before + 1, before + " -> " + owned.Count + " sensors owned");
            MotionSensorObject m = owned[owned.Count - 1];
            PLAYER_STATE ps = StateManager.PlayerState;
            Camera cam;
            CameraManager.Get(CAMERA_ID.MAIN, out cam);
            Vector3 at = cam.transform.position + cam.transform.forward * 0.8f;
            m.PlaceMe(at, new Vector3(0f, cam.transform.eulerAngles.y + 180f, 0f));
            StateManager.PlayerState = ps; // placing sets ROAMING; the smoke host stays at the desk
            MethodInfoInvoker trip = (o, a) => AccessTools.Method(typeof(MotionSensorManager), "motionSensorWasTripped").Invoke(o, a);
            trip(msm, new object[] { m });
            trip(msm, new object[] { m });
            report.Add("host_sensor_placed", m.Placed, "at " + at.ToString("F2") + " in " + m.Location);
            return m.Location.ToString();
        }

        delegate object MethodInfoInvoker(object target, object[] args);

        /// <summary>Power-off events on the host since <see cref="ArmShortBlackout"/>.</summary>
        int powerOffs;
        bool countingPowerOffs;

        /// <summary>
        /// The game's random blackout is armed to fire in 3 s (as if the breaker had been flipped on 57-117 s ago), so the
        /// operator's power cut that follows must disarm it (review M3-4): the guest waits past the window and expects one
        /// power-off event, not two.
        /// </summary>
        string ArmShortBlackout()
        {
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            Traverse t = Traverse.Create(pb);
            t.Field("fireWindow").SetValue(3f);
            t.Field("fireWindowTimeStamp").SetValue(Time.time);
            OperatorHost.FireWindowActive(pb) = true;
            if (!countingPowerOffs)
            {
                countingPowerOffs = true;
                pb.PowerOffEvent.Event += () => powerOffs++;
            }
            powerOffs = 0;
            return null;
        }

        // ---------------------------------------------------------------- guest

        IEnumerator OperatorGuestSmoke()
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
            report.Add("joined_operator_mode", ok && s.Mode == ModeId.Operator && s.Guest.Welcome.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            GameMicChecks("guest");
            report.Add("mirror_world", gm.MirrorWorld && SaveGuard.IsolatedWorld, null);
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on", ok, "after " + (Time.realtimeSinceStartup - GameBridge.PhaseSince).ToString("0.0") + " s live, player state " + StateManager.PlayerState);
            if (!ok) yield break;
            IEnumerator d = Delay(1f);
            while (d.MoveNext()) yield return null;

            // The rig: player locked, clicks locked, main camera on camera 1, cursor free, no pose sent.
            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);
            bool locked = roamController.Ins != null && Traverse.Create(roamController.Ins).Field<bool>("masterLock").Value;
            bool clicks = Traverse.Create(GameManager.InteractionManager).Field<bool>("lockInteraction").Value;
            float camDist = (main.transform.position - CameraAnchors.Position(op.Anchors[0])).magnitude;
            report.Add("console_rig", locked && clicks && main.transform.parent == null && camDist < 0.01f && Cursor.visible && Cursor.lockState == CursorLockMode.None,
                "player locked " + locked + ", clicks locked " + clicks + ", camera free and " + camDist.ToString("0.000") + " m from '" + op.Anchors[0].Name + "', cursor " + Cursor.visible + " " + Cursor.lockState);
            report.Add("operator_sends_no_avatar", s.AvatarsSent == 0, s.AvatarsSent + " AvatarState sent");
            report.Add("feeds_built", op.Feeds.Count == op.Anchors.Count && op.Anchors.Count >= 6, op.Feeds.Count + " feeds for " + op.Anchors.Count + " cameras");
            report.Add("host_status_shown", op.HostAvatar != null && op.HostState != null,
                op.HostAvatar != null ? Rooms.Name(op.HostAvatar.Location) + ", " + Rooms.StateName(op.HostAvatar.PlayerState) : "no host pose");

            // Every feed renders (non-black), with the main camera on it as when the operator selects it.
            string dir = Path.Combine(Plugin.DataDir, "operator");
            Directory.CreateDirectory(dir);
            var dark = new List<string>();
            for (int i = 0; i < op.Anchors.Count; i++)
            {
                op.Select(i);
                d = Delay(0.7f);
                while (d.MoveNext()) yield return null;
                int lit = op.Feeds.LitPixels(i, Path.Combine(dir, "feed" + (i + 1) + ".png"));
                report.Fact("feed_lit." + (i + 1) + "." + op.Anchors[i].Name, lit + " of " + (FeedRig.Width * FeedRig.Height) + " px");
                if (lit < FeedRig.Width * FeedRig.Height / 50) dark.Add(op.Anchors[i].Name);
            }
            op.Select(0);
            report.Add("every_feed_renders", dark.Count == 0, dark.Count == 0 ? op.Anchors.Count + " feeds, each more than 2% lit pixels (PNGs in BepInEx/wttg2mp/operator)" : "dark: " + string.Join(", ", dark.ToArray()));
            int rendersBefore = 0;
            for (int i = 0; i < op.Feeds.Count; i++) rendersBefore += op.Feeds.RenderCount(i);
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            int renders = -rendersBefore;
            for (int i = 0; i < op.Feeds.Count; i++) renders += op.Feeds.RenderCount(i);
            float rate = Mathf.Clamp(plugin.Cfg.ThumbnailsPerSecond.Value, 0.5f, 60f);
            report.Add("thumbnails_refresh_at_the_set_rate", renders >= rate * 0.5f && renders <= rate * 1.25f + 2, renders + " thumbnail renders in 1 s (set: " + rate + " per second)");

            // The console at 720p and 1080p (screenshots for a human look).
            IEnumerator shot = Screenshot(1280, 720, "smoke-operator-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-operator-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(960, 540, false);

            // Remote actions.
            int light = op.LightOrder.Count > 0 ? op.LightOrder[0] : 0;
            report.Fact("light_switch", light + " = " + op.LabelOf(light));
            bool lightWas = gm.Actual.Lights.ContainsKey(light) && gm.Actual.Lights[light];
            IEnumerator q = Req("light_toggle", RemoteAction.ToggleLight, light, RequestReason.Ok, null, null);
            while (q.MoveNext()) yield return null;
            q = Req("light_again_cooldown", RemoteAction.ToggleLight, light, RequestReason.Cooldown, null, null);
            while (q.MoveNext()) yield return null;
            q = Req("light_mirrored", RemoteAction.None, 0, RequestReason.Ok, () => gm.Actual.Lights[light] != lightWas, "the guest's switch shows the change");
            while (q.MoveNext()) yield return null;

            q = Req("lock_main_door", RemoteAction.LockMainDoor, 0, RequestReason.Ok, () => gm.Actual.Doors["MainDoor"].Locked, "the guest's main door is locked");
            while (q.MoveNext()) yield return null;
            d = Delay((float)plugin.OperatorHost.Validator.CooldownOf(RemoteAction.LockMainDoor) + 0.2f); // the cooldown is checked first
            while (d.MoveNext()) yield return null;
            q = Req("lock_again_refused", RemoteAction.LockMainDoor, 0, RequestReason.AlreadyDone, null, null);
            while (q.MoveNext()) yield return null;
            q = Req("unlock_main_door", RemoteAction.UnlockMainDoor, 0, RequestReason.Ok, () => !gm.Actual.Doors["MainDoor"].Locked, "the guest's main door is unlocked");
            while (q.MoveNext()) yield return null;

            IEnumerator c = HostDoes("opendoor");
            while (c.MoveNext()) yield return null;
            w = Wait(() => gm.Actual.Doors["MainDoor"].Open, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            q = Req("lock_open_door_refused", RemoteAction.LockMainDoor, 0, RequestReason.DoorOpen, null, null);
            while (q.MoveNext()) yield return null;
            q = Req("close_main_door", RemoteAction.CloseMainDoor, 0, RequestReason.Ok, () => !gm.Actual.Doors["MainDoor"].Open, "the guest's main door is closed");
            while (q.MoveNext()) yield return null;

            c = HostDoes("locked");
            while (c.MoveNext()) yield return null;
            w = Wait(() => gm.Mirror.Target.EnemyState == ThreatBoard.EnemyLocked, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            q = Req("refused_while_locked", RemoteAction.PingHacker, 0, RequestReason.GameLocked, null, null);
            while (q.MoveNext()) yield return null;
            c = HostDoes("idle");
            while (c.MoveNext()) yield return null;

            // A blackout cuts the cameras on the apartment's breaker; the building's cameras stay on (decisions R39).
            int rendersAtDark = 0, buildingAtDark = 0;
            c = HostDoes("armblackout");
            while (c.MoveNext()) yield return null;
            q = Req("breaker_off", RemoteAction.BreakerOff, 0, RequestReason.Ok, () => !gm.Actual.PowerOn && op.FeedsDark, "the guest's power is off and the breaker cameras show no signal");
            while (q.MoveNext()) yield return null;
            for (int i = 0; i < op.Feeds.Count; i++)
                if (op.Anchors[i].Power == Core.Config.CameraPower.Breaker) rendersAtDark += op.Feeds.RenderCount(i);
                else buildingAtDark += op.Feeds.RenderCount(i);
            shot = Screenshot(0, 0, "smoke-operator-blackout.png");
            while (shot.MoveNext()) yield return null;
            int rendersInDark = -rendersAtDark, buildingInDark = -buildingAtDark, noSignal = 0, breakerCams = 0;
            for (int i = 0; i < op.Feeds.Count; i++)
            {
                bool breaker = op.Anchors[i].Power == Core.Config.CameraPower.Breaker;
                if (breaker) rendersInDark += op.Feeds.RenderCount(i);
                else buildingInDark += op.Feeds.RenderCount(i);
                if (breaker) breakerCams++;
                if (breaker && op.SignalOf(i) == FeedSignal.NoSignal) noSignal++;
            }
            report.Add("feeds_dark_in_a_blackout", op.FeedsDark && rendersInDark == 0 && noSignal == breakerCams && op.SignalOf(5) != FeedSignal.NoSignal,
                noSignal + " of " + breakerCams + " breaker cameras show no signal, " + rendersInDark + " of their renders while dark; building cameras rendered " + buildingInDark + " times, stairwell " + op.SignalOf(5));
            d = Delay(4f); // past the host's shortened random-blackout window
            while (d.MoveNext()) yield return null;
            string count = null;
            plugin.Session.SendChat("smoke:op:blackoutcount");
            w = Wait(() => (count = TakeInbox("smoke:ack:blackoutcount")) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            count = ok ? count.Substring(Math.Min(count.Length, "smoke:ack:blackoutcount:".Length)) : "no ack";
            report.Add("operator_blackout_disarms_the_random_one", count.StartsWith("1 power-off events, random blackout armed False", StringComparison.Ordinal), count);
            q = Req("breaker_on", RemoteAction.BreakerOn, 0, RequestReason.Ok, () => gm.Actual.PowerOn && !op.FeedsDark, "power back, cameras back");
            while (q.MoveNext()) yield return null;
            q = Req("breaker_off_cooldown", RemoteAction.BreakerOff, 0, RequestReason.Cooldown, null, null);
            while (q.MoveNext()) yield return null;

            q = Req("knock", RemoteAction.FakeKnock, 0, RequestReason.Ok, null, null);
            while (q.MoveNext()) yield return null;
            q = Req("ping", RemoteAction.PingHacker, 0, RequestReason.Ok, null, null);
            while (q.MoveNext()) yield return null;

            c = HostDoes("disable");
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.HostState != null && !op.HostState.RemoteActionsEnabled, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_knows_actions_are_off", ok, null);
            q = Req("refused_when_disabled", RemoteAction.FakeKnock, 0, RequestReason.Disabled, null, null);
            while (q.MoveNext()) yield return null;
            c = HostDoes("enable");
            while (c.MoveNext()) yield return null;

            // Motion sensor and threats from the host.
            c = HostDoes("sensor");
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.HostState != null && op.HostState.Sensors.Count >= 1 && op.TripsReceived >= 1, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            report.Add("sensor_placed_and_tripped_on_the_console", ok && op.TripsReceived == 1 && LogHas(op, "Motion sensor 1 tripped"),
                (op.HostState != null ? op.HostState.Sensors.Count : 0) + " sensors placed, " + op.TripsReceived + " trip events (2 trips on the host, debounced)");
            c = HostDoes("policewarning");
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.ThreatEventsReceived >= 1 && op.HostState != null && op.HostState.PoliceWarning, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("threat_event_reaches_the_console", ok, op.ThreatEventsReceived + " threat events; police warning flag " + (op.HostState != null && op.HostState.PoliceWarning)
                + "; banner without a scanner: " + (op.Banner ?? "none"));
            c = HostDoes("cult");
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.Banner == "Someone is in the apartment", 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("threat_banner_follows_the_enemy_mutex", ok, "banner '" + op.Banner + "'");
            shot = Screenshot(0, 0, "smoke-operator-banner.png");
            while (shot.MoveNext()) yield return null;
            c = HostDoes("idle");
            while (c.MoveNext()) yield return null;

            // A connection drop: the console stays and gets a fresh state after the resume.
            int statesBefore = OperatorStatesReceived(op);
            s.SimulateLoss("smoke: simulated network loss");
            w = Wait(() => s.Guest != null && s.Guest.IsConnected && s.Guest.Welcome.Resumed && OperatorStatesReceived(op) > statesBefore, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_survives_a_resume", ok && op.Engaged, "operator states received " + statesBefore + " -> " + OperatorStatesReceived(op));

            // every camera picture of the blur steps (big view, feeds, thumbnails, captures, infrared) is looked at as it renders:
            // a name tag in the picture's view must be off (owner answers of 12 Oct 2026)
            tagProbe = new TagProbeCounts();
            Camera.CameraCallback probe = cam => ProbeTags(op, cam);
            Camera.onPreRender += probe;
            try
            {
                IEnumerator blur = OperatorBlurSteps(op);
                while (blur.MoveNext()) yield return null;
            }
            finally
            {
                Camera.onPreRender -= probe;
            }
            report.Add("no_name_tag_in_any_console_picture", tagProbe.Renders > 0 && tagProbe.InView > 0 && tagProbe.Shown == 0,
                tagProbe.Renders + " renders, a tag in view in " + tagProbe.InView + ", shown in " + tagProbe.Shown + (tagProbe.ShownBy != null ? " (" + tagProbe.ShownBy + ")" : "")
                + ", " + tagProbe.Labels + " tags in the world");

            report.Add("operator_sends_no_avatar_at_the_end", s.AvatarsSent == 0, s.AvatarsSent + " AvatarState sent");
            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Fact("log_lines", op.Log.Count);
            for (int i = Math.Max(0, op.Log.Count - 12); i < op.Log.Count; i++) report.Fact("log." + i, op.Log[i].Clock + " " + op.Log[i].Text);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());

            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
            report.Add("console_off_on_the_title", !op.Engaged && op.Feeds.Count == 0, null);
        }

        /// <summary>
        /// M5 rerun of mode E with the player model: the hacker stands up from the desk and walks away from the main room camera
        /// and back (the big view follows his face with the mosaic), stands close in front of it (the camera's feed against the
        /// same capture without the blur: the face's rect a flat mosaic), stands in its view while another camera is on the big
        /// screen (the thumbnails), and in the dark main room (infrared big view and feed). Pictures:
        /// smoke-operator-blur-walk/normal/feed/thumbnails/ir/ir-feed.png.
        /// </summary>
        sealed class TagProbeCounts
        {
            public int Renders, InView, Shown, Labels;
            public string ShownBy;
            public Avatar.GhostLabel[] Found = new Avatar.GhostLabel[0];
            public float FoundAt = -1f;
        }

        TagProbeCounts tagProbe = new TagProbeCounts();

        /// <summary>
        /// Camera.onPreRender while the console is engaged (every picture is then a security camera's, the big view too): counts
        /// the renders whose view holds a name tag and those where that tag is on.
        /// </summary>
        void ProbeTags(OperatorGuest op, Camera cam)
        {
            if (cam == null || op == null || !op.Engaged) return;
            TagProbeCounts t = tagProbe;
            if (Time.realtimeSinceStartup - t.FoundAt > 1f)
            {
                t.Found = UnityEngine.Object.FindObjectsOfType<Avatar.GhostLabel>();
                t.FoundAt = Time.realtimeSinceStartup;
                t.Labels = Mathf.Max(t.Labels, t.Found.Length);
            }
            t.Renders++;
            foreach (Avatar.GhostLabel l in t.Found)
            {
                if (l == null || (cam.cullingMask & (1 << l.gameObject.layer)) == 0) continue;
                Vector3 vp = cam.WorldToViewportPoint(l.transform.position);
                if (vp.z < cam.nearClipPlane || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;
                t.InView++;
                Canvas c = l.GetComponent<Canvas>();
                if (c != null && c.enabled && l.gameObject.activeInHierarchy)
                {
                    t.Shown++;
                    if (t.ShownBy == null) t.ShownBy = cam.name;
                }
            }
        }

        IEnumerator OperatorBlurSteps(OperatorGuest op)
        {
            foreach (string old in Directory.GetFiles(Plugin.DataDir, "smoke-operator-blur-*.png")) File.Delete(old);
            Avatar.GhostManager ghosts = plugin.Ghosts;
            var model = ghosts.Ghost as Avatar.PlayerModel;
            report.Add("operator_sees_the_hacker_as_the_model", model != null && model.Look == Core.Avatar.LookId.Hacker,
                (ghosts.Ghost != null ? ghosts.Ghost.Kind : "nothing") + (model != null ? ", " + model.Look + " look" : "") + (ghosts.FallbackReason != null ? " (" + ghosts.FallbackReason + ")" : ""));
            report.Add("no_name_tag_on_cctv", Avatar.FaceBlurRenderer.LabelsHidden, null);
            if (model == null) yield break;
            Screen.SetResolution(1280, 720, false);
            IEnumerator d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            IEnumerator h = HostPm("stand");
            while (h.MoveNext()) yield return null;
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            h = HostPm("lock");
            while (h.MoveNext()) yield return null;
            string pathInfo = null;
            h = HostPm("path:0", r => pathInfo = r);
            while (h.MoveNext()) yield return null;
            bool havePath = pathInfo != null && !pathInfo.StartsWith("none", StringComparison.Ordinal);
            report.Fact("blur_walk_line", pathInfo);
            op.Select(0);
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            int visible = 0, blurred = 0;
            float nearest = 99f;
            if (havePath)
            {
                h = HostPm("walk:1.2:back");
                while (h.MoveNext()) yield return null;
                Camera main = MainCam();
                Vector3 camPos = CameraAnchors.Position(op.Anchors[0]);
                float end = Time.realtimeSinceStartup + 14f, was = float.MaxValue;
                bool shot = false;
                while (Time.realtimeSinceStartup < end)
                {
                    yield return null;
                    Vector3 c, half;
                    Quaternion rot;
                    if (main == null || !model.FaceBox(out c, out rot, out half)) continue;
                    Vector3 vp = main.WorldToViewportPoint(c);
                    if (vp.z < 0.3f || vp.x < 0.02f || vp.x > 0.98f || vp.y < 0.02f || vp.y > 0.98f) continue;
                    if (Physics.Linecast(main.transform.position, c, ~((1 << 2) | (1 << 12) | (1 << 9) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore)) continue;
                    visible++;
                    if (op.FaceBlur.LastCount > 0) blurred++;
                    float dist = Vector3.Distance(c, camPos);
                    nearest = Mathf.Min(nearest, dist);
                    if (!shot && dist > was + 0.02f) // he turns round nearest to the camera
                    {
                        shot = true;
                        IEnumerator s1 = Screenshot(0, 0, "smoke-operator-blur-walk.png");
                        while (s1.MoveNext()) yield return null;
                    }
                    was = dist;
                }
            }
            report.Add("blur_follows_the_hacker_walking_past_the_camera", havePath && visible > 30 && blurred >= visible * 0.97f,
                blurred + "/" + visible + " frames with his face in the big view had a patch; nearest " + nearest.ToString("0.0") + " m (" + pathInfo + ")");

            // close in front of the main room camera: the big view and the camera's own feed
            h = HostPm("place:0:1.6:0");
            while (h.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            IEnumerator sh = Screenshot(0, 0, "smoke-operator-blur-normal.png");
            while (sh.MoveNext()) yield return null;
            report.Add("blur_on_the_normal_big_view", op.FaceBlur.LastCount >= 1, op.FaceBlur.LastCount + " patches, rect " + Avatar.FaceBlurRenderer.LastRect + " of " + Avatar.FaceBlurRenderer.LastWidth + "x" + Avatar.FaceBlurRenderer.LastHeight);
            string proof;
            report.Add("normal_feed_face_is_a_mosaic", CloseUpProof(op, 0, out proof, "smoke-operator-blur-feed.png", "smoke-operator-noblur-local.png"), proof);

            // close up: the nearest clear spot 2 m in front of the main room, hallway or outside-door camera (as pmfeeds)
            int closeCam = 0;
            float closeDist = 99f;
            foreach (int cand in new[] { 0, 4, 3 })
            {
                string placed = null;
                h = HostPm("place:" + cand + ":2.0:0", r => placed = r);
                while (h.MoveNext()) yield return null;
                float dd;
                if (placed != null && float.TryParse(placed.Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dd) && dd < closeDist - 0.3f)
                {
                    closeDist = dd;
                    closeCam = cand;
                }
                if (closeDist < 2.6f) break;
            }
            op.Select(closeCam);
            h = HostPm("place:" + closeCam + ":2.0:15");
            while (h.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            sh = Screenshot(0, 0, "smoke-operator-blur-closeup.png");
            while (sh.MoveNext()) yield return null;
            report.Add("blur_close_up", op.FaceBlur.LastCount >= 1, op.Anchors[closeCam].Name + " at " + closeDist.ToString("0.0") + " m: " + op.FaceBlur.LastCount + " patches, rect " + Avatar.FaceBlurRenderer.LastRect);
            report.Add("close_up_feed_face_is_a_mosaic", CloseUpProof(op, closeCam, out proof, "smoke-operator-blur-closeup-feed.png", "smoke-operator-noblur-local.png"), proof);

            // thumbnails: another camera on the big screen, the hacker in the main room camera's thumbnail
            op.Select(1);
            int before = op.Feeds.BlurredRenders;
            h = HostPm("place:0:3.0:-20");
            while (h.MoveNext()) yield return null;
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            sh = Screenshot(0, 0, "smoke-operator-blur-thumbnails.png");
            while (sh.MoveNext()) yield return null;
            report.Add("thumbnails_blur_the_face", op.Feeds.BlurredRenders > before, (op.Feeds.BlurredRenders - before) + " blurred thumbnail renders in 4 s");

            // infrared: the apartment's lights off
            op.Select(0);
            h = HostPm("place:0:1.6:20");
            while (h.MoveNext()) yield return null;
            IEnumerator c2 = HostDoes("lightsoff");
            while (c2.MoveNext()) yield return null;
            bool ok = false;
            IEnumerator w = Wait(() => op.SignalOf(0) == FeedSignal.Infrared && op.NightVision.MainActive, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            sh = Screenshot(0, 0, "smoke-operator-blur-ir.png");
            while (sh.MoveNext()) yield return null;
            report.Add("blur_on_the_ir_big_view", ok && op.FaceBlur.LastCount >= 1, op.SignalOf(0) + ", " + op.FaceBlur.LastCount + " patches");
            before = op.Feeds.BlurredRenders;
            float mean;
            op.Feeds.Capture(0, true, Path.Combine(Plugin.DataDir, "smoke-operator-blur-ir-feed.png"), out mean);
            report.Add("ir_feed_blurs_the_face", op.Feeds.BlurredRenders > before, "an IR feed capture with the face " + (op.Feeds.BlurredRenders > before ? "blurred" : "NOT blurred"));
            c2 = HostDoes("lightson");
            while (c2.MoveNext()) yield return null;
            report.Fact("blur_cpu", Avatar.FaceBlurRenderer.CpuMs.ToString("0.0") + " ms for " + Avatar.FaceBlurRenderer.Pictures + " pictures");
        }

        static int OperatorStatesReceived(OperatorGuest op)
        {
            return op.StatesReceived;
        }

        static bool LogHas(OperatorGuest op, string part)
        {
            foreach (OperatorGuest.LogLine l in op.Log) if (l.Text.Contains(part)) return true;
            return false;
        }

        /// <summary>Asks the host to do a step and waits for its ack.</summary>
        IEnumerator HostDoes(string cmd)
        {
            plugin.Session.SendChat("smoke:op:" + cmd);
            bool ok = false;
            IEnumerator w = Wait(() => TakeInbox("smoke:ack:" + cmd) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok) report.Add("host_did_" + cmd, false, "no ack");
        }

        /// <summary>
        /// Sends one request (None = only wait for <paramref name="then"/>), waits for the host's answer, checks the
        /// reason, then waits for the guest's world to show <paramref name="then"/>; reports the time from the request to
        /// the change and the session RTT.
        /// </summary>
        IEnumerator Req(string name, RemoteAction a, int light, RequestReason expect, Func<bool> then, string thenText)
        {
            OperatorGuest op = plugin.OperatorGuest;
            float t0 = Time.realtimeSinceStartup;
            bool ok = true;
            string detail = "";
            if (a != RemoteAction.None)
            {
                int before = op.ResultsOk + op.ResultsRefused;
                bool sent = op.Request(plugin.Session, a, light, a == RemoteAction.PingHacker ? "smoke ping" : null);
                IEnumerator w = Wait(() => op.ResultsOk + op.ResultsRefused > before, 10f, r => ok = r);
                while (w.MoveNext()) yield return null;
                ok = ok && sent && op.LastResult != null && op.LastResult.Reason == expect;
                detail = (sent ? "" : "not sent; ") + "answer " + (op.LastResult != null ? op.LastResult.Reason + (string.IsNullOrEmpty(op.LastResult.Detail) ? "" : " (" + op.LastResult.Detail + ")") : "none")
                    + " after " + (op.LastResultSeconds * 1000).ToString("0") + " ms";
            }
            if (ok && then != null)
            {
                bool seen = false;
                IEnumerator w = Wait(() => SafeTrue(then), 10f, r => seen = r);
                while (w.MoveNext()) yield return null;
                ok = seen;
                detail += (detail.Length > 0 ? "; " : "") + thenText + (seen ? " after " + ((Time.realtimeSinceStartup - t0) * 1000).ToString("0") + " ms" : ": NOT seen");
            }
            report.Add("op_" + name, ok, detail + " (RTT " + (int)plugin.Session.RttMs + " ms)");
        }

        /// <summary>Captures the screen (IMGUI included) after resizing the window when a size is given.</summary>
        IEnumerator Screenshot(int width, int height, string file)
        {
            if (width > 0)
            {
                Screen.SetResolution(width, height, false);
                IEnumerator d = Delay(1.5f);
                while (d.MoveNext()) yield return null;
            }
            string path = Path.Combine(Plugin.DataDir, file);
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
            bool ok = false;
            IEnumerator w = Wait(() => File.Exists(path), 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("screenshot." + file, ok ? Screen.width + "x" + Screen.height + " (GUI scale " + plugin.Console.Scale.ToString("0.00") + ")" : "missing");
        }
    }
}
