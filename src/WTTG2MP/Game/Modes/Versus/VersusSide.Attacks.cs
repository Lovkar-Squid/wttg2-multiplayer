using System;
using System.Collections.Generic;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.Modes.Director;
using WTTG2MP.Game.Mirror;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// Mode D's attacks (plan M8 + M9 step 3): each world runs mode B's <see cref="DirectorEngine"/> with the rival as its director
    /// (the victim judges every gate in its own world: mode B's ten fairness rules, the respites that count the game's own threats,
    /// the police trace only when the game could trace, nothing against a knocked-out or held world), with the coin prices as the
    /// external price and the subtle cue planner (<see cref="VersusCue"/>, signs by <see cref="VersusSigns"/>). The attacker's side
    /// is a <see cref="DeckClient"/> (the attack window) and an <see cref="AttackWallet"/>: SEND reserves the price, the rival's
    /// answer settles it (<c>CurrencyManager.RemoveCurrency</c>), the rival engine's refund events give coins back
    /// (<c>AddCurrency</c>). The result stops both engines in the same frame; each side then sends its engine's summary, and both end
    /// cards fill their attack columns from the two summaries.
    /// </summary>
    internal sealed partial class VersusSide
    {
        const int AttackLogSize = 8;

        DirectorEngine engine;
        DeckClient deck;
        AttackWallet wallet = new AttackWallet(new VersusPrices());
        readonly List<string> attackLog = new List<string>();
        DirectorSummary ownWorld, rivalWorld;
        bool peerWas;

        public DirectorEngine Engine { get { return engine; } }
        public DeckClient Deck { get { return deck; } }
        public AttackWallet Wallet { get { return wallet; } }
        /// <summary>The window's log: the last attack lines of both directions, newest last.</summary>
        public List<string> AttackLog { get { return attackLog; } }
        /// <summary>The rival engine's summary (the attacks this side sent), once it arrived.</summary>
        public DirectorSummary RivalWorld { get { return rivalWorld; } }
        public DirectorSummary OwnWorld { get { return ownWorld; } }
        public float CoinsTaken { get; private set; }
        public float CoinsBack { get; private set; }
        public int AttacksFiredHere { get; private set; }
        public int AttacksFiredThere { get; private set; }

        string RivalName { get { return s.PeerName ?? "Rival"; } }

        void InitAttacks()
        {
            var engineLink = new PeerLink
            {
                Connected = () => s.PeerConnected,
                Ready = () => s.PeerConnected,
                Gone = () => rivalGone,
                Name = () => RivalName,
                Send = m => s.SendToPeer(m),
            };
            engine = new DirectorEngine(toasts, () => settings.ToDirector(), engineLink, new EngineOptions
            {
                Tag = "versus: attacks on this world",
                ModeB = false,
                PingLabel = "RIVAL",
                NewRun = st => new DirectorRun(st, (settings.Prices ?? new VersusPrices()).Of) { Cues = VersusCue.Planner(cueSeed, Side, settings), PoliceTipOff = true },
                PoliceTipOff = true,
                Cue = e => VersusSigns.Play(e.Detail),
                LineOf = e => VersusAttackLines.Full(e, RivalName, "you"),
                OnEvent = OnOwnWorldEvent,
            });
            var deckLink = new PeerLink
            {
                Connected = () => s.PeerConnected,
                Ready = () => s.PeerConnected,
                Name = () => RivalName,
                Send = m => s.SendToPeer(m),
            };
            deck = new DeckClient(deckLink, "versus attack")
            {
                PriceText = VersusAttackLines.Coins,
                Reserve = ReserveFor,
                Answered = Settle,
                TimedOut = m => GiveBack(wallet.Expire(m.Id), "no answer to " + VersusAttackLines.Name(m.Card)),
                OnEvent = OnRivalWorldEvent,
                LineOf = e => VersusAttackLines.Full(e, "you", RivalName),
            };
            CoinGuard.Caught = OnCoinsCaught;
            PoliceTipOff.Chance = p => (settings ?? new VersusSettings()).TippedOffChance(p);
        }

        /// <summary>Whether this side may attack now (the window and SEND); the reason when not.</summary>
        public string AttackRefusal()
        {
            if (!s.Versus || !inRace) return "no race is running";
            if (decided) return "the race is over";
            if (ownEnd != null) return "you are out of the race";
            if (GameBridge.Phase != GamePhase.Live || !goSeen) return "the race has not started";
            if (world.Active || (hold != null && hold.Paused)) return "the game is held";
            if (life == VersusLife.KnockedOut) return "you are knocked out";
            if (!s.PeerConnected) return "the rival is offline";
            return null;
        }

        /// <summary>The coins a new play may use (the window's rows): the held prices have left the counter already (review M8 L-2).</summary>
        public float CoinsFree { get { return wallet.Free(TrustedCoins()); } }

        /// <summary>Coins taken at SEND for plays that wait for the rival's answer (the window's coin line).</summary>
        public int CoinsHeld { get { return wallet.Reserved; } }

        /// <summary>The coins a play may count on: the game's counter, never more than the coin guard's ledger (review M8 H-1).</summary>
        static float TrustedCoins()
        {
            return CoinGuard.Ledger.Trusted(Coins());
        }

        /// <summary>The rival's coin guard numbers (from its states).</summary>
        float rivalTakenBack;
        int rivalCatches;
        public int RivalCoinCatches { get { return rivalCatches; } }

        void ResetAttacks()
        {
            engine.Reset();
            deck.Reset();
            wallet = new AttackWallet((settings.Prices ?? new VersusPrices()).Clone());
            attackLog.Clear();
            ownWorld = rivalWorld = null;
            CoinsTaken = CoinsBack = 0f;
            AttacksFiredHere = AttacksFiredThere = 0;
            CoinGuard.Ledger.Reset();
            rivalTakenBack = 0f;
            rivalCatches = 0;
        }

        /// <summary>The coin guard took coins back in this world: the log, a toast, the window's log, the timeline; the rival hears of it in the next state.</summary>
        void OnCoinsCaught(float taken)
        {
            string amt = taken.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            MpLog.Warn("versus: coins appeared outside the game: " + amt + " taken back (the game's own paths account for "
                + CoinGuard.Ledger.Expected.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "); the rival is told");
            toasts.ShowCue("Coins appeared outside the game: " + amt + " taken back (" + RivalName + " sees it)");
            Line(Side, clock.Now, amt + " coins taken back (not earned in the game)");
            Log("you: " + amt + " coins taken back (they appeared outside the game)");
            lastStateAt = -10f;
        }

        /// <summary>The rival's state says its coin guard took coins back (a new catch): both screens show it.</summary>
        void RivalCoinsCaught(VersusStateMsg m)
        {
            if (m.CoinCatches <= rivalCatches)
            {
                if (m.CoinCatches < rivalCatches && inRace && !goSeen) rivalCatches = m.CoinCatches; // a new race on the rival's side
                return;
            }
            float before = rivalTakenBack;
            rivalCatches = m.CoinCatches;
            rivalTakenBack = m.CoinsTakenBack;
            string amt = Math.Max(0f, rivalTakenBack - before).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            MpLog.Warn("versus: " + RivalName + "'s coin guard took back " + amt + " coins that appeared outside the game (" + rivalCatches + " so far)");
            toasts.ShowCue(RivalName + ": " + amt + " coins appeared outside the game and were taken back");
            Log(RivalName + ": " + amt + " coins taken back (they appeared outside the game)");
            if (s.Role == Role.Host) Line(Core.Versus.VersusSide.Guest, m.RaceTime, amt + " coins taken back (not earned in the game)");
            if (result != null)
            {
                result.SetTakenBack(Side == Core.Versus.VersusSide.Host ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host, rivalTakenBack, rivalCatches);
                hud.ShowResult(result, Side);
            }
        }

        /// <summary>Director messages of mode D: plays for this world's engine, answers and events of the rival's for the deck.</summary>
        bool HandleAttack(IMessage msg)
        {
            switch (msg.Type)
            {
                case MsgType.DirectorPlay:
                case MsgType.DirectorCancel:
                case MsgType.DirectorAuto:
                    engine.Handle(msg); // refused by the engine when no run is on (not live, not in a race)
                    return true;
                case MsgType.DirectorSummary:
                    rivalWorld = ((DirectorSummaryMsg)msg).Summary;
                    deck.Handle(msg);
                    if (result != null)
                    {
                        result.SetWorld(Core.Versus.VersusSide.Host == Side ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host, rivalWorld);
                        hud.ShowResult(result, Side);
                    }
                    return true;
                case MsgType.DirectorState:
                case MsgType.DirectorResult:
                case MsgType.DirectorEvent:
                    deck.Handle(msg);
                    return true;
            }
            return false;
        }

        void AttacksStep(HostWorldSync sync, double real)
        {
            if (s.PeerConnected && !peerWas) engine.OnPeerReady(); // a resume: the whole state again
            peerWas = s.PeerConnected;
            bool on = inRace && goSeen && !decided && ownEnd == null && (GameBridge.Phase == GamePhase.Live || life == VersusLife.KnockedOut);
            bool knocked = life == VersusLife.KnockedOut;
            engine.Update(new EngineFrame
            {
                On = on,
                Paused = on && !knocked && (world.Active || !hold.RaceRunning(real) || DirectorEngine.GamePaused),
                KnockedOut = knocked,
                World = on && !knocked ? sync.Current : null,
            });
            deck.Update();
            // the police tip-off holds while the own engine says so (this trace only; never while knocked out or held)
            DirectorRun run = engine.Run;
            PoliceTipOff.Active = on && !knocked && run != null && run.PoliceTipOff && run.TraceReleased && !run.Ended;
            PoliceTipOff.Restore();
        }

        /// <summary>This side's own end (death, ending, TIMES UP, left): no more attacks here; the summary goes to the rival.</summary>
        void StopOwnEngine(string reason)
        {
            DirectorSummary sum = engine.Stop(reason);
            if (sum != null) ownWorld = sum;
        }

        /// <summary>The race is decided: both engines stop in this frame (armed traps dropped); the card gets this world's numbers.</summary>
        void StopAttacks(VersusSummary sum)
        {
            // no reason = not a death of this world: a threat still running when the race is decided (the winner's, a no-result) is no kill
            StopOwnEngine(ownEnd != null && ownEnd.Kind == VersusEndKind.Death ? ownEnd.Reason : null);
            GiveBack(wallet.DropAll(), "the race is over");
            deck.Tracker.Clear();
            if (sum == null) return;
            if (ownWorld != null) sum.SetWorld(Side, ownWorld);
            if (rivalWorld != null) sum.SetWorld(Side == Core.Versus.VersusSide.Host ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host, rivalWorld);
            else
            {
                // the rival's world never sent its numbers (it left): what this side knows of its own attacks, from its own wallet
                VersusColumn mine = sum.Of(Side);
                mine.AttacksSent = AttacksFiredThere;
                mine.CoinsSpent = (int)Math.Round(CoinsTaken);
                mine.CoinsRefunded = (int)Math.Round(CoinsBack);
            }
        }

        string ReserveFor(DirectorPlayMsg m)
        {
            string why = AttackRefusal();
            if (why != null) return why;
            if (!wallet.Reserve(m.Id, m.Card, TrustedCoins(), out why)) return why;
            // review M8 L-2: the price leaves the game's counter at SEND, so gear bought while the answer is on its way cannot
            // make the play cheaper; a refusal or no answer gives it back
            int price = wallet.HeldFor(m.Id);
            if (price <= 0) return null;
            try
            {
                CurrencyManager.RemoveCurrency(price);
                MpLog.Info("versus: " + price + " coins held for " + VersusAttackLines.Name(m.Card) + " (" + Coins().ToString("0.#") + " left)");
            }
            catch (Exception e)
            {
                wallet.Expire(m.Id);
                MpLog.Warn("versus: the coins could not be taken: " + e.Message);
                return "the coins could not be taken";
            }
            return null;
        }

        void Settle(DirectorPlayMsg req, DirectorResultMsg r)
        {
            int spent = wallet.Spent;
            float change = wallet.Settle(r.Id, r.Outcome, r.Paid, TrustedCoins());
            CoinsTaken += wallet.Spent - spent;
            if (change > 0f) GiveBack(change, r.Outcome + " " + VersusAttackLines.Name(r.Card));
            else if (change < 0f)
            {
                try
                {
                    CurrencyManager.RemoveCurrency(-change);
                    MpLog.Info("versus: " + (-change).ToString("0.#") + " more coins paid for " + VersusAttackLines.Name(r.Card) + " (" + Coins().ToString("0.#") + " left)");
                }
                catch (Exception e)
                {
                    MpLog.Warn("versus: the coins could not be taken: " + e.Message);
                }
            }
            if (r.Outcome == PlayOutcome.Sent || r.Outcome == PlayOutcome.Armed)
                MpLog.Info("versus: " + r.Paid + " coins paid for " + VersusAttackLines.Name(r.Card) + " (" + Coins().ToString("0.#") + " left)");
        }

        /// <summary>A held price goes back to the game's counter (a refusal, no answer, the race over); not a refund event.</summary>
        void GiveBack(float coins, string why)
        {
            if (coins <= 0f) return;
            try
            {
                CurrencyManager.AddCurrency(coins);
                MpLog.Info("versus: " + coins.ToString("0.#") + " held coins given back (" + why + ")");
            }
            catch (Exception e)
            {
                MpLog.Warn("versus: the held coins could not be given back: " + e.Message);
            }
        }

        void OnRivalWorldEvent(DirectorEvent e, string line)
        {
            int back = wallet.RefundOf(e);
            if (back > 0)
            {
                try
                {
                    CurrencyManager.AddCurrency(back);
                    CoinsBack += back;
                    MpLog.Info("versus: " + back + " coins back (" + e.Phase + " " + VersusAttackLines.Name(e.Card) + ")");
                }
                catch (Exception ex)
                {
                    MpLog.Warn("versus: the refund could not be paid: " + ex.Message);
                }
            }
            if (e.Phase == DirectorPhase.Fired)
            {
                AttacksFiredThere++;
                Line(Side == Core.Versus.VersusSide.Host ? Core.Versus.VersusSide.Guest : Core.Versus.VersusSide.Host, clock.Now, VersusAttackLines.Name(e.Card) + " from " + MyName());
            }
            if (e.Phase != DirectorPhase.Cue && e.Phase != DirectorPhase.RunEnded) Log(VersusAttackLines.Full(e, "you", RivalName));
        }

        void OnOwnWorldEvent(DirectorEvent e)
        {
            if (e.Phase == DirectorPhase.Fired)
            {
                AttacksFiredHere++;
                Line(Side, clock.Now, VersusAttackLines.Name(e.Card) + " from " + RivalName);
            }
            // the victim sees an attack only once it happened (never an armed trap or the sign: that would name it)
            if (VersusAttackLines.VictimSees(e.Phase)) Log(VersusAttackLines.Full(e, RivalName, "you"));
        }

        void Log(string line)
        {
            attackLog.Add(line);
            while (attackLog.Count > AttackLogSize) attackLog.RemoveAt(0);
        }

        static string MyName()
        {
            return Plugin.Instance.Lobby.EffectiveName ?? "you";
        }
    }
}
