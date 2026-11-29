using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Modes.Operator.Anomalies
{
    /// <summary>
    /// The operator's side of "Operator + anomalies" (decisions R51): takes the host's anomaly messages into the board (the
    /// console's view-model) and the stage (the render-scoped anomalies), acknowledges each spawn (rendered or not), tells the
    /// host when the console came on, sends reports, keeps the reference frames for the Tab view and plays the warning tone.
    /// It never decides an outcome; it sends only reports and acknowledgements, neither of which carries world state.
    /// </summary>
    internal sealed class AnomalyGuest
    {
        /// <summary>Reference frames are refreshed on a camera with no anomaly every 2 minutes (plan "Reference view").</summary>
        const float ReferenceRefresh = 120f;

        readonly AnomalyBoard board = new AnomalyBoard();
        readonly AnomalyStage stage = new AnomalyStage();
        readonly AnomalyCatalog catalog = AnomalyCatalog.Default();
        readonly Dictionary<int, Texture2D> references = new Dictionary<int, Texture2D>();
        readonly Dictionary<int, float> referenceAt = new Dictionary<int, float>();
        readonly Dictionary<int, bool> referenceIr = new Dictionary<int, bool>();
        readonly List<uint> keep = new List<uint>();
        IList<AnchorSpec> cameras = new AnchorSpec[0];
        FeedRig feeds;
        bool engaged;
        bool consoleOnSent;
        int nextReference;
        AudioSource beep;
        AudioClip beepClip;
        DangerStage lastStage;
        float lastBeep = -100f;
        double lastUpdate = double.NaN;

        public AnomalyBoard Board { get { return board; } }
        public AnomalyStage Stage { get { return stage; } }
        public AnomalyCatalog Catalog { get { return catalog; } }
        public int AcksSent { get; private set; }
        public int AckFailures { get; private set; }
        public string LastAckFailure { get; private set; }
        public int ReportsSent { get; private set; }
        readonly Dictionary<ClearCause, int> clears = new Dictionary<ClearCause, int>();

        /// <summary>How many anomalies left the board for <paramref name="c"/> (smoke: the score's missed count).</summary>
        public int Clears(ClearCause c)
        {
            int n;
            return clears.TryGetValue(c, out n) ? n : 0;
        }
        public int Beeps { get; private set; }
        /// <summary>A short static burst on a camera (a cleared anomaly, plan "Feedback"): camera index and when.</summary>
        public int BurstCamera { get; private set; } = -1;
        public float BurstAt { get; private set; } = -100f;
        /// <summary>The whole console bursts (an escalation reset the cameras).</summary>
        public float ResetAt { get; private set; } = -100f;
        /// <summary>The log lines of this side for the console (taken by OperatorGuest).</summary>
        public readonly Queue<KeyValuePair<string, bool>> Notes = new Queue<KeyValuePair<string, bool>>();

        public bool On { get { return board.On; } }
        /// <summary>The live signal of a camera (the console's): stills are taken in its current light (review L-5).</summary>
        public System.Func<int, FeedSignal> SignalOf;

        public void Engage(Camera main, FeedRig rig, IList<AnchorSpec> anchors, AnomalySettings settings)
        {
            engaged = true;
            feeds = rig;
            cameras = anchors;
            if (settings != null) board.Settings = settings.Clone();
            stage.Settings = board.Settings;
            stage.Attach(main, rig, anchors);
            stage.InfraredOf = i => SignalOf != null && SignalOf(i) == FeedSignal.Infrared;
            consoleOnSent = false;
            nextReference = 0;
            if (beep == null)
            {
                var go = new GameObject("WTTG2MP_AnomalyTone");
                Object.DontDestroyOnLoad(go);
                beep = go.AddComponent<AudioSource>();
                beep.spatialBlend = 0f;
                beep.volume = 0.35f;
                beepClip = MakeBeep();
            }
        }

        public void Disengage()
        {
            engaged = false;
            stage.Detach();
            board.Reset();
            foreach (Texture2D t in references.Values) if (t != null) Object.Destroy(t);
            references.Clear();
            referenceAt.Clear();
            referenceIr.Clear();
            feeds = null;
            consoleOnSent = false;
            Notes.Clear();
        }

        /// <summary>The settings from the Welcome (before any snapshot) and on every snapshot.</summary>
        public void SetSettings(AnomalySettings s)
        {
            if (s == null) return;
            board.Settings = s.Clone();
            stage.Settings = board.Settings;
        }

        public void Handle(MpSession s, IMessage msg)
        {
            switch (msg.Type)
            {
                case MsgType.AnomalySpawn:
                {
                    AnomalyInfo a = ((AnomalySpawnMsg)msg).Info;
                    board.ApplySpawn(a);
                    if (engaged) Resolve(s, a);
                    break;
                }
                case MsgType.AnomalyClear:
                {
                    var c = (AnomalyClearMsg)msg;
                    AnomalyInfo a = board.ApplyClear(c.Id, c.Cause);
                    stage.Remove(c.Id);
                    if (a == null) break;
                    clears[c.Cause] = Clears(c.Cause) + 1;
                    if (c.Cause == ClearCause.Cleared)
                    {
                        BurstCamera = BestCamera(a);
                        BurstAt = Time.unscaledTime;
                    }
                    if (c.Cause == ClearCause.Reset && Time.unscaledTime - ResetAt > 2f)
                    {
                        ResetAt = Time.unscaledTime;
                        Note("CAMERAS RESET: the interference drew something to the hacker", true);
                    }
                    break;
                }
                case MsgType.AnomalySnapshot:
                {
                    var m = (AnomalySnapshotMsg)msg;
                    board.ApplySnapshot(m, MpSession.Now);
                    stage.Settings = board.Settings;
                    keep.Clear();
                    foreach (AnomalyInfo a in m.Active) keep.Add(a.Id);
                    stage.Retain(keep);
                    if (engaged) foreach (AnomalyInfo a in m.Active) Resolve(s, a);
                    break;
                }
                case MsgType.DangerState:
                    board.ApplyDanger((DangerStateMsg)msg);
                    break;
                case MsgType.AnomalyReportResult:
                {
                    var r = (AnomalyReportResultMsg)msg;
                    board.ApplyResult(r, MpSession.Now);
                    AnomalyInfo a = board.Get(r.AnomalyId);
                    string what = AnomalyText.Outcome(r.Outcome, board.Settings.ReportsClear);
                    if (r.Outcome == ReportOutcome.Correct || r.Outcome == ReportOutcome.Confirmed)
                        Note("Report: " + what + (r.CoinsPaid > 0 ? " (+" + r.CoinsPaid + " DOS sent to the hacker)" : ""), false);
                    else if (r.Outcome == ReportOutcome.Wrong)
                        Note("Report: " + what + (r.LockSeconds > 0 ? ", reporting locked for " + Mathf.CeilToInt(r.LockSeconds) + " s" : ", a false alarm"), true);
                    else Note("Report refused: " + what + (r.LockSeconds > 0 ? " (" + Mathf.CeilToInt(r.LockSeconds) + " s left)" : ""), false);
                    break;
                }
                case MsgType.AnomalyScore:
                    board.ApplyScore(((AnomalyScoreMsg)msg).Card);
                    Note("Score: " + board.Score.Points + " points, grade " + board.Score.Grade, false);
                    break;
            }
        }

        void Resolve(MpSession s, AnomalyInfo a)
        {
            bool ok = stage.Add(a, catalog);
            if (!ok)
            {
                AckFailures++;
                LastAckFailure = a.Type + " " + a.Target + ": " + stage.LastFailure;
                MpLog.Warn("anomaly " + a.Id + " could not be rendered: " + LastAckFailure);
            }
            else MpLog.Info("anomaly " + a.Id + " rendered: " + a.Type + (AnomalyVariant.Name(a.Type, a.Variant).Length > 0 ? " (" + AnomalyVariant.Name(a.Type, a.Variant) + ")" : "") + " " + a.Target + (a.Extra.Length > 0 ? " / " + a.Extra : ""));
            if (s.Guest != null && s.Guest.Send(new AnomalyAckMsg { Id = a.Id, Kind = ok ? AckKind.Rendered : AckKind.Failed, Reason = ok ? "" : Cap(stage.LastFailure) })) AcksSent++;
        }

        static string Cap(string s) { return s == null ? "" : s.Length > 150 ? s.Substring(0, 150) : s; }

        /// <summary>The camera that best shows <paramref name="a"/> (for the static burst).</summary>
        int BestCamera(AnomalyInfo a)
        {
            AnomalyTarget t = catalog.Get(a.Type == AnomalyType.Extra && a.Extra.Length > 0 ? a.Extra : a.Target);
            if (t == null) return -1;
            foreach (string c in t.Cameras)
                for (int i = 0; i < cameras.Count; i++) if (cameras[i].Name == c) return i;
            return -1;
        }

        void Note(string text, bool alert)
        {
            Notes.Enqueue(new KeyValuePair<string, bool>(text, alert));
            while (Notes.Count > 20) Notes.Dequeue();
        }

        /// <summary>Each frame while the console is on: the console-on ack, the card's timers, references, the tone, the check.</summary>
        public void Update(MpSession s, int selected)
        {
            if (!engaged) return;
            stage.VerifyRestored();
            if (!On) return;
            if (!consoleOnSent && s.Guest != null && s.Guest.IsConnected)
                consoleOnSent = s.Guest.Send(new AnomalyAckMsg { Id = 0, Kind = AckKind.ConsoleOn, Reason = "console on" });
            double now = MpSession.Now;
            if (HostPaused(s) && !double.IsNaN(lastUpdate)) board.HoldLock(now, now - lastUpdate); // the host's run clock stands still
            lastUpdate = now;
            board.Tick(now);
            UpdateReferences(selected);
            Tone();
        }

        /// <summary>The hacker sits in the pause menu: the host's anomaly clock stands still and reports wait.</summary>
        public static bool HostPaused(MpSession s) { return s.Guest != null && s.Guest.HostPaused; }

        /// <summary>The console came back after a connection loss: tell the host again (it may have restarted its run).</summary>
        public void Reconnected() { consoleOnSent = false; }

        void Tone()
        {
            DangerStage st = board.Stage;
            float now = Time.unscaledTime;
            if (st == DangerStage.Warning && lastStage < DangerStage.Warning) Note("Interference on the cameras", true);
            if (st >= DangerStage.High && (lastStage < DangerStage.High || now - lastBeep > 20f))
            {
                lastBeep = now;
                if (beep != null && beepClip != null) beep.PlayOneShot(beepClip);
                Beeps++;
            }
            lastStage = st;
        }

        /// <summary>A two-tone beep made in code (no game or outside sound, plan "Danger meter").</summary>
        static AudioClip MakeBeep()
        {
            const int rate = 22050;
            int n = (int)(rate * 0.42f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float f = t < 0.2f ? 880f : 660f;
                float env = Mathf.Clamp01(Mathf.Min(t / 0.01f, (0.42f - t) / 0.03f)) * (t > 0.19f && t < 0.22f ? 0f : 1f);
                data[i] = Mathf.Sin(2f * Mathf.PI * f * t) * 0.5f * env;
            }
            AudioClip c = AudioClip.Create("WTTG2MP beep", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        // ---- reference view (Calm and Normal)

        public bool ReferenceAllowed { get { return On && board.Settings.Rules.ReferenceView; } }

        public Texture2D ReferenceOf(int camera)
        {
            Texture2D t;
            return references.TryGetValue(camera, out t) ? t : null;
        }

        /// <summary>
        /// One clean capture per frame: first every camera once, then a camera without an anomaly every 2 minutes or as soon as
        /// its light changed (normal or IR); never while it has no signal (a blackout keeps the last good frame).
        /// </summary>
        void UpdateReferences(int selected)
        {
            if (!ReferenceAllowed || feeds == null || cameras.Count == 0) return;
            float now = Time.unscaledTime;
            int i = nextReference % cameras.Count;
            nextReference++;
            FeedSignal sig = SignalOf != null ? SignalOf(i) : FeedSignal.Live;
            if (sig == FeedSignal.NoSignal) return;
            bool ir = sig == FeedSignal.Infrared;
            float at;
            bool wasIr;
            bool have = referenceAt.TryGetValue(i, out at);
            bool sameLight = referenceIr.TryGetValue(i, out wasIr) && wasIr == ir;
            if (have && sameLight && now - at < ReferenceRefresh) return;
            if (have && HasAnomalyOn(i)) return;
            Texture2D old;
            references.TryGetValue(i, out old);
            stage.Suppressed = true;
            try
            {
                Texture2D t = feeds.CaptureTexture(i, ir, -1, FeedRig.StillWidth, FeedRig.StillHeight);
                if (t == null) return;
                if (old != null) Object.Destroy(old);
                references[i] = t;
                referenceAt[i] = now;
                referenceIr[i] = ir;
            }
            finally
            {
                stage.Suppressed = false;
            }
        }

        bool HasAnomalyOn(int camera)
        {
            string name = cameras[camera].Name;
            foreach (AnomalyInfo a in board.Active)
            {
                AnomalyTarget t = catalog.Get(a.Type == AnomalyType.Extra && a.Extra.Length > 0 ? a.Extra : a.Target);
                if (t != null && t.SeenBy(name)) return true;
            }
            return false;
        }

        public int References { get { return references.Count; } }

        // ---- reports

        /// <summary>The area a camera stands in (BuildingModel), for the report card.</summary>
        public static string AreaOfCamera(AnchorSpec a)
        {
            BuildingArea area = BuildingModel.AreaAt(a.X, a.Y, a.Z);
            return area != null ? area.Id : "";
        }

        public bool OpenCard(int camera)
        {
            if (camera < 0 || camera >= cameras.Count) return false;
            return board.Open(camera, cameras[camera].Name, AreaOfCamera(cameras[camera]), MpSession.Now);
        }

        public void PickCamera(int camera)
        {
            if (camera < 0 || camera >= cameras.Count) return;
            board.PickCamera(camera, cameras[camera].Name, AreaOfCamera(cameras[camera]));
        }

        public bool SendReport(MpSession s)
        {
            if (s.Guest == null || !s.Guest.IsConnected || HostPaused(s)) return false;
            AnomalyReportMsg r = board.Send(MpSession.Now);
            if (r == null) return false;
            if (!s.Guest.Send(r))
            {
                board.Abort();
                return false;
            }
            ReportsSent++;
            MpLog.Info("anomaly report #" + r.ReportId + ": " + r.Kind + " on '" + r.Camera + "' / " + r.Area);
            return true;
        }
    }
}
