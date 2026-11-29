using System;
using System.Collections.Generic;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>An anomaly on the host: what was sent, and what the danger meter and the score know about it.</summary>
    public sealed class ActiveAnomaly
    {
        public AnomalyInfo Info;
        /// <summary>The cameras that can show it (a camera fault: its camera).</summary>
        public string[] Cameras = new string[0];
        public double SpawnedAt;
        /// <summary>The guest rendered it (until then it weighs nothing and is not counted).</summary>
        public bool Acked;
        /// <summary>Seconds it was visible to the operator while no real threat ran (R55).</summary>
        public double VisibleAge;
        public bool Reported;
        public double ReportedAt;
        /// <summary>Visible this tick (acked, a camera with a picture, colour only in light).</summary>
        public bool Visible;

        public bool SeenBy(string camera) { return Array.IndexOf(Cameras, camera) >= 0; }
    }

    /// <summary>
    /// The danger (plan "Pressure", decisions R55): the sum of the weights of the active, unreported, visible anomalies, each
    /// 1 when new and 2 after 120 s of visible time, plus 0.5 for 60 s per false alarm with switch 1 off; divided by the
    /// preset's limit. Visible time only counts while no real threat runs. Stages at 50 / 75 / 100 % with 5 % hysteresis.
    /// </summary>
    public sealed class DangerMeter
    {
        public const double AgeToDouble = 120;
        public const double FalseAlarmWeight = 0.5, FalseAlarmSeconds = 60;
        public const float Hysteresis = 0.05f;

        readonly float limit;
        readonly List<double> falseAlarms = new List<double>();
        double lastTick = double.NaN;

        public DangerMeter(float limit)
        {
            this.limit = Math.Max(1f, limit);
        }

        public float Limit { get { return limit; } }
        public float Weight { get; private set; }
        /// <summary>Danger as a fraction of the limit (1 = the limit; may go above).</summary>
        public float Value { get { return Weight / limit; } }
        public DangerStage Stage { get; private set; }

        /// <summary>The weight of one anomaly now.</summary>
        public static double WeightOf(ActiveAnomaly a)
        {
            if (!a.Acked || a.Reported || !a.Visible) return 0;
            return 1 + Math.Min(a.VisibleAge / AgeToDouble, 1);
        }

        /// <summary>Whether the operator can see <paramref name="a"/> now: a camera with a picture; colour needs light.</summary>
        public static bool IsVisible(ActiveAnomaly a, AnomalyWorld w, AnomalyCatalog cat)
        {
            if (!a.Acked) return false;
            bool signal = false;
            foreach (string c in a.Cameras)
                if (cat.HasSignal(c, w.PowerOn))
                {
                    signal = true;
                    break;
                }
            if (!signal) return false;
            if (AnomalyVariant.NeedsLight(a.Info.Type, a.Info.Variant) && !w.Lit(a.Info.Area)) return false;
            return true;
        }

        public void FalseAlarm(double now)
        {
            falseAlarms.Add(now + FalseAlarmSeconds);
        }

        public int FalseAlarmsActive { get { return falseAlarms.Count; } }

        /// <summary>Ages the anomalies by the time since the last tick, then sums the weights and sets the stage.</summary>
        public void Tick(IList<ActiveAnomaly> active, AnomalyWorld w, AnomalyCatalog cat)
        {
            double dt = double.IsNaN(lastTick) ? 0 : Math.Max(0, Math.Min(5, w.Now - lastTick));
            lastTick = w.Now;
            double sum = 0;
            foreach (ActiveAnomaly a in active)
            {
                a.Visible = IsVisible(a, w, cat);
                if (a.Visible && !a.Reported && !w.ThreatRunning) a.VisibleAge += dt;
                sum += WeightOf(a);
            }
            falseAlarms.RemoveAll(t => t <= w.Now);
            sum += falseAlarms.Count * FalseAlarmWeight;
            Weight = (float)sum;
            Stage = StageFor(Value, Stage);
        }

        /// <summary>Everything back to 0 (after an escalation).</summary>
        public void Reset()
        {
            falseAlarms.Clear();
            Weight = 0;
            Stage = DangerStage.Calm;
        }

        /// <summary>The stage for <paramref name="v"/> coming from <paramref name="current"/> (5 % hysteresis downwards).</summary>
        public static DangerStage StageFor(float v, DangerStage current)
        {
            DangerStage up = v >= 1f ? DangerStage.Limit : v >= 0.75f ? DangerStage.High : v >= 0.5f ? DangerStage.Warning : DangerStage.Calm;
            if (up >= current) return up;
            // going down: a stage is left only below its mark minus the hysteresis
            DangerStage keep = v >= 1f - Hysteresis ? DangerStage.Limit : v >= 0.75f - Hysteresis ? DangerStage.High
                : v >= 0.5f - Hysteresis ? DangerStage.Warning : DangerStage.Calm;
            if (keep > current) keep = current;
            return keep > up ? keep : up;
        }
    }
}
