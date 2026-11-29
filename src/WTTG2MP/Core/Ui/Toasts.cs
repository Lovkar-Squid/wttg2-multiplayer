using System;
using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.Ui
{
    public enum ToastKind : byte
    {
        Info = 0,
        Ok = 1,
        Alert = 2,
    }

    /// <summary>A toast as it is drawn this frame.</summary>
    public struct ToastView
    {
        public string Text;
        public ToastKind Kind;
        /// <summary>Opacity 0..1.</summary>
        public float Alpha;
        /// <summary>How far it has slid in, 0 (off screen) .. 1 (in place).</summary>
        public float Slide;
    }

    /// <summary>
    /// The toast stack (host notices of the operator's actions, console notices): newest at the bottom, at most
    /// <see cref="MaxShown"/>, each slides in, stays <see cref="Life"/> seconds and fades out.
    /// </summary>
    public sealed class ToastQueue
    {
        public const int MaxShown = 4;
        public const float Life = 4f, SlideIn = 0.35f, FadeOut = 0.6f;

        struct Item
        {
            public string Text;
            public ToastKind Kind;
            public double At;
        }

        readonly List<Item> items = new List<Item>();

        public int Count { get { return items.Count; } }

        public void Add(string text, ToastKind kind, double now)
        {
            items.Add(new Item { Text = text ?? "", Kind = kind, At = now });
            while (items.Count > MaxShown) items.RemoveAt(0);
        }

        /// <summary>Drops expired toasts and fills <paramref name="into"/> with the visible ones, oldest first.</summary>
        public void Visible(double now, List<ToastView> into)
        {
            into.Clear();
            items.RemoveAll(i => now - i.At >= Life);
            foreach (Item i in items)
            {
                double age = now - i.At;
                into.Add(new ToastView
                {
                    Text = i.Text,
                    Kind = i.Kind,
                    Alpha = UiMotion.Envelope(age, 0.15f, Life, FadeOut),
                    Slide = UiMotion.EaseOutCubic((float)(age / SlideIn)),
                });
            }
        }

        public void Clear() { items.Clear(); }
    }

    /// <summary>The camera overlay's VHS-style time stamp, from the host's game clock.</summary>
    public static class VhsClock
    {
        /// <summary>
        /// "AM 01:42:15": the game clock (hour index as the game counts it) with seconds derived from how far the current game minute has run
        /// (<paramref name="intoMinute"/> real seconds of <paramref name="secondsPerMinute"/>); "--:--:--" without a clock.
        /// </summary>
        public static string Text(bool hasClock, int hour, int minute, double intoMinute, double secondsPerMinute)
        {
            if (!hasClock) return "-- --:--:--";
            int sec = 0;
            if (secondsPerMinute > 0)
                sec = (int)Math.Floor(Math.Max(0, Math.Min(intoMinute, secondsPerMinute - 1e-6)) / secondsPerMinute * 60.0);
            // The game's hour index (TimeKeeper, see WorldState.ClockText): 0-11 are PM, 12-23 AM (the night starts at 10 PM).
            int h = ((hour % 24) + 24) % 24;
            string ampm = h > 11 ? "AM" : "PM";
            int h12 = h % 12;
            if (h12 == 0) h12 = 12;
            return ampm + " " + h12.ToString("00", CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture)
                + ":" + Math.Min(59, sec).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>The camera tag of the overlay: "CAM 03".</summary>
        public static string CamTag(int index)
        {
            return "CAM " + (index + 1).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>A short text cut to <paramref name="max"/> characters with an ellipsis.</summary>
        public static string Ellipsis(string s, int max)
        {
            if (s == null) return "";
            if (max < 2 || s.Length <= max) return s;
            return s.Substring(0, max - 1) + "…";
        }
    }
}
