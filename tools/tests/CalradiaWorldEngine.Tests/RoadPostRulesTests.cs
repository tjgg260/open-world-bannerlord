using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.RoadPostRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-156 4c road_post_talk: the toll's free passage and talk, the relay post's fresh horses.</summary>
    public class RoadPostRulesTests
    {
        [Fact]
        public void A_man_of_the_owners_realm_rides_in_its_service()
        {
            Assert.True(InService("vlandia", "vlandia"));
            Assert.False(InService("empire_w", "vlandia"));
            Assert.False(InService(null, "vlandia"));
            Assert.False(InService("", ""));
        }

        [Theory]
        [InlineData(0, 0.05f)]
        [InlineData(50, 0.15f)]
        [InlineData(150, 0.35f)]
        [InlineData(300, 0.6f)]
        [InlineData(-5, 0.05f)]
        public void Charm_raises_the_chance_to_talk_past(int charm, float chance)
        {
            Assert.Equal(chance, TalkChance(charm), 4);
        }

        [Fact]
        public void Asking_again_the_same_day_changes_nothing()
        {
            for (int day = 0; day < 50; day++)
                Assert.Equal(TalksPast(80, "ob_toll_1", day), TalksPast(80, "ob_toll_1", day));
        }

        [Fact]
        public void The_roll_differs_by_day_and_toll_and_spreads_over_the_range()
        {
            int under = 0, n = 2000;
            for (int day = 0; day < n; day++)
            {
                float r = DayRoll("ob_toll_9", day);
                Assert.InRange(r, 0f, 1f);
                if (r < 0.35f) under++;
            }
            Assert.InRange(under / (float)n, 0.31f, 0.39f);           // a fair roll: Charm 150 talks past about 35 % of days
            Assert.NotEqual(DayRoll("ob_toll_1", 7), DayRoll("ob_toll_9", 7));
        }

        [Theory]
        [InlineData(10, 2, 6)]      // the pen holds six
        [InlineData(5, 2, 3)]
        [InlineData(4, 9, 0)]       // spares enough: nothing to sell
        [InlineData(0, 0, 0)]
        public void Remounts_are_the_riders_beyond_the_spares_up_to_the_pen(int riders, int spare, int sold)
        {
            Assert.Equal(sold, Remounts(riders, spare));
        }

        [Fact]
        public void The_road_charges_over_the_horses_value()
        {
            Assert.Equal(0, RemountPrice(0, 200));
            Assert.Equal(720, RemountPrice(3, 200));       // 3 x 200 x 1.2
            Assert.Equal(2, RemountPrice(1, 1));           // never under a denar a horse, rounded up
        }

        [Fact]
        public void Changing_blown_horses_costs_by_the_rider_and_nothing_when_rested()
        {
            Assert.Equal(40, ChangePrice(20, true));
            Assert.Equal(2, ChangePrice(0, true));
            Assert.Equal(0, ChangePrice(20, false));
        }
    }
}
