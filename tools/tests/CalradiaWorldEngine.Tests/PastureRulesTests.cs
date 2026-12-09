using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-121 week 5, P2 (SARGOT_PEOPLE.md): which pasture furlong a village's flock grazes on a day, and how many flocks may be out.</summary>
    public class PastureRulesTests
    {
        [Fact]
        public void Caps_ThreeFlocksOfSixSheepIsTwentyOneAgents()
        {
            Assert.Equal(3, PastureRules.FlocksNear);
            Assert.Equal(6, PastureRules.SheepPer);
            Assert.Equal(21, PastureRules.FlocksNear * (1 + PastureRules.SheepPer));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(2, true)]
        [InlineData(3, false)]
        [InlineData(9, false)]
        public void MayStart_OnlyUnderTheCap(int live, bool expected)
        {
            Assert.Equal(expected, PastureRules.MayStart(live));
        }

        [Fact]
        public void Pick_NothingNear_IsMinusOne()
        {
            Assert.Equal(-1, PastureRules.Pick(null, 3, 0));
            Assert.Equal(-1, PastureRules.Pick(new float[0], 0, 0));
            Assert.Equal(-1, PastureRules.Pick(new[] { 901f, 5000f }, 2, 7));
            Assert.Equal(-1, PastureRules.Pick(new[] { float.NaN, -1f }, 2, 7));
        }

        [Fact]
        public void Pick_OneFurlong_IsAlwaysThatOne()
        {
            for (int day = -3; day < 40; day++) Assert.Equal(0, PastureRules.Pick(new[] { 300f }, 1, day));
        }

        [Fact]
        public void Pick_TheNearestThreeTurnByDay_NearestFirst()
        {
            float[] m = { 700f, 120f, 450f, 260f, 880f };   // by distance: index 1 (120), 3 (260), 2 (450), then 0, 4
            Assert.Equal(1, PastureRules.Pick(m, 5, 0));
            Assert.Equal(3, PastureRules.Pick(m, 5, 1));
            Assert.Equal(2, PastureRules.Pick(m, 5, 2));
            Assert.Equal(1, PastureRules.Pick(m, 5, 3));   // the rotation wraps at three, so the far ones (0 and 4) are never used
            Assert.Equal(3, PastureRules.Pick(m, 5, 4));
        }

        [Fact]
        public void Pick_TwoNear_RotatesBetweenTwo_AndSkipsTheTooFar()
        {
            float[] m = { 400f, 2000f, 100f };
            Assert.Equal(2, PastureRules.Pick(m, 3, 0));
            Assert.Equal(0, PastureRules.Pick(m, 3, 1));
            Assert.Equal(2, PastureRules.Pick(m, 3, 2));
        }

        [Fact]
        public void Pick_TiesGoToTheLowerIndex_AndTheSameTableAlwaysGivesTheSameAnswer()
        {
            float[] m = { 200f, 200f, 200f, 200f };
            Assert.Equal(0, PastureRules.Pick(m, 4, 0));
            Assert.Equal(1, PastureRules.Pick(m, 4, 1));
            Assert.Equal(2, PastureRules.Pick(m, 4, 2));
            for (int day = 0; day < 10; day++) Assert.Equal(PastureRules.Pick(m, 4, day), PastureRules.Pick(m, 4, day));
        }

        [Fact]
        public void Pick_NegativeDays_StayInRange()
        {
            float[] m = { 100f, 200f, 300f };
            var seen = new HashSet<int>();
            for (int day = -9; day <= 0; day++) { int p = PastureRules.Pick(m, 3, day); Assert.InRange(p, 0, 2); seen.Add(p); }
            Assert.Equal(3, seen.Count);
        }

        [Fact]
        public void Pick_TheBoundary_NineHundredMetresStillCounts()
        {
            Assert.Equal(0, PastureRules.Pick(new[] { PastureRules.MaxMetres }, 1, 0));
            Assert.Equal(-1, PastureRules.Pick(new[] { PastureRules.MaxMetres + 0.5f }, 1, 0));
        }

        [Fact]
        public void Pick_CountPastTheArray_IsClamped()
        {
            Assert.Equal(1, PastureRules.Pick(new[] { 500f, 100f }, 99, 0));
        }

        [Fact]
        public void PickRank_the_same_answers_as_Pick_and_the_seasons_far_and_near()
        {
            // R-145 pasture_flocks_seasons: Pick is PickRank of the day's rank, bit for bit; summer the farthest kept, winter the nearest
            var m = new[] { 700f, 120f, 2000f, 450f, 300f, float.NaN };
            for (int day = -5; day < 20; day++)
            {
                int kept = PastureRules.Kept(m, m.Length);
                Assert.Equal(PastureRules.Pick(m, m.Length, day), PastureRules.PickRank(m, m.Length, ((day % kept) + kept) % kept));
            }
            Assert.Equal(3, PastureRules.Kept(m, m.Length));
            Assert.Equal(3, PastureRules.PickRank(m, m.Length, CalradiaWorldEngine.Gameplay.Wildlife.LivestockRules.PastureRank(1, 3, 0)));   // summer: 450 m
            Assert.Equal(1, PastureRules.PickRank(m, m.Length, CalradiaWorldEngine.Gameplay.Wildlife.LivestockRules.PastureRank(3, 3, 2)));   // winter: 120 m
            Assert.Equal(3, PastureRules.PickRank(m, m.Length, 99));
            Assert.Equal(-1, PastureRules.PickRank(new[] { 5000f }, 1, 0));
            Assert.Equal(0, PastureRules.Kept(null, 3));
        }
    }
}
