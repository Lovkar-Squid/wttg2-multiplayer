using System;
using System.Collections;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Runs a smoke scenario inside the real game (-mp-smoke=&lt;name&gt;), writes BepInEx/wttg2mp/smoke-&lt;name&gt;.json and
    /// quits. Scenarios: load, newgame, pair-host, pair-guest (the last two are started together by
    /// tools/smoke.ps1 -Scenario pair), makesave and continue (used by tools/smoke.ps1 -Scenario save, which backs
    /// up and restores the real save), steam (SmokeRunner.Steam.cs) and mirror-host / mirror-guest
    /// (SmokeRunner.Mirror.cs, started together by tools/smoke.ps1 -Scenario mirror) and cheats-host / cheats-guest (SmokeRunner.Cheats.cs). The scenario is an iterator stepped once per
    /// frame inside try/catch, so an exception still produces a (failed) report.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        const float DefaultTimeout = 420f;

        readonly float globalTimeout = DefaultTimeout;

        readonly Plugin plugin;
        readonly string scenario;
        readonly SmokeReport report;
        readonly IEnumerator steps;
        readonly float startedAt;
        bool finished;
        float quitAt = -1f;

        public SmokeRunner(Plugin plugin, string scenario)
        {
            this.plugin = plugin;
            this.scenario = scenario;
            report = new SmokeReport(scenario);
            startedAt = Time.realtimeSinceStartup;
            string old = ResultPath;
            if (File.Exists(old)) File.Delete(old);
            switch (scenario)
            {
                case "load": steps = Load(); break;
                case "newgame": steps = NewGame(); break;
                case "assistant": steps = AssistantSmoke(); break;
                case "pair-host": steps = PairHost(); break;
                case "pair-guest": steps = PairGuest(); break;
                case "makesave": steps = MakeSave(); break;
                case "continue": steps = ContinueAsGuest(); break;
                case "steam": steps = SteamLobbySmoke(); break;
                case "mirror-host": steps = MirrorHost(); break;
                case "mirror-guest": steps = MirrorGuest(); break;
                case "soak-host": steps = SoakHost(); break;
                case "soak-guest": steps = SoakGuest(); break;
                case "cameras": steps = CameraDump(); break;
                case "survey": steps = Survey(); break;
                case "props": steps = PropsSurvey(); break;
                case "camaudit": steps = CameraAudit(); break;
                case "pmsurvey": steps = PlayerModelSurvey(); break;
                case "pmodel": steps = PlayerModelStudio(); break;
                case "pmfeeds-host": steps = PlayerFeedsHost(); break;
                case "pmfeeds-guest": steps = PlayerFeedsGuest(); break;
                case "building-host": steps = BuildingHostSmoke(); break;
                case "building-guest": steps = BuildingGuestSmoke(); break;
                case "operator-host": steps = OperatorHostSmoke(); break;
                case "operator-guest": steps = OperatorGuestSmoke(); break;
                case "threats-host": steps = ThreatsHostSmoke(); break;
                case "threats-guest": steps = ThreatsGuestSmoke(); break;
                case "breather-host": steps = BreatherHostSmoke(); break;
                case "breather-guest": steps = BreatherGuestSmoke(); break;
                case "intel-host": steps = IntelHostSmoke(); break;
                case "intel-guest": steps = IntelGuestSmoke(); break;
                case "ui-host": steps = UiHostSmoke(); break;
                case "ui-guest": steps = UiGuestSmoke(); break;
                case "anomaly-host": steps = AnomalyHostSmoke(); break;
                case "anomaly-guest": steps = AnomalyGuestSmoke(); break;
                case "cheats-host": steps = CheatsHostSmoke(); break;
                case "cheats-guest": steps = CheatsGuestSmoke(); break;
                case "guard-host": steps = GuardHostSmoke(); break;
                case "guard-guest": steps = GuardGuestSmoke(); break;
                case "coop-death-host": steps = CoopDeathHostSmoke(); break;
                case "coop-death-guest": steps = CoopDeathGuestSmoke(); break;
                case "director-host": steps = DirectorHostSmoke(); break;
                case "director-guest": steps = DirectorGuestSmoke(); break;
                case "versus-host": steps = VersusHostSmoke(); break;
                case "versus-guest": steps = VersusGuestSmoke(); break;
                case "versus-attacks-host": steps = VersusAttacksHostSmoke(); break;
                case "versus-link-host": steps = VersusLinkHostSmoke(); break;
                default:
                    report.Add("scenario_known", false, "unknown scenario '" + scenario + "'");
                    break;
            }
            if (scenario.StartsWith("operator", StringComparison.Ordinal)) globalTimeout = 600f;
            if (scenario.StartsWith("assistant", StringComparison.Ordinal)) globalTimeout = 600f;
            if (scenario.StartsWith("intel", StringComparison.Ordinal)) globalTimeout = 720f;
            if (scenario.StartsWith("threats", StringComparison.Ordinal)) globalTimeout = 1000f;
            if (scenario.StartsWith("breather", StringComparison.Ordinal)) globalTimeout = 720f;
            if (scenario.StartsWith("ui-", StringComparison.Ordinal)) globalTimeout = 780f;
            if (scenario.StartsWith("anomaly", StringComparison.Ordinal)) globalTimeout = 1400f;
            if (scenario.StartsWith("cheats", StringComparison.Ordinal)) globalTimeout = 1500f;
            if (scenario.StartsWith("pmfeeds", StringComparison.Ordinal)) globalTimeout = 900f;
            if (scenario.StartsWith("guard", StringComparison.Ordinal)) globalTimeout = 900f;
            if (scenario.StartsWith("coop-death", StringComparison.Ordinal)) globalTimeout = 900f;
            if (scenario.StartsWith("versus", StringComparison.Ordinal)) globalTimeout = 1300f;
            if (scenario.StartsWith("soak", StringComparison.Ordinal))
                globalTimeout = (plugin.Args.SoakMinutes > 0 ? plugin.Args.SoakMinutes : 20f) * 60f + 600f;
            MpLog.Info("smoke scenario '" + scenario + "' started");
        }

        string ResultPath { get { return Path.Combine(Plugin.DataDir, "smoke-" + scenario + ".json"); } }

        float Elapsed { get { return Time.realtimeSinceStartup - startedAt; } }

        public void Update()
        {
            if (finished)
            {
                if (quitAt > 0 && Time.realtimeSinceStartup >= quitAt)
                {
                    quitAt = -1f;
                    MpLog.Info("smoke: quitting");
                    Application.Quit();
                }
                return;
            }
            if (steps == null)
            {
                Finish();
                return;
            }
            if (Elapsed > globalTimeout)
            {
                report.Add("finished_in_time", false, "scenario still running after " + globalTimeout + " s");
                Finish();
                return;
            }
            try
            {
                if (!steps.MoveNext()) Finish();
            }
            catch (Exception e)
            {
                report.Add("no_exception", false, e.ToString());
                Finish();
            }
        }

        void Finish()
        {
            finished = true;
            report.Fact("elapsed_s", Elapsed.ToString("0.0"));
            report.Fact("mod_log", Path.GetFileName(MpLog.FilePath));
            try
            {
                report.Write(ResultPath);
            }
            catch (Exception e)
            {
                MpLog.Error("could not write the smoke result: " + e);
            }
            if (plugin.Session.Active) plugin.Session.Stop("smoke finished");
            quitAt = Time.realtimeSinceStartup + 2f;
        }

        /// <summary>Yields frames until <paramref name="cond"/> holds or <paramref name="seconds"/> pass.</summary>
        IEnumerator Wait(Func<bool> cond, float seconds, Action<bool> result)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond())
            {
                if (Time.realtimeSinceStartup > end)
                {
                    result(false);
                    yield break;
                }
                yield return null;
            }
            result(true);
        }

        IEnumerator Delay(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        void CommonFacts()
        {
            report.Fact("mod_version", Plugin.Version);
            report.Fact("bepinex_version", typeof(BepInEx.Paths).Assembly.GetName().Version);
            report.Fact("unity_version", Application.unityVersion);
            report.Fact("game_build_id", GameBridge.GameBuildId);
            report.Fact("hook_audit", (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count);
            foreach (HookTarget h in HookTargets.All)
                if (h.Error != null) report.Fact("hook_missing." + h.Id, h.Error);
        }

        // ---------------------------------------------------------------- load

        IEnumerator Load()
        {
            CommonFacts();
            report.Add("plugin_loaded", true, "WTTG2MP " + Plugin.Version);
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved, patches applied");
            report.Add("config_written", File.Exists(plugin.Cfg.ConfigPath), "wttg2mp.cfg");
            report.Add("run_in_background", Application.runInBackground, null);
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_screen_detected", ok, "phase " + GameBridge.Phase + " after " + Elapsed.ToString("0.0") + " s");
            yield return null;
            report.Add("lobby_shown_on_title", plugin.Lobby.Visible, null);

            // Fallback (M11): without Steam the window opens on the Direct IP tab, with Steam on the Steam tab.
            w = Wait(() => plugin.Lobby.TabShown != null, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            bool steam = Steam.SteamGate.Available;
            report.Fact("steam_available", steam);
            report.Add("lobby_tab_follows_steam", plugin.Lobby.TabShown == (steam ? "steam" : "direct"),
                "Steam " + (steam ? "available" : "not available (" + Steam.SteamGate.UnavailableReason + ")") + ", tab " + (plugin.Lobby.TabShown ?? "none"));
        }

        // ---------------------------------------------------------------- newgame

        IEnumerator NewGame()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;

            GameBridge.SaveFileState before = GameBridge.ProbeSaveFile();
            report.Fact("save_before", before);
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke newgame"), null);
            float t0 = Time.realtimeSinceStartup;

            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("reached_TheGameIsLive", ok, "after " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s");
            if (!ok) yield break;
            report.Add("fresh_world_not_continued", !DataManager.ContinuedGame, "DataManager.ContinuedGame " + DataManager.ContinuedGame);

            IEnumerator d = Delay(3f);
            while (d.MoveNext()) yield return null;
            DumpRuntimeFacts();

            // The ghost renders with the shaders available in this build.
            GhostAvatar probe = GhostAvatar.Create("probe");
            Camera cam;
            if (CameraManager.Get(CAMERA_ID.MAIN, out cam))
            {
                Vector3 head = cam.transform.position + cam.transform.forward * 1.5f;
                var pose = new Core.Interp.PoseSample
                {
                    Head = new Core.Interp.Vec3(head.x, head.y, head.z),
                    Body = new Core.Interp.Vec3(head.x, head.y - 0.7f, head.z),
                    Yaw = cam.transform.eulerAngles.y + 180f,
                    PlayerState = 1,
                };
                probe.Apply(pose);
            }
            yield return null;
            int pixels = ProbeGhost(probe, Path.Combine(Plugin.DataDir, "smoke-newgame-ghost.png"));
            report.Add("ghost_renders", pixels > 100, pixels + " ghost pixels in a 256x256 probe (" + lastProbe + "; shader " + GhostAvatar.ShaderUsed + ")");
            report.Add("ghost_has_no_collider_camera_listener", GhostIsInert(probe), null);
            UnityEngine.Object.Destroy(probe.gameObject);

            ExerciseSaveGuard();
            GameBridge.SaveFileState after = GameBridge.ProbeSaveFile();
            report.Fact("save_after", after);
            report.Fact("blocked_writes", SaveGuard.BlockedWrites);
            report.Fact("blocked_clears", SaveGuard.BlockedClears);
            report.Add("save_file_untouched", before.SameAs(after), before + " -> " + after);
        }

        void DumpRuntimeFacts()
        {
            Camera main = Camera.main;
            report.Fact("camera_main", main == null ? "null" : main.name + " tag=" + main.tag + " layer=" + LayerName(main.gameObject.layer));
            Camera mgr;
            if (CameraManager.Get(CAMERA_ID.MAIN, out mgr) && mgr != null)
                report.Fact("camera_manager_main", mgr.name + " tag=" + mgr.tag + " layer=" + LayerName(mgr.gameObject.layer) + " same_as_Camera.main=" + (mgr == main));

            roamController roam = roamController.Ins;
            if (roam != null)
            {
                report.Fact("player_layer", LayerName(roam.gameObject.layer));
                report.Fact("player_root_pos", roam.transform.position.ToString("F3"));
                var cc = roam.GetComponent<CharacterController>();
                if (cc != null) report.Fact("player_character_controller", "height=" + cc.height + " radius=" + cc.radius + " center=" + cc.center.ToString("F3"));
                if (mgr != null) report.Fact("camera_minus_root_y", (mgr.transform.position.y - roam.transform.position.y).ToString("F3"));
            }
            InteractionManager im = GameManager.InteractionManager;
            if (im != null) report.Fact("interaction_layer_mask", MaskNames(im.Layer.value) + " (" + im.Layer.value + ")");
            if (GameManager.StageManager != null) report.Fact("stage_default_controller", GameManager.StageManager.DefaultController);
            if (GameManager.TimeKeeper != null)
            {
                report.Fact("timekeeper_secondsToMin", Traverse.Create(GameManager.TimeKeeper).Field<float>("secondsToMin").Value);
                report.Fact("game_clock", GameManager.TimeKeeper.GetCurrentTimeString());
            }
            report.Fact("player_state", StateManager.PlayerState);
            report.Fact("player_location", StateManager.PlayerLocation);
            report.Fact("leet_mode", DataManager.LeetMode);
            if (ComputerChairObject.Ins != null) report.Fact("chair_pos", ComputerChairObject.Ins.transform.position.ToString("F3"));
            string scenes = "";
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                scenes += (i > 0 ? ", " : "") + "#" + s.buildIndex + " " + s.name;
            }
            report.Fact("scenes_loaded", scenes);
            string layers = "";
            for (int i = 0; i < 32; i++)
            {
                string n = LayerMask.LayerToName(i);
                if (!string.IsNullOrEmpty(n)) layers += (layers.Length > 0 ? ", " : "") + i + "=" + n;
            }
            report.Fact("layers", layers);
            report.Fact("shader_Unlit/Color", Shader.Find("Unlit/Color") != null);
            report.Fact("shader_Sprites/Default", Shader.Find("Sprites/Default") != null);
        }

        static string LayerName(int layer)
        {
            string n = LayerMask.LayerToName(layer);
            return layer + (string.IsNullOrEmpty(n) ? "" : ":" + n);
        }

        static string MaskNames(int mask)
        {
            string s = "";
            for (int i = 0; i < 32; i++)
                if ((mask & (1 << i)) != 0) s += (s.Length > 0 ? "|" : "") + LayerName(i);
            return s;
        }

        static bool GhostIsInert(IAvatarView v)
        {
            return InertProblem(v) == null;
        }

        /// <summary>
        /// What an avatar holds that it must not (null: nothing). Every component must be on the allow list (review L7): transforms,
        /// meshes and their renderers, our torch light, the name tag's canvas, behaviours of ours or uGUI's (decisions R84: none of
        /// the game's), and animators that play nothing of the game (no controller, or switched off). So a light, rigid body,
        /// particle system, NavMesh agent, collider, camera or audio component the stripping missed is caught.
        /// </summary>
        static string InertProblem(IAvatarView v)
        {
            GameObject g = v.Root;
            int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
            foreach (Transform t in g.GetComponentsInChildren<Transform>(true))
                if (t.gameObject.layer != ignoreRaycast) return "layer " + t.gameObject.layer + " on " + t.name;
            int renderers = 0, lights = 0;
            foreach (Component c in g.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                if (c is Transform || c is MeshFilter || c is Canvas || c is CanvasRenderer) continue;
                if (c is MeshRenderer || c is SkinnedMeshRenderer) { renderers++; continue; }
                if (c is Light && c.name == "Torch" && ++lights == 1) continue;
                var a = c as Animator;
                if (a != null)
                {
                    if (a.enabled && a.runtimeAnimatorController != null) return "animator " + a.name + " plays " + a.runtimeAnimatorController.name;
                    continue;
                }
                var b = c as MonoBehaviour;
                if (b != null)
                {
                    string ns = b.GetType().Namespace ?? "";
                    if (ns.StartsWith("WTTG2MP", System.StringComparison.Ordinal) || ns.StartsWith("UnityEngine", System.StringComparison.Ordinal)) continue;
                }
                return c.GetType().Name + " on " + c.name;
            }
            if (renderers < 3) return renderers + " renderers"; // body, head, visor; the model: body, hands, head, eyes
            return null;
        }

        /// <summary>
        /// Renders the ghost's layer with and without the ghost from a probe camera behind it and returns the pixel
        /// difference; also saves a full-scene PNG for a human look.
        /// </summary>
        static int ProbeGhost(IAvatarView ghost, string pngPath)
        {
            var go = new GameObject("WTTG2MP_Probe");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            Vector3 head = ghost.HeadPosition;
            Vector3 fwd = ghost.Root.transform.forward;
            go.transform.position = head - fwd * 1.6f + Vector3.up * 0.3f;
            go.transform.LookAt(head - Vector3.up * 0.5f);
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.05f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.renderingPath = RenderingPath.Forward;
            cam.useOcclusionCulling = false;
            cam.allowHDR = false;
            cam.cullingMask = 1 << ghost.Root.layer;
            var rt = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            cam.targetTexture = rt;
            try
            {
                int with = CountLit(cam, rt, pngPath.Replace(".png", "-layer.png"));
                ghost.SetVisible(false);
                int without = CountLit(cam, rt, null);
                ghost.SetVisible(true);
                lastProbe = with + " with the ghost, " + without + " without";

                cam.cullingMask = ~0;
                cam.Render();
                Texture2D tex = Grab(rt);
                File.WriteAllBytes(pngPath, ImageConversion.EncodeToPNG(tex));
                UnityEngine.Object.Destroy(tex);
                return with - without;
            }
            finally
            {
                cam.targetTexture = null;
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(go);
            }
        }

        static string lastProbe = "";

        static int CountLit(Camera cam, RenderTexture rt, string pngPath)
        {
            cam.Render();
            Texture2D tex = Grab(rt);
            if (pngPath != null) File.WriteAllBytes(pngPath, ImageConversion.EncodeToPNG(tex));
            Color32[] px = tex.GetPixels32();
            int n = 0;
            for (int i = 0; i < px.Length; i++)
                if (px[i].r > 25 || px[i].g > 25 || px[i].b > 25) n++;
            UnityEngine.Object.Destroy(tex);
            return n;
        }

        static Texture2D Grab(RenderTexture rt)
        {
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        /// <summary>Calls the game's own save writer and deleter; the guard must swallow both.</summary>
        void ExerciseSaveGuard()
        {
            int w0 = SaveGuard.BlockedWrites, c0 = SaveGuard.BlockedClears;
            DataManager.WriteData();
            DataManager.ClearGameData();
            report.Add("save_guard_blocks_WriteData_and_ClearGameData",
                SaveGuard.BlockedWrites == w0 + 1 && SaveGuard.BlockedClears == c0 + 1,
                "direct calls while guarded: writes blocked " + (SaveGuard.BlockedWrites - w0) + ", clears blocked " + (SaveGuard.BlockedClears - c0));
        }

        // ---------------------------------------------------------------- pair (two processes)

        IEnumerator PairHost()
        {
            CommonFacts();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting", ok, s.StatusText + (s.SessionError != null ? " / " + s.SessionError : ""));
            if (!ok) yield break;
            GameBridge.SaveFileState before = GameBridge.ProbeSaveFile();

            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;

            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke pair host"), null);

            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;

            w = Wait(() => s.Host != null && s.Host.GuestReady, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_ready", ok, "guest sent Ready after its auto New Game");
            if (!ok) yield break;

            IEnumerator g = GhostChecks("pair-host");
            while (g.MoveNext()) yield return null;

            report.Add("save_file_untouched", before.SameAs(GameBridge.ProbeSaveFile()), "host runs with -mp-nosave");
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            report.Fact("avatar_sent", s.AvatarsSent);
            report.Fact("avatar_received", s.AvatarsReceived);

            // let the guest finish its own checks (it needs our AvatarState) before we quit
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 45f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        IEnumerator PairGuest()
        {
            CommonFacts();
            MpSession s = plugin.Session;
            GameBridge.SaveFileState before = GameBridge.ProbeSaveFile();
            report.Fact("save_before", before);
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined", ok, s.StatusText + (s.SessionError != null ? " / " + s.SessionError : ""));
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            report.Fact("continue_before", continueBefore);
            report.Add("save_guard_active_in_session", SaveGuard.Blocked, null);

            w = Wait(() => GameBridge.StartRequested || GameBridge.Phase == GamePhase.Loading, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("followed_host_into_game", ok, "host phase " + (s.Guest != null ? s.Guest.HostPhase.ToString() : "?"));
            if (!ok) yield break;

            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            report.Add("isolated_world", SaveGuard.IsolatedWorld, "empty in-memory save, writes blocked");
            report.Add("fresh_world_not_continued", !DataManager.ContinuedGame, "DataManager.ContinuedGame " + DataManager.ContinuedGame);
            report.Add("pause_blocked_for_guest", PausePatches.BlockPause(), null);
            report.Fact("leet_mode", DataManager.LeetMode);

            IEnumerator g = GhostChecks("pair-guest");
            while (g.MoveNext()) yield return null;

            // Stay a little longer so the host also sees enough of our samples.
            IEnumerator d = Delay(5f);
            while (d.MoveNext()) yield return null;
            ExerciseSaveGuard();
            report.Fact("blocked_writes", SaveGuard.BlockedWrites);
            report.Fact("blocked_clears", SaveGuard.BlockedClears);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            report.Fact("avatar_sent", s.AvatarsSent);
            report.Fact("avatar_received", s.AvatarsReceived);
            s.Stop("smoke done");

            IEnumerator back = LeaveToTitleAndCheckSave(before, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        /// <summary>
        /// Leaves the isolated world for the title (session already stopped) and checks that the guard held until
        /// then, that it is off on the title, that Continue is as before and that the save file is byte-identical.
        /// </summary>
        IEnumerator LeaveToTitleAndCheckSave(GameBridge.SaveFileState before, bool continueBefore)
        {
            report.Add("still_guarded_after_leaving_the_session", SaveGuard.Blocked, "R5: the isolated world stays guarded until the title loads");
            GameBridge.ReturnToTitle("smoke: back to the title after the session");
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("back_on_title", ok, "phase " + GameBridge.Phase);
            if (!ok) yield break;
            yield return null;
            report.Add("save_guard_off_on_title", !SaveGuard.Blocked, null);
            report.Add("continue_as_before", DataManager.ContinuedGame == continueBefore, "ContinuedGame " + continueBefore + " -> " + DataManager.ContinuedGame);
            GameBridge.SaveFileState after = GameBridge.ProbeSaveFile();
            report.Fact("save_after", after);
            report.Add("save_file_untouched", before.SameAs(after), before + " -> " + after);
        }

        // ---------------------------------------------------------------- save (with a real save file)

        /// <summary>Writes a save with the game's own writer if none exists (tools/smoke.ps1 removes it again).</summary>
        IEnumerator MakeSave()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Fact("save_path", GameBridge.SaveFilePath);
            GameBridge.SaveFileState before = GameBridge.ProbeSaveFile();
            report.Fact("save_before", before);
            report.Add("save_not_guarded", !SaveGuard.Blocked, "no -mp-nosave, no session");
            if (!before.Exists)
            {
                // WriteData skips while PLAYER_STATE is BUSY, which it is on the title: lift it for this one call
                // through the backing field (the property setter would fire the game's state-change events).
                var field = AccessTools.Field(typeof(StateManager), "_playerState");
                object old = field.GetValue(null);
                field.SetValue(null, PLAYER_STATE.ROAMING);
                try
                {
                    DataManager.WriteData(); // the current in-memory save (empty on a PC without one)
                }
                finally
                {
                    field.SetValue(null, old);
                }
            }
            GameBridge.SaveFileState after = GameBridge.ProbeSaveFile();
            report.Fact("save_after", after);
            report.Add("save_file_exists", after.Exists, after.ToString());
        }

        /// <summary>
        /// A guest session is active (it keeps retrying a port nobody listens on) and Continue is pressed by hand on
        /// the title: the TitleManager.loadGame prefix must isolate the world, the save must stay byte-identical and
        /// Continue must be available again after the return to the title.
        /// </summary>
        IEnumerator ContinueAsGuest()
        {
            CommonFacts();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;

            GameBridge.SaveFileState before = GameBridge.ProbeSaveFile();
            report.Fact("save_before", before);
            bool continueBefore = DataManager.ContinuedGame;
            report.Add("continue_available_with_a_save", continueBefore == before.Exists, "ContinuedGame " + continueBefore + ", save " + (before.Exists ? "present" : "absent"));
            report.Add("no_mp_nosave", !SaveGuard.NoSave, "this run must exercise the guest guard, not -mp-nosave");

            s.StartJoin("127.0.0.1:" + UnusedPort, "", plugin.Lobby.EffectiveName, ModeId.GhostTest, 600);
            report.Add("guest_session_active", s.IsGuestActive && SaveGuard.Blocked, s.StatusText);

            if (TitleMainMenuHook.Ins == null || AccessTools.Method(typeof(TitleMainMenuHook), "continueAction") == null)
            {
                report.Add("continue_button_handler_found", false, "TitleMainMenuHook.Ins or continueAction missing");
                yield break;
            }
            Traverse.Create(TitleMainMenuHook.Ins).Method("continueAction").GetValue(); // what the Continue button does
            float t0 = Time.realtimeSinceStartup;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("reached_TheGameIsLive", ok, "after " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s");
            if (!ok) yield break;
            report.Add("isolated_world", SaveGuard.IsolatedWorld, "set by the TitleManager.loadGame prefix");
            report.Add("fresh_world_not_continued", !DataManager.ContinuedGame, "DataManager.ContinuedGame " + DataManager.ContinuedGame);

            IEnumerator d = Delay(3f);
            while (d.MoveNext()) yield return null;
            ExerciseSaveGuard();
            report.Fact("blocked_writes", SaveGuard.BlockedWrites);
            report.Fact("blocked_clears", SaveGuard.BlockedClears);
            s.Stop("smoke: leave the session");

            IEnumerator back = LeaveToTitleAndCheckSave(before, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        const int UnusedPort = 26959;

        IEnumerator GhostChecks(string tag)
        {
            GhostManager gm = plugin.Ghosts;
            bool ok = false;
            IEnumerator w = Wait(() => gm.SamplesReceived >= 10 && gm.Ghost != null && gm.Ghost.Visible, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("ghost_receiving_AvatarState", ok, gm.SamplesReceived + " samples received, " + gm.SamplesApplied + " applied");
            if (!ok || gm.Ghost == null) yield break;
            report.Add("ghost_has_no_collider_camera_listener", GhostIsInert(gm.Ghost), gm.Ghost.Kind + (gm.FallbackReason != null ? " (no model: " + gm.FallbackReason + ")" : ""));
            report.Fact("avatar_kind", gm.Ghost.Kind);
            report.Fact("ghost_head_pos", gm.Ghost.HeadPosition.ToString("F3"));
            Camera cam;
            if (CameraManager.Get(CAMERA_ID.MAIN, out cam)) report.Fact("own_head_pos", cam.transform.position.ToString("F3"));
            int px = ProbeGhost(gm.Ghost, Path.Combine(Plugin.DataDir, "smoke-" + tag + "-ghost.png"));
            report.Add("ghost_renders", px > 100, px + " ghost pixels in a 256x256 probe (" + lastProbe + ")");
        }
    }
}
