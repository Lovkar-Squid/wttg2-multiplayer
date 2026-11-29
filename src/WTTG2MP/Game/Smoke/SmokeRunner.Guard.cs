using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Guard;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "guard" (plan M5, two instances, TCP loopback, both started with -mp-mode=guard). The guest is the guard: it
    /// stands up from the desk and every shared interaction goes through the game's own click handlers, which the mode A
    /// patches turn into requests: it opens the main door (the host's door stays open while the guard stands in it and closes
    /// once the guard walks away), locks it, is refused at the locked door, unlocks it, switches a light, flips the breaker
    /// after a blackout the host forces, is kept off the PC, picks up a box the host's drone delivered (the host's inventory
    /// gets it), picks up the motion sensor that box spawned, places it (one try out of reach is refused), takes it again and
    /// puts it back, picks up the doll maker's marker and places it at a tenant door, and reads the hacker feed (an address
    /// and a coin change). Then the host stands still and looks at the guard: BepInEx/wttg2mp/smoke-guard-near/far/walking/
    /// dark.png (each with a pixel check: the picture with and without the guard model), and the guest's own view of the
    /// hacker with the feed. A dropped connection resumes. Host commands: "smoke:gd:..." answered "smoke:gdack:...".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly CultureInfo Inv2 = CultureInfo.InvariantCulture;

        static string Gf(float f) { return f.ToString("0.###", Inv2); }

        static float P(string s) { return float.Parse(s, Inv2); }

        // ---------------------------------------------------------------- host

        IEnumerator GuardHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_guard_mode", ok && s.Mode == ModeId.Guard, s.StatusText + ", mode " + s.Mode);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke guard host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f); // no threats of the night during the smoke
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;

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
                if (!line.StartsWith("smoke:gd:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:gd:".Length);
                string head = cmd.Split(':')[0];
                string detail;
                try
                {
                    detail = GuardCommand(cmd);
                }
                catch (Exception e)
                {
                    detail = "error " + (e.InnerException ?? e).Message;
                    report.Add("host_gd_" + head, false, (e.InnerException ?? e).ToString());
                }
                if (head == "ship" || head == "shipmany")
                {
                    // the delivery gets its id in the next frame's read
                    yield return null;
                    yield return null;
                    detail = head == "ship" ? ShippedId() : ShippedIds();
                }
                if (head == "shot")
                {
                    yield return null;
                    yield return null; // the screenshot file is written at the end of a frame
                }
                yield return null;
                yield return null; // this frame's world deltas go out first
                s.SendChat("smoke:gdack:" + head + ":" + (detail ?? ""));
            }
            GuardHost gh = plugin.GuardHost;
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("guard_requests_applied", gh.Applied);
            report.Fact("guard_requests_refused", gh.Rejected);
            report.Fact("guard_world_states_sent", gh.StatesSent);
            report.Add("host_applied_the_guards_requests", gh.Applied >= 13 && gh.Rejected >= 2, gh.Applied + " applied, " + gh.Rejected + " refused");
            report.Add("host_intercepts_nothing", GuestInteractions.Intercepted == 0, GuestInteractions.Intercepted + " calls taken from the host's own world");
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        ShippedProductObject gdShipped;

        string ShippedId()
        {
            uint id = gdShipped != null ? plugin.GuardHost.SmokeIdOf(gdShipped) : 0;
            return id.ToString(Inv2);
        }

        readonly List<ShippedProductObject> gdShippedMany = new List<ShippedProductObject>();

        string ShippedIds()
        {
            var ids = new List<string>();
            foreach (ShippedProductObject b in gdShippedMany) ids.Add(plugin.GuardHost.SmokeIdOf(b).ToString(Inv2));
            return string.Join(",", ids.ToArray());
        }

        static ShadowMarketProductDefinition ShopProduct(string name)
        {
            var id = (HARDWARE_PRODUCTS)Enum.Parse(typeof(HARDWARE_PRODUCTS), name);
            foreach (ShadowMarketProductDefinition d in GameManager.ManagerSlinger.ProductsManager.ShadowMarketProducts)
                if (d.productID == id) return d;
            throw new InvalidOperationException("no shop product " + name);
        }

        static string DoorText(DoorTrigger d)
        {
            return "open=" + (Traverse.Create(d).Field<bool>("amOpend").Value ? 1 : 0) + " locked=" + (d.Locked ? 1 : 0) + " busy=" + (WorldObjects.IsBusy(d) ? 1 : 0);
        }

        string GuardCommand(string cmd)
        {
            string[] p = cmd.Split(':');
            HostWorldSync sync = plugin.HostSync;
            GhostManager ghosts = plugin.Ghosts;
            switch (p[0])
            {
                case "model":
                {
                    IAvatarView g = ghosts.Ghost;
                    var m = g as PlayerModel;
                    return (g == null ? "none" : g.Kind) + "|" + (m != null ? m.Look.ToString() : "-") + "|" + (g != null && g.Visible ? "visible" : "hidden")
                        + "|" + (InertProblem(g) ?? "inert") + "|" + (ghosts.FallbackReason ?? "");
                }
                case "door":
                    return DoorText(sync.Objects.Doors[p[1]]);
                case "closedist":
                    return Gf(Traverse.Create(sync.Objects.Doors[p[1]]).Field<float>("closeDistance").Value);
                case "light":
                    return sync.Objects.Lights[int.Parse(p[1], Inv2)].LightsAreOn ? "on" : "off";
                case "power":
                    return EnvironmentManager.PowerState.ToString();
                case "poweroff":
                    EnvironmentManager.PowerBehaviour.ForcePowerOff();
                    Modes.Operator.OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour) = false;
                    return EnvironmentManager.PowerState.ToString();
                case "pc":
                    return (ComputerPowerHook.Ins != null && ComputerPowerHook.Ins.PowerOn ? "on" : "off") + "|" + StateManager.PlayerState;
                case "ship":
                {
                    ProductsManager pm = GameManager.ManagerSlinger.ProductsManager;
                    ShadowMarketProductDefinition def = null;
                    foreach (ShadowMarketProductDefinition d in pm.ShadowMarketProducts) if (d.productID == HARDWARE_PRODUCTS.MOTION_SENSOR) def = d;
                    pm.ShipProduct(def);
                    List<ShippedProductObject> l = GuardObjects.ShippedNow();
                    gdShipped = l[l.Count - 1];
                    return null;
                }
                case "box":
                {
                    PackageInfo b;
                    if (!plugin.GuardHost.State.TryPackage(uint.Parse(p[1], Inv2), out b)) return "gone";
                    return b.Landed ? "landed" : "flying";
                }
                case "shipmany":
                {
                    // several deliveries in one go, the way the shop ends its ship timer (decisions R104): the drone takes the
                    // first, the others wait in its queue
                    ProductsManager pm = GameManager.ManagerSlinger.ProductsManager;
                    gdShippedMany.Clear();
                    for (int i = 1; i < p.Length; i++)
                    {
                        ShadowMarketProductDefinition def = ShopProduct(p[i]);
                        def.productIsPending = false;
                        def.productIsShipped = true;
                        pm.ShipProduct(def);
                        List<ShippedProductObject> l = GuardObjects.ShippedNow();
                        gdShippedMany.Add(l[l.Count - 1]);
                    }
                    return null;
                }
                case "boxat":
                {
                    // the host's box of a delivery: its phase in the game's delivery and where it is
                    ShippedProductObject o = plugin.GuardHost.SmokeBoxOf(uint.Parse(p[1], Inv2));
                    if (o == null) return "gone";
                    Vector3 bp = o.transform.position;
                    return GuardObjects.Phase(o) + "|" + Gf(bp.x) + "|" + Gf(bp.y) + "|" + Gf(bp.z);
                }
                case "shop":
                {
                    // per product: the shop's "SHIPPED!" flag and how many the hacker has
                    var parts = new List<string>();
                    for (int i = 1; i < p.Length; i++)
                    {
                        ShadowMarketProductDefinition def = ShopProduct(p[i]);
                        parts.Add((def.productIsShipped ? "1" : "0") + "/" + InventoryManager.GetProductCount(def.productID));
                    }
                    return string.Join(",", parts.ToArray());
                }
                case "held":
                    return GuardHost.BoxesHeld + "|" + GuardHost.BoxesHeldTotal;
                case "inv":
                {
                    List<MotionSensorObject> owned = GuardObjects.OwnedSensors();
                    return InventoryManager.GetProductCount(HARDWARE_PRODUCTS.MOTION_SENSOR) + "|" + (owned != null ? owned.Count : 0);
                }
                case "sensor":
                {
                    GuardSensor gs;
                    if (!plugin.GuardHost.State.TrySensor(int.Parse(p[1], Inv2), out gs)) return "none";
                    MotionSensorObject m = GuardObjects.OwnedSensors()[gs.Slot];
                    return gs.Where + "|" + Gf(gs.Pos.X) + "|" + Gf(gs.Pos.Y) + "|" + Gf(gs.Pos.Z) + "|" + (m.Placed ? 1 : 0) + "|" + (GuardObjects.SensorShown(m) ? 1 : 0);
                }
                case "marker":
                {
                    DollMakerManager dm = GuardObjects.DollMaker;
                    GuardObjects.MarkerObject().SpawnMeTo(GuardObjects.MarkerHomePos(dm), GuardObjects.MarkerHomeRot(dm));
                    Vector3 mp = GuardObjects.MarkerObject().transform.position;
                    return Gf(mp.x) + "|" + Gf(mp.y) + "|" + Gf(mp.z);
                }
                case "markerstate":
                {
                    GuardWorldState st = plugin.GuardHost.State;
                    return st.Marker + "|" + st.MarkerUnit + "|" + GuardObjects.ActiveUnitNumber() + "|" + (plugin.GuardHost.GuardHasMarker ? 1 : 0);
                }
                case "feed":
                {
                    GameManager.ManagerSlinger.AppManager.LaunchApp(SOFTWARE_PRODUCTS.ANN);
                    string url = GameManager.TheCloud.GetWikiURL(0);
                    GameManager.BehaviourManager.AnnBehaviour.GotoURL(url);
                    CurrencyManager.AddCurrency(25f);
                    return url;
                }
                case "stand":
                case "lock":
                    return PmCommand(p[0]);
                case "path":
                {
                    string r = PmCommand("path:0");
                    if (pmPath == null || r.StartsWith("none", StringComparison.Ordinal)) return "none " + r;
                    return Gf(pmPath[0].x) + "|" + Gf(pmPath[0].y) + "|" + Gf(pmPath[0].z) + "|" + Gf(pmPath[1].x) + "|" + Gf(pmPath[1].y) + "|" + Gf(pmPath[1].z);
                }
                case "hostat":
                {
                    // stand on floor point (p1, p2, p3), turned to yaw p4, the camera pitched by p5
                    roamController roam = roamController.Ins;
                    roam.transform.position = new Vector3(P(p[1]), P(p[2]), P(p[3])) + Vector3.up * 0.915f;
                    roam.transform.rotation = Quaternion.Euler(0f, P(p[4]), 0f);
                    MainCam().transform.localRotation = Quaternion.Euler(P(p[5]), 0f, 0f);
                    return "head " + V(MainCam().transform.position);
                }
                case "torch":
                {
                    InventoryManager.OwnsFlashlight = true;
                    FlashLightBehaviour fl = FlashLightBehaviour.Ins;
                    if (fl != null && fl.LightOn != (p[1] == "on")) fl.TriggerFlashLight();
                    return fl != null && fl.LightOn ? "on" : "off";
                }
                case "lightsoff":
                case "lightson":
                    return SwitchApartmentLights(p[0] == "lightson");
                case "shot":
                    return GuardShot(p[1]);
            }
            return "unknown";
        }

        /// <summary>
        /// The host's view of the guard: a screenshot, plus the main camera rendered twice into a small texture, with the guard
        /// model shown and hidden: the pixels that differ are the guard. Answers "changed|in view|distance|kind|look".
        /// </summary>
        string GuardShot(string name)
        {
            IAvatarView g = plugin.Ghosts.Ghost;
            Camera cam = MainCam();
            string path = Path.Combine(Plugin.DataDir, "smoke-guard-" + name + ".png");
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
            if (g == null || cam == null) return "0|no avatar or camera";
            Vector3 vp = cam.WorldToViewportPoint(g.HeadPosition);
            bool inView = vp.z > 0.2f && vp.x > 0f && vp.x < 1f && vp.y > 0f && vp.y < 1f;
            var rt = RenderTexture.GetTemporary(640, 360, 24, RenderTextureFormat.ARGB32);
            Texture2D shown = RenderTo(cam, rt);
            g.SetVisible(false);
            Texture2D hidden = RenderTo(cam, rt);
            g.SetVisible(true);
            RenderTexture.ReleaseTemporary(rt);
            Color32[] a = shown.GetPixels32(), b = hidden.GetPixels32();
            int changed = 0;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b) > 24) changed++;
            UnityEngine.Object.Destroy(shown);
            UnityEngine.Object.Destroy(hidden);
            var m = g as PlayerModel;
            return changed + "|" + (inView ? "in view" : "out of view") + "|" + Gf(Vector3.Distance(cam.transform.position, g.HeadPosition)) + "|" + g.Kind + "|" + (m != null ? m.Look.ToString() : "-");
        }

        static Texture2D RenderTo(Camera cam, RenderTexture rt)
        {
            RenderTexture old = cam.targetTexture, active = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = old;
            RenderTexture.active = rt;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = active;
            return t;
        }

        // ---------------------------------------------------------------- guest

        IEnumerator HostGd(string cmd, Action<string> result)
        {
            plugin.Session.SendChat("smoke:gd:" + cmd);
            string head = "smoke:gdack:" + cmd.Split(':')[0] + ":";
            string got = null;
            bool ok = false;
            IEnumerator w = Wait(() => (got = TakeInbox(head)) != null, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string detail = ok ? got.Substring(head.Length) : null;
            if (!ok) report.Add("host_gd_" + cmd.Split(':')[0], false, "no answer");
            if (result != null) result(detail);
        }

        /// <summary>Asks the host until <paramref name="want"/> holds for its answer (or the time is up); the last answer is returned.</summary>
        IEnumerator HostUntil(string cmd, Func<string, bool> want, float seconds, Action<bool, string> result)
        {
            float end = Time.realtimeSinceStartup + seconds;
            string last = null;
            bool ok = false;
            while (Time.realtimeSinceStartup < end)
            {
                IEnumerator q = HostGd(cmd, r => last = r);
                while (q.MoveNext()) yield return null;
                if (last != null && want(last))
                {
                    ok = true;
                    break;
                }
                IEnumerator d = Delay(0.25f);
                while (d.MoveNext()) yield return null;
            }
            result(ok, last);
        }

        /// <summary>The guard's own body (locked, so only the smoke moves it) on floor point <paramref name="floor"/>, facing <paramref name="yaw"/>.</summary>
        static void GuardTo(Vector3 floor, float yaw, float pitch = 0f)
        {
            roamController roam = roamController.Ins;
            roam.SetMasterLock(true); // again each time: a door that pushes the player out of its way unlocks the controller
            roam.transform.position = floor + Vector3.up * 0.915f;
            roam.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Camera c = MainCam();
            if (c != null) c.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>
        /// A floor spot beside the door, inside the apartment, whose head height is within the door's close distance, away from
        /// the sphere the door checks before it opens (a player standing there is pushed out of the way by the game, also the
        /// guard in the guest's world, and that is not what this step tests).
        /// </summary>
        static Vector3 DoorSpot(DoorTrigger d, float closeDistance, Vector3 desk)
        {
            Vector3 door = d.transform.position;
            Vector3 s0 = d.CheckForPlayerFirePOS + d.transform.forward * d.SphereCastRadius;
            Vector3 s1 = s0 + d.transform.forward * (d.SphereCastDistance + d.SphereCastRadius * 2f);
            Vector3 best = Floor(door + (desk - door).normalized * 0.5f);
            float bestScore = float.MaxValue;
            for (float r = 0.4f; r <= 1.3f; r += 0.15f)
                for (float a = 0f; a < 360f; a += 15f)
                {
                    Vector3 p = Floor(door + Quaternion.Euler(0f, a, 0f) * Vector3.forward * r);
                    if (Mathf.Abs(p.y - desk.y) > 0.15f || !Clear(p)) continue;
                    float head = Vector3.Distance(p + Vector3.up * 1.6f, door);
                    if (head > closeDistance - 0.25f) continue;
                    Vector3 q = p - s0, seg = s1 - s0;
                    q.y = 0f;
                    seg.y = 0f;
                    float t = seg.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(q, seg) / seg.sqrMagnitude) : 0f;
                    float away = (q - seg * t).magnitude;
                    if (away < 0.8f) continue;
                    float score = Vector3.Distance(p, desk);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = p;
                    }
                }
            return best;
        }

        static float YawTo(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        static Vector3 Floor(Vector3 p)
        {
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out hit, 4f, ~((1 << 2) | (1 << 12) | (1 << 9) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore)) return hit.point;
            return p;
        }

        static void Invoke(object o, string method, params object[] args)
        {
            AccessTools.Method(o.GetType(), method).Invoke(o, args.Length == 0 ? null : args);
        }

        /// <summary>The guard clicks: waits for the host's answer to a request the click sent; returns it (null = no request or no answer).</summary>
        IEnumerator Click(Action click, Action<RequestResultMsg> result)
        {
            GuardGuest gg = plugin.GuardGuest;
            int before = gg.ResultsOk + gg.ResultsRefused;
            int sent = gg.Sent;
            click();
            bool ok = false;
            IEnumerator w = Wait(() => gg.ResultsOk + gg.ResultsRefused > before, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            result(ok && gg.Sent > sent ? gg.LastResult : null);
        }

        static string Answer(RequestResultMsg r)
        {
            return r == null ? "no answer" : r.Reason + (string.IsNullOrEmpty(r.Detail) ? "" : " (" + r.Detail + ")");
        }

        IEnumerator GuardGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            GuardGuest gg = plugin.GuardGuest;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            foreach (string old in Directory.GetFiles(Plugin.DataDir, "smoke-guard-*.png")) File.Delete(old);
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_guard_mode", ok && s.Mode == ModeId.Guard, s.StatusText + ", mode " + s.Mode);
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            GhostManager ghosts = plugin.Ghosts;
            w = Wait(() => gm.Mirror.HasSnapshot && gg.Engaged && gg.Target != null && ghosts.Ghost != null && ghosts.Ghost.Visible, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("mirror_guard_world_and_hacker_shown", ok, "snapshot " + gm.Mirror.HasSnapshot + ", guard world " + (gg.Target != null ? gg.Target.Summary() : "none"));
            if (!ok) yield break;
            var hacker = ghosts.Ghost as PlayerModel;
            report.Add("guard_sees_the_hacker_model", hacker != null && hacker.Look == LookId.Hacker,
                ghosts.Ghost.Kind + (hacker != null ? ", " + hacker.Look + " look" : "") + (ghosts.FallbackReason != null ? " (" + ghosts.FallbackReason + ")" : ""));
            report.Add("hacker_has_his_name_tag", !FaceBlurRenderer.LabelsHidden, "tags hidden: " + FaceBlurRenderer.LabelsHidden);
            IEnumerator d = Delay(4f);
            while (d.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;

            // the guard stands up from the desk (the start cinematic leaves both at their desks; standing up before its last tween
            // has handed over to the desk controller lets that tween seat the guard again) and the smoke moves the body
            float seatedSince = -1f;
            w = Wait(() =>
            {
                if (StateManager.PlayerState != PLAYER_STATE.DESK) seatedSince = -1f;
                else if (seatedSince < 0f) seatedSince = Time.realtimeSinceStartup;
                return seatedSince > 0f && Time.realtimeSinceStartup - seatedSince > 1.5f;
            }, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_seated_after_the_intro", ok, StateManager.PlayerState.ToString());
            AccessTools.Method(typeof(deskController), "switchToRoamController").Invoke(ControllerManager.Get<deskController>(GAME_CONTROLLER.DESK), null);
            w = Wait(() => StateManager.PlayerState == PLAYER_STATE.ROAMING, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_stands_up", ok, StateManager.PlayerState.ToString());
            roamController.Ins.SetMasterLock(true);
            Vector3 desk = Floor(roamController.Ins.transform.position);
            string ans = null;
            IEnumerator q = HostGd("model", r => ans = r);
            while (q.MoveNext()) yield return null;
            string[] mp = (ans ?? "").Split('|');
            report.Add("host_sees_the_guard_model", mp.Length >= 4 && mp[0] == "model" && mp[1] == "Guard" && mp[3] == "inert", ans);

            // ---- doors: open by request; the host's door stays open while the guard stands in it
            DoorTrigger main = gm.Objects.Doors[RequestValidator.MainDoor];
            string closeDist = null;
            q = HostGd("closedist:MainDoor", r => closeDist = r);
            while (q.MoveNext()) yield return null;
            float cd = closeDist != null ? P(closeDist) : 1f;
            report.Fact("main_door_close_distance", closeDist);
            Vector3 doorPos = main.transform.position;
            Vector3 inside = desk - doorPos;
            inside.y = 0f;
            inside.Normalize();
            Vector3 near = DoorSpot(main, cd, desk);
            GuardTo(near, YawTo(near, doorPos));
            report.Fact("guard_by_the_door", V(near) + ", head " + Gf(Vector3.Distance(near + Vector3.up * 1.6f, doorPos)) + " m from the door");
            d = Delay(1f); // the host's picture of the guard gets there
            while (d.MoveNext()) yield return null;
            RequestResultMsg res = null;
            float t0 = Time.realtimeSinceStartup;
            IEnumerator c = Click(() => Invoke(main, "leftClickAction"), r => res = r);
            while (c.MoveNext()) yield return null;
            bool hostOpen = false;
            string hostDoor = null;
            IEnumerator u = HostUntil("door:MainDoor", a => a.StartsWith("open=1", StringComparison.Ordinal), 8f, (o, a) => { hostOpen = o; hostDoor = a; });
            while (u.MoveNext()) yield return null;
            w = Wait(() => Traverse.Create(main).Field<bool>("amOpend").Value, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_opens_the_main_door", res != null && res.Accepted && hostOpen && ok,
                "answer " + Answer(res) + " after " + (gg.LastResultSeconds * 1000).ToString("0") + " ms; host " + hostDoor + "; the guard's world open after " + ((Time.realtimeSinceStartup - t0) * 1000).ToString("0") + " ms (RTT " + (int)s.RttMs + " ms)");
            report.Add("the_click_was_intercepted", GuestInteractions.Count("door") >= 1, GuestInteractions.Count("door") + " door clicks taken");
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            q = HostGd("door:MainDoor", r => hostDoor = r);
            while (q.MoveNext()) yield return null;
            report.Add("host_door_stays_open_while_the_guard_is_in_it", hostDoor != null && hostDoor.StartsWith("open=1", StringComparison.Ordinal), hostDoor + " 4 s later, the guard " + Gf(Vector3.Distance(MainCam().transform.position, doorPos)) + " m away, close distance " + closeDist);
            Vector3 away = Floor(doorPos + inside * (cd + 3f));
            GuardTo(away, YawTo(away, doorPos));
            u = HostUntil("door:MainDoor", a => a.StartsWith("open=0", StringComparison.Ordinal), 8f, (o, a) => { hostOpen = !o; hostDoor = a; });
            while (u.MoveNext()) yield return null;
            w = Wait(() => !Traverse.Create(main).Field<bool>("amOpend").Value, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_door_closes_once_the_guard_walks_away", !hostOpen && ok, "host " + hostDoor + ", the guard's world closed: " + ok);
            w = Wait(() => !WorldObjects.IsBusy(main), 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            u = HostUntil("door:MainDoor", a => a == "open=0 locked=0 busy=0", 6f, (o, a) => hostDoor = a);
            while (u.MoveNext()) yield return null;

            // ---- lock, refused at the locked door, unlock
            c = Click(() => Invoke(main, "rightClickAction"), r => res = r);
            while (c.MoveNext()) yield return null;
            u = HostUntil("door:MainDoor", a => a.Contains("locked=1") && a.EndsWith("busy=0", StringComparison.Ordinal), 8f, (o, a) => { ok = o; hostDoor = a; });
            while (u.MoveNext()) yield return null;
            bool lockedHere = false;
            w = Wait(() => main.Locked && !WorldObjects.IsBusy(main), 8f, r => lockedHere = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_locks_the_main_door", res != null && res.Accepted && ok && lockedHere, "answer " + Answer(res) + "; host " + hostDoor + "; the guard's world locked " + lockedHere);
            c = Click(() => Invoke(main, "leftClickAction"), r => res = r);
            while (c.MoveNext()) yield return null;
            q = HostGd("door:MainDoor", r => hostDoor = r);
            while (q.MoveNext()) yield return null;
            report.Add("locked_door_refuses_the_guard", res != null && res.Reason == RequestReason.Locked && hostDoor != null && hostDoor.StartsWith("open=0", StringComparison.Ordinal),
                "answer " + Answer(res) + ", host " + hostDoor + ", notice '" + gg.LastNotice + "'");
            c = Click(() => Invoke(main, "rightClickAction"), r => res = r);
            while (c.MoveNext()) yield return null;
            u = HostUntil("door:MainDoor", a => a.Contains("locked=0") && a.EndsWith("busy=0", StringComparison.Ordinal), 8f, (o, a) => { ok = o; hostDoor = a; });
            while (u.MoveNext()) yield return null;
            report.Add("guard_unlocks_it_again", res != null && res.Accepted && ok, "answer " + Answer(res) + "; host " + hostDoor);

            // ---- a light switch
            int lightId = 0;
            LightTrigger lt = null;
            foreach (KeyValuePair<int, LightTrigger> kv in gm.Objects.Lights)
            {
                lightId = kv.Key;
                lt = kv.Value;
                break;
            }
            if (lt != null)
            {
                bool wasOn = lt.LightsAreOn;
                c = Click(() => Invoke(lt, "triggerLights"), r => res = r);
                while (c.MoveNext()) yield return null;
                string want = wasOn ? "off" : "on";
                string hostLight = null;
                u = HostUntil("light:" + lightId, a => a == want, 6f, (o, a) => { ok = o; hostLight = a; });
                while (u.MoveNext()) yield return null;
                bool here = false;
                w = Wait(() => lt.LightsAreOn != wasOn, 6f, r => here = r);
                while (w.MoveNext()) yield return null;
                report.Add("guard_switches_a_light", res != null && res.Accepted && ok && here, "answer " + Answer(res) + "; host " + hostLight + "; the guard's world " + (lt.LightsAreOn ? "on" : "off"));
                d = Delay(1f); // the switch's cooldown
                while (d.MoveNext()) yield return null;
                c = Click(() => Invoke(lt, "triggerLights"), r => res = r);
                while (c.MoveNext()) yield return null;
                w = Wait(() => lt.LightsAreOn == wasOn, 6f, r => here = r);
                while (w.MoveNext()) yield return null;
                report.Add("and_back", res != null && res.Accepted && here, Answer(res));
            }
            else report.Add("guard_switches_a_light", false, "no light switch in the guard's world");

            // ---- the breaker after a blackout
            string power = null;
            q = HostGd("poweroff", r => power = r);
            while (q.MoveNext()) yield return null;
            w = Wait(() => EnvironmentManager.PowerState == POWER_STATE.OFF, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("blackout_reaches_the_guard", ok, "host " + power);
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            c = Click(() => EnvironmentManager.PowerBehaviour.SwitchPowerOn(), r => res = r);
            while (c.MoveNext()) yield return null;
            u = HostUntil("power", a => a == "ON", 6f, (o, a) => { ok = o; power = a; });
            while (u.MoveNext()) yield return null;
            bool backHere = false;
            w = Wait(() => EnvironmentManager.PowerState == POWER_STATE.ON, 8f, r => backHere = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_flips_the_breaker", res != null && res.Accepted && ok && backHere, "answer " + Answer(res) + "; host " + power + "; the guard's world " + EnvironmentManager.PowerState);

            // ---- the PC is the hacker's
            w = Wait(() => StateManager.PlayerState == PLAYER_STATE.ROAMING, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string pcBefore = null, pcAfter = null;
            q = HostGd("pc", r => pcBefore = r);
            while (q.MoveNext()) yield return null;
            int pcBlocks = GuestInteractions.Count("pc");
            if (switchToComputerController.Ins != null) Invoke(switchToComputerController.Ins, "switchToComputerCon");
            if (PowerComputerTrigger.Ins != null) Invoke(PowerComputerTrigger.Ins, "powerOnComputer");
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            q = HostGd("pc", r => pcAfter = r);
            while (q.MoveNext()) yield return null;
            report.Add("guard_stays_off_the_pc", GuestInteractions.Count("pc") >= pcBlocks + 2 && StateManager.PlayerState == PLAYER_STATE.ROAMING && pcAfter == pcBefore,
                "blocked " + (GuestInteractions.Count("pc") - pcBlocks) + ", the guard " + StateManager.PlayerState + ", host PC " + pcBefore + " -> " + pcAfter + ", notice '" + gg.LastNotice + "'");

            // ---- a delivered box: the host's drone brings it, the guard's drone flies it in too, the guard picks it up
            string idText = null, inv0 = null;
            q = HostGd("inv", r => inv0 = r);
            while (q.MoveNext()) yield return null;
            q = HostGd("ship", r => idText = r);
            while (q.MoveNext()) yield return null;
            uint boxId = 0;
            uint.TryParse(idText ?? "", NumberStyles.None, Inv2, out boxId);
            ShippedProductObject box = null;
            w = Wait(() => (box = gg.BoxOf(boxId)) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("delivery_flies_in_for_the_guard", boxId > 0 && ok, "delivery #" + boxId + (box != null ? ", the guard's drone has it" : ""));
            bool landed = false;
            w = Wait(() => box != null && GuardObjects.Landed(box), 90f, r => landed = r);
            while (w.MoveNext()) yield return null;
            string hostBox = null;
            u = HostUntil("box:" + boxId, a => a == "landed", 30f, (o, a) => hostBox = a);
            while (u.MoveNext()) yield return null;
            report.Add("box_lands_in_both_worlds", landed && hostBox == "landed", "the guard's box landed " + landed + (box != null ? " at " + V(box.transform.position) : "") + ", host " + hostBox);
            if (box != null)
            {
                // the guard walks to it and looks at it
                Vector3 bp = Floor(box.transform.position);
                Vector3 stand = Floor(bp + (desk - bp).normalized * 1f);
                GuardTo(stand, YawTo(stand, bp), 35f);
                d = Delay(0.5f);
                while (d.MoveNext()) yield return null;
                ShippedProductObject theBox = box;
                c = Click(() => Invoke(theBox, "pickUpPackage"), r => res = r);
                while (c.MoveNext()) yield return null;
                string inv1 = null;
                u = HostUntil("inv", a => a != inv0 && a.StartsWith((int.Parse(inv0.Split('|')[0], Inv2) + 1).ToString(Inv2), StringComparison.Ordinal), 8f, (o, a) => { ok = o; inv1 = a; });
                while (u.MoveNext()) yield return null;
                bool goneHere = false;
                w = Wait(() => gg.BoxOf(boxId) == null, 8f, r => goneHere = r);
                while (w.MoveNext()) yield return null;
                q = HostGd("box:" + boxId, r => hostBox = r);
                while (q.MoveNext()) yield return null;
                report.Add("guard_picks_up_the_box_into_the_hackers_inventory", res != null && res.Accepted && ok && goneHere && hostBox == "gone",
                    "answer " + Answer(res) + "; host inventory/sensors " + inv0 + " -> " + inv1 + "; box gone on the host " + (hostBox == "gone") + ", in the guard's world " + goneHere);
            }

            // ---- the motion sensor that box spawned: take, place (one try out of reach), take again, put back
            List<MotionSensorObject> owned = null;
            w = Wait(() => (owned = GuardObjects.OwnedSensors()) != null && owned.Count >= 1 && GuardObjects.SensorShown(owned[0]), 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("the_new_sensor_is_on_its_shelf_spot_for_the_guard", ok, owned != null ? owned.Count + " sensors, slot 0 at " + (owned.Count > 0 ? V(owned[0].transform.position) : "-") : "none");
            if (ok)
            {
                MotionSensorObject sensor = owned[0];
                Vector3 shelf = sensor.transform.position;
                Vector3 st = Floor(shelf + (desk - shelf).normalized * 0.9f);
                GuardTo(st, YawTo(st, shelf), 20f);
                d = Delay(0.5f);
                while (d.MoveNext()) yield return null;
                c = Click(() => Invoke(sensor, "enterPlacementMode"), r => res = r);
                while (c.MoveNext()) yield return null;
                string hostSensor = null;
                u = HostUntil("sensor:0", a => a.StartsWith("Guard", StringComparison.Ordinal), 6f, (o, a) => { ok = o; hostSensor = a; });
                while (u.MoveNext()) yield return null;
                bool placing = false;
                w = Wait(() => StateManager.PlayerState == PLAYER_STATE.MOTION_SENSOR_PLACEMENT && GuardObjects.CarriedSensor() == sensor, 6f, r => placing = r);
                while (w.MoveNext()) yield return null;
                report.Add("guard_picks_up_the_sensor", res != null && res.Accepted && ok && placing, "answer " + Answer(res) + "; host " + hostSensor + "; the guard " + StateManager.PlayerState);

                Vector3 head = MainCam().transform.position;
                Vector3 fwd = roamController.Ins.transform.forward;
                Vector3 farPos = head + fwd * 6f;
                c = Click(() => sensor.PlaceMe(farPos, new Vector3(0f, 180f, 0f)), r => res = r);
                while (c.MoveNext()) yield return null;
                report.Add("a_sensor_out_of_reach_is_refused", res != null && res.Reason == RequestReason.TooFar && StateManager.PlayerState == PLAYER_STATE.MOTION_SENSOR_PLACEMENT, "answer " + Answer(res) + ", the guard still " + StateManager.PlayerState);

                Vector3 wall = head + fwd * 0.8f + Vector3.down * 0.3f;
                c = Click(() => sensor.PlaceMe(wall, new Vector3(0f, YawTo(wall, head), 0f)), r => res = r);
                while (c.MoveNext()) yield return null;
                u = HostUntil("sensor:0", a => a.StartsWith("Placed", StringComparison.Ordinal), 6f, (o, a) => { ok = o; hostSensor = a; });
                while (u.MoveNext()) yield return null;
                float off = 99f;
                if (ok)
                {
                    string[] sp = hostSensor.Split('|');
                    off = Vector3.Distance(new Vector3(P(sp[1]), P(sp[2]), P(sp[3])), wall);
                }
                bool placedHere = false;
                w = Wait(() => sensor.Placed && StateManager.PlayerState == PLAYER_STATE.ROAMING, 6f, r => placedHere = r);
                while (w.MoveNext()) yield return null;
                report.Add("guard_places_the_sensor", res != null && res.Accepted && ok && off < 0.05f && placedHere,
                    "answer " + Answer(res) + "; host " + hostSensor + " (" + Gf(off) + " m from the guard's spot); the guard's world placed " + sensor.Placed + ", the guard " + StateManager.PlayerState);

                c = Click(() => Invoke(sensor, "enterPlacementMode"), r => res = r);
                while (c.MoveNext()) yield return null;
                w = Wait(() => GuardObjects.CarriedSensor() == sensor, 6f, r => placing = r);
                while (w.MoveNext()) yield return null;
                c = Click(() => GuardObjects.Sensors.ReturnMotionSensor(), r => res = r);
                while (c.MoveNext()) yield return null;
                u = HostUntil("sensor:0", a => a.StartsWith("Home", StringComparison.Ordinal), 6f, (o, a) => { ok = o; hostSensor = a; });
                while (u.MoveNext()) yield return null;
                bool homeHere = false;
                w = Wait(() => !sensor.Placed && GuardObjects.SensorShown(sensor) && GuardObjects.CarriedSensor() == null && StateManager.PlayerState == PLAYER_STATE.ROAMING, 6f, r => homeHere = r);
                while (w.MoveNext()) yield return null;
                report.Add("guard_takes_it_again_and_puts_it_back", placing && res != null && res.Accepted && ok && homeHere && Vector3.Distance(sensor.transform.position, shelf) < 0.05f,
                    "answer " + Answer(res) + "; host " + hostSensor + "; the guard's world on its shelf spot " + homeHere);
            }

            // ---- the doll maker's marker
            string markerAt = null;
            q = HostGd("marker", r => markerAt = r);
            while (q.MoveNext()) yield return null;
            w = Wait(() => GuardObjects.MarkerShown(), 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            DollMakerMarkerBehaviour marker = GuardObjects.MarkerObject();
            report.Add("the_marker_shows_for_the_guard", ok, "host " + markerAt + ", the guard's world " + (marker != null ? V(marker.transform.position) : "none"));
            if (ok)
            {
                Vector3 mpos = marker.transform.position;
                Vector3 mst = Floor(mpos + (desk - mpos).normalized * 0.9f);
                GuardTo(mst, YawTo(mst, mpos), 30f);
                d = Delay(1f); // SpawnMeTo unlocks the marker after 0.75 s
                while (d.MoveNext()) yield return null;
                c = Click(() => Invoke(marker, "wasPickedUp"), r => res = r);
                while (c.MoveNext()) yield return null;
                string ms = null;
                u = HostUntil("markerstate", a => a.StartsWith("Guard", StringComparison.Ordinal), 6f, (o, a) => { ok = o; ms = a; });
                while (u.MoveNext()) yield return null;
                bool has = false;
                w = Wait(() => gg.View.GuestHasMarker && !GuardObjects.MarkerShown(), 6f, r => has = r);
                while (w.MoveNext()) yield return null;
                report.Add("guard_picks_up_the_marker", res != null && res.Accepted && ok && has, "answer " + Answer(res) + "; host " + ms + "; the guard has it " + has);
                int unit = gg.Target != null && gg.Target.OpenUnits.Count > 0 ? gg.Target.OpenUnits[0] : 0;
                DollMakerMarkerTrigger trig = GuardObjects.TriggerOf(unit);
                if (trig != null)
                {
                    InteractionHook th = trig.GetComponent<InteractionHook>();
                    report.Fact("marker_door_takes_it_in_the_guards_world", th != null && !th.ForceLock);
                    c = Click(() => Invoke(trig, "placeMarker"), r => res = r);
                    while (c.MoveNext()) yield return null;
                    u = HostUntil("markerstate", a => a.StartsWith("Placed|" + unit + "|" + unit, StringComparison.Ordinal), 6f, (o, a) => { ok = o; ms = a; });
                    while (u.MoveNext()) yield return null;
                    bool shown = false;
                    w = Wait(() => GuardObjects.MarkerShown() && !gg.View.GuestHasMarker, 6f, r => shown = r);
                    while (w.MoveNext()) yield return null;
                    report.Add("guard_places_the_marker_at_a_tenant_door", res != null && res.Accepted && ok && shown,
                        "unit " + unit + ": answer " + Answer(res) + "; host " + ms + "; the guard's world shows it at " + V(marker.transform.position));
                }
                else report.Add("guard_places_the_marker_at_a_tenant_door", false, "no open unit (" + (gg.Target != null ? gg.Target.OpenUnits.Count : -1) + ")");
            }

            // ---- the hacker feed
            string url = null;
            int linesBefore = gg.Feed.Added;
            q = HostGd("feed", r => url = r);
            while (q.MoveNext()) yield return null;
            bool sawUrl = false, sawCoins = false;
            w = Wait(() =>
            {
                foreach (FeedLine l in gg.Feed.Lines)
                {
                    if (url != null && l.Text.Contains(url)) sawUrl = true;
                    if (l.Text.StartsWith("+25 DOS coins", StringComparison.Ordinal)) sawCoins = true;
                }
                return sawUrl && sawCoins;
            }, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            var lines = new List<string>();
            foreach (FeedLine l in gg.Feed.Lines) lines.Add(l.ToString());
            report.Add("feed_shows_the_address_and_the_coins", ok, "url " + url + ": " + sawUrl + ", coins: " + sawCoins + "; " + (gg.Feed.Added - linesBefore) + " new lines");
            report.Fact("feed_lines", string.Join(" / ", lines.ToArray()));
            d = Delay(0.3f); // the panel redraws after the game's frame
            while (d.MoveNext()) yield return null;
            report.Add("feed_panel_on_screen", plugin.HackerFeed.Visible && plugin.HackerFeed.BodyText != null && plugin.HackerFeed.BodyText.Contains("+25 DOS coins"), plugin.HackerFeed.StatusText);
            report.Add("feed_shows_the_delivery", lines.Exists(l => l.Contains("A drone is bringing motion sensor")) && lines.Exists(l => l.Contains("The box was picked up")), null);

            // ---- several deliveries at once (decisions R104; the 23 Oct 2026 session lost the two deliveries that waited for the
            //      busy drone): three ships in one go, the guard picks up the first while the others are still on their way, two
            //      more while the drone is busy; every box flies in for the guard, lands where the host's lands and is picked up,
            //      and the shop shows none of them shipped afterwards
            IEnumerator rd = RapidDeliveries(desk);
            while (rd.MoveNext()) yield return null;

            // ---- the host looks at the guard
            IEnumerator h = HostGd("stand", null);
            while (h.MoveNext()) yield return null;
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            h = HostGd("lock", null);
            while (h.MoveNext()) yield return null;
            string path = null;
            q = HostGd("path", r => path = r);
            while (q.MoveNext()) yield return null;
            string[] pp = (path ?? "none").Split('|');
            if (pp.Length == 6)
            {
                Vector3 farEnd = new Vector3(P(pp[0]), P(pp[1]), P(pp[2])), nearEnd = new Vector3(P(pp[3]), P(pp[4]), P(pp[5]));
                Vector3 dir = (farEnd - nearEnd).normalized;
                float len = Vector3.Distance(farEnd, nearEnd);
                report.Fact("look_line", Gf(len) + " m");
                Vector3 hostFloor = nearEnd;
                h = HostGd("hostat:" + Gf(hostFloor.x) + ":" + Gf(hostFloor.y) + ":" + Gf(hostFloor.z) + ":" + Gf(YawTo(nearEnd, farEnd)) + ":6", null);
                while (h.MoveNext()) yield return null;

                IEnumerator shot = GuardShotAt(hostFloor + dir * Mathf.Min(2f, len), hostFloor, "near", 1500);
                while (shot.MoveNext()) yield return null;
                shot = GuardShotAt(farEnd, hostFloor, "far", 150);
                while (shot.MoveNext()) yield return null;

                // walking towards the host along the line, the picture taken half way
                float speed = 1.2f, walkStart = Time.realtimeSinceStartup, walkLen = Mathf.Max(0f, len - 1.5f);
                bool shotTaken = false;
                string walkAns = null;
                while (Time.realtimeSinceStartup - walkStart < walkLen / speed)
                {
                    float t = (Time.realtimeSinceStartup - walkStart) * speed;
                    Vector3 pos = farEnd - dir * t;
                    GuardTo(pos, YawTo(farEnd, nearEnd));
                    if (!shotTaken && t > walkLen * 0.45f)
                    {
                        shotTaken = true;
                        plugin.Session.SendChat("smoke:gd:shot:walking");
                    }
                    if (walkAns == null) walkAns = TakeInbox("smoke:gdack:shot:");
                    yield return null;
                }
                w = Wait(() => walkAns != null || (walkAns = TakeInbox("smoke:gdack:shot:")) != null, 15f, r => ok = r);
                while (w.MoveNext()) yield return null;
                CheckShot("walking", walkAns != null ? walkAns.Substring("smoke:gdack:shot:".Length) : null, 300);

                // a dark room: the apartment's lights off, the host's torch on
                h = HostGd("lightsoff", null);
                while (h.MoveNext()) yield return null;
                h = HostGd("torch:on", null);
                while (h.MoveNext()) yield return null;
                shot = GuardShotAt(hostFloor + dir * Mathf.Min(3f, len), hostFloor, "dark", 200);
                while (shot.MoveNext()) yield return null;
                h = HostGd("torch:off", null);
                while (h.MoveNext()) yield return null;
                h = HostGd("lightson", null);
                while (h.MoveNext()) yield return null;

                // the guard's own view: the hacker in front, the feed at the top right
                Vector3 me = hostFloor + dir * Mathf.Min(2.5f, len);
                GuardTo(me, YawTo(me, hostFloor), 4f);
                d = Delay(1.5f);
                while (d.MoveNext()) yield return null;
                Camera cam = MainCam();
                Vector3 hvp = cam.WorldToViewportPoint(ghosts.Ghost.HeadPosition);
                IEnumerator gs = Screenshot(0, 0, "smoke-guard-guest-view.png");
                while (gs.MoveNext()) yield return null;
                report.Add("guest_view_shows_the_hacker", hvp.z > 0.2f && hvp.x > 0.1f && hvp.x < 0.9f && hvp.y > 0.1f && hvp.y < 0.95f && ghosts.Ghost.Visible,
                    "hacker's head at " + V(hvp) + " in the guard's view, feed panel " + plugin.HackerFeed.Visible);
            }
            else report.Add("host_look_line", false, path);

            // ---- a dropped connection resumes; the guard world comes again in full
            int states = gg.StatesReceived;
            int errorsBefore = gg.ActionErrors;
            s.SimulateLoss("smoke: resume check");
            w = Wait(() => !s.PeerConnected, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            w = Wait(() => s.PeerConnected && gg.StatesReceived > states, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            owned = GuardObjects.OwnedSensors();
            report.Add("resume_brings_the_guard_world_again", ok && gg.ActionErrors == errorsBefore && owned != null && owned.Count == 1 && GuardObjects.MarkerShown(),
                "states " + states + " -> " + gg.StatesReceived + ", errors " + gg.ActionErrors + ", sensors " + (owned != null ? owned.Count : -1) + ", marker shown " + GuardObjects.MarkerShown());

            report.Fact("intercepted", "door " + GuestInteractions.Count("door") + ", lock " + GuestInteractions.Count("lock") + ", light " + GuestInteractions.Count("light") + ", breaker "
                + GuestInteractions.Count("breaker") + ", pc " + GuestInteractions.Count("pc") + ", box " + GuestInteractions.Count("box") + ", sensor " + GuestInteractions.Count("sensor") + ", marker " + GuestInteractions.Count("marker"));
            report.Fact("guard_requests", gg.Sent + " sent, " + gg.ResultsOk + " ok, " + gg.ResultsRefused + " refused");
            report.Fact("guard_world_steps", gg.ActionsDone + " (" + string.Join(", ", new List<string>(gg.RecentActions).ToArray()) + ")");
            report.Add("guard_world_steps_without_errors", gg.ActionErrors == 0, gg.ActionErrors + " errors");
            report.Add("guest_kill_switch_active", GuestSchedulers.Active(), null);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        /// <summary>The guard stands on <paramref name="at"/> facing the host; the host takes picture <paramref name="name"/>.</summary>
        static List<uint> Ids(string list)
        {
            var l = new List<uint>();
            if (string.IsNullOrEmpty(list)) return l;
            foreach (string s in list.Split(','))
            {
                uint id;
                l.Add(uint.TryParse(s, NumberStyles.None, Inv2, out id) ? id : 0);
            }
            return l;
        }

        static string Phases(GuardGuest gg, List<uint> ids)
        {
            var parts = new List<string>();
            foreach (uint i in ids)
            {
                ShippedProductObject b = gg.BoxOf(i);
                parts.Add("#" + i + " " + (b != null ? GuardObjects.Phase(b) + " at " + V(b.transform.position) : "none"));
            }
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>The guard walks to box <paramref name="id"/> and picks it up; true when the host took it and it is gone in both worlds.</summary>
        IEnumerator PickUpBox(uint id, Vector3 desk, Action<bool, string> result)
        {
            GuardGuest gg = plugin.GuardGuest;
            ShippedProductObject box = gg.BoxOf(id);
            if (box == null)
            {
                result(false, "#" + id + ": no box in the guard's world");
                yield break;
            }
            Vector3 bp = Floor(box.transform.position);
            Vector3 stand = Floor(bp + (desk - bp).normalized * 1f);
            GuardTo(stand, YawTo(stand, bp), 35f);
            IEnumerator d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            RequestResultMsg res = null;
            IEnumerator c = Click(() => Invoke(box, "pickUpPackage"), r => res = r);
            while (c.MoveNext()) yield return null;
            bool gone = false;
            IEnumerator w = Wait(() => gg.BoxOf(id) == null, 8f, r => gone = r);
            while (w.MoveNext()) yield return null;
            string host = null;
            IEnumerator q = HostGd("boxat:" + id, r => host = r);
            while (q.MoveNext()) yield return null;
            result(res != null && res.Accepted && gone && host == "gone", "#" + id + ": " + Answer(res) + ", gone here " + gone + ", host " + host);
        }

        /// <summary>
        /// Decisions R104 (written 23 Oct 2026 while the owner played, not run yet): several deliveries at once, the guard picking
        /// up in between. Three ships in one go (the drone takes the first, the other two wait in its queue): the waiting ones are
        /// not landed on the host and wait for the guard's drone too, and a click on one is refused; the guard picks up the first
        /// as soon as it lands, two more ships follow while the drone is busy; all four left land in both worlds where the host's
        /// lie, the guard picks every one up, the shop shows none of them shipped, and the held boxes go back to the pool.
        /// </summary>
        IEnumerator RapidDeliveries(Vector3 desk)
        {
            GuardGuest gg = plugin.GuardGuest;
            bool ok = false;
            string many = null;
            IEnumerator q = HostGd("shipmany:REMOTE_VPN:POLICE_SCANNER:FLOPPY_DISK", r => many = r);
            while (q.MoveNext()) yield return null;
            List<uint> ids = Ids(many);
            bool idsOk = ids.Count == 3 && !ids.Contains(0) && ids[0] != ids[1] && ids[1] != ids[2];
            report.Add("rapid_deliveries_get_their_own_ids", idsOk, "host ids " + many);
            if (!idsOk) yield break;
            IEnumerator w = Wait(() => ids.TrueForAll(i => gg.BoxOf(i) != null), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("every_rapid_delivery_flies_in_for_the_guard", ok, Phases(gg, ids));

            // the 23 Oct 2026 bug: a box waiting for the busy drone read as landed (at the pool's spot), so the guard's world put
            // it down there and never flew it in
            string waiting = null;
            q = HostGd("boxat:" + ids[2], r => waiting = r);
            while (q.MoveNext()) yield return null;
            ShippedProductObject queued = gg.BoxOf(ids[2]);
            report.Add("a_delivery_waiting_for_the_drone_is_not_landed", waiting != null && waiting.StartsWith("Queued", StringComparison.Ordinal)
                && queued != null && GuardObjects.Phase(queued) == BoxPhase.Queued, "host " + waiting + "; the guard's world " + Phases(gg, ids));
            if (queued != null)
            {
                RequestResultMsg early = null;
                IEnumerator c0 = Click(() => Invoke(queued, "pickUpPackage"), r => early = r);
                while (c0.MoveNext()) yield return null;
                report.Add("a_waiting_box_cannot_be_picked_up_yet", early != null && early.Reason == RequestReason.Busy, Answer(early));
            }

            // the first lands in both worlds; the guard picks it up while the other two are still on their way
            ShippedProductObject first = gg.BoxOf(ids[0]);
            w = Wait(() => first != null && GuardObjects.Landed(first), 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string hostFirst = null;
            IEnumerator u = HostUntil("boxat:" + ids[0], a => a.StartsWith("Landed", StringComparison.Ordinal), 30f, (o, a) => hostFirst = a);
            while (u.MoveNext()) yield return null;
            report.Add("the_first_rapid_delivery_lands_in_both_worlds", ok && hostFirst != null && hostFirst.StartsWith("Landed", StringComparison.Ordinal),
                "host " + hostFirst + "; the guard's world " + Phases(gg, ids));
            string held0 = null, held1 = null, why = null;
            q = HostGd("held", r => held0 = r);
            while (q.MoveNext()) yield return null;
            bool picked = false;
            IEnumerator pk = PickUpBox(ids[0], desk, (o, a) => { picked = o; why = a; });
            while (pk.MoveNext()) yield return null;
            q = HostGd("held", r => held1 = r);
            while (q.MoveNext()) yield return null;
            report.Add("guard_picks_up_a_box_while_others_are_on_their_way", picked, why + "; the others " + Phases(gg, ids));
            report.Add("the_picked_up_box_is_held_back_from_the_pool", held0 != null && held1 != null && P(held1.Split('|')[1]) > P(held0.Split('|')[1]),
                "held now|ever: " + held0 + " -> " + held1);

            // two more while the drone is busy
            q = HostGd("shipmany:BLUE_WHISPER:WIFI_DONGLE_LEVEL2", r => many = r);
            while (q.MoveNext()) yield return null;
            List<uint> more = Ids(many);
            report.Add("more_deliveries_while_the_drone_is_busy", more.Count == 2 && !more.Contains(0) && !ids.Contains(more[0]), "host ids " + many);
            var rest = new List<uint> { ids[1], ids[2] };
            foreach (uint i in more) if (i != 0) rest.Add(i);
            w = Wait(() => rest.TrueForAll(i =>
            {
                ShippedProductObject b = gg.BoxOf(i);
                return b != null && GuardObjects.Landed(b);
            }), 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("every_rapid_delivery_lands_for_the_guard", ok, Phases(gg, rest));
            IEnumerator dl = Delay((float)Deliveries.SettleAfter + 1f); // a box that lies far from the host's is settled by then
            while (dl.MoveNext()) yield return null;
            float worst = 0f;
            var where = new List<string>();
            foreach (uint i in rest)
            {
                string at = null;
                u = HostUntil("boxat:" + i, a => a.StartsWith("Landed", StringComparison.Ordinal), 30f, (o, a) => at = a);
                while (u.MoveNext()) yield return null;
                ShippedProductObject b = gg.BoxOf(i);
                string[] f = at != null ? at.Split('|') : new string[0];
                float dist = f.Length == 4 && f[0] == "Landed" && b != null ? Vector3.Distance(new Vector3(P(f[1]), P(f[2]), P(f[3])), b.transform.position) : 999f;
                worst = Mathf.Max(worst, dist);
                where.Add("#" + i + " host " + at + ", guard " + (b != null ? V(b.transform.position) : "none"));
            }
            report.Add("every_box_lies_where_the_hosts_lies", worst < Deliveries.SettleDistance, "worst " + Gf(worst) + " m, settled " + gg.Settled + ": " + string.Join("; ", where.ToArray()));

            // the guard picks up every one of them; the shop's "SHIPPED!" goes away for each
            var pickedAll = new List<string>();
            int n = 0;
            foreach (uint i in rest)
            {
                pk = PickUpBox(i, desk, (o, a) => { if (o) n++; pickedAll.Add(a); });
                while (pk.MoveNext()) yield return null;
            }
            report.Add("guard_picks_up_every_rapid_delivery", n == rest.Count, n + "/" + rest.Count + ": " + string.Join("; ", pickedAll.ToArray()));
            string shop = null;
            u = HostUntil("shop:REMOTE_VPN:POLICE_SCANNER:FLOPPY_DISK:BLUE_WHISPER:WIFI_DONGLE_LEVEL2",
                a => Array.TrueForAll(a.Split(','), x => x.StartsWith("0/", StringComparison.Ordinal)), 8f, (o, a) => { ok = o; shop = a; });
            while (u.MoveNext()) yield return null;
            report.Add("the_shop_shows_nothing_shipped_after_the_pickups", ok, "shipped/owned per product: " + shop);
            string held2 = null;
            u = HostUntil("held", a => a.StartsWith("0|", StringComparison.Ordinal), 6f, (o, a) => { ok = o; held2 = a; });
            while (u.MoveNext()) yield return null;
            report.Add("picked_up_boxes_go_back_to_the_pool_after_the_timer", ok, "held now|ever: " + held2);
        }

        IEnumerator GuardShotAt(Vector3 at, Vector3 hostFloor, string name, int minPixels)
        {
            GuardTo(at, YawTo(at, hostFloor) + 25f); // turned a little, so the face and a side show
            IEnumerator d = Delay(2f); // the host's interpolated picture settles
            while (d.MoveNext()) yield return null;
            string ans = null;
            IEnumerator q = HostGd("shot:" + name, r => ans = r);
            while (q.MoveNext()) yield return null;
            CheckShot(name, ans, minPixels);
        }

        void CheckShot(string name, string ans, int minPixels)
        {
            string[] a = (ans ?? "").Split('|');
            int changed;
            bool ok = a.Length >= 5 && int.TryParse(a[0], NumberStyles.None, Inv2, out changed) && changed >= minPixels && a[1] == "in view" && a[3] == "model" && a[4] == "Guard";
            report.Add("host_picture_" + name + "_shows_the_guard", ok, "changed pixels|view|distance|kind|look = " + ans + " (at least " + minPixels + " of 640x360)");
        }
    }
}
