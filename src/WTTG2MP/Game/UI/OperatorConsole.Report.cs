using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// "Operator + anomalies" on the console (plan "Report flow"): the SIGNAL INTEGRITY meter and a REPORT button in the top
    /// bar, a REPORT button in the view's corner (key R) that turns into a countdown ring while reporting is locked, the report
    /// card over the bottom of the view (camera or room, a 3x3 grid of types on Q W E / A S D / Z X C, Enter sends, Esc or R
    /// closes, "VERIFYING" for 1.5 s, the outcome), the reference view (hold Tab, Calm and Normal), the camera faults' pictures
    /// (static, a frozen frame), the static burst of a cleared anomaly, the reset after an escalation and the score card.
    /// Everything reads <see cref="AnomalyBoard"/>; nothing here decides anything.
    /// </summary>
    internal sealed partial class OperatorConsole
    {
        static readonly AnomalyType[] GridTypes =
        {
            AnomalyType.Missing, AnomalyType.Moved, AnomalyType.Extra,
            AnomalyType.Changed, AnomalyType.Door, AnomalyType.Light,
            AnomalyType.CameraFault, AnomalyType.Figure, AnomalyType.Strange,
        };
        static readonly KeyCode[] GridKeys = { KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.A, KeyCode.S, KeyCode.D, KeyCode.Z, KeyCode.X, KeyCode.C };
        static readonly UiIcon[] GridIcons =
        {
            UiIcon.Missing, UiIcon.Moved, UiIcon.Extra, UiIcon.Changed, UiIcon.DoorAjar, UiIcon.LampOdd, UiIcon.CameraFault, UiIcon.Figure, UiIcon.Strange,
        };
        const float ResetBannerSeconds = 7f, BurstSeconds = 0.4f;

        sealed class TypeButton
        {
            public AnomalyType Type;
            public UButton Button;
            public Text Key;
        }

        RectTransform reportRoot, cardRt, meterRt;
        UMeter meter;
        Text meterLabel, meterValue;
        UButton reportButton, topReport;
        Image lockRing, topLockRing;
        Text cardTitle, cardTarget, cardHint, cardState;
        UMeter verifyBar;
        UButton sendButton, closeCardButton;
        readonly System.Collections.Generic.List<TypeButton> typeButtons = new System.Collections.Generic.List<TypeButton>();
        RawImage referenceView, frozenView;
        Text referenceLabel, resetText;
        RectTransform resetPlate;
        NoSignal faultStatic, resetStatic;
        RectTransform scoreRt;
        Text scoreTitle, scoreGrade, scoreLines;
        UButton scoreClose;
        int scoreShownVersion;
        bool scoreOpen;
        int lastSelectedForCard = -1;
        DangerStage lastStageSeen;
        float lastResetSeen = -100f;
        bool referenceHeld;

        AnomalyGuest An { get { return op.Anomalies; } }
        AnomalyBoard Board { get { return op.Anomalies.Board; } }

        /// <summary>The report card is open (smoke checks, the Esc key).</summary>
        public bool CardOpen { get { return Board.IsOpen; } }
        public bool ReferenceShown { get { return referenceView != null && referenceView.gameObject.activeSelf; } }
        public bool ScoreShown { get { return scoreRt != null && scoreRt.gameObject.activeSelf; } }

        /// <summary>The guest's Esc: closes the card or the score card first; false = not used (the menu opens).</summary>
        public bool CloseOnEscape()
        {
            if (!op.Engaged) return false;
            if (dirSumOpen)
            {
                dirSumOpen = false;
                return true;
            }
            if (scoreOpen)
            {
                scoreOpen = false;
                return true;
            }
            if (!Board.IsOpen) return false;
            Board.Close();
            return true;
        }

        void BuildReport()
        {
            ConsoleLayout l = layout;
            reportRoot = Ui.Place(Ui.Rect(topLayer, "Anomalies"), 0f, 0f, l.Width, l.Height);

            // the camera faults' pictures and the reference view cover the picture (the camera's frame), under the OSD and the panels
            frozenView = Ui.Raw(fxLayer, "Frozen", null, Color.white);
            Ui.Place(frozenView.rectTransform, l.Picture);
            Ui.SetActive(frozenView, false);
            faultStatic = new NoSignal(fxLayer, "FaultStatic", 64, false);
            Ui.Place(faultStatic.Rt, l.Picture);
            faultStatic.SetLabel(false);
            faultStatic.SetActive(false);
            referenceView = Ui.Raw(fxLayer, "Reference", null, Color.white);
            Ui.Place(referenceView.rectTransform, l.Picture);
            Ui.SetActive(referenceView, false);
            referenceLabel = Ui.Text(reportRoot, "ReferenceLabel", "REFERENCE FRAME  ·  release Tab for the live picture", 18, UiTheme.C(Palette.Caution), TextAnchor.MiddleCenter, FontRole.Osd, true);
            referenceLabel.fontStyle = FontStyle.Bold;
            Ui.Place(referenceLabel.rectTransform, l.Picture.X, l.Picture.Y + 10f, l.Picture.W, 26f);
            Ui.SetActive(referenceLabel, false);
            resetStatic = new NoSignal(reportRoot, "ResetStatic", 40, false);
            Ui.Place(resetStatic.Rt, l.Picture);
            resetStatic.SetLabel(false);
            resetStatic.SetActive(false);
            resetPlate = Ui.Glass(reportRoot, "ResetPlate", 8, false, UiColor.Hex("#120405EB"));
            Ui.Place(resetPlate, l.Picture.X + 10f, l.KillBanner.Bottom + 10f, l.Picture.W - 20f, 34f);
            resetText = Ui.Text(resetPlate, "Reset", "CAMERAS RESET  ·  THE INTERFERENCE DREW SOMETHING TO THE HACKER", 18, UiTheme.C(Palette.Danger), TextAnchor.MiddleCenter, FontRole.Display, true);
            resetText.fontStyle = FontStyle.Bold;
            Ui.Fill(resetText.rectTransform, 8f, 0f, 8f, 0f);
            Ui.SetActive(resetPlate, false);

            // the meter and the top bar's REPORT button
            meterRt = Ui.Place(Ui.Rect(reportRoot, "Meter"), l.Meter);
            meterLabel = Ui.Text(meterRt, "Label", "SIGNAL INTEGRITY", 11, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft, FontRole.Mono);
            meterLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(meterLabel.rectTransform, 0f, -2f, l.Meter.W - 66f, 14f);
            meterValue = Ui.Text(meterRt, "Value", "", 12, UiTheme.C(Palette.Text), TextAnchor.UpperRight, FontRole.Mono);
            meterValue.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(meterValue.rectTransform, l.Meter.W - 66f, -2f, 66f, 14f);
            meter = new UMeter(meterRt, 0f, 14f, l.Meter.W, 12f, false);
            UTip.On(meterRt.gameObject, "Signal integrity of the camera network: unreported anomalies wear it down (older ones more).\nAt 0 the interference draws a real threat to the hacker.");
            topReport = Ui.Button(reportRoot, "REPORT  [R]", ToggleCard, UiIcon.Flag, Palette.ButtonFace, 12).At(l.TopReport.X, l.TopReport.Y, l.TopReport.W, l.TopReport.H);
            topLockRing = Ring(topReport.Rt);
            reportButton = Ui.Button(reportRoot, "REPORT  [R]", ToggleCard, UiIcon.Flag, Palette.ButtonFace, 14).At(l.ReportButton.X, l.ReportButton.Y, l.ReportButton.W, l.ReportButton.H);
            reportButton.Rt.name = "ReportButton";
            reportButton.Tip("Report an anomaly on a camera or in a room (key R)");
            lockRing = Ring(reportButton.Rt);

            BuildCard();
            BuildScoreCard();
        }

        static Image Ring(RectTransform parent)
        {
            Image ring = Ui.Image(parent, "LockRing", UiTheme.Circle, UiTheme.C(Palette.Danger, 0.85f));
            ring.type = Image.Type.Filled;
            ring.fillMethod = Image.FillMethod.Radial360;
            ring.fillOrigin = (int)Image.Origin360.Top;
            ring.fillClockwise = false;
            ring.rectTransform.anchorMin = ring.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            ring.rectTransform.pivot = new Vector2(1f, 0.5f);
            ring.rectTransform.anchoredPosition = new Vector2(-6f, 0f);
            ring.rectTransform.sizeDelta = new Vector2(18f, 18f);
            Ui.SetActive(ring, false);
            return ring;
        }

        void BuildCard()
        {
            ConsoleLayout l = layout;
            cardRt = Ui.Glass(reportRoot, "ReportCard", 10, true, Palette.Window);
            Ui.Place(cardRt, l.ReportCard);
            Image edge = Ui.Image(cardRt, "Accent", UiTheme.Outline(10, 1.6f), UiTheme.C(Palette.Accent, 0.9f));
            Ui.Fill(edge.rectTransform);
            float w = l.ReportCard.W, pad = 14f;
            cardTitle = Ui.Text(cardRt, "Title", "REPORT AN ANOMALY", 15, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Os);
            cardTitle.fontStyle = FontStyle.Bold;
            Ui.Place(cardTitle.rectTransform, pad, 8f, 260f, 22f);
            cardTarget = Ui.Text(cardRt, "Target", "", 14, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            cardTarget.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(cardTarget.rectTransform, pad, 30f, w - 2 * pad, 20f);
            cardHint = Ui.Text(cardRt, "Hint", "camera: 1-9, PgUp/PgDn, a feed or a map icon  ·  a room: click it on the map", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft);
            cardHint.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(cardHint.rectTransform, pad, 50f, w - 2 * pad, 16f);
            float gx = pad, gy = 70f, gw = (w - 2 * pad - 2 * 6f) / 3f, gh = 30f;
            for (int k = 0; k < GridTypes.Length; k++)
            {
                AnomalyType t = GridTypes[k];
                int row = k / 3, col = k % 3;
                UButton b = Ui.Button(cardRt, AnomalyText.TypeName(t), () => Board.PickType(t), GridIcons[k], Palette.GlassDeep, 13)
                    .At(gx + col * (gw + 6f), gy + row * (gh + 5f), gw, gh);
                b.Rt.name = "Type_" + t;
                b.Tip(AnomalyText.TypeName(t) + " (key " + GridKeys[k] + "): " + AnomalyText.TypeHelp(t));
                Text key = Ui.Text(b.Rt, "Key", GridKeys[k].ToString(), 11, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleRight, FontRole.Mono);
                Ui.Fill(key.rectTransform, 0f, 0f, 8f, 0f);
                typeButtons.Add(new TypeButton { Type = t, Button = b, Key = key });
            }
            float by = gy + 3 * (gh + 5f) + 4f;
            sendButton = Ui.Button(cardRt, "SEND REPORT  [Enter]", () => An.SendReport(session), UiIcon.Check, Palette.ButtonFace, 13).At(w - pad - 210f, by, 210f, 30f);
            sendButton.Rt.name = "SendReport";
            closeCardButton = Ui.Button(cardRt, "Close  [Esc]", () => Board.Close(), UiIcon.Close, Palette.GlassDeep, 12).At(w - pad - 210f - 8f - 120f, by, 120f, 30f);
            cardState = Ui.Text(cardRt, "State", "", 16, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Display, true);
            cardState.fontStyle = FontStyle.Bold;
            Ui.Place(cardState.rectTransform, pad, by, w - 2 * pad - 340f, 30f);
            verifyBar = new UMeter(cardRt, pad, by + 32f, w - 2 * pad, 6f, false);
            Ui.SetActive(cardRt, false);
        }

        void BuildScoreCard()
        {
            ConsoleLayout l = layout;
            float sw = Mathf.Min(520f, l.View.W - 40f), sh = 300f;
            scoreRt = Ui.Glass(reportRoot, "ScoreCard", 12, true, Palette.Window);
            Ui.Place(scoreRt, l.View.CenterX - sw * 0.5f, l.View.Y + (l.View.H - sh) * 0.5f, sw, sh);
            Image edge = Ui.Image(scoreRt, "Edge", UiTheme.Outline(12, 2f), UiTheme.C(Palette.Accent));
            Ui.Fill(edge.rectTransform);
            scoreTitle = Ui.Text(scoreRt, "Title", "END OF THE NIGHT  ·  OPERATOR'S SCORE", 18, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Display, true);
            scoreTitle.fontStyle = FontStyle.Bold;
            Ui.Place(scoreTitle.rectTransform, 22f, 14f, sw - 44f, 28f);
            scoreGrade = Ui.Text(scoreRt, "Grade", "", 80, UiTheme.C(Palette.Caution), TextAnchor.MiddleCenter, FontRole.Display, true);
            scoreGrade.fontStyle = FontStyle.Bold;
            Ui.Place(scoreGrade.rectTransform, sw - 150f, 60f, 120f, 110f);
            scoreLines = Ui.Text(scoreRt, "Lines", "", 15, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            Ui.Place(scoreLines.rectTransform, 22f, 54f, sw - 190f, sh - 100f);
            scoreClose = Ui.Button(scoreRt, "Close  [Esc]", () => scoreOpen = false, UiIcon.Close, Palette.GlassDeep, 12).At(sw - 22f - 120f, sh - 44f, 120f, 30f);
            Ui.SetActive(scoreRt, false);
        }

        /// <summary>The big view shows a frozen camera fault (its VHS clock stands still too).</summary>
        bool FrozenOnScreen()
        {
            if (!An.On) return false;
            bool any;
            int src;
            Texture frozen;
            return An.Stage.FaultOf(op.Selected, out any, out src, out frozen) == AnomalyVariant.FaultFrozen && any && frozen != null;
        }

        void ToggleCard()
        {
            if (Board.IsOpen) Board.Close();
            else An.OpenCard(op.Selected);
        }

        /// <summary>Keys of the variant: R, Tab, Enter, Esc (via <see cref="CloseOnEscape"/>) and the type grid while the card is open.</summary>
        void ReportKeys()
        {
            if (!An.On)
            {
                injected.Clear();
                return;
            }
            if (Pressed(KeyCode.R)) ToggleCard();
            referenceHeld = Input.GetKey(KeyCode.Tab) || ForceReference;
            if (Board.IsOpen)
            {
                for (int k = 0; k < GridKeys.Length; k++) if (Pressed(GridKeys[k])) Board.PickType(GridTypes[k]);
                if (Pressed(KeyCode.Return) || Pressed(KeyCode.KeypadEnter)) An.SendReport(session);
            }
            injected.Clear();
        }

        readonly System.Collections.Generic.List<KeyCode> injected = new System.Collections.Generic.List<KeyCode>();

        bool Pressed(KeyCode k) { return Input.GetKeyDown(k) || injected.Contains(k); }

        /// <summary>Smoke: a key press the next Update handles like a real one (the report card's key path).</summary>
        public void InjectKey(KeyCode k) { injected.Add(k); }

        /// <summary>Smoke: as if Tab were held (the reference view).</summary>
        public bool ForceReference { get; set; }

        /// <summary>A room clicked on the building map: the open card reports that room (no camera).</summary>
        void PickRoom(string area)
        {
            if (Board.IsOpen) Board.PickArea(area);
        }

        void TickReport(bool texts)
        {
            bool on = An.On;
            Ui.SetActive(reportRoot, on || scoreOpen);
            float t = Time.unscaledTime;
            double now = MpSession.Now;
            AnomalyBoard b = Board;

            // the score card (switch 3) when a new score arrives
            if (b.ScoreVersion != scoreShownVersion && b.Score != null)
            {
                scoreShownVersion = b.ScoreVersion;
                scoreOpen = true;
            }
            Ui.SetActive(scoreRt, scoreOpen && b.Score != null);
            if (scoreOpen && b.Score != null && texts)
            {
                Ui.Set(scoreGrade, b.Score.Grade);
                Ui.Set(scoreLines, HostToasts.ScoreLines(b.Score));
            }
            if (!on)
            {
                Ui.SetActive(frozenView, false);
                faultStatic.SetActive(false);
                Ui.SetActive(referenceView, false);
                return;
            }

            // the camera follows the selection while the card is open (the camera keys keep their meaning)
            if (b.IsOpen && op.Selected != lastSelectedForCard) An.PickCamera(op.Selected);
            lastSelectedForCard = op.Selected;

            // the meter
            int integrity = b.IntegrityPercent;
            UiColor mc = b.Stage >= DangerStage.High ? Palette.Danger : b.Stage == DangerStage.Warning ? Palette.Caution : Palette.Ok;
            bool blink = b.Stage >= DangerStage.High && !UiMotion.Blink(t, 1.6f);
            meter.Set(integrity / 100f, UiTheme.C(mc, blink ? 0.45f : 1f));
            if (b.Stage > lastStageSeen && b.Stage >= DangerStage.Warning) glitch.Trigger(t, b.Stage >= DangerStage.High ? 0.7f : 0.5f);
            lastStageSeen = b.Stage;

            // REPORT buttons and the lock ring
            bool locked = b.Locked(now);
            float left = (float)b.LockLeft(now);
            bool paused = HostPaused;
            foreach (UButton rb in new[] { reportButton, topReport })
            {
                rb.Interactable = !locked && session.Guest != null && session.Guest.IsConnected && (b.IsOpen || !paused);
                rb.SetText(locked ? AnomalyBoard.LockText(left) : b.IsOpen ? "CLOSE  [R]" : paused ? "PAUSED" : "REPORT  [R]");
                rb.SetFace(b.IsOpen ? Palette.AccentDim : Palette.ButtonFace);
            }
            foreach (Image ring in new[] { lockRing, topLockRing })
            {
                Ui.SetActive(ring, locked);
                if (locked) ring.fillAmount = Mathf.Clamp01(left / AnomalySettings.LockSeconds);
            }

            // the card
            bool opening = b.IsOpen && !cardRt.gameObject.activeSelf; // fresh texts at once, not the last card's for a frame
            Ui.SetActive(cardRt, b.IsOpen);
            if (b.IsOpen) TickCard(b, now, t, texts || opening);

            // the reference view (Calm and Normal), the faults' pictures, the bursts
            int sel = op.Selected;
            Texture2D reference = referenceHeld && An.ReferenceAllowed ? An.ReferenceOf(sel) : null;
            Ui.SetActive(referenceView, reference != null);
            Ui.SetActive(referenceLabel, reference != null);
            if (reference != null && referenceView.texture != reference) referenceView.texture = reference;
            bool any;
            int src;
            Texture frozen;
            byte fault = An.Stage.FaultOf(sel, out any, out src, out frozen);
            bool showFrozen = any && fault == AnomalyVariant.FaultFrozen && frozen != null && reference == null;
            Ui.SetActive(frozenView, showFrozen);
            if (showFrozen && frozenView.texture != frozen) frozenView.texture = frozen;
            bool burst = t - An.BurstAt < BurstSeconds && An.BurstCamera == sel;
            bool staticFault = any && fault == AnomalyVariant.FaultStatic && reference == null;
            faultStatic.SetActive((staticFault || burst) && op.SignalOf(sel) != FeedSignal.NoSignal);
            faultStatic.Tick();
            bool reset = t - An.ResetAt < 0.6f;
            resetStatic.SetActive(reset);
            resetStatic.Tick();
            bool resetBanner = t - An.ResetAt < ResetBannerSeconds;
            Ui.SetActive(resetPlate, resetBanner);
            if (resetBanner) Ui.Tint(resetText, UiTheme.C(Palette.Danger, UiMotion.Blink(t, 1.2f) ? 1f : 0.55f));
            if (An.ResetAt > lastResetSeen)
            {
                lastResetSeen = An.ResetAt;
                glitch.Trigger(t, 1f);
            }

            if (!texts) return;
            Ui.Set(meterValue, b.Holding && b.Stage == DangerStage.Limit ? "HOLDING" : integrity + " %");
            Ui.Tint(meterValue, UiTheme.C(mc));
            Ui.Set(meterLabel, "SIGNAL INTEGRITY · " + AnomalyText.Stage(b.Stage));
        }

        void TickCard(AnomalyBoard b, double now, float t, bool texts)
        {
            bool picking = b.Card == CardState.Open;
            foreach (TypeButton tb in typeButtons)
            {
                bool selected = b.CardType == tb.Type;
                tb.Button.SetFace(selected ? Palette.AccentDim : Palette.GlassDeep);
                tb.Button.Interactable = picking;
                Ui.Tint(tb.Key, UiTheme.C(selected ? Palette.Text : Palette.TextFaint));
            }
            sendButton.Interactable = b.CanSend(now) && session.Guest != null && session.Guest.IsConnected && !HostPaused;
            closeCardButton.Interactable = b.Card != CardState.Sent;
            bool verifying = b.Card == CardState.Sent || b.Card == CardState.Verifying;
            Ui.SetActive(verifyBar.Rt, verifying);
            if (verifying) verifyBar.Set(b.VerifyProgress(now), UiTheme.C(Palette.Accent));
            if (!texts) return;
            string target;
            if (b.CardCamera >= 0 && b.CardCamera < op.Anchors.Count)
            {
                AnchorSpec a = op.Anchors[b.CardCamera];
                BuildingArea area = BuildingModel.Find(b.CardArea);
                target = VhsClock.CamTag(b.CardCamera) + "  " + a.Name + (area != null ? "  ·  " + area.Label : "");
            }
            else
            {
                BuildingArea area = BuildingModel.Find(b.CardArea);
                target = "ROOM  " + (area != null ? area.Label : b.CardArea) + "  (no camera)";
            }
            Ui.Set(cardTarget, target + (b.CardType != AnomalyType.None ? "   ·   " + AnomalyText.TypeName(b.CardType).ToUpperInvariant() : "   ·   pick a type"));
            switch (b.Card)
            {
                case CardState.Open:
                    Ui.Set(cardState, "");
                    break;
                case CardState.Sent:
                case CardState.Verifying:
                    Ui.Set(cardState, "VERIFYING" + new string('.', 1 + (int)(t * 3f) % 3));
                    Ui.Tint(cardState, UiTheme.C(Palette.Accent));
                    break;
                case CardState.Result:
                {
                    AnomalyReportResultMsg r = b.LastResult;
                    bool good = r != null && (r.Outcome == ReportOutcome.Correct || r.Outcome == ReportOutcome.Confirmed);
                    string text = r != null ? AnomalyText.Outcome(r.Outcome, b.Settings.ReportsClear) : "";
                    if (r != null && r.CoinsPaid > 0) text += "  ·  +" + r.CoinsPaid + " DOS";
                    if (r != null && r.Outcome == ReportOutcome.Locked) text += " " + Mathf.CeilToInt(r.LockSeconds) + " s";
                    Ui.Set(cardState, text);
                    Ui.Tint(cardState, UiTheme.C(good ? Palette.Ok : Palette.Danger));
                    break;
                }
            }
        }

        /// <summary>Smoke: a type button's and the send button's screen points (EventSystem click path).</summary>
        public Vector2 TypeButtonScreenPoint(AnomalyType t)
        {
            foreach (TypeButton tb in typeButtons) if (tb.Type == t) return CenterOnScreen(tb.Button.Rt);
            return Vector2.zero;
        }

        public Vector2 SendButtonScreenPoint() { return sendButton != null ? CenterOnScreen(sendButton.Rt) : Vector2.zero; }

        public Vector2 ReportButtonScreenPoint() { return reportButton != null ? CenterOnScreen(reportButton.Rt) : Vector2.zero; }
    }
}
