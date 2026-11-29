using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// Host side notices of mode E: a short toast for every remote action the operator applied (bottom right, slides in
    /// and fades out) and a big warning banner when the operator pings the hacker (plan M3, owner answers).
    /// </summary>
    internal sealed class HostToasts
    {
        const float PingSeconds = 5f;

        readonly ToastQueue queue = new ToastQueue();
        readonly List<ToastView> views = new List<ToastView>();
        string ping;
        float pingAt = -100f;

        public int Shown { get; private set; }
        public string LastToast { get; private set; }
        public string LastPing { get { return ping; } }
        /// <summary>Mode B auto mode: the robot director plays the deck (a small line on the hacker's screen).</summary>
        public bool RobotPlaying { get; set; }
        public bool RobotLineVisible { get { return robotRt != null && robotRt.gameObject.activeSelf; } }
        public bool PingVisible { get { return ping != null && Time.realtimeSinceStartup - pingAt < PingSeconds; } }

        public void Show(string text)
        {
            Shown++;
            LastToast = text;
            queue.Add(text, ToastKind.Ok, Time.realtimeSinceStartup);
        }

        /// <summary>The hacker's cue at the anomalies' High stage (R57): a small grey toast, nothing else.</summary>
        public void ShowCue(string text)
        {
            Shown++;
            LastToast = text;
            queue.Add(text, ToastKind.Info, Time.realtimeSinceStartup);
        }

        /// <summary>The score card of the anomaly run on the host's screen (switch 3, R58), for 15 s.</summary>
        public void ShowScore(Core.Protocol.ScoreCard card)
        {
            score = card;
            scoreAt = Time.realtimeSinceStartup;
        }

        Core.Protocol.ScoreCard score;
        float scoreAt = -100f;
        const float ScoreSeconds = 15f;

        public bool ScoreVisible { get { return score != null && Time.realtimeSinceStartup - scoreAt < ScoreSeconds; } }

        /// <summary>Mode B: the run's summary card on the hacker's screen (owner answer 6a), for 25 s; the lobby keeps the last one.</summary>
        public void ShowSummary(Core.Director.DirectorSummary s)
        {
            summary = s;
            summaryAt = Time.realtimeSinceStartup;
        }

        Core.Director.DirectorSummary summary;
        float summaryAt = -100f;
        const float SummarySeconds = 25f;

        public bool SummaryVisible { get { return summary != null && Time.realtimeSinceStartup - summaryAt < SummarySeconds; } }
        public Core.Director.DirectorSummary LastSummary { get { return summary; } }
        public Core.Protocol.ScoreCard LastScore { get { return score; } }

        public void ShowPing(string from, string text)
        {
            ShowPing("OPERATOR", from, text);
        }

        /// <summary>The ping banner with another role's word (mode B: "DIRECTOR name: text").</summary>
        public void ShowPing(string role, string from, string text)
        {
            ping = role + " " + (from ?? "").ToUpperInvariant() + ": " + (string.IsNullOrEmpty(text) ? "LOOK AT THIS!" : text);
            pingAt = Time.realtimeSinceStartup;
        }

        // ------------------------------------------------------------ uGUI

        sealed class ToastSlot
        {
            public RectTransform Rt;
            public CanvasGroup Group;
            public Text Text;
            public Image Icon;
        }

        RectTransform layer;
        readonly List<ToastSlot> slots = new List<ToastSlot>();
        RectTransform pingRt;
        CanvasGroup pingGroup;
        Text pingText;
        Image pingIcon, pingGlow;

        public void Tick()
        {
            bool live = GameBridge.Phase == Core.Protocol.GamePhase.Live;
            float now = Time.realtimeSinceStartup;
            queue.Visible(now, views);
            bool any = (live && (views.Count > 0 || PingVisible || RobotPlaying)) || ScoreVisible || SummaryVisible;
            if (!any)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (layer == null) Build();
            if (!layer.gameObject.activeSelf) layer.gameObject.SetActive(true);
            UiRoot root = UiRoot.Get();
            float w = 430f, h = 44f;
            for (int i = 0; i < slots.Count; i++)
            {
                ToastSlot s = slots[i];
                bool on = i < views.Count;
                Ui.SetActive(s.Rt, on);
                if (!on) continue;
                ToastView v = views[i];
                // Newest at the bottom: slot 0 is the oldest, placed highest.
                float y = root.Height - 24f - (views.Count - i) * (h + 8f);
                float x = root.Width - 20f - w + (1f - v.Slide) * (w + 30f);
                Ui.Place(s.Rt, x, y, w, h);
                s.Group.alpha = v.Alpha;
                Ui.Set(s.Text, v.Text);
                bool info = v.Kind == ToastKind.Info;
                Ui.Tint(s.Icon, UiTheme.C(info ? Palette.TextDim : Palette.Ok));
                if (s.Icon.sprite != UiTheme.Icon(info ? UiIcon.Camera : UiIcon.Check)) s.Icon.sprite = UiTheme.Icon(info ? UiIcon.Camera : UiIcon.Check);
            }
            bool showRobot = live && RobotPlaying;
            Ui.SetActive(robotRt, showRobot);
            if (showRobot) Ui.Tint(robotIcon, UiTheme.C(Palette.Caution, 0.55f + 0.45f * UiMotion.Pulse(now, 1.5f)));
            bool showScore = ScoreVisible;
            Ui.SetActive(scoreRt, showScore);
            if (showScore)
            {
                float age = now - scoreAt;
                float sw = 460f, sh = 250f;
                Ui.Place(scoreRt, (root.Width - sw) * 0.5f, root.Height * 0.6f - 20f * (1f - UiMotion.EaseOutCubic(age / 0.35f)), sw, sh);
                scoreGroup.alpha = UiMotion.Envelope(age, 0.2f, ScoreSeconds, 0.8f);
                Ui.Set(scoreGrade, score.Grade);
                Ui.Set(scoreText, ScoreLines(score));
            }
            bool showSummary = SummaryVisible;
            Ui.SetActive(sumRt, showSummary);
            if (showSummary)
            {
                float age = now - summaryAt;
                float sw = Mathf.Min(640f, root.Width - 40f), sh = Mathf.Min(470f, root.Height - 40f);
                Ui.Place(sumRt, (root.Width - sw) * 0.5f, (root.Height - sh) * 0.5f - 20f * (1f - UiMotion.EaseOutCubic(age / 0.35f)), sw, sh);
                sumGroup.alpha = UiMotion.Envelope(age, 0.2f, SummarySeconds, 0.8f);
                Ui.Set(sumTitle, Core.Director.DirectorRun.ResultText(summary.Result));
                Ui.Tint(sumTitle, UiTheme.C(summary.Result == Core.Director.DirectorResult.HackerWon ? Palette.Ok : summary.Result == Core.Director.DirectorResult.DirectorWon ? Palette.Danger : Palette.Accent));
                Ui.Set(sumText, summary.Lines(true));
                Ui.Place(sumText.rectTransform, 20f, 48f, sw - 40f, sh - 60f);
            }
            bool showPing = PingVisible;
            Ui.SetActive(pingRt, showPing);
            if (showPing)
            {
                float age = now - pingAt;
                float pw = Mathf.Min(root.Width * 0.7f, 1100f);
                Ui.Place(pingRt, (root.Width - pw) * 0.5f, root.Height * 0.2f - 24f * (1f - UiMotion.EaseOutCubic(age / 0.3f)), pw, 78f);
                // blink twice a second for attention, then stay; fade at the end
                bool on = age > 2f || UiMotion.Blink(age, 2f);
                pingGroup.alpha = (on ? 1f : 0.35f) * UiMotion.Envelope(age, 0.1f, PingSeconds, 0.5f);
                Ui.Set(pingText, ping);
                Ui.Tint(pingGlow, UiTheme.C(Palette.Caution, 0.25f + 0.35f * UiMotion.Pulse(age, 1.2f)));
                Ui.Tint(pingIcon, UiTheme.C(UiMotion.Blink(age, 1.5f) ? Palette.Caution : Palette.Text));
            }
        }

        void Build()
        {
            layer = UiRoot.Get().Layer("Toasts", 20);
            for (int i = 0; i < ToastQueue.MaxShown; i++)
            {
                var s = new ToastSlot();
                s.Rt = Ui.Glass(layer, "Toast" + i, 8, false);
                s.Group = s.Rt.gameObject.AddComponent<CanvasGroup>();
                s.Group.blocksRaycasts = false;
                Image strip = Ui.Image(s.Rt, "Strip", UiTheme.Panel(2), UiTheme.C(Palette.Ok));
                Ui.Place(strip.rectTransform, 4f, 6f, 3f, 32f);
                s.Icon = Ui.Icon(s.Rt, UiIcon.Check, UiTheme.C(Palette.Ok));
                Ui.Place(s.Icon.rectTransform, 14f, 12f, 20f, 20f);
                s.Text = Ui.Text(s.Rt, "Text", "", 15, UiTheme.C(Palette.Text));
                Ui.Fill(s.Text.rectTransform, 42f, 2f, 10f, 2f);
                s.Rt.gameObject.SetActive(false);
                slots.Add(s);
            }
            pingRt = Ui.Rect(layer, "Ping");
            pingGroup = pingRt.gameObject.AddComponent<CanvasGroup>();
            pingGroup.blocksRaycasts = false;
            pingGlow = Ui.Image(pingRt, "Glow", UiTheme.Glow(), UiTheme.C(Palette.Caution, 0.4f));
            Ui.Fill(pingGlow.rectTransform, -24f, -24f, -24f, -24f);
            RectTransform body = Ui.Glass(pingRt, "Body", 10, false, UiColor.Hex("#1F1805EB"));
            Ui.Fill(body);
            Image edge = Ui.Image(body, "Edge", UiTheme.Outline(10, 2f), UiTheme.C(Palette.Caution));
            Ui.Fill(edge.rectTransform);
            pingIcon = Ui.Icon(body, UiIcon.Bell, UiTheme.C(Palette.Caution));
            Ui.Place(pingIcon.rectTransform, 20f, 17f, 44f, 44f);
            pingText = Ui.Text(body, "Text", "", 28, UiTheme.C(Palette.Caution), TextAnchor.MiddleCenter, FontRole.Display, true);
            pingText.fontStyle = FontStyle.Bold;
            pingText.resizeTextForBestFit = true;
            pingText.resizeTextMinSize = 14;
            pingText.resizeTextMaxSize = 28;
            Ui.Fill(pingText.rectTransform, 76f, 6f, 24f, 6f);
            pingRt.gameObject.SetActive(false);

            robotRt = Ui.Glass(layer, "RobotDirector", 8, false, Palette.GlassDeep);
            Ui.Place(robotRt, 20f, 20f, 262f, 28f);
            robotIcon = Ui.Icon(robotRt, UiIcon.Monitor, UiTheme.C(Palette.Caution));
            Ui.Place(robotIcon.rectTransform, 8f, 5f, 18f, 18f);
            Text robotText = Ui.Text(robotRt, "Text", "ROBOT DIRECTOR IS PLAYING", 13, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
            robotText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(robotText.rectTransform, 32f, 0f, 228f, 28f);
            robotRt.gameObject.SetActive(false);

            scoreRt = Ui.Glass(layer, "Score", 10, false, Palette.Window);
            scoreGroup = scoreRt.gameObject.AddComponent<CanvasGroup>();
            scoreGroup.blocksRaycasts = false;
            Image se = Ui.Image(scoreRt, "Edge", UiTheme.Outline(10, 1.6f), UiTheme.C(Palette.Accent));
            Ui.Fill(se.rectTransform);
            Text title = Ui.Text(scoreRt, "Title", "THE OPERATOR’S NIGHT", 18, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Display, true);
            title.fontStyle = FontStyle.Bold;
            Ui.Place(title.rectTransform, 20f, 12f, 300f, 28f);
            scoreGrade = Ui.Text(scoreRt, "Grade", "", 64, UiTheme.C(Palette.Caution), TextAnchor.MiddleCenter, FontRole.Display, true);
            scoreGrade.fontStyle = FontStyle.Bold;
            Ui.Place(scoreGrade.rectTransform, 340f, 44f, 100f, 90f);
            scoreText = Ui.Text(scoreRt, "Lines", "", 14, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            Ui.Place(scoreText.rectTransform, 20f, 46f, 320f, 190f);
            scoreRt.gameObject.SetActive(false);

            sumRt = Ui.Glass(layer, "DirectorSummary", 10, false, Palette.Window);
            sumGroup = sumRt.gameObject.AddComponent<CanvasGroup>();
            sumGroup.blocksRaycasts = false;
            Image de = Ui.Image(sumRt, "Edge", UiTheme.Outline(10, 2f), UiTheme.C(Palette.Accent));
            Ui.Fill(de.rectTransform);
            Text sub = Ui.Text(sumRt, "Sub", "THE DIRECTOR'S NIGHT", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Os);
            Ui.Place(sub.rectTransform, 380f, 12f, 240f, 28f);
            sumTitle = Ui.Text(sumRt, "Title", "", 22, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Display, true);
            sumTitle.fontStyle = FontStyle.Bold;
            Ui.Place(sumTitle.rectTransform, 20f, 10f, 360f, 32f);
            sumText = Ui.Text(sumRt, "Lines", "", 13, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            sumRt.gameObject.SetActive(false);
        }

        RectTransform robotRt;
        Image robotIcon;

        RectTransform sumRt;
        CanvasGroup sumGroup;
        Text sumTitle, sumText;

        RectTransform scoreRt;
        CanvasGroup scoreGroup;
        Text scoreGrade, scoreText;

        /// <summary>The card's lines (also the console's score card).</summary>
        public static string ScoreLines(Core.Protocol.ScoreCard c)
        {
            return "Found          " + c.Found + " of " + (c.Found + c.Missed)
                + "\nMissed         " + c.Missed
                + "\nFalse reports  " + c.FalseReports
                + "\nAverage time   " + (c.Found > 0 ? Mathf.RoundToInt(c.AverageSeconds) + " s" : "-")
                + "\nSlowest        " + (c.Found > 0 ? Mathf.RoundToInt(c.SlowestSeconds) + " s" : "-")
                + "\nThreats caused " + c.Escalations
                + "\nPoints         " + c.Points + " / " + c.Best
                + (string.IsNullOrEmpty(c.Reason) ? "" : "\n" + c.Reason);
        }
    }

    /// <summary>A banner at the top of the screen for session states ("Host paused the game", "Connection lost").</summary>
    internal sealed class StatusBanner
    {
        RectTransform layer, box;
        Text text;
        Image icon;
        float shownAt;

        public string Shown { get; private set; }

        public void Tick(string message, bool warn)
        {
            Shown = message;
            if (message == null)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (layer == null)
            {
                layer = UiRoot.Get().Layer("Status", 10);
                box = Ui.Glass(layer, "Status", 10, false, Palette.GlassDeep);
                icon = Ui.Icon(box, UiIcon.Warning, UiTheme.C(Palette.Warn));
                Ui.Place(icon.rectTransform, 16f, 11f, 22f, 22f);
                text = Ui.Text(box, "Text", "", 20, UiTheme.C(Palette.Text), TextAnchor.MiddleCenter, FontRole.Os, true);
                text.fontStyle = FontStyle.Bold;
                Ui.Fill(text.rectTransform, 46f, 0f, 20f, 0f);
            }
            if (!layer.gameObject.activeSelf)
            {
                layer.gameObject.SetActive(true);
                shownAt = Time.unscaledTime;
            }
            UiRoot root = UiRoot.Get();
            float w = 560f, age = Time.unscaledTime - shownAt;
            Ui.Place(box, (root.Width - w) * 0.5f, root.Height * 0.12f - 20f * (1f - UiMotion.EaseOutCubic(age / 0.3f)), w, 44f);
            Ui.Set(text, message);
            Ui.Tint(icon, UiTheme.C(warn ? Palette.Warn : Palette.Accent, warn && !UiMotion.Blink(age, 1f) ? 0.4f : 1f));
            if (icon.sprite != UiTheme.Icon(warn ? UiIcon.Warning : UiIcon.Clock)) icon.sprite = UiTheme.Icon(warn ? UiIcon.Warning : UiIcon.Clock);
        }
    }
}
