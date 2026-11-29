using System;
using System.Collections.Generic;
using System.Globalization;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Director
{
    /// <summary>What the SEND button does on a click.</summary>
    public enum SendStep : byte
    {
        /// <summary>Nothing (not allowed now, or a request waits).</summary>
        None = 0,
        /// <summary>A lethal card: the first click asks for a second within 3 s.</summary>
        Confirm = 1,
        Send = 2,
    }

    /// <summary>
    /// The director's console as data (plan M7 "The director's screen"): the host's last state, the selected card and aim, the
    /// lethal confirm step, the budget and respite texts, the last answer and the summary. Only the host decides; the board
    /// only says what the host said, counting the budget on for at most a second between states.
    /// </summary>
    public sealed class DirectorBoard
    {
        public const double ConfirmSeconds = 3.0;
        const double MaxCarry = 1.0;

        double stateAt;
        double confirmUntil = -1;
        DirectorCard confirmCard;

        public DirectorStateMsg State { get; private set; }
        public int States { get; private set; }
        public DirectorCard Selected { get; private set; } = DirectorCard.Knock;
        public DirectorTrigger Aim { get; private set; } = DirectorTrigger.Now;
        public string Message = "Nice place you have.";
        public string LastAnswer { get; private set; }
        public bool LastAnswerOk { get; private set; }
        public double LastAnswerAt { get; private set; } = -100;
        public DirectorSummary Summary { get; private set; }
        public int SummaryVersion { get; private set; }

        public DirectorSettings Settings { get { return State != null ? State.Settings : null; } }

        /// <summary>The robot director plays the deck (the host's word; the switch only asks).</summary>
        public bool AutoOn { get { return State != null && State.AutoOn; } }

        /// <summary>The auto button's text.</summary>
        public string AutoText { get { return AutoOn ? "AUTO: ON" : "AUTO: OFF"; } }

        public void OnState(DirectorStateMsg m, double now)
        {
            State = m;
            stateAt = now;
            States++;
        }

        public void OnSummary(DirectorSummary s)
        {
            Summary = s;
            SummaryVersion++;
        }

        public void Answer(string text, bool ok, double now)
        {
            LastAnswer = text;
            LastAnswerOk = ok;
            LastAnswerAt = now;
        }

        /// <summary>A new world or a new session: forget the run (the last summary stays for the lobby).</summary>
        public void Reset()
        {
            State = null;
            confirmUntil = -1;
            LastAnswer = null;
        }

        // ---------------------------------------------------------------- selection

        /// <summary>The cards that keys Q W E R T Y U I O P select (1-10, in deck order).</summary>
        public static readonly DirectorCard[] KeyOrder = Cards(10);

        static DirectorCard[] Cards(int n)
        {
            var l = new List<DirectorCard>();
            foreach (CardDef d in DirectorDeck.All) if (l.Count < n) l.Add(d.Card);
            return l.ToArray();
        }

        public void Select(DirectorCard c)
        {
            CardDef d = DirectorDeck.Get(c);
            if (d == null) return;
            if (c != Selected) confirmUntil = -1;
            Selected = c;
            if (!d.Allows(Aim)) Aim = d.Triggers[0];
        }

        public bool SelectKey(int index)
        {
            if (index < 0 || index >= KeyOrder.Length) return false;
            Select(KeyOrder[index]);
            return true;
        }

        public void SetAim(DirectorTrigger t)
        {
            CardDef d = DirectorDeck.Get(Selected);
            if (d == null || !d.Allows(t)) return;
            if (t != Aim) confirmUntil = -1;
            Aim = t;
        }

        // ---------------------------------------------------------------- the deck's texts

        public CardStatus StatusOf(DirectorCard c)
        {
            CardStatus st;
            if (State != null && State.TryGetCard(c, out st)) return st;
            return new CardStatus { Card = c, Reason = DirectorReason.NotLive, UsesLeft = 255 };
        }

        /// <summary>The row's status line, one short line ("READY", "needs 5 (3.4)", "cooling 1:10", "ARMED", "grace 1:53 · trap").</summary>
        public string StatusText(DirectorCard c)
        {
            if (Armed(c)) return "ARMED";
            CardStatus st = StatusOf(c);
            if (st.Reason == DirectorReason.Ok) return "READY";
            string s = DirectorText.Short(st.Reason, st.Detail);
            if (st.CanArm) s += " · trap";
            return s;
        }

        /// <summary>The row's whole reason (its tooltip and the answers).</summary>
        public string LongStatus(DirectorCard c)
        {
            CardStatus st = StatusOf(c);
            return st.Reason == DirectorReason.Ok ? "READY" : DirectorText.Status(st.Reason, st.Detail) + (st.CanArm ? " (a trap can be armed)" : "");
        }

        public bool Ready(DirectorCard c) { return StatusOf(c).Reason == DirectorReason.Ok && !Armed(c); }

        public bool Armed(DirectorCard c)
        {
            if (State == null) return false;
            foreach (TrapInfo t in State.Traps) if (t.Card == c) return true;
            return false;
        }

        /// <summary>The selected card and aim can be sent now (the host still decides).</summary>
        public bool CanSend
        {
            get
            {
                CardStatus st = StatusOf(Selected);
                if (AutoOn) return false; // the robot has the deck until auto mode is switched off
                if (Armed(Selected)) return false;
                if (Aim == DirectorTrigger.Now) return st.Reason == DirectorReason.Ok && (Selected != DirectorCard.Message || MessageOk);
                return st.CanArm;
            }
        }

        public bool MessageOk { get { return !string.IsNullOrEmpty(Message) && Message.Trim().Length > 0 && Message.Length <= DirectorDeck.MaxMessage; } }

        /// <summary>A click on SEND (or Enter): a lethal card needs a second click within 3 s.</summary>
        public SendStep Press(double now)
        {
            if (!CanSend) return SendStep.None;
            CardDef d = DirectorDeck.Get(Selected);
            if (d.Lethal && !(confirmUntil >= now && confirmCard == Selected))
            {
                confirmUntil = now + ConfirmSeconds;
                confirmCard = Selected;
                return SendStep.Confirm;
            }
            confirmUntil = -1;
            return SendStep.Send;
        }

        public bool Confirming(double now) { return confirmUntil >= now && confirmCard == Selected; }

        public string SendText(double now)
        {
            CardDef d = DirectorDeck.Get(Selected);
            string name = d != null ? d.Name.ToUpperInvariant() : "";
            if (Confirming(now)) return "CONFIRM - SEND " + name;
            return Aim == DirectorTrigger.Now ? "SEND " + name : "ARM TRAP: " + name;
        }

        // ---------------------------------------------------------------- budget and respite

        /// <summary>The points now, counted on from the last state for at most a second while regeneration runs.</summary>
        public double PointsNow(double now)
        {
            if (State == null) return 0;
            double p = State.Points;
            DirectorSettings s = State.Settings;
            if (!State.RegenHeld && !State.Ended && s != null) p += Math.Min(Math.Max(0, now - stateAt), MaxCarry) / s.Regen;
            int cap = s != null ? s.MaxPoints : 10;
            return Math.Min(cap, p);
        }

        public int Whole(double now) { return (int)Math.Floor(PointsNow(now) + 1e-9); }

        /// <summary>"+1 in 0:12", "FULL" or "HELD".</summary>
        public string NextText(double now)
        {
            if (State == null || State.Settings == null) return "";
            double p = PointsNow(now);
            if (p >= State.Settings.MaxPoints) return "FULL";
            if (State.RegenHeld) return "HELD";
            return "+1 in " + DirectorText.Clock((1 - (p - Math.Floor(p))) * State.Settings.Regen);
        }

        /// <summary>The top bar's badge: "HELD" while the host is paused, "GRACE 1:10", "RESPITE 0:42" or "READY".</summary>
        public string RespiteText(bool hostPaused)
        {
            if (State == null) return "";
            if (hostPaused) return "HELD";
            if (State.Ended) return "OVER";
            if (State.GraceLeft > 0) return "GRACE " + DirectorText.Clock(State.GraceLeft);
            float r = Math.Max(State.LethalRespiteLeft, State.AnyRespiteLeft);
            if (r > 0) return "RESPITE " + DirectorText.Clock(r);
            return "READY";
        }

        /// <summary>A trap's line: "Lucas · outside the apartment · 3:12".</summary>
        /// <summary>
        /// The note next to the hacker's marker on the director's map (plan "The director's screen", review L-8): the armed traps
        /// and when they spring; empty without traps.
        /// </summary>
        public static string MapTrapNote(IList<TrapInfo> traps)
        {
            if (traps == null || traps.Count == 0) return "";
            var sb = new System.Text.StringBuilder(traps.Count == 1 ? "TRAP: " : traps.Count + " TRAPS: ");
            for (int i = 0; i < traps.Count; i++)
            {
                if (i > 0) sb.Append("; ");
                sb.Append(DirectorDeck.Name(traps[i].Card)).Append(' ').Append(traps[i].Firing ? "FIRING" : DirectorDeck.TriggerText(traps[i].Trigger));
            }
            return sb.ToString();
        }

        public static string TrapText(TrapInfo t)
        {
            return DirectorDeck.Name(t.Card) + " · " + DirectorDeck.TriggerText(t.Trigger) + " · " + (t.Firing ? "FIRING" : t.Left < 0 ? "until his roll" : DirectorText.Clock(t.Left));
        }

        public string PointsText(double now)
        {
            if (State == null || State.Settings == null) return "-";
            return Whole(now).ToString(CultureInfo.InvariantCulture) + " / " + State.Settings.MaxPoints;
        }
    }

    /// <summary>The director's open requests (plays and cancels): matched by id, given up after 10 s.</summary>
    public sealed class DirectorTracker
    {
        public double Timeout = 10.0;
        ushort nextId = 1;
        readonly Dictionary<ushort, KeyValuePair<DirectorPlayMsg, double>> open = new Dictionary<ushort, KeyValuePair<DirectorPlayMsg, double>>();

        public int OpenCount { get { return open.Count; } }
        public bool Waiting { get { return open.Count > 0; } }

        public DirectorPlayMsg Play(DirectorCard c, DirectorTrigger t, string text, double now)
        {
            var m = new DirectorPlayMsg { Id = NextId(), Card = c, Trigger = t, Text = c == DirectorCard.Message ? (text ?? "") : "" };
            open[m.Id] = new KeyValuePair<DirectorPlayMsg, double>(m, now);
            return m;
        }

        public DirectorCancelMsg Cancel(byte trap, double now)
        {
            var m = new DirectorCancelMsg { Id = NextId(), TrapId = trap };
            open[m.Id] = new KeyValuePair<DirectorPlayMsg, double>(new DirectorPlayMsg { Id = m.Id }, now);
            return m;
        }

        ushort NextId()
        {
            ushort id = nextId++;
            if (nextId == 0) nextId = 1;
            return id;
        }

        /// <summary>The request a result answers (null when unknown or given up).</summary>
        public DirectorPlayMsg Match(DirectorResultMsg r)
        {
            KeyValuePair<DirectorPlayMsg, double> e;
            if (!open.TryGetValue(r.Id, out e)) return null;
            open.Remove(r.Id);
            return e.Key;
        }

        public List<DirectorPlayMsg> Expire(double now)
        {
            var gone = new List<DirectorPlayMsg>();
            var ids = new List<ushort>();
            foreach (KeyValuePair<ushort, KeyValuePair<DirectorPlayMsg, double>> e in open)
                if (now - e.Value.Value > Timeout) ids.Add(e.Key);
            foreach (ushort id in ids)
            {
                gone.Add(open[id].Key);
                open.Remove(id);
            }
            return gone;
        }

        public void Clear() { open.Clear(); }
    }
}
