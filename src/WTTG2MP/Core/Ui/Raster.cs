using System;

namespace WTTG2MP.Core.Ui
{
    /// <summary>
    /// A coverage (alpha) canvas the mod draws its UI textures into: rounded panels, glows, icons. Shapes are
    /// signed-distance based, so every edge is anti-aliased over one pixel. Coordinates are in pixels with (0,0) at the
    /// top left and pixel centres at +0.5. The game side turns the result into a Texture2D (white with this alpha), so
    /// nothing here needs Unity and the shapes are unit-tested.
    /// </summary>
    public sealed class Raster
    {
        public readonly int Width, Height;
        public readonly float[] A;

        public Raster(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException("raster size must be positive");
            Width = width;
            Height = height;
            A = new float[width * height];
        }

        public float this[int x, int y]
        {
            get { return A[y * Width + x]; }
            set { A[y * Width + x] = value; }
        }

        /// <summary>Coverage from a signed distance (negative inside), one pixel of anti-aliasing.</summary>
        public static float Coverage(float d)
        {
            float c = 0.5f - d;
            return c < 0f ? 0f : c > 1f ? 1f : c;
        }

        /// <summary>Paints coverage <paramref name="c"/> over what is there (union), or removes it (cut).</summary>
        void Put(int i, float c, bool cut)
        {
            if (c <= 0f) return;
            if (cut) A[i] = A[i] * (1f - c);
            else if (c > A[i]) A[i] = c;
        }

        /// <summary>Applies a distance function to every pixel inside the box (a little margin for the AA edge).</summary>
        void Shape(float x0, float y0, float x1, float y1, Func<float, float, float> dist, bool cut)
        {
            int ix0 = Math.Max(0, (int)Math.Floor(x0) - 1), iy0 = Math.Max(0, (int)Math.Floor(y0) - 1);
            int ix1 = Math.Min(Width - 1, (int)Math.Ceiling(x1) + 1), iy1 = Math.Min(Height - 1, (int)Math.Ceiling(y1) + 1);
            for (int y = iy0; y <= iy1; y++)
                for (int x = ix0; x <= ix1; x++)
                    Put(y * Width + x, Coverage(dist(x + 0.5f, y + 0.5f)), cut);
        }

        public static float RoundRectDistance(float px, float py, float cx, float cy, float hw, float hh, float r)
        {
            r = Math.Max(0f, Math.Min(r, Math.Min(hw, hh)));
            float qx = Math.Abs(px - cx) - (hw - r), qy = Math.Abs(py - cy) - (hh - r);
            float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - r;
        }

        public static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax, vy = by - ay, wx = px - ax, wy = py - ay;
            float len2 = vx * vx + vy * vy;
            float t = len2 <= 0f ? 0f : Math.Max(0f, Math.Min(1f, (wx * vx + wy * vy) / len2));
            float dx = wx - vx * t, dy = wy - vy * t;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public void FillRoundRect(float x, float y, float w, float h, float r, bool cut = false)
        {
            float cx = x + w * 0.5f, cy = y + h * 0.5f, hw = w * 0.5f, hh = h * 0.5f;
            Shape(x, y, x + w, y + h, (px, py) => RoundRectDistance(px, py, cx, cy, hw, hh, r), cut);
        }

        /// <summary>The outline of a rounded rectangle, <paramref name="t"/> pixels wide, inside its bounds.</summary>
        public void StrokeRoundRect(float x, float y, float w, float h, float r, float t, bool cut = false)
        {
            float cx = x + w * 0.5f, cy = y + h * 0.5f, hw = w * 0.5f, hh = h * 0.5f;
            Shape(x, y, x + w, y + h, (px, py) =>
            {
                float d = RoundRectDistance(px, py, cx, cy, hw, hh, r);
                return Math.Max(d, -d - t);
            }, cut);
        }

        public void FillCircle(float cx, float cy, float r, bool cut = false)
        {
            Shape(cx - r, cy - r, cx + r, cy + r, (px, py) => (float)Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) - r, cut);
        }

        public void StrokeCircle(float cx, float cy, float r, float t, bool cut = false)
        {
            Shape(cx - r - t, cy - r - t, cx + r + t, cy + r + t,
                (px, py) => Math.Abs((float)Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) - r) - t * 0.5f, cut);
        }

        /// <summary>An arc of a ring between two angles (degrees, 0 = right, clockwise on screen because y points down).</summary>
        public void StrokeArc(float cx, float cy, float r, float t, float fromDeg, float toDeg, bool cut = false)
        {
            double a0 = fromDeg * Math.PI / 180.0, a1 = toDeg * Math.PI / 180.0;
            Shape(cx - r - t, cy - r - t, cx + r + t, cy + r + t, (px, py) =>
            {
                double a = Math.Atan2(py - cy, px - cx);
                while (a < a0) a += 2 * Math.PI;
                while (a > a0 + 2 * Math.PI) a -= 2 * Math.PI;
                if (a <= a1) return Math.Abs((float)Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) - r) - t * 0.5f;
                // outside the sweep: distance to the nearer end cap
                float e0 = SegmentDistance(px, py, cx + r * (float)Math.Cos(a0), cy + r * (float)Math.Sin(a0), cx + r * (float)Math.Cos(a0), cy + r * (float)Math.Sin(a0));
                float e1 = SegmentDistance(px, py, cx + r * (float)Math.Cos(a1), cy + r * (float)Math.Sin(a1), cx + r * (float)Math.Cos(a1), cy + r * (float)Math.Sin(a1));
                return Math.Min(e0, e1) - t * 0.5f;
            }, cut);
        }

        /// <summary>A line with round caps, <paramref name="t"/> pixels thick.</summary>
        public void Line(float ax, float ay, float bx, float by, float t, bool cut = false)
        {
            float h = t * 0.5f;
            Shape(Math.Min(ax, bx) - h, Math.Min(ay, by) - h, Math.Max(ax, bx) + h, Math.Max(ay, by) + h,
                (px, py) => SegmentDistance(px, py, ax, ay, bx, by) - h, cut);
        }

        /// <summary>A filled convex polygon (points in order, either winding).</summary>
        public void FillPolygon(float[] xs, float[] ys, bool cut = false)
        {
            int n = xs.Length;
            if (n < 3 || ys.Length != n) throw new ArgumentException("a polygon needs at least 3 points");
            float area = 0f;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                area += xs[i] * ys[j] - xs[j] * ys[i];
            }
            float sign = area >= 0 ? 1f : -1f;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                minX = Math.Min(minX, xs[i]); maxX = Math.Max(maxX, xs[i]);
                minY = Math.Min(minY, ys[i]); maxY = Math.Max(maxY, ys[i]);
            }
            Shape(minX, minY, maxX, maxY, (px, py) =>
            {
                float d = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    float ex = xs[j] - xs[i], ey = ys[j] - ys[i];
                    float len = (float)Math.Sqrt(ex * ex + ey * ey);
                    if (len <= 0f) continue;
                    // outward normal for this winding
                    float nx = ey / len * sign, ny = -ex / len * sign;
                    d = Math.Max(d, (px - xs[i]) * nx + (py - ys[i]) * ny);
                }
                return d;
            }, cut);
        }

        public void FillTriangle(float ax, float ay, float bx, float by, float cx, float cy, bool cut = false)
        {
            FillPolygon(new[] { ax, bx, cx }, new[] { ay, by, cy }, cut);
        }

        /// <summary>Sum of all coverage (tests and the "is anything drawn" check).</summary>
        public float Total()
        {
            float s = 0f;
            for (int i = 0; i < A.Length; i++) s += A[i];
            return s;
        }

        /// <summary>Coverage as bytes (0-255), row 0 at the top.</summary>
        public byte[] ToBytes()
        {
            var b = new byte[A.Length];
            for (int i = 0; i < A.Length; i++) b[i] = (byte)Math.Round(Math.Max(0f, Math.Min(1f, A[i])) * 255f);
            return b;
        }
    }
}
