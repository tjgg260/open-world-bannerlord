using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>news_raids (vc16 news_travels): a village raid is news from the village event, one fact a raid.</summary>
    public class RaidNewsRulesTests
    {
        [Theory]
        [InlineData(true, false, true, true, RaidNewsRules.Step.Begun)]
        [InlineData(false, true, true, true, RaidNewsRules.Step.Looted)]
        [InlineData(false, false, true, true, RaidNewsRules.Step.None)]     // back to normal, or forced for supplies: no news
        [InlineData(false, true, false, true, RaidNewsRules.Step.None)]     // no raider (a quest's or a test's reset)
        [InlineData(true, false, true, false, RaidNewsRules.Step.None)]     // switch off or no knowledge layer
        public void Which_changes_are_news(bool beingRaided, bool looted, bool hasRaider, bool on, RaidNewsRules.Step want)
        {
            Assert.Equal(want, RaidNewsRules.Of(beingRaided, looted, hasRaider, on));
        }

        [Fact]
        public void A_raid_begun_and_its_looting_are_one_fact()
        {
            long ours = RaidNewsRules.FromVillageEvent;
            Assert.True(RaidNewsRules.SameRaid(ours, true, "village_EN4_2", "village_EN4_2", 100, 106));
            Assert.False(RaidNewsRules.SameRaid(ours, true, "village_EN4_2", "village_EN4_3", 100, 106));       // another village
            Assert.False(RaidNewsRules.SameRaid(ours, true, "village_EN4_2", "village_EN4_2", 100, 100 + RaidNewsRules.SameRaidHours + 1));   // a later raid
            Assert.False(RaidNewsRules.SameRaid(-1, true, "village_EN4_2", "village_EN4_2", 100, 106));         // a log fact or a private telling
            Assert.False(RaidNewsRules.SameRaid(ours, false, "village_EN4_2", "village_EN4_2", 100, 106));      // not a raid
            Assert.False(RaidNewsRules.SameRaid(ours, true, null, null, 100, 106));
        }

        [Fact]
        public void The_text_says_what_happened_and_by_whom()
        {
            Assert.Equal("Themys is being raided by Looters", RaidNewsRules.Text("Themys", "Looters", RaidNewsRules.Step.Begun));
            Assert.Equal("Themys was raided and looted by Looters", RaidNewsRules.Text("Themys", "Looters", RaidNewsRules.Step.Looted));
            Assert.Equal("Themys was raided and looted by raiders", RaidNewsRules.Text("Themys", null, RaidNewsRules.Step.Looted));
        }

        [Fact]
        public void A_village_event_fact_is_not_a_log_fact()
        {
            Assert.True(RaidNewsRules.FromVillageEvent < 0);   // WorldReach.Matching links only LogId >= 0
            Assert.NotEqual(-1L, RaidNewsRules.FromVillageEvent);   // -1 is Fact's default (private tellings, WorldReach's own)
        }
    }
}
