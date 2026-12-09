using System;
using CalradiaWorldEngine.Gameplay.Audio;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>action_sounds (D108): the ambush's shouters and the brawl crowd's roars.</summary>
    public class ActionSoundRulesTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(3, 3)]
        [InlineData(12, 3)]
        [InlineData(-1, 0)]
        public void An_ambush_shouts_with_up_to_three_men(int men, int shouters) =>
            Assert.Equal(shouters, ActionSoundRules.Shouters(men));

        [Fact]
        public void The_crowd_roars_every_five_to_nine_seconds()
        {
            var r = new Random(1);
            for (int i = 0; i < 500; i++)
            {
                float g = ActionSoundRules.CrowdGap(r);
                Assert.InRange(g, ActionSoundRules.CrowdGapMin, ActionSoundRules.CrowdGapMax);
            }
        }

        [Fact]
        public void The_ring_clears_with_a_medium_cheer_and_a_winner_gets_the_big_one()
        {
            Assert.Equal(CrowdRoar.Medium, ActionSoundRules.Roar(0, true, false, false));
            Assert.Equal(CrowdRoar.Big, ActionSoundRules.Roar(5, false, true, true));
            // Broken up by the watch: the room falls quiet.
            Assert.Equal(CrowdRoar.None, ActionSoundRules.Roar(5, false, true, false));
        }

        [Fact]
        public void While_it_lasts_small_and_medium_by_turns_then_quiet_past_the_cap()
        {
            Assert.Equal(CrowdRoar.Small, ActionSoundRules.Roar(0, false, false, false));
            Assert.Equal(CrowdRoar.Medium, ActionSoundRules.Roar(1, false, false, false));
            Assert.Equal(CrowdRoar.Small, ActionSoundRules.Roar(2, false, false, false));
            Assert.Equal(CrowdRoar.None, ActionSoundRules.Roar(ActionSoundRules.MaxCrowdRoars, false, false, false));
            // The end still roars after the cap.
            Assert.Equal(CrowdRoar.Big, ActionSoundRules.Roar(ActionSoundRules.MaxCrowdRoars + 3, false, true, true));
        }
    }
}
