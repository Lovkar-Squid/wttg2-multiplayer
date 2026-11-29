using System;
using System.Collections.Generic;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>Switch 2 (plan "Rewards"): DOS coins for the hacker per correct report, while live and the night not over.</summary>
    public static class AnomalyRewards
    {
        public static int CoinsFor(AnomalySettings s, ReportOutcome outcome, bool live, bool nightOver)
        {
            if (s == null || !s.On || !live || nightOver) return 0;
            if (outcome != ReportOutcome.Correct && outcome != ReportOutcome.Confirmed) return 0;
            return AnomalySettings.ClampCoins(s.CoinsPerReport);
        }
    }

    /// <summary>
    /// The run's score (plan "Rewards", decisions R58): spawned (acknowledged), found, missed (cleared by an escalation or still
    /// active at the end), false reports, report times (spawn to correct report, visible time only), escalations. Points:
    /// +100 per found plus up to 50 for speed (linear to 0 at 120 s), -40 per false report, -60 per missed, -150 per escalation,
    /// floor 0; a grade against the best possible (every counted anomaly found at once): S &gt;= 90 %, A &gt;= 75 %, B &gt;= 55 %,
    /// C &gt;= 35 %, else D.
    /// </summary>
    public sealed class AnomalyStats
    {
        public const int FoundPoints = 100, SpeedPoints = 50, FalsePoints = 40, MissedPoints = 60, EscalationPoints = 150;
        public const double SpeedZeroAt = 120;

        readonly List<double> times = new List<double>();
        double speedBonus;

        public int Spawned { get; private set; }
        public int Found { get; private set; }
        public int Missed { get; private set; }
        public int FalseReports { get; private set; }
        public int Escalations { get; private set; }

        public void OnSpawned() { Spawned++; }

        public void OnFound(double visibleSeconds)
        {
            Found++;
            double t = Math.Max(0, visibleSeconds);
            times.Add(t);
            speedBonus += SpeedPoints * Math.Max(0, 1 - t / SpeedZeroAt);
        }

        public void OnMissed() { Missed++; }
        public void OnFalseReport() { FalseReports++; }
        public void OnEscalation() { Escalations++; }

        public double AverageSeconds
        {
            get
            {
                if (times.Count == 0) return 0;
                double s = 0;
                foreach (double t in times) s += t;
                return s / times.Count;
            }
        }

        public double SlowestSeconds
        {
            get
            {
                double m = 0;
                foreach (double t in times) m = Math.Max(m, t);
                return m;
            }
        }

        public int Points
        {
            get
            {
                double p = Found * FoundPoints + speedBonus - FalseReports * FalsePoints - Missed * MissedPoints - Escalations * EscalationPoints;
                return Math.Max(0, (int)Math.Round(p));
            }
        }

        /// <summary>Every counted anomaly found at once.</summary>
        public int Best { get { return (Found + Missed) * (FoundPoints + SpeedPoints); } }

        public string Grade { get { return GradeFor(Points, Best); } }

        public static string GradeFor(int points, int best)
        {
            if (best <= 0) return "-";
            double r = (double)points / best;
            return r >= 0.9 ? "S" : r >= 0.75 ? "A" : r >= 0.55 ? "B" : r >= 0.35 ? "C" : "D";
        }

        public ScoreCard Card(string reason)
        {
            return new ScoreCard
            {
                Spawned = Spawned,
                Found = Found,
                Missed = Missed,
                FalseReports = FalseReports,
                Escalations = Escalations,
                AverageSeconds = (float)AverageSeconds,
                SlowestSeconds = (float)SlowestSeconds,
                Points = Points,
                Best = Best,
                Grade = Grade,
                Reason = reason ?? "",
            };
        }
    }
}
