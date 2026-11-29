using System.Collections.Generic;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>The host's answer to one report.</summary>
    public struct ReportVerdict
    {
        public ReportOutcome Outcome;
        /// <summary>The anomaly the report found (Correct, Confirmed, Already), else null.</summary>
        public ActiveAnomaly Match;
        /// <summary>The lock's remaining seconds (a new lock after Wrong with switch 1 on, the rest after Locked).</summary>
        public float LockSeconds;
    }

    /// <summary>
    /// Checks a report against the active anomalies (plan "Report", decisions R51, R54). A report names a camera and an area;
    /// it is correct when an active, acknowledged, unreported anomaly of that type is in that area or seen by that camera (a
    /// camera fault: on that camera; a figure: where it stands, from whichever camera). Order: variant off, not live, an
    /// unknown type or area, the lock (refused with the remaining time, the lock is not extended), a report right after
    /// another one, then the match. With switch 1 on a wrong report locks reporting for 30 s; with it off the caller adds a
    /// false-alarm weight instead.
    /// </summary>
    public sealed class ReportValidator
    {
        /// <summary>Two reports closer than this: the second is "busy" (the guest keeps one in flight anyway).</summary>
        public const double BusySeconds = 1.0;

        double lockUntil = double.MinValue;
        double lastReport = double.MinValue;

        public double LockUntil { get { return lockUntil; } }

        public float LockLeft(double now)
        {
            return now < lockUntil ? (float)(lockUntil - now) : 0f;
        }

        public bool LockedAt(double now) { return now < lockUntil; }

        public void Reset()
        {
            lockUntil = double.MinValue;
            lastReport = double.MinValue;
        }

        public ReportVerdict Validate(AnomalyReportMsg r, IList<ActiveAnomaly> active, AnomalySettings s, bool live, double now)
        {
            var v = new ReportVerdict();
            if (s == null || !s.On)
            {
                v.Outcome = ReportOutcome.Disabled;
                return v;
            }
            if (!live)
            {
                v.Outcome = ReportOutcome.NotLive;
                return v;
            }
            bool knownArea = !string.IsNullOrEmpty(r.Area) && BuildingModel.Find(r.Area) != null;
            if (r.Kind < AnomalyType.Missing || r.Kind > AnomalyType.Strange || (!knownArea && string.IsNullOrEmpty(r.Camera)))
            {
                v.Outcome = ReportOutcome.Invalid;
                return v;
            }
            if (now < lockUntil)
            {
                v.Outcome = ReportOutcome.Locked;
                v.LockSeconds = LockLeft(now);
                return v;
            }
            if (now - lastReport < BusySeconds)
            {
                v.Outcome = ReportOutcome.Busy;
                return v;
            }
            lastReport = now;

            ActiveAnomaly reported = null;
            foreach (ActiveAnomaly a in active)
            {
                if (!a.Acked || !Matches(r, a)) continue;
                if (a.Reported)
                {
                    if (reported == null) reported = a;
                    continue;
                }
                v.Match = a;
                v.Outcome = s.ReportsClear ? ReportOutcome.Correct : ReportOutcome.Confirmed;
                return v;
            }
            if (reported != null)
            {
                v.Match = reported;
                v.Outcome = ReportOutcome.Already;
                return v;
            }
            v.Outcome = ReportOutcome.Wrong;
            if (s.ReportsClear)
            {
                lockUntil = now + AnomalySettings.LockSeconds;
                v.LockSeconds = AnomalySettings.LockSeconds;
            }
            return v;
        }

        /// <summary>Same type, and the reported camera shows it (a camera fault: is it) or the reported area holds it.</summary>
        public static bool Matches(AnomalyReportMsg r, ActiveAnomaly a)
        {
            if (a.Info.Type != r.Kind) return false;
            if (r.Kind == AnomalyType.CameraFault) return !string.IsNullOrEmpty(r.Camera) && a.SeenBy(r.Camera);
            if (!string.IsNullOrEmpty(r.Area) && a.Info.Area == r.Area) return true;
            return !string.IsNullOrEmpty(r.Camera) && a.SeenBy(r.Camera);
        }
    }
}
