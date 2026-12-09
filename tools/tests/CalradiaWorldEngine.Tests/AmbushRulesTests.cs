using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// ambush_parties (R-59, LOOT_AND_AMBUSH.md section 2) by level: who may lie in wait and who may be waited for (Logic/AmbushRules), and the
    /// road site's gate and score (AmbushPlan.SiteQualifies / IsDefile / SiteScore, moved out of AmbushSites with the same numbers).
    /// </summary>
    public class AmbushRulesTests
    {
        private static Who Band(int men = 8) => new Who { Kind = PartyKind.Bandit, Men = men };
        private static Who Lord(int men = 40, int calculating = 1) => new Who { Kind = PartyKind.Lord, Men = men, Calculating = calculating };
        private static Who Caravan() => new Who { Kind = PartyKind.Caravan, Men = 12 };

        // ---------------------------------------------------------------- who lies in wait

        [Fact]
        public void LevelZeroLetsNoOneLieInWaitOrBeWaitedFor()
        {
            Assert.False(AmbushRules.CanLieInWait(0, Band()));
            Assert.False(AmbushRules.CanBeQuarry(0, Caravan()));
        }

        [Fact]
        public void LevelOneBanditBandsLieInWaitOfAtLeastFourMen()
        {
            Assert.True(AmbushRules.CanLieInWait(1, Band(4)));
            Assert.False(AmbushRules.CanLieInWait(1, Band(3)));
            Assert.False(AmbushRules.CanLieInWait(1, new Who { Kind = PartyKind.BanditBoss, Men = 30 }));
            Assert.False(AmbushRules.CanLieInWait(1, new Who { Kind = PartyKind.Caravan, Men = 30 }));
            Assert.False(AmbushRules.CanLieInWait(1, new Who { Kind = PartyKind.Other, Men = 30 }));
        }

        [Fact]
        public void ABandAnotherSystemHoldsOrIsBusyOrOnAQuestOrInAnArmyDoesNotLieInWait()
        {
            Who w = Band();
            w.Held = true; Assert.False(AmbushRules.CanLieInWait(2, w));
            w = Band(); w.Busy = true; Assert.False(AmbushRules.CanLieInWait(2, w));
            w = Band(); w.OnQuest = true; Assert.False(AmbushRules.CanLieInWait(2, w));
            w = Band(); w.InArmy = true; Assert.False(AmbushRules.CanLieInWait(2, w));
        }

        [Fact]
        public void LevelOneNeverLetsALordLieInWait() => Assert.False(AmbushRules.CanLieInWait(1, Lord()));

        [Fact]
        public void LevelTwoLetsACalculatingLordWithAHostLieInWait()
        {
            Assert.True(AmbushRules.CanLieInWait(2, Lord(20, 1)));
            Assert.False(AmbushRules.CanLieInWait(2, Lord(19, 1)));   // too few men
            Assert.False(AmbushRules.CanLieInWait(2, Lord(40, 0)));   // not Calculating
            Assert.False(AmbushRules.CanLieInWait(2, Lord(40, -1)));  // an honourable man
            Who w = Lord(); w.Besieging = true; Assert.False(AmbushRules.CanLieInWait(2, w));
            w = Lord(); w.InArmy = true; Assert.False(AmbushRules.CanLieInWait(2, w));
            w = Lord(); w.Held = true; Assert.False(AmbushRules.CanLieInWait(2, w));
        }

        [Fact]
        public void LevelTwoStillLetsBanditsLieInWait() => Assert.True(AmbushRules.CanLieInWait(2, Band()));

        // ---------------------------------------------------------------- who is waited for

        [Fact]
        public void CaravansAndVillagersAreQuarriesAtEveryLevelWhetherOrNotAnotherSystemHoldsThem()
        {
            foreach (int level in new[] { 1, 2 })
            {
                Assert.True(AmbushRules.CanBeQuarry(level, Caravan()));
                Assert.True(AmbushRules.CanBeQuarry(level, new Who { Kind = PartyKind.Villager, Men = 6 }));
                Who held = Caravan(); held.Held = true;
                Assert.True(AmbushRules.CanBeQuarry(level, held));   // (as the 0.1 rule: only battle, a settlement, the sea, no destination, a rest or a plan rule a caravan out)
                Who busy = Caravan(); busy.Busy = true;
                Assert.False(AmbushRules.CanBeQuarry(level, busy));
            }
        }

        [Fact]
        public void BanditsAndOthersAreNeverQuarries()
        {
            Assert.False(AmbushRules.CanBeQuarry(2, Band()));
            Assert.False(AmbushRules.CanBeQuarry(2, new Who { Kind = PartyKind.Other, Men = 30 }));
        }

        [Fact]
        public void AnEnemyLordsHostIsAQuarryOnlyAtLevelTwoOnTheMove()
        {
            Assert.False(AmbushRules.CanBeQuarry(1, Lord(40, 0)));
            Assert.True(AmbushRules.CanBeQuarry(2, Lord(40, 0)));
            Assert.True(AmbushRules.CanBeQuarry(2, Lord(10, 0)));
            Assert.False(AmbushRules.CanBeQuarry(2, Lord(9, 0)));
            Who w = Lord(); w.InArmy = true; Assert.False(AmbushRules.CanBeQuarry(2, w));
            w = Lord(); w.Besieging = true; Assert.False(AmbushRules.CanBeQuarry(2, w));
            w = Lord(); w.Held = true; Assert.False(AmbushRules.CanBeQuarry(2, w));   // a held host is not on the move
            w = Lord(); w.Busy = true; Assert.False(AmbushRules.CanBeQuarry(2, w));
        }

        [Fact]
        public void TwoLordsAtMostLieInWaitAtOnce()
        {
            Assert.True(AmbushRules.LordSlotFree(0));
            Assert.True(AmbushRules.LordSlotFree(1));
            Assert.False(AmbushRules.LordSlotFree(2));
            Assert.False(AmbushRules.LordSlotFree(5));
        }

        // ---------------------------------------------------------------- the road site

        [Theory]
        [InlineData(3f, 0f, true)]
        [InlineData(2.99f, 34.9f, false)]
        [InlineData(0f, 35f, true)]
        [InlineData(10f, 60f, true)]
        [InlineData(0f, 0f, false)]
        public void ASiteNeedsABankOfThreeMetresOrABendOfThirtyFiveDegrees(float relief, float bend, bool qualifies) => Assert.Equal(qualifies, AmbushPlan.SiteQualifies(relief, bend));

        [Fact]
        public void ADefileNeedsAThreeMetreBankOnTheOtherSideToo()
        {
            Assert.True(AmbushPlan.IsDefile(3f));
            Assert.False(AmbushPlan.IsDefile(2.9f));
        }

        [Fact]
        public void TheScoreIsTheBankTheBendTheMainRoadAndTheDefileEachCapped()
        {
            Assert.Equal(25f, AmbushPlan.SiteScore(20f, 100f, 2, true), 3);        // 15 + 6 + 1 + 3
            Assert.Equal(4f, AmbushPlan.SiteScore(3f, 0f, 3, false), 3);          // 3 + 0 + 1 (a tier 3 road counts as a main road too: tier >= 2)
            Assert.Equal(3f, AmbushPlan.SiteScore(3f, 0f, 1, false), 3);          // tier 1: no extra point
            Assert.Equal(2f + 1f / 3f, AmbushPlan.SiteScore(0f, 35f, 1, false), 3);
            Assert.True(AmbushPlan.SiteScore(8f, 0f, 1, true) > AmbushPlan.SiteScore(8f, 0f, 1, false));
        }
    }
}
