using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>Which font a text uses (resolved at runtime from what the game has loaded).</summary>
    internal enum FontRole
    {
        /// <summary>Panels, lists, buttons: the game computer's body font (OpenSans) when loaded.</summary>
        Body,
        /// <summary>Window titles, tabs and headers: the game computer's bold face.</summary>
        Os,
        /// <summary>Numbers, addresses, the log's clock: a monospaced face (the game's Andale Mono).</summary>
        Mono,
        /// <summary>The CCTV overlay (REC, camera tag, VHS time, NO SIGNAL): the game's terminal font.</summary>
        Osd,
        /// <summary>Alert banners: the game's condensed display face (Agency FB).</summary>
        Display,
    }

    /// <summary>
    /// The look of every mod screen: colours (Core <see cref="Palette"/>), procedural sprites and textures (Core
    /// <see cref="ProcTex"/> and <see cref="Icons"/>, turned into Unity textures once) and fonts. Fonts come from the user's
    /// own install at runtime: <c>Resources.FindObjectsOfTypeAll&lt;Font&gt;()</c> lists what the game has loaded (its
    /// computer's fonts are there once the apartment is loaded), the monospaced face is an operating system font
    /// (<c>Font.CreateDynamicFontFromOSFont</c>) and Unity's built-in Arial is the last fallback. Nothing is shipped.
    /// </summary>
    internal static class UiTheme
    {
        /// <summary>Preferred game fonts per role, by name (case-insensitive, substring); the first one found wins.</summary>
        static readonly string[] OsPrefer = { "OpenSansBold", "OpenSansSemibold", "OpenSans", "Tahoma", "Verdana", "Segoe", "Arial" };
        static readonly string[] BodyPrefer = { "OpenSansRegular", "OpenSansSemibold", "OpenSans", "Tahoma", "Verdana", "Segoe", "Arial" };
        static readonly string[] MonoPrefer = { "Andale Mono", "Consolas", "Courier", "Lucida Console", "Mono" };
        static readonly string[] OsdPrefer = { "windows_command_prompt", "VCR", "Terminal" };
        static readonly string[] DisplayPrefer = { "AGENCYB", "Agency FB Bold", "Agency" };
        static readonly string[] OsMono = { "Consolas", "Lucida Console", "Courier New" };

        static Font builtin, osMono;
        static readonly Dictionary<FontRole, Font> fonts = new Dictionary<FontRole, Font>();
        static readonly List<KeyValuePair<Text, FontRole>> texts = new List<KeyValuePair<Text, FontRole>>();
        static string fontSummary = "";
        static int lastFontCount = -1;

        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        static readonly Dictionary<UiIcon, Sprite> icons = new Dictionary<UiIcon, Sprite>();
        static readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

        public static string FontSummary { get { return fontSummary; } }
        /// <summary>Every font the game had loaded at the last resolve (names, for the smoke report).</summary>
        public static string LoadedFonts { get; private set; }

        public static Color C(UiColor c) { return new Color(c.R, c.G, c.B, c.A); }
        public static Color C(UiColor c, float alpha) { return new Color(c.R, c.G, c.B, alpha); }

        // ------------------------------------------------------------ fonts

        public static Font FontFor(FontRole role)
        {
            if (fonts.Count == 0) ResolveFonts(true);
            Font f;
            return fonts.TryGetValue(role, out f) && f != null ? f : Builtin;
        }

        static Font Builtin
        {
            get
            {
                if (builtin == null) builtin = Resources.GetBuiltinResource<Font>("Arial.ttf");
                return builtin;
            }
        }

        /// <summary>Registers a text so a later font resolve (a scene with more fonts loaded) updates it.</summary>
        public static void Track(Text t, FontRole role)
        {
            t.font = FontFor(role);
            texts.Add(new KeyValuePair<Text, FontRole>(t, role));
        }

        /// <summary>
        /// Looks at the loaded fonts again (cheap; called on every scene load) and re-applies the roles to every tracked
        /// text when the choice changed.
        /// </summary>
        public static void ResolveFonts(bool force)
        {
            Font[] all = Resources.FindObjectsOfTypeAll<Font>();
            if (!force && all.Length == lastFontCount) return;
            lastFontCount = all.Length;
            var names = new StringBuilder();
            foreach (Font f in all)
            {
                if (f == null || f == osMono) continue;
                if (names.Length > 0) names.Append(", ");
                names.Append(f.name);
                if (!f.dynamic) names.Append(" [static]");
            }
            LoadedFonts = names.ToString();
            if (osMono == null)
            {
                try
                {
                    osMono = Font.CreateDynamicFontFromOSFont(OsMono, 16);
                }
                catch (Exception e)
                {
                    MpLog.Warn("ui: no monospaced system font: " + e.Message);
                }
            }
            Font os = Pick(all, OsPrefer) ?? Builtin;
            Font body = Pick(all, BodyPrefer) ?? Builtin;
            Font mono = Pick(all, MonoPrefer) ?? osMono ?? Builtin;
            Font osd = Pick(all, OsdPrefer) ?? mono;
            Font display = Pick(all, DisplayPrefer) ?? os;
            bool changed = !Same(FontRole.Os, os) || !Same(FontRole.Body, body) || !Same(FontRole.Mono, mono) || !Same(FontRole.Osd, osd) || !Same(FontRole.Display, display);
            fonts[FontRole.Os] = os;
            fonts[FontRole.Body] = body;
            fonts[FontRole.Mono] = mono;
            fonts[FontRole.Osd] = osd;
            fonts[FontRole.Display] = display;
            string summary = "os '" + os.name + "', body '" + body.name + "', mono '" + mono.name + "', osd '" + osd.name + "', display '" + display.name + "'";
            if (changed || summary != fontSummary)
            {
                fontSummary = summary;
                MpLog.Info("ui fonts: " + summary + " (from " + all.Length + " loaded: " + LoadedFonts + ")");
            }
            if (!changed) return;
            texts.RemoveAll(kv => kv.Key == null);
            foreach (KeyValuePair<Text, FontRole> kv in texts) kv.Key.font = fonts[kv.Value];
        }

        static bool Same(FontRole r, Font f)
        {
            Font o;
            return fonts.TryGetValue(r, out o) && o == f;
        }

        /// <summary>The first preferred name that a loaded dynamic font has (exact name first, then a part of the name).</summary>
        static Font Pick(Font[] all, string[] prefer)
        {
            foreach (string p in prefer)
            {
                foreach (Font f in all)
                    if (f != null && f.dynamic && f != osMono && string.Equals(f.name, p, StringComparison.OrdinalIgnoreCase)) return f;
                foreach (Font f in all)
                    if (f != null && f.dynamic && f != osMono && f.name.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0) return f;
            }
            return null;
        }

        // ------------------------------------------------------------ textures and sprites

        static Texture2D Tex(Raster r, bool mips, TextureWrapMode wrap, FilterMode filter)
        {
            var t = new Texture2D(r.Width, r.Height, TextureFormat.RGBA32, mips) { wrapMode = wrap, filterMode = filter, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[r.Width * r.Height];
            byte[] a = r.ToBytes();
            // Raster row 0 is the top; Unity's row 0 is the bottom.
            for (int y = 0; y < r.Height; y++)
                for (int x = 0; x < r.Width; x++)
                    px[(r.Height - 1 - y) * r.Width + x] = new Color32(255, 255, 255, a[y * r.Width + x]);
            t.SetPixels32(px);
            t.Apply(mips, true);
            owned.Add(t);
            return t;
        }

        static Sprite Sliced(string key, Raster r, int border)
        {
            Sprite s;
            if (sprites.TryGetValue(key, out s) && s != null) return s;
            Texture2D t = Tex(r, false, TextureWrapMode.Clamp, FilterMode.Bilinear);
            s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            s.hideFlags = HideFlags.HideAndDontSave;
            owned.Add(s);
            sprites[key] = s;
            return s;
        }

        /// <summary>A rounded panel, nine-sliced (radius in UI units).</summary>
        public static Sprite Panel(int radius)
        {
            int size = Math.Max(8, radius * 2 + 4);
            return Sliced("panel" + radius, ProcTex.RoundedPanel(size, radius), ProcTex.SliceBorder(radius));
        }

        /// <summary>The outline of <see cref="Panel"/>.</summary>
        public static Sprite Outline(int radius, float thickness)
        {
            int size = Math.Max(8, radius * 2 + 4);
            return Sliced("outline" + radius + "_" + thickness, ProcTex.RoundedOutline(size, radius, thickness), ProcTex.SliceBorder(radius));
        }

        /// <summary>A soft glow, nine-sliced, for selections and alerts.</summary>
        public static Sprite Glow()
        {
            return Sliced("glow", ProcTex.Glow(64, 22f, 6f), 30);
        }

        /// <summary>A plain white square (nine-sliced, so it stretches to anything).</summary>
        public static Sprite White { get { return Sliced("white", ProcTex.RoundedPanel(8, 0f), 2); } }

        public static Sprite Circle
        {
            get
            {
                Sprite s;
                if (sprites.TryGetValue("circle", out s) && s != null) return s;
                var r = new Raster(32, 32);
                r.FillCircle(16f, 16f, 15f);
                return Sliced("circle", r, 0);
            }
        }

        /// <summary>A viewfinder corner (top-left; rotate the image for the other corners).</summary>
        public static Sprite Bracket { get { return Sliced("bracket", ProcTex.Bracket(32, 3f), 0); } }

        public static Sprite Icon(UiIcon icon)
        {
            Sprite s;
            if (icons.TryGetValue(icon, out s) && s != null) return s;
            Texture2D t = Tex(Icons.Draw(icon, 48), true, TextureWrapMode.Clamp, FilterMode.Trilinear);
            s = Sprite.Create(t, new Rect(0, 0, 48, 48), new Vector2(0.5f, 0.5f), 100f);
            s.hideFlags = HideFlags.HideAndDontSave;
            owned.Add(s);
            icons[icon] = s;
            return s;
        }

        static Texture2D scanlines, noise, vignette, shine;

        /// <summary>CRT scanlines, one period of 3 pixels, tiled (RawImage uvRect).</summary>
        public static Texture2D Scanlines { get { return scanlines ?? (scanlines = Tex(ProcTex.Scanlines(3, 1.2f), false, TextureWrapMode.Repeat, FilterMode.Bilinear)); } }

        /// <summary>Film grain, tiled and scrolled.</summary>
        public static Texture2D Noise { get { return noise ?? (noise = NoiseTex()); } }

        public static Texture2D Vignette { get { return vignette ?? (vignette = Tex(ProcTex.Vignette(128, 1f), false, TextureWrapMode.Clamp, FilterMode.Bilinear)); } }

        /// <summary>A vertical light-to-clear gradient: the glass "shine" at the top of panels.</summary>
        public static Texture2D Shine { get { return shine ?? (shine = Tex(ProcTex.VerticalGradient(32, 1f, 0f), false, TextureWrapMode.Clamp, FilterMode.Bilinear)); } }

        /// <summary>Grain as grey values (not alpha): black-to-white noise, opaque, tinted and faded by the RawImage colour.</summary>
        static Texture2D NoiseTex()
        {
            Raster r = ProcTex.Noise(128, 20261011);
            var t = new Texture2D(r.Width, r.Height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[r.A.Length];
            byte[] b = r.ToBytes();
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(b[i], b[i], b[i], 255);
            t.SetPixels32(px);
            t.Apply(false, true);
            owned.Add(t);
            return t;
        }
    }
}
