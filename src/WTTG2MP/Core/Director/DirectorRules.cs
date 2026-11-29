using System;
using System.Collections.Generic;
using System.Globalization;
using WTTG2MP.Core.Rules;

namespace WTTG2MP.Core.Director
{
    /// <summary>What happened to a card (DirectorEvent, the logs, the timeline).</summary>
    public enum DirectorPhase : byte
    {
        Sent = 1,
        Armed = 2,
        Fired = 3,
        Refused = 4,
        Expired = 5,
        Cancelled = 6,
        Survived = 7,
        Died = 8,
        /// <summary>The hacker got the cue (owner answer 4a).</summary>
        Cue = 9,
        /// <summary>The game's own threats are back (the director left for good).</summary>
        HoldLifted = 10,
        /// <summary>The run ended (the result is in the detail).</summary>
        RunEnded = 11,
        /// <summary>The director switched auto mode on: the robot plays the deck (owner answer 25 Oct 2026).</summary>
        AutoOn = 12,
        /// <summary>Auto mode off: the director has the deck back.</summary>
        AutoOff = 13,
    }

    /// <summary>One director event; the same line is built from it on both sides.</summary>
    public struct DirectorEvent
    {
        public DirectorCard Card;
        public DirectorPhase Phase;
        public DirectorTrigger Trigger;
        /// <summary>Points paid (Sent, Armed) or given back (Refused after paying, Expired, Cancelled).</summary>
        public int Points;
        public string Detail;
        public double RunTime;
        /// <summary>The game clock ("10:42 PM"), filled in by the host.</summary>
        public string Clock;
        /// <summary>The robot director played this card (auto mode); its lines and the timeline say "robot".</summary>
        public bool Robot;
    }

    /// <summary>The host's world as the director's rules read it (filled each frame from the game).</summary>
    public struct DirectorWorld
    {
        public bool Live;
        public bool Paused;
        /// <summary>The enemy mutex is LOCKED (the night is over).</summary>
        public bool NightOver;
        public bool MutexIdle;
        public bool BeingHacked;
        public bool ThreatsBegun;
        /// <summary>The game itself armed Lucas (its key count).</summary>
        public bool LucasArmed;
        public bool PowerOn;
        public bool LockedOut;
        public bool Online;
        public bool OpenForHacks;
        /// <summary>The hacker sits at the PC (PLAYER_STATE COMPUTER).</summary>
        public bool AtPc;
        public bool OwnsScanner;
        public bool FirstDelivery;
        public bool CultSpawnHere;
        public bool DollMakerAvailable;
        /// <summary>
        /// The hacker opened the Doll Maker's site: the game released him (his page's event calls
        /// DollMakerManager.ReleaseTheDollMaker, which also begins the night's threats) and he waits for his window. The card
        /// only brings him sooner (owner answer 2 Nov 2026, review L-4).
        /// </summary>
        public bool DollMakerReleased;
        /// <summary>A police trace counts down (online, the night's threats).</summary>
        public bool TraceRunning;
        public double TraceLeft;
        /// <summary>The director's trace card runs (its window has not ended; the game's own trace runs without the card).</summary>
        public bool TraceReleased;
        public GuardPlace Place;
        public string PlaceName;
        /// <summary>The director is connected (regeneration stops while not).</summary>
        public bool DirectorHere;
        /// <summary>Mode D "Knocked out": the player is out of play (no card plays or fires; traps wait).</summary>
        public bool KnockedOut;
    }

    public struct DirectorVerdict
    {
        public DirectorReason Reason;
        public string Detail;
        public bool Accepted { get { return Reason == DirectorReason.Ok; } }

        public static DirectorVerdict No(DirectorReason r, string detail) { return new DirectorVerdict { Reason = r, Detail = detail }; }
    }

    /// <summary>An armed trap (or a card waiting for its cue to end).</summary>
    public sealed class DirectorTrap
    {
        public byte Id;
        public DirectorCard Card;
        public DirectorTrigger Trigger;
        public double ArmedAt;
        public int Paid;
        /// <summary>When the trigger began to hold (-1: it does not hold).</summary>
        public double HeldSince = -1;
        /// <summary>Firing: the cue runs, the card fires at <see cref="DueAt"/>.</summary>
        public bool Pending;
        public double DueAt;
        public string Text;
        /// <summary>The robot director played it.</summary>
        public bool Robot;

        public bool IsTrap { get { return Trigger != DirectorTrigger.Now; } }

        /// <summary>Seconds until it expires (-1: no expiry, the breather's).</summary>
        public double Left(double now, double expiry)
        {
            if (Card == DirectorCard.Breather || !IsTrap) return -1;
            return Math.Max(0, ArmedAt + expiry - now);
        }
    }

    /// <summary>One card's line on the deck: why it cannot be played now, its cooldown, its uses, whether a trap can be armed.</summary>
    public struct CardStatus
    {
        public DirectorCard Card;
        public DirectorReason Reason;
        public string Detail;
        public float CooldownLeft;
        /// <summary>255 = no limit.</summary>
        public byte UsesLeft;
        /// <summary>The card can be armed as a trap now (all but the situational gates pass).</summary>
        public bool CanArm;
    }

    /// <summary>What the game said when a card ran.</summary>
    public delegate bool CardRunner(DirectorCard card, DirectorTrigger trigger, string text, out string detail);

    /// <summary>A lethal card's cue as a planner decides it (mode D's subtle cue, owner answer Q5 of 10 Nov 2026).</summary>
    public struct CuePlan
    {
        /// <summary>A sign is shown (false: the attack comes without any).</summary>
        public bool Show;
        /// <summary>Seconds between the sign and the attack (0 without a sign).</summary>
        public double Lead;
        /// <summary>The in-world sign (Versus.CueSign as a byte).</summary>
        public byte Sign;

        /// <summary>The cue event's detail: the sign, never the card (the game side shows the sign).</summary>
        public static string Detail(byte sign) { return sign == 2 ? "a flicker" : "a quiet sound"; }
    }

    /// <summary>Decides the cue of the <paramref name="index"/>-th lethal card of a run (0, 1, ...).</summary>
    public delegate CuePlan CuePlanner(DirectorCard card, int index);

    /// <summary>
    /// The host's director rules for one run (plan M7 "Budget and timing", "Fairness rules"): the budget on the run clock, costs,
    /// refunds, cooldowns, once-per-run cards, the opening grace, the respites, the traps and the stats. No Unity: the host feeds
    /// <see cref="DirectorWorld"/> and runs the cards through a <see cref="CardRunner"/>.
    /// </summary>
    public sealed class DirectorRun
    {
        public const double NoLethalSeenLimit = 60.0;
        const double TraceReleaseEnd = DirectorDeck.TraceSeconds + 5.0;
        const double TipOffResetJump = 5.0;

        readonly DirectorSettings s;
        // mode D (owner answer Q3 b): the cards cost the attacker's DOS coins, held on the attacker's machine; the run then charges
        // this price in its events, never checks or regenerates points, and refunds without a cap. Null in mode B.
        readonly Func<DirectorCard, int> price;
        int lethalCues;
        readonly Dictionary<DirectorCard, double> lastFired = new Dictionary<DirectorCard, double>();
        readonly HashSet<DirectorCard> used = new HashSet<DirectorCard>();
        readonly List<DirectorTrap> traps = new List<DirectorTrap>();
        readonly DirectorStats stats = new DirectorStats();
        double points;
        double lastTick = double.NaN;
        double start = double.NaN;
        double lethalRespiteEnd = double.NegativeInfinity, anyRespiteEnd = double.NegativeInfinity;
        bool lethalBusy, anyBusy;
        byte nextTrapId = 1;
        // the lethal threat the director sent last, until the hacker is safe again
        DirectorCard lethalCard;
        DirectorTrigger lethalTrigger;
        double lethalAt = -1;
        bool lethalSeen, lethalRobot;
        bool auto;

        public DirectorRun(DirectorSettings settings) : this(settings, null)
        {
        }

        /// <summary>A run with an external price (mode D: coins on the attacker's machine); null = mode B's points.</summary>
        public DirectorRun(DirectorSettings settings, Func<DirectorCard, int> externalPrice)
        {
            s = (settings ?? new DirectorSettings()).Clamped();
            price = externalPrice;
            points = price != null ? 0 : Math.Min(s.StartPoints, s.MaxPoints);
            stats.Earned = points;
        }

        /// <summary>The cards are paid outside the run (mode D's coins): no budget gate, no regeneration.</summary>
        public bool ExternalPrice { get { return price != null; } }

        /// <summary>Mode D: decides each lethal card's cue (the subtle sign); null = the settings' cue (mode B).</summary>
        public CuePlanner Cues;

        /// <summary>
        /// Mode D (owner answer of 10 Nov 2026, later): the police card is a tip-off. It does not move the trace; while it holds
        /// (<see cref="TraceReleased"/>, from the card until this trace ends: the roll's new window, the hacker offline, a raid) the
        /// game side raises the chance of the police roll at the trace's end. False in mode B (the card cuts the trace to 60 s).
        /// </summary>
        public bool PoliceTipOff;
        double tipTraceLeft = double.PositiveInfinity;

        int CostOf(CardDef d) { return price != null ? Math.Max(0, price(d.Card)) : d.Cost; }

        /// <summary>What a play of the card is charged: its points in mode B, its coin price with an external price (mode D).</summary>
        public int PriceOf(DirectorCard card)
        {
            CardDef d = DirectorDeck.Get(card);
            return d != null ? CostOf(d) : 0;
        }

        public DirectorSettings Settings { get { return s; } }
        public DirectorStats Stats { get { return stats; } }
        public IList<DirectorTrap> Traps { get { return traps; } }
        public double Points { get { return points; } }
        public int Whole { get { return (int)Math.Floor(points + 1e-9); } }
        /// <summary>Run time of the last tick (seconds since the run began).</summary>
        public double RunTime { get; private set; }
        public bool RegenHeld { get; private set; }
        public bool Ended { get; private set; }
        public DirectorResult Result { get; private set; }
        public double LethalRespiteLeft(double now) { return Math.Max(0, lethalRespiteEnd - now); }

        /// <summary>
        /// Mode D "Knocked out" (review M-1): the player is back in the race. Both respites count from now (not from the death, which
        /// would spend them during the out-time), so armed traps and new deadly cards wait as after any lethal threat.
        /// </summary>
        public void BackInRace(double now)
        {
            lethalRespiteEnd = Math.Max(lethalRespiteEnd, now + s.RespiteLethal);
            anyRespiteEnd = Math.Max(anyRespiteEnd, now + s.RespiteAny);
        }
        public double AnyRespiteLeft(double now) { return Math.Max(0, anyRespiteEnd - now); }
        public double GraceLeft(double now) { return Math.Max(0, s.OpeningGrace - Since(now)); }
        /// <summary>The director's trace runs (the host lets the police timer move while this is true).</summary>
        public bool TraceReleased { get; private set; }
        /// <summary>A director was connected at some tick of this run (without one the night has no winner).</summary>
        public bool DirectorSeen { get; private set; }
        /// <summary>Auto mode is on: the robot plays the deck (the host's robot; the run only counts and logs it).</summary>
        public bool Auto { get { return auto; } }

        /// <summary>Auto mode was switched (a no-op when it already is so): the event goes to the logs and the timeline.</summary>
        public bool SetAuto(bool on, double now, List<DirectorEvent> events)
        {
            if (Ended || auto == on) return false;
            auto = on;
            if (on) stats.AutoSwitches++;
            events.Add(Ev(DirectorCard.None, on ? DirectorPhase.AutoOn : DirectorPhase.AutoOff, DirectorTrigger.Now, 0, null, now));
            return true;
        }

        /// <summary>
        /// The game's own threats are held (owner answer 2, review M-2): "director only", while a director is connected or inside
        /// his resume window. A run nobody directs (no director joined yet, or he left for good) keeps the game's own threats.
        /// </summary>
        public static bool HoldsGameThreats(DirectorSource source, bool connected, bool hadDirector, bool gone, bool ended)
        {
            return source == DirectorSource.DirectorOnly && !ended && !gone && (connected || hadDirector);
        }

        double Since(double now) { return double.IsNaN(start) ? 0 : now - start; }

        /// <summary>The fraction of the next point (0..1) and the seconds to it.</summary>
        public double NextFraction { get { return points >= s.MaxPoints ? 1 : points - Math.Floor(points); } }
        public double SecondsToNext { get { return points >= s.MaxPoints ? 0 : (1 - NextFraction) * s.Regen; } }

        public double CooldownLeft(DirectorCard c, double now)
        {
            double t;
            CardDef d = DirectorDeck.Get(c);
            if (d == null || d.Cooldown <= 0 || !lastFired.TryGetValue(c, out t)) return 0;
            return Math.Max(0, t + d.Cooldown - now);
        }

        public bool Used(DirectorCard c) { return used.Contains(c); }

        public bool HasTrap(DirectorCard c)
        {
            foreach (DirectorTrap t in traps) if (t.Card == c) return true;
            return false;
        }

        // ---------------------------------------------------------------- validation

        enum Check { Now, Arm, Fire }

        /// <summary>Whether a card may be played (Now) or armed (a trap trigger) now, with the reason when not.</summary>
        public DirectorVerdict Validate(DirectorCard card, DirectorTrigger trigger, string text, DirectorWorld w, double now)
        {
            return Validate(card, trigger, text, w, now, trigger == DirectorTrigger.Now ? Check.Now : Check.Arm, null);
        }

        DirectorVerdict Validate(DirectorCard card, DirectorTrigger trigger, string text, DirectorWorld w, double now, Check check, DirectorTrap self)
        {
            CardDef d = DirectorDeck.Get(card);
            if (d == null) return DirectorVerdict.No(DirectorReason.UnknownCard, null);
            if (!d.Allows(trigger)) return DirectorVerdict.No(DirectorReason.BadTrigger, DirectorDeck.TriggerText(trigger));
            if (card == DirectorCard.Message && (string.IsNullOrEmpty(text) || text.Trim().Length == 0 || text.Length > DirectorDeck.MaxMessage))
                return DirectorVerdict.No(DirectorReason.BadText, null);
            if (!w.Live || Ended) return DirectorVerdict.No(DirectorReason.NotLive, null);
            if (w.NightOver) return DirectorVerdict.No(DirectorReason.NightOver, null);
            if (w.Paused) return DirectorVerdict.No(DirectorReason.Paused, null);
            if (w.KnockedOut) return DirectorVerdict.No(DirectorReason.KnockedOut, null);
            if (check != Check.Fire)
            {
                if (d.OncePerRun && used.Contains(card)) return DirectorVerdict.No(DirectorReason.UsedUp, null);
                if (HasTrap(card)) return DirectorVerdict.No(DirectorReason.AlreadyArmed, null);
                double cool = CooldownLeft(card, now);
                if (cool > 0) return DirectorVerdict.No(DirectorReason.Cooldown, DirectorText.Clock(cool));
                if (price == null && Whole < d.Cost) return DirectorVerdict.No(DirectorReason.NoBudget, DirectorText.Points(d.Cost) + " (" + points.ToString("0.0", CultureInfo.InvariantCulture) + ")");
                if (check == Check.Arm)
                {
                    int armed = 0, lethal = 0;
                    foreach (DirectorTrap t in traps)
                        if (t.IsTrap)
                        {
                            armed++;
                            if (DirectorDeck.Get(t.Card).Lethal) lethal++;
                        }
                    if (armed >= DirectorDeck.MaxTraps) return DirectorVerdict.No(DirectorReason.TrapsFull, null);
                    if (d.Lethal && lethal > 0) return DirectorVerdict.No(DirectorReason.LethalTrapArmed, null);
                }
            }
            DirectorVerdict v = Standing(d, w);
            if (!v.Accepted) return v;
            if (check == Check.Arm) return v;
            return Situational(d, w, now, self);
        }

        /// <summary>
        /// Another threat card waits for its cue or for this frame's fire (review L-3): it is not in the game's mutex yet, so a
        /// second threat validated now would see an idle world and both would fire.
        /// </summary>
        bool ThreatPending(DirectorTrap self)
        {
            foreach (DirectorTrap t in traps)
                if (t != self && t.Pending && DirectorDeck.Get(t.Card).Threat) return true;
            return false;
        }

        /// <summary>The gates that do not change from one moment to the next (checked when a trap is armed, too).</summary>
        DirectorVerdict Standing(CardDef d, DirectorWorld w)
        {
            switch (d.Card)
            {
                case DirectorCard.FalseAlert:
                    if (!w.OwnsScanner) return DirectorVerdict.No(DirectorReason.NoScanner, null);
                    break;
                case DirectorCard.Blackout:
                    if (!w.ThreatsBegun) return DirectorVerdict.No(DirectorReason.ThreatsNotBegun, null); // the breaker's switch-on arms the random blackouts (R78)
                    break;
                case DirectorCard.Hack:
                    if (!w.OpenForHacks) return DirectorVerdict.No(DirectorReason.HacksNotBegun, null);
                    break;
                case DirectorCard.Breather:
                    if (!w.ThreatsBegun) return DirectorVerdict.No(DirectorReason.ThreatsNotBegun, null);
                    if (!w.FirstDelivery) return DirectorVerdict.No(DirectorReason.NoFirstDelivery, null);
                    break;
                case DirectorCard.Lucas:
                    if (s.Lucas == LucasFrom.GameArmed && !w.LucasArmed) return DirectorVerdict.No(w.ThreatsBegun ? DirectorReason.LucasNotArmed : DirectorReason.ThreatsNotBegun, null);
                    if (s.Lucas == LucasFrom.ThreatsBegun && !w.ThreatsBegun) return DirectorVerdict.No(DirectorReason.ThreatsNotBegun, null);
                    break;
                case DirectorCard.DollMaker:
                    if (!w.DollMakerAvailable) return DirectorVerdict.No(DirectorReason.DollMakerDone, null);
                    if (!w.DollMakerReleased) return DirectorVerdict.No(DirectorReason.DollMakerNotReleased, null);
                    break;
                case DirectorCard.Wake:
                    if (w.ThreatsBegun) return DirectorVerdict.No(DirectorReason.AlreadyAwake, null);
                    break;
            }
            // lethal cards only once the night's threats began (the game's flag or "Wake the building"); the doll maker needs his
            // site visited, which began them (L-4); Lucas follows his own setting
            if (d.Lethal && d.Card != DirectorCard.Lucas && !w.ThreatsBegun)
                return DirectorVerdict.No(DirectorReason.ThreatsNotBegun, null);
            return new DirectorVerdict();
        }

        /// <summary>The gates of the moment: grace, respites, one threat at a time, the hacker's place and state.</summary>
        DirectorVerdict Situational(CardDef d, DirectorWorld w, double now, DirectorTrap self = null)
        {
            if (d.Kind != CardKind.Scare && GraceLeft(now) > 0) return DirectorVerdict.No(DirectorReason.OpeningGrace, DirectorText.Clock(GraceLeft(now)));
            if (d.Lethal && LethalRespiteLeft(now) > 0) return DirectorVerdict.No(DirectorReason.Respite, DirectorText.Clock(LethalRespiteLeft(now)));
            if ((d.Kind == CardKind.Lethal || d.Kind == CardKind.Nuisance) && AnyRespiteLeft(now) > 0) return DirectorVerdict.No(DirectorReason.Respite, DirectorText.Clock(AnyRespiteLeft(now)));
            if (d.Threat)
            {
                if (!w.MutexIdle || TraceReleased || ThreatPending(self)) return DirectorVerdict.No(DirectorReason.ThreatRunning, null);
                if (w.BeingHacked) return DirectorVerdict.No(DirectorReason.BeingHacked, null);
            }
            switch (d.Card)
            {
                case DirectorCard.Blackout:
                    if (!w.PowerOn) return DirectorVerdict.No(DirectorReason.PowerOff, null);
                    if (w.LockedOut) return DirectorVerdict.No(DirectorReason.LockedOut, null);
                    break;
                case DirectorCard.Hack:
                    if (!w.Online) return DirectorVerdict.No(DirectorReason.Offline, null);
                    if (!w.AtPc) return DirectorVerdict.No(DirectorReason.NotAtPc, null);
                    if (w.TraceRunning && w.TraceLeft < DirectorDeck.HackTraceMargin) return DirectorVerdict.No(DirectorReason.TraceShort, null);
                    break;
                case DirectorCard.Trace:
                    DirectorVerdict could = GameCouldTrace(w);
                    if (!could.Accepted) return could;
                    // mode D's tip-off: once per trace (the trace time is the game's, so a short one is no reason)
                    if (PoliceTipOff) { if (TraceReleased) return DirectorVerdict.No(DirectorReason.ThreatRunning, "tipped off already"); }
                    else if (w.TraceLeft <= DirectorDeck.TraceSeconds) return DirectorVerdict.No(DirectorReason.NoTrace, DirectorText.Clock(w.TraceLeft) + " left");
                    break;
                case DirectorCard.Cult:
                    // owner answer 7 Nov 2026 (R117): playable in a blackout too; the host then plays the figure's normal spawn
                    if (!w.CultSpawnHere) return DirectorVerdict.No(DirectorReason.NoCultSpawn, w.PlaceName);
                    break;
                case DirectorCard.Lucas:
                    if (!w.PowerOn) return DirectorVerdict.No(DirectorReason.PowerOff, null);
                    if (w.LockedOut) return DirectorVerdict.No(DirectorReason.LockedOut, null);
                    break;
                case DirectorCard.DollMaker:
                    if (!w.PowerOn) return DirectorVerdict.No(DirectorReason.PowerOff, null);
                    break;
            }
            return new DirectorVerdict();
        }

        /// <summary>
        /// Owner answer 7 Nov 2026: the trace card is playable only when the game itself could run a police trace on the hacker
        /// now (PoliceManager: the night's threats have begun, he is online on a network, whose trace the game counts, and no raid
        /// or other threat holds the enemy mutex). The game's own trace runs in mode B, so the card only shortens it.
        /// </summary>
        public static DirectorVerdict GameCouldTrace(DirectorWorld w)
        {
            if (!w.ThreatsBegun) return DirectorVerdict.No(DirectorReason.ThreatsNotBegun, null);
            if (!w.MutexIdle) return DirectorVerdict.No(DirectorReason.ThreatRunning, null);
            if (!w.Online) return DirectorVerdict.No(DirectorReason.Offline, null);
            if (!w.TraceRunning) return DirectorVerdict.No(DirectorReason.NoTrace, "none is running");
            return new DirectorVerdict();
        }

        /// <summary>The deck's line for a card: the "Now" gates (the breather's: his trap's), whether a trap can be armed.</summary>
        public CardStatus Status(DirectorCard card, DirectorWorld w, double now)
        {
            CardDef d = DirectorDeck.Get(card);
            var st = new CardStatus { Card = card, UsesLeft = 255 };
            if (d == null)
            {
                st.Reason = DirectorReason.UnknownCard;
                return st;
            }
            st.CooldownLeft = (float)CooldownLeft(card, now);
            if (d.OncePerRun) st.UsesLeft = (byte)(used.Contains(card) ? 0 : 1);
            DirectorTrigger first = d.Triggers[0];
            DirectorVerdict v = Validate(card, first, card == DirectorCard.Message ? "-" : null, w, now, first == DirectorTrigger.Now ? Check.Now : Check.Arm, null);
            // a breather's status also says when his roll could not be won now
            if (v.Accepted && card == DirectorCard.Breather) v = Situational(d, w, now);
            st.Reason = v.Reason;
            st.Detail = v.Detail;
            foreach (DirectorTrigger t in d.Triggers)
            {
                if (t == DirectorTrigger.Now) continue;
                if (Validate(card, t, null, w, now, Check.Arm, null).Accepted) st.CanArm = true;
            }
            return st;
        }

        /// <summary>The trigger holds in this world.</summary>
        public static bool Holds(DirectorTrigger t, DirectorWorld w)
        {
            switch (t)
            {
                case DirectorTrigger.Now: return true;
                case DirectorTrigger.AtPc: return w.AtPc;
                case DirectorTrigger.AwayFromPc: return !w.AtPc && CoopRules.InApartment(w.Place);
                case DirectorTrigger.Outside: return w.Place == GuardPlace.Hallway8 || w.Place == GuardPlace.Building || w.Place == GuardPlace.DeadDrop;
                case DirectorTrigger.Bathroom: return w.Place == GuardPlace.Bathroom;
                case DirectorTrigger.MainRoom: return w.Place == GuardPlace.MainRoom;
                case DirectorTrigger.Online: return w.Online;
                default: return false; // the breather's dead drop roll comes from the game
            }
        }

        // ---------------------------------------------------------------- plays

        /// <summary>
        /// The director plays a card: validated, paid; "Now" waits for its cue (lethal cards, a vague cue) or fires at the next
        /// <see cref="Tick"/>; a trap trigger arms a trap. Returns the verdict; <paramref name="trapId"/> is the new entry's id.
        /// </summary>
        public DirectorVerdict Play(DirectorCard card, DirectorTrigger trigger, string text, DirectorWorld w, double now, List<DirectorEvent> events, out byte trapId, bool robot = false)
        {
            trapId = 0;
            if (double.IsNaN(start)) start = now;
            DirectorVerdict v = Validate(card, trigger, text, w, now);
            if (!v.Accepted)
            {
                stats.Refusals++;
                events.Add(Ev(card, DirectorPhase.Refused, trigger, 0, DirectorText.Status(v.Reason, v.Detail), now, robot));
                return v;
            }
            CardDef d = DirectorDeck.Get(card);
            int cost = CostOf(d);
            if (price == null) points -= cost;
            stats.Spent += cost;
            var t = new DirectorTrap { Id = NextId(), Card = card, Trigger = trigger, ArmedAt = now, Paid = cost, Text = text, Robot = robot };
            traps.Add(t);
            trapId = t.Id;
            if (t.IsTrap)
            {
                stats.TrapsArmed++;
                events.Add(Ev(card, DirectorPhase.Armed, trigger, cost, null, now, robot));
                return v;
            }
            events.Add(Ev(card, DirectorPhase.Sent, trigger, cost, null, now, robot));
            StartFiring(t, d, now, events);
            return v;
        }

        byte NextId()
        {
            for (int i = 0; i < 255; i++)
            {
                byte id = nextTrapId++;
                if (nextTrapId == 0) nextTrapId = 1;
                bool taken = false;
                foreach (DirectorTrap t in traps) if (t.Id == id) taken = true;
                if (!taken && id != 0) return id;
            }
            return 1;
        }

        /// <summary>A lethal card gets the vague cue now and fires <see cref="DirectorDeck.CueSeconds"/> later; others fire at once.</summary>
        void StartFiring(DirectorTrap t, CardDef d, double now, List<DirectorEvent> events)
        {
            t.Pending = true;
            if (Cues != null)
            {
                t.DueAt = now;
                if (!d.Lethal || d.Card == DirectorCard.Breather) return; // the breather's sign comes at his roll (Fired)
                CuePlan p = Cues(d.Card, lethalCues++);
                if (!p.Show) return;
                t.DueAt = now + Math.Max(0, p.Lead);
                events.Add(Ev(d.Card, DirectorPhase.Cue, t.Trigger, 0, CuePlan.Detail(p.Sign), now, t.Robot));
                return;
            }
            bool cue = d.Lethal && s.Cue == HackerCue.Vague && d.Card != DirectorCard.Breather;
            t.DueAt = cue ? now + DirectorDeck.CueSeconds : now;
            if (cue) events.Add(Ev(d.Card, DirectorPhase.Cue, t.Trigger, 0, "You feel watched...", now, t.Robot));
        }

        /// <summary>The director cancels an armed trap (full refund); false when there is none (or it is already firing).</summary>
        public bool Cancel(byte id, double now, List<DirectorEvent> events)
        {
            for (int i = 0; i < traps.Count; i++)
            {
                DirectorTrap t = traps[i];
                if (t.Id != id || !t.IsTrap || t.Pending) continue;
                traps.RemoveAt(i);
                int got = Refund(t.Paid);
                stats.TrapsCancelled++;
                events.Add(Ev(t.Card, DirectorPhase.Cancelled, t.Trigger, got, null, now, t.Robot));
                return true;
            }
            return false;
        }

        /// <summary>Gives points back up to the cap; returns what was really given (the summary counts that, review L-6).</summary>
        int Refund(int n)
        {
            if (n <= 0) return 0;
            if (price != null)
            {
                stats.Refunded += n; // coins go back to the attacker's own money, which has no cap here
                return n;
            }
            double before = points;
            points = Math.Min(s.MaxPoints, points + n);
            int back = (int)Math.Round(points - before, MidpointRounding.AwayFromZero); // whole points, as the summary shows them
            stats.Refunded += back;
            return back;
        }

        // ---------------------------------------------------------------- the clock

        /// <summary>
        /// One frame on the run clock <paramref name="now"/> (it stops while the host is paused): the budget, the respites, the
        /// lethal threat's end, the traps (expiry, trigger, gates) and the cards whose time came, run through <paramref name="run"/>.
        /// </summary>
        public void Tick(double now, DirectorWorld w, CardRunner run, List<DirectorEvent> events)
        {
            if (double.IsNaN(start)) start = now;
            double dt = double.IsNaN(lastTick) ? 0 : Math.Max(0, now - lastTick);
            lastTick = now;
            RunTime = Since(now);
            if (Ended) return;
            if (w.DirectorHere) DirectorSeen = true;
            if (auto) stats.AutoSeconds += dt;

            // the director's trace ends with a new window (the roll went the hacker's way, another network), a raid (the mutex
            // carries the threat on) or the hacker going offline (the trace stops counting: he escaped it, review M-1)
            if (TraceReleased && PoliceTipOff)
            {
                // the tip-off holds for this trace only: it ends with the roll's new window (the time left jumps up), offline, a raid
                if (!w.Live || !w.TraceRunning || w.TraceLeft > tipTraceLeft + TipOffResetJump) TraceReleased = false;
                else tipTraceLeft = w.TraceLeft;
            }
            else if (TraceReleased && (!w.Live || !w.TraceRunning || w.TraceLeft > TraceReleaseEnd)) TraceReleased = false;
            w.TraceReleased = TraceReleased;

            bool lethalNow = (!w.MutexIdle && !w.NightOver) || TraceReleased;
            bool anyNow = lethalNow || !w.PowerOn || w.BeingHacked;
            if (lethalBusy && !lethalNow) lethalRespiteEnd = now + s.RespiteLethal;
            if (anyBusy && !anyNow) anyRespiteEnd = Math.Max(anyRespiteEnd, now + s.RespiteAny);
            if (lethalBusy) stats.ThreatSeconds += dt; // the time since the last tick belongs to the state it had
            lethalBusy = lethalNow;
            anyBusy = anyNow;
            WatchLethal(now, lethalNow, events);

            RegenHeld = !w.Live || w.Paused || !w.MutexIdle || !w.DirectorHere;
            if (price == null && !RegenHeld && dt > 0 && points < s.MaxPoints)
            {
                double add = Math.Min(dt / s.Regen, s.MaxPoints - points);
                points += add;
                stats.Earned += add;
            }

            for (int i = 0; i < traps.Count; i++)
            {
                DirectorTrap t = traps[i];
                CardDef d = DirectorDeck.Get(t.Card);
                if (t.Pending)
                {
                    if (now < t.DueAt) continue;
                    DirectorVerdict v = Validate(t.Card, t.Trigger, t.Text, w, now, Check.Fire, t);
                    if (!v.Accepted)
                    {
                        if (t.IsTrap)
                        {
                            t.Pending = false; // the trap waits again
                            t.HeldSince = -1;
                            continue;
                        }
                        traps.RemoveAt(i--);
                        int got = Refund(t.Paid);
                        stats.Refusals++;
                        events.Add(Ev(t.Card, DirectorPhase.Refused, t.Trigger, got, DirectorText.Status(v.Reason, v.Detail), now, t.Robot));
                        continue;
                    }
                    traps.RemoveAt(i--);
                    Fire(t, d, w, run, now, events);
                    // the world read at the top of this tick is stale now: no second threat in the same tick (L-3)
                    if (d.Threat) w.MutexIdle = false;
                    continue;
                }
                if (!t.IsTrap || t.Card == DirectorCard.Breather) continue;
                if (now - t.ArmedAt >= s.TrapExpiry)
                {
                    traps.RemoveAt(i--);
                    int back = t.Paid / 2;
                    back = Refund(back);
                    stats.TrapsExpired++;
                    events.Add(Ev(t.Card, DirectorPhase.Expired, t.Trigger, back, null, now, t.Robot));
                    continue;
                }
                if (!Holds(t.Trigger, w))
                {
                    t.HeldSince = -1;
                    continue;
                }
                if (t.HeldSince < 0) t.HeldSince = now;
                if (now - t.HeldSince < DirectorDeck.TriggerHold) continue;
                if (!Validate(t.Card, t.Trigger, t.Text, w, now, Check.Fire, t).Accepted) continue; // it waits (until it expires)
                StartFiring(t, d, now, events);
                if (now >= t.DueAt) i--; // no cue: fire in this tick
            }
        }

        void Fire(DirectorTrap t, CardDef d, DirectorWorld w, CardRunner run, double now, List<DirectorEvent> events)
        {
            string detail = null;
            bool ok;
            try
            {
                ok = run(t.Card, t.Trigger, t.Text, out detail);
            }
            catch (Exception e)
            {
                ok = false;
                detail = e.Message;
            }
            if (!ok)
            {
                int got = Refund(t.Paid);
                stats.Refusals++;
                events.Add(Ev(t.Card, DirectorPhase.Refused, t.Trigger, got, DirectorText.Status(DirectorReason.Failed, detail), now, t.Robot));
                return;
            }
            Fired(t.Card, t.Trigger, now, detail, events, t.Robot);
            if (t.IsTrap) stats.TrapsFired++;
            if (t.Card == DirectorCard.Trace)
            {
                TraceReleased = true;
                tipTraceLeft = double.PositiveInfinity; // the tip-off's trace: its first tick records the time left
            }
        }

        void Fired(DirectorCard card, DirectorTrigger trigger, double now, string detail, List<DirectorEvent> events, bool robot)
        {
            CardDef d = DirectorDeck.Get(card);
            lastFired[card] = now;
            if (d.OncePerRun) used.Add(card);
            stats.Count(card);
            if (robot) stats.RobotCards++;
            events.Add(Ev(card, DirectorPhase.Fired, trigger, 0, detail, now, robot));
            if (!d.Lethal) return;
            stats.LethalSent++;
            lethalCard = card;
            lethalTrigger = trigger;
            lethalAt = now;
            lethalSeen = false;
            lethalRobot = robot;
            if (Cues != null)
            {
                if (card != DirectorCard.Breather) return; // the others' signs came before they fired (StartFiring)
                CuePlan p = Cues(card, lethalCues++);
                if (p.Show) events.Add(Ev(card, DirectorPhase.Cue, trigger, 0, CuePlan.Detail(p.Sign), now, robot));
                return;
            }
            if (s.Cue == HackerCue.Named || card == DirectorCard.Breather && s.Cue == HackerCue.Vague)
                events.Add(Ev(card, DirectorPhase.Cue, trigger, 0, s.Cue == HackerCue.Named ? "The director sent " + d.Name : "You feel watched...", now, robot));
        }

        /// <summary>A lethal threat ends when the hacker is safe again (the mutex back to idle, the trace released).</summary>
        void WatchLethal(double now, bool busy, List<DirectorEvent> events)
        {
            if (lethalAt < 0) return;
            if (busy)
            {
                lethalSeen = true;
                return;
            }
            if (lethalSeen)
            {
                double took = now - lethalAt;
                stats.LethalSurvived++;
                if (stats.ClosestCall < 0 || took < stats.ClosestCall) stats.ClosestCall = took;
                events.Add(Ev(lethalCard, DirectorPhase.Survived, lethalTrigger, 0, "safe after " + DirectorText.Clock(took), now, lethalRobot));
                lethalAt = -1;
            }
            else if (now - lethalAt > NoLethalSeenLimit) lethalAt = -1; // nothing came of it (the game's own path)
        }

        /// <summary>The breather's armed roll was won by the game (his visit begins).</summary>
        public void BreatherRolled(double now, List<DirectorEvent> events)
        {
            for (int i = 0; i < traps.Count; i++)
            {
                if (traps[i].Card != DirectorCard.Breather) continue;
                DirectorTrap t = traps[i];
                traps.RemoveAt(i);
                stats.TrapsFired++;
                Fired(t.Card, t.Trigger, now, "at the dead drop", events, t.Robot);
                return;
            }
        }

        /// <summary>The armed breather may win the roll the game makes now (his situational gates pass).</summary>
        public bool BreatherMayWin(DirectorWorld w, double now)
        {
            if (!HasTrap(DirectorCard.Breather) || Ended) return false;
            return Situational(DirectorDeck.Get(DirectorCard.Breather), w, now).Accepted;
        }

        // ---------------------------------------------------------------- the end

        /// <summary>How the run ended (the host reads it from the game's own end).</summary>
        public enum EndKind : byte { Ending = 1, Death = 2, TimesUp = 3, Left = 4 }

        public static DirectorResult ResultOf(EndKind how, bool winner)
        {
            if (!winner) return DirectorResult.NoWinner;
            switch (how)
            {
                case EndKind.Ending: return DirectorResult.HackerWon;
                case EndKind.Death:
                case EndKind.TimesUp: return DirectorResult.DirectorWon;
                default: return DirectorResult.NoWinner;
            }
        }

        /// <summary>
        /// The run is over: the result (owner answer 6a), the cause in words, the open traps refunded for nothing, the summary.
        /// <paramref name="reason"/> is the game's text ("ASSASSINATED"), <paramref name="clock"/> the game clock.
        /// </summary>
        public DirectorSummary End(EndKind how, string reason, string clock, double now, List<DirectorEvent> events)
        {
            if (Ended) return stats.Summary;
            RunTime = Since(now);
            Ended = true;
            Result = ResultOf(how, s.Winner && DirectorSeen); // nobody directed the night: no winner
            string cause;
            switch (how)
            {
                case EndKind.Ending: cause = "The hacker reached the ending at " + clock; break;
                case EndKind.TimesUp: cause = "Time ran out at " + clock + " (TIMES UP!)"; break;
                case EndKind.Death:
                    cause = "The hacker died (" + (string.IsNullOrEmpty(reason) ? "killed" : reason) + ") at " + clock;
                    // only a threat of the director's that was still running killed the hacker
                    if (lethalAt >= 0)
                        cause += " after the director's " + DirectorDeck.Name(lethalCard) + (lethalTrigger != DirectorTrigger.Now ? " trap '" + DirectorDeck.TriggerText(lethalTrigger) + "'" : "");
                    break;
                default: cause = "The run ended (" + (string.IsNullOrEmpty(reason) ? "the host left" : reason) + ")"; break;
            }
            if (how == EndKind.Death && lethalAt >= 0) events.Add(Ev(lethalCard, DirectorPhase.Died, lethalTrigger, 0, reason, now, lethalRobot));
            traps.Clear();
            events.Add(Ev(DirectorCard.None, DirectorPhase.RunEnded, DirectorTrigger.Now, 0, ResultText(Result) + ": " + cause, now));
            stats.Finish(Result, cause, RunTime, clock);
            return stats.Summary;
        }

        public static string ResultText(DirectorResult r)
        {
            switch (r)
            {
                case DirectorResult.HackerWon: return "THE HACKER WINS";
                case DirectorResult.DirectorWon: return "THE DIRECTOR WINS";
                default: return "THE NIGHT IS OVER";
            }
        }

        DirectorEvent Ev(DirectorCard c, DirectorPhase p, DirectorTrigger t, int pts, string detail, double now, bool robot = false)
        {
            var e = new DirectorEvent { Card = c, Phase = p, Trigger = t, Points = pts, Detail = detail, RunTime = Since(now), Robot = robot };
            stats.Note(e);
            return e;
        }

        /// <summary>The game's own threats came back (the director left for good): logged and on the timeline.</summary>
        public DirectorEvent HoldLifted(double now)
        {
            return Ev(DirectorCard.None, DirectorPhase.HoldLifted, DirectorTrigger.Now, 0, "the game's own threats are back", now);
        }
    }

    /// <summary>The log line of an event (both sides, the timeline).</summary>
    public static class DirectorLines
    {
        public static string Line(DirectorEvent e)
        {
            string what = e.Card != DirectorCard.None ? DirectorDeck.Name(e.Card) : "";
            string aim = e.Trigger != DirectorTrigger.Now ? " (" + DirectorDeck.TriggerText(e.Trigger) + ")" : "";
            string d = string.IsNullOrEmpty(e.Detail) ? "" : e.Detail;
            string by = e.Robot ? "robot: " : ""; // the robot director's plays say so (auto mode)
            switch (e.Phase)
            {
                case DirectorPhase.AutoOn: return "Director: auto mode ON, the robot plays the deck";
                case DirectorPhase.AutoOff: return "Director: auto mode OFF, the director has the deck back";
                case DirectorPhase.Sent: return "Director: " + by + what + " sent, " + DirectorText.Points(e.Points);
                case DirectorPhase.Armed: return "Director: " + by + what + " armed" + aim + ", " + DirectorText.Points(e.Points);
                case DirectorPhase.Fired: return "Director: " + by + what + aim + " fired" + (d.Length > 0 ? " (" + d + ")" : "");
                case DirectorPhase.Refused: return "Director: " + by + what + aim + " refused: " + d + (e.Points > 0 ? ", " + DirectorText.Points(e.Points) + " back" : "");
                case DirectorPhase.Expired: return "Director: " + by + what + " trap" + aim + " expired, " + DirectorText.Points(e.Points) + " back";
                case DirectorPhase.Cancelled: return "Director: " + by + what + " trap" + aim + " cancelled, " + DirectorText.Points(e.Points) + " back";
                case DirectorPhase.Survived: return "Director: the hacker survived " + what + (d.Length > 0 ? " (" + d + ")" : "");
                case DirectorPhase.Died: return "Director: " + by + what + " killed the hacker" + (d.Length > 0 ? " (" + d + ")" : "");
                case DirectorPhase.Cue: return "Director: the hacker got the cue \"" + d + "\"";
                case DirectorPhase.HoldLifted: return "Director: the director left; " + d;
                case DirectorPhase.RunEnded: return "Director: " + d;
                default: return "Director: " + what + " " + e.Phase;
            }
        }

        /// <summary>The log line with the game clock and the run time ("22:41 run 14:05 Director: ...").</summary>
        public static string Full(DirectorEvent e)
        {
            return (string.IsNullOrEmpty(e.Clock) ? "" : e.Clock + " ") + "run " + DirectorText.RunTime(e.RunTime) + " " + Line(e);
        }
    }
}
