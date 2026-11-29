using System;

namespace WTTG2MP.Core.Ui
{
    /// <summary>
    /// The procedural textures of the UI theme, as coverage rasters (the game side makes white textures with this alpha
    /// and tints them): a rounded panel and its outline for nine-slice sprites, a soft glow, CRT scanlines, film grain
    /// and a vignette. Small sizes on purpose: they are tiled or stretched, never drawn at full screen resolution.
    /// </summary>
    public static class ProcTex
    {
        /// <summary>
        /// A filled rounded rectangle filling the raster, for a nine-slice sprite whose border is
        /// <see cref="SliceBorder"/>(radius) on every side.
        /// </summary>
        public static Raster RoundedPanel(int size, float radius)
        {
            var r = new Raster(size, size);
            r.FillRoundRect(0f, 0f, size, size, radius);
            return r;
        }

        /// <summary>The outline of <see cref="RoundedPanel"/>, <paramref name="thickness"/> px wide.</summary>
        public static Raster RoundedOutline(int size, float radius, float thickness)
        {
            var r = new Raster(size, size);
            r.StrokeRoundRect(0f, 0f, size, size, radius, thickness);
            return r;
        }

        /// <summary>The nine-slice border that keeps a rounded corner of this radius out of the stretched middle.</summary>
        public static int SliceBorder(float radius)
        {
            return (int)Math.Ceiling(radius) + 1;
        }

        /// <summary>
        /// A soft glow around a rounded rectangle: full inside the inner box, then a smooth falloff over
        /// <paramref name="spread"/> pixels to the raster's edge (used behind selected thumbnails and alerts).
        /// </summary>
        public static Raster Glow(int size, float spread, float radius)
        {
            var r = new Raster(size, size);
            float c = size * 0.5f, half = c - spread;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Raster.RoundRectDistance(x + 0.5f, y + 0.5f, c, c, half, half, radius);
                    float t = d <= 0f ? 1f : Math.Max(0f, 1f - d / spread);
                    r[x, y] = t * t * (3f - 2f * t); // smoothstep
                }
            return r;
        }

        /// <summary>
        /// One period of CRT scanlines, <paramref name="period"/> rows high: a dark line of <paramref name="dark"/> rows
        /// with soft edges, the rest clear. Tiled vertically over the picture (a 1-pixel-wide texture is enough).
        /// </summary>
        public static Raster Scanlines(int period, float dark)
        {
            if (period < 2) throw new ArgumentException("a scanline period needs at least 2 rows");
            var r = new Raster(1, period);
            for (int y = 0; y < period; y++)
            {
                float centre = Math.Abs(y + 0.5f - period * 0.5f);
                r[0, y] = Math.Max(0f, Math.Min(1f, dark * 0.5f + 0.5f - centre));
            }
            return r;
        }

        /// <summary>
        /// Film grain: uniform noise with values 0..1 from a fixed seed (deterministic, so the look is stable between runs).
        /// The game side scrolls it with a random UV offset each frame instead of making new noise.
        /// </summary>
        public static Raster Noise(int size, int seed)
        {
            var r = new Raster(size, size);
            uint s = (uint)seed * 2654435761u + 1u;
            for (int i = 0; i < r.A.Length; i++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                r.A[i] = (s & 0xFFFF) / 65535f;
            }
            return r;
        }

        /// <summary>A vignette: clear in the middle, rising to <paramref name="strength"/> in the corners (smooth).</summary>
        public static Raster Vignette(int size, float strength)
        {
            var r = new Raster(size, size);
            float c = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - c) / c, dy = (y + 0.5f - c) / c;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy) / 1.41421356f; // 0 centre .. 1 corner
                    float t = Math.Max(0f, Math.Min(1f, (d - 0.35f) / 0.65f));
                    r[x, y] = strength * t * t * (3f - 2f * t);
                }
            return r;
        }

        /// <summary>A vertical gradient from <paramref name="top"/> to <paramref name="bottom"/> alpha (1 px wide).</summary>
        public static Raster VerticalGradient(int height, float top, float bottom)
        {
            var r = new Raster(1, height);
            for (int y = 0; y < height; y++)
            {
                float t = height == 1 ? 0f : y / (float)(height - 1);
                r[0, y] = top + (bottom - top) * t;
            }
            return r;
        }

        /// <summary>
        /// A corner bracket of a camera viewfinder (top-left orientation; the game side rotates it for the other corners):
        /// two strokes of <paramref name="thickness"/> px along the top and left edges, <paramref name="size"/> px long.
        /// </summary>
        public static Raster Bracket(int size, float thickness)
        {
            var r = new Raster(size, size);
            float h = thickness * 0.5f;
            r.Line(h, h, size - h, h, thickness);
            r.Line(h, h, h, size - h, thickness);
            return r;
        }
    }
}
