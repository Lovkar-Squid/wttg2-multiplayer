using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>The left panel's second tab: the hacker's PC (operator intel, decisions R32-R36).</summary>
    internal sealed partial class OperatorConsole
    {
        /// <summary>At most this many timed sites are listed, one line each (the game has 11); the rest are counted.</summary>
        const int MaxSiteRows = TimedSites.MaxRows;
        const int MaxVisitRows = 3;

        const string KeysTip = "Keys found: the keys the game has really shown the hacker (the key sound of a click on a key site, a "
            + "Key file on the desktop, a key written on a page he opened, a key in the source of a page he looked at, the reveal-key cheat). Key sites visited: sites holding a key the hacker has opened at least once; "
            + "the game counts one of those at the first visit, before the key is shown, and its threats grow with it. Which sites hold "
            + "keys is not shown.";
        const string TraceTip = "The game gives each wifi network its own police trace. While the hacker is online, a timer runs "
            + "(only once the night's threats have begun; before that it stands still). At 0 the police roll the network's chance: "
            + "if the roll hits, they come for the hacker; if not, the timer starts over (shorter retries while another threat or a "
            + "blackout is going on). Going offline pauses the timer; reconnecting to the same network within 60 s resumes it, later it "
            + "starts fresh. The police scanner warns 30 s before the roll. Colours: yellow 60 s, orange 30 s, red 10 s.";
        const string SitesTip = "These deep-web sites only answer during part of every in-game hour (fixed per site: a quarter or a "
            + "half of the hour, bounds included); outside it the game shows 'not found'. The addresses are rolled per run: these are "
            + "the host's. Times are the game clock; 'in m:ss' is real time.";
        const string BrowserTip = "The address in the hacker's browser bar after the last navigation, the site the game resolved it "
            + "to, the game time it was opened and how long ago. Every visit also goes to the log.";

        sealed class SiteRowView
        {
            public RectTransform Rt;
            public UBadge State;
            public Text Title, When, Url;
            public UTip Tip;
        }

        readonly List<SiteRowView> siteRows = new List<SiteRowView>();
        readonly List<Text> visitRows = new List<Text>();
        bool siteUrls;
        bool pcFolded;
        UButton foldButton;
        RectTransform pcContent;
        ScrollRect pcScroll;
        Text pcEmpty, pcKeys, pcKeyLine, pcCoins, browserMain, browserUrl, browserSince;

        /// <summary>The PC panel's key line as shown (smoke).</summary>
        public string PcKeyLineText { get { return pcKeyLine != null ? pcKeyLine.text : ""; } }
        Text netName, countdown, traceDetail, traceStatus, sitesInfo, sitesMore;
        UBadge pcOnBadge;
        UMeter traceMeter;
        Image[] bars;
        RectTransform statusRow, browserHead, traceHead, sitesHead, netRow, countdownRow;
        UButton urlsButton;

        /// <summary>The timed sites list shows their addresses (the "urls"/"names" switch; smoke screenshots).</summary>
        public bool ShowSiteUrls
        {
            get { return siteUrls; }
            set
            {
                siteUrls = value;
                if (pcContent == null) return; // not built (or torn down)
                urlsButton.SetText(siteUrls ? "names" : "urls");
                TickPc();
            }
        }

        void BuildPc()
        {
            float w = layout.Left.W - 2 * PanelPad;
            pcEmpty = Ui.Text(pcRoot, "Empty", "no news from the hacker's PC yet", 13, UiTheme.C(Palette.TextDim));
            Ui.Place(pcEmpty.rectTransform, 0f, 0f, w, 24f);
            pcContent = Ui.Scroll(pcRoot, "Scroll", out pcScroll);
            Ui.Fill((RectTransform)pcScroll.transform);
            float cw = w - 6f;

            statusRow = Ui.Place(Ui.Rect(pcContent, "Status"), 0f, 0f, cw, 26f);
            Image mon = Ui.Icon(statusRow, UiIcon.Monitor, UiTheme.C(Palette.Accent));
            Ui.Place(mon.rectTransform, 0f, 4f, 18f, 18f);
            pcOnBadge = new UBadge(statusRow, "PC ON", Palette.Ok, 24f, 5f, 58f, 16f);
            Image key = Ui.Icon(statusRow, UiIcon.Key, UiTheme.C(Palette.Accent));
            Ui.Place(key.rectTransform, 96f, 4f, 18f, 18f);
            pcKeys = Ui.Text(statusRow, "Keys", "", 13, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            Ui.Place(pcKeys.rectTransform, 118f, 0f, 70f, 26f);
            UTip.On(pcKeys.gameObject, KeysTip);
            Image coin = Ui.Icon(statusRow, UiIcon.Coin, UiTheme.C(Palette.Caution));
            Ui.Place(coin.rectTransform, 190f, 4f, 18f, 18f);
            pcCoins = Ui.Text(statusRow, "Coins", "", 13, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            pcCoins.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(pcCoins.rectTransform, 212f, 0f, 120f, 26f);

            pcKeyLine = Ui.Text(pcContent, "KeyLine", "", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
            pcKeyLine.horizontalOverflow = HorizontalWrapMode.Overflow;
            UTip.On(pcKeyLine.gameObject, KeysTip);

            browserHead = HeaderRow(pcContent, "Browser", UiIcon.Globe, BrowserTip, cw);
            browserMain = Ui.Text(pcContent, "BrowserMain", "", 14, UiTheme.C(Palette.Text));
            browserMain.horizontalOverflow = HorizontalWrapMode.Overflow; // one line, cut to fit (SetFit)
            UTip.On(browserMain.gameObject, BrowserTip);
            browserUrl = Ui.Text(pcContent, "BrowserUrl", "", 11, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Mono);
            browserSince = Ui.Text(pcContent, "BrowserSince", "", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
            for (int i = 0; i < MaxVisitRows; i++)
            {
                Text v = Ui.Text(pcContent, "Visit" + i, "", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
                v.horizontalOverflow = HorizontalWrapMode.Overflow;
                UTip.On(v.gameObject, "");
                visitRows.Add(v);
            }

            traceHead = HeaderRow(pcContent, "Wifi / police trace", UiIcon.Wifi, TraceTip, cw);
            netRow = Ui.Place(Ui.Rect(pcContent, "Net"), 0f, 0f, cw, 22f);
            bars = new Image[3];
            for (int i = 0; i < 3; i++)
            {
                bars[i] = Ui.Image(netRow, "Bar" + i, UiTheme.Panel(1), UiTheme.C(Palette.Accent));
                Ui.Place(bars[i].rectTransform, i * 6f, 16f - (i + 1) * 4.5f, 4f, (i + 1) * 4.5f + 2f);
            }
            netName = Ui.Text(netRow, "Name", "", 13, UiTheme.C(Palette.Text));
            netName.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(netName.rectTransform, 26f, 0f, cw - 26f, 22f);
            UTip.On(netName.gameObject, TraceTip);
            countdownRow = Ui.Place(Ui.Rect(pcContent, "Countdown"), 0f, 0f, cw, 44f);
            countdown = Ui.Text(countdownRow, "Clock", "", 34, UiTheme.C(Palette.Ok), TextAnchor.MiddleLeft, FontRole.Mono, true);
            countdown.fontStyle = FontStyle.Bold;
            countdown.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(countdown.rectTransform, 0f, 0f, 120f, 44f);
            UTip.On(countdown.gameObject, TraceTip);
            traceDetail = Ui.Text(countdownRow, "Detail", "", 12, UiTheme.C(Palette.TextDim));
            Ui.Place(traceDetail.rectTransform, 124f, 2f, cw - 124f, 40f);
            traceMeter = new UMeter(pcContent, 0f, 0f, cw, 10f, false);
            traceStatus = Ui.Text(pcContent, "TraceStatus", "", 13, UiTheme.C(Palette.Text));
            UTip.On(traceStatus.gameObject, TraceTip);

            sitesHead = HeaderRow(pcContent, "Timed sites", UiIcon.Clock, SitesTip, cw - 60f);
            urlsButton = Ui.Button(pcContent, "urls", () =>
            {
                siteUrls = !siteUrls;
                urlsButton.SetText(siteUrls ? "names" : "urls");
                TickPc();
            }, null, null, 12);
            urlsButton.Tip("show the sites' addresses (otherwise hover a site)");
            sitesInfo = Ui.Text(pcContent, "SitesInfo", "", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
            sitesInfo.horizontalOverflow = HorizontalWrapMode.Overflow;
            UTip.On(sitesInfo.gameObject, SitesTip);
            for (int i = 0; i < MaxSiteRows; i++)
            {
                var r = new SiteRowView();
                r.Rt = Ui.Rect(pcContent, "Site" + i);
                Image back = Ui.Image(r.Rt, "Back", UiTheme.Panel(3), UiTheme.C(Palette.GlassLight, 0.35f), true);
                Ui.Fill(back.rectTransform);
                r.State = new UBadge(r.Rt, "OPEN", Palette.Ok, 4f, 2.5f, 40f, 15f);
                r.Title = Ui.Text(r.Rt, "Title", "", 12, UiTheme.C(Palette.Text));
                r.Title.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Title.rectTransform, 50f, 0f, 140f, 20f);
                r.When = Ui.Text(r.Rt, "When", "", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Mono);
                r.When.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.When.rectTransform, cw - 170f, 0f, 166f, 20f);
                r.Url = Ui.Text(r.Rt, "Url", "", 11, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Mono);
                r.Url.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Url.rectTransform, 50f, 18f, cw - 54f, 16f);
                r.Tip = UTip.On(back.gameObject, "");
                siteRows.Add(r);
            }
            sitesMore = Ui.Text(pcContent, "More", "", 11, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleLeft, FontRole.Mono);
        }

        static RectTransform HeaderRow(Transform parent, string title, UiIcon icon, string tip, float w)
        {
            Text t = Ui.Header(parent, title + "  (?)", 0f, 0f, w, icon);
            RectTransform row = (RectTransform)t.transform.parent;
            UTip.On(t.gameObject, tip);
            return row;
        }

        float Put(RectTransform rt, float y, float h, float x = 0f, float w = -1f)
        {
            float cw = pcContent.rect.width > 0f ? pcContent.rect.width : layout.Left.W - 2 * PanelPad - 6f;
            Ui.Place(rt, x, y, w < 0f ? cw - x : w, h);
            return y + h;
        }

        void TickPc()
        {
            PcState pc = op.Pc;
            Ui.SetActive(pcEmpty, pc == null && !pcFolded);
            Ui.SetActive(pcScroll, pc != null && !pcFolded);
            if (pc == null || pcFolded) return;
            double age = MpSession.Now - op.PcReceivedAt;
            bool paused = HostPaused;
            float cw = pcContent.rect.width > 0f ? pcContent.rect.width : layout.Left.W - 2 * PanelPad - 6f;
            float y = 0f;

            pcOnBadge.Set(pc.PcOn ? "PC ON" : "PC OFF", pc.PcOn ? Palette.Ok : Palette.TextFaint);
            Ui.Set(pcKeys, pc.KeysFound + "/" + PcState.TotalKeys);
            Ui.Set(pcCoins, pc.Coins.ToString("0.0", CultureInfo.InvariantCulture) + " DOS");
            y = Put(statusRow, y, 26f);
            Ui.Set(pcKeyLine, KeyTally.Line(pc.KeysFound, pc.KeySites));
            y = Put(pcKeyLine.rectTransform, y, 16f) + 6f;

            // Browser
            y = Put(browserHead, y, 20f) + 4f;
            bool page = pc.PcOn && pc.BrowserOpen && pc.Url.Length > 0;
            string browser;
            if (!pc.PcOn) browser = "PC off";
            else if (!pc.BrowserOpen) browser = "desktop / no browser";
            else if (pc.Url.Length == 0) browser = "browser open, no page";
            else browser = pc.PageFound ? (pc.Title.Length > 0 ? pc.Title : pc.Url) : "page not found";
            if (pc.PcOn && pc.BrowserOpen && pc.BrowserMinimized) browser += " (minimized)";
            Ui.SetFit(browserMain, browser, cw);
            Ui.Tint(browserMain, UiTheme.C(page && !pc.PageFound ? Palette.Warn : Palette.Text));
            y = Put(browserMain.rectTransform, y, 20f);
            Ui.SetActive(browserUrl, page);
            Ui.SetActive(browserSince, page);
            if (page)
            {
                Ui.SetFit(browserUrl, pc.Url, cw);
                y = Put(browserUrl.rectTransform, y, 16f);
                double open = pc.OpenSeconds + (paused ? 0 : System.Math.Min(System.Math.Max(age, 0), PcCountdown.MaxCarry));
                Ui.Set(browserSince, "since " + WorldState.ClockText(pc.SinceHour, pc.SinceMinute) + "  (" + Duration(open) + ")");
                y = Put(browserSince.rectTransform, y, 16f);
            }
            for (int i = 0; i < visitRows.Count; i++)
            {
                int vi = pc.Visits.Count - 1 - i;
                bool on = vi >= 0;
                Ui.SetActive(visitRows[i], on);
                if (!on) continue;
                SiteVisit v = pc.Visits[vi];
                string what = v.Found ? (v.Title.Length > 0 ? v.Title : v.Url) : v.Url + " (not found)";
                Ui.SetFit(visitRows[i], "› " + WorldState.ClockText(v.Hour, v.Minute) + "  " + what, cw);
                visitRows[i].GetComponent<UTip>().Text = v.Url;
                y = Put(visitRows[i].rectTransform, y, 15f);
            }
            y += 8f;

            // Trace
            y = Put(traceHead, y, 20f) + 4f;
            Trace(pc, age, paused, ref y, cw);
            y += 8f;

            // Timed sites
            Put(sitesHead, y, 20f, 0f, cw - 60f);
            Put(urlsButton.Rt, y - 1f, 20f, cw - 54f, 54f);
            y += 24f;
            Ui.Set(sitesInfo, TimedSites.ClockLine(pc));
            y = Put(sitesInfo.rectTransform, y, 16f) + 4f;
            Sites(pc, age, paused, ref y, cw);
            pcContent.sizeDelta = new Vector2(pcContent.sizeDelta.x, y + 8f);
        }

        void Trace(PcState pc, double age, bool paused, ref float y, float cw)
        {
            Ui.SetActive(netRow, pc.Online);
            if (pc.Online)
            {
                for (int i = 0; i < 3; i++) Ui.Tint(bars[i], UiTheme.C(i < pc.Bars ? Palette.Accent : Palette.TextFaint, i < pc.Bars ? 1f : 0.4f));
                Ui.Set(netName, pc.Network + "   roll " + pc.TraceChance + "%");
                y = Put(netRow, y, 22f);
            }
            bool counting = pc.Trace != TraceStatus.Raid && pc.Trace != TraceStatus.Offline && pc.Trace != TraceStatus.Waiting;
            Ui.SetActive(countdownRow, counting || pc.Trace == TraceStatus.Waiting);
            Ui.SetActive(traceMeter.Rt, counting || pc.Trace == TraceStatus.Waiting);
            float t = Time.unscaledTime;
            switch (pc.Trace)
            {
                case TraceStatus.Raid:
                    Ui.Set(traceStatus, "TRACE COMPLETE: THE POLICE ARE COMING");
                    Ui.Tint(traceStatus, UiTheme.C(UiMotion.Blink(t, 1.5f) ? Palette.Danger : Palette.Warn));
                    traceStatus.fontStyle = FontStyle.Bold;
                    y = Put(traceStatus.rectTransform, y, 20f);
                    break;
                case TraceStatus.Offline:
                    string off = "Offline: no trace running";
                    if (pc.HasHotNetwork)
                    {
                        double keep = PcCountdown.Shown(pc.HotExpiresIn, age, paused);
                        off += "\n" + pc.HotNetwork + ": back within " + PcCountdown.Clock(keep) + " and the trace resumes at " + PcCountdown.Clock(pc.HotSecondsLeft);
                    }
                    Ui.Set(traceStatus, off);
                    Ui.Tint(traceStatus, UiTheme.C(Palette.TextDim));
                    traceStatus.fontStyle = FontStyle.Normal;
                    Put(traceStatus.rectTransform, y, 20f);
                    y = Put(traceStatus.rectTransform, y, Mathf.Max(20f, traceStatus.preferredHeight + 2f));
                    break;
                case TraceStatus.Waiting:
                    Ui.Set(countdown, PcCountdown.Clock(pc.TraceSecondsLeft));
                    Ui.Tint(countdown, UiTheme.C(Palette.Ok));
                    Ui.Set(traceDetail, "stands still until the night's threats begin\nfull trace on this network " + PcCountdown.Clock(pc.TraceFullSeconds));
                    y = Put(countdownRow, y, 44f);
                    traceMeter.Set(1f, UiTheme.C(Palette.Ok, 0.6f));
                    y = Put(traceMeter.Rt, y + 2f, 10f) + 4f;
                    Ui.SetActive(traceStatus, false);
                    return;
                default:
                    double left = PcCountdown.Shown(pc.TraceSecondsLeft, age, paused);
                    int level = PcCountdown.Level(left);
                    UiColor c = Palette.Level(level);
                    Ui.Set(countdown, PcCountdown.Clock(left));
                    Ui.Tint(countdown, level == 3 && !UiMotion.Blink(t, 1.5f) ? Color.white : UiTheme.C(c));
                    Ui.Set(traceDetail, "until the police roll\n" + pc.TraceChance + "% they come  ·  full trace " + PcCountdown.Clock(pc.TraceFullSeconds));
                    y = Put(countdownRow, y, 44f);
                    float frac = pc.TraceFullSeconds > 0 ? (float)(left / pc.TraceFullSeconds) : 0f;
                    traceMeter.Set(frac, UiTheme.C(c));
                    y = Put(traceMeter.Rt, y + 2f, 10f) + 4f;
                    Ui.SetActive(traceStatus, false);
                    return;
            }
            Ui.SetActive(traceStatus, true);
        }

        void Sites(PcState pc, double age, bool paused, ref float y, float cw)
        {
            double carry = paused ? 0 : System.Math.Min(System.Math.Max(age, 0), PcCountdown.MaxCarry);
            // The shared reader and formatting: open sites first (closing soonest first), then the shut ones by how soon they open.
            List<TimedSiteRow> siteData = TimedSites.Build(pc, carry);
            for (int i = 0; i < siteRows.Count; i++)
            {
                SiteRowView v = siteRows[i];
                bool on = i < siteData.Count;
                Ui.SetActive(v.Rt, on);
                if (!on) continue;
                TimedSiteRow r = siteData[i];
                v.State.Set(r.Open ? "OPEN" : "SHUT", r.Open ? Palette.Ok : Palette.TextFaint);
                Ui.Set(v.When, r.When);
                // The title gets the room left of the right-aligned time (the row starts at 50, the time ends 4 short of the edge).
                Ui.SetFit(v.Title, r.Site.Title, cw - 4f - v.When.preferredWidth - 10f - 50f);
                Ui.Tint(v.Title, UiTheme.C(r.Open ? Palette.Text : Palette.TextDim));
                Ui.Tint(v.When, UiTheme.C(r.ChangesSoon ? Palette.Caution : Palette.TextDim));
                Ui.SetActive(v.Url, siteUrls);
                if (siteUrls) Ui.SetFit(v.Url, r.Site.Url, v.Url.rectTransform.rect.width);
                v.Tip.Text = r.Site.Title + ": " + r.Site.Url + "\nanswers at " + SiteSchedule.WindowText(r.Site.Window) + " of every hour; "
                    + (r.Site.Visited ? "the hacker has been there" : "not visited yet");
                y = Put(v.Rt, y, siteUrls ? 36f : 20f) + 2f;
            }
            bool more = siteData.Count > MaxSiteRows;
            Ui.SetActive(sitesMore, more || siteData.Count == 0);
            if (siteData.Count == 0)
            {
                Ui.Set(sitesMore, "none known yet");
                y = Put(sitesMore.rectTransform, y, 16f);
            }
            else if (more)
            {
                Ui.Set(sitesMore, "+" + (siteData.Count - MaxSiteRows) + " more, changing later");
                y = Put(sitesMore.rectTransform, y, 16f);
            }
        }

        static string Duration(double seconds)
        {
            int s = (int)System.Math.Max(0, seconds);
            return s < 60 ? s + " s" : (s / 60) + "m " + (s % 60).ToString("00") + "s";
        }
    }
}
