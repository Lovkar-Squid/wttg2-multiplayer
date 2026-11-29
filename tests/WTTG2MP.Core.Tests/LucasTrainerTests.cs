using System.Collections.Generic;
using System.Linq;
using WTTG2MP.Core.Assistant;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The Assistant's Lucas trainer (0.14.1): the quiz, the score and the names.</summary>
    public class LucasTrainerTests
    {
        static List<string> All()
        {
            var l = new List<string> { LucasTrainer.LockPickId };
            l.AddRange(LucasTrainer.DecoyIds);
            return l;
        }

        [Fact]
        public void The_quiz_needs_the_lock_pick_and_two_other_sounds()
        {
            Assert.True(new LucasTrainer(All(), 1).Ready);
            Assert.False(new LucasTrainer(LucasTrainer.DecoyIds, 1).Ready); // the game's lock pick sound was not found
            Assert.False(new LucasTrainer(new[] { LucasTrainer.LockPickId, "LoudDoorBang" }, 1).Ready);
            Assert.True(new LucasTrainer(new[] { LucasTrainer.LockPickId, "LoudDoorBang", "MouseClick" }, 1).Ready);
            Assert.False(new LucasTrainer(null, 1).Ready);
            Assert.False(new LucasTrainer(new[] { "SomethingElse" }, 1).Ready);
            Assert.Null(new LucasTrainer(null, 1).NextRound());
        }

        [Fact]
        public void Only_sounds_the_game_has_are_ever_picked()
        {
            var have = new[] { LucasTrainer.LockPickId, "LoudDoorBang", "MouseClick" };
            var t = new LucasTrainer(have, 5);
            for (int i = 0; i < 200; i++)
            {
                string s = t.NextRound();
                Assert.Contains(s, have);
                t.Answer(false);
            }
        }

        [Fact]
        public void About_half_of_the_rounds_are_the_lock_pick_and_the_decoys_all_turn_up()
        {
            var t = new LucasTrainer(All(), 42);
            var seen = new HashSet<string>();
            int pick = 0;
            for (int i = 0; i < 600; i++)
            {
                string s = t.NextRound();
                seen.Add(s);
                if (s == LucasTrainer.LockPickId) pick++;
                t.Answer(true);
            }
            Assert.InRange(pick, 220, 380);
            Assert.Equal(LucasTrainer.DecoyIds.Length + 1, seen.Count);
        }

        [Fact]
        public void The_same_sound_never_comes_three_rounds_in_a_row()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var t = new LucasTrainer(new[] { LucasTrainer.LockPickId, "LoudDoorBang", "MouseClick" }, seed);
                var drawn = new List<string>();
                for (int i = 0; i < 300; i++)
                {
                    drawn.Add(t.NextRound());
                    t.Answer(false);
                }
                for (int i = 2; i < drawn.Count; i++)
                    Assert.False(drawn[i] == drawn[i - 1] && drawn[i] == drawn[i - 2], "seed " + seed + " round " + i);
            }
        }

        [Fact]
        public void The_same_seed_plays_the_same_sounds()
        {
            var a = new LucasTrainer(All(), 7);
            var b = new LucasTrainer(All(), 7);
            for (int i = 0; i < 30; i++)
            {
                Assert.Equal(a.NextRound(), b.NextRound());
                a.Answer(true);
                b.Answer(true);
            }
        }

        [Fact]
        public void An_answer_is_scored_against_the_sound_that_was_played()
        {
            var t = new LucasTrainer(All(), 3);
            int right = 0, rounds = 0;
            for (int i = 0; i < 100; i++)
            {
                string s = t.NextRound();
                bool lockPick = s == LucasTrainer.LockPickId;
                bool said = i % 3 == 0 ? !lockPick : lockPick; // every third answer is wrong
                bool ok = t.Answer(said);
                Assert.Equal(said == lockPick, ok);
                rounds++;
                if (ok) right++;
            }
            Assert.Equal(rounds, t.Rounds);
            Assert.Equal(right, t.Correct);
            Assert.Equal((int)System.Math.Round(100.0 * right / rounds), t.Accuracy);
        }

        [Fact]
        public void The_streak_counts_and_breaks_and_the_best_is_kept()
        {
            var t = new LucasTrainer(All(), 9);
            bool[] correct = { true, true, true, false, true, true };
            foreach (bool want in correct)
            {
                string s = t.NextRound();
                bool lockPick = s == LucasTrainer.LockPickId;
                t.Answer(want ? lockPick : !lockPick);
            }
            Assert.Equal(2, t.Streak);
            Assert.Equal(3, t.BestStreak);
            Assert.Equal(5, t.Correct);
            Assert.Equal(6, t.Rounds);
        }

        [Fact]
        public void Answering_twice_or_before_a_sound_changes_nothing()
        {
            var t = new LucasTrainer(All(), 11);
            Assert.False(t.Answer(true));
            Assert.Equal(0, t.Rounds);
            t.NextRound();
            t.Answer(true);
            Assert.False(t.Answer(false));
            Assert.Equal(1, t.Rounds);
        }

        [Fact]
        public void A_new_round_replaces_an_unanswered_one_without_scoring_it()
        {
            var t = new LucasTrainer(All(), 13);
            t.NextRound();
            t.NextRound();
            Assert.Equal(0, t.Rounds);
            Assert.True(t.RoundOpen);
        }

        [Fact]
        public void Reset_clears_the_score()
        {
            var t = new LucasTrainer(All(), 15);
            t.NextRound();
            t.Answer(true);
            t.Reset();
            Assert.Equal(0, t.Rounds);
            Assert.Equal(0, t.BestStreak);
            Assert.False(t.RoundOpen);
            Assert.Null(t.LastCorrect);
            Assert.Equal("", t.Feedback());
            Assert.Equal("Rounds 0  ·  right 0 (0%)  ·  streak 0  ·  best 0", t.ScoreLine());
        }

        [Fact]
        public void The_feedback_names_the_sound_and_explains_the_lock_pick()
        {
            var t = new LucasTrainer(new[] { LucasTrainer.LockPickId, "LoudDoorBang", "MouseClick" }, 17);
            for (int i = 0; i < 40; i++)
            {
                string s = t.NextRound();
                t.Answer(true);
                string f = t.Feedback();
                if (s == LucasTrainer.LockPickId) Assert.Equal("Right: that was the lock pick (the door knob rattle Lucas makes at your locked door).", f);
                else Assert.StartsWith("Wrong: that was a ", f);
            }
        }

        [Theory]
        [InlineData("LoudDoorBang", "loud door bang")]
        [InlineData("ItemPickUp2", "item pick up 2")]
        [InlineData("SlamOpenDoor2", "slam open door 2")]
        [InlineData("DoorKnobSFX", "door knob")]
        [InlineData("MouseClick", "mouse click")]
        [InlineData("", "sound")]
        [InlineData(null, "sound")]
        public void Table_names_are_spelt_out(string id, string text)
        {
            Assert.Equal(text, LucasTrainer.Humanize(id));
        }

        [Fact]
        public void Every_decoy_is_a_distinct_name_and_none_is_the_lock_pick()
        {
            Assert.Equal(LucasTrainer.DecoyIds.Length, LucasTrainer.DecoyIds.Distinct().Count());
            Assert.DoesNotContain(LucasTrainer.LockPickId, LucasTrainer.DecoyIds);
        }
    }
}
