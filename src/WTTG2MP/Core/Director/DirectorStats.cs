using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WTTG2MP.Core.Director
{
    /// <summary>The end-of-run summary (plan M7 "End-of-run summary", owner answer 6a): the result, the numbers and the timeline.</summary>
    public sealed class DirectorSummary
    {
        public const byte FormatVersion = 2;
        public const int MaxTimeline = 12;
        const int MaxText = 200;

        public DirectorResult Result;
        public string Cause = "";
        public float RunSeconds;
        public string GameClock = "";
        public int KeysFound;
        public float Coins;
        public int Earned, Spent, Refunded;
        public int TrapsArmed, TrapsFired, TrapsExpired, TrapsCancelled, Refusals;
        public int LethalSent, LethalSurvived;
        /// <summary>Seconds between a lethal threat's start and the hacker being safe again (-1: none survived).</summary>
        public float ClosestCall = -1f;
        public float ThreatSeconds;
        /// <summary>Cards the robot director played (auto mode), and the seconds auto mode was on.</summary>
        public int RobotCards;
        public float AutoSeconds;
        /// <summary>Cards played, per card (only cards played at least once).</summary>
        public readonly List<KeyValuePair<DirectorCard, int>> Played = new List<KeyValuePair<DirectorCard, int>>();
        public readonly List<string> Timeline = new List<string>();

        public int CardsPlayed
        {
            get
            {
                int n = 0;
                foreach (KeyValuePair<DirectorCard, int> p in Played) n += p.Value;
                return n;
            }
        }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write((byte)Result);
            w.Write(Cap(Cause));
            w.Write(RunSeconds);
            w.Write(Cap(GameClock));
            w.Write(KeysFound);
            w.Write(Coins);
            w.Write(Earned);
            w.Write(Spent);
            w.Write(Refunded);
            w.Write(TrapsArmed);
            w.Write(TrapsFired);
            w.Write(TrapsExpired);
            w.Write(TrapsCancelled);
            w.Write(Refusals);
            w.Write(LethalSent);
            w.Write(LethalSurvived);
            w.Write(ClosestCall);
            w.Write(ThreatSeconds);
            int n = Math.Min(Played.Count, 32);
            w.Write((byte)n);
            for (int i = 0; i < n; i++)
            {
                w.Write((byte)Played[i].Key);
                w.Write((ushort)Math.Min(Played[i].Value, ushort.MaxValue));
            }
            int start = Math.Max(0, Timeline.Count - MaxTimeline);
            w.Write((byte)(Timeline.Count - start));
            for (int i = start; i < Timeline.Count; i++) w.Write(Cap(Timeline[i]));
            w.Write(RobotCards); // format 2: the robot director's share, at the end
            w.Write(AutoSeconds);
        }

        public static DirectorSummary Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad director summary version " + v);
            var s = new DirectorSummary();
            s.Result = (DirectorResult)r.ReadByte();
            if (!Enum.IsDefined(typeof(DirectorResult), s.Result)) throw new IOException("bad director result " + (byte)s.Result);
            s.Cause = Cap(r.ReadString());
            s.RunSeconds = r.ReadSingle();
            s.GameClock = Cap(r.ReadString());
            s.KeysFound = r.ReadInt32();
            s.Coins = r.ReadSingle();
            s.Earned = r.ReadInt32();
            s.Spent = r.ReadInt32();
            s.Refunded = r.ReadInt32();
            s.TrapsArmed = r.ReadInt32();
            s.TrapsFired = r.ReadInt32();
            s.TrapsExpired = r.ReadInt32();
            s.TrapsCancelled = r.ReadInt32();
            s.Refusals = r.ReadInt32();
            s.LethalSent = r.ReadInt32();
            s.LethalSurvived = r.ReadInt32();
            s.ClosestCall = r.ReadSingle();
            s.ThreatSeconds = r.ReadSingle();
            int n = r.ReadByte();
            if (n > 32) throw new IOException("too many played cards " + n);
            for (int i = 0; i < n; i++)
            {
                var c = (DirectorCard)r.ReadByte();
                if (!DirectorDeck.Known(c)) throw new IOException("bad director card " + (byte)c);
                s.Played.Add(new KeyValuePair<DirectorCard, int>(c, r.ReadUInt16()));
            }
            int t = r.ReadByte();
            if (t > MaxTimeline) throw new IOException("timeline too long " + t);
            for (int i = 0; i < t; i++) s.Timeline.Add(Cap(r.ReadString()));
            if (v >= 2 && r.BaseStream.Position < r.BaseStream.Length)
            {
                s.RobotCards = r.ReadInt32();
                s.AutoSeconds = r.ReadSingle();
                if (float.IsNaN(s.AutoSeconds) || float.IsInfinity(s.AutoSeconds) || s.AutoSeconds < 0f) s.AutoSeconds = 0f;
            }
            return s;
        }

        static string Cap(string s)
        {
            if (s == null) return "";
            return s.Length > MaxText ? s.Substring(0, MaxText) : s;
        }

        /// <summary>The card's lines (both screens): the numbers, then the timeline.</summary>
        public string Lines(bool timeline)
        {
            var sb = new StringBuilder(1024);
            sb.Append(Cause).Append('\n');
            sb.Append("Run ").Append(DirectorText.RunTime(RunSeconds)).Append(", reached ").Append(GameClock)
              .Append(", keys ").Append(KeysFound).Append(", ").Append(Coins.ToString("0.0", CultureInfo.InvariantCulture)).Append(" DOS\n");
            sb.Append("Points earned ").Append(Earned).Append(", spent ").Append(Spent).Append(", refunded ").Append(Refunded).Append('\n');
            sb.Append("Cards ").Append(CardsPlayed);
            if (Played.Count > 0)
            {
                sb.Append(": ");
                for (int i = 0; i < Played.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(DirectorDeck.Name(Played[i].Key)).Append(' ').Append(Played[i].Value);
                }
            }
            if (RobotCards > 0 || AutoSeconds > 0.5f)
                sb.Append('\n').Append("Robot director: ").Append(RobotCards).Append(" of the cards, auto mode on for ").Append(DirectorText.RunTime(AutoSeconds));
            sb.Append('\n');
            sb.Append("Traps armed ").Append(TrapsArmed).Append(", fired ").Append(TrapsFired).Append(", expired ").Append(TrapsExpired)
              .Append(", cancelled ").Append(TrapsCancelled).Append("; refusals ").Append(Refusals).Append('\n');
            sb.Append("Deadly threats ").Append(LethalSent).Append(", survived ").Append(LethalSurvived)
              .Append(", closest call ").Append(ClosestCall >= 0 ? DirectorText.Clock(ClosestCall) : "-")
              .Append(", under threat ").Append(DirectorText.RunTime(ThreatSeconds));
            if (timeline && Timeline.Count > 0)
            {
                sb.Append("\n\nTIMELINE");
                foreach (string l in Timeline) sb.Append('\n').Append(l);
            }
            return sb.ToString();
        }
    }

    /// <summary>The run's numbers as they grow (host), turned into a <see cref="DirectorSummary"/> at the end.</summary>
    public sealed class DirectorStats
    {
        readonly Dictionary<DirectorCard, int> played = new Dictionary<DirectorCard, int>();
        readonly List<string> timeline = new List<string>();
        DirectorSummary summary;

        public double Earned;
        public int Spent, Refunded;
        public int TrapsArmed, TrapsFired, TrapsExpired, TrapsCancelled, Refusals;
        public int LethalSent, LethalSurvived;
        public double ClosestCall = -1;
        public double ThreatSeconds;
        public int RobotCards, AutoSwitches;
        public double AutoSeconds;
        /// <summary>The host fills these at the end.</summary>
        public int KeysFound;
        public float Coins;

        public IList<string> Timeline { get { return timeline; } }
        public DirectorSummary Summary { get { return summary; } }

        public int PlayedOf(DirectorCard c)
        {
            int n;
            return played.TryGetValue(c, out n) ? n : 0;
        }

        public void Count(DirectorCard c)
        {
            played[c] = PlayedOf(c) + 1;
        }

        /// <summary>Every event worth the timeline (refusals of plays are not: the summary counts them).</summary>
        public void Note(DirectorEvent e)
        {
            if (e.Phase == DirectorPhase.Refused && e.Points == 0) return;
            if (e.Phase == DirectorPhase.Sent || e.Phase == DirectorPhase.Cue) return;
            timeline.Add("run " + DirectorText.RunTime(e.RunTime) + "  " + DirectorLines.Line(e).Replace("Director: ", ""));
            while (timeline.Count > DirectorSummary.MaxTimeline) timeline.RemoveAt(0);
        }

        public void Finish(DirectorResult result, string cause, double runSeconds, string clock)
        {
            var s = new DirectorSummary
            {
                Result = result,
                Cause = cause ?? "",
                RunSeconds = (float)runSeconds,
                GameClock = clock ?? "",
                KeysFound = KeysFound,
                Coins = Coins,
                Earned = (int)Math.Floor(Earned + 1e-6),
                Spent = Spent,
                Refunded = Refunded,
                TrapsArmed = TrapsArmed,
                TrapsFired = TrapsFired,
                TrapsExpired = TrapsExpired,
                TrapsCancelled = TrapsCancelled,
                Refusals = Refusals,
                LethalSent = LethalSent,
                LethalSurvived = LethalSurvived,
                ClosestCall = (float)ClosestCall,
                ThreatSeconds = (float)ThreatSeconds,
                RobotCards = RobotCards,
                AutoSeconds = (float)AutoSeconds,
            };
            foreach (CardDef d in DirectorDeck.All)
            {
                int n = PlayedOf(d.Card);
                if (n > 0) s.Played.Add(new KeyValuePair<DirectorCard, int>(d.Card, n));
            }
            s.Timeline.AddRange(timeline);
            summary = s;
        }
    }
}
