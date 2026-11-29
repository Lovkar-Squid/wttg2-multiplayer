using System.Collections.Generic;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Modes.Operator;

namespace WTTG2MP.Game.Modes.Director
{
    /// <summary>
    /// The director's side of mode B (plan M7): the operator console in the director role (<see cref="OperatorGuest.DirectorView"/>)
    /// plus the deck. A thin wrapper since mode D step 3: the board and the requests are a <see cref="DeckClient"/> (moved out with no
    /// change in behaviour); this adds the console's notes and the knock replayed at the director's door. Nothing here decides.
    /// </summary>
    internal sealed class DirectorGuest
    {
        readonly DeckClient deck;
        MpSession session;
        OperatorGuest console;

        public DirectorGuest()
        {
            var link = new PeerLink
            {
                Connected = () => session != null && session.IsGuestActive && session.Guest != null && session.Guest.IsConnected,
                Ready = () => session != null && session.IsGuestActive && session.Guest != null && session.Guest.IsConnected,
                Send = m => session != null && session.Guest != null && session.Guest.Send(m),
            };
            deck = new DeckClient(link, "director");
            deck.OnEvent = (e, line) =>
            {
                if (console == null) return;
                bool alert = e.Phase == DirectorPhase.Died || e.Phase == DirectorPhase.Refused || e.Phase == DirectorPhase.Expired
                    || (e.Phase == DirectorPhase.Fired && DirectorDeck.Get(e.Card) != null && DirectorDeck.Get(e.Card).Lethal);
                console.Note(DirectorLines.Line(e), alert);
                // the knock happened at the host's main door; the director's world plays it at the same door
                if (e.Phase == DirectorPhase.Fired && e.Card == DirectorCard.Knock && console.Engaged)
                {
                    OperatorGuest.TryKnockLocally();
                    KnocksReplayed++;
                }
            };
        }

        public DeckClient Deck { get { return deck; } }
        public DirectorBoard Board { get { return deck.Board; } }
        public DirectorTracker Tracker { get { return deck.Tracker; } }
        public int EventsReceived { get { return deck.EventsReceived; } }
        public int ResultsOk { get { return deck.ResultsOk; } }
        public int ResultsRefused { get { return deck.ResultsRefused; } }
        public int KnocksReplayed { get; private set; }
        public int AutoRequested { get { return deck.AutoRequested; } }
        public DirectorResultMsg LastResult { get { return deck.LastResult; } }
        public DirectorEvent LastEvent { get { return deck.LastEvent; } }
        public List<string> Lines { get { return deck.Lines; } }
        /// <summary>The events received, newest last (smoke checks).</summary>
        public List<DirectorEvent> Events { get { return deck.Events; } }

        public void Reset()
        {
            deck.Reset();
        }

        public void Handle(MpSession s, OperatorGuest op, IMessage msg)
        {
            if (s.Role != Role.Guest) return;
            session = s;
            console = op;
            deck.Handle(msg);
        }

        public void Update(MpSession s, OperatorGuest op)
        {
            session = s;
            console = op;
            if (s.Role != Role.Guest || s.Mode != ModeId.Director)
            {
                deck.Tracker.Clear();
                return;
            }
            deck.Update();
        }

        /// <summary>The SEND button or Enter: a lethal card asks for a second press within 3 s, then the play goes to the host.</summary>
        public SendStep Press(MpSession s)
        {
            session = s;
            return deck.Press();
        }

        /// <summary>Smoke: a play straight to the host, past the board's own check (the host's refusals are what is tested).</summary>
        public bool SendRaw(MpSession s, DirectorCard card, DirectorTrigger trigger, string text)
        {
            session = s;
            return deck.SendRaw(card, trigger, text);
        }

        /// <summary>The AUTO button or its key: asks the host to switch the robot director on or off (the state answers).</summary>
        public bool ToggleAuto(MpSession s)
        {
            session = s;
            return deck.ToggleAuto();
        }

        public bool SetAuto(MpSession s, bool on)
        {
            session = s;
            return deck.SetAuto(on);
        }

        public bool Cancel(MpSession s, byte trap)
        {
            session = s;
            return deck.Cancel(trap);
        }

        /// <summary>The newest armed trap (Backspace cancels it).</summary>
        public bool CancelNewest(MpSession s)
        {
            session = s;
            return deck.CancelNewest();
        }
    }
}
