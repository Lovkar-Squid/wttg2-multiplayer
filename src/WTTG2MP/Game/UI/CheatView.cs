using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// The cheat controls (decisions "Cheats"), built into a given rectangle: the F9 window on the hacker's side and the CHEATS
    /// tab of the operator console use the same view. Coins (an amount field, add / remove, +100, +1000), the threats, time,
    /// free deliveries, the next key, "no threats", the anomaly cheats when the host runs them, the last answer and the cheat
    /// log. Every button goes through <see cref="CheatCenter.Use"/> (host: run here; guest: a request the host answers).
    /// </summary>
    internal sealed class CheatView
    {
        const float RowH = 26f, Gap = 4f, HeaderH = 20f;
        const int LogLines = 8;

        sealed class CheatButton
        {
            public CheatId Id;
            public int Amount;
            public string Label;
            public UButton Button;
        }

        sealed class Group
        {
            public CheatGroup Kind;
            public Text Header;
            public RectTransform HeaderRow;
            public readonly List<CheatButton> Buttons = new List<CheatButton>();
        }

        readonly CheatCenter cheats;
        readonly Func<string> coins;
        readonly float width;
        readonly int columns;
        readonly RectTransform content;
        readonly ScrollRect scroll;
        readonly List<Group> groups = new List<Group>();
        readonly Text coinsText, offText, answer;
        readonly InputField amountField;
        readonly UButton addButton, removeButton;
        readonly UToggle noThreats;
        readonly RectTransform amountRow;
        readonly List<Text> logRows = new List<Text>();
        readonly Text logHeader;
        string amountText = "500";

        /// <param name="coins">The hacker's DOS coins as text (null: not known on this side).</param>
        public CheatView(RectTransform parent, float w, CheatCenter cheats, Func<string> coins)
        {
            this.cheats = cheats;
            this.coins = coins;
            width = w - 8f;
            columns = width >= 420f ? 3 : 2;
            content = Ui.Scroll(parent, "Cheats", out scroll);
            Ui.Fill((RectTransform)scroll.transform);

            offText = Ui.Text(content, "Off", "", 13, UiTheme.C(Palette.Warn), TextAnchor.UpperLeft);
            answer = Ui.Text(content, "Answer", "", 13, UiTheme.C(Palette.Ok), TextAnchor.UpperLeft);

            Group g = NewGroup(CheatGroup.Coins, "DOS coins", UiIcon.Coin);
            coinsText = Ui.Text(g.HeaderRow, "Coins", "", 13, UiTheme.C(Palette.Caution), TextAnchor.MiddleRight, FontRole.Mono);
            coinsText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(coinsText.rectTransform, width - 150f, 0f, 150f, HeaderH);
            amountRow = Ui.Rect(content, "Amount");
            amountField = Ui.Input(amountRow, "Amount", amountText, 6, false, "amount");
            amountField.contentType = InputField.ContentType.IntegerNumber;
            amountField.onValueChanged.AddListener(s => amountText = s);
            amountField.onEndEdit.AddListener(s => UiRoot.Unfocus());
            float aw = Mathf.Min(110f, width * 0.3f), bw = (width - aw - 2 * Gap) / 2f;
            Ui.Place((RectTransform)amountField.transform, 0f, 0f, aw, RowH);
            addButton = Ui.Button(amountRow, "Add", () => Coins(CheatId.AddCoins), UiIcon.Coin).At(aw + Gap, 0f, bw, RowH);
            removeButton = Ui.Button(amountRow, "Remove", () => Coins(CheatId.RemoveCoins), null, Palette.ButtonDanger).At(aw + Gap + bw + Gap, 0f, bw, RowH);
            addButton.Tip(CheatTable.Get(CheatId.AddCoins).Help);
            removeButton.Tip(CheatTable.Get(CheatId.RemoveCoins).Help);
            Add(g, CheatId.AddCoins, 100, "+100", null);
            Add(g, CheatId.AddCoins, 1000, "+1000", null);

            g = NewGroup(CheatGroup.Threats, "Threats now", UiIcon.Warning);
            foreach (CheatId id in new[] { CheatId.Hitman, CheatId.Cult, CheatId.PoliceTrace, CheatId.PoliceWarning, CheatId.Blackout,
                CheatId.BreakerOn, CheatId.DollMaker, CheatId.Breather, CheatId.HackAttack, CheatId.Virus })
                Add(g, id, 0, CheatTable.Get(id).Label, id == CheatId.BreakerOn ? (UiColor?)null : Palette.ButtonDanger);

            g = NewGroup(CheatGroup.Time, "Time", UiIcon.Clock);
            Add(g, CheatId.SkipTime, 10, "+10 min", null);
            Add(g, CheatId.SkipTime, 60, "+1 hour", null);

            g = NewGroup(CheatGroup.Items, "Free delivery (shadow market)", UiIcon.Sensor);
            foreach (CheatItem i in CheatTable.Items) Add(g, CheatId.FreeItem, i.Product, i.Name, null);

            g = NewGroup(CheatGroup.Web, "Keys", UiIcon.Key);
            Add(g, CheatId.RevealKey, 0, CheatTable.Get(CheatId.RevealKey).Label, null);

            g = NewGroup(CheatGroup.Switches, "Switches", UiIcon.Gear);
            noThreats = new UToggle(content, "No threats (pause the threat timers)", false, 0f, 0f, width);
            noThreats.Changed = v => cheats.Use(CheatId.NoThreats, v ? 1 : 0);
            UTip.On(noThreats.Rt.gameObject, CheatTable.Get(CheatId.NoThreats).Help);

            g = NewGroup(CheatGroup.Anomalies, "Anomalies", UiIcon.Eye);
            Add(g, CheatId.SpawnAnomaly, 0, CheatTable.Get(CheatId.SpawnAnomaly).Label, null);
            Add(g, CheatId.ClearAnomalies, 0, CheatTable.Get(CheatId.ClearAnomalies).Label, null);

            logHeader = Ui.Header(content, "Cheat log", 0f, 0f, width, UiIcon.Clock);
            for (int i = 0; i < LogLines; i++)
            {
                Text t = Ui.Text(content, "Log" + i, "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
                logRows.Add(t);
            }
        }

        public RectTransform Root { get { return (RectTransform)scroll.transform; } }

        Group NewGroup(CheatGroup kind, string title, UiIcon icon)
        {
            var g = new Group { Kind = kind };
            g.Header = Ui.Header(content, title, 0f, 0f, width, icon);
            g.HeaderRow = (RectTransform)g.Header.transform.parent;
            groups.Add(g);
            return g;
        }

        void Add(Group g, CheatId id, int amount, string label, UiColor? face)
        {
            var b = new CheatButton { Id = id, Amount = amount, Label = label };
            b.Button = Ui.Button(content, label, () => cheats.Use(b.Id, b.Amount), null, face, 12);
            b.Button.Label.resizeTextForBestFit = true;
            b.Button.Label.resizeTextMinSize = TextSize.Min;
            b.Button.Label.resizeTextMaxSize = 12;
            CheatDef d = CheatTable.Get(id);
            b.Button.Tip(id == CheatId.FreeItem ? label + ": " + d.Help : d.Help);
            g.Buttons.Add(b);
        }

        void Coins(CheatId id)
        {
            int n;
            if (!int.TryParse(amountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n <= 0)
            {
                amountField.text = "500";
                return;
            }
            cheats.Use(id, Mathf.Min(n, CheatTable.MaxCoins));
        }

        /// <summary>Lays out and refreshes the view (call at the text rate while it is shown).</summary>
        public void Refresh()
        {
            bool on = cheats.Enabled;
            float y = 0f;
            if (!on)
            {
                Ui.Set(offText, OffReason());
                Ui.SetActive(offText, true);
                Ui.Place(offText.rectTransform, 0f, y, width, Mathf.Max(20f, offText.preferredHeight));
                y += Mathf.Max(20f, offText.preferredHeight) + 8f;
            }
            else Ui.SetActive(offText, false);

            bool fresh = Time.unscaledTime - cheats.LastAnswerAt < 10f && !string.IsNullOrEmpty(cheats.LastAnswer);
            Ui.SetActive(answer, fresh);
            if (fresh)
            {
                Ui.Set(answer, (cheats.LastAnswerOk ? "✓ " : "✗ ") + cheats.LastAnswer);
                Ui.Tint(answer, UiTheme.C(cheats.LastAnswerOk ? Palette.Ok : Palette.Warn));
                float h = Mathf.Max(18f, answer.preferredHeight);
                Ui.Place(answer.rectTransform, 0f, y, width, h);
                y += h + 6f;
            }

            bool anomalies = cheats.AnomaliesOn;
            float bw = (width - (columns - 1) * Gap) / columns;
            foreach (Group g in groups)
            {
                bool show = g.Kind != CheatGroup.Anomalies || anomalies;
                Ui.SetActive(g.HeaderRow, show);
                foreach (CheatButton b in g.Buttons) b.Button.SetActive(show);
                if (!show) continue;
                Ui.Place(g.HeaderRow, 0f, y, width, HeaderH);
                y += HeaderH + 4f;
                if (g.Kind == CheatGroup.Coins)
                {
                    string c = coins != null ? coins() : null;
                    Ui.Set(coinsText, c ?? "");
                    Ui.Place(amountRow, 0f, y, width, RowH);
                    addButton.Interactable = on && !cheats.Waiting(CheatId.AddCoins);
                    removeButton.Interactable = on && !cheats.Waiting(CheatId.RemoveCoins);
                    y += RowH + Gap;
                }
                if (g.Kind == CheatGroup.Switches)
                {
                    noThreats.Set(cheats.NoThreatsShown);
                    noThreats.Interactable = on && !cheats.Waiting(CheatId.NoThreats);
                    Ui.Place(noThreats.Rt, 0f, y, width, 22f);
                    y += 22f + Gap;
                }
                int k = 0;
                foreach (CheatButton b in g.Buttons)
                {
                    int col = k % columns;
                    if (col == 0 && k > 0) y += RowH + Gap;
                    b.Button.At(col * (bw + Gap), y, bw, RowH);
                    bool waiting = cheats.Waiting(b.Id);
                    b.Button.Interactable = on && !waiting;
                    b.Button.SetText(waiting ? "…" : b.Label);
                    k++;
                }
                if (k > 0) y += RowH + Gap;
                y += 6f;
            }

            Ui.Place((RectTransform)logHeader.transform.parent, 0f, y, width, HeaderH);
            y += HeaderH + 4f;
            IList<string> lines = cheats.History.Lines;
            for (int i = 0; i < logRows.Count; i++)
            {
                int li = lines.Count - 1 - i;
                Text t = logRows[i];
                bool show = li >= 0 || i == 0;
                Ui.SetActive(t, show);
                if (!show) continue;
                Ui.Set(t, li >= 0 ? lines[li] : "no cheat used yet");
                float h = Mathf.Max(16f, t.preferredHeight);
                Ui.Place(t.rectTransform, 0f, y, width, h);
                y += h + 2f;
            }
            if (Mathf.Abs(content.sizeDelta.y - (y + 8f)) > 0.5f) content.sizeDelta = new Vector2(content.sizeDelta.x, y + 8f);
        }

        string OffReason()
        {
            MpSession s = Plugin.Instance.Session;
            if (s.Role == Role.Guest) return "Cheats are off in this session. The host turns them on in the F8 menu (Cheats) before the game starts.";
            if (s.IsHosting) return "Cheats are off. Turn on \"Cheats for both players\" in the F8 menu on the title screen; it applies to the next game.";
            return "Cheats are off. Turn on \"Cheats in single player\" in the F8 menu (or AllowInSinglePlayer in BepInEx/config/wttg2mp.cfg).";
        }
    }
}
