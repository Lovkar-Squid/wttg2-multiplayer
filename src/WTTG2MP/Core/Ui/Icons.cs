using System;

namespace WTTG2MP.Core.Ui
{
    /// <summary>The mod's own icons, drawn from code (no image file, no game asset).</summary>
    public enum UiIcon
    {
        Camera,
        Rec,
        Bulb,
        Lock,
        Unlock,
        Door,
        Power,
        Knock,
        Bell,
        Wifi,
        Warning,
        Map,
        Monitor,
        Sensor,
        Close,
        Minimize,
        Person,
        Skull,
        Eye,
        Key,
        Coin,
        Clock,
        Globe,
        Link,
        Check,
        ChevronRight,
        ChevronLeft,
        Infrared,
        Signal,
        Steam,
        Gear,
        // Operator + anomalies: the nine types and the report flag
        Missing,
        Moved,
        Extra,
        Changed,
        DoorAjar,
        LampOdd,
        CameraFault,
        Figure,
        Strange,
        Flag,
    }

    /// <summary>
    /// Draws each <see cref="UiIcon"/> into a square <see cref="Raster"/>. The shapes are laid out on a 24-unit grid (like
    /// common icon sets) and scaled to the raster, with strokes of about two units, so they stay readable from 16 to 64 px.
    /// </summary>
    public static class Icons
    {
        public static readonly int Count = Enum.GetValues(typeof(UiIcon)).Length;

        public static Raster Draw(UiIcon icon, int size)
        {
            var r = new Raster(size, size);
            var p = new Pen(r, size / 24f);
            switch (icon)
            {
                case UiIcon.Camera:
                    // a CCTV camera: body box tilted on a wall arm
                    p.Poly(new[] { 3f, 16f, 18f, 5f }, new[] { 6f, 4f, 11f, 13f });
                    p.Poly(new[] { 16f, 21f, 21f, 17.5f }, new[] { 5.5f, 4.5f, 10f, 9.5f });
                    p.Line(9f, 12.5f, 9f, 17f, 2f);
                    p.Line(4f, 17f, 13f, 17f, 2f);
                    p.Line(4f, 15f, 4f, 21f, 2f);
                    break;
                case UiIcon.Rec:
                    p.Circle(12f, 12f, 7f);
                    break;
                case UiIcon.Bulb:
                    p.Circle(12f, 9.5f, 6.5f);
                    p.Poly(new[] { 8.2f, 15.8f, 14.5f, 9.5f }, new[] { 12f, 12f, 17f, 17f });
                    p.Line(9.5f, 19f, 14.5f, 19f, 1.8f);
                    p.Line(10.5f, 21.5f, 13.5f, 21.5f, 1.8f);
                    break;
                case UiIcon.Lock:
                    p.RoundRect(5f, 11f, 14f, 10f, 2f);
                    p.Arc(12f, 11f, 4.5f, 2.2f, 180f, 360f);
                    p.Line(7.5f, 11f, 7.5f, 12f, 2.2f);
                    p.Line(16.5f, 11f, 16.5f, 12f, 2.2f);
                    p.Circle(12f, 15.5f, 1.6f, true);
                    break;
                case UiIcon.Unlock:
                    p.RoundRect(5f, 11f, 14f, 10f, 2f);
                    p.Arc(12f, 8f, 4.5f, 2.2f, 180f, 360f);
                    p.Line(7.5f, 8f, 7.5f, 9f, 2.2f);
                    p.Circle(12f, 15.5f, 1.6f, true);
                    break;
                case UiIcon.Door:
                    p.StrokeRoundRect(6f, 3f, 12f, 18.5f, 1f, 2f);
                    p.Circle(15f, 12.5f, 1.4f);
                    p.Line(3f, 21.5f, 21f, 21.5f, 2f);
                    break;
                case UiIcon.Power:
                    p.Arc(12f, 13f, 7.5f, 2.4f, -55f, 235f);
                    p.Line(12f, 3f, 12f, 12f, 2.4f);
                    break;
                case UiIcon.Knock:
                    // a fist-like block with motion lines
                    p.RoundRect(9f, 8f, 9f, 9f, 2.5f);
                    p.RoundRect(13f, 15f, 5f, 5f, 1.5f);
                    p.Line(3f, 8f, 6f, 9.5f, 1.8f);
                    p.Line(2.5f, 12.5f, 6f, 12.5f, 1.8f);
                    p.Line(3f, 17f, 6f, 15.5f, 1.8f);
                    break;
                case UiIcon.Bell:
                    p.Poly(new[] { 12f, 16.5f, 18f, 6f, 7.5f }, new[] { 3.5f, 6.5f, 17f, 17f, 6.5f });
                    p.Line(3.5f, 17f, 20.5f, 17f, 2f);
                    p.Circle(12f, 19.5f, 2.2f);
                    break;
                case UiIcon.Wifi:
                    p.Circle(12f, 19f, 1.9f);
                    p.Arc(12f, 19f, 5f, 2.2f, 225f, 315f);
                    p.Arc(12f, 19f, 9.5f, 2.2f, 225f, 315f);
                    p.Arc(12f, 19f, 14f, 2.2f, 228f, 312f);
                    break;
                case UiIcon.Warning:
                    p.Poly(new[] { 12f, 22f, 2f }, new[] { 2.5f, 20.5f, 20.5f });
                    p.Line(12f, 8.5f, 12f, 14f, 2.4f, true);
                    p.Circle(12f, 17.3f, 1.4f, true);
                    break;
                case UiIcon.Map:
                    p.Poly(new[] { 3f, 9f, 9f, 3f }, new[] { 5f, 3f, 19f, 21f });
                    p.Poly(new[] { 10f, 14f, 14f, 10f }, new[] { 3f, 5f, 21f, 19f });
                    p.Poly(new[] { 15f, 21f, 21f, 15f }, new[] { 5f, 3f, 19f, 21f });
                    break;
                case UiIcon.Monitor:
                    p.StrokeRoundRect(2.5f, 3.5f, 19f, 13f, 1.5f, 2f);
                    p.Line(12f, 16.5f, 12f, 20f, 2f);
                    p.Line(7.5f, 20.5f, 16.5f, 20.5f, 2f);
                    break;
                case UiIcon.Sensor:
                    p.Circle(12f, 12f, 3f);
                    p.Arc(12f, 12f, 6.5f, 1.8f, -50f, 50f);
                    p.Arc(12f, 12f, 6.5f, 1.8f, 130f, 230f);
                    p.Arc(12f, 12f, 10f, 1.8f, -45f, 45f);
                    p.Arc(12f, 12f, 10f, 1.8f, 135f, 225f);
                    break;
                case UiIcon.Close:
                    p.Line(6f, 6f, 18f, 18f, 2.4f);
                    p.Line(18f, 6f, 6f, 18f, 2.4f);
                    break;
                case UiIcon.Minimize:
                    p.Line(6f, 17f, 18f, 17f, 2.4f);
                    break;
                case UiIcon.Person:
                    p.Circle(12f, 7.5f, 4f);
                    p.Poly(new[] { 4f, 7f, 17f, 20f }, new[] { 21f, 14f, 14f, 21f });
                    p.Circle(12f, 15.5f, 5f);
                    break;
                case UiIcon.Skull:
                    p.Circle(12f, 10.5f, 7.5f);
                    p.RoundRect(8f, 14f, 8f, 7f, 1.5f);
                    p.Circle(9f, 10.5f, 2.2f, true);
                    p.Circle(15f, 10.5f, 2.2f, true);
                    p.Line(10.5f, 18.5f, 10.5f, 21f, 1.2f, true);
                    p.Line(13.5f, 18.5f, 13.5f, 21f, 1.2f, true);
                    break;
                case UiIcon.Eye:
                    p.Poly(new[] { 2f, 7f, 12f, 17f, 22f, 17f, 12f, 7f }, new[] { 12f, 7f, 5.5f, 7f, 12f, 17f, 18.5f, 17f });
                    p.Circle(12f, 12f, 4f, true);
                    p.Circle(12f, 12f, 2.2f);
                    break;
                case UiIcon.Key:
                    p.Circle(7.5f, 12f, 4.8f);
                    p.Circle(7.5f, 12f, 2f, true);
                    p.Line(11f, 12f, 21f, 12f, 2.4f);
                    p.Line(18f, 12f, 18f, 16f, 2.2f);
                    p.Line(15f, 12f, 15f, 15f, 2.2f);
                    break;
                case UiIcon.Coin:
                    p.Circle(12f, 12f, 9f);
                    p.Circle(12f, 12f, 6.5f, true);
                    p.Circle(12f, 12f, 4.5f);
                    break;
                case UiIcon.Clock:
                    p.StrokeCircle(12f, 12f, 8.5f, 2.2f);
                    p.Line(12f, 12f, 12f, 7f, 2f);
                    p.Line(12f, 12f, 15.5f, 14f, 2f);
                    break;
                case UiIcon.Globe:
                    p.StrokeCircle(12f, 12f, 8.5f, 2f);
                    p.Line(3.5f, 12f, 20.5f, 12f, 1.6f);
                    p.Ellipse(12f, 12f, 3.8f, 8.5f, 1.6f);
                    break;
                case UiIcon.Link:
                    p.StrokeRoundRect(2.5f, 8.5f, 11f, 7f, 3.5f, 2f);
                    p.StrokeRoundRect(10.5f, 8.5f, 11f, 7f, 3.5f, 2f);
                    break;
                case UiIcon.Check:
                    p.Line(5f, 12.5f, 10f, 17.5f, 2.6f);
                    p.Line(10f, 17.5f, 19.5f, 6.5f, 2.6f);
                    break;
                case UiIcon.ChevronRight:
                    p.Line(9f, 5f, 16f, 12f, 2.6f);
                    p.Line(16f, 12f, 9f, 19f, 2.6f);
                    break;
                case UiIcon.ChevronLeft:
                    p.Line(15f, 5f, 8f, 12f, 2.6f);
                    p.Line(8f, 12f, 15f, 19f, 2.6f);
                    break;
                case UiIcon.Infrared:
                    // an eye-like lens with rays: "night vision"
                    p.StrokeCircle(12f, 12f, 4.5f, 2f);
                    p.Circle(12f, 12f, 1.8f);
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4;
                        p.Line(12f + 7f * (float)Math.Cos(a), 12f + 7f * (float)Math.Sin(a), 12f + 9.5f * (float)Math.Cos(a), 12f + 9.5f * (float)Math.Sin(a), 1.8f);
                    }
                    break;
                case UiIcon.Signal:
                    p.RoundRect(3f, 15f, 4f, 6f, 0.8f);
                    p.RoundRect(10f, 10f, 4f, 11f, 0.8f);
                    p.RoundRect(17f, 4f, 4f, 17f, 0.8f);
                    break;
                case UiIcon.Steam:
                    // a generic "game platform" mark: a disc with a linked piston (not the Steam logo)
                    p.StrokeCircle(12f, 12f, 9f, 2f);
                    p.Circle(15f, 9f, 3f);
                    p.Circle(8.5f, 15.5f, 2.2f);
                    p.Line(8.5f, 15.5f, 15f, 9f, 2f);
                    break;
                case UiIcon.Gear:
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4;
                        p.Line(12f + 6f * (float)Math.Cos(a), 12f + 6f * (float)Math.Sin(a), 12f + 9.5f * (float)Math.Cos(a), 12f + 9.5f * (float)Math.Sin(a), 3.2f);
                    }
                    p.Circle(12f, 12f, 7f);
                    p.Circle(12f, 12f, 3f, true);
                    break;
                case UiIcon.Missing:
                    // a dashed outline where something was
                    for (int k = 0; k < 4; k++)
                    {
                        float a = 4f + k * 4.5f;
                        p.Line(a, 4f, a + 2.5f, 4f, 2f);
                        p.Line(a, 20f, a + 2.5f, 20f, 2f);
                        p.Line(4f, a, 4f, a + 2.5f, 2f);
                        p.Line(20f, a, 20f, a + 2.5f, 2f);
                    }
                    p.Line(9f, 9f, 15f, 15f, 2f);
                    p.Line(15f, 9f, 9f, 15f, 2f);
                    break;
                case UiIcon.Moved:
                    p.StrokeRoundRect(3f, 11f, 8f, 8f, 1f, 1.8f);
                    p.RoundRect(14f, 4f, 7f, 7f, 1f);
                    p.Line(8f, 9f, 13f, 5.5f, 2f);
                    p.Poly(new[] { 11f, 15f, 13.5f }, new[] { 4f, 4.5f, 8f });
                    break;
                case UiIcon.Extra:
                    p.RoundRect(3f, 9f, 8f, 11f, 1f);
                    p.StrokeRoundRect(13f, 9f, 8f, 11f, 1f, 1.8f);
                    p.Line(17f, 2.5f, 17f, 7.5f, 2f);
                    p.Line(14.5f, 5f, 19.5f, 5f, 2f);
                    break;
                case UiIcon.Changed:
                    // a drop of paint over a brush stroke
                    p.Circle(12f, 14f, 6f);
                    p.Poly(new[] { 12f, 17.2f, 6.8f }, new[] { 3f, 11f, 11f });
                    p.Circle(12f, 14.5f, 2.5f, true);
                    break;
                case UiIcon.DoorAjar:
                    p.StrokeRoundRect(5f, 3f, 14f, 18.5f, 1f, 1.8f);
                    p.Poly(new[] { 5f, 13f, 13f, 5f }, new[] { 3f, 6f, 18.5f, 21.5f });
                    p.Line(2f, 21.5f, 22f, 21.5f, 2f);
                    break;
                case UiIcon.LampOdd:
                    // a bulb with a crack of rays on one side only
                    p.Circle(10f, 10f, 5.5f);
                    p.Poly(new[] { 7f, 13f, 12f, 8f }, new[] { 12.5f, 12.5f, 17f, 17f });
                    p.Line(8.5f, 19.5f, 11.5f, 19.5f, 1.8f);
                    p.Line(17f, 4f, 20.5f, 2.5f, 1.8f);
                    p.Line(18f, 9f, 22f, 9f, 1.8f);
                    p.Line(17f, 14f, 20.5f, 15.5f, 1.8f);
                    break;
                case UiIcon.CameraFault:
                    // a screen with a broken zigzag
                    p.StrokeRoundRect(2.5f, 4f, 19f, 13f, 1.5f, 1.8f);
                    p.Line(5f, 13f, 9f, 8f, 1.8f);
                    p.Line(9f, 8f, 12f, 12f, 1.8f);
                    p.Line(12f, 12f, 15f, 7f, 1.8f);
                    p.Line(15f, 7f, 19f, 11f, 1.8f);
                    p.Line(8f, 20.5f, 16f, 20.5f, 2f);
                    break;
                case UiIcon.Figure:
                    // a hooded standing figure
                    p.Circle(12f, 5.5f, 3.2f);
                    p.Poly(new[] { 7.5f, 16.5f, 15.5f, 8.5f }, new[] { 9f, 9f, 17f, 17f });
                    p.Line(10f, 16f, 9.5f, 22f, 2.4f);
                    p.Line(14f, 16f, 14.5f, 22f, 2.4f);
                    break;
                case UiIcon.Strange:
                    // a chair upside down, floating over its shadow
                    p.Line(6f, 4f, 6f, 10f, 1.8f);
                    p.Line(15f, 4f, 15f, 10f, 1.8f);
                    p.RoundRect(5f, 10f, 11f, 2.5f, 0.8f);
                    p.Line(15f, 12.5f, 15f, 17f, 1.8f);
                    p.Line(5f, 21.5f, 17f, 21.5f, 1.4f);
                    p.Line(19.5f, 6f, 19.5f, 12f, 1.6f);
                    p.Circle(19.5f, 15f, 1.1f);
                    break;
                case UiIcon.Flag:
                    p.Line(5f, 3f, 5f, 21.5f, 2f);
                    p.Poly(new[] { 6f, 19f, 15f, 19f, 6f }, new[] { 4f, 4f, 8.5f, 13f, 13f });
                    break;
            }
            return r;
        }

        /// <summary>Raster drawing on the 24-unit icon grid.</summary>
        sealed class Pen
        {
            readonly Raster r;
            readonly float s;

            public Pen(Raster r, float scale)
            {
                this.r = r;
                s = scale;
            }

            public void Line(float ax, float ay, float bx, float by, float t, bool cut = false) { r.Line(ax * s, ay * s, bx * s, by * s, t * s, cut); }
            public void Circle(float cx, float cy, float rad, bool cut = false) { r.FillCircle(cx * s, cy * s, rad * s, cut); }
            public void StrokeCircle(float cx, float cy, float rad, float t, bool cut = false) { r.StrokeCircle(cx * s, cy * s, rad * s, t * s, cut); }
            public void Arc(float cx, float cy, float rad, float t, float from, float to) { if (to > from) r.StrokeArc(cx * s, cy * s, rad * s, t * s, from, to); }
            public void RoundRect(float x, float y, float w, float h, float rad, bool cut = false) { r.FillRoundRect(x * s, y * s, w * s, h * s, rad * s, cut); }
            public void StrokeRoundRect(float x, float y, float w, float h, float rad, float t) { r.StrokeRoundRect(x * s, y * s, w * s, h * s, rad * s, t * s); }

            public void Poly(float[] xs, float[] ys, bool cut = false)
            {
                var x = new float[xs.Length];
                var y = new float[ys.Length];
                for (int i = 0; i < xs.Length; i++)
                {
                    x[i] = xs[i] * s;
                    y[i] = ys[i] * s;
                }
                r.FillPolygon(x, y, cut);
            }

            /// <summary>An ellipse outline drawn as short segments.</summary>
            public void Ellipse(float cx, float cy, float rx, float ry, float t)
            {
                const int n = 28;
                for (int i = 0; i < n; i++)
                {
                    double a0 = i * 2 * Math.PI / n, a1 = (i + 1) * 2 * Math.PI / n;
                    Line(cx + rx * (float)Math.Cos(a0), cy + ry * (float)Math.Sin(a0), cx + rx * (float)Math.Cos(a1), cy + ry * (float)Math.Sin(a1), t);
                }
            }
        }
    }
}
