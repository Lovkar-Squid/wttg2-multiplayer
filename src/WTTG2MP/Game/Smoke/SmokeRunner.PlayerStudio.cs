using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Avatar;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "pmodel" (one instance, player model chunk): builds the hacker's and the guard's models in a lit studio far below
    /// the world, drives them with made-up network poses (idle, walk, run, backwards, duck, lean, head turn, desk, typing,
    /// brace) and saves a contact sheet (smoke-pmodel-poses.png), checks that the copies hold nothing of the game but meshes,
    /// and runs the face blur on a camera picture of the face (smoke-pmodel-blur-*.png): the face's rect must turn into
    /// flat blocks and the rest of the picture must stay as it was. Between the camera and the face, only an opaque wall
    /// may hide it: glass, an invisible blocker and a bare collider must not (the blur fails closed).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly Vector3 Stage = new Vector3(0f, -300f, 0f);

        sealed class StudioPose
        {
            public string Name;
            public byte State = 1, Ctrl = AvatarMotion.CtrlIdle;
            public Vector3 Velocity;
            public float Yaw, Pitch;
            public float EyeDrop;
            public Vector3 HeadOffset;
        }

        IEnumerator PlayerModelStudio()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke pmodel"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("live", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(6f);
            while (d.MoveNext()) yield return null;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            PlayerModel guard = PlayerModel.TryCreate("Guard", plugin.Cfg.Look(LookId.Guard));
            double guardMs = watch.Elapsed.TotalMilliseconds;
            watch = System.Diagnostics.Stopwatch.StartNew();
            PlayerModel hacker = PlayerModel.TryCreate("Hacker", plugin.Cfg.Look(LookId.Hacker));
            double hackerMs = watch.Elapsed.TotalMilliseconds;
            report.Add("models_built", guard != null && hacker != null, guard == null || hacker == null ? PlayerModel.LastProblem
                : "guard " + guardMs.ToString("0") + " ms, hacker " + hackerMs.ToString("0") + " ms (recolour " + Recolorer.LastMs.ToString("0") + " ms), rigs " + guard.Rigs);
            if (guard == null || hacker == null) yield break;
            report.Add("models_are_inert", GhostIsInert(guard) && GhostIsInert(hacker), InertProblem(guard) ?? InertProblem(hacker) ?? "only meshes, our torch and tag, animators that play nothing of the game; layer Ignore Raycast");
            string enums = HookTargets.AvatarEnumProblem();
            report.Add("game_enums_match_the_pose_mapping", enums == null, enums ?? "PLAYER_STATE and GAME_CONTROLLER_STATE as Core AvatarMotion expects");
            report.Fact("model_scale", guard.Scale.ToString("0.000"));
            report.Fact("clip_speeds", "walk " + ModelKit.Walker.Speeds[1].ToString("0.00") + " m/s" + (ModelKit.Runner != null ? ", run " + ModelKit.Runner.Speeds[0].ToString("0.00") + " m/s" : ""));
            FaceBlurRenderer.Register(guard);
            FaceBlurRenderer.Register(hacker);

            var poses = new List<StudioPose>
            {
                new StudioPose { Name = "idle" },
                new StudioPose { Name = "walk", Ctrl = AvatarMotion.CtrlWalking, Velocity = new Vector3(0f, 0f, 1.4f) },
                new StudioPose { Name = "walk2", Ctrl = AvatarMotion.CtrlWalking, Velocity = new Vector3(0f, 0f, 1.4f) },
                new StudioPose { Name = "run", Ctrl = AvatarMotion.CtrlRunning, Velocity = new Vector3(0f, 0f, 4.5f) },
                new StudioPose { Name = "backwards", Ctrl = AvatarMotion.CtrlWalking, Velocity = new Vector3(0f, 0f, -1.2f), Yaw = 0f },
                new StudioPose { Name = "duck", Ctrl = AvatarMotion.CtrlDucking, EyeDrop = 0.6f },
                new StudioPose { Name = "lean", HeadOffset = new Vector3(0.3f, 0f, 0f) },
                new StudioPose { Name = "look", Yaw = 60f, Pitch = 30f },
                new StudioPose { Name = "desk", State = AvatarMotion.StateDesk },
                new StudioPose { Name = "typing", State = AvatarMotion.StateComputer, Pitch = 15f },
                new StudioPose { Name = "brace", State = AvatarMotion.StateBrace },
                new StudioPose { Name = "peep", State = AvatarMotion.StatePeeping, HeadOffset = new Vector3(0f, 0f, 0.3f) },
            };

            var camGo = new GameObject("WTTG2MP_pmodel_cam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.33f, 0.34f, 0.36f);
            cam.fieldOfView = 38f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;
            var keyGo = new GameObject("WTTG2MP_pmodel_key");
            Light key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.1f;
            key.transform.rotation = Quaternion.Euler(35f, 160f, 0f);
            var fillGo = new GameObject("WTTG2MP_pmodel_fill");
            Light fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.range = 14f;
            fill.intensity = 1.5f;
            const int cw = 200, ch = 300, cols = 6;
            int cells = poses.Count * 2;
            int rows = (cells + cols - 1) / cols;
            var sheet = new Texture2D(cw * cols, ch * rows, TextureFormat.RGB24, false);
            var cellRt = new RenderTexture(cw, ch, 24, RenderTextureFormat.ARGB32);
            cellRt.Create();
            var cell = new Texture2D(cw, ch, TextureFormat.RGB24, false);
            int litCells = 0;
            var notes = new List<string>();
            try
            {
                for (int k = 0; k < poses.Count; k++)
                {
                    StudioPose sp = poses[k];
                    PlayerModel m = k % 2 == 0 ? guard : hacker;
                    PlayerModel other = k % 2 == 0 ? hacker : guard;
                    other.SetVisible(false);
                    m.SetVisible(true);
                    float t0 = Time.realtimeSinceStartup;
                    Vector3 basePos = Stage + new Vector3(0f, 0.915f, 0f);
                    float hold = sp.Name == "walk2" ? 1.75f : 1.4f;
                    while (Time.realtimeSinceStartup - t0 < hold)
                    {
                        float t = Time.realtimeSinceStartup - t0;
                        Vector3 bodyPos = basePos + sp.Velocity * t;
                        m.Apply(Sample(sp, bodyPos, t));
                        yield return null;
                    }
                    MotionPose mp = m.LastPose;
                    if (k < 2)
                        foreach (SkinnedMeshRenderer smr in m.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        {
                            int nan = 0;
                            foreach (Transform bt in smr.bones) if (bt != null && (float.IsNaN(bt.position.x) || float.IsNaN(bt.rotation.x) || bt.lossyScale.sqrMagnitude < 1e-6f)) nan++;
                            report.Fact("diag." + k + "." + smr.name, "enabled " + smr.enabled + " active " + smr.gameObject.activeInHierarchy + " visible " + smr.isVisible + " bounds " + smr.bounds.center.ToString("F2") + " " + smr.bounds.size.ToString("F2")
                                + " bad bones " + nan + "/" + smr.bones.Length + " root " + (smr.rootBone != null ? smr.rootBone.position.ToString("F2") : "-") + " mats " + smr.sharedMaterials.Length + " " + (smr.sharedMaterial != null ? smr.sharedMaterial.shader.name : "null")
                                + " mesh " + (smr.sharedMesh != null ? smr.sharedMesh.name : "null") + " layer " + smr.gameObject.layer + " scale " + smr.transform.lossyScale.ToString("F3"));
                        }
                    notes.Add(sp.Name + ": " + mp.Pose + " idle " + mp.Idle.ToString("0.00") + " walk " + mp.Walk.ToString("0.00") + " run " + mp.Run.ToString("0.00")
                        + " crouch " + mp.Crouch.ToString("0.00") + " lean " + mp.LeanSide.ToString("0") + "/" + mp.LeanForward.ToString("0") + " head " + mp.HeadYaw.ToString("0") + "/" + mp.HeadPitch.ToString("0")
                        + " arms " + mp.Arms + " yaw " + mp.BodyYaw.ToString("0"));
                    Vector3 c = m.HeadPosition;
                    Vector3 target = new Vector3(c.x, (c.y + m.transform.position.y) * 0.5f, c.z);
                    for (int view = 0; view < 2; view++)
                    {
                        Vector3 from = view == 0 ? new Vector3(0.35f, 0.08f, 1f) : new Vector3(1f, 0.08f, 0f);
                        cam.transform.position = target + from.normalized * 3.4f;
                        cam.transform.LookAt(target);
                        fill.transform.position = target + from.normalized * 1.6f + Vector3.up;
                        cam.targetTexture = cellRt;
                        cam.Render();
                        cam.targetTexture = null;
                        RenderTexture prev = RenderTexture.active;
                        RenderTexture.active = cellRt;
                        cell.ReadPixels(new Rect(0, 0, cw, ch), 0, 0);
                        cell.Apply();
                        RenderTexture.active = prev;
                        int idx = k * 2 + view;
                        Color32[] px = cell.GetPixels32();
                        int lit = 0;
                        foreach (Color32 p in px) if (Mathf.Abs(p.r - 84) + Mathf.Abs(p.g - 87) + Mathf.Abs(p.b - 92) > 30) lit++;
                        if (lit > 1500) litCells++;
                        sheet.SetPixels32((idx % cols) * cw, (rows - 1 - idx / cols) * ch, cw, ch, px);
                    }
                }
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-poses.png"), ImageConversion.EncodeToPNG(sheet));
                for (int i = 0; i < notes.Count; i++) report.Fact("pose." + i.ToString("00"), notes[i]);
                report.Add("every_pose_renders", litCells == cells, litCells + "/" + cells + " cells show the model (smoke-pmodel-poses.png)");
                report.Add("poses_map_as_expected", PosesOk(notes), string.Join("; ", notes.ToArray()));

                // the face blur on a camera picture: the guard standing, a camera 2.2 m in front of his face
                hacker.SetVisible(false);
                guard.SetVisible(true);
                float s0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - s0 < 0.6f)
                {
                    guard.Apply(Sample(poses[0], Stage + new Vector3(0f, 0.915f, 0f), 0f));
                    yield return null;
                }
                foreach (int size in new[] { 256, 1920 })
                {
                    int width = size, height = size * 9 / 16;
                    Vector3 face = guard.HeadPosition + Vector3.up * 0.08f;
                    cam.fieldOfView = size == 256 ? 60f : 24f;
                    cam.transform.position = face + new Vector3(0.4f, 0.05f, 2.2f);
                    cam.transform.LookAt(face);
                    var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                    rt.Create();
                    cam.targetTexture = rt;
                    cam.Render();
                    var rects = new List<PixelRect>();
                    FaceBlurRenderer.Collect(cam, width, height, rects);
                    cam.targetTexture = null;
                    Texture2D before = Grab(rt);
                    FaceBlurRenderer.Pixelate(rt, rects);
                    Texture2D after = Grab(rt);
                    File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-blur-" + size + "-before.png"), ImageConversion.EncodeToPNG(before));
                    File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-blur-" + size + ".png"), ImageConversion.EncodeToPNG(after));
                    Vector3 vp = cam.WorldToViewportPoint(face);
                    string detail;
                    bool good = BlurOk(before, after, rects, new Vector2(vp.x * width, vp.y * height), out detail);
                    report.Add("face_blur_" + size, good, detail);
                    UnityEngine.Object.Destroy(before);
                    UnityEngine.Object.Destroy(after);
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }

                IEnumerator irt = IrStudio(guard, cam, key, fill);
                while (irt.MoveNext()) yield return irt.Current;

                IEnumerator walls = BlockersStudio(guard, cam);
                while (walls.MoveNext()) yield return walls.Current;
            }
            finally
            {
                UnityEngine.Object.Destroy(sheet);
                UnityEngine.Object.Destroy(cell);
                cellRt.Release();
                UnityEngine.Object.Destroy(cellRt);
                UnityEngine.Object.Destroy(camGo);
                UnityEngine.Object.Destroy(keyGo);
                UnityEngine.Object.Destroy(fillGo);
                FaceBlurRenderer.Unregister(guard);
                FaceBlurRenderer.Unregister(hacker);
                UnityEngine.Object.Destroy(guard.gameObject);
                UnityEngine.Object.Destroy(hacker.gameObject);
            }
        }

        /// <summary>
        /// Between the camera and the face: an opaque wall hides the face (no patch: it would show where the player is),
        /// while a glass pane, an invisible blocker and a bare collider must not (review M1: the blur fails closed).
        /// </summary>
        IEnumerator BlockersStudio(PlayerModel guard, Camera cam)
        {
            cam.transform.position = guard.HeadPosition + new Vector3(0.4f, 0.05f, 2.2f);
            cam.transform.LookAt(guard.HeadPosition);
            var results = new List<string>();
            bool good = true;
            foreach (string kind in new[] { "wall", "glass", "invisible", "collider" })
            {
                GameObject b;
                Material glass = null;
                if (kind == "collider")
                {
                    b = new GameObject("WTTG2MP_pmodel_blocker");
                    b.AddComponent<BoxCollider>();
                }
                else
                {
                    b = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Renderer r = b.GetComponent<Renderer>();
                    if (kind == "glass")
                    {
                        glass = new Material(r.sharedMaterial) { renderQueue = 3000 };
                        r.sharedMaterial = glass;
                    }
                    if (kind == "invisible") r.enabled = false;
                }
                b.name = "WTTG2MP_pmodel_" + kind;
                b.transform.position = guard.HeadPosition + new Vector3(0.2f, 0f, 1.1f);
                b.transform.localScale = new Vector3(2f, 2f, 0.1f);
                Physics.SyncTransforms();
                var rects = new List<PixelRect>();
                FaceBlurRenderer.Collect(cam, 256, 144, rects);
                UnityEngine.Object.DestroyImmediate(b);
                if (glass != null) UnityEngine.Object.Destroy(glass);
                bool expect = kind != "wall";
                if ((rects.Count > 0) != expect) good = false;
                results.Add(kind + " " + rects.Count + (expect ? " (want 1)" : " (want 0)"));
                yield return null;
            }
            report.Add("blur_hidden_only_by_opaque_walls", good, "patches behind: " + string.Join(", ", results.ToArray()) + "; " + FaceBlurRenderer.Occluded + " skipped as hidden");
        }

        /// <summary>The model under the night-vision illuminator: the IR chain's stages saved, model shown and hidden.</summary>
        IEnumerator IrStudio(PlayerModel m, Camera cam, Light key, Light fill)
        {
            var nv = new Modes.Operator.NightVision();
            nv.Build();
            if (!nv.Available) { report.Fact("ir_studio", nv.Problem); yield break; }
            key.enabled = false;
            fill.enabled = false;
            Color bg = cam.backgroundColor;
            cam.backgroundColor = Color.black;
            Vector3 face = m.HeadPosition;
            cam.fieldOfView = 70f;
            cam.transform.position = face + new Vector3(0.2f, 0.2f, 2.2f);
            cam.transform.LookAt(face - Vector3.up * 0.4f);
            var src = new RenderTexture(256, 144, 24, RenderTextureFormat.ARGBHalf);
            src.Create();
            var read = new Texture2D(256, 144, TextureFormat.RGBAHalf, false);
            foreach (string variant in new[] { "model", "hidden" })
            {
                m.SetVisible(variant != "hidden");
                yield return null;
                nv.BeginBoost(cam.transform);
                cam.targetTexture = src;
                cam.Render();
                cam.targetTexture = null;
                nv.EndBoost();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = src;
                read.ReadPixels(new Rect(0, 0, 256, 144), 0, 0);
                read.Apply();
                RenderTexture.active = prev;
                int nan = 0, inf = 0, white = 0;
                float max = 0f;
                foreach (Color c in read.GetPixels())
                {
                    if (float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b)) nan++;
                    else if (float.IsInfinity(c.r) || float.IsInfinity(c.g)) inf++;
                    else { max = Mathf.Max(max, c.r, c.g, c.b); if (c.r > 0.98f && c.g > 0.98f) white++; }
                }
                report.Fact("ir_studio." + variant, "NaN " + nan + ", inf " + inf + ", white " + white + ", max " + max.ToString("0.00"));
                var outRt = new RenderTexture(256, 144, 0, RenderTextureFormat.ARGB32);
                outRt.Create();
                nv.Apply(src, outRt);
                Texture2D o = Grab(outRt);
                File.WriteAllBytes(Path.Combine(Plugin.DataDir, "smoke-pmodel-irstudio-" + variant + ".png"), ImageConversion.EncodeToPNG(o));
                UnityEngine.Object.Destroy(o);
                outRt.Release();
                UnityEngine.Object.Destroy(outRt);
            }
            m.SetVisible(true);
            src.Release();
            UnityEngine.Object.Destroy(src);
            UnityEngine.Object.Destroy(read);
            nv.Destroy();
            key.enabled = true;
            fill.enabled = true;
            cam.backgroundColor = bg;
        }

        static PoseSample Sample(StudioPose sp, Vector3 body, float t)
        {
            Vector3 head = body + new Vector3(0f, -0.915f + 1.62f - sp.EyeDrop, 0f) + Quaternion.Euler(0f, sp.Yaw, 0f) * sp.HeadOffset;
            return new PoseSample
            {
                Time = t,
                Body = new Vec3(body.x, body.y, body.z),
                Head = new Vec3(head.x, head.y, head.z),
                Yaw = sp.Yaw,
                Pitch = sp.Pitch,
                PlayerState = sp.State,
                ControllerState = sp.Ctrl,
            };
        }

        static bool PosesOk(List<string> notes)
        {
            // idle, walk, run, duck, desk and typing must have reached their gait/pose
            Func<string, string, bool> has = (name, text) => notes.Exists(n => n.StartsWith(name + ":", StringComparison.Ordinal) && n.Contains(text));
            return has("idle", "idle 1.00") && has("walk", "walk 1.00") && has("run", "run 1.00") && has("desk", "Sit") && has("typing", "arms Typing")
                && has("brace", "arms Brace") && notes.Exists(n => n.StartsWith("duck:") && (n.Contains("crouch 1.00") || n.Contains("crouch 0.9")));
        }

        /// <summary>The face's rect holds a few flat blocks that differ from before; outside it nothing changed.</summary>
        static bool BlurOk(Texture2D before, Texture2D after, List<PixelRect> rects, Vector2 facePx, out string detail)
        {
            if (rects.Count != 1)
            {
                detail = rects.Count + " rects";
                return false;
            }
            PixelRect r = rects[0];
            bool covers = facePx.x >= r.X && facePx.x <= r.X + r.W && facePx.y >= r.Y && facePx.y <= r.Y + r.H;
            Color32[] a = before.GetPixels32(), b = after.GetPixels32();
            int w = before.width, h = before.height, outsideChanged = 0, insideChanged = 0, distinct = 0;
            var seen = new HashSet<int>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    bool inside = x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;
                    bool diff = Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b) > 6;
                    if (inside)
                    {
                        if (diff) insideChanged++;
                        if (seen.Add((b[i].r << 16) | (b[i].g << 8) | b[i].b)) distinct++;
                    }
                    else if (diff) outsideChanged++;
                }
            int cols, rows;
            FaceBlur.Grid(r, out cols, out rows);
            int area = r.W * r.H;
            // a mosaic has about one colour per block (a few more on block edges after the GPU's rounding)
            bool blocky = distinct <= cols * rows * 3 + 8;
            detail = "rect " + r + " of " + w + "x" + h + ", face at " + facePx.x.ToString("0") + "," + facePx.y.ToString("0") + (covers ? " (covered)" : " (NOT covered)")
                + ", " + cols + "x" + rows + " blocks, " + distinct + " colours inside, " + insideChanged + "/" + area + " inside changed, " + outsideChanged + " outside changed";
            return covers && blocky && insideChanged > area / 4 && outsideChanged < w * h / 500;
        }
    }
}
