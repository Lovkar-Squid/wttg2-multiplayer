using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "pmfeeds" (two instances, TCP, mode Operator; player model chunk): the operator sees the hacker as the game model
    /// with his face blurred on every security camera picture. The host is the hacker: seated at the desk, at the PC, then
    /// the smoke stands him up (the desk's own switch to the roam controller, locked) and moves his real player along a
    /// collision-checked line in front of the main room camera, away from it and back, ducks him and turns him on the spot
    /// 1.3 m in front of the lens, stands him behind a collider some camera sees through (found by rays over every camera's
    /// view: the dead drop room door's window), and switches the apartment's lights off for the infrared picture. The guest checks the
    /// model (built from the game, inert, posing), the blur on the big view, the thumbnails and the IR feed (a patch drawn
    /// whenever the face is in the picture; the face's rect a flat mosaic) and saves BepInEx/wttg2mp/smoke-pmodel-*.png.
    /// Host commands: "smoke:pm:..." answered with "smoke:pmack:...".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        Vector3[] pmPath;
        float pmSpeed, pmStarted = -1f, pmYaw = float.NaN;
        bool pmBackAgain;

        IEnumerator PlayerFeedsHost()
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
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke pmfeeds host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;

            float giveUp = Time.realtimeSinceStartup + 900f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                MoveHacker();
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
                    string detail = cmd == "lightsoff" || cmd == "lightson" ? SwitchApartmentLights(cmd == "lightson") : null;
                    yield return null;
                    yield return null;
                    s.SendChat("smoke:ack:" + cmd + (detail != null ? ":" + detail : ""));
                }
                else if (line.StartsWith("smoke:pm:", StringComparison.Ordinal))
                {
                    string cmd = line.Substring("smoke:pm:".Length);
                    string detail;
                    try
                    {
                        detail = PmCommand(cmd);
                    }
                    catch (Exception e)
                    {
                        detail = "error " + (e.InnerException ?? e).Message;
                        report.Add("host_pm_" + cmd.Split(':')[0], false, (e.InnerException ?? e).ToString());
                    }
                    s.SendChat("smoke:pmack:" + cmd.Split(':')[0] + ":" + detail);
                }
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        static Camera MainCam()
        {
            Camera c;
            return CameraManager.Get(CAMERA_ID.MAIN, out c) ? c : null;
        }

        string PmCommand(string cmd)
        {
            string[] p = cmd.Split(':');
            roamController roam = roamController.Ins;
            switch (p[0])
            {
                case "state":
                    return StateManager.PlayerState + " at " + V(roam.transform.position);
                case "computer":
                    ControllerManager.Get<deskController>(GAME_CONTROLLER.DESK).SwitchToComputerController();
                    return "asked";
                case "leavepc":
                    computerController.Ins.LeaveMe();
                    return "asked";
                case "stand":
                    AccessTools.Method(typeof(deskController), "switchToRoamController").Invoke(ControllerManager.Get<deskController>(GAME_CONTROLLER.DESK), null);
                    return "asked";
                case "lock":
                    roam.SetMasterLock(true); // the smoke moves the body; the game must not
                    return StateManager.PlayerState + " at " + V(roam.transform.position) + ", camera " + V(MainCam().transform.position);
                case "path":
                {
                    // the longest clear stretch of the apartment's floor seen by camera p[1]: on lines from the camera's foot
                    // out along its view, fanned 30 degrees either way, from 1.4 m to 9 m
                    AnchorSpec a = CameraAnchors.Load()[int.Parse(p[1])];
                    Vector3 cam = CameraAnchors.Position(a);
                    pmFloor = roam.transform.position.y - 0.915f;
                    List<Vector3> best = null;
                    for (float fan = -30f; fan <= 30f; fan += 10f)
                    {
                        Vector3 fwd = Quaternion.Euler(0f, a.Yaw + fan, 0f) * Vector3.forward;
                        var run = new List<Vector3>();
                        for (float dd = 1.4f; dd <= 9f; dd += 0.2f)
                        {
                            Vector3 floor;
                            bool good = FloorAt(cam + fwd * dd, out floor) && Clear(floor);
                            if (good) run.Add(floor);
                            if ((!good || dd > 8.9f) && run.Count > 0)
                            {
                                if (best == null || run.Count > best.Count) best = run;
                                run = new List<Vector3>();
                            }
                        }
                    }
                    if (best == null || best.Count < 10) return "none (" + (best != null ? best.Count : 0) + " clear points)";
                    pmPath = new[] { best[best.Count - 1], best[0] };
                    return best.Count + " points, " + V(best[0]) + " to " + V(best[best.Count - 1]) + ", " + Vector3.Distance(best[0], cam).ToString("0.0") + "-" + Vector3.Distance(best[best.Count - 1], cam).ToString("0.0") + " m from the camera";
                }
                case "walk":
                    // along the path: far end first (teleport there), walk to the near end, then back to the far end
                    if (pmPath == null) return "no path";
                    pmSpeed = float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
                    pmStarted = Time.realtimeSinceStartup;
                    pmBackAgain = p.Length > 2 && p[2] == "back";
                    pmYaw = float.NaN;
                    return "walking " + Vector3.Distance(pmPath[0], pmPath[1]).ToString("0.0") + " m at " + pmSpeed + " m/s";
                case "place":
                {
                    // stand on the nearest clear floor at least p[2] metres in front of camera p[1] (lines fanned 25 degrees
                    // either way), facing the camera, turned by p[3] degrees; the answer starts with the distance
                    AnchorSpec a = CameraAnchors.Load()[int.Parse(p[1])];
                    float dist = float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture);
                    float turn = float.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture);
                    Vector3 cam = CameraAnchors.Position(a);
                    if (float.IsNaN(pmFloor)) pmFloor = roam.transform.position.y - 0.915f;
                    Vector3 floor = Vector3.zero;
                    float bestD = float.MaxValue, bestScore = float.MaxValue;
                    for (float fan = -25f; fan <= 25f; fan += 5f)
                    {
                        Vector3 fwd = Quaternion.Euler(0f, a.Yaw + fan, 0f) * Vector3.forward;
                        for (float dd = dist; dd < dist + 4f; dd += 0.1f)
                        {
                            Vector3 f;
                            if (FloorAt(cam + fwd * dd, out f) && Clear(f))
                            {
                                float h = new Vector2(f.x - cam.x, f.z - cam.z).magnitude;
                                float score = h + Mathf.Abs(fan) * 0.03f; // near, and near the middle of the picture
                                if (score < bestScore) { bestScore = score; bestD = h; floor = f; }
                                break;
                            }
                        }
                    }
                    if (bestD == float.MaxValue) return "99 no floor";
                    pmStarted = -1f;
                    roam.transform.position = floor + Vector3.up * 0.915f;
                    Vector3 toCam = cam - floor;
                    pmYaw = Mathf.Atan2(toCam.x, toCam.z) * Mathf.Rad2Deg + turn;
                    roam.transform.rotation = Quaternion.Euler(0f, pmYaw, 0f);
                    MainCam().transform.localRotation = Quaternion.Euler(-12f, 0f, 0f); // looking up at the camera a little
                    return bestD.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m, at " + V(roam.transform.position) + " yaw " + pmYaw.ToString("0");
                }
                case "goto":
                {
                    // stand on floor point (p[2], p[3], p[4]) facing camera p[1] (a spot the guest found behind glass)
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    Vector3 floor = new Vector3(float.Parse(p[2], inv), float.Parse(p[3], inv), float.Parse(p[4], inv));
                    Vector3 cam = CameraAnchors.Position(CameraAnchors.Load()[int.Parse(p[1])]);
                    pmStarted = -1f;
                    roam.transform.position = floor + Vector3.up * 0.915f;
                    Vector3 toCam = cam - floor;
                    pmYaw = Mathf.Atan2(toCam.x, toCam.z) * Mathf.Rad2Deg;
                    roam.transform.rotation = Quaternion.Euler(0f, pmYaw, 0f);
                    MainCam().transform.localRotation = Quaternion.Euler(-8f, 0f, 0f);
                    return "at " + V(roam.transform.position) + ", head " + V(MainCam().transform.position);
                }
                case "duck":
                {
                    Transform holder = roam.HeadTiltHolder;
                    Vector3 lp = holder.localPosition;
                    lp.y += p[1] == "1" ? -0.6f : 0.6f;
                    holder.localPosition = lp;
                    return "head at " + V(MainCam().transform.position);
                }
            }
            return "unknown";
        }

        /// <summary>The host's body along the walk, one frame at a time (the controller is locked, so nothing else moves it).</summary>
        void MoveHacker()
        {
            if (pmStarted < 0f || pmPath == null || roamController.Ins == null) return;
            float len = Vector3.Distance(pmPath[0], pmPath[1]);
            float t = (Time.realtimeSinceStartup - pmStarted) * pmSpeed;
            float legs = pmBackAgain ? 2f : 1f;
            if (t >= len * legs)
            {
                pmStarted = -1f;
                return;
            }
            bool back = t > len;
            float f = back ? 2f - t / len : t / len;
            Vector3 a = pmPath[0], b = pmPath[1];
            Vector3 pos = Vector3.Lerp(a, b, f) + Vector3.up * 0.915f;
            Vector3 dir = back ? a - b : b - a;
            roamController.Ins.transform.position = pos;
            roamController.Ins.transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.z));
        }

        float pmFloor = float.NaN;

        /// <summary>The floor under <paramref name="p"/>, if it is the apartment's floor (not a table or a sofa).</summary>
        bool FloorAt(Vector3 p, out Vector3 floor)
        {
            RaycastHit hit;
            floor = p;
            float top = float.IsNaN(pmFloor) ? p.y + 0.3f : pmFloor + 1.2f;
            if (!Physics.Raycast(new Vector3(p.x, top, p.z), Vector3.down, out hit, 4f, ~((1 << 2) | (1 << 12) | (1 << 9) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore)) return false;
            floor = hit.point;
            return float.IsNaN(pmFloor) || Mathf.Abs(hit.point.y - pmFloor) < 0.12f;
        }

        static bool Clear(Vector3 floor)
        {
            return !Physics.CheckCapsule(floor + Vector3.up * 0.35f, floor + Vector3.up * 1.7f, 0.28f, ~((1 << 2) | (1 << 12) | (1 << 9) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore);
        }

        // ---------------------------------------------------------------- guest

        IEnumerator HostPm(string cmd, Action<string> result = null)
        {
            plugin.Session.SendChat("smoke:pm:" + cmd);
            string head = "smoke:pmack:" + cmd.Split(':')[0] + ":";
            string got = null;
            bool ok = false;
            IEnumerator w = Wait(() => (got = TakeInbox(head)) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string detail = ok ? got.Substring(head.Length) : null;
            if (!ok) report.Add("host_pm_" + cmd.Split(':')[0], false, "no answer");
            report.Fact("host." + cmd, detail ?? "no answer");
            if (result != null) result(detail);
        }

        IEnumerator PlayerFeedsGuest()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            foreach (string old in Directory.GetFiles(Plugin.DataDir, "smoke-pmodel-*.png"))
                if (!Path.GetFileName(old).StartsWith("smoke-pmodel-poses", StringComparison.Ordinal) && !Path.GetFileName(old).StartsWith("smoke-pmodel-blur", StringComparison.Ordinal)) File.Delete(old);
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
            GhostManager ghosts = plugin.Ghosts;
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged && op.HostAvatar != null && ghosts.Ghost != null && ghosts.Ghost.Visible, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on_and_hacker_shown", ok, null);
            if (!ok) yield break;
            var model = ghosts.Ghost as PlayerModel;
            report.Add("hacker_is_the_game_model", model != null, ghosts.Ghost.Kind + (ghosts.FallbackReason != null ? " (" + ghosts.FallbackReason + ")" : "") + (model != null ? ", " + model.Look + " look, rigs " + model.Rigs : ""));
            report.Add("model_is_inert", GhostIsInert(ghosts.Ghost), InertProblem(ghosts.Ghost) ?? "only meshes, our torch and tag, animators that play nothing of the game; layer Ignore Raycast");
            report.Add("big_view_has_the_blur", op.FaceBlur != null && op.FaceBlur.enabled, null);
            if (model == null) yield break;
            IEnumerator d = Delay(3f);
            while (d.MoveNext()) yield return null;

            Screen.SetResolution(1280, 720, false);
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;

            // 1. At the desk (the start cinematic leaves the hacker there), then at the PC.
            op.Select(1); // Desk
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            report.Add("seated_at_the_desk", model.LastPose.Pose == BodyPose.Sit, model.LastPose.Pose + ", arms " + model.LastPose.Arms);
            IEnumerator shot = Screenshot(0, 0, "smoke-pmodel-desk.png");
            while (shot.MoveNext()) yield return null;
            Texture2D deskFeed = op.Feeds.CaptureTexture(1, false, -1, 1024, 576);
            File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-desk-feed.png"), ImageConversion.EncodeToPNG(deskFeed));
            UnityEngine.Object.Destroy(deskFeed);
            report.Add("face_blurred_at_the_desk", op.FaceBlur.LastCount >= 1, op.FaceBlur.LastCount + " patches on the big view (Desk camera)");
            IEnumerator h = HostPm("computer");
            while (h.MoveNext()) yield return null;
            w = Wait(() => model.LastPose.Arms == ArmPose.Typing, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            report.Add("typing_at_the_pc", ok, model.LastPose.Pose + ", arms " + model.LastPose.Arms);
            shot = Screenshot(0, 0, "smoke-pmodel-typing.png");
            while (shot.MoveNext()) yield return null;
            report.Add("face_blurred_at_the_pc", op.FaceBlur.LastCount >= 1, op.FaceBlur.LastCount + " patches");
            h = HostPm("leavepc");
            while (h.MoveNext()) yield return null;
            d = Delay(4.5f); // the PC's zoom out
            while (d.MoveNext()) yield return null;

            // 2. Up and walking past the main room camera, away and back.
            h = HostPm("stand");
            while (h.MoveNext()) yield return null;
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            h = HostPm("lock");
            while (h.MoveNext()) yield return null;
            string pathInfo = null;
            h = HostPm("path:0", r => pathInfo = r);
            while (h.MoveNext()) yield return null;
            bool havePath = pathInfo != null && !pathInfo.StartsWith("none", StringComparison.Ordinal);
            report.Add("clear_walk_in_front_of_the_main_room_camera", havePath, pathInfo);
            op.Select(0);
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            int visibleFrames = 0, blurredFrames = 0, coveredFrames = 0;
            float maxWalk = 0f;
            bool nearShot = false, farShot = false;
            float nearDist = 0f, farDist = 0f;
            if (havePath)
            {
                h = HostPm("walk:1.3:back");
                while (h.MoveNext()) yield return null;
                Camera main = MainCam();
                Vector3 camPos = CameraAnchors.Position(op.Anchors[0]);
                float end = Time.realtimeSinceStartup + 13f;
                float wasDist = float.MaxValue;
                while (Time.realtimeSinceStartup < end)
                {
                    yield return null;
                    maxWalk = Mathf.Max(maxWalk, model.LastPose.Walk);
                    Vector3 c, half;
                    Quaternion rot;
                    if (main == null || !model.FaceBox(out c, out rot, out half)) continue;
                    Vector3 vp = main.WorldToViewportPoint(c);
                    bool inView = vp.z > 0.3f && vp.x > 0.02f && vp.x < 0.98f && vp.y > 0.02f && vp.y < 0.98f && !Physics.Linecast(main.transform.position, c, ~((1 << 2) | (1 << 12) | (1 << 9) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore);
                    if (!inView) continue;
                    visibleFrames++;
                    if (op.FaceBlur.LastCount > 0) blurredFrames++;
                    PixelRect lr = FaceBlurRenderer.LastRect;
                    float px = vp.x * Screen.width, py = vp.y * Screen.height;
                    if (FaceBlurRenderer.LastWidth == Screen.width && px >= lr.X && px <= lr.X + lr.W && py >= lr.Y && py <= lr.Y + lr.H) coveredFrames++;
                    float dist = Vector3.Distance(c, camPos);
                    // the walk starts at the far end: a shot there, and one where he turns round nearest to the camera
                    if (!farShot)
                    {
                        farShot = true;
                        shot = Screenshot(0, 0, "smoke-pmodel-walk-far.png");
                        while (shot.MoveNext()) yield return null;
                        farDist = dist;
                    }
                    else if (!nearShot && dist > wasDist + 0.02f && wasDist < farDist - 2f)
                    {
                        nearShot = true;
                        nearDist = wasDist;
                        shot = Screenshot(0, 0, "smoke-pmodel-walk-near.png");
                        while (shot.MoveNext()) yield return null;
                    }
                    wasDist = dist;
                }
            }
            report.Add("walks_with_the_walk_clip", maxWalk > 0.6f, "walk weight up to " + maxWalk.ToString("0.00"));
            report.Add("blur_follows_the_walking_face", visibleFrames > 30 && blurredFrames >= visibleFrames * 0.97f && coveredFrames >= visibleFrames * 0.9f,
                blurredFrames + "/" + visibleFrames + " frames with the face in the picture had a patch, " + coveredFrames + " covered the face's centre; shots at " + farDist.ToString("0.0") + " m and " + nearDist.ToString("0.0") + " m");

            // 3. Thumbnails: another camera on the big screen, the hacker standing in the main room camera's view.
            op.Select(1);
            int blurredBefore = op.Feeds.BlurredRenders;
            h = HostPm("place:0:3.0:-20");
            while (h.MoveNext()) yield return null;
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-pmodel-thumbnails.png");
            while (shot.MoveNext()) yield return null;
            float mean;
            op.Feeds.Capture(0, false, Path.Combine(Plugin.DataDir, "smoke-pmodel-thumb-main.png"), out mean);
            report.Add("thumbnails_blur_the_face", op.Feeds.BlurredRenders > blurredBefore, (op.Feeds.BlurredRenders - blurredBefore) + " blurred thumbnail renders in 4 s");

            // 4. Close-up: the nearest clear spot in front of the main room, hallway or outside-door camera, facing it;
            // turning and ducking there.
            int closeCam = 0;
            float closeDist = 99f;
            foreach (int cand in new[] { 0, 4, 3 })
            {
                string ans = null;
                h = HostPm("place:" + cand + ":2.0:0", r => ans = r);
                while (h.MoveNext()) yield return null;
                float dd;
                if (ans != null && float.TryParse(ans.Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dd) && dd < closeDist - 0.3f)
                {
                    closeDist = dd;
                    closeCam = cand;
                }
                if (closeDist < 2.6f) break;
            }
            report.Fact("close_up_camera", op.Anchors[closeCam].Name + " at " + closeDist.ToString("0.0") + " m");
            op.Select(closeCam);
            h = HostPm("place:" + closeCam + ":2.0:0");
            while (h.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-pmodel-closeup.png");
            while (shot.MoveNext()) yield return null;
            report.Add("face_blurred_close_up", op.FaceBlur.LastCount >= 1, op.FaceBlur.LastCount + " patches, last rect " + FaceBlurRenderer.LastRect + " of " + FaceBlurRenderer.LastWidth + "x" + FaceBlurRenderer.LastHeight);
            string closeDetail;
            report.Add("close_up_feed_is_a_mosaic", CloseUpProof(op, closeCam, out closeDetail), closeDetail);
            var turns = new List<string>();
            bool allTurns = true;
            foreach (string turn in new[] { "45", "90", "-60", "150" })
            {
                h = HostPm("place:" + closeCam + ":2.0:" + turn);
                while (h.MoveNext()) yield return null;
                d = Delay(1.2f);
                while (d.MoveNext()) yield return null;
                turns.Add(turn + ":" + op.FaceBlur.LastCount);
                if (op.FaceBlur.LastCount < 1) allTurns = false;
            }
            shot = Screenshot(0, 0, "smoke-pmodel-turned.png");
            while (shot.MoveNext()) yield return null;
            h = HostPm("duck:1");
            while (h.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            bool ducked = model.LastPose.Crouch > 0.7f;
            int duckCount = op.FaceBlur.LastCount;
            shot = Screenshot(0, 0, "smoke-pmodel-ducked.png");
            while (shot.MoveNext()) yield return null;
            h = HostPm("duck:0");
            while (h.MoveNext()) yield return null;
            report.Add("blur_follows_turning_and_ducking", allTurns && ducked && duckCount >= 1, "turns " + string.Join(", ", turns.ToArray()) + "; ducked " + model.LastPose.Crouch.ToString("0.00") + " with " + duckCount + " patches");

            // 4b. Behind glass or an invisible blocker (review M1): the blur fails closed, so a collider the camera sees
            // through never hides the face.
            var survey = new List<string>();
            GlassSpot spot = FindSeeThroughSpot(op, survey);
            for (int i = 0; i < survey.Count; i++) report.Fact("see_through." + i.ToString("00"), survey[i]);
            if (spot == null) report.Add("face_blurred_behind_see_through_colliders", true, "no floor behind a see-through collider in any camera's view");
            else
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                h = HostPm("goto:" + spot.Cam + ":" + spot.Floor.x.ToString("0.000", inv) + ":" + spot.Floor.y.ToString("0.000", inv) + ":" + spot.Floor.z.ToString("0.000", inv));
                while (h.MoveNext()) yield return null;
                op.Select(spot.Cam);
                d = Delay(2f);
                while (d.MoveNext()) yield return null;
                int behind = op.FaceBlur.LastCount;
                Vector3 fc, fh;
                Quaternion fr;
                string line = "face hidden";
                if (model.FaceBox(out fc, out fr, out fh))
                    WithCameraShown(op, spot.Cam, () => line = SeeThroughLine(CameraAnchors.Position(op.Anchors[spot.Cam]), fc));
                shot = Screenshot(0, 0, "smoke-pmodel-behind-glass.png");
                while (shot.MoveNext()) yield return null;
                int thumbBefore = op.Feeds.BlurredRenders;
                Texture2D glassFeed = op.Feeds.CaptureTexture(spot.Cam, false, -1, 1024, 576);
                File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-behind-glass-feed.png"), ImageConversion.EncodeToPNG(glassFeed));
                UnityEngine.Object.Destroy(glassFeed);
                bool thumb = op.Feeds.BlurredRenders > thumbBefore;
                report.Add("face_blurred_behind_see_through_colliders", behind >= 1 && thumb && line != null && !line.StartsWith("opaque", StringComparison.Ordinal),
                    behind + " patches on the big view of " + op.Anchors[spot.Cam].Name + ", feed " + (thumb ? "blurred" : "NOT blurred") + ", the face "
                    + Vector3.Distance(fc, CameraAnchors.Position(op.Anchors[spot.Cam])).ToString("0.0") + " m away behind " + (line ?? "nothing") + " (found: " + spot.What + ")");
            }

            // 5. Infrared: the apartment's lights off.
            op.Select(0);
            h = HostPm("place:0:1.6:20");
            while (h.MoveNext()) yield return null;
            IEnumerator c2 = HostDoes("lightsoff");
            while (c2.MoveNext()) yield return null;
            w = Wait(() => op.SignalOf(0) == FeedSignal.Infrared && op.NightVision.MainActive, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            report.Add("main_room_in_infrared", ok, op.SignalOf(0).ToString());
            shot = Screenshot(0, 0, "smoke-pmodel-ir.png");
            while (shot.MoveNext()) yield return null;
            report.Add("face_blurred_in_infrared", op.FaceBlur.LastCount >= 1, op.FaceBlur.LastCount + " patches on the IR big view");
            int irBefore = op.Feeds.BlurredRenders;
            op.Feeds.Capture(0, true, Path.Combine(Plugin.DataDir, "smoke-pmodel-ir-feed.png"), out mean);
            report.Add("ir_feed_blurs_the_face", op.Feeds.BlurredRenders > irBefore, "an IR thumbnail capture with the face " + (op.Feeds.BlurredRenders > irBefore ? "blurred" : "NOT blurred"));
            var stageRt = new RenderTexture(256, 144, 16, RenderTextureFormat.ARGB32);
            stageRt.Create();
            op.Feeds.RenderStages(0, stageRt, (name, tex) =>
            {
                Texture2D g = Grab(tex);
                File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-irstage-" + name + ".png"), ImageConversion.EncodeToPNG(g));
                report.Fact("ir_stage." + name, "mean " + FeedRig.MeanOf(g.GetPixels32()).ToString("0.000"));
                UnityEngine.Object.Destroy(g);
            });
            stageRt.Release();
            UnityEngine.Object.Destroy(stageRt);
            op.Select(1);
            d = Delay(3f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-pmodel-ir-thumbnails.png");
            while (shot.MoveNext()) yield return null;
            c2 = HostDoes("lightson");
            while (c2.MoveNext()) yield return null;

            report.Fact("blur_patches_total", FaceBlurRenderer.Patches);
            report.Fact("blur_cpu", FaceBlurRenderer.CpuMs.ToString("0.0") + " ms for " + FaceBlurRenderer.Pictures + " pictures ("
                + (FaceBlurRenderer.CpuMs / Math.Max(1, FaceBlurRenderer.Pictures)).ToString("0.000") + " ms each, " + (FaceBlurRenderer.CpuMs / Math.Max(1, FaceBlurRenderer.Patches)).ToString("0.000") + " ms per patch drawn)");
            report.Fact("blur_skipped_behind_walls", FaceBlurRenderer.Occluded);
            report.Fact("feed_renders_total", op.Feeds.TotalRenders);
            report.Fact("feed_renders_blurred", op.Feeds.BlurredRenders);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        /// <summary>
        /// The main room camera's feed at 1024x576 with and without the blur: the face's rect is a mosaic (few colours) in the
        /// first and a face (many colours) in the second; both are saved (the second only on this PC, never shipped).
        /// </summary>
        bool CloseUpProof(OperatorGuest op, int camIndex, out string detail, string onFile = "smoke-pmodel-closeup-feed.png", string offFile = "smoke-pmodel-closeup-noblur.png")
        {
            Texture2D on = op.Feeds.CaptureTexture(camIndex, false, -1, 1024, 576);
            FaceBlurRenderer.Enabled = false;
            Texture2D off = op.Feeds.CaptureTexture(camIndex, false, -1, 1024, 576);
            FaceBlurRenderer.Enabled = true;
            var rects = new List<PixelRect>();
            Camera cam = op.Feeds.Camera;
            AnchorSpec a = op.Anchors[camIndex];
            cam.transform.position = CameraAnchors.Position(a);
            cam.transform.rotation = CameraAnchors.Rotation(a);
            cam.fieldOfView = a.Fov;
            cam.aspect = 16f / 9f;
            FaceBlurRenderer.Collect(cam, 1024, 576, rects);
            cam.ResetAspect();
            try
            {
                File.WriteAllBytes(Path.Combine(Plugin.DataDir, onFile), ImageConversion.EncodeToPNG(on));
                File.WriteAllBytes(Path.Combine(Plugin.DataDir, offFile), ImageConversion.EncodeToPNG(off));
                if (rects.Count == 0)
                {
                    detail = "no face rect";
                    return false;
                }
                PixelRect r = rects[0];
                int cOn = Colours(on, r), cOff = Colours(off, r), cols, rows;
                FaceBlur.Grid(r, out cols, out rows);
                detail = "rect " + r + ": " + cOn + " colours blurred (" + cols + "x" + rows + " blocks), " + cOff + " without the blur";
                return cOn <= cols * rows * 3 + 8 && cOff > cOn * 4;
            }
            finally
            {
                UnityEngine.Object.Destroy(on);
                UnityEngine.Object.Destroy(off);
            }
        }

        sealed class GlassSpot
        {
            public int Cam;
            public Vector3 Floor;
            public string What;
        }

        static readonly RaycastHit[] glassHits = new RaycastHit[32];

        sealed class ByDistance : IComparer<RaycastHit>
        {
            public int Compare(RaycastHit x, RaycastHit y) { return x.distance.CompareTo(y.distance); }
        }

        static readonly ByDistance byDistance = new ByDistance();

        static int Sorted(Vector3 from, Vector3 dir, float len)
        {
            int n = Physics.RaycastNonAlloc(from, dir, glassHits, len, FaceBlurRenderer.Occluders, QueryTriggerInteraction.Ignore);
            Array.Sort(glassHits, 0, n, byDistance);
            return n;
        }

        /// <summary>What stands between <paramref name="from"/> and <paramref name="to"/>: "opaque ..." for a wall that hides, a see-through collider, or null for nothing.</summary>
        static string SeeThroughLine(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            int n = Sorted(from, d.normalized, d.magnitude - 0.25f);
            string seen = null;
            for (int k = 0; k < n; k++)
            {
                string why = FaceBlurRenderer.WhyNotOpaque(glassHits[k].collider, glassHits[k].point);
                if (why == null) return "opaque " + CameraCheck.ShortPath(glassHits[k].collider.transform);
                if (seen == null) seen = CameraCheck.ShortPath(glassHits[k].collider.transform) + " (" + why + ")";
            }
            return seen;
        }

        /// <summary>
        /// Runs <paramref name="probe"/> while the scene is as camera <paramref name="i"/>'s picture shows it: the areas the game
        /// hides by the distance to the player switched on, as for a feed render (the blur classifies colliders then).
        /// </summary>
        static void WithCameraShown(OperatorGuest op, int i, Action probe)
        {
            var rt = RenderTexture.GetTemporary(16, 16, 16);
            int mask = 0;
            try
            {
                op.Feeds.RenderCustom(i, rt, c => { mask = c.cullingMask; c.cullingMask = 0; probe(); }, c => c.cullingMask = mask);
            }
            finally
            {
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// A spot to stand on behind a collider a camera's picture shows through (glass, an invisible blocker), found by rays
        /// across each camera's view (with that camera's areas shown): the main room camera first, then the nearest.
        /// <paramref name="survey"/> gets per camera what the rays hit first (how often a face behind it would be blurred
        /// over a wall).
        /// </summary>
        GlassSpot FindSeeThroughSpot(OperatorGuest op, List<string> survey)
        {
            GlassSpot best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < op.Anchors.Count; i++)
            {
                int cami = i;
                WithCameraShown(op, i, () => ScanCamera(op, cami, survey, ref best, ref bestScore));
            }
            return best;
        }

        /// <summary>Nothing opaque on the lines to a head anywhere 1.4-1.8 m above <paramref name="floor"/> and 0.2 m to either side (the real face is not exactly where the scan guessed).</summary>
        static bool RoomForAHead(Vector3 lens, Vector3 floor)
        {
            Vector3 side = Vector3.Cross(Vector3.up, floor - lens);
            side.y = 0f;
            side = side.normalized * 0.2f;
            for (int y = 0; y < 3; y++)
                for (int x = -1; x <= 1; x++)
                {
                    string line = SeeThroughLine(lens, floor + Vector3.up * (1.4f + 0.2f * y) + side * x);
                    if (line != null && line.StartsWith("opaque", StringComparison.Ordinal)) return false;
                }
            return true;
        }

        void ScanCamera(OperatorGuest op, int i, List<string> survey, ref GlassSpot best, ref float bestScore)
        {
            {
                AnchorSpec a = op.Anchors[i];
                Vector3 pos = CameraAnchors.Position(a);
                Quaternion rot = CameraAnchors.Rotation(a);
                float tanV = Mathf.Tan(a.Fov * 0.5f * Mathf.Deg2Rad), tanH = tanV * 16f / 9f;
                int opaque = 0, open = 0;
                var kinds = new Dictionary<string, int>();
                for (int gy = 0; gy < 14; gy++)
                    for (int gx = 0; gx < 24; gx++)
                    {
                        Vector3 dir = rot * new Vector3(((gx + 0.5f) / 12f - 1f) * tanH, ((gy + 0.5f) / 7f - 1f) * tanV, 1f).normalized;
                        int n = Sorted(pos, dir, 15f);
                        if (n == 0) { open++; continue; }
                        string why = FaceBlurRenderer.WhyNotOpaque(glassHits[0].collider, glassHits[0].point);
                        if (why == null) { opaque++; continue; }
                        string key = why.StartsWith("queue", StringComparison.Ordinal) || why.StartsWith("shader", StringComparison.Ordinal) ? "see-through material" : why;
                        int c;
                        kinds.TryGetValue(key, out c);
                        kinds[key] = c + 1;
                        float first = glassHits[0].distance, stop = 15f;
                        string what = CameraCheck.ShortPath(glassHits[0].collider.transform) + " (" + why + ")";
                        for (int k = 1; k < n; k++)
                            if (FaceBlurRenderer.Opaque(glassHits[k].collider, glassHits[k].point)) { stop = glassHits[k].distance; break; }
                        for (float dd = first + 0.6f; dd < Mathf.Min(stop - 0.4f, first + 4f); dd += 0.3f)
                        {
                            RaycastHit down;
                            Vector3 p = pos + dir * dd;
                            if (!Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out down, 2.4f, FaceBlurRenderer.Occluders, QueryTriggerInteraction.Ignore)) continue;
                            Vector3 f = down.point;
                            if (!Clear(f)) continue;
                            Vector3 face = f + Vector3.up * 1.6f;
                            Vector3 local = Quaternion.Inverse(rot) * (face - pos);
                            if (local.z < 0.8f || Mathf.Abs(local.x / local.z) > tanH * 0.8f || Mathf.Abs(local.y / local.z) > tanV * 0.8f) continue;
                            string line = SeeThroughLine(pos, face);
                            if (line == null || line.StartsWith("opaque", StringComparison.Ordinal) || !RoomForAHead(pos, f)) continue;
                            float score = local.z + (i == 0 ? 0f : 10f);
                            if (score < bestScore)
                            {
                                bestScore = score;
                                best = new GlassSpot { Cam = i, Floor = f, What = what + " from " + a.Name };
                            }
                            break;
                        }
                    }
                var parts = new List<string>();
                foreach (KeyValuePair<string, int> kv in kinds) parts.Add(kv.Value + " " + kv.Key);
                survey.Add(a.Name + ": of 336 rays " + opaque + " hit an opaque wall first, " + open + " nothing" + (parts.Count > 0 ? ", " + string.Join(", ", parts.ToArray()) : ""));
            }
        }

        static int Colours(Texture2D t, PixelRect r)
        {
            var seen = new HashSet<int>();
            for (int y = r.Y + 1; y < r.Y + r.H - 1; y++)
                for (int x = r.X + 1; x < r.X + r.W - 1; x++)
                {
                    Color32 c = t.GetPixel(x, y);
                    seen.Add((c.r << 16) | (c.g << 8) | c.b);
                }
            return seen.Count;
        }
    }
}
