using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Core.Versus
{
    /// <summary>One line of the merged timeline: an event of either world on the race clock.</summary>
    public struct VersusLine
    {
        public double RaceTime;
        /// <summary>The world it happened in.</summary>
        public VersusSide Side;
        public string Text;
    }

    /// <summary>One player's column on the end card.</summary>
    public sealed class VersusColumn
    {
        public string Name = "";
        /// <summary>The player's own end (null: none reported, e.g. still playing when the rival won, or left).</summary>
        public VersusEnd End;
        // as the victim: the engine in this player's world (attacks the rival sent here)
        public int AttacksReceived, LethalReceived, LethalSurvived;
        public float ClosestCall = -1f;
        public readonly List<KeyValuePair<DirectorCard, int>> Received = new List<KeyValuePair<DirectorCard, int>>();
        // as the attacker: the engine in the rival's world (attacks this player sent)
        public int AttacksSent, CoinsSpent, CoinsRefunded, Refusals, TrapsArmed;
        /// <summary>The coin guard: coins that appeared outside the game's own paths and were taken back (summary format 2).</summary>
        public float CoinsTakenBack;
        public int CoinCatches;

        internal void Write(BinaryWriter w)
        {
            w.Write(VersusNames.Cap(Name, VersusSummary.MaxName));
            w.Write(End != null);
            if (End != null) End.Write(w);
            w.Write(AttacksReceived);
            w.Write(LethalReceived);
            w.Write(LethalSurvived);
            w.Write(ClosestCall);
            int n = Math.Min(Received.Count, VersusSummary.MaxKinds);
            w.Write((byte)n);
            for (int i = 0; i < n; i++)
            {
                w.Write((byte)Received[i].Key);
                w.Write((ushort)Math.Max(0, Math.Min(ushort.MaxValue, Received[i].Value)));
            }
            w.Write(AttacksSent);
            w.Write(CoinsSpent);
            w.Write(CoinsRefunded);
            w.Write(Refusals);
            w.Write(TrapsArmed);
        }

        internal static VersusColumn Read(BinaryReader r)
        {
            var c = new VersusColumn();
            c.Name = VersusNames.Cap(r.ReadString(), VersusSummary.MaxName);
            if (r.ReadBoolean()) c.End = VersusEnd.Read(r);
            c.AttacksReceived = Count(r.ReadInt32());
            c.LethalReceived = Count(r.ReadInt32());
            c.LethalSurvived = Count(r.ReadInt32());
            c.ClosestCall = VersusNames.Finite(r.ReadSingle());
            int n = r.ReadByte();
            if (n > VersusSummary.MaxKinds) throw new IOException("too many attack kinds " + n);
            for (int i = 0; i < n; i++)
            {
                var card = (DirectorCard)r.ReadByte();
                if (!DirectorDeck.Known(card)) throw new IOException("bad attack card " + (byte)card);
                c.Received.Add(new KeyValuePair<DirectorCard, int>(card, r.ReadUInt16()));
            }
            c.AttacksSent = Count(r.ReadInt32());
            c.CoinsSpent = Count(r.ReadInt32());
            c.CoinsRefunded = Count(r.ReadInt32());
            c.Refusals = Count(r.ReadInt32());
            c.TrapsArmed = Count(r.ReadInt32());
            return c;
        }

        static int Count(int v) { return v < 0 ? 0 : v; }
    }

    /// <summary>
    /// The race's summary (<c>VersusResult</c>, from the host to both; the end card on each screen): the result, the cause, two
    /// columns (keys, race time, game time, coins, knock-outs and their cost, attacks sent and received per kind, lethal ones
    /// survived, refusals, coins spent and refunded, the closest call) and the last <see cref="MaxTimeline"/> events of both worlds.
    /// Built from the race, the two ends and both worlds' engine summaries. No Unity.
    /// </summary>
    public sealed class VersusSummary
    {
        /// <summary>2 = protocol 1.13: the coin guard's numbers of both columns after the timeline (a 1.12 reader ignores them).</summary>
        public const byte FormatVersion = 2;
        public const int MaxTimeline = 12;
        public const int MaxCause = 200, MaxText = 120, MaxName = 32, MaxKinds = 32;

        public VersusOutcome Outcome;
        public VersusSide Winner;
        public VersusDecision Decision;
        public VersusDeath Rule;
        public string Cause = "";
        public VersusColumn Host = new VersusColumn();
        public VersusColumn Guest = new VersusColumn();
        public readonly List<VersusLine> Timeline = new List<VersusLine>();

        public VersusColumn Of(VersusSide s) { return s == VersusSide.Host ? Host : Guest; }

        public VersusVerdict VerdictFor(VersusSide side)
        {
            switch (Outcome)
            {
                case VersusOutcome.Win: return Winner == side ? VersusVerdict.YouWin : VersusVerdict.YouLose;
                case VersusOutcome.Draw: return VersusVerdict.Draw;
                case VersusOutcome.NoResult: return VersusVerdict.NoResult;
                default: return VersusVerdict.None;
            }
        }

        /// <summary>
        /// The summary of a decided race. <paramref name="hostWorld"/> is the engine summary of the host's world (the guest's attacks
        /// on the host), <paramref name="guestWorld"/> the guest's (null when it never arrived: the columns then lack those numbers).
        /// </summary>
        public static VersusSummary Build(VersusRace race, string hostName, string guestName, DirectorSummary hostWorld, DirectorSummary guestWorld,
            IEnumerable<VersusLine> timeline)
        {
            var s = new VersusSummary
            {
                Outcome = race.Outcome,
                Winner = race.Winner,
                Decision = race.Decision,
                Rule = race.Rule,
                Cause = VersusNames.Cap(race.Cause(hostName, guestName), MaxCause),
            };
            s.Host.Name = VersusNames.Cap(hostName ?? "", MaxName);
            s.Guest.Name = VersusNames.Cap(guestName ?? "", MaxName);
            s.Host.End = race.EndOf(VersusSide.Host) != null ? race.EndOf(VersusSide.Host).Clone() : null;
            s.Guest.End = race.EndOf(VersusSide.Guest) != null ? race.EndOf(VersusSide.Guest).Clone() : null;
            Fill(s.Host, s.Guest, hostWorld);
            Fill(s.Guest, s.Host, guestWorld);
            if (timeline != null) s.Timeline.AddRange(Merge(timeline, MaxTimeline));
            return s;
        }

        /// <summary>
        /// Puts one world's engine summary into the columns (mode D step 3: each side ends its own engine at the result and sends its
        /// summary to the rival, so a card may get the second world after it was built); a second call replaces what the first put there.
        /// </summary>
        public void SetWorld(VersusSide world, DirectorSummary summary)
        {
            if (summary == null) return;
            VersusColumn victim = Of(world), attacker = Of(VersusNames.Other(world));
            victim.Received.Clear();
            victim.AttacksReceived = 0;
            Fill(victim, attacker, summary);
        }

        /// <summary>One world's engine numbers: the victim's received attacks, the attacker's spending.</summary>
        static void Fill(VersusColumn victim, VersusColumn attacker, DirectorSummary world)
        {
            if (world == null) return;
            foreach (KeyValuePair<DirectorCard, int> kv in world.Played)
            {
                victim.Received.Add(kv);
                victim.AttacksReceived += kv.Value;
            }
            victim.LethalReceived = world.LethalSent;
            victim.LethalSurvived = world.LethalSurvived;
            victim.ClosestCall = world.ClosestCall;
            attacker.AttacksSent = victim.AttacksReceived;
            attacker.CoinsSpent = world.Spent;
            attacker.CoinsRefunded = world.Refunded;
            attacker.Refusals = world.Refusals;
            attacker.TrapsArmed = world.TrapsArmed;
        }

        /// <summary>Both worlds' events by race time (ties: the host's first), the last <paramref name="cap"/> kept.</summary>
        public static List<VersusLine> Merge(IEnumerable<VersusLine> lines, int cap)
        {
            var all = new List<VersusLine>();
            foreach (VersusLine l in lines)
            {
                VersusLine c = l;
                c.Text = VersusNames.Cap(c.Text, MaxText);
                c.RaceTime = VersusNames.Finite(c.RaceTime);
                all.Add(c);
            }
            // a stable sort (List.Sort is not): the index breaks ties after the side
            var idx = new List<KeyValuePair<int, VersusLine>>();
            for (int i = 0; i < all.Count; i++) idx.Add(new KeyValuePair<int, VersusLine>(i, all[i]));
            idx.Sort((a, b) =>
            {
                int c = a.Value.RaceTime.CompareTo(b.Value.RaceTime);
                if (c != 0) return c;
                c = ((byte)a.Value.Side).CompareTo((byte)b.Value.Side);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            var result = new List<VersusLine>();
            for (int i = Math.Max(0, idx.Count - Math.Max(0, cap)); i < idx.Count; i++) result.Add(idx[i].Value);
            return result;
        }

        /// <summary>The end card's text for <paramref name="self"/>: the title, the cause, the two columns, the timeline.</summary>
        public string Lines(VersusSide self)
        {
            VersusColumn me = Of(self), rival = Of(VersusNames.Other(self));
            string rivalName = rival.Name.Length > 0 ? rival.Name : "Rival";
            var sb = new StringBuilder();
            sb.Append(VersusNames.Verdict(VerdictFor(self))).Append('\n');
            if (Cause.Length > 0) sb.Append(Cause).Append('\n');
            sb.Append('\n');
            Row(sb, "", "You", rivalName);
            Row(sb, "Keys found", Keys(me), Keys(rival));
            Row(sb, "Race time", RaceTime(me), RaceTime(rival));
            Row(sb, "Game time", Clock(me), Clock(rival));
            Row(sb, "Coins", Coins(me), Coins(rival));
            if (Rule == VersusDeath.KnockedOut)
            {
                Row(sb, "Knock-outs", Knock(me), Knock(rival));
                Row(sb, "Lost to them", Lost(me), Lost(rival));
            }
            Row(sb, "Attacks sent", me.AttacksSent.ToString(CultureInfo.InvariantCulture), rival.AttacksSent.ToString(CultureInfo.InvariantCulture));
            Row(sb, "Attacks received", Received(me), Received(rival));
            Row(sb, "Deadly ones survived", me.LethalSurvived + "/" + me.LethalReceived, rival.LethalSurvived + "/" + rival.LethalReceived);
            Row(sb, "Closest call", Call(me), Call(rival));
            Row(sb, "Coins spent / back", me.CoinsSpent + " / " + me.CoinsRefunded, rival.CoinsSpent + " / " + rival.CoinsRefunded);
            Row(sb, "Refused plays", me.Refusals.ToString(CultureInfo.InvariantCulture), rival.Refusals.ToString(CultureInfo.InvariantCulture));
            if (me.CoinCatches > 0 || rival.CoinCatches > 0)
                Row(sb, "Coins taken back (not earned)", TakenBack(me), TakenBack(rival));
            if (Timeline.Count > 0)
            {
                sb.Append('\n');
                foreach (VersusLine l in Timeline)
                    sb.Append(VersusRace.RaceClock(l.RaceTime)).Append("  ").Append(l.Side == self ? "you" : rivalName).Append(": ").Append(l.Text).Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }

        static void Row(StringBuilder sb, string label, string a, string b)
        {
            sb.Append(label).Append(label.Length > 0 ? ": " : "").Append(a).Append(" | ").Append(b).Append('\n');
        }

        static string Keys(VersusColumn c) { return c.End != null ? c.End.Keys + "/" + State.PcState.TotalKeys : "-"; }
        static string RaceTime(VersusColumn c) { return c.End != null ? VersusRace.RaceClock(c.End.RaceTime) : "-"; }
        static string Clock(VersusColumn c) { return c.End != null && c.End.Clock.Length > 0 ? c.End.Clock : "-"; }
        static string Coins(VersusColumn c) { return c.End != null ? c.End.Coins.ToString("0.#", CultureInfo.InvariantCulture) : "-"; }
        static string Knock(VersusColumn c) { return c.End != null ? c.End.Knockouts.ToString(CultureInfo.InvariantCulture) : "-"; }
        static string Call(VersusColumn c) { return c.ClosestCall >= 0 ? DirectorText.Clock(c.ClosestCall) : "-"; }
        static string TakenBack(VersusColumn c) { return c.CoinCatches > 0 ? c.CoinsTakenBack.ToString("0.#", CultureInfo.InvariantCulture) + " (" + c.CoinCatches + "x)" : "0"; }

        /// <summary>The coin guard's numbers of one side; the larger count wins (the two sides learn of a catch at different times).</summary>
        public void SetTakenBack(VersusSide side, float coins, int catches)
        {
            VersusColumn c = Of(side);
            if (catches < c.CoinCatches) return;
            c.CoinCatches = Math.Max(0, catches);
            c.CoinsTakenBack = Math.Max(0f, VersusNames.Finite(coins));
        }

        static string Lost(VersusColumn c)
        {
            if (c.End == null) return "-";
            return c.End.CoinsLost.ToString("0.#", CultureInfo.InvariantCulture) + " coins, " + Plural(c.End.NotesLost, "note") + ", " + Plural(c.End.KeysForgotten, "key");
        }

        static string Plural(int n, string what)
        {
            return n.ToString(CultureInfo.InvariantCulture) + " " + what + (n == 1 ? "" : "s");
        }

        static string Received(VersusColumn c)
        {
            if (c.Received.Count == 0) return c.AttacksReceived.ToString(CultureInfo.InvariantCulture);
            var sb = new StringBuilder(c.AttacksReceived.ToString(CultureInfo.InvariantCulture)).Append(" (");
            for (int i = 0; i < c.Received.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(VersusAttackLines.Name(c.Received[i].Key)).Append(' ').Append(c.Received[i].Value);
            }
            return sb.Append(')').ToString();
        }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write((byte)Outcome);
            w.Write((byte)Winner);
            w.Write((byte)Decision);
            w.Write((byte)Rule);
            w.Write(VersusNames.Cap(Cause, MaxCause));
            (Host ?? new VersusColumn()).Write(w);
            (Guest ?? new VersusColumn()).Write(w);
            int n = Math.Min(Timeline.Count, MaxTimeline);
            w.Write((byte)n);
            for (int i = Timeline.Count - n; i < Timeline.Count; i++)
            {
                w.Write((float)Timeline[i].RaceTime);
                w.Write((byte)Timeline[i].Side);
                w.Write(VersusNames.Cap(Timeline[i].Text, MaxText));
            }
            foreach (VersusColumn c in new[] { Host ?? new VersusColumn(), Guest ?? new VersusColumn() })
            {
                w.Write(Math.Max(0f, VersusNames.Finite(c.CoinsTakenBack)));
                w.Write((ushort)Math.Max(0, Math.Min(ushort.MaxValue, c.CoinCatches)));
            }
        }

        public static VersusSummary Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad versus summary version " + v);
            var s = new VersusSummary();
            s.Outcome = VersusNames.Checked<VersusOutcome>(r.ReadByte(), "versus outcome");
            s.Winner = VersusNames.Checked<VersusSide>(r.ReadByte(), "versus side");
            s.Decision = VersusNames.Checked<VersusDecision>(r.ReadByte(), "versus decision");
            s.Rule = VersusNames.Checked<VersusDeath>(r.ReadByte(), "death rule");
            s.Cause = VersusNames.Cap(r.ReadString(), MaxCause);
            s.Host = VersusColumn.Read(r);
            s.Guest = VersusColumn.Read(r);
            int n = r.ReadByte();
            if (n > MaxTimeline) throw new IOException("too many timeline lines " + n);
            for (int i = 0; i < n; i++)
            {
                var l = new VersusLine();
                l.RaceTime = VersusNames.Finite(r.ReadSingle());
                l.Side = VersusNames.Checked<VersusSide>(r.ReadByte(), "versus side");
                l.Text = VersusNames.Cap(r.ReadString(), MaxText);
                s.Timeline.Add(l);
            }
            if (v >= 2)
                foreach (VersusColumn c in new[] { s.Host, s.Guest })
                {
                    c.CoinsTakenBack = Math.Max(0f, VersusNames.Finite(r.ReadSingle()));
                    c.CoinCatches = r.ReadUInt16();
                }
            return s;
        }
    }
}
