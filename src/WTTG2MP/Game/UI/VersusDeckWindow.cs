using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Ui;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.Modes.Director;
using WTTG2MP.Game.UI.Kit;
using VersusSide = WTTG2MP.Game.Modes.Versus.VersusSide;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// Mode D's attack window "Rival.exe" (plan M8 + M9 step 3, F5 = <c>[Versus] DeckKey</c>), in the style of Cheats.exe: the deck rows
    /// (icon, name, price in DOS coins, cooldown bar, the status line the rival's world sends: mode B's <see cref="DirectorBoard"/>), the
    /// aim row ("Now" first) or the taunt's text, SEND (a deadly card asks for a second click within 3 s), the armed traps with CANCEL,
    /// the coins free (the game's coins minus open reservations) and the last eight attack lines of both directions. Keys while open:
    /// Q-P select, Enter sends, Backspace cancels the newest trap. It locks the player's controls (<see cref="GameLock"/>), works anywhere
    /// in the apartment, is refused while the world is held and after the race, and closes when a threat starts or ends in the own world.
    /// </summary>
    internal sealed class VersusDeckWindow
    {
        static readonly KeyCode[] DeckKeys = { KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.R, KeyCode.T, KeyCode.Y, KeyCode.U, KeyCode.I, KeyCode.O, KeyCode.P };
        const float WinW = 560f, RowH = 20f;

        sealed class Row
        {
            public DirectorCard Card;
            public UButton Button;
            public Text Key, Name, Cost, Status;
            public UMeter Cool;
        }

        sealed class Aim
        {
            public DirectorTrigger Trigger;
            public UButton Button;
        }

        readonly MpConfig cfg;
        readonly HostToasts toasts;
        readonly List<Row> rows = new List<Row>();
        readonly List<Aim> aims = new List<Aim>();
        readonly UButton[] trapCancel = new UButton[DirectorDeck.MaxTraps];
        readonly Text[] trapText = new Text[DirectorDeck.MaxTraps];
        readonly HashSet<KeyCode> injected = new HashSet<KeyCode>();
        RectTransform layer;
        UWindow win;
        Text coinsText, answer, trapsLabel, logText;
        UButton send;
        InputField message;
        float aimY, nextRefresh;
        bool open;
        int lastThreat = -1;

        public VersusDeckWindow(MpConfig cfg, HostToasts toasts)
        {
            this.cfg = cfg;
            this.toasts = toasts;
        }

        public bool Open { get { return open; } }
        public int Opens { get; private set; }
        public int Refusals { get; private set; }
        public string LastRefusal { get; private set; }
        public string LogText { get { return logText != null ? logText.text : ""; } }
        public string CoinsText { get { return coinsText != null ? coinsText.text : ""; } }

        static VersusSide Vs { get { return Plugin.Instance.Versus; } }
        static DeckClient Deck { get { return Plugin.Instance.Versus.Deck; } }
        static DirectorBoard Board { get { return Plugin.Instance.Versus.Deck.Board; } }

        /// <summary>Smoke: a key press the next Update handles like a real one.</summary>
        public void InjectKey(KeyCode k) { injected.Add(k); }

        bool Pressed(KeyCode k) { return Input.GetKeyDown(k) || injected.Contains(k); }

        public void Update()
        {
            bool versus = Plugin.Instance.Session.Versus && GameBridge.Phase == GamePhase.Live;
            if (versus && !UiRoot.Typing && Pressed(cfg.VersusDeckKey.Value))
            {
                if (open) open = false;
                else Toggle(true);
            }
            string why = versus ? Vs.AttackRefusal() : "no race";
            if (open && why != null && why != "the rival is offline")
            {
                open = false;
                MpLog.Info("attack window closed: " + why);
            }
            // a threat, its end or a hack in the own world closes it (R78's rule: the lock never undoes one the game took meanwhile)
            int threat = versus ? ThreatState() : -1;
            if (open && threat != lastThreat && lastThreat >= 0 && threat >= 0)
            {
                open = false;
                MpLog.Info("attack window closed: the threat state changed");
            }
            lastThreat = threat;
            if (open && !UiRoot.Typing)
            {
                for (int i = 0; i < DeckKeys.Length; i++) if (Pressed(DeckKeys[i])) Board.SelectKey(i);
                if (Pressed(KeyCode.Return) || Pressed(KeyCode.KeypadEnter)) Press();
                if (Pressed(KeyCode.Backspace)) Deck.CancelNewest();
            }
            injected.Clear();
            GameLock.Hold(this, open);
        }

        /// <summary>Opens (when the race allows it; else the reason as a toast) or closes the window.</summary>
        public bool Toggle(bool on)
        {
            if (!on)
            {
                open = false;
                return true;
            }
            string why = Plugin.Instance.Session.Versus && GameBridge.Phase == GamePhase.Live ? Vs.AttackRefusal() : "no race is running";
            if (why != null && why != "the rival is offline")
            {
                Refusals++;
                LastRefusal = why;
                toasts.Show("Rival.exe: " + why);
                return false;
            }
            open = true;
            Opens++;
            return true;
        }

        public SendStep Press()
        {
            return Deck.Press();
        }

        static int ThreatState()
        {
            try
            {
                return (int)EnemyManager.State * 2 + (StateManager.BeingHacked ? 1 : 0);
            }
            catch (System.Exception)
            {
                return -1;
            }
        }

        public void Tick()
        {
            if (!open)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (win == null) Build();
            if (!layer.gameObject.activeSelf)
            {
                layer.gameObject.SetActive(true);
                nextRefresh = 0f;
            }
            Frame();
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            Texts();
        }

        void Build()
        {
            UiRoot root = UiRoot.Get();
            layer = root.Layer("Rival", 32);
            float h = Mathf.Min(720f, root.Height - 40f);
            win = new UWindow(layer, "Rival.exe", UiIcon.Skull, 16f, 16f, WinW, h, () => open = false);
            RectTransform body = win.Body;
            float w = WinW - 24f;
            coinsText = Ui.Text(body, "Coins", "", 13, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
            coinsText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(coinsText.rectTransform, 0f, 0f, w, 20f);
            float y = 24f;
            for (int i = 0; i < DirectorDeck.All.Length; i++)
            {
                CardDef d = DirectorDeck.All[i];
                DirectorCard card = d.Card;
                var r = new Row { Card = card };
                r.Button = Ui.Button(body, "", () => Board.Select(card), null, Palette.GlassDeep, 12).At(0f, y, w, RowH - 2f);
                r.Button.Rt.name = "VsCard_" + card;
                Image icon = Ui.Icon(r.Button.Rt, OperatorConsole.CardIcon(card), UiTheme.C(d.Lethal ? Palette.Danger : d.Kind == CardKind.Scare ? Palette.Accent : Palette.Caution));
                Ui.Place(icon.rectTransform, 4f, 2f, 14f, 14f);
                r.Key = Ui.Text(r.Button.Rt, "Key", i < DeckKeys.Length ? DeckKeys[i].ToString() : "", 11, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleCenter, FontRole.Mono);
                Ui.Place(r.Key.rectTransform, 20f, 0f, 14f, RowH - 2f);
                r.Name = Ui.Text(r.Button.Rt, "Name", VersusAttackLines.Name(d.Card), 12, UiTheme.C(Palette.Text));
                r.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Name.rectTransform, 36f, 0f, 120f, RowH - 2f);
                r.Cost = Ui.Text(r.Button.Rt, "Cost", "", 11, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
                r.Cost.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Cost.rectTransform, 158f, 0f, 60f, RowH - 2f);
                r.Status = Ui.Text(r.Button.Rt, "Status", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight);
                r.Status.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Status.rectTransform, 220f, 0f, w - 224f, RowH - 2f);
                r.Cool = new UMeter(r.Button.Rt, 36f, RowH - 5f, w - 40f, 3f, false);
                rows.Add(r);
                y += RowH;
            }
            y += 4f;
            Text aimLabel = Ui.Text(body, "AimLabel", "AIM", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            aimLabel.fontStyle = FontStyle.Bold;
            Ui.Place(aimLabel.rectTransform, 0f, y, 34f, 22f);
            aimY = y;
            float bx = 36f, bw = (w - bx - 4 * 3f) / 5f;
            foreach (DirectorTrigger t in new[] { DirectorTrigger.Now, DirectorTrigger.AtPc, DirectorTrigger.AwayFromPc, DirectorTrigger.Outside, DirectorTrigger.Bathroom, DirectorTrigger.MainRoom, DirectorTrigger.Online, DirectorTrigger.DeadDrop })
            {
                DirectorTrigger trig = t;
                var a = new Aim { Trigger = t };
                a.Button = Ui.Button(body, DirectorDeck.TriggerButton(t), () => Board.SetAim(trig), null, Palette.GlassDeep, 12).At(bx, y, bw, 22f);
                a.Button.Rt.name = "VsAim_" + t;
                a.Button.Tip(t == DirectorTrigger.Now ? "Fire now" : "A trap: fires when the rival is " + DirectorDeck.TriggerText(t) + " (the trigger must hold 1 s; expires after 4 min, half the coins back)");
                aims.Add(a);
            }
            message = Ui.Input(body, "Message", Board.Message, DirectorDeck.MaxMessage, false, "a taunt for your rival (80 characters)");
            Ui.Place((RectTransform)message.transform, bx, y, w - bx, 22f);
            message.onValueChanged.AddListener(s => Board.Message = s);
            message.onEndEdit.AddListener(s => UiRoot.Unfocus());
            y += 26f;
            send = Ui.Button(body, "SEND", () => Press(), UiIcon.Check, Palette.ButtonDanger, 13).At(0f, y, w, 26f);
            send.Rt.name = "VsSend";
            y += 28f;
            answer = Ui.Text(body, "Answer", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft);
            answer.horizontalOverflow = HorizontalWrapMode.Wrap;
            Ui.Place(answer.rectTransform, 0f, y, w, 18f);
            y += 20f;
            trapsLabel = Ui.Text(body, "Traps", "ARMED TRAPS", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            trapsLabel.fontStyle = FontStyle.Bold;
            Ui.Place(trapsLabel.rectTransform, 0f, y, w, 16f);
            y += 16f;
            for (int k = 0; k < DirectorDeck.MaxTraps; k++)
            {
                int slot = k;
                trapText[k] = Ui.Text(body, "Trap" + k, "", 12, UiTheme.C(Palette.Caution), TextAnchor.MiddleLeft, FontRole.Mono);
                trapText[k].horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(trapText[k].rectTransform, 0f, y, w - 86f, 20f);
                trapCancel[k] = Ui.Button(body, "CANCEL", () => CancelTrap(slot), UiIcon.Close, Palette.GlassDeep, 11).At(w - 82f, y, 82f, 20f);
                trapCancel[k].Rt.name = "VsCancelTrap" + k;
                y += 22f;
            }
            y += 4f;
            Text logLabel = Ui.Text(body, "LogLabel", "ATTACKS (both ways)", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Os);
            logLabel.fontStyle = FontStyle.Bold;
            Ui.Place(logLabel.rectTransform, 0f, y, w, 16f);
            y += 18f;
            logText = Ui.Text(body, "Log", "", 11, UiTheme.C(Palette.Text), TextAnchor.UpperLeft, FontRole.Mono);
            logText.horizontalOverflow = HorizontalWrapMode.Wrap;
            logText.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Place(logText.rectTransform, 0f, y, w, Mathf.Max(60f, h - UWindow.TitleHeight - 18f - y));
        }

        void CancelTrap(int slot)
        {
            DirectorStateMsg st = Board.State;
            if (st == null || slot >= st.Traps.Count) return;
            Deck.Cancel(st.Traps[slot].Id);
        }

        void Frame()
        {
            DirectorBoard b = Board;
            double now = MpSession.Now;
            float t = Time.unscaledTime;
            bool connected = Plugin.Instance.Session.PeerConnected;
            bool waiting = Deck.Tracker.Waiting;
            VersusPrices prices = Vs.Settings.Prices ?? new VersusPrices();
            float free = Vs.CoinsFree;
            foreach (Row r in rows)
            {
                bool ready = b.Ready(r.Card) && free + 1e-4f >= prices.Of(r.Card);
                bool sel = b.Selected == r.Card;
                r.Button.SetFace(sel ? Palette.Accent : ready ? Palette.ButtonFace : Palette.GlassDeep);
                Ui.Tint(r.Status, UiTheme.C(sel ? Palette.TextOnAccent : ready ? Palette.Ok : r.Status.text == "ARMED" ? Palette.Caution : Palette.TextDim));
                Ui.Tint(r.Name, UiTheme.C(sel ? Palette.TextOnAccent : ready ? Palette.Text : Palette.TextDim));
                Ui.Tint(r.Key, UiTheme.C(sel ? Palette.TextOnAccent : Palette.TextFaint));
                Ui.Tint(r.Cost, UiTheme.C(sel ? Palette.TextOnAccent : free + 1e-4f >= prices.Of(r.Card) ? Palette.Caution : Palette.Danger));
                CardDef d = DirectorDeck.Get(r.Card);
                CardStatus cs = b.StatusOf(r.Card);
                float cool = d != null && d.Cooldown > 0 ? Mathf.Clamp01(cs.CooldownLeft / (float)d.Cooldown) : 0f;
                Ui.SetActive(r.Cool.Rt, cool > 0f);
                if (cool > 0f) r.Cool.Set(cool, UiTheme.C(Palette.Warn));
            }
            CardDef sd = DirectorDeck.Get(b.Selected);
            bool isMessage = b.Selected == DirectorCard.Message;
            Ui.SetActive((RectTransform)message.transform, isMessage);
            foreach (Aim a in aims)
            {
                Ui.SetActive(a.Button.Rt, !isMessage && sd != null && sd.Allows(a.Trigger));
                a.Button.SetFace(b.Aim == a.Trigger ? Palette.AccentDim : Palette.GlassDeep);
            }
            send.Interactable = b.CanSend && connected && !waiting;
            send.SetFace(b.Confirming(now) && UiMotion.Blink(t, 3f) ? Palette.Danger : sd != null && sd.Lethal ? Palette.ButtonDanger : Palette.ButtonFace);
        }

        void Texts()
        {
            DirectorBoard b = Board;
            double now = MpSession.Now;
            VersusSide vs = Vs;
            VersusPrices prices = vs.Settings.Prices ?? new VersusPrices();
            string rival = Plugin.Instance.Session.PeerName ?? "your rival";
            win.SetTitle("Rival.exe  ·  attack " + rival + "   [" + cfg.VersusDeckKey.Value + "]");
            float coins = 0f;
            try
            {
                coins = CurrencyManager.CurrentCurrency;
            }
            catch (System.Exception)
            {
            }
            int held = vs.CoinsHeld;
            Ui.Set(coinsText, "DOS coins " + AttackWallet.Show(coins) + (held > 0 ? "  (" + held.ToString(CultureInfo.InvariantCulture) + " held for a play)" : "")
                + "   ·   " + b.RespiteText(false));
            float bx = 36f, bw = (WinW - 24f - bx - 4 * 3f) / 5f;
            CardDef sd = DirectorDeck.Get(b.Selected);
            if (sd != null)
            {
                int k = 0;
                foreach (DirectorTrigger trig in sd.Triggers)
                    foreach (Aim a in aims)
                        if (a.Trigger == trig)
                        {
                            a.Button.At(bx + k * (bw + 3f), aimY, bw, 22f);
                            k++;
                        }
            }
            foreach (Row r in rows)
            {
                int p = prices.Of(r.Card);
                Ui.Set(r.Cost, p <= 0 ? "free" : p + " DOS");
                string st = b.State == null ? (Plugin.Instance.Session.PeerConnected ? "waiting for the rival's world" : "the rival is offline") : b.StatusText(r.Card);
                Ui.Set(r.Status, st);
                CardDef d = DirectorDeck.Get(r.Card);
                r.Button.Tip(VersusAttackLines.Name(d.Card) + ": " + VersusAttackLines.Help(d) + " · " + (p <= 0 ? "free" : p + " DOS coins") + " · " + (b.State != null ? b.LongStatus(r.Card) : st));
            }
            bool waiting = Deck.Tracker.Waiting;
            send.SetText(waiting ? "…" : b.SendText(now));
            bool fresh = b.LastAnswer != null && now - b.LastAnswerAt < 12;
            string why = vs.AttackRefusal();
            Ui.Set(answer, fresh ? b.LastAnswer : why ?? "");
            Ui.Tint(answer, UiTheme.C(fresh ? (b.LastAnswerOk ? Palette.Ok : Palette.Danger) : Palette.TextFaint));
            DirectorStateMsg state = b.State;
            int n = state != null ? state.Traps.Count : 0;
            Ui.Set(trapsLabel, n == 0 ? "ARMED TRAPS: none" : "ARMED TRAPS (" + n + " of " + DirectorDeck.MaxTraps + ")");
            for (int k = 0; k < DirectorDeck.MaxTraps; k++)
            {
                bool on = k < n;
                Ui.SetActive(trapText[k], on);
                Ui.SetActive(trapCancel[k].Rt, on);
                if (!on) continue;
                TrapInfo tr = state.Traps[k];
                Ui.Set(trapText[k], DirectorBoard.TrapText(tr));
                trapCancel[k].Interactable = !tr.Firing && Plugin.Instance.Session.PeerConnected && !waiting;
            }
            Ui.Set(logText, vs.AttackLog.Count == 0 ? "no attacks yet" : string.Join("\n", vs.AttackLog.ToArray()));
        }

        // ---------------------------------------------------------------- smoke: click path points

        public Vector2 RowScreenPoint(DirectorCard c)
        {
            foreach (Row r in rows) if (r.Card == c) return Center(r.Button.Rt);
            return Vector2.zero;
        }

        public Vector2 AimScreenPoint(DirectorTrigger t)
        {
            foreach (Aim a in aims) if (a.Trigger == t) return Center(a.Button.Rt);
            return Vector2.zero;
        }

        public Vector2 SendScreenPoint() { return send != null ? Center(send.Rt) : Vector2.zero; }

        public Vector2 CancelScreenPoint(int slot) { return slot >= 0 && slot < trapCancel.Length && trapCancel[slot] != null ? Center(trapCancel[slot].Rt) : Vector2.zero; }

        static Vector2 Center(RectTransform rt)
        {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return new Vector2((corners[0].x + corners[2].x) * 0.5f, (corners[0].y + corners[2].y) * 0.5f);
        }
    }
}
