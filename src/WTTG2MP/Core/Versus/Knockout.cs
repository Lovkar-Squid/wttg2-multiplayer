using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WTTG2MP.Core.Versus
{
    /// <summary>What a player has when knocked out (read from the own world by the game side).</summary>
    public struct KnockoutInput
    {
        /// <summary>The DOS coins (the game's CurrencyManager).</summary>
        public float Coins;
        /// <summary>How many notes the player has (the game's NotesBehaviour list).</summary>
        public int Notes;
        /// <summary>The keys found (1..8: the key text documents on the desktop).</summary>
        public IList<int> FoundKeys;
    }

    /// <summary>What one knock-out costs (owner answer Q2 "Knocked out", 10 Nov 2026). The save is never touched.</summary>
    public sealed class KnockoutPenalty
    {
        /// <summary>The knock-out's number in this race (0, 1, ...).</summary>
        public int Index;
        public float CoinsLost;
        /// <summary>The indexes of the notes that are lost, ascending (remove from the highest down).</summary>
        public readonly List<int> NotesLost = new List<int>();
        /// <summary>The key that is forgotten (its key document is taken away); 0 = none.</summary>
        public int KeyForgotten;

        public bool Nothing { get { return CoinsLost <= 0f && NotesLost.Count == 0 && KeyForgotten == 0; } }

        /// <summary>"you lost 30.5 coins, 2 notes and key 3" (the toast and the log).</summary>
        public string Describe(string who)
        {
            var parts = new List<string>();
            if (CoinsLost > 0f) parts.Add(CoinsLost.ToString("0.###", CultureInfo.InvariantCulture) + " coins");
            if (NotesLost.Count > 0) parts.Add(NotesLost.Count + (NotesLost.Count == 1 ? " note" : " notes"));
            if (KeyForgotten > 0) parts.Add("key " + KeyForgotten);
            if (parts.Count == 0) return who + " lost nothing";
            var sb = new StringBuilder(who + " lost ");
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) sb.Append(i == parts.Count - 1 ? " and " : ", ");
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }
    }

    public static class Knockout
    {
        const int Purpose = 1;

        /// <summary>
        /// The penalty of a knock-out, chosen deterministically from the race seed, the side and the knock-out's number (both sides,
        /// the end card and the tests agree; a replay loses the same things): <see cref="VersusSettings.CoinLossPercent"/> of the coins
        /// (rounded to 0.001 as the game rounds its own coin losses), <see cref="VersusSettings.NotesLossPercent"/> of the notes (at
        /// least one when there are any and the share is above 0) and, with <see cref="VersusSettings.ForgetKey"/>, one found key.
        /// </summary>
        public static KnockoutPenalty Plan(uint raceSeed, VersusSide side, int index, KnockoutInput input, VersusSettings settings)
        {
            VersusSettings s = (settings ?? new VersusSettings()).Clamped();
            var p = new KnockoutPenalty { Index = index };
            VersusRandom r = VersusRandom.For(raceSeed, side, Purpose, index);

            float coins = float.IsNaN(input.Coins) || input.Coins < 0f ? 0f : input.Coins;
            p.CoinsLost = (float)Math.Round(coins * s.CoinLossPercent / 100.0, 3);
            if (p.CoinsLost > coins) p.CoinsLost = coins;

            int notes = Math.Max(0, input.Notes);
            if (notes > 0 && s.NotesLossPercent > 0)
            {
                int n = (int)Math.Floor(notes * s.NotesLossPercent / 100.0 + 0.5);
                if (n < 1) n = 1;
                if (n > notes) n = notes;
                var pool = new List<int>(notes);
                for (int i = 0; i < notes; i++) pool.Add(i);
                for (int i = 0; i < n; i++)
                {
                    int j = i + r.Next(notes - i);
                    int t = pool[i];
                    pool[i] = pool[j];
                    pool[j] = t;
                    p.NotesLost.Add(pool[i]);
                }
                p.NotesLost.Sort();
            }

            if (s.ForgetKey && input.FoundKeys != null)
            {
                var keys = new List<int>();
                foreach (int k in input.FoundKeys)
                    if (k >= 1 && k <= State.PcState.TotalKeys && !keys.Contains(k)) keys.Add(k);
                keys.Sort(); // the input's order must not change the draw
                if (keys.Count > 0) p.KeyForgotten = keys[r.Next(keys.Count)];
            }
            return p;
        }
    }

    /// <summary>
    /// The knock-out's out-time on the race clock (it stands in the pause, as the race does). The world is out of play from
    /// <see cref="Start"/> until <see cref="Update"/> reports the return.
    /// </summary>
    public sealed class KnockoutTimer
    {
        public bool Out { get; private set; }
        public double Since { get; private set; }
        public double Until { get; private set; }
        /// <summary>Knock-outs so far in this race.</summary>
        public int Count { get; private set; }

        /// <summary>A death: out for <paramref name="seconds"/> of race time. False when already out (one death, one knock-out).</summary>
        public bool Start(double raceTime, double seconds)
        {
            if (Out) return false;
            Out = true;
            Since = raceTime;
            Until = raceTime + Math.Max(0, seconds);
            Count++;
            return true;
        }

        /// <summary>Race seconds left until the return (0 when in play).</summary>
        public double Left(double raceTime) { return Out ? Math.Max(0, Until - raceTime) : 0; }

        /// <summary>True once, in the frame the out-time is over (the player goes on).</summary>
        public bool Update(double raceTime)
        {
            if (!Out || raceTime < Until) return false;
            Out = false;
            return true;
        }

        /// <summary>The race ended: no one stays out.</summary>
        public void Clear() { Out = false; }
    }
}
