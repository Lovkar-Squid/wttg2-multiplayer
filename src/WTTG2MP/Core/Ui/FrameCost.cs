using System;
using System.Collections.Generic;

namespace WTTG2MP.Core.Ui
{
    /// <summary>
    /// What the console UI costs a frame, from frame rates measured with it shown and hidden (smoke ui). A share of the frame
    /// grows with the frame rate for the same work (a fixed cost is a larger part of a shorter frame), and the smoke runs
    /// two games on one GPU with vsync off at 160-220 fps, where 10 % is less than half a millisecond and the same build
    /// measured 0.2-1.2 ms from run to run. So the cost is counted in milliseconds per frame, as the median of alternating
    /// shown/hidden pairs, against a budget of 10 % of a 60 fps frame (camera fixes, 11 Oct 2026).
    /// </summary>
    public static class FrameCost
    {
        /// <summary>10 % of a frame at 60 fps.</summary>
        public const double BudgetMs = 1000.0 / 60.0 * 0.1;

        /// <summary>The milliseconds a frame takes longer with the UI shown (negative when the hidden run was slower).</summary>
        public static double MsPerFrame(double shownFps, double hiddenFps)
        {
            if (shownFps <= 0 || hiddenFps <= 0) return double.PositiveInfinity;
            return 1000.0 / shownFps - 1000.0 / hiddenFps;
        }

        public static double Median(IList<double> values)
        {
            if (values == null || values.Count == 0) throw new ArgumentException("no values");
            var v = new List<double>(values);
            v.Sort();
            int n = v.Count;
            return n % 2 == 1 ? v[n / 2] : (v[n / 2 - 1] + v[n / 2]) / 2.0;
        }
    }
}
