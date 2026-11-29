using System;
using System.Collections.Generic;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Game.Modes.Director
{
    /// <summary>
    /// The attacker's half of a director engine (moved out of <see cref="DirectorGuest"/> in mode D step 3, no change in mode B):
    /// the engine's state, answers, events and summary feed a Core <see cref="DirectorBoard"/>; plays and cancels go to the other
    /// side as requests (<see cref="DirectorTracker"/>, 10 s without an answer = "no answer"). Nothing here decides. Mode B's
    /// director console and mode D's attack window each use one.
    /// </summary>
    internal sealed class DeckClient
    {
        readonly DirectorBoard board = new DirectorBoard();
        readonly DirectorTracker tracker = new DirectorTracker();
        readonly PeerLink link;
        readonly string tag;

        /// <summary>The price text of an answer ("3 points" in mode B; mode D: "60 coins").</summary>
        public Func<int, string> PriceText = DirectorText.Points;
        /// <summary>Mode D: holds the price when a play is about to go out; a text = refused here, nothing sent.</summary>
        public Func<DirectorPlayMsg, string> Reserve;
        /// <summary>A play's answer arrived (mode D settles the coins).</summary>
        public Action<DirectorPlayMsg, DirectorResultMsg> Answered;
        /// <summary>A play got no answer in time (mode D releases its reservation).</summary>
        public Action<DirectorPlayMsg> TimedOut;
        /// <summary>An event of the engine (after the log line): mode B notes it on the console, mode D takes refunds.</summary>
        public Action<DirectorEvent, string> OnEvent;
        /// <summary>An event's log line (null: <see cref="DirectorLines.Full"/>).</summary>
        public Func<DirectorEvent, string> LineOf;

        public DeckClient(PeerLink link, string tag)
        {
            this.link = link;
            this.tag = tag;
        }

        public DirectorBoard Board { get { return board; } }
        public DirectorTracker Tracker { get { return tracker; } }
        public int EventsReceived { get; private set; }
        public int ResultsOk { get; private set; }
        public int ResultsRefused { get; private set; }
        public int AutoRequested { get; private set; }
        public int LocalRefusals { get; private set; }
        public DirectorResultMsg LastResult { get; private set; }
        public DirectorEvent LastEvent { get; private set; }
        public DirectorSummary LastSummary { get; private set; }
        public readonly List<string> Lines = new List<string>();
        /// <summary>The events received, newest last (smoke checks).</summary>
        public readonly List<DirectorEvent> Events = new List<DirectorEvent>();

        public void Reset()
        {
            board.Reset();
            tracker.Clear();
        }

        public void Handle(IMessage msg)
        {
            switch (msg.Type)
            {
                case MsgType.DirectorState:
                    board.OnState((DirectorStateMsg)msg, MpSession.Now);
                    break;
                case MsgType.DirectorResult:
                    OnResult((DirectorResultMsg)msg);
                    break;
                case MsgType.DirectorEvent:
                    OnEvent_(((DirectorEventMsg)msg).Event);
                    break;
                case MsgType.DirectorSummary:
                    DirectorSummary sum = ((DirectorSummaryMsg)msg).Summary;
                    LastSummary = sum;
                    board.OnSummary(sum);
                    MpLog.Info(tag + ": the run's summary: " + DirectorRun.ResultText(sum.Result) + " - " + sum.Cause);
                    break;
            }
        }

        void OnResult(DirectorResultMsg r)
        {
            DirectorPlayMsg req = tracker.Match(r);
            if (req == null) return;
            LastResult = r;
            DirectorCard card = r.Card != DirectorCard.None ? r.Card : req.Card;
            string what = DirectorDeck.Name(card);
            string text;
            bool ok = r.Outcome != PlayOutcome.Refused;
            switch (r.Outcome)
            {
                case PlayOutcome.Sent: text = what + ": SENT (" + PriceText(r.Paid) + ")"; break;
                case PlayOutcome.Armed: text = what + ": ARMED (" + DirectorDeck.TriggerText(req.Trigger) + ", " + PriceText(r.Paid) + ")"; break;
                case PlayOutcome.Cancelled: text = what + " trap cancelled, " + PriceText(r.Refunded) + " back"; break;
                default: text = what + ": " + DirectorText.Status(r.Reason, r.Detail); break;
            }
            if (ok) ResultsOk++;
            else ResultsRefused++;
            board.Answer(text, ok, MpSession.Now);
            MpLog.Info(tag + " request #" + r.Id + ": " + text);
            if (Answered != null) Answered(req, r);
        }

        void OnEvent_(DirectorEvent e)
        {
            EventsReceived++;
            LastEvent = e;
            Events.Add(e);
            while (Events.Count > 200) Events.RemoveAt(0);
            string line = LineOf != null ? LineOf(e) : DirectorLines.Full(e);
            Lines.Add(line);
            while (Lines.Count > 60) Lines.RemoveAt(0);
            MpLog.Info(line);
            if (OnEvent != null) OnEvent(e, line);
        }

        /// <summary>Every frame while the mode runs: plays without an answer in time are "no answer".</summary>
        public void Update()
        {
            foreach (DirectorPlayMsg r in tracker.Expire(MpSession.Now))
            {
                ResultsRefused++;
                board.Answer(DirectorDeck.Name(r.Card) + ": " + DirectorText.Status(DirectorReason.NoAnswer, null), false, MpSession.Now);
                if (TimedOut != null) TimedOut(r);
            }
        }

        /// <summary>The SEND button or Enter: a lethal card asks for a second press within 3 s, then the play goes out.</summary>
        public SendStep Press()
        {
            if (tracker.Waiting) return SendStep.None;
            SendStep step = board.Press(MpSession.Now);
            if (step == SendStep.Confirm)
                board.Answer("Click again within 3 s to send " + DirectorDeck.Name(board.Selected) + " (" + DirectorDeck.TriggerText(board.Aim) + ")", true, MpSession.Now);
            else if (step == SendStep.Send && !Play()) return SendStep.None;
            return step;
        }

        bool Play()
        {
            if (!link.Connected())
            {
                board.Answer(DirectorText.Status(DirectorReason.NoAnswer, null), false, MpSession.Now);
                return false;
            }
            return Send(board.Selected, board.Aim, board.Message, true);
        }

        bool Send(DirectorCard card, DirectorTrigger trigger, string text, bool log)
        {
            DirectorPlayMsg m = tracker.Play(card, trigger, text, MpSession.Now);
            string why = Reserve != null ? Reserve(m) : null;
            if (why != null)
            {
                tracker.Match(new DirectorResultMsg { Id = m.Id });
                LocalRefusals++;
                board.Answer(DirectorDeck.Name(card) + ": " + why, false, MpSession.Now);
                MpLog.Info(tag + ": " + DirectorDeck.Name(card) + " not sent: " + why);
                return false;
            }
            if (!link.Send(m))
            {
                tracker.Match(new DirectorResultMsg { Id = m.Id });
                if (TimedOut != null) TimedOut(m);
                return false;
            }
            if (log) MpLog.Info(tag + " request #" + m.Id + ": " + DirectorText.What(m.Card, m.Trigger));
            return true;
        }

        /// <summary>Smoke: a play straight to the other side, past the board's own check (the engine's refusals are what is tested).</summary>
        public bool SendRaw(DirectorCard card, DirectorTrigger trigger, string text)
        {
            if (!link.Connected()) return false;
            return Send(card, trigger, text, false);
        }

        /// <summary>Mode B's AUTO button or its key: asks the host to switch the robot director on or off (the state answers).</summary>
        public bool ToggleAuto()
        {
            return SetAuto(!board.AutoOn);
        }

        public bool SetAuto(bool on)
        {
            if (!link.Connected() || board.State == null || board.State.Ended) return false;
            if (!link.Send(new DirectorAutoMsg { On = on })) return false;
            AutoRequested++;
            MpLog.Info(tag + " request: auto mode " + (on ? "on" : "off"));
            return true;
        }

        public bool Cancel(byte trap)
        {
            if (tracker.Waiting || !link.Connected()) return false;
            DirectorCancelMsg m = tracker.Cancel(trap, MpSession.Now);
            if (!link.Send(m))
            {
                tracker.Match(new DirectorResultMsg { Id = m.Id });
                return false;
            }
            MpLog.Info(tag + " request #" + m.Id + ": cancel trap " + trap);
            return true;
        }

        /// <summary>The newest armed trap (Backspace cancels it).</summary>
        public bool CancelNewest()
        {
            DirectorStateMsg st = board.State;
            if (st == null || st.Traps.Count == 0) return false;
            TrapInfo newest = st.Traps[0];
            foreach (TrapInfo t in st.Traps) if (!t.Firing && t.Id > newest.Id) newest = t;
            return !newest.Firing && Cancel(newest.Id);
        }
    }
}
