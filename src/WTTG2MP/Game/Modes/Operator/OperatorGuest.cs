using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.Modes.Operator.Anomalies;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// Guest side of mode E (plan M3): the friend has no avatar. Once the guest's mirror world is live, its player is
    /// locked where the game left it (at the desk after the intro), clicks into the world are locked, and the main
    /// camera is taken off the player and moved to the selected camera (so audio, LightFadeLOD/DistanceLOD and every
    /// Camera.main check behave as if the viewer stood there). The other cameras render as small feeds. Remote actions
    /// go to the host as requests; the console shows the results, the host's state and an event log.
    /// Building cameras (decisions R37-R40): the cameras come in pages (<see cref="CameraBoard"/>); only the visible page's
    /// thumbnails refresh, round robin at a low rate; a small probe render per camera measures how dark its view is, and a
    /// dark camera with power shows the infrared picture (<see cref="NightVision"/>). During a blackout in the host's world
    /// the cameras on the apartment's breaker (the apartment and the corridor of floor 8) show "no signal" (owner answer);
    /// the others stay on. The building map's markers (the hacker, the threats the M4 mirror shows, placed motion sensors)
    /// are rebuilt five times a second.
    /// </summary>
    internal sealed class OperatorGuest
    {
        const float EngageAfter = 12f;
        const int MaxLog = 60;

        public struct LogLine
        {
            public string Clock;
            public string Text;
            public bool Alert;
        }

        /// <summary>The building map's canvas in its own units (the console scales it into its panel).</summary>
        public const float MapWidth = 334f, MapHeight = 520f;

        readonly FeedRig feeds = new FeedRig();
        readonly AnomalyGuest anomalies = new AnomalyGuest();
        readonly NightVision nightVision = new NightVision();
        readonly BuildingMapLayout map = new BuildingMapLayout(MapWidth, MapHeight);
        readonly RateGate thumbGate = new RateGate(8f);
        readonly RateGate probeGate = new RateGate(6f);
        readonly RateGate markerGate = new RateGate(5f);
        List<MapMarker> markers = new List<MapMarker>();
        List<MapCameraIcon> cameraIcons = new List<MapCameraIcon>();
        CameraBoard board = new CameraBoard(new AnchorSpec[0]);
        int shownPage = -1;
        readonly RequestTracker tracker = new RequestTracker();
        readonly ThreatTracker threats = new ThreatTracker();
        readonly TraceWatch traceWatch = new TraceWatch();
        readonly List<TraceNote> traceNotes = new List<TraceNote>();
        readonly List<LogLine> log = new List<LogLine>();
        readonly List<baseController> controllers = new List<baseController>();
        Dictionary<int, string> lightLabels = new Dictionary<int, string>();
        readonly List<int> lightOrder = new List<int>();
        OperatorState hostState;
        OperatorState lastHostState;
        PcState pc;
        PcState lastPc;
        WorldState lastTarget;
        Camera main;
        Avatar.FaceBlurEffect faceBlur;

        /// <summary>The big view's face blur (smoke checks; null while the console is off).</summary>
        public Avatar.FaceBlurEffect FaceBlur { get { return faceBlur; } }
        bool wasLive;
        float liveSince;
        float lastRelock;
        bool wasConnected;

        public bool Engaged { get; private set; }
        /// <summary>
        /// The console's picture in viewport units (review anomalies M-2): the big view shows the selected camera's whole
        /// frame there, the same frame as its feed and the anomalies' visibility checks. Null: the whole screen.
        /// </summary>
        public Rect? Picture { get; set; }
        float fovBefore = 60f;
        readonly ViewLods viewLods = new ViewLods();
        /// <summary>The hacker's-eye post-processing of the main camera, off while the console shows a CCTV picture.</summary>
        readonly List<Behaviour> postFx = new List<Behaviour>();
        public int Selected { get { return board.Selected; } }
        public IList<AnchorSpec> Anchors { get { return board.Cameras; } }
        public CameraBoard Board { get { return board; } }
        public FeedRig Feeds { get { return feeds; } }
        /// <summary>"Operator + anomalies": the board, the render-scoped stage, reports and acknowledgements.</summary>
        public AnomalyGuest Anomalies { get { return anomalies; } }
        public NightVision NightVision { get { return nightVision; } }
        public BuildingMapLayout Map { get { return map; } }
        /// <summary>The map's markers (hacker, threats, sensors), rebuilt five times a second.</summary>
        public List<MapMarker> Markers { get { return markers; } }
        public List<MapCameraIcon> CameraIcons { get { return cameraIcons; } }
        public List<LogLine> Log { get { return log; } }
        public OperatorState HostState { get { return hostState; } }
        public AvatarStateMsg HostAvatar { get; private set; }
        public WorldState HostWorld { get; private set; }
        public Dictionary<int, string> LightLabels { get { return lightLabels; } }
        public List<int> LightOrder { get { return lightOrder; } }
        public RequestTracker Tracker { get { return tracker; } }
        public bool Connected { get; private set; }
        public int ResultsOk { get; private set; }
        public int ResultsRefused { get; private set; }
        public RequestResultMsg LastResult { get; private set; }
        public double LastResultSeconds { get; private set; }
        public int TripsReceived { get; private set; }
        public int StatesReceived { get; private set; }
        public int ThreatEventsReceived { get; private set; }
        public int ThreatSnapshotsReceived { get; private set; }
        /// <summary>The hacker's PC as the host last reported it (operator intel; null until the first state).</summary>
        public PcState Pc { get { return pc; } }
        /// <summary>When the last PC state arrived (MpSession.Now), for the console's countdowns.</summary>
        public double PcReceivedAt { get; private set; }
        public int PcStatesReceived { get; private set; }
        /// <summary>The threats running in the host's world (M4).</summary>
        public ThreatTracker Threats { get { return threats; } }
        /// <summary>The hacker died: the big banner of the console (null while alive); in mode A also the guard's own death (M6).</summary>
        public string KillBanner { get { return threats.HostDied ? ThreatText.KillBanner(threats.KillReason) : GuardDownView ? GuardDownBanner : null; } }

        /// <summary>
        /// Mode A (M6): the guard is down and watches the cameras until the respawn. The console runs read-only (no remote actions:
        /// they are the operator's) and keeps the CCTV face blur on every player model (owner decision).
        /// </summary>
        public bool GuardDownView { get { return GuardDownSource != null && GuardDownSource(); } }
        public Func<bool> GuardDownSource;

        /// <summary>
        /// Mode B (M7): the console in the director role: every camera, map and PC feature as in mode E, the deck instead of the
        /// remote actions (the director never helps the hacker).
        /// </summary>
        public bool DirectorView { get { return DirectorSource != null && DirectorSource(); } }
        public Func<bool> DirectorSource;
        /// <summary>The guard-down banner text ("GUARD DOWN (KILLED) - BACK IN 0:42").</summary>
        public Func<string> GuardDownText;
        string GuardDownBanner { get { return GuardDownText != null ? GuardDownText() : "GUARD DOWN"; } }
        /// <summary>The camera the console cut to when the hacker died (-1 = none).</summary>
        public int KillCamera { get; private set; } = -1;
        /// <summary>The host's power is off: the cameras on the breaker show "no signal".</summary>
        public bool FeedsDark { get { return HostWorld != null && !HostWorld.PowerOn; } }
        bool BreakerOn { get { return !FeedsDark; } }

        /// <summary>What camera <paramref name="i"/> shows now (no signal, infrared or the normal picture).</summary>
        public FeedSignal SignalOf(int i)
        {
            if (i < 0 || i >= board.Count) return FeedSignal.NoSignal;
            // a "wrong room" camera fault shows the other camera's own signal (IR if that one is dark)
            int src = anomalies.Stage.SourceOf(i);
            return board.SignalOf(src >= 0 && src < board.Count ? src : i, BreakerOn);
        }
        public string Banner
        {
            get
            {
                if (HostWorld == null) return null;
                bool deadDrop = HostAvatar != null && (HostAvatar.Location == Core.Interp.InterpolationBuffer.LocationDeadDrop || HostAvatar.Location == Core.Interp.InterpolationBuffer.LocationDeadDropRoom);
                return ThreatBoard.Banner(HostWorld.EnemyState, hostState, threats.StepOf(ThreatKind.Hitman), threats.StepOf(ThreatKind.DollMaker), HostWorld.PowerOn, deadDrop);
            }
        }
        public string ClockText { get { return HostWorld != null && HostWorld.HasClock ? WorldState.ClockText(HostWorld.Hour, HostWorld.Minute) : "--:--"; } }

        /// <summary>Messages from the host for the console.</summary>
        public void Handle(IMessage msg)
        {
            switch (msg.Type)
            {
                case MsgType.OperatorState:
                    hostState = ((OperatorStateMsg)msg).State;
                    StatesReceived++;
                    LogStateChanges();
                    break;
                case MsgType.PcState:
                    OnPcState(((PcStateMsg)msg).State);
                    break;
                case MsgType.MotionSensorTripped:
                    var t = (MotionSensorTrippedMsg)msg;
                    TripsReceived++;
                    int n = SensorNumber(t.Slot);
                    Add((n > 0 ? "Motion sensor " + n : "A motion sensor") + " tripped (" + Rooms.Name(t.Location) + ")", true);
                    break;
                case MsgType.ThreatEvent:
                    OnThreatEvent((ThreatEventMsg)msg);
                    break;
                case MsgType.ThreatSnapshot:
                    var snap = (ThreatSnapshotMsg)msg;
                    ThreatSnapshotsReceived++;
                    bool died = threats.HostDied;
                    if (threats.ApplySnapshot(snap.Running, snap.HostDied, snap.Killer, snap.Reason))
                        MpLog.Info("threat snapshot: " + snap.Running.Count + " running" + (snap.HostDied ? ", the hacker died (" + snap.Reason + ")" : ""));
                    if (threats.HostDied && !died) CutToHost();
                    break;
                case MsgType.RequestResult:
                    OnResult((RequestResultMsg)msg);
                    break;
                case MsgType.AnomalySpawn:
                case MsgType.AnomalyClear:
                case MsgType.AnomalySnapshot:
                case MsgType.AnomalyReportResult:
                case MsgType.DangerState:
                case MsgType.AnomalyScore:
                    anomalies.Handle(Plugin.Instance.Session, msg);
                    break;
            }
        }

        /// <summary>
        /// A threat event from the host (M4): new information only (the tracker drops replays) goes to the log and plays
        /// its sound cue; the hacker's death cuts the big picture to the camera nearest to where the hacker was.
        /// </summary>
        void OnThreatEvent(ThreatEventMsg e)
        {
            ThreatEventsReceived++;
            if (!threats.Apply(e.Kind, e.Phase, e.Step, e.Detail)) return;
            if (Engaged) ThreatCues.Play(e.Kind, e.Phase, e.Step);
            if (e.Phase == ThreatPhase.Kill)
            {
                CutToHost();
                Add(ThreatText.KillBanner(e.Detail), true);
                return;
            }
            string line = ThreatBoard.Describe(e.Kind, e.Phase, e.Step, e.Detail, hostState != null && hostState.OwnsPoliceScanner);
            if (line != null) Add(line, e.Phase != ThreatPhase.End);
        }

        /// <summary>
        /// A PC state from the host: the trace's starts, resets, pauses and 60/30/10 s marks, new site visits, keys found and
        /// the PC and browser going on or off go to the log. The first state only sets the baseline.
        /// </summary>
        void OnPcState(PcState n)
        {
            PcStatesReceived++;
            PcReceivedAt = MpSession.Now;
            pc = n;
            traceNotes.Clear();
            traceWatch.Observe(n, traceNotes);
            foreach (TraceNote t in traceNotes) Add(t.Text(), t.Alert);
            PcState o = lastPc;
            if (o != null)
            {
                ushort lastSeq = o.Visits.Count > 0 ? o.Visits[o.Visits.Count - 1].Seq : (ushort)0;
                foreach (SiteVisit v in n.Visits)
                {
                    int ahead = (ushort)(v.Seq - lastSeq);
                    if (ahead < 1 || ahead > 1000) continue;
                    Add(v.Found ? "Hacker opened " + (v.Title.Length > 0 ? v.Title + " (" + v.Url + ")" : v.Url) : "Hacker tried " + v.Url + ": not found", false);
                }
                if (n.KeysFound > o.KeysFound) Add("The hacker found a key (" + n.KeysFound + " of " + PcState.TotalKeys + ")", false);
                if (n.PcOn != o.PcOn) Add(n.PcOn ? "The hacker's PC is on" : "The hacker's PC is off", false);
                else if (n.BrowserOpen != o.BrowserOpen) Add(n.BrowserOpen ? "The hacker opened the browser" : "The hacker closed the browser", false);
            }
            lastPc = n;
        }

        /// <summary>The operator sees where it happened: the camera nearest to the hacker's last known position.</summary>
        void CutToHost()
        {
            if (HostAvatar == null || board.Count == 0) return;
            int i = AnchorFile.Nearest(board.Cameras, HostAvatar.Head.X, HostAvatar.Head.Y, HostAvatar.Head.Z);
            if (i < 0) return;
            KillCamera = i;
            Select(i);
            MpLog.Info("the hacker died: the console cuts to camera " + (i + 1) + " (" + board.Cameras[i].Name + ")");
        }

        public void OnHostAvatar(AvatarStateMsg m)
        {
            HostAvatar = m;
        }

        /// <summary>Sends a request; false when there is no connection or the same action is still waiting.</summary>
        public bool Request(MpSession s, RemoteAction a, int light, string text)
        {
            if (!s.IsGuestActive || s.Guest == null || !s.Guest.IsConnected) return false;
            if (tracker.IsOpen(a)) return false;
            RequestMsg r = tracker.Create(a, light, text, MpSession.Now);
            if (!s.Guest.Send(r))
            {
                double unused;
                tracker.Match(new RequestResultMsg { Id = r.Id }, MpSession.Now, out unused);
                return false;
            }
            MpLog.Info("operator request #" + r.Id + ": " + a + (a == RemoteAction.ToggleLight ? " " + light : ""));
            return true;
        }

        void OnResult(RequestResultMsg res)
        {
            double secs;
            RequestMsg r = tracker.Match(res, MpSession.Now, out secs);
            if (r == null) return;
            LastResult = res;
            LastResultSeconds = secs;
            string what = r.Action == RemoteAction.ToggleLight ? "Lights (" + LabelOf(r.Light) + ")" : Capital(RequestValidator.ActionText(r.Action));
            if (res.Accepted)
            {
                ResultsOk++;
                Add(what + ": done", false);
                if (r.Action == RemoteAction.FakeKnock) TryKnockLocally();
            }
            else
            {
                ResultsRefused++;
                Add(what + ": refused, " + RequestValidator.Describe(res.Reason) + (string.IsNullOrEmpty(res.Detail) ? "" : " (" + res.Detail + ")"), false);
            }
        }

        /// <summary>The knock happened at the host's main door; the guest's world plays it at the same door.</summary>
        internal static void TryKnockLocally()
        {
            try
            {
                Replay.Begin();
                OperatorHost.Knock();
            }
            catch (Exception e)
            {
                MpLog.Warn("could not replay the knock: " + e.Message);
            }
            finally
            {
                Replay.End();
            }
        }

        /// <summary>
        /// The number the console shows for a sensor: its place among the placed sensors (1..n), 0 when it is not in the
        /// last state. The slot on the wire is the host's pool index, which counts owned sensors that are not placed.
        /// </summary>
        public int SensorNumber(byte slot)
        {
            if (hostState == null) return 0;
            for (int i = 0; i < hostState.Sensors.Count; i++)
                if (hostState.Sensors[i].Slot == slot) return i + 1;
            return 0;
        }

        public string LabelOf(int light)
        {
            string l;
            return lightLabels.TryGetValue(light, out l) ? l : "switch " + light;
        }

        static string Capital(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>A line from elsewhere for the console's event log (the cheats).</summary>
        public void Note(string text, bool alert) { Add(text, alert); }

        void Add(string text, bool alert)
        {
            log.Add(new LogLine { Clock = ClockText, Text = text, Alert = alert });
            while (log.Count > MaxLog) log.RemoveAt(0);
        }

        void LogStateChanges()
        {
            OperatorState o = lastHostState, n = hostState;
            if (o != null)
            {
                if (n.Sensors.Count > o.Sensors.Count) Add("A motion sensor was placed (" + n.Sensors.Count + " placed)", false);
                else if (n.Sensors.Count < o.Sensors.Count) Add("A motion sensor was picked up (" + n.Sensors.Count + " placed)", false);
                if (n.BeingHacked && !o.BeingHacked) Add("The hacker is being hacked", true);
                if (n.OwnsPoliceScanner && !o.OwnsPoliceScanner) Add("The hacker has a police scanner now", false);
                if (n.RemoteActionsEnabled != o.RemoteActionsEnabled) Add(n.RemoteActionsEnabled ? "The host allows remote actions again" : "The host turned remote actions off", !n.RemoteActionsEnabled);
            }
            lastHostState = n.Clone();
        }

        void LogWorldChanges(WorldState t)
        {
            if (lastTarget != null)
            {
                if (t.PowerOn != lastTarget.PowerOn) Add(t.PowerOn ? "Power is back" : "Blackout: the apartment's cameras lost power", !t.PowerOn);
                DoorState a, b;
                if (t.Doors.TryGetValue(RequestValidator.MainDoor, out a) && lastTarget.Doors.TryGetValue(RequestValidator.MainDoor, out b))
                {
                    if (a.Open != b.Open) Add(a.Open ? "The main door opened" : "The main door closed", false);
                    if (a.Locked != b.Locked) Add(a.Locked ? "The main door is locked" : "The main door is unlocked", false);
                }
                if (t.EnemyState != lastTarget.EnemyState && t.EnemyState == ThreatBoard.EnemyLocked) Add("The night is over", false);
                lastTarget.CopyFrom(t);
            }
            else
            {
                lastTarget = t.Clone();
            }
        }

        public void Select(int i)
        {
            board.Select(i);
        }

        /// <summary>Shows another page of thumbnails (the big view stays).</summary>
        public void ShowPage(int p)
        {
            board.ShowPage(p);
        }

        public void Update(MpSession s, GuestMirror gm)
        {
            if (GameBridge.Phase != GamePhase.Live)
            {
                if (Engaged || wasLive) Disengage();
                wasLive = false;
                return;
            }
            // Once on, the console stays for the rest of this world, also if the session ends (like the mirror world).
            bool guardDown = s.Mode == ModeId.Guard && s.Role == Role.Guest && gm.MirrorWorld && GuardDownView;
            bool console = (s.Mode == ModeId.Operator || s.Mode == ModeId.Director) && s.Role == Role.Guest && gm.MirrorWorld;
            if (!Engaged && !console && !guardDown) return;
            if (!wasLive)
            {
                wasLive = true;
                liveSince = Time.realtimeSinceStartup;
            }
            Connected = s.Guest != null && s.Guest.IsConnected;
            if (Connected != wasConnected)
            {
                if (Engaged) Add(Connected ? "Connected to the host" : "Connection to the host lost, reconnecting...", !Connected);
                if (Connected) anomalies.Reconnected();
                wasConnected = Connected;
            }
            HostWorld = gm.Mirror.HasSnapshot ? gm.Mirror.Target : null;
            if (HostWorld != null) LogWorldChanges(HostWorld);
            foreach (RequestMsg r in tracker.Expire(MpSession.Now))
                Add(Capital(RequestValidator.ActionText(r.Action)) + ": " + RequestValidator.Describe(RequestReason.NoAnswer), false);

            if (!Engaged)
            {
                PLAYER_STATE ps = StateManager.PlayerState;
                bool settled = ps != PLAYER_STATE.STAGING && ps != PLAYER_STATE.BUSY;
                if (settled || guardDown || Time.realtimeSinceStartup - liveSince > EngageAfter) Engage();
                return;
            }
            if (Time.realtimeSinceStartup - lastRelock > 1f) Relock();
            if (lightLabels.Count != gm.Objects.Lights.Count) BuildLightLabels(gm);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            UpdateFeeds();
            if (markerGate.Due(Time.realtimeSinceStartup)) UpdateMarkers();
            anomalies.Update(s, board.Selected);
            while (anomalies.Notes.Count > 0)
            {
                KeyValuePair<string, bool> n = anomalies.Notes.Dequeue();
                Add(n.Key, n.Value);
            }
        }

        /// <summary>
        /// One darkness probe and one thumbnail at most per frame, each at its own low rate; the big view is the main camera
        /// (always live), switched to IR when its camera is dark.
        /// </summary>
        void UpdateFeeds()
        {
            double now = Time.realtimeSinceStartup;
            bool on = BreakerOn;
            if (board.Page != shownPage)
            {
                feeds.ClearSlots();
                shownPage = board.Page;
            }
            bool ir = Plugin.Instance.Cfg.NightVision.Value && nightVision.Available;
            if (ir && probeGate.Due(now))
            {
                int c = board.NextProbe(on);
                if (c >= 0 && board.Signal(c).Measure(feeds.ProbeMean(c), now) && c == board.Selected)
                    Add("CAM " + (c + 1) + " " + board.Cameras[c].Name + (board.Signal(c).Dark ? ": dark, infrared on" : ": light again, infrared off"), false);
            }
            if (!ir) board.ResetSignals();
            thumbGate.PerSecond = Mathf.Clamp(Plugin.Instance.Cfg.ThumbnailsPerSecond.Value, 0.5f, 60f);
            if (thumbGate.Due(now))
            {
                int c = board.NextThumbnail(on);
                // camera faults (anomalies): a frozen feed is not refreshed, a "wrong room" one shows another camera's spot
                if (c >= 0 && !anomalies.Stage.Frozen(c))
                {
                    int src = anomalies.Stage.SourceOf(c);
                    feeds.RenderThumb(c, board.SlotOf(c), SignalOf(c) == FeedSignal.Infrared, src != c ? src : -1);
                }
            }
            nightVision.SetMainActive(SignalOf(board.Selected) == FeedSignal.Infrared);
        }

        /// <summary>The map's markers: the hacker, the visible threat actors of the M4 mirror, the placed motion sensors.</summary>
        void UpdateMarkers()
        {
            var raw = new List<MapMarker>();
            if (HostAvatar != null) MapMarkers.Add(raw, map, MarkerKind.Hacker, "Hacker", HostAvatar.Head.X, HostAvatar.Head.Y, HostAvatar.Head.Z, HostAvatar.Location);
            ThreatActorsGuest actors = Plugin.Instance.ActorsGuest;
            byte enemy = HostWorld != null ? HostWorld.EnemyState : ThreatBoard.EnemyIdle;
            if (actors != null)
                foreach (ActorDef d in actors.Registry.All)
                {
                    MarkerKind k;
                    if (!MapMarkers.KindOfActor(d.Id, out k) || !MapMarkers.ThreatLive(k, enemy, threats.IsActive(MapMarkers.ThreatOf(k))) || !Shown(d)) continue;
                    Vector3 p = d.Root.position;
                    MapMarkers.Add(raw, map, k, null, p.x, p.y, p.z, BuildingModel.LocNone);
                }
            if (hostState != null)
                for (int i = 0; i < hostState.Sensors.Count; i++)
                {
                    SensorInfo s = hostState.Sensors[i];
                    MapMarkers.Add(raw, map, MarkerKind.Sensor, "S" + (i + 1), s.X, s.Y, s.Z, s.Location);
                }
            markers = MapMarkers.Merge(raw);
        }

        /// <summary>An actor the operator could see: active with a renderer switched on.</summary>
        static bool Shown(ActorDef d)
        {
            if (d.Root == null || !d.Root.gameObject.activeInHierarchy) return false;
            foreach (Renderer r in d.Renderers)
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) return true;
            return false;
        }

        /// <summary>After the game's own updates: the main camera stays on the selected camera.</summary>
        public void LateUpdate()
        {
            if (!Engaged || main == null || board.Count == 0) return;
            int src = anomalies.Stage.SourceOf(board.Selected); // a "wrong room" fault: the big view stands at the other camera
            AnchorSpec a = board.Cameras[src >= 0 && src < board.Count ? src : board.Selected];
            Transform t = main.transform;
            if (t.parent != null) t.SetParent(null, true);
            t.position = CameraAnchors.Position(a);
            t.rotation = CameraAnchors.Rotation(a);
            main.fieldOfView = a.Fov;
            viewLods.StandAt(t.position);
            ApplyPicture(a.Fov);
        }

        /// <summary>
        /// The main camera still renders the whole screen; a physical camera's sensor and lens shift put the camera's own
        /// frame into the picture. Not a projection matrix: the game's post-processing resets that before every render, while
        /// the reset projection of a physical camera is rebuilt from its sensor, focal length and shift.
        /// </summary>
        void ApplyPicture(float fov)
        {
            if (Picture == null)
            {
                PlainLens(fov);
                return;
            }
            Rect p = Picture.Value;
            double l, r, b, top;
            PictureFrustum.Extents(fov, ConsoleLayout.PictureAspect, p.x, p.y, p.width, p.height, out l, out r, out b, out top);
            main.usePhysicalProperties = true;
            main.focalLength = LensFocal;
            main.sensorSize = new Vector2((float)((r - l) * LensFocal), (float)((top - b) * LensFocal));
            main.lensShift = new Vector2((float)((r + l) / (2 * (r - l))), (float)((top + b) / (2 * (top - b))));
        }

        const float LensFocal = 50f;

        void PlainLens(float fov)
        {
            if (main.usePhysicalProperties)
            {
                main.lensShift = Vector2.zero;
                main.usePhysicalProperties = false;
            }
            main.fieldOfView = fov;
        }

        void Engage()
        {
            if (!CameraManager.Get(CAMERA_ID.MAIN, out main) || main == null)
            {
                main = null;
                return;
            }
            List<AnchorSpec> anchors = CameraAnchors.Load();
            board = new CameraBoard(anchors);
            board.Select(0);
            shownPage = -1;
            cameraIcons = map.CameraIcons(anchors);
            controllers.Clear();
            controllers.AddRange(UnityEngine.Object.FindObjectsOfType<baseController>());
            Relock();
            try
            {
                if (GameManager.BehaviourManager != null && GameManager.BehaviourManager.CrossHairBehaviour != null)
                    GameManager.BehaviourManager.CrossHairBehaviour.HideCrossHairGroup();
            }
            catch (Exception e)
            {
                MpLog.Warn("operator: could not hide the crosshair: " + e.Message);
            }
            fovBefore = main.fieldOfView;
            // The big view is a CCTV camera, not the hacker's eye: without the game's post-processing layer (grading, exposure,
            // film grain, TAA) it looks like the camera's feed, the picture the anomalies' visibility is measured on (review M-2).
            postFx.Clear();
            foreach (Behaviour b in main.GetComponents<Behaviour>())
                if (b != null && b.enabled && b.GetType().Name == "PostProcessLayer")
                {
                    b.enabled = false;
                    postFx.Add(b);
                }
            main.transform.SetParent(null, true);
            nightVision.Build();
            nightVision.AttachMain(main);
            // after the IR effect, so the blur covers the big view's final picture (decisions R86)
            faceBlur = main.gameObject.GetComponent<Avatar.FaceBlurEffect>() ?? main.gameObject.AddComponent<Avatar.FaceBlurEffect>();
            feeds.Build(anchors, main, nightVision, Math.Max(1, Plugin.Instance.Cfg.FeedMemoryMB.Value) * 1024L * 1024L);
            MpSession ms = Plugin.Instance.Session;
            anomalies.SignalOf = SignalOf;
            anomalies.Engage(main, feeds, anchors, ms.Guest != null && ms.Guest.Welcome != null ? ms.Guest.Welcome.Anomalies : null);
            Engaged = true;
            wasConnected = true;
            LateUpdate();
            MpLog.Info("operator console on: " + anchors.Count + " cameras on " + board.PageCount + " pages, thumbnails " + feeds.ThumbWidth + "x" + feeds.ThumbHeight
                + " (" + (feeds.TextureBytes / 1024) + " KB), night vision " + (nightVision.Available ? "ready" : nightVision.Problem) + ", post-processing layers off " + postFx.Count + ", player locked (" + StateManager.PlayerState + "), " + controllers.Count + " controllers");
            Add(GuardDownView ? "You are down: the cameras until the respawn (" + anchors.Count + " cameras)"
                : DirectorView ? "Director console on (" + anchors.Count + " cameras): the deck is on the right" : "Operator console on (" + anchors.Count + " cameras)", GuardDownView);
        }

        void Relock()
        {
            lastRelock = Time.realtimeSinceStartup;
            foreach (baseController c in controllers) if (c != null) c.SetMasterLock(true);
            if (GameManager.InteractionManager != null) GameManager.InteractionManager.LockInteraction();
        }

        void BuildLightLabels(GuestMirror gm)
        {
            lightLabels = Rooms.LightLabels(gm.Objects.Lights);
            lightOrder.Clear();
            lightOrder.AddRange(lightLabels.Keys);
            lightOrder.Sort((a, b) => string.CompareOrdinal(lightLabels[a], lightLabels[b]));
        }

        void Disengage()
        {
            if (Engaged) MpLog.Info("operator console off");
            Engaged = false;
            if (main != null) PlainLens(fovBefore);
            viewLods.Release();
            foreach (Behaviour b in postFx) if (b != null) b.enabled = true;
            postFx.Clear();
            anomalies.Disengage();
            feeds.Destroy();
            nightVision.Destroy();
            if (faceBlur != null) UnityEngine.Object.Destroy(faceBlur);
            faceBlur = null;
            markers = new List<MapMarker>();
            controllers.Clear();
            tracker.Clear();
            threats.Reset();
            KillCamera = -1;
            lightLabels.Clear();
            lightOrder.Clear();
            log.Clear();
            hostState = null;
            lastHostState = null;
            pc = null;
            lastPc = null;
            traceWatch.Reset();
            lastTarget = null;
            HostWorld = null;
            HostAvatar = null;
            main = null;
        }
    }
}
