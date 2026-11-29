using System;
using UnityEngine;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// The operator cameras' infrared night-vision look (decisions R40), built from what the game already ships, no shader
    /// of ours: while an IR picture renders, an infrared illuminator (a wide spot light without shadows, as real IR cameras
    /// carry) shines from the camera, so a dark room shows its shapes, bright near the camera and fading with distance;
    /// the game's flat ambient light does not work for this (the game renders with no ambient light and its deferred
    /// renderer ignores a change for a render inside the frame, measured in the survey smoke). The picture is then
    /// post-processed with the game's own Colorful effects (Brightness Contrast Gamma to lift it, Analog TV for
    /// grey, noise and faint scanlines, TV Vignette) and tinted green by a blit with the game's UI/Default shader.
    /// The same chain runs on the small feeds (applied to their RenderTexture) and on the big view (an image effect on
    /// the main camera that is enabled only while the selected camera is in IR).
    /// </summary>
    internal sealed class NightVision
    {
        const float IlluminatorRange = 14f, IlluminatorAngle = 120f, IlluminatorIntensity = 0.8f;
        static readonly Color Tint = new Color(0.55f, 1.0f, 0.62f, 1f);

        GameObject holder;
        Colorful.BrightnessContrastGamma bcg;
        Colorful.AnalogTV tv;
        Colorful.TVVignette vignette;
        Material tint;
        MainCameraIr hook;
        Camera main;
        Light illuminator;
        int boostDepth;

        /// <summary>The effects exist and their shaders are in the game (checked once at build).</summary>
        public bool Available { get; private set; }
        public string Problem { get; private set; }
        /// <summary>IR passes applied (feeds and frames of the big view).</summary>
        public int Passes { get; private set; }

        public void Build()
        {
            Destroy();
            try
            {
                holder = new GameObject("WTTG2MP_NightVision");
                UnityEngine.Object.DontDestroyOnLoad(holder);
                var cam = holder.AddComponent<Camera>(); // the Colorful effects require a camera on their object
                cam.enabled = false;
                var lamp = new GameObject("WTTG2MP_IrIlluminator");
                lamp.transform.SetParent(holder.transform, false);
                illuminator = lamp.AddComponent<Light>();
                illuminator.type = LightType.Spot;
                illuminator.spotAngle = IlluminatorAngle;
                illuminator.range = IlluminatorRange;
                illuminator.intensity = IlluminatorIntensity;
                illuminator.color = Color.white;
                illuminator.shadows = LightShadows.None;
                illuminator.renderMode = LightRenderMode.ForcePixel;
                illuminator.enabled = false;
                bcg = Effect<Colorful.BrightnessContrastGamma>();
                bcg.Brightness = 0f;
                bcg.Contrast = 0f; // the contrast pivots at 0.5 in linear light: any gain there crushes a dark picture to black
                bcg.Gamma = 1.8f;
                tv = Effect<Colorful.AnalogTV>();
                tv.ConvertToGrayscale = true;
                tv.NoiseIntensity = 0.45f;
                tv.ScanlinesIntensity = 0.35f;
                tv.ScanlinesCount = 360;
                tv.Distortion = 0f;
                tv.CubicDistortion = 0f;
                tv.Scale = 1f;
                tv.AutomaticPhase = true;
                vignette = Effect<Colorful.TVVignette>();
                vignette.Size = 20f;
                vignette.Offset = 0.15f;
                Shader ui = Shader.Find("UI/Default");
                if (ui != null)
                {
                    tint = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };
                    tint.SetColor("_Color", Tint);
                    tint.SetVector("_TextureSampleAdd", new Vector4(0f, 0f, 0f, 1f)); // alpha 1: the blit replaces, never blends
                }
                string missing = "";
                if (!Supported(bcg)) missing += " Brightness Contrast Gamma";
                if (!Supported(tv)) missing += " Analog TV";
                if (!Supported(vignette)) missing += " TV Vignette";
                if (tint == null) missing += " UI/Default";
                Available = missing.Length == 0;
                Problem = Available ? null : "missing:" + missing;
                MpLog.Info("night vision " + (Available ? "ready (the game's Colorful effects + UI/Default tint)" : "off, " + Problem));
            }
            catch (Exception e)
            {
                Available = false;
                Problem = e.GetType().Name + ": " + e.Message;
                MpLog.Warn("night vision could not be built: " + e);
            }
        }

        T Effect<T>() where T : Colorful.BaseEffect
        {
            T e = holder.AddComponent<T>();
            e.enabled = false; // driven by hand through Apply, never as the holder camera's image effect
            return e;
        }

        static bool Supported(Colorful.BaseEffect e)
        {
            return e != null && e.ShaderSafe != null && e.ShaderSafe.isSupported;
        }

        /// <summary>Puts the IR chain on the main camera (the big view); <see cref="SetMainActive"/> switches it.</summary>
        public void AttachMain(Camera cam)
        {
            main = cam;
            if (cam == null || !Available) return;
            hook = cam.gameObject.GetComponent<MainCameraIr>() ?? cam.gameObject.AddComponent<MainCameraIr>();
            hook.Owner = this;
            hook.enabled = false;
        }

        public bool MainActive { get { return hook != null && hook.enabled; } }

        public void SetMainActive(bool on)
        {
            if (hook != null && hook.enabled != on) hook.enabled = on;
        }

        /// <summary>The IR illuminator on for one render, shining from <paramref name="eye"/> (nested calls are fine).</summary>
        public void BeginBoost(Transform eye)
        {
            if (boostDepth++ > 0 || illuminator == null || eye == null) return;
            illuminator.transform.position = eye.position - eye.forward * 0.6f; // a little behind the lens: a wall right in front is not burnt white
            illuminator.transform.rotation = eye.rotation;
            illuminator.enabled = true;
        }

        public void EndBoost()
        {
            if (boostDepth == 0 || --boostDepth > 0) return;
            if (illuminator != null) illuminator.enabled = false;
        }

        /// <summary>The chain one stage at a time (smoke diagnostics): <paramref name="each"/> gets every stage's picture.</summary>
        public void ApplyStages(RenderTexture source, Action<string, RenderTexture> each)
        {
            int w = source.width, h = source.height;
            RenderTexture a = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture b = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            try
            {
                each("0-source", source);
                bcg.Apply(source, a);
                each("1-bcg", a);
                tv.Apply(a, b);
                each("2-tv", b);
                Graphics.Blit(b, a, tint);
                each("3-tint", a);
                vignette.Apply(a, b);
                each("4-vignette", b);
            }
            finally
            {
                RenderTexture.ReleaseTemporary(a);
                RenderTexture.ReleaseTemporary(b);
            }
        }

        /// <summary>source -> IR picture in destination (they may not be the same texture).</summary>
        public void Apply(RenderTexture source, RenderTexture destination)
        {
            if (!Available)
            {
                Graphics.Blit(source, destination);
                return;
            }
            int w = source.width, h = source.height;
            RenderTexture a = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture b = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            try
            {
                bcg.Apply(source, a);
                tv.Apply(a, b);
                Graphics.Blit(b, a, tint);
                vignette.Apply(a, destination);
                Passes++;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(a);
                RenderTexture.ReleaseTemporary(b);
            }
        }

        public void Destroy()
        {
            while (boostDepth > 0) EndBoost();
            if (hook != null) UnityEngine.Object.Destroy(hook);
            hook = null;
            main = null;
            if (tint != null) UnityEngine.Object.Destroy(tint);
            tint = null;
            if (holder != null) UnityEngine.Object.Destroy(holder);
            holder = null;
            illuminator = null;
            bcg = null;
            tv = null;
            vignette = null;
            Available = false;
        }
    }

    /// <summary>The big view's IR: an image effect on the main camera plus the flat ambient light around its render.</summary>
    internal sealed class MainCameraIr : MonoBehaviour
    {
        internal NightVision Owner;

        void OnPreCull()
        {
            if (Owner != null) Owner.BeginBoost(transform);
        }

        void OnPostRender()
        {
            if (Owner != null) Owner.EndBoost();
        }

        void OnDisable()
        {
            // A render cut short between pre-cull and post-render must not leave the scene lit.
            if (Owner != null) Owner.EndBoost();
        }

        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Owner != null) Owner.Apply(source, destination);
            else Graphics.Blit(source, destination);
        }
    }
}
