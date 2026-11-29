using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>
    /// The retro CCTV layer over a picture: tiled scanlines, scrolling film grain and a vignette, all RawImages on tiny
    /// textures (no shader, no screen grab). The grain moves by changing its UV offset, at 30 Hz.
    /// </summary>
    internal sealed class CrtOverlay
    {
        public readonly RectTransform Rt;
        readonly RawImage lines, grain, vignette;
        float nextGrain;
        float lastW, lastH, lastScale;
        public float GrainAlpha = 0.07f;

        public CrtOverlay(Transform parent, string name, float scanAlpha, float grainAlpha, float vignetteAlpha)
        {
            Rt = Ui.Rect(parent, name);
            vignette = Ui.Raw(Rt, "Vignette", UiTheme.Vignette, new Color(0f, 0f, 0f, vignetteAlpha));
            Ui.Fill(vignette.rectTransform);
            lines = Ui.Raw(Rt, "Scanlines", UiTheme.Scanlines, new Color(0f, 0f, 0f, scanAlpha));
            Ui.Fill(lines.rectTransform);
            grain = Ui.Raw(Rt, "Grain", UiTheme.Noise, new Color(1f, 1f, 1f, grainAlpha));
            Ui.Fill(grain.rectTransform);
            GrainAlpha = grainAlpha;
        }

        public void SetVignette(float a) { Ui.Tint(vignette, new Color(0f, 0f, 0f, a)); }

        /// <summary>Keeps the grain inside <paramref name="r"/> (the console's view: not over the panels' small text).</summary>
        public void ClipGrain(UiRect r) { Ui.Place(grain.rectTransform, r); }

        public void Tick()
        {
            Rect r = Rt.rect;
            float s = UiRoot.Get().Scale;
            if (r.width != lastW || r.height != lastH || s != lastScale)
            {
                lastW = r.width;
                lastH = r.height;
                lastScale = s;
                // one scanline period every 3 screen pixels; a grain cell about 1.5 screen pixels
                lines.uvRect = new Rect(0f, 0f, 1f, r.height * s / 3f);
            }
            if (Time.unscaledTime >= nextGrain)
            {
                nextGrain = Time.unscaledTime + 1f / 30f;
                Rect g = grain.rectTransform.rect;
                float gw = g.width * s / (128f * 1.5f), gh = g.height * s / (128f * 1.5f);
                grain.uvRect = new Rect(UnityEngine.Random.value, UnityEngine.Random.value, gw, gh);
            }
            Ui.Tint(grain, new Color(1f, 1f, 1f, GrainAlpha));
        }
    }

    /// <summary>"NO SIGNAL": grey static that moves every frame, a rolling bright band and the words.</summary>
    internal sealed class NoSignal
    {
        public readonly RectTransform Rt;
        readonly RawImage noise;
        readonly Image band;
        readonly Text label, sub;
        readonly Image subPlate;
        readonly float bandHeight;

        public NoSignal(Transform parent, string name, int fontSize, bool withSub)
        {
            Image bg = Ui.Image(parent, name, UiTheme.White, new Color(0.02f, 0.02f, 0.025f, 1f));
            Rt = bg.rectTransform;
            noise = Ui.Raw(Rt, "Static", UiTheme.Noise, new Color(0.55f, 0.57f, 0.6f, 0.55f));
            Ui.Fill(noise.rectTransform);
            band = Ui.Image(Rt, "Band", UiTheme.White, new Color(1f, 1f, 1f, 0.07f));
            bandHeight = fontSize * 1.6f;
            label = Ui.Text(Rt, "Label", "NO SIGNAL", fontSize, UiTheme.C(Palette.Osd), TextAnchor.MiddleCenter, FontRole.Osd, true);
            label.fontStyle = FontStyle.Bold;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            label.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            label.rectTransform.sizeDelta = new Vector2(0f, fontSize * 1.4f);
            label.rectTransform.anchoredPosition = new Vector2(0f, withSub ? fontSize * 0.45f : 0f);
            if (withSub)
            {
                // On a dark plate: a thin light line on bright static was hard to read (review ui L-6).
                Image plate = Ui.Image(Rt, "SubPlate", UiTheme.Panel(5), new Color(0f, 0f, 0f, 0.8f));
                subPlate = plate;
                sub = Ui.Text(Rt, "Sub", "the camera lost power (blackout on the apartment's breaker)", Math.Max(13, fontSize / 3), UiTheme.C(Palette.Osd), TextAnchor.MiddleCenter, FontRole.Body, true);
                sub.fontStyle = FontStyle.Bold;
                sub.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                sub.rectTransform.anchorMax = new Vector2(1f, 0.5f);
                sub.rectTransform.sizeDelta = new Vector2(0f, 24f);
                sub.rectTransform.anchoredPosition = new Vector2(0f, -fontSize * 0.6f);
                RectTransform p = plate.rectTransform;
                p.anchorMin = p.anchorMax = p.pivot = new Vector2(0.5f, 0.5f);
                p.sizeDelta = new Vector2(Mathf.Ceil(sub.preferredWidth) + 28f, 30f);
                p.anchoredPosition = sub.rectTransform.anchoredPosition;
            }
        }

        public void SetActive(bool on) { Ui.SetActive(Rt, on); }

        /// <summary>The "NO SIGNAL" words (off: plain static, a camera fault on a camera that has power).</summary>
        public void SetLabel(bool on)
        {
            Ui.SetActive(label, on);
            if (sub != null) Ui.SetActive(sub, on);
            if (subPlate != null) Ui.SetActive(subPlate, on);
        }
        public bool Active { get { return Rt.gameObject.activeSelf; } }

        public void Tick()
        {
            if (!Rt.gameObject.activeInHierarchy) return;
            Rect r = Rt.rect;
            float s = UiRoot.Get().Scale;
            noise.uvRect = new Rect(UnityEngine.Random.value, UnityEngine.Random.value, r.width * s / 256f, r.height * s / 256f);
            float t = Time.unscaledTime * 0.35f;
            float y = (t - Mathf.Floor(t)) * (r.height + bandHeight) - bandHeight;
            RectTransform b = band.rectTransform;
            b.anchorMin = new Vector2(0f, 1f);
            b.anchorMax = new Vector2(1f, 1f);
            b.pivot = new Vector2(0.5f, 1f);
            b.sizeDelta = new Vector2(0f, bandHeight);
            b.anchoredPosition = new Vector2(0f, -y);
            Ui.Tint(label, UiTheme.C(Palette.Osd, UiMotion.Blink(Time.unscaledTime, 0.8f) ? 1f : 0.65f));
        }
    }

    /// <summary>
    /// Tinted horizontal bands over the picture while the glitch runs (a VHS tracking error look), clipped to their own
    /// rectangle (the console places it on the view, so no band runs over the panels' buttons during a threat).
    /// </summary>
    internal sealed class GlitchBands
    {
        readonly RectTransform rt;
        readonly List<Image> bands = new List<Image>();
        readonly List<GlitchSlice> slices = new List<GlitchSlice>();
        static readonly Color[] tints = { new Color(0.2f, 0.95f, 1f, 0.22f), new Color(1f, 0.2f, 0.25f, 0.22f), new Color(1f, 1f, 1f, 0.18f) };

        public GlitchBands(Transform parent, int max)
        {
            rt = Ui.Rect(parent, "GlitchBands");
            Ui.Fill(rt);
            rt.gameObject.AddComponent<RectMask2D>();
            for (int i = 0; i < max; i++)
            {
                Image b = Ui.Image(rt, "Band" + i, UiTheme.White, tints[i % 3]);
                b.gameObject.SetActive(false);
                bands.Add(b);
            }
        }

        public RectTransform Rt { get { return rt; } }

        public void Tick(GlitchModel model, float intensity)
        {
            model.Slices(Time.unscaledTime, intensity, bands.Count, slices);
            float h = rt.rect.height, w = rt.rect.width;
            for (int i = 0; i < bands.Count; i++)
            {
                bool on = i < slices.Count;
                Ui.SetActive(bands[i], on);
                if (!on) continue;
                GlitchSlice s = slices[i];
                Color c = tints[s.Tint];
                c.a *= Mathf.Clamp01(0.4f + intensity);
                Ui.Tint(bands[i], c);
                Ui.Place(bands[i].rectTransform, s.Shift * w * 0.06f, s.Y * h, w, Mathf.Max(2f, s.H * h));
            }
        }
    }

    /// <summary>
    /// The big view's distortion on a threat: the game's own Colorful image effects run on the main camera, enabled only
    /// while the glitch intensity is above zero (a few blits during a second, nothing otherwise). The chain uses what the
    /// game's build contains (checked at runtime: Unity strips shaders no scene uses): Glitch tearing and RGB Split when
    /// present, Chromatic Aberration as the colour split otherwise, and Analog TV (noise, rolling scanlines, a little
    /// barrel distortion), which night vision already relies on. With none of them the UI bands still show.
    /// </summary>
    internal sealed class ScreenGlitch
    {
        GameObject holder;
        Colorful.Glitch tearing;
        Colorful.RGBSplit split;
        Colorful.ChromaticAberration aberration;
        Colorful.AnalogTV tv;
        readonly List<Colorful.BaseEffect> chain = new List<Colorful.BaseEffect>();
        MainCameraGlitch hook;

        public bool Available { get { return chain.Count > 0; } }
        /// <summary>The effects in the chain, for the log and the smoke report.</summary>
        public string Effects { get; private set; }
        public float Intensity { get; private set; }
        public int Frames { get; private set; }

        public void Build()
        {
            Destroy();
            try
            {
                holder = new GameObject("WTTG2MP_ScreenGlitch");
                UnityEngine.Object.DontDestroyOnLoad(holder);
                holder.AddComponent<Camera>().enabled = false; // the Colorful effects require a camera on their object
                tearing = Add<Colorful.Glitch>();
                if (tearing != null)
                {
                    tearing.Mode = Colorful.Glitch.GlitchingMode.Tearing;
                    tearing.RandomActivation = false;
                }
                split = Add<Colorful.RGBSplit>();
                if (split == null) aberration = Add<Colorful.ChromaticAberration>();
                tv = Add<Colorful.AnalogTV>();
                if (tv != null)
                {
                    tv.ConvertToGrayscale = false;
                    tv.AutomaticPhase = true;
                    tv.VerticalScanlines = false;
                    tv.CubicDistortion = 0f;
                }
                var names = new List<string>();
                foreach (Colorful.BaseEffect e in chain) names.Add(e.GetType().Name);
                Effects = names.Count > 0 ? string.Join(" + ", names.ToArray()) : "none";
                MpLog.Info("ui: big-view glitch from the game's effects: " + Effects);
            }
            catch (Exception e)
            {
                chain.Clear();
                Effects = "none (" + e.Message + ")";
                MpLog.Warn("ui: screen glitch unavailable: " + e.Message);
            }
        }

        /// <summary>Adds the effect when its shader is in the build (disabled: driven by hand).</summary>
        T Add<T>() where T : Colorful.BaseEffect
        {
            T e = holder.AddComponent<T>();
            e.enabled = false;
            if (e.ShaderSafe != null && e.ShaderSafe.isSupported)
            {
                chain.Add(e);
                return e;
            }
            UnityEngine.Object.Destroy(e);
            return null;
        }

        public void Attach(Camera cam)
        {
            if (!Available || cam == null) return;
            if (hook != null && hook.gameObject == cam.gameObject) return;
            if (hook != null) UnityEngine.Object.Destroy(hook);
            hook = cam.gameObject.GetComponent<MainCameraGlitch>() ?? cam.gameObject.AddComponent<MainCameraGlitch>();
            hook.Owner = this;
            hook.enabled = false;
        }

        public void Set(float intensity)
        {
            Intensity = intensity;
            bool on = Available && hook != null && intensity > 0.01f;
            if (hook != null && hook.enabled != on) hook.enabled = on;
            if (!on) return;
            float t = Time.unscaledTime;
            if (tearing != null)
            {
                tearing.SettingsTearing.Speed = 2f + 6f * intensity;
                tearing.SettingsTearing.Intensity = 0.15f + 0.6f * intensity;
                tearing.SettingsTearing.MaxDisplacement = 0.01f + 0.07f * intensity;
                tearing.SettingsTearing.YuvColorBleeding = true;
                tearing.SettingsTearing.AllowFlipping = false;
            }
            if (split != null)
            {
                split.Amount = 2f + 14f * intensity;
                split.Angle = t * 3f;
            }
            if (aberration != null)
            {
                aberration.RedRefraction = 1f + 0.035f * intensity;
                aberration.GreenRefraction = 1f;
                aberration.BlueRefraction = 1f - 0.035f * intensity;
                aberration.PreserveAlpha = false;
            }
            if (tv != null)
            {
                tv.NoiseIntensity = 0.2f + 0.8f * intensity;
                tv.ScanlinesIntensity = 0.3f + 1.6f * intensity;
                tv.ScanlinesCount = 260;
                tv.ScanlinesOffset = t * (40f + 120f * intensity);
                tv.Distortion = 0.04f + 0.22f * intensity;
                tv.Scale = 1f - 0.09f * intensity;
            }
        }

        public void Apply(RenderTexture src, RenderTexture dst)
        {
            Frames++;
            int w = src.width, h = src.height;
            RenderTexture a = null, b = null;
            try
            {
                RenderTexture from = src;
                for (int i = 0; i < chain.Count; i++)
                {
                    bool last = i == chain.Count - 1;
                    RenderTexture to;
                    if (last) to = dst;
                    else
                    {
                        if (a == null) a = RenderTexture.GetTemporary(w, h, 0, src.format);
                        if (b == null) b = RenderTexture.GetTemporary(w, h, 0, src.format);
                        to = from == a ? b : a;
                    }
                    chain[i].Apply(from, to);
                    from = to;
                }
            }
            finally
            {
                if (a != null) RenderTexture.ReleaseTemporary(a);
                if (b != null) RenderTexture.ReleaseTemporary(b);
            }
        }

        public void Destroy()
        {
            if (hook != null) UnityEngine.Object.Destroy(hook);
            hook = null;
            if (holder != null) UnityEngine.Object.Destroy(holder);
            holder = null;
            tearing = null;
            split = null;
            aberration = null;
            tv = null;
            chain.Clear();
            Intensity = 0f;
        }
    }

    internal sealed class MainCameraGlitch : MonoBehaviour
    {
        internal ScreenGlitch Owner;

        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Owner != null && Owner.Available) Owner.Apply(source, destination);
            else Graphics.Blit(source, destination);
        }
    }
}
