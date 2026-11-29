using System;
using System.Collections.Generic;

namespace WTTG2MP.Core.Ui
{
    /// <summary>Easing and timing helpers of the UI animations (fades, slides, blinking).</summary>
    public static class UiMotion
    {
        static float Clamp01(float t) { return t < 0f ? 0f : t > 1f ? 1f : t; }

        public static float EaseOutCubic(float t)
        {
            t = 1f - Clamp01(t);
            return 1f - t * t * t;
        }

        public static float EaseInOut(float t)
        {
            t = Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Opacity of something shown at age <paramref name="age"/> seconds: fades in over <paramref name="fadeIn"/>, stays,
        /// and fades out over the last <paramref name="fadeOut"/> seconds of <paramref name="life"/> (0 after it).
        /// </summary>
        public static float Envelope(double age, float fadeIn, float life, float fadeOut)
        {
            if (age < 0 || age >= life) return 0f;
            float a = 1f;
            if (fadeIn > 0f && age < fadeIn) a = EaseOutCubic((float)(age / fadeIn));
            double left = life - age;
            if (fadeOut > 0f && left < fadeOut) a = Math.Min(a, (float)(left / fadeOut));
            return a;
        }

        /// <summary>On/off blinking at <paramref name="hz"/> full cycles per second (on for the first half).</summary>
        public static bool Blink(double t, float hz)
        {
            double p = t * hz;
            return p - Math.Floor(p) < 0.5;
        }

        /// <summary>A slow pulse 0..1 (sine), for glows that breathe.</summary>
        public static float Pulse(double t, float hz)
        {
            return 0.5f + 0.5f * (float)Math.Sin(t * hz * 2 * Math.PI);
        }

        /// <summary>A deterministic hash of an integer to 0..1 (for the glitch slices, per frame bucket).</summary>
        public static float Hash01(int n)
        {
            unchecked
            {
                uint x = (uint)n * 747796405u + 2891336453u;
                x = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
                x = (x >> 22) ^ x;
                return (x & 0xFFFFFF) / 16777215f;
            }
        }
    }

    /// <summary>One horizontal glitch band: where it is (0..1 of the height), how high, how far it shifts (-1..1).</summary>
    public struct GlitchSlice
    {
        public float Y, H, Shift;
        /// <summary>0 = cyan tint, 1 = red tint, 2 = white noise.</summary>
        public int Tint;
    }

    /// <summary>
    /// The "danger detected" distortion of the CCTV picture: a threat event fires a strong pulse that decays in about a
    /// second and a half; while a threat is running, short weak bursts come back every few seconds. The game side maps the
    /// intensity onto the game's own Glitch and RGB split image effects on the big view (cheap: one blit while active,
    /// nothing otherwise) and onto a few tinted bands over the UI. Deterministic for a given seed, so it is unit-tested.
    /// </summary>
    public sealed class GlitchModel
    {
        public const float PulseSeconds = 1.6f;
        public const float BurstSeconds = 0.3f;
        public const float BurstStrength = 0.35f;
        const float BurstEveryMin = 2.5f, BurstEveryMax = 5f;

        double pulseAt = double.NegativeInfinity;
        float pulseStrength;
        bool sustained;
        double nextBurst = double.PositiveInfinity, burstAt = double.NegativeInfinity;
        int bursts;
        readonly int seed;

        public GlitchModel(int seed)
        {
            this.seed = seed;
        }

        public int Pulses { get; private set; }

        /// <summary>A threat event: a strong glitch now (a stronger pulse replaces a weaker running one).</summary>
        public void Trigger(double now, float strength)
        {
            strength = Math.Max(0f, Math.Min(1f, strength));
            if (strength >= Current(now, false))
            {
                pulseAt = now;
                pulseStrength = strength;
            }
            Pulses++;
        }

        /// <summary>Whether a threat is running (weak recurring bursts while true).</summary>
        public void SetSustained(bool on, double now)
        {
            if (on == sustained) return;
            sustained = on;
            nextBurst = on ? now + Every(bursts) : double.PositiveInfinity;
        }

        float Every(int n)
        {
            return BurstEveryMin + (BurstEveryMax - BurstEveryMin) * UiMotion.Hash01(seed * 31 + n);
        }

        float Current(double now, bool withBursts)
        {
            float p = 0f;
            double age = now - pulseAt;
            if (age >= 0 && age < PulseSeconds)
            {
                float t = (float)(age / PulseSeconds);
                p = pulseStrength * (1f - t) * (1f - t);
            }
            if (!withBursts) return p;
            double b = now - burstAt;
            if (b >= 0 && b < BurstSeconds) p = Math.Max(p, BurstStrength * (1f - (float)(b / BurstSeconds)));
            return p;
        }

        /// <summary>The intensity 0..1 at <paramref name="now"/>; advances the sustained bursts (call once per frame).</summary>
        public float Intensity(double now)
        {
            if (sustained && now >= nextBurst)
            {
                burstAt = now;
                bursts++;
                nextBurst = now + Every(bursts);
            }
            return Current(now, true);
        }

        /// <summary>
        /// The bands to draw for this intensity, changing every 1/20 s (a VHS tracking error look, not per-frame flicker):
        /// none at 0, up to <paramref name="max"/> at full intensity.
        /// </summary>
        public void Slices(double now, float intensity, int max, List<GlitchSlice> into)
        {
            into.Clear();
            if (intensity <= 0.01f || max <= 0) return;
            int bucket = (int)Math.Floor(now * 20.0);
            int n = Math.Max(1, (int)Math.Round(max * intensity));
            for (int i = 0; i < n; i++)
            {
                int k = seed * 1009 + bucket * 37 + i * 7919;
                into.Add(new GlitchSlice
                {
                    Y = UiMotion.Hash01(k),
                    H = 0.006f + 0.05f * UiMotion.Hash01(k + 1) * intensity,
                    Shift = (UiMotion.Hash01(k + 2) * 2f - 1f) * intensity,
                    Tint = (int)(UiMotion.Hash01(k + 3) * 3f) % 3,
                });
            }
        }
    }
}
