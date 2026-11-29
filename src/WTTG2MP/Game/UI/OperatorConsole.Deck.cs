using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Modes.Director;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// Mode B on the console (plan M7 "The director's screen"): the BUDGET meter in the anomaly meter's place, the RESPITE badge in
    /// the top REPORT button's place, the DECK in the right panel instead of the remote actions (one row per card with its key,
    /// cost, cooldown bar and the host's status line; the aim row; SEND with the lethal confirm step; the armed traps with CANCEL),
    /// and the run's summary card over the view. Keys Q W E R T Y U I O P select cards 1-10, Enter sends, Backspace cancels the
    /// newest trap. Everything reads Core <see cref="DirectorBoard"/>; the host decides.
    /// </summary>
    internal sealed partial class OperatorConsole
    {
        static readonly KeyCode[] DeckKeys = { KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.R, KeyCode.T, KeyCode.Y, KeyCode.U, KeyCode.I, KeyCode.O, KeyCode.P };
        const float DeckRowH = 20f;

        sealed class DeckRow
        {
            public DirectorCard Card;
            public UButton Button;
            public Text Key, Name, Cost, Status;
            public UMeter Cool;
        }

        sealed class AimButton
        {
            public DirectorTrigger Trigger;
            public UButton Button;
        }

        readonly List<DeckRow> deckRows = new List<DeckRow>();
        readonly List<AimButton> aimButtons = new List<AimButton>();
        readonly UButton[] trapCancel = new UButton[DirectorDeck.MaxTraps];
        readonly Text[] trapText = new Text[DirectorDeck.MaxTraps];
        RectTransform deckRoot, budgetRt, dirSumRt;
        UMeter budgetMeter;
        Text budgetLabel, budgetValue, deckAnswer, trapsLabel, dirSumTitle, dirSumLines;
        UBadge respiteBadge;
        UButton deckSend, deckAuto, dirSumClose;
        InputField messageField;
        int dirSumShownVersion;
        bool dirSumOpen;
        float deckBottom, aimY;

        DirectorGuest Dir { get { return Plugin.Instance.DirectorGuest; } }
        DirectorBoard DBoard { get { return Plugin.Instance.DirectorGuest.Board; } }

        /// <summary>The director's summary card is shown (smoke).</summary>
        public bool DirectorSummaryShown { get { return dirSumRt != null && dirSumRt.gameObject.activeSelf; } }

        /// <summary>Builds the deck at <paramref name="y"/> in the right panel; returns where it ends.</summary>
        float BuildDeck(float x, float y, float w)
        {
            deckRoot = Ui.Place(Ui.Rect(rightRoot, "Deck"), x, y, w, 10f);
            Ui.Header(deckRoot, "Threat deck", 0f, 0f, w - 168f, UiIcon.Skull);
            Text hint = Ui.Text(deckRoot, "Hint", "Q-P select · Enter send", 11, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleRight, FontRole.Mono);
            hint.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(hint.rectTransform, w - 160f, 0f, 160f, 20f);
            float ry = 22f;
            for (int i = 0; i < DirectorDeck.All.Length; i++)
            {
                CardDef d = DirectorDeck.All[i];
                DirectorCard card = d.Card;
                var r = new DeckRow { Card = card };
                r.Button = Ui.Button(deckRoot, "", () => DBoard.Select(card), null, Palette.GlassDeep, 12).At(0f, ry, w, DeckRowH - 2f);
                r.Button.Rt.name = "Card_" + card;
                r.Button.Tip(d.Name + ": " + d.Help + " Cost " + DirectorText.Points(d.Cost) + (d.Cooldown > 0 ? ", cooldown " + DirectorText.Clock(d.Cooldown) : "") + (d.OncePerRun ? ", once per run" : "") + ".");
                Image icon = Ui.Icon(r.Button.Rt, CardIcon(card), UiTheme.C(d.Lethal ? Palette.Danger : d.Kind == CardKind.Scare ? Palette.Accent : Palette.Caution));
                Ui.Place(icon.rectTransform, 4f, 2f, 14f, 14f);
                r.Key = Ui.Text(r.Button.Rt, "Key", i < DeckKeys.Length ? DeckKeys[i].ToString() : "", 11, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleCenter, FontRole.Mono);
                Ui.Place(r.Key.rectTransform, 20f, 0f, 14f, DeckRowH - 2f);
                r.Name = Ui.Text(r.Button.Rt, "Name", d.Name, 12, UiTheme.C(Palette.Text));
                r.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Name.rectTransform, 36f, 0f, 112f, DeckRowH - 2f);
                r.Cost = Ui.Text(r.Button.Rt, "Cost", Pips(d.Cost), 11, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
                r.Cost.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Cost.rectTransform, 148f, 0f, 46f, DeckRowH - 2f);
                r.Status = Ui.Text(r.Button.Rt, "Status", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight);
                r.Status.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Status.rectTransform, 194f, 0f, w - 198f, DeckRowH - 2f);
                r.Cool = new UMeter(r.Button.Rt, 36f, DeckRowH - 5f, w - 40f, 3f, false);
                deckRows.Add(r);
                ry += DeckRowH;
            }
            // the aim row: the card's triggers (radio buttons, "Now" first), or the message field for the Message card
            ry += 4f;
            Text aim = Ui.Text(deckRoot, "AimLabel", "AIM", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            aim.fontStyle = FontStyle.Bold;
            Ui.Place(aim.rectTransform, 0f, ry, 34f, 22f);
            aimY = ry;
            float bx = 36f, bw = (w - bx - 4 * 3f) / 5f;
            foreach (DirectorTrigger t in new[] { DirectorTrigger.Now, DirectorTrigger.AtPc, DirectorTrigger.AwayFromPc, DirectorTrigger.Outside, DirectorTrigger.Bathroom, DirectorTrigger.MainRoom, DirectorTrigger.Online, DirectorTrigger.DeadDrop })
            {
                DirectorTrigger trig = t;
                var a = new AimButton { Trigger = t };
                a.Button = Ui.Button(deckRoot, DirectorDeck.TriggerButton(t), () => DBoard.SetAim(trig), null, Palette.GlassDeep, 12).At(bx, ry, bw, 22f);
                a.Button.Rt.name = "Aim_" + t;
                a.Button.Tip(t == DirectorTrigger.Now ? "Fire now" : "A trap: fires when the hacker is " + DirectorDeck.TriggerText(t) + " (the trigger must hold 1 s; expires after 4 min, half the points back)");
                aimButtons.Add(a);
            }
            messageField = Ui.Input(deckRoot, "Message", DBoard.Message, DirectorDeck.MaxMessage, false, "message for the hacker (80 characters)");
            Ui.Place((RectTransform)messageField.transform, bx, ry, w - bx, 22f);
            messageField.onValueChanged.AddListener(s => DBoard.Message = s);
            messageField.onEndEdit.AddListener(s => UiRoot.Unfocus());
            ry += 26f;
            deckSend = Ui.Button(deckRoot, "SEND", () => Dir.Press(session), UiIcon.Check, Palette.ButtonDanger, 13).At(0f, ry, w - 104f, 26f);
            deckSend.Rt.name = "DeckSend";
            // auto mode: the robot director plays the deck by the same rules while the director is away (key A)
            deckAuto = Ui.Button(deckRoot, "AUTO: OFF", () => Dir.ToggleAuto(session), UiIcon.Clock, Palette.GlassDeep, 12).At(w - 100f, ry, 100f, 26f);
            deckAuto.Rt.name = "DeckAuto";
            deckAuto.Tip("Auto mode (A): while you are away a robot director plays the deck for you by exactly your rules (the same points, costs, one threat at a time, the respites, scares only in the first 2 minutes, Lucas only once the game armed him, the cue). Switch it off to take over at once.");
            ry += 28f;
            deckAnswer = Ui.Text(deckRoot, "Answer", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft);
            deckAnswer.horizontalOverflow = HorizontalWrapMode.Wrap;
            deckAnswer.resizeTextForBestFit = true;
            deckAnswer.resizeTextMinSize = TextSize.MinMono;
            deckAnswer.resizeTextMaxSize = 12;
            Ui.Place(deckAnswer.rectTransform, 0f, ry, w, 18f);
            ry += 20f;
            trapsLabel = Ui.Text(deckRoot, "Traps", "ARMED TRAPS", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            trapsLabel.fontStyle = FontStyle.Bold;
            Ui.Place(trapsLabel.rectTransform, 0f, ry, w, 16f);
            ry += 16f;
            for (int k = 0; k < DirectorDeck.MaxTraps; k++)
            {
                int slot = k;
                trapText[k] = Ui.Text(deckRoot, "Trap" + k, "", 12, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
                trapText[k].horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(trapText[k].rectTransform, 0f, ry, w - 86f, 20f);
                trapCancel[k] = Ui.Button(deckRoot, "CANCEL", () => CancelTrap(slot), UiIcon.Close, Palette.GlassDeep, 11).At(w - 82f, ry, 82f, 20f);
                trapCancel[k].Rt.name = "CancelTrap" + k;
                ry += 22f;
            }
            deckRoot.sizeDelta = new Vector2(w, ry);
            return y + ry;
        }

        void CancelTrap(int slot)
        {
            DirectorStateMsg st = DBoard.State;
            if (st == null || slot >= st.Traps.Count) return;
            Dir.Cancel(session, st.Traps[slot].Id);
        }

        static string Pips(int cost)
        {
            if (cost <= 0) return "free";
            return cost <= 6 ? new string('●', cost) : cost + " ●";
        }

        internal static UiIcon CardIcon(DirectorCard c)
        {
            switch (c)
            {
                case DirectorCard.Knock: return UiIcon.Knock;
                case DirectorCard.Message: return UiIcon.Bell;
                case DirectorCard.FalseAlert: return UiIcon.Signal;
                case DirectorCard.Virus: return UiIcon.Strange;
                case DirectorCard.Blackout: return UiIcon.Power;
                case DirectorCard.Hack: return UiIcon.Monitor;
                case DirectorCard.Trace: return UiIcon.Wifi;
                case DirectorCard.Breather: return UiIcon.Door;
                case DirectorCard.Cult: return UiIcon.Figure;
                case DirectorCard.Lucas: return UiIcon.Skull;
                case DirectorCard.DollMaker: return UiIcon.Person;
                case DirectorCard.Wake: return UiIcon.Clock;
                default: return UiIcon.Warning;
            }
        }

        /// <summary>The top bar's budget meter and respite badge, and the console's summary card (mode B).</summary>
        void BuildDirectorTop()
        {
            ConsoleLayout l = layout;
            budgetRt = Ui.Place(Ui.Rect(topLayer, "Budget"), l.Meter);
            budgetLabel = Ui.Text(budgetRt, "Label", "BUDGET", 11, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft, FontRole.Mono);
            budgetLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(budgetLabel.rectTransform, 0f, -2f, l.Meter.W - 66f, 14f);
            budgetValue = Ui.Text(budgetRt, "Value", "", 12, UiTheme.C(Palette.Caution), TextAnchor.UpperRight, FontRole.Mono);
            budgetValue.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(budgetValue.rectTransform, l.Meter.W - 66f, -2f, 66f, 14f);
            budgetMeter = new UMeter(budgetRt, 0f, 14f, l.Meter.W, 12f, false);
            UTip.On(budgetRt.gameObject, "The director's points: they grow on the hacker's run time (not while paused, during a threat or while you are away) up to the cap. Cards cost points; a refused card costs nothing, a cancelled trap gives all back, an expired one half.");
            respiteBadge = new UBadge(topLayer, "READY", Palette.Ok, l.TopReport.X, l.TopReport.Y + 4f, l.TopReport.W, 22f, 12);
            UTip.On(respiteBadge.Rt.gameObject, "GRACE: the first minutes allow only scares. RESPITE: after a threat ends the next one must wait. HELD: the hacker paused the game.");

            float sw = Mathf.Min(720f, l.View.W - 40f), sh = Mathf.Min(520f, l.View.H - 40f);
            dirSumRt = Ui.Glass(topLayer, "DirectorSummary", 12, true, Palette.Window);
            Ui.Place(dirSumRt, l.View.CenterX - sw * 0.5f, l.View.Y + (l.View.H - sh) * 0.5f, sw, sh);
            Image edge = Ui.Image(dirSumRt, "Edge", UiTheme.Outline(12, 2f), UiTheme.C(Palette.Accent));
            Ui.Fill(edge.rectTransform);
            Text sub = Ui.Text(dirSumRt, "Sub", "END OF THE NIGHT  ·  THE DIRECTOR'S SUMMARY", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Os);
            Ui.Place(sub.rectTransform, sw - 22f - 380f, 14f, 380f, 28f);
            dirSumTitle = Ui.Text(dirSumRt, "Title", "", 24, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Display, true);
            dirSumTitle.fontStyle = FontStyle.Bold;
            Ui.Place(dirSumTitle.rectTransform, 22f, 12f, sw - 420f, 32f);
            dirSumLines = Ui.Text(dirSumRt, "Lines", "", 13, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            Ui.Place(dirSumLines.rectTransform, 22f, 52f, sw - 44f, sh - 104f);
            dirSumClose = Ui.Button(dirSumRt, "Close  [Esc]", () => dirSumOpen = false, UiIcon.Close, Palette.GlassDeep, 12).At(sw - 22f - 120f, sh - 44f, 120f, 30f);
            Ui.SetActive(dirSumRt, false);
        }

        /// <summary>The director's keys (only in mode B; 1-9 stay the cameras, M the map).</summary>
        void DirectorKeys()
        {
            if (!op.DirectorView) return;
            for (int i = 0; i < DeckKeys.Length; i++) if (Pressed(DeckKeys[i])) DBoard.SelectKey(i);
            if (Pressed(KeyCode.Return) || Pressed(KeyCode.KeypadEnter)) Dir.Press(session);
            if (Pressed(KeyCode.Backspace)) Dir.CancelNewest(session);
            if (Pressed(KeyCode.A)) Dir.ToggleAuto(session);
        }

        void TickDeck(bool texts)
        {
            if (deckRoot == null) return;
            DirectorBoard b = DBoard;
            double now = MpSession.Now;
            float t = Time.unscaledTime;
            DirectorStateMsg st = b.State;
            // the summary card when a new summary arrives (the lobby keeps the last one)
            if (b.SummaryVersion != dirSumShownVersion && b.Summary != null)
            {
                dirSumShownVersion = b.SummaryVersion;
                dirSumOpen = true;
            }
            Ui.SetActive(dirSumRt, dirSumOpen && b.Summary != null);
            if (dirSumOpen && b.Summary != null && texts)
            {
                DirectorSummary s = b.Summary;
                Ui.Set(dirSumTitle, DirectorRun.ResultText(s.Result));
                Ui.Tint(dirSumTitle, UiTheme.C(s.Result == DirectorResult.DirectorWon ? Palette.Ok : s.Result == DirectorResult.HackerWon ? Palette.Danger : Palette.Accent));
                Ui.Set(dirSumLines, s.Lines(true));
            }

            // the budget: the meter shows the points of the cap, its colour blinks while held
            int cap = st != null && st.Settings != null ? st.Settings.MaxPoints : 10;
            double pts = b.PointsNow(now);
            budgetMeter.Set((float)(pts / cap), UiTheme.C(st != null && st.RegenHeld && !UiMotion.Blink(t, 0.8f) ? Palette.TextFaint : Palette.Caution));

            bool connected = session.Guest != null && session.Guest.IsConnected;
            bool waiting = Dir.Tracker.Waiting;
            foreach (DeckRow r in deckRows)
            {
                CardStatus cs = b.StatusOf(r.Card);
                bool ready = b.Ready(r.Card);
                bool sel = b.Selected == r.Card;
                // the selected row: a solid cyan face with dark text (the hover tint only brightens it; grey or white text on
                // the brightened face was hard to read, review L-9)
                r.Button.SetFace(sel ? Palette.Accent : ready ? Palette.ButtonFace : Palette.GlassDeep);
                string status = r.Status.text;
                Ui.Tint(r.Status, UiTheme.C(sel ? Palette.TextOnAccent : ready ? Palette.Ok : status == "ARMED" ? Palette.Caution : Palette.TextDim));
                Ui.Tint(r.Name, UiTheme.C(sel ? Palette.TextOnAccent : ready ? Palette.Text : Palette.TextDim));
                Ui.Tint(r.Key, UiTheme.C(sel ? Palette.TextOnAccent : Palette.TextFaint));
                Ui.Tint(r.Cost, UiTheme.C(sel ? Palette.TextOnAccent : Palette.Caution));
                CardDef d = DirectorDeck.Get(r.Card);
                float cool = d != null && d.Cooldown > 0 ? Mathf.Clamp01(cs.CooldownLeft / (float)d.Cooldown) : 0f;
                Ui.SetActive(r.Cool.Rt, cool > 0f);
                if (cool > 0f) r.Cool.Set(cool, UiTheme.C(Palette.Warn));
            }
            CardDef sd = DirectorDeck.Get(b.Selected);
            bool message = b.Selected == DirectorCard.Message;
            Ui.SetActive((RectTransform)messageField.transform, message);
            foreach (AimButton a in aimButtons)
            {
                bool shown = !message && sd != null && sd.Allows(a.Trigger);
                Ui.SetActive(a.Button.Rt, shown);
                a.Button.SetFace(b.Aim == a.Trigger ? Palette.AccentDim : Palette.GlassDeep);
            }
            bool confirming = b.Confirming(now);
            deckSend.Interactable = b.CanSend && connected && !waiting && !HostPaused;
            deckSend.SetFace(confirming && UiMotion.Blink(t, 3f) ? Palette.Danger : sd != null && sd.Lethal ? Palette.ButtonDanger : Palette.ButtonFace);
            bool auto = b.AutoOn;
            deckAuto.Interactable = connected && st != null && !st.Ended;
            deckAuto.SetFace(auto ? (UiMotion.Blink(t, 1.2f) ? Palette.Caution : Palette.AccentDim) : Palette.GlassDeep);

            if (!texts) return;
            // aim buttons laid out left to right in the order of the card's triggers
            float bx = 36f, bw = (RightW - bx - 4 * 3f) / 5f;
            if (sd != null)
            {
                int k = 0;
                foreach (DirectorTrigger trig in sd.Triggers)
                    foreach (AimButton a in aimButtons)
                        if (a.Trigger == trig)
                        {
                            a.Button.At(bx + k * (bw + 3f), aimY, bw, 22f);
                            k++;
                        }
            }
            Ui.Set(budgetValue, b.PointsText(now));
            Ui.Set(budgetLabel, "BUDGET · " + b.NextText(now) + (auto ? " · ROBOT" : ""));
            string badge = b.RespiteText(HostPaused);
            respiteBadge.Set(badge, badge == "READY" ? Palette.Ok : badge.StartsWith("RESPITE") || badge.StartsWith("GRACE") ? Palette.Warn : Palette.TextFaint);
            foreach (DeckRow r in deckRows)
            {
                Ui.Set(r.Status, b.StatusText(r.Card)); // its colour follows in the frame loop above
                r.Button.Tip(DirectorDeck.Get(r.Card).Help + " · " + b.LongStatus(r.Card));
            }
            deckSend.SetText(waiting ? "…" : auto ? "ROBOT PLAYS" : b.SendText(now));
            deckAuto.SetText(b.AutoText);
            bool fresh = b.LastAnswer != null && now - b.LastAnswerAt < 12;
            Ui.Set(deckAnswer, fresh ? b.LastAnswer : auto ? "AUTO MODE: the robot director is playing the deck (A takes over)" : (st != null && st.Holding ? "The game's own threats are held (the police trace still runs): every other threat is yours." : ""));
            Ui.Tint(deckAnswer, UiTheme.C(fresh ? (b.LastAnswerOk ? Palette.Ok : Palette.Danger) : auto ? Palette.Caution : Palette.TextFaint));
            int n = st != null ? st.Traps.Count : 0;
            Ui.Set(trapsLabel, n == 0 ? "ARMED TRAPS: none" : "ARMED TRAPS (" + n + " of " + DirectorDeck.MaxTraps + ")");
            for (int k = 0; k < DirectorDeck.MaxTraps; k++)
            {
                bool on = k < n;
                Ui.SetActive(trapText[k], on);
                Ui.SetActive(trapCancel[k].Rt, on);
                if (!on) continue;
                TrapInfo tr = st.Traps[k];
                Ui.Set(trapText[k], DirectorBoard.TrapText(tr));
                trapCancel[k].Interactable = !tr.Firing && connected && !waiting;
            }
        }

        // ---------------------------------------------------------------- smoke: click path points

        public Vector2 DeckRowScreenPoint(DirectorCard c)
        {
            foreach (DeckRow r in deckRows) if (r.Card == c) return CenterOnScreen(r.Button.Rt);
            return Vector2.zero;
        }

        public Vector2 AimScreenPoint(DirectorTrigger t)
        {
            foreach (AimButton a in aimButtons) if (a.Trigger == t) return CenterOnScreen(a.Button.Rt);
            return Vector2.zero;
        }

        public Vector2 DeckSendScreenPoint() { return deckSend != null ? CenterOnScreen(deckSend.Rt) : Vector2.zero; }

        public Vector2 DeckAutoScreenPoint() { return deckAuto != null ? CenterOnScreen(deckAuto.Rt) : Vector2.zero; }

        /// <summary>The auto button's text (smoke).</summary>
        public string DeckAutoText { get { return deckAuto != null ? deckAuto.Label.text : null; } }

        public Vector2 CancelTrapScreenPoint(int slot) { return slot >= 0 && slot < trapCancel.Length && trapCancel[slot] != null ? CenterOnScreen(trapCancel[slot].Rt) : Vector2.zero; }

        public bool DeckShown { get { return deckRoot != null && deckRoot.gameObject.activeInHierarchy; } }
    }
}
