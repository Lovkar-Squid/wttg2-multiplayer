using System;
using System.Collections.Generic;
using WTTG2MP.Core.Config;

namespace WTTG2MP.Core.State
{
    /// <summary>What a camera shows.</summary>
    public enum FeedSignal : byte
    {
        /// <summary>The normal picture.</summary>
        Live = 0,
        /// <summary>Powered but dark: the infrared night-vision picture (decisions R40).</summary>
        Infrared = 1,
        /// <summary>No power (blackout on the breaker the camera hangs on).</summary>
        NoSignal = 2,
    }

    /// <summary>
    /// One camera's darkness, measured from a small normal render of its view (mean brightness 0..1, survey smoke numbers:
    /// lit rooms and corridors 0.15-0.4, the dim stairwell and the night alley 0.05-0.07, the main room with its lights off
    /// 0.035). A camera is dark below an absolute floor, or far below the brightest it has been (its lit baseline, so a room
    /// whose lights go off turns dark even if a window keeps it at 0.09); it is light again above both upper marks. A change
    /// holds at least <see cref="HoldSeconds"/>, so a flickering light does not flip the picture back and forth.
    /// </summary>
    public sealed class CameraSignal
    {
        public const float AbsDark = 0.072f;
        public const float AbsLight = 0.095f;
        /// <summary>Dark below this share of the baseline (only once the baseline is a lit picture).</summary>
        public const float RelDark = 0.4f;
        public const float RelLight = 0.55f;
        /// <summary>A baseline below this is a camera that was never lit; the relative rule does not apply.</summary>
        public const float LitBaseline = 0.15f;
        public const double HoldSeconds = 1.5;

        bool dark;
        double changedAt = double.MinValue;

        public bool Dark { get { return dark; } }
        public bool Measured { get; private set; }
        public float LastMean { get; private set; }
        /// <summary>The brightest mean measured so far.</summary>
        public float Baseline { get; private set; }

        /// <summary>Dark by this measurement alone (no hysteresis).</summary>
        public static bool LooksDark(float mean, float baseline)
        {
            return mean < AbsDark || (baseline >= LitBaseline && mean < RelDark * baseline);
        }

        /// <summary>Light by this measurement alone (no hysteresis).</summary>
        public static bool LooksLight(float mean, float baseline)
        {
            return mean > AbsLight && !(baseline >= LitBaseline && mean < RelLight * baseline);
        }

        /// <summary>Feeds a measurement; true when the dark/light state changed.</summary>
        public bool Measure(float mean, double now)
        {
            LastMean = mean;
            Measured = true;
            if (mean > Baseline) Baseline = mean;
            bool want = dark ? !LooksLight(mean, Baseline) : LooksDark(mean, Baseline);
            if (want == dark || now - changedAt < HoldSeconds) return false;
            dark = want;
            changedAt = now;
            return true;
        }

        public FeedSignal Evaluate(bool powered)
        {
            return !powered ? FeedSignal.NoSignal : dark ? FeedSignal.Infrared : FeedSignal.Live;
        }

        public void Reset()
        {
            dark = false;
            Measured = false;
            LastMean = 0f;
            Baseline = 0f;
            changedAt = double.MinValue;
        }
    }

    /// <summary>
    /// The camera console's view-model (no drawing): the cameras grouped into pages of at most nine (keys 1-9 pick on the
    /// visible page), the selected camera (the big view), which thumbnail to refresh next (round robin over the visible
    /// page only, the selected one excluded: it is live in the big view) and which camera's darkness to measure next,
    /// and every camera's signal from its power and its darkness.
    /// </summary>
    public sealed class CameraBoard
    {
        readonly List<AnchorSpec> cams;
        readonly List<string> pageNames = new List<string>();
        readonly List<List<int>> pages = new List<List<int>>();
        readonly int[] pageOf;
        readonly CameraSignal[] signals;
        int page;
        int nextThumb;
        int nextProbe;

        public CameraBoard(IList<AnchorSpec> cameras)
        {
            cams = new List<AnchorSpec>(cameras ?? new AnchorSpec[0]);
            pageOf = new int[cams.Count];
            signals = new CameraSignal[cams.Count];
            var byName = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < cams.Count; i++)
            {
                signals[i] = new CameraSignal();
                string name = string.IsNullOrEmpty(cams[i].Page) ? AnchorFile.DefaultPage : cams[i].Page;
                int p;
                // A page that is full continues on a new page "Name 2", "Name 3".
                for (int n = 1; ; n++)
                {
                    string key = n == 1 ? name : name + " " + n;
                    if (!byName.TryGetValue(key, out p))
                    {
                        p = pages.Count;
                        byName[key] = p;
                        pageNames.Add(key);
                        pages.Add(new List<int>());
                    }
                    if (pages[p].Count < AnchorFile.PageSize) break;
                }
                pages[p].Add(i);
                pageOf[i] = p;
            }
        }

        public int Count { get { return cams.Count; } }
        public IList<AnchorSpec> Cameras { get { return cams; } }
        public int Selected { get; private set; }
        public int Page { get { return page; } }
        public int PageCount { get { return pages.Count; } }
        public string PageName(int p) { return p >= 0 && p < pageNames.Count ? pageNames[p] : ""; }
        public IList<int> PageCameras(int p) { return p >= 0 && p < pages.Count ? pages[p] : (IList<int>)new int[0]; }
        public IList<int> Visible { get { return PageCameras(page); } }
        public int PageOf(int cam) { return cam >= 0 && cam < pageOf.Length ? pageOf[cam] : -1; }
        public int SlotOf(int cam) { return cam >= 0 && cam < pageOf.Length ? pages[pageOf[cam]].IndexOf(cam) : -1; }
        public CameraSignal Signal(int cam) { return signals[cam]; }

        /// <summary>Selects a camera for the big view and shows its page.</summary>
        public bool Select(int cam)
        {
            if (cam < 0 || cam >= cams.Count) return false;
            Selected = cam;
            page = pageOf[cam];
            return true;
        }

        /// <summary>Shows a page (wraps around); the selection stays.</summary>
        public void ShowPage(int p)
        {
            if (pages.Count == 0) return;
            page = ((p % pages.Count) + pages.Count) % pages.Count;
            nextThumb = 0;
        }

        /// <summary>The camera behind number key <paramref name="key"/> (0 = key 1) on the visible page, -1 when none.</summary>
        public int CameraForKey(int key)
        {
            IList<int> v = Visible;
            return key >= 0 && key < v.Count ? v[key] : -1;
        }

        /// <summary>Whether a camera has power: breaker cameras lose it in a blackout.</summary>
        public bool Powered(int cam, bool breakerOn)
        {
            return breakerOn || cams[cam].PowerOrBuilding != CameraPower.Breaker;
        }

        public FeedSignal SignalOf(int cam, bool breakerOn)
        {
            return signals[cam].Evaluate(Powered(cam, breakerOn));
        }

        /// <summary>
        /// The next thumbnail to refresh: round robin over the visible page, skipping the selected camera and cameras
        /// without power (they show "no signal"); -1 when there is nothing to render.
        /// </summary>
        public int NextThumbnail(bool breakerOn)
        {
            IList<int> v = Visible;
            for (int tries = 0; tries < v.Count; tries++)
            {
                int cam = v[nextThumb % v.Count];
                nextThumb = (nextThumb + 1) % v.Count;
                if (cam == Selected || !Powered(cam, breakerOn)) continue;
                return cam;
            }
            return -1;
        }

        /// <summary>The next camera whose darkness is measured: the selected one every other time, else the visible page.</summary>
        public int NextProbe(bool breakerOn)
        {
            IList<int> v = Visible;
            int n = v.Count + 1;
            for (int tries = 0; tries < n * 2; tries++)
            {
                int k = nextProbe;
                nextProbe = (nextProbe + 1) % (n * 2);
                int cam = k % 2 == 0 || v.Count == 0 ? Selected : v[(k / 2) % v.Count];
                if (cam < 0 || cam >= cams.Count || !Powered(cam, breakerOn)) continue;
                return cam;
            }
            return -1;
        }

        public void ResetSignals()
        {
            foreach (CameraSignal s in signals) s.Reset();
        }
    }

    /// <summary>A fixed rate (events per second) on a clock, without bursts after a pause.</summary>
    public sealed class RateGate
    {
        double next = double.MinValue;

        public RateGate(float perSecond) { PerSecond = perSecond; }

        public float PerSecond { get; set; }

        /// <summary>True at most <see cref="PerSecond"/> times a second.</summary>
        public bool Due(double now)
        {
            if (PerSecond <= 0f || now < next) return false;
            double step = 1.0 / PerSecond;
            next = now - next > step * 2 ? now + step : next + step;
            return true;
        }
    }

    /// <summary>Render texture memory of the thumbnails: a slot per visible camera, shrunk to fit a cap.</summary>
    public static class FeedBudget
    {
        /// <summary>Colour (ARGB32) plus a 32-bit depth buffer per pixel (a conservative upper bound).</summary>
        public const int BytesPerPixel = 8;
        public const int MinWidth = 64, MinHeight = 36;

        public static long Bytes(int slots, int width, int height)
        {
            return (long)slots * width * height * BytesPerPixel;
        }

        /// <summary>The largest size not above <paramref name="width"/> x <paramref name="height"/> (same aspect, a multiple of 16
        /// wide) whose <paramref name="slots"/> textures fit <paramref name="capBytes"/>; never below 64x36.</summary>
        public static void Fit(long capBytes, int slots, int width, int height, out int w, out int h)
        {
            w = width;
            h = height;
            if (slots <= 0 || Bytes(slots, w, h) <= capBytes) return;
            double scale = Math.Sqrt((double)capBytes / Bytes(slots, width, height));
            w = Math.Max(MinWidth, (int)(width * scale) / 16 * 16);
            h = Math.Max(MinHeight, (int)Math.Round(w * (double)height / width));
            while (w > MinWidth && Bytes(slots, w, h) > capBytes)
            {
                w -= 16;
                h = Math.Max(MinHeight, (int)Math.Round(w * (double)height / width));
            }
        }
    }
}
