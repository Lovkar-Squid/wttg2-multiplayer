using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>
    /// The Lucas trainer's quiz (0.14.1): one sound is played per round, the player says "that was the lock pick" or "not the lock
    /// pick", and the score is kept. The sounds themselves are the game's own, picked at runtime by the names of its sound table
    /// (the game side resolves a name to a clip); nothing here knows or ships audio. The "lock pick" is the door-knob rattle the game
    /// plays when Lucas starts picking the lock of a locked front door.
    /// </summary>
    public sealed class LucasTrainer
    {
        /// <summary>The game's sound-table entry Lucas's lock picking plays (HitManManager.mainDoorSpawnAction).</summary>
        public const string LockPickId = "DoorKnobSFX";

        /// <summary>Sounds of the game's table that are easy to mix up with it (door noises, clicks, knocks).</summary>
        public static readonly string[] DecoyIds =
        {
            "LoudDoorBang", "SlamOpenDoor", "SlamOpenDoor2", "ItemPickUp1", "ItemPickUp2", "ItemPutDown1", "HolyClick", "MouseClick",
            "KeyFound", "FloorHit", "BodyHit", "HeadHit", "MenuClick", "PuzzleGoodClick", "PuzzleFailClick", "CantBuyItem"
        };

        readonly List<string> decoys = new List<string>();
        readonly Random rng;
        string previous = "";
        string beforePrevious = "";

        /// <param name="available">The names of the game's sounds that could be found (only those are used).</param>
        public LucasTrainer(IEnumerable<string> available, int seed)
        {
            rng = new Random(seed);
            var have = new HashSet<string>(available ?? new string[0]);
            LockPickAvailable = have.Contains(LockPickId);
            foreach (string id in DecoyIds) if (have.Contains(id)) decoys.Add(id);
        }

        public bool LockPickAvailable { get; private set; }

        /// <summary>The quiz can run: the lock pick and at least two other sounds exist.</summary>
        public bool Ready { get { return LockPickAvailable && decoys.Count >= 2; } }

        /// <summary>The sound of the round in progress or the last one ("" before the first).</summary>
        public string Current { get; private set; }

        /// <summary>A sound was played and has not been answered yet.</summary>
        public bool RoundOpen { get; private set; }

        public int Rounds { get; private set; }
        public int Correct { get; private set; }
        public int Streak { get; private set; }
        public int BestStreak { get; private set; }

        /// <summary>The last answer: null before any, else right or wrong.</summary>
        public bool? LastCorrect { get; private set; }

        public int DecoyCount { get { return decoys.Count; } }

        public int Accuracy { get { return Rounds == 0 ? 0 : (int)Math.Round(100.0 * Correct / Rounds); } }

        /// <summary>Picks the next sound: the lock pick about half of the time, never the same sound three rounds in a row. Null when not <see cref="Ready"/>.</summary>
        public string NextRound()
        {
            if (!Ready) return null;
            string pick = Draw();
            if (pick == previous && pick == beforePrevious) pick = Draw();
            if (pick == previous && pick == beforePrevious) pick = pick == LockPickId ? decoys[rng.Next(decoys.Count)] : LockPickId;
            beforePrevious = previous;
            previous = pick;
            Current = pick;
            RoundOpen = true;
            return pick;
        }

        string Draw()
        {
            return rng.Next(2) == 0 ? LockPickId : decoys[rng.Next(decoys.Count)];
        }

        /// <summary>Scores an answer to the open round; false (and no change) when no round is open.</summary>
        public bool Answer(bool saidLockPick)
        {
            if (!RoundOpen) return false;
            RoundOpen = false;
            bool right = saidLockPick == (Current == LockPickId);
            Rounds++;
            if (right)
            {
                Correct++;
                Streak++;
                if (Streak > BestStreak) BestStreak = Streak;
            }
            else Streak = 0;
            LastCorrect = right;
            return right;
        }

        public void Reset()
        {
            Rounds = Correct = Streak = BestStreak = 0;
            LastCorrect = null;
            RoundOpen = false;
            Current = "";
            previous = beforePrevious = "";
        }

        /// <summary>"Right: that was the lock pick." / "Wrong: that was a loud door bang."</summary>
        public string Feedback()
        {
            if (!LastCorrect.HasValue) return "";
            return (LastCorrect.Value ? "Right: " : "Wrong: ") + "that was " + Describe(Current) + ".";
        }

        /// <summary>"Rounds 12  ·  right 10 (83%)  ·  streak 4  ·  best 6".</summary>
        public string ScoreLine()
        {
            return "Rounds " + Rounds + "  ·  right " + Correct + " (" + Accuracy + "%)  ·  streak " + Streak + "  ·  best " + BestStreak;
        }

        /// <summary>The name of a sound for the player: the lock pick is explained, the others are spelt out from the table's name.</summary>
        public static string Describe(string id)
        {
            if (id == LockPickId) return "the lock pick (the door knob rattle Lucas makes at your locked door)";
            return "a " + Humanize(id);
        }

        /// <summary>"LoudDoorBang" becomes "loud door bang", "ItemPickUp2" "item pick up 2", "SlamOpenDoor2" "slam open door 2", "DoorKnobSFX" "door knob".</summary>
        public static string Humanize(string id)
        {
            if (string.IsNullOrEmpty(id)) return "sound";
            if (id.EndsWith("SFX", StringComparison.Ordinal) && id.Length > 3) id = id.Substring(0, id.Length - 3);
            var sb = new StringBuilder();
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool upper = char.IsUpper(c);
                bool digit = char.IsDigit(c);
                bool prevDigit = i > 0 && char.IsDigit(id[i - 1]);
                if (i > 0 && (upper || (digit && !prevDigit))) sb.Append(' ');
                sb.Append(char.ToLower(c, CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
