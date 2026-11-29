using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Modes.Guard;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// Mode A (plan M5): the guard's live feed of the hacker's activity, a small panel at the top right of the guard's screen:
    /// the PC (on, browser address), coins, keys, wifi and the police trace, a hack, then the newest feed lines (address
    /// visits, coins, keys, deliveries, warnings). The browser itself is not synced. The feed key (default F7) hides it.
    /// </summary>
    internal sealed class HackerFeedView
    {
        public const int ShownLines = 9;
        const float W = 400f;

        readonly GuardGuest guard;
        readonly MpConfig cfg;
        RectTransform layer, box;
        Text title, status, body;
        Image icon, edge;
        bool hidden;
        readonly StringBuilder sb = new StringBuilder(512);

        public bool Visible { get; private set; }
        public string StatusText { get; private set; }
        public string BodyText { get; private set; }

        public HackerFeedView(GuardGuest guard, MpConfig cfg)
        {
            this.guard = guard;
            this.cfg = cfg;
        }

        public void Update()
        {
            if (guard.Engaged && Input.GetKeyDown(cfg.FeedKey.Value)) hidden = !hidden;
        }

        public void Tick()
        {
            bool show = guard.Engaged && !hidden && !Plugin.Instance.CoopGuest.ConsoleView; // the guard down sees the console (M6)
            Visible = show;
            if (!show)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (layer == null) Build();
            if (!layer.gameObject.activeSelf) layer.gameObject.SetActive(true);
            HackerFeed f = guard.Feed;
            PcState pc = f.Pc;
            OperatorState op = f.Operator;
            bool alert = false;
            sb.Length = 0;
            if (pc == null) sb.Append("Waiting for the hacker's PC...");
            else
            {
                if (!pc.PcOn) sb.Append("PC off");
                else if (pc.BrowserOpen && !pc.BrowserMinimized && pc.Url.Length > 0) sb.Append("Browser: ").Append(Cut(pc.Url, 40));
                else sb.Append(pc.BrowserOpen ? "Browser open" : "PC on");
                sb.Append('\n').Append(Mathf.RoundToInt(pc.Coins)).Append(" DOS   keys found ").Append(pc.KeysFound).Append('/').Append(PcState.TotalKeys)
                    .Append(" (key sites ").Append(pc.KeySites).Append('/').Append(PcState.TotalKeys).Append(")   ");
                sb.Append(pc.Online ? "online " + Cut(pc.Network, 18) : "offline");
                if (pc.Trace == TraceStatus.Running)
                {
                    sb.Append("\nPolice trace: ").Append(pc.TraceSecondsLeft).Append(" s left");
                    alert = pc.TraceSecondsLeft <= 60;
                }
                else if (pc.Trace == TraceStatus.Raid)
                {
                    sb.Append("\nPolice trace complete!");
                    alert = true;
                }
            }
            if (op != null && op.BeingHacked)
            {
                sb.Append("\nTHE HACKER IS BEING HACKED");
                alert = true;
            }
            StatusText = sb.ToString();
            Ui.Set(status, StatusText);
            Ui.Tint(status, UiTheme.C(alert ? Palette.Caution : Palette.Text));
            Ui.Tint(edge, UiTheme.C(alert ? Palette.Caution : Palette.Accent, alert ? 0.9f : 0.5f));

            sb.Length = 0;
            IList<FeedLine> lines = f.Lines;
            int from = Mathf.Max(0, lines.Count - ShownLines);
            for (int i = from; i < lines.Count; i++)
            {
                FeedLine l = lines[i];
                if (sb.Length > 0) sb.Append('\n');
                if (l.Alert) sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(UiTheme.C(Palette.Caution))).Append('>');
                if (l.Clock.Length > 0) sb.Append(l.Clock).Append("  ");
                sb.Append(Cut(l.Text, 52));
                if (l.Alert) sb.Append("</color>");
            }
            if (sb.Length == 0) sb.Append("Nothing yet.");
            BodyText = sb.ToString();
            Ui.Set(body, BodyText);

            UiRoot root = UiRoot.Get();
            float statusH = Mathf.Max(36f, status.preferredHeight + 4f);
            float bodyH = Mathf.Max(20f, body.preferredHeight + 4f);
            float h = 40f + statusH + 8f + bodyH + 12f;
            Ui.Place(box, root.Width - W - 16f, 16f, W, h);
            Ui.Place(status.rectTransform, 14f, 40f, W - 28f, statusH);
            Ui.Place(body.rectTransform, 14f, 40f + statusH + 8f, W - 28f, bodyH);
        }

        static string Cut(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= n ? s : s.Substring(0, n - 1) + "…";
        }

        void Build()
        {
            layer = UiRoot.Get().Layer("HackerFeed", 12);
            box = Ui.Glass(layer, "Feed", 10, false, Palette.GlassDeep);
            edge = Ui.Image(box, "Edge", UiTheme.Outline(10, 1.4f), UiTheme.C(Palette.Accent, 0.5f));
            Ui.Fill(edge.rectTransform);
            icon = Ui.Icon(box, UiIcon.Monitor, UiTheme.C(Palette.Accent));
            Ui.Place(icon.rectTransform, 14f, 10f, 20f, 20f);
            title = Ui.Text(box, "Title", "HACKER FEED", 14, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Os, true);
            title.fontStyle = FontStyle.Bold;
            Ui.Place(title.rectTransform, 42f, 8f, 200f, 24f);
            Text key = Ui.Text(box, "Key", "[" + cfg.FeedKey.Value + "] hide", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Os);
            Ui.Place(key.rectTransform, W - 130f, 8f, 116f, 24f);
            status = Ui.Text(box, "Status", "", 14, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            body = Ui.Text(box, "Lines", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft, FontRole.Body);
            body.supportRichText = true;
        }
    }
}
