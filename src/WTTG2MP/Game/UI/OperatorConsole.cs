using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// The operator's security console (plan M3, uGUI since 0.8.0). The selected camera fills the screen (it is the game's
    /// own main camera); over it sits a CCTV overlay (blinking REC, camera tag and name, floor, a VHS time stamp, the IR
    /// badge, scanlines and grain, "NO SIGNAL" static during a blackout, a glitch on threat events). Dark-glass panels: the
    /// left one has two tabs (key M), the building map (click a camera to show it) and the hacker's PC; the right one the
    /// hacker's status, the remote actions, the motion sensors and the event log. The visible page of camera feeds is a strip
    /// at the bottom (click or keys 1-9; page tabs above it, PageUp/PageDown). Layout from Core <see cref="ConsoleLayout"/>,
    /// content from the view-models (BuildingMapLayout, MapMarkers, CameraBoard, PcState): this class only builds and
    /// refreshes the uGUI objects.
    /// </summary>
    internal sealed partial class OperatorConsole
    {
        const float TextHz = 10f;

        readonly MpSession session;
        readonly OperatorGuest op;
        readonly GlitchModel glitch = new GlitchModel(1011);
        readonly ScreenGlitch screenGlitch = new ScreenGlitch();
        string pingText = "Check the cameras!";
        /// <summary>The left panel's tab: 0 the building map, 1 the hacker's PC, 2 the cheats (only while cheats are on).</summary>
        int leftTab;
        /// <summary>The console was built with the CHEATS tab (it is rebuilt when the host's cheat switch changes).</summary>
        bool builtCheats;
        /// <summary>The console was built in the director role (mode B: the deck instead of the remote actions).</summary>
        bool builtDirector;

        RectTransform fxLayer, mainLayer, topLayer;
        ConsoleLayout layout;
        float builtW, builtH;
        float nextText;
        string lastBanner;
        int lastThreatEvents, lastTrips;
        bool lastKill;

        public OperatorConsole(MpSession session, OperatorGuest op)
        {
            this.session = session;
            this.op = op;
        }

        /// <summary>The console is shown (for the smoke checks and the lobby window).</summary>
        public bool Visible { get { return op.Engaged && mainLayer != null; } }
        /// <summary>Canvas units to screen pixels.</summary>
        public float Scale { get { return UiRoot.Get().Scale; } }
        /// <summary>The left panel shows the building map (else the hacker's PC, or the cheats).</summary>
        public bool ShowMap
        {
            get { return leftTab == 0; }
            set
            {
                leftTab = value ? 0 : 1;
                if (leftTabs != null) ApplyLeftTab();
            }
        }

        /// <summary>The left panel shows the cheats (F9 on the operator's side; only while the host allows cheats).</summary>
        public bool ShowCheats
        {
            get { return leftTab == 2; }
            set
            {
                leftTab = value && CheatsOn ? 2 : 0;
                if (leftTabs != null) ApplyLeftTab();
            }
        }

        static bool CheatsOn { get { return Plugin.Instance.Cheats != null && Plugin.Instance.Cheats.Enabled; } }
        public GlitchModel Glitch { get { return glitch; } }
        public ScreenGlitch BigViewGlitch { get { return screenGlitch; } }
        /// <summary>The camera's whole frame on the console, in canvas units (smoke: the screen's picture differences).</summary>
        public UiRect PictureRect { get { return layout != null ? layout.Picture : default(UiRect); } }
        /// <summary>The console's own UI can be hidden (smoke: frame rate with and without it).</summary>
        public bool Hidden { get; set; }

        public void Update()
        {
            if (!op.Engaged || UiRoot.Typing) return;
            for (int k = 0; k < 9; k++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + k) || Input.GetKeyDown(KeyCode.Keypad1 + k))
                {
                    int cam = op.Board.CameraForKey(k);
                    if (cam >= 0) op.Select(cam);
                }
            if (Input.GetKeyDown(KeyCode.PageDown) || Input.GetKeyDown(KeyCode.RightBracket)) op.ShowPage(op.Board.Page + 1);
            if (Input.GetKeyDown(KeyCode.PageUp) || Input.GetKeyDown(KeyCode.LeftBracket)) op.ShowPage(op.Board.Page - 1);
            if (Input.GetKeyDown(KeyCode.M)) ShowMap = !ShowMap;
            DirectorKeys();
            ReportKeys();
        }

        /// <summary>After the game's updates and the camera rig: build, refresh or tear down the console.</summary>
        public void Tick()
        {
            if (!op.Engaged)
            {
                if (mainLayer != null) Teardown();
                return;
            }
            UiRoot root = UiRoot.Get();
            if (mainLayer == null || Mathf.Abs(root.Width - builtW) > 0.5f || Mathf.Abs(root.Height - builtH) > 0.5f || builtCheats != CheatsOn || builtDirector != op.DirectorView) Build(root);
            bool show = !Hidden;
            if (mainLayer.gameObject.activeSelf != show)
            {
                fxLayer.gameObject.SetActive(show);
                mainLayer.gameObject.SetActive(show);
                topLayer.gameObject.SetActive(show);
            }
            Threats();
            float g = glitch.Intensity(Time.unscaledTime);
            screenGlitch.Set(show ? g : 0f);
            if (!show) return;
            bool texts = Time.unscaledTime >= nextText;
            if (texts) nextText = Time.unscaledTime + 1f / TextHz;
            TickFrame(g, texts);
            TickStrip(texts);
            TickLeft(texts);
            TickRight(texts);
            TickReport(texts);
            TickDeck(texts);
        }

        /// <summary>A threat event, a new banner, a sensor trip or the hacker's death pulse the glitch; a running threat keeps it alive.</summary>
        void Threats()
        {
            double now = Time.unscaledTime;
            string banner = op.Banner;
            bool kill = op.KillBanner != null;
            if (banner != null && banner != lastBanner) glitch.Trigger(now, 1f);
            if (op.ThreatEventsReceived > lastThreatEvents && lastThreatEvents > 0) glitch.Trigger(now, 0.6f);
            if (op.TripsReceived > lastTrips) glitch.Trigger(now, 0.45f);
            if (kill && !lastKill) glitch.Trigger(now, 1f);
            lastBanner = banner;
            lastKill = kill;
            lastThreatEvents = op.ThreatEventsReceived;
            lastTrips = op.TripsReceived;
            glitch.SetSustained(banner != null || kill, now);
        }

        /// <summary>Re-fires the threat glitch at full strength (smoke screenshots).</summary>
        public void PulseGlitch()
        {
            glitch.Trigger(Time.unscaledTime, 1f);
        }

        void Build(UiRoot root)
        {
            Teardown();
            builtW = root.Width;
            builtH = root.Height;
            builtCheats = CheatsOn;
            builtDirector = op.DirectorView;
            if (!builtCheats && leftTab == 2) leftTab = 0;
            layout = ConsoleLayout.For(builtW, builtH);
            fxLayer = root.Layer("ConsoleFx", 0);
            mainLayer = root.Layer("Console", 1);
            topLayer = root.Layer("ConsoleTop", 2);
            BuildFrame();
            BuildStrip();
            BuildLeft();
            BuildRight();
            BuildReport();
            if (builtDirector) BuildDirectorTop();
            float px, py, pw, ph;
            layout.PictureViewport(out px, out py, out pw, out ph);
            op.Picture = new Rect(px, py, pw, ph);
            screenGlitch.Build();
            Camera cam;
            if (CameraManager.Get(CAMERA_ID.MAIN, out cam)) screenGlitch.Attach(cam);
            nextText = 0f;
            lastThreatEvents = op.ThreatEventsReceived;
            lastTrips = op.TripsReceived;
            MpLog.Info("operator console UI built (canvas " + builtW.ToString("0") + "x" + builtH.ToString("0") + ", scale " + root.Scale.ToString("0.00")
                + ", " + UiTheme.FontSummary + ", big-view glitch " + (screenGlitch.Available ? "ready" : "overlay only") + ")");
        }

        void Teardown()
        {
            op.Picture = null;
            screenGlitch.Destroy();
            foreach (RectTransform l in new[] { fxLayer, mainLayer, topLayer })
                if (l != null) Object.Destroy(l.gameObject);
            fxLayer = mainLayer = topLayer = null;
            ClearRefs();
        }

        void ClearRefs()
        {
            leftTabs = null;
            foldButton = null;
            cheatView = null;
            thumbs.Clear();
            pageTabs = null;
            pageTabCount = -1;
            lightRows.Clear();
            logRows.Clear();
            logShownCount = -1;
            lightRowCount = -1;
            mapCamIcons.Clear();
            markerViews.Clear();
            areaLabels.Clear();
            markerRects.Clear();
            shownMarkers = null;
            siteRows.Clear();
            visitRows.Clear();
            typeButtons.Clear();
            lastSelectedForCard = -1;
            deckRows.Clear();
            aimButtons.Clear();
            deckRoot = budgetRt = dirSumRt = null;
        }

        static string FloorText(int floor)
        {
            return floor == 0 ? "STREET" : "FLOOR " + floor;
        }

        bool HostPaused { get { return session.Guest != null && session.Guest.HostPaused; } }

        // ------------------------------------------------------------ frame: CCTV overlay, top bar, banners

        CrtOverlay crt;
        NoSignal bigNoSignal;
        GlitchBands bands;
        Image rec;
        Text camTag, camName, vhsTime, vhsMode, irWord;
        UBadge irBadge;
        Text topTitle, topLink, topPeer;
        Image linkDot;
        RectTransform bannerRt, killRt;
        Text bannerText, killText, lostText;
        Image bannerGlow, bannerIcon;
        CanvasGroup bannerGroup;
        float bannerShownAt = -1f;

        void BuildFrame()
        {
            ConsoleLayout l = layout;
            // Around the picture a dark plate: the main camera renders the whole screen with a widened projection, and only
            // the picture is the camera's own frame (the feed's frame, review anomalies M-2).
            UiRect p = l.Picture;
            Plate(0f, 0f, l.Width, p.Y);
            Plate(0f, p.Bottom, l.Width, l.Height - p.Bottom);
            Plate(0f, p.Y, p.X, p.H);
            Plate(p.Right, p.Y, l.Width - p.Right, p.H);
            // Under the panels: the picture's CRT look, the blackout static and the glitch bands. The grain and the bands
            // stay inside the picture: the panels are translucent and would show them under their small text and buttons.
            crt = new CrtOverlay(fxLayer, "Crt", 0.13f, 0.03f, 0.5f);
            Ui.Fill(crt.Rt);
            crt.ClipGrain(p);
            bigNoSignal = new NoSignal(fxLayer, "NoSignal", 64, true);
            Ui.Place(bigNoSignal.Rt, p);
            bigNoSignal.SetActive(false);
            bands = new GlitchBands(fxLayer, 10);
            Ui.Place(bands.Rt, p);

            // Viewfinder corners around the picture.
            Corner(p.X + 6f, p.Y + 6f, 0f);
            Corner(p.Right - 6f, p.Y + 6f, -90f);
            Corner(p.Right - 6f, p.Bottom - 6f, 180f);
            Corner(p.X + 6f, p.Bottom - 6f, 90f);
            UiRect v = l.View;

            // The camera's on-screen display.
            RectTransform osd = Ui.Place(Ui.Rect(topLayer, "Osd"), v.X + 18f, v.Y + 16f, v.W - 36f, v.H - 32f);
            rec = Ui.Image(osd, "Rec", UiTheme.Circle, UiTheme.C(Palette.Rec));
            Ui.Place(rec.rectTransform, 0f, 6f, 16f, 16f);
            Text recWord = Ui.Text(osd, "RecWord", "REC", 22, UiTheme.C(Palette.Osd), TextAnchor.MiddleLeft, FontRole.Osd, true);
            recWord.fontStyle = FontStyle.Bold;
            Ui.Place(recWord.rectTransform, 22f, 0f, 70f, 28f);
            camTag = Ui.Text(osd, "CamTag", "CAM 01", 22, UiTheme.C(Palette.Osd), TextAnchor.MiddleLeft, FontRole.Osd, true);
            camTag.fontStyle = FontStyle.Bold;
            Ui.Place(camTag.rectTransform, 92f, 0f, 140f, 28f);
            irBadge = new UBadge(osd, "IR", Palette.Infrared, 210f, 4f, 34f, 20f, 13);
            irWord = Ui.Text(osd, "IrWord", "NIGHT VISION", 13, UiTheme.C(Palette.Infrared), TextAnchor.MiddleLeft, FontRole.Osd, true);
            Ui.Place(irWord.rectTransform, 250f, 4f, 160f, 20f);
            camName = Ui.Text(osd, "CamName", "", 16, UiTheme.C(Palette.Osd), TextAnchor.MiddleLeft, FontRole.Osd, true);
            camName.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(camName.rectTransform, 0f, 30f, v.W - 300f, 22f);
            vhsTime = Ui.Text(osd, "Vhs", "", 22, UiTheme.C(Palette.Osd), TextAnchor.MiddleRight, FontRole.Osd, true);
            vhsTime.fontStyle = FontStyle.Bold;
            Ui.Place(vhsTime.rectTransform, v.W - 36f - 260f, 0f, 260f, 28f);
            vhsMode = Ui.Text(osd, "VhsMode", "SP  ▶ PLAY", 14, UiTheme.C(Palette.Osd), TextAnchor.MiddleRight, FontRole.Osd, true);
            Ui.Place(vhsMode.rectTransform, v.W - 36f - 260f, 30f, 260f, 20f);
            Text bottomLeft = Ui.Text(osd, "Feed", "WTTG2MP SECURITY  //  " + Plugin.Version, 12, UiTheme.C(Palette.Osd, 0.7f), TextAnchor.LowerLeft, FontRole.Osd, true);
            Ui.Place(bottomLeft.rectTransform, 0f, v.H - 32f - 20f, 360f, 20f);

            // Top bar: the program's window title in the game OS style, the link and the peer.
            RectTransform bar = Ui.Glass(mainLayer, "TopBar", 0, true, Palette.GlassDeep);
            Ui.Place(bar, l.TopBar);
            Image accent = Ui.Image(bar, "Accent", UiTheme.White, UiTheme.C(Palette.Accent, 0.7f));
            Ui.Place(accent.rectTransform, 0f, l.TopBar.H - 1.5f, l.Width, 1.5f);
            Image appIcon = Ui.Icon(bar, UiIcon.Camera, UiTheme.C(Palette.Accent));
            Ui.Place(appIcon.rectTransform, 14f, 11f, 22f, 22f);
            topTitle = Ui.Text(bar, "Title", op.DirectorView ? "Director.exe" : "Operator.exe", 17, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Os);
            topTitle.fontStyle = FontStyle.Bold;
            Ui.Place(topTitle.rectTransform, 44f, 0f, 160f, l.TopBar.H);
            Text sub = Ui.Text(bar, "Sub", op.DirectorView ? "THE DIRECTOR  ·  THREAT DECK  ·  CAMERAS" : "SECURITY CONSOLE  ·  BUILDING SURVEILLANCE", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            sub.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(sub.rectTransform, 170f, 0f, 420f, l.TopBar.H);
            linkDot = Ui.Image(bar, "LinkDot", UiTheme.Circle, UiTheme.C(Palette.Ok));
            Ui.Place(linkDot.rectTransform, l.Width - 452f, 17f, 10f, 10f);
            topLink = Ui.Text(bar, "Link", "", 13, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            Ui.Place(topLink.rectTransform, l.Width - 436f, 0f, 190f, l.TopBar.H);
            topPeer = Ui.Text(bar, "Peer", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Body);
            Ui.Place(topPeer.rectTransform, l.Width - 250f, 0f, 236f, l.TopBar.H);

            // Threat banner (slides down, glows, icon blinks), the kill banner, the lost connection line.
            bannerRt = Ui.Place(Ui.Rect(topLayer, "Banner"), l.Banner);
            bannerGroup = bannerRt.gameObject.AddComponent<CanvasGroup>();
            bannerGroup.blocksRaycasts = false;
            bannerGlow = Ui.Image(bannerRt, "Glow", UiTheme.Glow(), UiTheme.C(Palette.Danger, 0.5f));
            Ui.Fill(bannerGlow.rectTransform, -22f, -22f, -22f, -22f);
            RectTransform bb = Ui.Glass(bannerRt, "Body", 8, false, UiColor.Hex("#2A0A0BE6"));
            Ui.Fill(bb);
            Image edge = Ui.Image(bb, "DangerEdge", UiTheme.Outline(8, 1.6f), UiTheme.C(Palette.Danger, 0.9f));
            Ui.Fill(edge.rectTransform);
            bannerIcon = Ui.Icon(bb, UiIcon.Warning, UiTheme.C(Palette.Danger));
            Ui.Place(bannerIcon.rectTransform, 14f, 9f, 26f, 26f);
            bannerText = Ui.Text(bb, "Text", "", 20, UiTheme.C(Palette.Text), TextAnchor.MiddleCenter, FontRole.Display, true);
            bannerText.fontStyle = FontStyle.Bold;
            Ui.Fill(bannerText.rectTransform, 48f, 0f, 48f, 0f);
            Ui.SetActive(bannerRt, false);

            killRt = Ui.Place(Ui.Rect(topLayer, "Kill"), l.KillBanner);
            Image kg = Ui.Image(killRt, "Glow", UiTheme.Glow(), UiTheme.C(Palette.Danger, 0.6f));
            Ui.Fill(kg.rectTransform, -26f, -26f, -26f, -26f);
            RectTransform kb = Ui.Glass(killRt, "Body", 8, false, UiColor.Hex("#000000F0"));
            Ui.Fill(kb);
            Image ke = Ui.Image(kb, "Edge", UiTheme.Outline(8, 2f), UiTheme.C(Palette.Danger));
            Ui.Fill(ke.rectTransform);
            Image skull = Ui.Icon(kb, UiIcon.Skull, UiTheme.C(Palette.Danger));
            Ui.Place(skull.rectTransform, 18f, 13f, 48f, 48f);
            killText = Ui.Text(kb, "Text", "", 30, UiTheme.C(Palette.Danger), TextAnchor.MiddleCenter, FontRole.Display, true);
            killText.fontStyle = FontStyle.Bold;
            killText.resizeTextForBestFit = true;
            killText.resizeTextMinSize = 16;
            killText.resizeTextMaxSize = 30;
            Ui.Fill(killText.rectTransform, 76f, 6f, 24f, 6f);
            Ui.SetActive(killRt, false);

            lostText = Ui.Text(topLayer, "Lost", "CONNECTION TO THE HOST LOST  ·  RECONNECTING...", 15, UiTheme.C(Palette.Warn), TextAnchor.MiddleCenter, FontRole.Osd, true);
            Ui.Place(lostText.rectTransform, l.Banner.X - 40f, l.Banner.Y - 30f, l.Banner.W + 80f, 24f);
            Ui.SetActive(lostText, false);
        }

        void Plate(float x, float y, float w, float h)
        {
            if (w <= 0f || h <= 0f) return;
            Image plate = Ui.Image(fxLayer, "Plate", UiTheme.White, UiTheme.C(Palette.Surround));
            Ui.Place(plate.rectTransform, x, y, w, h);
            plate.raycastTarget = false;
        }

        void Corner(float x, float y, float angle)
        {
            Image c = Ui.Image(topLayer, "Corner", UiTheme.Bracket, UiTheme.C(Palette.Osd, 0.75f));
            RectTransform rt = c.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(34f, 34f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        void TickFrame(float glitchNow, bool texts)
        {
            crt.Tick();
            FeedSignal sig = op.SignalOf(op.Selected);
            bool dark = sig == FeedSignal.NoSignal;
            bigNoSignal.SetActive(dark);
            bigNoSignal.Tick();
            bands.Tick(glitch, glitchNow);
            crt.GrainAlpha = 0.03f + 0.22f * glitchNow;
            float t = Time.unscaledTime;
            Ui.Tint(rec, UiTheme.C(Palette.Rec, UiMotion.Blink(t, 1f) ? 1f : 0.12f));
            bool ir = sig == FeedSignal.Infrared;
            irBadge.SetActive(ir);
            Ui.SetActive(irWord, ir);

            // Banners every frame (animations), texts at the text rate.
            string banner = op.Banner;
            bool showBanner = banner != null;
            if (showBanner && !bannerRt.gameObject.activeSelf) bannerShownAt = t;
            Ui.SetActive(bannerRt, showBanner);
            if (showBanner)
            {
                float age = t - bannerShownAt;
                float slide = UiMotion.EaseOutCubic(age / 0.35f);
                bannerRt.anchoredPosition = new Vector2(layout.Banner.X + (glitchNow > 0.3f ? (UiMotion.Hash01((int)(t * 30f)) - 0.5f) * 14f * glitchNow : 0f), -(layout.Banner.Y - 30f * (1f - slide)));
                bannerGroup.alpha = slide;
                Ui.Tint(bannerGlow, UiTheme.C(Palette.Danger, 0.25f + 0.45f * UiMotion.Pulse(t, 0.9f)));
                Ui.Tint(bannerIcon, UiTheme.C(UiMotion.Blink(t, 1.5f) ? Palette.Danger : Palette.Text));
            }
            string kill = op.KillBanner;
            Ui.SetActive(killRt, kill != null);
            Ui.SetActive(lostText, !op.Connected);
            if (!op.Connected) Ui.Tint(lostText, UiTheme.C(Palette.Warn, UiMotion.Blink(t, 1f) ? 1f : 0.5f));
            if (!texts) return;

            AnchorSpec a = op.Anchors.Count > 0 ? op.Anchors[op.Selected] : null;
            Ui.Set(camTag, VhsClock.CamTag(op.Selected));
            Ui.Set(camName, a != null ? a.Name.ToUpperInvariant() + "   ·   " + FloorText(a.Floor) : "-");
            WorldState w = op.HostWorld;
            PcState pc = op.Pc;
            double into = 0, spm = 30;
            if (pc != null)
            {
                spm = pc.SecondsPerMinute;
                into = pc.IntoMinute + (HostPaused ? 0 : System.Math.Min(System.Math.Max(MpSession.Now - op.PcReceivedAt, 0), PcCountdown.MaxCarry));
            }
            if (!FrozenOnScreen()) Ui.Set(vhsTime, VhsClock.Text(w != null && w.HasClock, w != null ? w.Hour : 0, w != null ? w.Minute : 0, into, spm));
            Ui.Set(vhsMode, HostPaused ? "‖ PAUSE" : dark ? "SP  ■ STOP" : "SP  ▶ PLAY");
            if (showBanner) Ui.Set(bannerText, banner.ToUpperInvariant());
            if (kill != null) Ui.Set(killText, kill);

            bool up = op.Connected;
            Ui.Tint(linkDot, UiTheme.C(up ? Palette.Ok : Palette.Danger, up || UiMotion.Blink(t, 1f) ? 1f : 0.3f));
            double rtt = session.RttMs;
            Ui.Set(topLink, up ? "LINK  " + (rtt < 0 ? "--" : ((int)rtt).ToString()) + " ms" + (session.ViaSteam ? "  STEAM" : "  TCP") : "LINK LOST");
            Ui.Set(topPeer, "hacker: " + (session.PeerName ?? "-") + "   [" + Plugin.Instance.Cfg.MenuKey.Value + "] menu");
        }
    }
}
