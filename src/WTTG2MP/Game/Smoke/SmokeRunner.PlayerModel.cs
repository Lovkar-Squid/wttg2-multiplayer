using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Avatar;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "pmsurvey" (one instance, player model chunk): lists every animator and skinned mesh the loaded world holds (path,
    /// avatar, clips with their events, bones, materials) into BepInEx/wttg2mp/pmsurvey/pmsurvey.txt and renders an inert copy
    /// (<see cref="InertClone"/>) of every animated model in a studio far below the world, front and side, so the human models
    /// can be compared by eye. Read-only for the game: the copies never run a game behaviour and are destroyed after the render.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly Vector3 Studio = new Vector3(0f, -300f, 0f);

        IEnumerator PlayerModelSurvey()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke pmsurvey"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("live", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(6f);
            while (d.MoveNext()) yield return null;

            string dir = Path.Combine(Plugin.DataDir, "pmsurvey");
            Directory.CreateDirectory(dir);
            foreach (string f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            var text = new StringBuilder();

            Animator[] animators = Resources.FindObjectsOfTypeAll<Animator>();
            var models = new List<Animator>();
            text.Append("ANIMATORS ").Append(animators.Length).Append('\n');
            foreach (Animator a in animators)
            {
                string scene = a.gameObject.scene.IsValid() ? a.gameObject.scene.name : "(asset)";
                SkinnedMeshRenderer[] smr = a.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                text.Append("\n== ").Append(scene).Append(" : ").Append(CameraCheck.ShortPath(a.transform))
                    .Append(" active=").Append(a.gameObject.activeInHierarchy)
                    .Append(" controller=").Append(a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "-")
                    .Append(" avatar=").Append(a.avatar != null ? a.avatar.name + (a.avatar.isHuman ? " HUMAN" : " generic") + (a.avatar.isValid ? "" : " invalid") : "-")
                    .Append(" smr=").Append(smr.Length).Append('\n');
                if (a.runtimeAnimatorController != null)
                    foreach (AnimationClip c in a.runtimeAnimatorController.animationClips)
                    {
                        var ev = new List<string>();
                        foreach (AnimationEvent e in c.events) if (!ev.Contains(e.functionName)) ev.Add(e.functionName);
                        text.Append("   clip ").Append(c.name).Append(' ').Append(c.length.ToString("0.00")).Append("s")
                            .Append(c.isLooping ? " loop" : "").Append(c.humanMotion ? " human" : "")
                            .Append(ev.Count > 0 ? " events: " + string.Join(",", ev.ToArray()) : "").Append('\n');
                    }
                if (a.isInitialized)
                    foreach (AnimatorControllerParameter p in a.parameters) text.Append("   param ").Append(p.name).Append(':').Append(p.type).Append('\n');
                if (a.avatar != null && a.avatar.isHuman && a.gameObject.activeInHierarchy)
                {
                    Transform head = a.GetBoneTransform(HumanBodyBones.Head);
                    text.Append("   head bone ").Append(head != null ? CameraCheck.ShortPath(head) : "-").Append('\n');
                }
                foreach (SkinnedMeshRenderer r in smr)
                {
                    text.Append("   smr ").Append(CameraCheck.ShortPath(r.transform)).Append(" mesh=").Append(r.sharedMesh != null ? r.sharedMesh.name + " v" + r.sharedMesh.vertexCount + (r.sharedMesh.isReadable ? " readable" : "") : "-")
                        .Append(" enabled=").Append(r.enabled).Append(" bones=").Append(r.bones.Length)
                        .Append(" root=").Append(r.rootBone != null ? r.rootBone.name : "-")
                        .Append(" size=").Append(V(r.bounds.size)).Append('\n');
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        text.Append("      mat ").Append(m.name).Append(" shader=").Append(m.shader != null ? m.shader.name : "-");
                        if (m.HasProperty("_MainTex") && m.mainTexture != null) text.Append(" tex=").Append(m.mainTexture.name).Append(' ').Append(m.mainTexture.width).Append('x').Append(m.mainTexture.height);
                        if (m.HasProperty("_Color")) text.Append(" color=").Append(m.color.ToString("F2"));
                        text.Append('\n');
                    }
                    var named = new List<string>();
                    foreach (Transform b in r.bones)
                    {
                        if (b == null) continue;
                        string n = b.name.ToLowerInvariant();
                        if (n.Contains("head") || n.Contains("neck") || n.Contains("hair") || n.Contains("spine") || n.Contains("hips") || n.Contains("pelvis"))
                            named.Add(b.name);
                    }
                    text.Append("      bones: ").Append(string.Join(", ", named.ToArray())).Append('\n');
                }
                if (smr.Length > 0 && a.gameObject.scene.IsValid())
                {
                    models.Add(a);
                    Tree(text, a.transform, 0);
                }
            }

            // other meshes that look like people or hair
            text.Append("\nMESH RENDERERS named like people/hair\n");
            foreach (MeshRenderer r in Resources.FindObjectsOfTypeAll<MeshRenderer>())
            {
                string n = r.name.ToLowerInvariant();
                if (n.Contains("hair") || n.Contains("head") || n.Contains("body") || n.Contains("man") || n.Contains("adam") || n.Contains("npc") || n.Contains("person"))
                    text.Append("   ").Append(r.gameObject.scene.IsValid() ? r.gameObject.scene.name : "(asset)").Append(" : ").Append(CameraCheck.ShortPath(r.transform)).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "pmsurvey.txt"), text.ToString());
            foreach (Animator a in models)
            {
                if (a == null) continue;
                foreach (SkinnedMeshRenderer r in a.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (r.sharedMesh == null) continue;
                    Matrix4x4[] bp = r.sharedMesh.bindposes;
                    Transform[] bones = r.bones;
                    Vector3 arm = Vector3.zero, fore = Vector3.zero, up = Vector3.zero, low = Vector3.zero, hips = Vector3.zero, head = Vector3.zero;
                    for (int i = 0; i < bones.Length && i < bp.Length; i++)
                    {
                        if (bones[i] == null) continue;
                        Vector3 pos = bp[i].inverse.MultiplyPoint3x4(Vector3.zero);
                        switch (bones[i].name)
                        {
                            case "LeftArm": arm = pos; break;
                            case "LeftForeArm": fore = pos; break;
                            case "LeftUpLeg": up = pos; break;
                            case "LeftLeg": low = pos; break;
                            case "Hips": hips = pos; break;
                            case "Head": head = pos; break;
                        }
                    }
                    report.Fact("rest." + a.name + "." + r.name, "arm->forearm " + V((fore - arm).normalized) + " thigh " + V((low - up).normalized) + " hips " + V(hips) + " head " + V(head)
                        + " smr local " + V(r.transform.localPosition) + " " + r.transform.localRotation.eulerAngles.ToString("F0") + " scale " + V(r.transform.lossyScale));
                }
                if (a.name == "AdamLOL")
                    foreach (SkinnedMeshRenderer r in a.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        foreach (Material m in r.sharedMaterials)
                        {
                            if (m == null || m.mainTexture == null) continue;
                            string png = Path.Combine(dir, "tex-" + Safe(m.name) + ".png");
                            if (File.Exists(png)) continue;
                            var trt = RenderTexture.GetTemporary(512, 512, 0, RenderTextureFormat.ARGB32);
                            Graphics.Blit(m.mainTexture, trt);
                            var tt = new Texture2D(512, 512, TextureFormat.RGB24, false);
                            RenderTexture prevA = RenderTexture.active;
                            RenderTexture.active = trt;
                            tt.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                            tt.Apply();
                            RenderTexture.active = prevA;
                            RenderTexture.ReleaseTemporary(trt);
                            File.WriteAllBytes(png, ImageConversion.EncodeToPNG(tt));
                            Object.Destroy(tt);
                        }
            }
            report.Fact("animators", animators.Length);
            report.Fact("models_with_skins", models.Count);

            // studio renders
            var camGo = new GameObject("WTTG2MP_pmsurvey_cam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.35f, 0.35f, 0.38f);
            cam.fieldOfView = 40f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 50f;
            var lightGo = new GameObject("WTTG2MP_pmsurvey_light");
            Light key = lightGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.1f;
            key.transform.rotation = Quaternion.Euler(35f, 150f, 0f);
            var fillGo = new GameObject("WTTG2MP_pmsurvey_fill");
            Light fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.range = 12f;
            fill.intensity = 1.4f;
            var rt = new RenderTexture(512, 768, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            var tex = new Texture2D(512, 768, TextureFormat.RGB24, false);
            int rendered = 0;
            try
            {
                for (int i = 0; i < models.Count; i++)
                {
                    Animator src = models[i];
                    if (src == null) continue;
                    GameObject copy = InertClone.Make(src.gameObject, "WTTG2MP_pmsurvey_" + i);
                    if (copy == null) continue;
                    copy.transform.position = Studio;
                    copy.transform.rotation = Quaternion.identity;
                    copy.transform.localScale = src.transform.lossyScale;
                    foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
                    copy.SetActive(true);
                    yield return null; // one frame of the animator's default state
                    yield return null;
                    Bounds b = new Bounds(Studio + Vector3.up, Vector3.one * 0.1f);
                    bool first = true;
                    foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
                    {
                        if (first) { b = r.bounds; first = false; }
                        else b.Encapsulate(r.bounds);
                    }
                    Animator ca = copy.GetComponent<Animator>();
                    string headInfo = "-";
                    if (ca != null && ca.avatar != null && ca.avatar.isHuman)
                    {
                        Transform head = ca.GetBoneTransform(HumanBodyBones.Head);
                        if (head != null) headInfo = V(head.position - Studio);
                    }
                    string safe = Safe(CameraCheck.ShortPath(src.transform));
                    float dist = Mathf.Max(2.2f, b.size.y * 1.6f);
                    for (int view = 0; view < 3; view++)
                    {
                        Vector3 dirv = view == 0 ? Vector3.forward : view == 1 ? Vector3.right : Vector3.forward;
                        Transform headT = FindDeep(copy.transform, "Head");
                        Vector3 target = view == 2 ? (headT != null ? headT.position + Vector3.up * 0.08f : new Vector3(b.center.x, b.max.y - 0.15f, b.center.z)) : b.center;
                        float dd = view == 2 ? 0.9f : dist;
                        cam.transform.position = target + dirv * dd;
                        cam.transform.LookAt(target);
                        fill.transform.position = target + dirv * 1.5f + Vector3.up * 1f;
                        cam.targetTexture = rt;
                        cam.Render();
                        cam.targetTexture = null;
                        RenderTexture prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, 512, 768), 0, 0);
                        tex.Apply();
                        RenderTexture.active = prev;
                        string vn = view == 0 ? "front" : view == 1 ? "side" : "face";
                        File.WriteAllBytes(Path.Combine(dir, i.ToString("00") + "-" + safe + "-" + vn + ".png"), ImageConversion.EncodeToPNG(tex));
                    }
                    report.Fact("model." + i.ToString("00"), CameraCheck.ShortPath(src.transform) + " size " + V(b.size) + " head " + headInfo
                        + " components left " + copy.GetComponentsInChildren<Component>(true).Length);
                    Object.DestroyImmediate(copy);
                    rendered++;
                }
            }
            finally
            {
                try { ClipTransferSheet(dir, cam, fill); } catch (System.Exception e) { report.Fact("transfer_error", e.ToString()); }
                rt.Release();
                Object.Destroy(rt);
                Object.Destroy(tex);
                Object.Destroy(camGo);
                Object.Destroy(lightGo);
                Object.Destroy(fillGo);
            }
            report.Add("models_rendered", rendered > 0, rendered + " models rendered into " + dir);
        }

        void ClipTransferSheet(string dir, Camera cam, Light fill)
        {
            Transform adam = null;
            foreach (Animator a in Resources.FindObjectsOfTypeAll<Animator>())
                if (a.gameObject.scene.IsValid() && a.name == "AdamLOL") adam = a.transform.Find("Adam");
            if (adam == null) { report.Fact("transfer", "no Adam"); return; }
            string[] want = { "AdamLOL:clap", "Breather:idle", "Breather:walk", "Breather:rush", "Breather:idleLook", "Hitman:idle", "Hitman:walkSlow1",
                "Hitman:LookIdle1", "SwatMan2(Clone):standIdle", "SwatMan2(Clone):walk", "SwatMan2(Clone):rush", "SwatMan2(Clone):crouchIdle",
                "CultMaleGame:idle01", "CultMaleGame:idle2", "CultFemaleGame:idle", "DollMaker:speechIdle" };
            var clips = new List<AnimationClip>();
            var names = new List<string>();
            foreach (string wkey in want)
                foreach (Animator a in Resources.FindObjectsOfTypeAll<Animator>())
                {
                    if (!a.gameObject.scene.IsValid() || a.runtimeAnimatorController == null || names.Contains(wkey)) continue;
                    foreach (AnimationClip c in a.runtimeAnimatorController.animationClips)
                        if (a.name + ":" + c.name == wkey && !names.Contains(wkey)) { clips.Add(c); names.Add(wkey); }
                }
            GameObject copy = InertClone.Make(adam.gameObject, "WTTG2MP_pmsurvey_adam");
            Animator an = copy.AddComponent<Animator>();
            an.fireEvents = false;
            an.applyRootMotion = false;
            an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            copy.transform.position = Studio;
            copy.transform.rotation = Quaternion.identity;
            foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
            copy.SetActive(true);
            const int cw = 192, ch = 288, cols = 8;
            int cells = clips.Count * 2;
            int rows = (cells + cols - 1) / cols;
            var sheet = new Texture2D(cw * cols, ch * rows, TextureFormat.RGB24, false);
            var small = new RenderTexture(cw, ch, 24, RenderTextureFormat.ARGB32);
            small.Create();
            var cell = new Texture2D(cw, ch, TextureFormat.RGB24, false);
            try
            {
                for (int k = 0; k < cells; k++)
                {
                    AnimationClip clip = clips[k / 2];
                    PlayableGraph g = PlayableGraph.Create("pmsurvey");
                    try
                    {
                        g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var output = AnimationPlayableOutput.Create(g, "out", an);
                        var cp = AnimationClipPlayable.Create(g, clip);
                        output.SetSourcePlayable(cp);
                        cp.SetTime(clip.length * (k % 2 == 0 ? 0.2f : 0.6f));
                        g.Evaluate(0f);
                        Vector3 target = Studio + Vector3.up * 0.95f;
                        Vector3 from = k % 2 == 0 ? new Vector3(0.5f, 0.1f, 1f) : new Vector3(1f, 0.1f, 0f);
                        cam.transform.position = target + from.normalized * 3.6f;
                        cam.transform.LookAt(target);
                        fill.transform.position = target + from.normalized * 1.5f + Vector3.up;
                        cam.targetTexture = small;
                        cam.Render();
                        cam.targetTexture = null;
                        RenderTexture prev = RenderTexture.active;
                        RenderTexture.active = small;
                        cell.ReadPixels(new Rect(0, 0, cw, ch), 0, 0);
                        cell.Apply();
                        RenderTexture.active = prev;
                        sheet.SetPixels((k % cols) * cw, (rows - 1 - k / cols) * ch, cw, ch, cell.GetPixels());
                        if (k == 10 || k == 18)
                        {
                            var big = new RenderTexture(512, 768, 24, RenderTextureFormat.ARGB32);
                            big.Create();
                            var bt2 = new Texture2D(512, 768, TextureFormat.RGB24, false);
                            cam.transform.position = target + new Vector3(0.3f, 0.05f, 1f).normalized * 2.4f;
                            cam.transform.LookAt(target);
                            cam.targetTexture = big;
                            cam.Render();
                            cam.targetTexture = null;
                            RenderTexture.active = big;
                            bt2.ReadPixels(new Rect(0, 0, 512, 768), 0, 0);
                            bt2.Apply();
                            RenderTexture.active = prev;
                            File.WriteAllBytes(Path.Combine(dir, "transfer-big-" + k + ".png"), ImageConversion.EncodeToPNG(bt2));
                            Object.Destroy(bt2);
                            big.Release();
                            Object.Destroy(big);
                        }
                        if (k == 0)
                            foreach (SkinnedMeshRenderer smr in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                            {
                                var bl = new List<string>();
                                foreach (Transform bt in smr.bones) if (bt != null && (bt.name.Contains("Arm") || bt.name.Contains("Hand") && !bt.name.Contains("Hand1") || bt.name.Contains("Shoulder"))) bl.Add(RelPath(copy.transform, bt));
                                report.Fact("transfer.bones." + smr.name, string.Join(" | ", bl.ToArray()));
                            }
                        Transform lh = FindDeep(copy.transform, "LeftHand");
                        Transform la = FindDeep(copy.transform, "LeftArm");
                        report.Fact("transfer.arm." + k.ToString("00"), (lh != null ? V(lh.position - Studio) + " " + RelPath(copy.transform, lh) : "-") + " arm rot " + (la != null ? la.localRotation.eulerAngles.ToString("F0") : "-"));
                        Transform hips = FindDeep(copy.transform, "Hips");
                        Transform head = FindDeep(copy.transform, "Head");
                        report.Fact("transfer." + k.ToString("00"), names[k / 2] + " hips " + (hips != null ? V(hips.position - Studio) : "-") + " head " + (head != null ? V(head.position - Studio) : "-"));
                    }
                    finally
                    {
                        g.Destroy();
                    }
                }
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(dir, "transfer-sheet.png"), ImageConversion.EncodeToPNG(sheet));
            }
            finally
            {
                Object.Destroy(sheet);
                Object.Destroy(cell);
                small.Release();
                Object.Destroy(small);
                Object.Destroy(copy);
            }
        }

        static string RelPath(Transform root, Transform t)
        {
            string p = t.name;
            for (Transform x = t.parent; x != null && x != root; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        static void Tree(StringBuilder text, Transform t, int depth)
        {
            if (depth > 14) return;
            text.Append("   t ").Append(new string(' ', depth * 2)).Append(t.name).Append(' ').Append(V(t.localPosition)).Append('\n');
            for (int i = 0; i < t.childCount; i++) Tree(text, t.GetChild(i), depth + 1);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        static string Safe(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s) b.Append(char.IsLetterOrDigit(c) ? c : '_');
            string r = b.ToString();
            return r.Length > 40 ? r.Substring(r.Length - 40) : r;
        }
    }
}
