using System;
using System.Globalization;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Ui
{
    /// <summary>An RGBA colour with components 0..1 (the game side converts it to UnityEngine.Color).</summary>
    public struct UiColor
    {
        public float R, G, B, A;

        public UiColor(float r, float g, float b, float a = 1f)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        /// <summary>"#RRGGBB" or "#RRGGBBAA".</summary>
        public static UiColor Hex(string hex)
        {
            string h = hex.TrimStart('#');
            if (h.Length != 6 && h.Length != 8) throw new FormatException("colour must be #RRGGBB or #RRGGBBAA: " + hex);
            Func<int, float> c = i => int.Parse(h.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f;
            return new UiColor(c(0), c(2), c(4), h.Length == 8 ? c(6) : 1f);
        }

        public UiColor WithAlpha(float a) { return new UiColor(R, G, B, a); }

        public static UiColor Lerp(UiColor a, UiColor b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return new UiColor(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
        }

        /// <summary>This colour (with its alpha) composited over an opaque <paramref name="below"/>.</summary>
        public UiColor Over(UiColor below)
        {
            return new UiColor(R * A + below.R * (1f - A), G * A + below.G * (1f - A), B * A + below.B * (1f - A), 1f);
        }

        /// <summary>WCAG relative luminance of the (opaque) colour.</summary>
        public float Luminance()
        {
            Func<float, double> lin = c => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            return (float)(0.2126 * lin(R) + 0.7152 * lin(G) + 0.0722 * lin(B));
        }

        /// <summary>WCAG contrast ratio of two opaque colours (1..21).</summary>
        public static float Contrast(UiColor a, UiColor b)
        {
            float la = a.Luminance(), lb = b.Luminance();
            return (Math.Max(la, lb) + 0.05f) / (Math.Min(la, lb) + 0.05f);
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:0.00},{1:0.00},{2:0.00},{3:0.00})", R, G, B, A);
        }
    }

    /// <summary>
    /// The mod's colours: a dark-glass security dashboard with cyan accents, CRT/VHS whites and the alert colours. The
    /// panels are translucent over the camera picture, so text colours are chosen (and unit-tested) to stay readable over
    /// both a black and a white scene behind the glass.
    /// </summary>
    public static class Palette
    {
        public static readonly UiColor Glass = UiColor.Hex("#081018D9");       // panel body
        public static readonly UiColor GlassDeep = UiColor.Hex("#05090EEB");   // headers, inputs, the lobby window
        public static readonly UiColor GlassLight = UiColor.Hex("#16283580");  // rows, hovered rows
        public static readonly UiColor Edge = UiColor.Hex("#36D6F566");        // panel outline
        public static readonly UiColor Accent = UiColor.Hex("#36D6F5");        // cyan
        public static readonly UiColor AccentDim = UiColor.Hex("#1B6F83");
        public static readonly UiColor Text = UiColor.Hex("#E6F1F5");
        public static readonly UiColor TextDim = UiColor.Hex("#9DB3BF");
        public static readonly UiColor TextFaint = UiColor.Hex("#7D919E");
        public static readonly UiColor TextOnAccent = UiColor.Hex("#04161C"); // text on a solid Accent face (the selected deck row)
        public static readonly UiColor Danger = UiColor.Hex("#FF6B63");
        public static readonly UiColor Warn = UiColor.Hex("#FFB547");
        public static readonly UiColor Caution = UiColor.Hex("#FFE45C");
        public static readonly UiColor Ok = UiColor.Hex("#5CFFA3");
        public static readonly UiColor Infrared = UiColor.Hex("#7CFF8A");
        public static readonly UiColor Rec = UiColor.Hex("#FF2E2E");
        public static readonly UiColor Osd = UiColor.Hex("#F4F1E6");           // VHS on-screen text
        public static readonly UiColor Shadow = UiColor.Hex("#000000B3");
        public static readonly UiColor ButtonFace = UiColor.Hex("#12303ACC");
        public static readonly UiColor ButtonDanger = UiColor.Hex("#4A1414D9");
        public static readonly UiColor Disabled = UiColor.Hex("#2A3238B3");
        // An OS window (the lobby) is opaque: the game blends in linear colour space, where even 97 % of a dark colour lets
        // a bright scene show through as about 20 % grey (review ui M-2).
        public static readonly UiColor Window = UiColor.Hex("#060B10FF");      // an OS window body
        public static readonly UiColor WindowTitle = UiColor.Hex("#0F2633FF"); // the OS window title bar
        public static readonly UiColor Backdrop = UiColor.Hex("#000000A0");
        public static readonly UiColor Surround = UiColor.Hex("#030609F5");    // around the console's camera picture    // dims the console behind an open window
        public static readonly UiColor Selected = UiColor.Hex("#FFD84A");       // the camera on the big screen

        /// <summary>The trace countdown by urgency (PcCountdown.Level): calm, 60 s, 30 s, 10 s.</summary>
        public static UiColor Level(int level)
        {
            switch (level)
            {
                case 0: return Ok;
                case 1: return Caution;
                case 2: return Warn;
                default: return Danger;
            }
        }

        /// <summary>The map marker colour of each kind (the hacker cyan, threats in their own warm colours).</summary>
        public static UiColor Marker(MarkerKind k)
        {
            switch (k)
            {
                case MarkerKind.Hacker: return Accent;
                case MarkerKind.Sensor: return UiColor.Hex("#F2F2F2");
                case MarkerKind.Hitman: return UiColor.Hex("#FF3B30");
                case MarkerKind.Police: return UiColor.Hex("#5B86FF");
                case MarkerKind.Cult: return UiColor.Hex("#D45BFF");
                case MarkerKind.DollMaker: return UiColor.Hex("#FF9A26");
                case MarkerKind.Breather: return UiColor.Hex("#FFE633");
                default: return Text;
            }
        }

        /// <summary>The single letter on a map marker.</summary>
        public static string MarkerLetter(MarkerKind k)
        {
            switch (k)
            {
                case MarkerKind.Hacker: return "H";
                case MarkerKind.Sensor: return "s";
                case MarkerKind.Hitman: return "!";
                case MarkerKind.Police: return "P";
                case MarkerKind.Cult: return "C";
                case MarkerKind.DollMaker: return "D";
                case MarkerKind.Breather: return "B";
                default: return "?";
            }
        }

        /// <summary>The map's area fills by lane (dark, slightly tinted, translucent).</summary>
        public static UiColor Area(MapLane lane, int floor)
        {
            if (lane == MapLane.Full) return UiColor.Hex("#1A2230F2");
            if (floor == 0) return UiColor.Hex("#2A2119EB");
            if (lane == MapLane.Outside) return UiColor.Hex("#14291FEB");
            if (lane == MapLane.Rooms) return UiColor.Hex("#2B2A22EB");
            return UiColor.Hex("#17263AEB");
        }
    }
}
