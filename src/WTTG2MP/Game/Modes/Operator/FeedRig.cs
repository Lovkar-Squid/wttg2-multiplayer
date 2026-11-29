using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// The small camera feeds of the operator console (building cameras, decisions R38): one disabled mod camera that is
    /// moved to a camera's spot for each render, a RenderTexture per visible slot (a page has at most nine; the slots are
    /// sized to fit the memory cap, <see cref="FeedBudget"/>), refreshed by hand at a low rate chosen by the caller. The
    /// camera copies the main camera's culling mask and clear settings; it has no AudioListener and no MainCamera tag.
    /// The game hides whole areas with DistanceLOD and fades the stairwell's lights with LightFadeLOD, both measured from
    /// Camera.main; while a feed renders, the DistanceLOD groups within reach of that feed are switched on and the faded
    /// lights get the brightness they would have if Camera.main stood at the feed, and both are restored right after.
    /// A small probe render (64x36, normal light) measures how dark a camera's view is, for the IR switch.
    /// </summary>
    internal sealed class FeedRig
    {
        public const int Width = 256;
        public const int Height = 144;
        public const int ProbeWidth = 64, ProbeHeight = 36;
        /// <summary>The frozen camera fault's and the reference view's stills: sharp enough for the console's picture (review L-4).</summary>
        public const int StillWidth = 512, StillHeight = 288;

        readonly int width, height;
        readonly List<AnchorSpec> anchors = new List<AnchorSpec>();
        readonly List<int> renders = new List<int>();
        readonly List<List<DistanceLOD>> nearLods = new List<List<DistanceLOD>>();
        readonly List<List<LightFadeLOD>> nearFades = new List<List<LightFadeLOD>>();
        readonly List<Renderer> switchedRenderers = new List<Renderer>();
        readonly List<Light> switchedLights = new List<Light>();
        readonly List<Light> fadedLights = new List<Light>();
        readonly List<float> fadedIntensity = new List<float>();
        readonly List<float> fadedRange = new List<float>();
        readonly List<LightShadows> fadedShadows = new List<LightShadows>();
        RenderTexture[] slots = new RenderTexture[0];
        int[] slotCam = new int[0];
        RenderTexture probe;
        Texture2D probeRead;
        /// <summary>
        /// Blit material that writes alpha 1 (the game's UI/Default shader with a sample add of alpha 1): the deferred
        /// renderer leaves alpha 0 in the picture, and the uGUI console blends its feeds by alpha.
        /// </summary>
        Material opaque;
        GameObject root;
        Camera cam;
        NightVision nv;

        public FeedRig() : this(Width, Height) { }

        public FeedRig(int width, int height)
        {
            this.width = width;
            this.height = height;
        }

        public int Count { get { return anchors.Count; } }
        public bool Built { get { return root != null; } }
        public int ThumbWidth { get; private set; }
        public int ThumbHeight { get; private set; }
        /// <summary>Video memory of the slot textures (FeedBudget's estimate).</summary>
        public long TextureBytes { get { return FeedBudget.Bytes(slots.Length, ThumbWidth, ThumbHeight); } }
        public int TotalRenders { get; private set; }
        /// <summary>CPU milliseconds spent in the feed renders so far (the LOD switch-on, the render, the restore; smoke ui).</summary>
        public double RenderMs { get; private set; }
        public int Probes { get; private set; }
        public int IrRenders { get; private set; }

        /// <summary>
        /// Called with the camera being rendered (its index) after the feed's DistanceLOD/LightFadeLOD switch-on, right before
        /// the render, and again right after it, before that switch-on is restored: the anomaly stage applies its render-scoped
        /// changes there (decisions R52), so they win over the LOD switch-on and are gone before anything else runs.
        /// </summary>
        public System.Action<int, Camera> BeforeRender, AfterRender;

        /// <summary>The texture showing camera <paramref name="i"/> (null when no visible slot holds a picture of it).</summary>
        public RenderTexture Texture(int i)
        {
            for (int s = 0; s < slots.Length; s++) if (slotCam[s] == i) return slots[s];
            return null;
        }

        public int RenderCount(int i) { return i >= 0 && i < renders.Count ? renders[i] : 0; }

        public void Build(IList<AnchorSpec> list, Camera like, NightVision nightVision, long capBytes)
        {
            Destroy();
            nv = nightVision;
            anchors.AddRange(list);
            root = new GameObject("WTTG2MP_OperatorFeeds");
            Object.DontDestroyOnLoad(root); // destroyed explicitly when the world ends
            cam = root.AddComponent<Camera>();
            cam.enabled = false;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = like != null ? like.farClipPlane : 200f;
            cam.cullingMask = like != null ? like.cullingMask : ~0;
            cam.clearFlags = like != null ? like.clearFlags : CameraClearFlags.SolidColor;
            cam.backgroundColor = like != null ? like.backgroundColor : Color.black;
            cam.renderingPath = like != null ? like.renderingPath : RenderingPath.UsePlayerSettings;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false; // baked occlusion hides the hallway and stairwell from cameras in odd spots

            int w, h;
            FeedBudget.Fit(capBytes, AnchorFile.PageSize, width, height, out w, out h);
            ThumbWidth = w;
            ThumbHeight = h;
            slots = new RenderTexture[AnchorFile.PageSize];
            slotCam = new int[AnchorFile.PageSize];
            for (int s = 0; s < slots.Length; s++)
            {
                slots[s] = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32) { name = "WTTG2MP feed slot " + s };
                slots[s].Create();
                slotCam[s] = -1;
            }
            probe = new RenderTexture(ProbeWidth, ProbeHeight, 16, RenderTextureFormat.ARGB32) { name = "WTTG2MP feed probe" };
            probe.Create();
            probeRead = new Texture2D(ProbeWidth, ProbeHeight, TextureFormat.RGB24, false);
            Shader ui = Shader.Find("UI/Default");
            if (ui != null)
            {
                opaque = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };
                opaque.SetColor("_Color", Color.white);
                opaque.SetVector("_TextureSampleAdd", new Vector4(0f, 0f, 0f, 1f));
            }

            DistanceLOD[] lods = Object.FindObjectsOfType<DistanceLOD>();
            LightFadeLOD[] fades = Object.FindObjectsOfType<LightFadeLOD>();
            foreach (AnchorSpec a in anchors)
            {
                Vector3 p = CameraAnchors.Position(a);
                renders.Add(0);
                nearLods.Add(LodsNear(p, lods));
                nearFades.Add(FadesNear(p, fades));
            }
        }

        static readonly AccessTools.FieldRef<DistanceLOD, Renderer[]> LodRenderers = AccessTools.FieldRefAccess<DistanceLOD, Renderer[]>("renderers");
        static readonly AccessTools.FieldRef<DistanceLOD, Light[]> LodLights = AccessTools.FieldRefAccess<DistanceLOD, Light[]>("lights");
        static readonly AccessTools.FieldRef<DistanceLOD, InteractiveLight[]> LodInteractive = AccessTools.FieldRefAccess<DistanceLOD, InteractiveLight[]>("interactiveLights");
        static readonly AccessTools.FieldRef<LightFadeLOD, Light> FadeLight = AccessTools.FieldRefAccess<LightFadeLOD, Light>("lodLight");
        static readonly AccessTools.FieldRef<LightFadeLOD, Vector3> FadeCenter = AccessTools.FieldRefAccess<LightFadeLOD, Vector3>("center");
        static readonly AccessTools.FieldRef<LightFadeLOD, float> FadeBegin = AccessTools.FieldRefAccess<LightFadeLOD, float>("beginFadeDistance");
        static readonly AccessTools.FieldRef<LightFadeLOD, float> FadeEnd = AccessTools.FieldRefAccess<LightFadeLOD, float>("endFadeDistance");
        static readonly AccessTools.FieldRef<LightFadeLOD, float> FadeIntensity = AccessTools.FieldRefAccess<LightFadeLOD, float>("defaultIntensity");
        static readonly AccessTools.FieldRef<LightFadeLOD, float> FadeRange = AccessTools.FieldRefAccess<LightFadeLOD, float>("defaultRange");
        static readonly AccessTools.FieldRef<LightFadeLOD, bool> FadesIntensity = AccessTools.FieldRefAccess<LightFadeLOD, bool>("intensity");
        static readonly AccessTools.FieldRef<LightFadeLOD, bool> FadesRange = AccessTools.FieldRefAccess<LightFadeLOD, bool>("range");
        static readonly AccessTools.FieldRef<LightFadeLOD, LightShadows> FadeShadows = AccessTools.FieldRefAccess<LightFadeLOD, LightShadows>("defaultShadows");

        public int NearLodCount(int i) { return i >= 0 && i < nearLods.Count ? nearLods[i].Count : 0; }
        public int NearFadeCount(int i) { return i >= 0 && i < nearFades.Count ? nearFades[i].Count : 0; }

        /// <summary>The DistanceLOD groups a camera at <paramref name="p"/> must see (<see cref="ViewLods.Shows"/>).</summary>
        static List<DistanceLOD> LodsNear(Vector3 p, DistanceLOD[] all)
        {
            var list = new List<DistanceLOD>();
            foreach (DistanceLOD lod in all)
            {
                if (ViewLods.Shows(lod, p)) list.Add(lod);
            }
            return list;
        }

        /// <summary>The LightFadeLODs that would give their light some brightness if Camera.main stood at <paramref name="p"/>.</summary>
        static List<LightFadeLOD> FadesNear(Vector3 p, LightFadeLOD[] all)
        {
            var list = new List<LightFadeLOD>();
            foreach (LightFadeLOD f in all)
            {
                Light l = FadeLight(f);
                if (l != null && (l.transform.TransformPoint(FadeCenter(f)) - p).magnitude < FadeEnd(f)) list.Add(f);
            }
            return list;
        }

        /// <summary>Switches on what DistanceLOD hid near feed <paramref name="i"/> and lights the faded lights as seen from there.</summary>
        void ShowNear(int i, Vector3 p)
        {
            switchedRenderers.Clear();
            switchedLights.Clear();
            foreach (DistanceLOD lod in nearLods[i])
            {
                if (lod == null) continue;
                foreach (Renderer r in LodRenderers(lod) ?? new Renderer[0])
                    if (r != null && !r.enabled)
                    {
                        r.enabled = true;
                        switchedRenderers.Add(r);
                    }
                foreach (Light l in LodLights(lod) ?? new Light[0])
                    if (l != null && !l.enabled)
                    {
                        l.enabled = true;
                        switchedLights.Add(l);
                    }
                foreach (InteractiveLight il in LodInteractive(lod) ?? new InteractiveLight[0])
                    if (il != null && !il.SetToOff && il.MyLight != null && !il.MyLight.enabled)
                    {
                        il.MyLight.enabled = true;
                        switchedLights.Add(il.MyLight);
                    }
            }
            fadedLights.Clear();
            fadedIntensity.Clear();
            fadedRange.Clear();
            fadedShadows.Clear();
            foreach (LightFadeLOD f in nearFades[i])
            {
                if (f == null) continue;
                Light l = FadeLight(f);
                if (l == null) continue;
                float d = (l.transform.TransformPoint(FadeCenter(f)) - p).magnitude;
                float begin = FadeBegin(f), end = FadeEnd(f);
                float k = d < begin ? 1f : Mathf.Clamp01(1f - (d - begin) / Mathf.Max(0.01f, end - begin));
                fadedLights.Add(l);
                fadedIntensity.Add(l.intensity);
                fadedRange.Add(l.range);
                fadedShadows.Add(l.shadows);
                if (FadesIntensity(f)) l.intensity = Mathf.Lerp(0f, FadeIntensity(f), k);
                if (FadesRange(f)) l.range = Mathf.Lerp(0f, FadeRange(f), k);
                if (k > 0f) l.shadows = FadeShadows(f);
            }
        }

        void Restore()
        {
            foreach (Renderer r in switchedRenderers) if (r != null) r.enabled = false;
            foreach (Light l in switchedLights) if (l != null) l.enabled = false;
            for (int k = 0; k < fadedLights.Count; k++)
            {
                Light l = fadedLights[k];
                if (l == null) continue;
                l.intensity = fadedIntensity[k];
                l.range = fadedRange[k];
                l.shadows = fadedShadows[k];
            }
            switchedRenderers.Clear();
            switchedLights.Clear();
            fadedLights.Clear();
        }

        /// <summary>
        /// Renders camera <paramref name="i"/> into <paramref name="target"/>, in IR when asked. <paramref name="source"/> is the
        /// camera whose spot is rendered (a "wrong room" camera fault shows another camera's picture; -1 = the same).
        /// </summary>
        void RenderInto(int i, RenderTexture target, bool ir, int source = -1)
        {
            int at = source >= 0 && source < anchors.Count ? source : i;
            AnchorSpec a = anchors[at];
            Vector3 p = CameraAnchors.Position(a);
            cam.transform.position = p;
            cam.transform.rotation = CameraAnchors.Rotation(a);
            cam.fieldOfView = a.Fov;
            ir = ir && nv != null && nv.Available;
            bool fixAlpha = !ir && target != probe && opaque != null;
            RenderTexture into = ir || fixAlpha ? RenderTexture.GetTemporary(target.width, target.height, 16, RenderTextureFormat.ARGB32) : target;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ShowNear(at, p);
            if (ir) nv.BeginBoost(cam.transform);
            Avatar.FaceBlurRenderer.BeginCctv();
            bool hooked = false;
            try
            {
                cam.targetTexture = into;
                if (BeforeRender != null && target != probe)
                {
                    hooked = true;
                    BeforeRender(at, cam);
                }
                cam.Render();
                // the faces as this camera saw them (its aspect is the target's while the target is set)
                if (target != probe) Avatar.FaceBlurRenderer.Collect(cam, target.width, target.height, blurRects);
                else blurRects.Clear();
            }
            finally
            {
                if (hooked && AfterRender != null) AfterRender(at, cam);
                if (ir) nv.EndBoost();
                Avatar.FaceBlurRenderer.EndCctv();
                cam.targetTexture = null;
                Restore();
            }
            if (ir)
            {
                if (stages != null) nv.ApplyStages(into, stages);
                nv.Apply(into, target);
                RenderTexture.ReleaseTemporary(into);
                IrRenders++;
            }
            else if (fixAlpha)
            {
                Graphics.Blit(into, target, opaque);
                RenderTexture.ReleaseTemporary(into);
            }
            if (blurRects.Count > 0)
            {
                Avatar.FaceBlurRenderer.Pixelate(target, blurRects); // every feed picture: thumbnails, IR, stills (decisions R86)
                BlurredRenders++;
            }
            RenderMs += watch.Elapsed.TotalMilliseconds;
            renders[i]++;
            TotalRenders++;
        }

        System.Action<string, RenderTexture> stages;
        readonly List<Core.Avatar.PixelRect> blurRects = new List<Core.Avatar.PixelRect>();

        /// <summary>Feed renders that had a face blurred (smoke checks).</summary>
        public int BlurredRenders { get; private set; }

        /// <summary>Smoke diagnostics: one IR render of camera <paramref name="i"/> with every stage of the chain handed to <paramref name="each"/>.</summary>
        public void RenderStages(int i, RenderTexture target, System.Action<string, RenderTexture> each)
        {
            stages = each;
            try
            {
                RenderInto(i, target, true);
            }
            finally
            {
                stages = null;
            }
        }

        /// <summary>Refreshes the thumbnail of camera <paramref name="i"/> in visible slot <paramref name="slot"/>.</summary>
        public void RenderThumb(int i, int slot, bool ir, int source = -1)
        {
            if (i < 0 || i >= anchors.Count || slot < 0 || slot >= slots.Length || cam == null) return;
            RenderInto(i, slots[slot], ir, source);
            slotCam[slot] = i;
        }

        /// <summary>
        /// A render of camera <paramref name="i"/> with the feed's LOD switch-on, where the caller changes the camera and the
        /// scene in <paramref name="before"/> and puts them back in <paramref name="after"/> (smoke: the props survey's ID render).
        /// </summary>
        public void RenderCustom(int i, RenderTexture target, System.Action<Camera> before, System.Action<Camera> after)
        {
            if (i < 0 || i >= anchors.Count || cam == null) return;
            AnchorSpec a = anchors[i];
            Vector3 p = CameraAnchors.Position(a);
            cam.transform.position = p;
            cam.transform.rotation = CameraAnchors.Rotation(a);
            cam.fieldOfView = a.Fov;
            ShowNear(i, p);
            CameraClearFlags flags = cam.clearFlags;
            Color bg = cam.backgroundColor;
            RenderingPath path = cam.renderingPath;
            try
            {
                cam.targetTexture = target;
                if (before != null) before(cam);
                cam.Render();
            }
            finally
            {
                if (after != null) after(cam);
                cam.targetTexture = null;
                cam.clearFlags = flags;
                cam.backgroundColor = bg;
                cam.renderingPath = path;
                Restore();
            }
        }

        /// <summary>The feed camera (smoke checks; null before Build).</summary>
        public Camera Camera { get { return cam; } }

        /// <summary>
        /// A fresh capture (256x144 unless asked otherwise) of camera <paramref name="i"/> as the operator would see it, into a
        /// texture the caller owns (the anomaly smoke's before/after pictures, the frozen fault, the reference frames).
        /// </summary>
        public Texture2D CaptureTexture(int i, bool ir, int source = -1, int width = Width, int height = Height)
        {
            if (i < 0 || i >= anchors.Count || cam == null) return null;
            var rt = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32);
            rt.Create();
            try
            {
                RenderInto(i, rt, ir, source);
                renders[i]--;
                TotalRenders--;
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                return tex;
            }
            finally
            {
                rt.Release();
                Object.Destroy(rt);
            }
        }

        /// <summary>Forgets which camera each slot shows (a page change: the old pictures must not show under new names).</summary>
        public void ClearSlots()
        {
            for (int s = 0; s < slotCam.Length; s++) slotCam[s] = -1;
        }

        /// <summary>The mean brightness (0..1) of camera <paramref name="i"/>'s view in normal light, from a 64x36 render.</summary>
        public float ProbeMean(int i)
        {
            if (i < 0 || i >= anchors.Count || cam == null) return 1f;
            RenderInto(i, probe, false);
            renders[i]--; // a probe is not a thumbnail refresh
            TotalRenders--;
            Probes++;
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = probe;
            probeRead.ReadPixels(new Rect(0, 0, ProbeWidth, ProbeHeight), 0, 0, false);
            RenderTexture.active = prev;
            return MeanOf(probeRead.GetPixels32());
        }

        public static float MeanOf(Color32[] px)
        {
            if (px == null || px.Length == 0) return 0f;
            long sum = 0;
            for (int k = 0; k < px.Length; k++) sum += 299 * px[k].r + 587 * px[k].g + 114 * px[k].b;
            return (float)(sum / (255.0 * 1000.0 * px.Length));
        }

        /// <summary>Renders every camera once into one scratch texture (the smoke's "all cameras live" measurement).</summary>
        public void RenderAllOnce(RenderTexture scratch)
        {
            for (int i = 0; i < anchors.Count; i++) RenderInto(i, scratch, false);
        }

        /// <summary>Pixels brighter than a dark threshold in a fresh 256x144 render of camera <paramref name="i"/> (smoke check).</summary>
        public int LitPixels(int i, string pngPath)
        {
            float mean;
            return Capture(i, false, pngPath, out mean);
        }

        /// <summary>A fresh 256x144 render of camera <paramref name="i"/> (IR when asked): lit pixels, mean brightness, optional PNG.</summary>
        public int Capture(int i, bool ir, string pngPath, out float mean)
        {
            mean = 0f;
            if (i < 0 || i >= anchors.Count || cam == null) return 0;
            var rt = new RenderTexture(Width, Height, 16, RenderTextureFormat.ARGB32);
            rt.Create();
            try
            {
                RenderInto(i, rt, ir);
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                if (pngPath != null) System.IO.File.WriteAllBytes(pngPath, ImageConversion.EncodeToPNG(tex));
                Color32[] px = tex.GetPixels32();
                int n = 0;
                for (int k = 0; k < px.Length; k++)
                    if (px[k].r > 12 || px[k].g > 12 || px[k].b > 12) n++;
                mean = MeanOf(px);
                Object.Destroy(tex);
                return n;
            }
            finally
            {
                rt.Release();
                Object.Destroy(rt);
            }
        }

        public void Destroy()
        {
            Restore();
            foreach (RenderTexture rt in slots) if (rt != null) Object.Destroy(rt);
            if (probe != null) Object.Destroy(probe);
            if (probeRead != null) Object.Destroy(probeRead);
            if (opaque != null) Object.Destroy(opaque);
            opaque = null;
            if (root != null) Object.Destroy(root);
            slots = new RenderTexture[0];
            slotCam = new int[0];
            probe = null;
            probeRead = null;
            cam = null;
            root = null;
            anchors.Clear();
            renders.Clear();
            nearLods.Clear();
            nearFades.Clear();
            TotalRenders = 0;
            Probes = 0;
            IrRenders = 0;
        }
    }
}
