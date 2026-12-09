using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>camp_waits_for_column (Logic/CampTurn; shared notes roadmap/CAMP_FIGHT_PLAN.md): a bandit camp turns on the player only with most of his men beside him.</summary>
    public class CampTurnTests
    {
        [Fact]
        public void The_switch_is_off_in_the_profile() => Assert.True(BattleSettings.CampWaitsForColumn);   // 0.2 fold: ships on

        [Theory]
        [InlineData("you struck first", CampTurn.Cause.Player)]
        [InlineData("you struck first (a missile)", CampTurn.Cause.Player)]      // condition 4: an arrow or a thrown stone is his act
        [InlineData("you loosed the signal", CampTurn.Cause.Player)]
        [InlineData("test", CampTurn.Cause.Player)]
        [InlineData("test (boss)", CampTurn.Cause.Player)]
        [InlineData("the camp turned on you", CampTurn.Cause.Camp)]
        [InlineData("the sentries raised the alarm", CampTurn.Cause.Camp)]
        [InlineData("the alarm ran out", CampTurn.Cause.Camp)]
        [InlineData(null, CampTurn.Cause.Camp)]
        public void His_acts_are_his_and_the_rest_the_camps(string why, CampTurn.Cause cause) => Assert.Equal(cause, CampTurn.CauseOf(why));

        [Theory]
        // Off: native's way, at once.
        [InlineData(false, CampTurn.Cause.Camp, 0, 0, 40, CampTurn.Verdict.Turn)]
        // His own act: at once, however far his men are.
        [InlineData(true, CampTurn.Cause.Player, 0, 0, 40, CampTurn.Verdict.Turn)]
        [InlineData(true, CampTurn.Cause.Player, 0, 0, 0, CampTurn.Verdict.Turn)]
        // The camp's causes: three in four with him, or not yet in the world (they come in at his side).
        [InlineData(true, CampTurn.Cause.Camp, 29, 0, 40, CampTurn.Verdict.Hold)]
        [InlineData(true, CampTurn.Cause.Camp, 30, 0, 40, CampTurn.Verdict.Turn)]   // the 75 % edge
        [InlineData(true, CampTurn.Cause.Camp, 0, 40, 40, CampTurn.Verdict.Turn)]   // all of them reserves
        [InlineData(true, CampTurn.Cause.Camp, 10, 20, 40, CampTurn.Verdict.Turn)]
        [InlineData(true, CampTurn.Cause.Camp, 10, 19, 40, CampTurn.Verdict.Hold)]
        [InlineData(true, CampTurn.Cause.Camp, 0, 0, 34, CampTurn.Verdict.Hold)]    // the whole column stuck behind: it holds (no time cap)
        [InlineData(true, CampTurn.Cause.Camp, 2, 0, 3, CampTurn.Verdict.Hold)]     // 2 of 3 is not three in four
        [InlineData(true, CampTurn.Cause.Camp, 3, 0, 3, CampTurn.Verdict.Turn)]
        // A party of nobody is never turned on: never caught alone.
        [InlineData(true, CampTurn.Cause.Camp, 0, 0, 0, CampTurn.Verdict.Hold)]
        public void The_camp_turns_only_with_his_men_beside_him(bool on, CampTurn.Cause cause, int with, int notShown, int total, CampTurn.Verdict verdict) =>
            Assert.Equal(verdict, CampTurn.Decide(on, cause, with, notShown, total));

        [Theory]
        [InlineData(5, 16, true)]
        [InlineData(5, 15, false)]   // a third exactly is not weak
        [InlineData(40, 30, false)]
        [InlineData(0, 10, true)]
        [InlineData(3, 0, false)]    // an empty camp warns of nothing
        public void A_weak_party_is_one_under_a_third_of_the_camp(int total, int camp, bool weak) => Assert.Equal(weak, CampTurn.Weak(total, camp));

        [Fact]
        public void The_gap_is_the_man_who_would_make_it_three_in_four()
        {
            // 8 men, none in reserve: the 6th nearest decides.
            Assert.Equal(150f, CampTurn.Gap(new List<float> { 200f, 10f, 20f, 150f, 30f, 40f, 50f, 300f }, 0, 8));
            // 4 of 8 not shown: two more of the shown are needed.
            Assert.Equal(0f, CampTurn.Gap(new List<float> { 20f, 30f, 400f, 500f }, 4, 8));     // the 2nd nearest is with him
            Assert.Equal(90f, CampTurn.Gap(new List<float> { 20f, 90f, 400f, 500f }, 4, 8));
            // Enough in reserve: no gap.
            Assert.Equal(0f, CampTurn.Gap(new List<float> { 400f }, 7, 8));
            // Nobody shown and not enough in reserve: unknown.
            Assert.Equal(-1f, CampTurn.Gap(new List<float>(), 2, 8));
            Assert.Equal(-1f, CampTurn.Gap(null, 0, 8));
        }

        [Fact]
        public void The_lines_name_the_gap_the_odds_and_the_way_out()
        {
            Assert.Equal("The bandits are on their feet, watching you. Your men are still 180 m behind.", CampTurn.HoldLine(true, 180f, 40, 30));
            Assert.Equal("Your men are still 95 m behind.", CampTurn.HoldLine(false, 95f, 40, 30));
            Assert.Equal("Your men are coming up.", CampTurn.HoldLine(false, -1f, 40, 30));
            Assert.Equal("The bandits are on their feet, watching you. You are alone against about 24 of them. You can still ride out.", CampTurn.HoldLine(true, -1f, 0, 24));
            Assert.Equal("Your 5 men against about 24 of them, and your men are still 120 m behind. You can still ride out.", CampTurn.HoldLine(false, 120f, 5, 24));
            Assert.Equal("Your 5 men against about 24 of them. You can still ride out.", CampTurn.HoldLine(false, 0f, 5, 24));
        }
    }
}
