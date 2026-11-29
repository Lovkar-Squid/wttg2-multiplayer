using System;
using System.Collections.Generic;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>The report card's state (plan "Report flow").</summary>
    public enum CardState
    {
        Closed,
        /// <summary>Picking a camera or room and a type.</summary>
        Open,
        /// <summary>Sent; the host's answer has not come yet.</summary>
        Sent,
        /// <summary>The answer is in; the card shows "VERIFYING" for 1.5 s (presentation only).</summary>
        Verifying,
        /// <summary>The outcome is shown, then the card closes.</summary>
        Result,
    }

    /// <summary>
    /// The guest's view of the anomalies (no Unity): the active anomalies as the host told them, the report lock, the danger
    /// meter, the report card and the last score. The console draws it; <c>AnomalyStage</c> renders its anomalies.
    /// Times are the guest's own clock (seconds).
    /// </summary>
    public sealed class AnomalyBoard
    {
        public const double VerifySeconds = 1.5, ResultSeconds = 2.5, AnswerTimeout = 8;

        readonly Dictionary<uint, AnomalyInfo> active = new Dictionary<uint, AnomalyInfo>();
        readonly List<uint> order = new List<uint>();
        double lockUntil = double.MinValue;
        ushort nextReport = 1;
        double stateAt;

        public AnomalySettings Settings = new AnomalySettings();
        public float Meter { get; private set; }
        public DangerStage Stage { get; private set; }
        public bool Holding { get; private set; }
        public ScoreCard Score { get; private set; }
        /// <summary>The final score of the last run (kept across runs for the lobby, R58).</summary>
        public ScoreCard LastRunScore { get; private set; }
        public int ScoreVersion { get; private set; }

        public CardState Card { get; private set; }
        /// <summary>The camera the card reports (index into the operator's cameras, -1 = a room was picked).</summary>
        public int CardCamera { get; private set; }
        public string CardCameraName { get; private set; }
        public string CardArea { get; private set; }
        public AnomalyType CardType { get; private set; }
        public AnomalyReportMsg InFlight { get; private set; }
        public AnomalyReportResultMsg LastResult { get; private set; }
        public int Results { get; private set; }
        public int Spawns { get; private set; }
        public int Clears { get; private set; }
        public int Snapshots { get; private set; }

        public bool On { get { return Settings.On; } }
        public int Count { get { return active.Count; } }

        public IEnumerable<AnomalyInfo> Active
        {
            get { foreach (uint id in order) yield return active[id]; }
        }

        public AnomalyInfo Get(uint id)
        {
            AnomalyInfo a;
            return active.TryGetValue(id, out a) ? a : null;
        }

        // ---- host messages

        public void ApplySpawn(AnomalyInfo a)
        {
            Spawns++;
            if (!active.ContainsKey(a.Id)) order.Add(a.Id);
            active[a.Id] = a;
        }

        /// <summary>Returns the anomaly that left (null when it was not on the board).</summary>
        public AnomalyInfo ApplyClear(uint id, ClearCause cause)
        {
            Clears++;
            AnomalyInfo a;
            if (!active.TryGetValue(id, out a)) return null;
            active.Remove(id);
            order.Remove(id);
            return a;
        }

        /// <summary>The whole state after a Ready (a resume): the anomalies are replaced, the lock and meter set.</summary>
        public void ApplySnapshot(AnomalySnapshotMsg m, double now)
        {
            Snapshots++;
            Settings = m.Settings.Clone();
            active.Clear();
            order.Clear();
            foreach (AnomalyInfo a in m.Active)
            {
                if (active.ContainsKey(a.Id)) continue;
                active[a.Id] = a;
                order.Add(a.Id);
            }
            lockUntil = m.LockSeconds > 0 ? now + m.LockSeconds : double.MinValue;
            Meter = m.Meter;
            Stage = m.Stage;
            Holding = m.Holding;
            Score = m.Score;
        }

        public void ApplyDanger(DangerStateMsg m)
        {
            Meter = m.Meter;
            Stage = m.Stage;
            Holding = m.Holding;
        }

        public void ApplyScore(ScoreCard c)
        {
            Score = c;
            LastRunScore = c;
            ScoreVersion++;
        }

        /// <summary>The host's answer: the card moves on to "VERIFYING"; a lock starts or continues.</summary>
        public void ApplyResult(AnomalyReportResultMsg r, double now)
        {
            Results++;
            LastResult = r;
            if (r.LockSeconds > 0) lockUntil = now + r.LockSeconds;
            if (r.Outcome == ReportOutcome.Confirmed || r.Outcome == ReportOutcome.Already)
            {
                AnomalyInfo a = Get(r.AnomalyId);
                if (a != null) a.Reported = true;
            }
            if (InFlight != null && InFlight.ReportId == r.ReportId)
            {
                InFlight = null;
                Card = CardState.Verifying;
                stateAt = now;
            }
        }

        // ---- the lock and the meter

        public bool Locked(double now) { return now < lockUntil; }

        public double LockLeft(double now) { return now < lockUntil ? lockUntil - now : 0; }

        /// <summary>The host's run clock stood still for <paramref name="seconds"/> (its pause): a running lock waits too.</summary>
        public void HoldLock(double now, double seconds)
        {
            if (Locked(now) && seconds > 0) lockUntil += seconds;
        }

        /// <summary>"LOCKED 0:27".</summary>
        public static string LockText(double seconds)
        {
            int s = (int)Math.Ceiling(Math.Max(0, seconds));
            return "LOCKED " + (s / 60) + ":" + (s % 60).ToString("00");
        }

        /// <summary>"SIGNAL INTEGRITY": 100 % = no danger (the count of anomalies is never shown, plan "Danger meter").</summary>
        public int IntegrityPercent { get { return (int)Math.Round(Math.Max(0, Math.Min(1, 1 - Meter)) * 100); } }

        // ---- the report card

        /// <summary>Opens the card with the big view's camera preselected. False while locked (the key does nothing).</summary>
        public bool Open(int camera, string cameraName, string area, double now)
        {
            if (!On || Locked(now) || Card == CardState.Sent || Card == CardState.Verifying) return false;
            Card = CardState.Open;
            CardCamera = camera;
            CardCameraName = cameraName ?? "";
            CardArea = area ?? "";
            CardType = AnomalyType.None;
            stateAt = now;
            return true;
        }

        public void Close()
        {
            if (Card == CardState.Sent) return; // the answer is on its way; it closes after the result
            Card = CardState.Closed;
        }

        public bool IsOpen { get { return Card != CardState.Closed; } }

        public void PickCamera(int camera, string cameraName, string area)
        {
            if (Card != CardState.Open) return;
            CardCamera = camera;
            CardCameraName = cameraName ?? "";
            CardArea = area ?? "";
        }

        /// <summary>A room picked on the map: the card then reports the room without a camera.</summary>
        public void PickArea(string area)
        {
            if (Card != CardState.Open) return;
            CardCamera = -1;
            CardCameraName = "";
            CardArea = area ?? "";
        }

        public void PickType(AnomalyType t)
        {
            if (Card != CardState.Open || t < AnomalyType.Missing || t > AnomalyType.Strange) return;
            CardType = t;
        }

        public bool CanSend(double now)
        {
            return Card == CardState.Open && CardType != AnomalyType.None && InFlight == null && !Locked(now)
                && (CardCameraName.Length > 0 || CardArea.Length > 0);
        }

        /// <summary>The report to send (one in flight at a time), or null.</summary>
        public AnomalyReportMsg Send(double now)
        {
            if (!CanSend(now)) return null;
            InFlight = new AnomalyReportMsg { ReportId = nextReport++, Camera = CardCameraName, Area = CardArea, Kind = CardType };
            if (nextReport == 0) nextReport = 1;
            Card = CardState.Sent;
            stateAt = now;
            return InFlight;
        }

        /// <summary>The report could not be sent: back to picking.</summary>
        public void Abort()
        {
            if (Card != CardState.Sent) return;
            InFlight = null;
            Card = CardState.Open;
        }

        /// <summary>Moves the card along: VERIFYING for 1.5 s, the result for 2.5 s, then closed; a lost answer closes it.</summary>
        public void Tick(double now)
        {
            switch (Card)
            {
                case CardState.Sent:
                    if (now - stateAt > AnswerTimeout)
                    {
                        InFlight = null;
                        Card = CardState.Closed;
                    }
                    break;
                case CardState.Verifying:
                    if (now - stateAt >= VerifySeconds)
                    {
                        Card = CardState.Result;
                        stateAt = now;
                    }
                    break;
                case CardState.Result:
                    if (now - stateAt >= ResultSeconds) Card = CardState.Closed;
                    break;
            }
        }

        /// <summary>0..1 of the "VERIFYING" bar.</summary>
        public float VerifyProgress(double now)
        {
            if (Card != CardState.Verifying) return Card == CardState.Result ? 1f : 0f;
            return (float)Math.Max(0, Math.Min(1, (now - stateAt) / VerifySeconds));
        }

        /// <summary>A new world: everything but the last run's score goes.</summary>
        public void Reset()
        {
            active.Clear();
            order.Clear();
            lockUntil = double.MinValue;
            Meter = 0;
            Stage = DangerStage.Calm;
            Holding = false;
            Score = null;
            Card = CardState.Closed;
            InFlight = null;
            LastResult = null;
        }
    }
}
