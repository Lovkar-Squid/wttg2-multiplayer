using System;
using System.Globalization;

namespace WTTG2MP.Core.Ui
{
    /// <summary>A rectangle in canvas units, origin top left, y down.</summary>
    public struct UiRect
    {
        public float X, Y, W, H;

        public UiRect(float x, float y, float w, float h)
        {
            X = x;
            Y = y;
            W = w;
            H = h;
        }

        public float Right { get { return X + W; } }
        public float Bottom { get { return Y + H; } }
        public float CenterX { get { return X + W * 0.5f; } }

        public bool Overlaps(UiRect o)
        {
            return X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
        }

        public bool Inside(float w, float h)
        {
            return X >= 0 && Y >= 0 && Right <= w + 0.01f && Bottom <= h + 0.01f && W > 0 && H > 0;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "[{0:0},{1:0} {2:0}x{3:0}]", X, Y, W, H);
        }
    }

    /// <summary>
    /// The smallest text sizes of the mod's screens, in canvas units. Every text goes through one factory (Game
    /// <c>Ui.Text</c>) that raises a smaller size to these floors, so a label stays legible at 1280x720, where the canvas
    /// scale is 0.8 (review ui M-1): 12 units are 9.6 px, 11 units of a monospaced face (wider glyphs) 8.8 px.
    /// </summary>
    public static class TextSize
    {
        public const int Min = 12;
        public const int MinMono = 11;
        /// <summary>The smallest legible size in screen pixels the floors are checked against at 1280x720.</summary>
        public const float MinPixels720 = 8.8f;

        /// <summary>The size a text is drawn at: at least the floor of its face.</summary>
        public static int Floor(int size, bool mono)
        {
            return Math.Max(size, mono ? MinMono : Min);
        }

        /// <summary>Screen pixels of <paramref name="units"/> canvas units on a screen of the given size.</summary>
        public static float Pixels(float units, int screenW, int screenH)
        {
            float w, h, scale;
            ConsoleLayout.CanvasSize(screenW, screenH, out w, out h, out scale);
            return units * scale;
        }
    }

    /// <summary>
    /// Where everything of the operator console goes, in canvas units. The canvas is scaled from a 1600x900 reference so
    /// that the whole reference always fits ("shrink"): at 16:9 (720p, 1080p, 4K) the canvas is exactly 1600x900; a wider
    /// screen gets a wider canvas, a taller one a taller canvas. The camera picture is the game's main camera behind the UI;
    /// the "view" rectangle is the part not covered by panels, where the CCTV overlay (REC, camera, time) sits, and inside it
    /// the "picture" shows the selected camera's whole 16:9 frame, the same frame as its feed (review anomalies M-2).
    /// </summary>
    public sealed class ConsoleLayout
    {
        public const float RefWidth = 1600f, RefHeight = 900f;
        public const float Margin = 10f, Gap = 8f;
        public const float TopBarHeight = 44f;
        public const float LeftWidth = 360f, RightWidth = 372f;
        public const float ThumbWidth = 160f, ThumbHeight = 90f;
        public const float ThumbLabel = 20f, TabsHeight = 28f;
        public const int MaxThumbs = 9;
        /// <summary>The camera frame's aspect (the feeds render 16:9).</summary>
        public const float PictureAspect = 16f / 9f;
        /// <summary>The OSD's lines (REC, camera tag and name, time) above the picture.</summary>
        public const float OsdBand = 70f;

        public float Width { get; private set; }
        public float Height { get; private set; }
        public UiRect TopBar { get; private set; }
        public UiRect Left { get; private set; }
        public UiRect Right { get; private set; }
        public UiRect View { get; private set; }
        /// <summary>The selected camera's whole frame (16:9) inside the view: below the OSD, above the REPORT button.</summary>
        public UiRect Picture { get; private set; }
        public UiRect PageTabs { get; private set; }
        public UiRect Strip { get; private set; }
        public UiRect Banner { get; private set; }
        public UiRect KillBanner { get; private set; }
        /// <summary>Operator + anomalies: the report card (over the bottom of the view, never over the panels).</summary>
        public UiRect ReportCard { get; private set; }
        /// <summary>The REPORT button in the view's bottom-right corner.</summary>
        public UiRect ReportButton { get; private set; }
        /// <summary>The "SIGNAL INTEGRITY" meter and the second REPORT button in the top bar.</summary>
        public UiRect Meter { get; private set; }
        public UiRect TopReport { get; private set; }
        public float ThumbW { get; private set; }
        public float ThumbH { get; private set; }

        /// <summary>The canvas size for a screen, with the reference fitted inside ("shrink" match).</summary>
        public static void CanvasSize(int screenW, int screenH, out float w, out float h, out float scale)
        {
            if (screenW <= 0 || screenH <= 0) throw new ArgumentException("screen size must be positive");
            scale = Math.Min(screenW / RefWidth, screenH / RefHeight);
            w = screenW / scale;
            h = screenH / scale;
        }

        public static ConsoleLayout For(float w, float h)
        {
            var l = new ConsoleLayout();
            l.Compute(w, h);
            return l;
        }

        void Compute(float w, float h)
        {
            if (w < 800f || h < 450f) throw new ArgumentException("the console needs a canvas of at least 800x450");
            Width = w;
            Height = h;
            // Thumbnails: up to nine across the bottom; shrink them (16:9 kept) when nine do not fit.
            float tw = Math.Min(ThumbWidth, (w - 2 * Margin - (MaxThumbs - 1) * Gap) / MaxThumbs);
            ThumbW = (float)Math.Floor(tw);
            ThumbH = (float)Math.Floor(ThumbW * 9f / 16f);
            float stripH = ThumbH + ThumbLabel;
            float stripY = h - Margin - stripH;
            Strip = new UiRect(Margin, stripY, w - 2 * Margin, stripH);
            PageTabs = new UiRect(Margin, stripY - Gap - TabsHeight, w - 2 * Margin, TabsHeight);
            TopBar = new UiRect(0f, 0f, w, TopBarHeight);

            // Side panels: fixed widths, narrower on a canvas too narrow for both plus a 600-unit view.
            float lw = LeftWidth, rw = RightWidth;
            float need = lw + rw + 600f + 4 * Margin;
            if (w < need)
            {
                float k = Math.Max(0.6f, (w - 600f - 4 * Margin) / (lw + rw));
                lw = (float)Math.Floor(lw * k);
                rw = (float)Math.Floor(rw * k);
            }
            float top = TopBarHeight + Margin;
            float bottom = PageTabs.Y - Margin;
            Left = new UiRect(Margin, top, lw, bottom - top);
            Right = new UiRect(w - Margin - rw, top, rw, bottom - top);
            View = new UiRect(Left.Right + Margin, top, Right.X - Margin - (Left.Right + Margin), bottom - top);
            ReportButton = new UiRect(View.Right - 18f - 150f, View.Bottom - 18f - 34f, 150f, 34f);
            float cw = Math.Min(620f, View.W - 2 * Margin), ch = Math.Min(230f, View.H - 140f);
            ReportCard = new UiRect(View.CenterX - cw * 0.5f, ReportButton.Y - 10f - ch, cw, ch);
            float pTop = View.Y + OsdBand, pBottom = ReportButton.Y - Margin;
            float pw = Math.Min(View.W, (pBottom - pTop) * PictureAspect), ph = pw / PictureAspect;
            Picture = new UiRect(View.CenterX - pw * 0.5f, pTop + (pBottom - pTop - ph) * 0.5f, pw, ph);
            float bw = Math.Min(640f, View.W - 2 * Margin);
            Banner = new UiRect(View.CenterX - bw * 0.5f, Picture.Y + 14f, bw, 44f); // at the top of the picture, below the OSD
            float kw = Math.Min(820f, View.W - 2 * Margin);
            KillBanner = new UiRect(View.CenterX - kw * 0.5f, Banner.Bottom + 16f, kw, 74f);
            Meter = new UiRect(Math.Max(600f, w * 0.5f - 230f), 8f, 260f, 28f);
            TopReport = new UiRect(Meter.Right + 12f, 7f, 118f, 30f);
        }

        /// <summary>The <paramref name="k"/>-th thumbnail of the strip (0-based, picture only; the label sits below it).</summary>
        public UiRect Thumb(int k)
        {
            if (k < 0 || k >= MaxThumbs) throw new ArgumentOutOfRangeException("k");
            return new UiRect(Strip.X + k * (ThumbW + Gap), Strip.Y, ThumbW, ThumbH);
        }

        /// <summary>The picture in viewport units of the screen (0..1, origin bottom left, as a Unity camera rect).</summary>
        public void PictureViewport(out float x, out float y, out float w, out float h)
        {
            x = Picture.X / Width;
            w = Picture.W / Width;
            h = Picture.H / Height;
            y = 1f - Picture.Bottom / Height;
        }

        /// <summary>The label line under thumbnail <paramref name="k"/>.</summary>
        public UiRect ThumbLabelRect(int k)
        {
            UiRect t = Thumb(k);
            return new UiRect(t.X, t.Bottom, t.W, ThumbLabel);
        }
    }

    /// <summary>
    /// The main camera's frustum for the console (review anomalies M-2): the camera keeps rendering the whole screen, but its
    /// projection is shifted and widened so that its own frame (vertical field of view, 16:9) lands exactly in the picture
    /// rectangle. Extents are at distance 1 (left, right, bottom, top), for an off-centre perspective matrix.
    /// </summary>
    public static class PictureFrustum
    {
        public static void Extents(double fovDeg, double aspect, double px, double py, double pw, double ph,
            out double left, out double right, out double bottom, out double top)
        {
            if (pw <= 0 || ph <= 0) throw new ArgumentException("the picture needs a size");
            double ty = Math.Tan(fovDeg * Math.PI / 360.0), tx = ty * aspect;
            // the screen's edge s (0..1) in the frame's own coordinates (-1..1 across the picture)
            left = tx * ((0 - px) / pw * 2 - 1);
            right = tx * ((1 - px) / pw * 2 - 1);
            bottom = ty * ((0 - py) / ph * 2 - 1);
            top = ty * ((1 - py) / ph * 2 - 1);
        }
    }
}
