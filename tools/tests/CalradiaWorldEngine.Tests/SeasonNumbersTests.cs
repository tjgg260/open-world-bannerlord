using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The campaign's and the engine's season numbers (R-97): SeasonDirector asks the engine for WorldClock.NativeSeason of the
    /// campaign's season, so a wrong entry here puts the world a season off (snow in autumn). Campaign 0 spring, 1 summer,
    /// 2 autumn, 3 winter; engine 0 summer, 1 autumn, 2 winter, 3 spring (its table 0xB2E810 = {3, 0, 1, 2}).
    /// </summary>
    public class SeasonNumbersTests
    {
        [Theory]
        [InlineData(0, 3)]   // spring
        [InlineData(1, 0)]   // summer
        [InlineData(2, 1)]   // autumn
        [InlineData(3, 2)]   // winter
        public void NativeSeason_maps_the_four_campaign_seasons(int managed, int native)
        {
            Assert.Equal(native, SeasonNumbers.NativeSeason(managed));
        }

        [Theory]
        [InlineData(3, 0)]
        [InlineData(0, 1)]
        [InlineData(1, 2)]
        [InlineData(2, 3)]
        public void ManagedSeason_maps_the_four_engine_seasons(int native, int managed)
        {
            Assert.Equal(managed, SeasonNumbers.ManagedSeason(native));
        }

        [Fact]
        public void Round_trips_both_ways()
        {
            for (int s = 0; s < 4; s++)
            {
                Assert.Equal(s, SeasonNumbers.ManagedSeason(SeasonNumbers.NativeSeason(s)));
                Assert.Equal(s, SeasonNumbers.NativeSeason(SeasonNumbers.ManagedSeason(s)));
            }
        }

        [Fact]
        public void Every_season_is_reached_once()
        {
            var seen = new bool[4];
            for (int s = 0; s < 4; s++) seen[SeasonNumbers.NativeSeason(s)] = true;
            Assert.All(seen, b => Assert.True(b));
        }

        [Theory]
        [InlineData(-1, 3)]
        [InlineData(-4, 0)]
        [InlineData(-5, 3)]
        [InlineData(4, 0)]
        [InlineData(7, 3)]
        [InlineData(401, 1)]
        [InlineData(int.MaxValue, 3)]   // 2147483647 % 4 = 3
        [InlineData(int.MinValue, 0)]   // -2147483648 % 4 = 0
        public void Negatives_and_values_past_three_wrap(int any, int wrapped)
        {
            Assert.Equal(SeasonNumbers.NativeSeason(wrapped), SeasonNumbers.NativeSeason(any));
            Assert.Equal(SeasonNumbers.ManagedSeason(wrapped), SeasonNumbers.ManagedSeason(any));
        }

        [Fact]
        public void WorldClock_table_unchanged()
        {
            // The table WorldClock.NativeSeason held before it delegated here (WorldClock itself has game types and is not compiled in).
            int[] before = { 3, 0, 1, 2 };
            for (int m = -8; m < 12; m++) Assert.Equal(before[((m % 4) + 4) % 4], SeasonNumbers.NativeSeason(m));
        }
    }
}
