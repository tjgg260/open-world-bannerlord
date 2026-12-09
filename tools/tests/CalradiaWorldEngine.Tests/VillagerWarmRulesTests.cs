using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-159 B1, road_traffic: a new game's villager parties, sent within six hours or started part-way to market.</summary>
    public class VillagerWarmRulesTests
    {
        private static readonly string[] Villages = Enumerable.Range(1, 200).Select(i => $"village_V{i}_{i % 7}").ToArray();

        [Fact]
        public void Every_departure_is_within_the_first_six_hours()
        {
            Assert.All(Villages, v => Assert.InRange(VillagerWarmRules.LeaveHour(v), 0f, VillagerWarmRules.Hours - 1e-4f));
        }

        [Fact]
        public void The_departures_are_spread_not_bunched()
        {
            var hours = Villages.Select(v => (int)VillagerWarmRules.LeaveHour(v)).ToList();
            for (int h = 0; h < 6; h++) Assert.InRange(hours.Count(x => x == h), 15, 55);   // about 33 an hour of 200
        }

        [Fact]
        public void About_half_start_on_the_road()
        {
            Assert.InRange(Villages.Count(VillagerWarmRules.StartsOnTheRoad), 75, 125);
        }

        [Fact]
        public void The_same_village_opens_the_same_way_every_time()
        {
            Assert.Equal(VillagerWarmRules.LeaveHour("village_V1_1"), VillagerWarmRules.LeaveHour("village_V1_1"));
            Assert.Equal(VillagerWarmRules.StartsOnTheRoad("village_V1_1"), VillagerWarmRules.StartsOnTheRoad("village_V1_1"));
            Assert.Equal(VillagerWarmRules.Fraction("village_V1_1", 2), VillagerWarmRules.Fraction("village_V1_1", 2));
        }

        [Fact]
        public void A_party_on_the_road_starts_between_a_fifth_and_four_fifths_of_its_way_and_each_try_differs()
        {
            Assert.All(Villages, v => Assert.InRange(VillagerWarmRules.Fraction(v, 0), VillagerWarmRules.MidFrom, VillagerWarmRules.MidTo));
            Assert.True(Villages.Count(v => VillagerWarmRules.Fraction(v, 0) != VillagerWarmRules.Fraction(v, 1)) > 190);
        }

        [Fact]
        public void One_on_the_road_is_due_at_once_one_leaving_its_village_at_its_hour()
        {
            string road = Villages.First(VillagerWarmRules.StartsOnTheRoad);
            string home = Villages.First(v => !VillagerWarmRules.StartsOnTheRoad(v) && VillagerWarmRules.LeaveHour(v) > 1f);
            Assert.True(VillagerWarmRules.Due(road, 0));
            Assert.False(VillagerWarmRules.Due(home, 0));
            Assert.True(VillagerWarmRules.Due(home, VillagerWarmRules.LeaveHour(home)));
            Assert.True(VillagerWarmRules.Due(home, 6));
        }

        [Theory]
        [InlineData(999f, false)]
        [InlineData(1000f, true)]
        [InlineData(4000f, true)]
        public void Never_placed_in_the_players_sight(float metres, bool ok) => Assert.Equal(ok, VillagerWarmRules.OutOfSight(metres));

        [Fact]
        public void The_point_along_a_road_walks_its_length()
        {
            float[] xs = { 0, 100, 100 }, ys = { 0, 0, 300 };   // 400 m: 100 east, then 300 north
            Assert.True(VillagerWarmRules.PointAlong(xs, ys, 0.125f, out float x, out float y));
            Assert.Equal(50f, x, 3); Assert.Equal(0f, y, 3);
            VillagerWarmRules.PointAlong(xs, ys, 0.5f, out x, out y);
            Assert.Equal(100f, x, 3); Assert.Equal(100f, y, 3);
            VillagerWarmRules.PointAlong(xs, ys, 1f, out x, out y);
            Assert.Equal(100f, x, 3); Assert.Equal(300f, y, 3);
            VillagerWarmRules.PointAlong(xs, ys, -2f, out x, out y);   // clamped to the start
            Assert.Equal(0f, x, 3); Assert.Equal(0f, y, 3);
        }

        [Fact]
        public void No_point_on_an_empty_road_one_point_is_itself()
        {
            Assert.False(VillagerWarmRules.PointAlong(new float[0], new float[0], 0.5f, out _, out _));
            Assert.True(VillagerWarmRules.PointAlong(new[] { 7f }, new[] { 9f }, 0.5f, out float x, out float y));
            Assert.Equal(7f, x); Assert.Equal(9f, y);
        }
    }
}
