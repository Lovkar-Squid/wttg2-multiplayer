using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>What the versus HUD shows this frame (built by <see cref="Modes.Versus.VersusSide.Tick"/>).</summary>
    internal sealed class VersusHudModel
    {
        public VersusSide Self;
        public KeyCode PanelKey;
        public bool Panel;
        public VersusPanelView View;
        public string WebLine;
        public bool Card;
        public string CardTitle = "", CardSub = "", CardDetail = "";
        public VersusSummary Result;
        public float ResultAge;
        public float ResultSeconds;
    }

    /// <summary>
    /// Mode D's screens (plan M8 + M9 "What each player sees of the rival", "The end card"): the rival panel at the top right (progress
    /// only, owner answer Q6 b; the panel key hides and shows it), the opaque full-screen card of a held world (waiting for the rival's
    /// world, the 3-2-1 countdown, the rival's pause, the knock-out's out-time) and the end card on both screens. uGUI on the mod's
    /// overlay canvas.
    /// </summary>
    internal sealed class VersusHud
    {
        RectTransform layer, panelRt, cardRt, endRt;
        Text pTitle, pLink, pKeys, pClock, pState, pWeb, cTitle, cSub, cDetail, eTitle, eText;
        Image pEdge, eEdge;
        bool panelOn = true;
        VersusSummary shownResult;
        VersusSide resultSide;

        /// <summary>For the smoke: the texts on screen.</summary>
        public string PanelText { get; private set; }
        public string CardText { get; private set; }
        public bool CardVisible { get; private set; }
        public bool EndVisible { get; private set; }
        public string EndText { get; private set; }
        public bool PanelVisible { get; private set; }

        public void ShowResult(VersusSummary sum, VersusSide self)
        {
            shownResult = sum;
            resultSide = self;
        }

        public void Hide()
        {
            if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
            PanelVisible = CardVisible = EndVisible = false;
        }

        public void Tick(VersusHudModel m)
        {
            if (m.Panel && Input.GetKeyDown(m.PanelKey) && !UiRoot.Typing) panelOn = !panelOn;
            bool panel = m.Panel && panelOn && m.View != null;
            bool card = m.Card;
            bool end = m.Result != null && m.ResultAge < m.ResultSeconds;
            if (!panel && !card && !end)
            {
                Hide();
                return;
            }
            if (layer == null) Build();
            if (!layer.gameObject.activeSelf) layer.gameObject.SetActive(true);
            UiRoot root = UiRoot.Get();
            float scale = Mathf.Clamp(root.Height / 720f, 0.75f, 1.5f);

            PanelVisible = panel;
            Ui.SetActive(panelRt, panel);
            if (panel)
            {
                float w = 260f * scale, h = (m.WebLine != null ? 138f : 120f) * scale;
                Ui.Place(panelRt, root.Width - w - 16f, 44f * scale, w, h);
                VersusPanelView v = m.View;
                Ui.Set(pTitle, "RIVAL  " + v.Title);
                Ui.Set(pLink, v.Link);
                Ui.Set(pKeys, v.Keys);
                Ui.Set(pClock, v.Clock);
                Ui.Set(pState, v.Result.Length > 0 ? v.State + "  ·  " + v.Result : v.State);
                Ui.Set(pWeb, m.WebLine ?? "");
                Ui.Tint(pState, UiTheme.C(v.Alert ? Palette.Warn : Palette.Ok));
                Ui.Tint(pEdge, UiTheme.C(v.Alert ? Palette.Warn : Palette.Edge));
                int fs = Mathf.RoundToInt(13 * scale);
                float y = 8f * scale, line = 19f * scale;
                foreach (Text t in new[] { pTitle, pLink, pKeys, pClock, pState, pWeb })
                {
                    t.fontSize = t == pTitle ? Mathf.RoundToInt(14 * scale) : fs;
                    Ui.Place(t.rectTransform, 12f * scale, y, w - 24f * scale, line);
                    y += line;
                }
                PanelText = v.Title + " | " + v.Link + " | " + v.Keys + " | " + v.Clock + " | " + v.State + (m.WebLine != null ? " | " + m.WebLine : "");
            }

            CardVisible = card;
            Ui.SetActive(cardRt, card);
            if (card)
            {
                Ui.Fill(cardRt);
                Ui.Set(cTitle, m.CardTitle);
                Ui.Set(cSub, m.CardSub);
                Ui.Set(cDetail, m.CardDetail);
                float cy = root.Height * 0.3f;
                Ui.Place(cTitle.rectTransform, 0f, cy, root.Width, 110f * scale);
                cTitle.fontSize = Mathf.RoundToInt(72 * scale);
                Ui.Place(cSub.rectTransform, 0f, cy + 112f * scale, root.Width, 36f * scale);
                cSub.fontSize = Mathf.RoundToInt(24 * scale);
                Ui.Place(cDetail.rectTransform, root.Width * 0.15f, cy + 156f * scale, root.Width * 0.7f, 120f * scale);
                cDetail.fontSize = Mathf.RoundToInt(15 * scale);
                CardText = m.CardTitle + " | " + m.CardSub + " | " + m.CardDetail;
            }

            EndVisible = end;
            Ui.SetActive(endRt, end);
            if (end)
            {
                float ew = Mathf.Min(680f * scale, root.Width - 40f), eh = Mathf.Min(520f * scale, root.Height - 40f);
                Ui.Place(endRt, (root.Width - ew) * 0.5f, (root.Height - eh) * 0.5f, ew, eh);
                VersusVerdict verdict = m.Result.VerdictFor(m.Self);
                Ui.Set(eTitle, VersusNames.Verdict(verdict));
                Color c = UiTheme.C(verdict == VersusVerdict.YouWin ? Palette.Ok : verdict == VersusVerdict.YouLose ? Palette.Danger : Palette.Accent);
                Ui.Tint(eTitle, c);
                Ui.Tint(eEdge, c);
                eTitle.fontSize = Mathf.RoundToInt(26 * scale);
                Ui.Place(eTitle.rectTransform, 20f, 10f, ew - 40f, 36f * scale);
                string body = m.Result.Lines(m.Self);
                int nl = body.IndexOf('\n');
                Ui.Set(eText, nl >= 0 ? body.Substring(nl + 1) : body);
                eText.fontSize = Mathf.RoundToInt(13 * scale);
                Ui.Place(eText.rectTransform, 20f, 52f * scale, ew - 40f, eh - 64f * scale);
                EndText = body;
            }
        }

        void Build()
        {
            layer = UiRoot.Get().Layer("Versus", 25);
            panelRt = Ui.Glass(layer, "RivalPanel", 8, false, Palette.GlassDeep);
            pEdge = Ui.Image(panelRt, "Edge", UiTheme.Outline(8, 1.4f), UiTheme.C(Palette.Edge));
            Ui.Fill(pEdge.rectTransform);
            pTitle = Ui.Text(panelRt, "Title", "", 14, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Os);
            pTitle.fontStyle = FontStyle.Bold;
            pLink = Ui.Text(panelRt, "Link", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
            pKeys = Ui.Text(panelRt, "Keys", "", 13, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            pClock = Ui.Text(panelRt, "Clock", "", 13, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            pState = Ui.Text(panelRt, "State", "", 13, UiTheme.C(Palette.Ok), TextAnchor.MiddleLeft, FontRole.Mono);
            pWeb = Ui.Text(panelRt, "Web", "", 13, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
            foreach (Text t in new[] { pTitle, pLink, pKeys, pClock, pState, pWeb }) t.horizontalOverflow = HorizontalWrapMode.Overflow;

            // opaque: the rival's pause must hide the world and the PC (decisions R121); it also takes the clicks
            cardRt = Ui.Rect(layer, "HoldCard");
            Image back = Ui.Image(cardRt, "Back", UiTheme.White, new Color(0.01f, 0.02f, 0.03f, 1f), true);
            Ui.Fill(back.rectTransform);
            cTitle = Ui.Text(cardRt, "Title", "", 72, UiTheme.C(Palette.Accent), TextAnchor.MiddleCenter, FontRole.Display, true);
            cTitle.fontStyle = FontStyle.Bold;
            cSub = Ui.Text(cardRt, "Sub", "", 24, UiTheme.C(Palette.Text), TextAnchor.MiddleCenter, FontRole.Os);
            cDetail = Ui.Text(cardRt, "Detail", "", 15, UiTheme.C(Palette.TextDim), TextAnchor.UpperCenter, FontRole.Body);

            endRt = Ui.Glass(layer, "EndCard", 10, false, Palette.Window);
            eEdge = Ui.Image(endRt, "Edge", UiTheme.Outline(10, 2f), UiTheme.C(Palette.Accent));
            Ui.Fill(eEdge.rectTransform);
            Text sub = Ui.Text(endRt, "Sub", "HACKER VS HACKER", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Os);
            Ui.Fill(sub.rectTransform, 20f, 12f, 20f, -1f);
            sub.rectTransform.anchorMin = new Vector2(0f, 1f);
            sub.rectTransform.anchorMax = new Vector2(1f, 1f);
            sub.rectTransform.offsetMin = new Vector2(20f, -40f);
            sub.rectTransform.offsetMax = new Vector2(-20f, -12f);
            eTitle = Ui.Text(endRt, "Title", "", 26, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Display, true);
            eTitle.fontStyle = FontStyle.Bold;
            eText = Ui.Text(endRt, "Lines", "", 13, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            panelRt.gameObject.SetActive(false);
            cardRt.gameObject.SetActive(false);
            endRt.gameObject.SetActive(false);
        }
    }
}
