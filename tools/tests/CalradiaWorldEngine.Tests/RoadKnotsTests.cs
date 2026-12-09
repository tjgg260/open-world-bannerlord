using System;
using CalradiaWorldEngine.Gameplay.Roads;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125, roads_move: a village party in knots on the road (RoadKnots).</summary>
    public class RoadKnotsTests
    {
        [Theory]
        [InlineData(1, 1)]
        [InlineData(11, 1)]
        [InlineData(12, 3)]
        [InlineData(22, 4)]
        [InlineData(26, 4)]
        [InlineData(33, 5)]
        [InlineData(80, 5)]
        public void A_small_party_is_one_clump_and_a_big_one_up_to_five(int people, int knots) => Assert.Equal(knots, RoadKnots.Count(people));

        [Fact]
        public void A_party_of_a_hundred_or_fewer_stays_within_200_m_and_in_order()
        {
            for (int n = 1; n <= 100; n++)
            {
                Assert.True(RoadKnots.Length(n) <= RoadKnots.MaxLength + 1f, $"{n} people: {RoadKnots.Length(n):F0} m");
                float last = -1f;
                int knot = 0;
                for (int i = 0; i < n; i++)
                {
                    float back = RoadKnots.Back(i, n, 0f);
                    Assert.True(back >= last - 0.01f, $"{n} people: the {i}th is ahead of the one before");
                    Assert.True(back <= RoadKnots.Length(n) + 0.01f);
                    Assert.True(RoadKnots.Of(i, n) >= knot);
                    knot = RoadKnots.Of(i, n);
                    last = back;
                }
                Assert.Equal(RoadKnots.Count(n) - 1, knot);
            }
        }

        [Fact]
        public void There_is_a_gap_between_knots()
        {
            foreach (int n in new[] { 12, 26, 33, 60 })
            {
                float gap = RoadKnots.Pitch(n) - RoadKnots.KnotLength(n);
                Assert.True(gap >= RoadKnots.MinGap - 0.01f && gap <= RoadKnots.MaxGap + 0.01f, $"{n}: {gap:F0} m");
            }
        }

        [Fact]
        public void Under_twelve_it_is_the_old_file()
        {
            for (int i = 0; i < 11; i++) Assert.Equal((i / 2) * 2.6f + 0.25f, RoadKnots.Back(i, 11, 0.25f), 3);
        }

        // ---- D059: the column keeps to the road's width

        [Theory]
        [InlineData(1, 2.4f, 4, 3)]   // riders on a main road: three abreast
        [InlineData(2, 2.4f, 4, 2)]   // on a road: two
        [InlineData(3, 2.4f, 4, 1)]   // on a track: single file
        [InlineData(1, 1.3f, 4, 4)]   // men on foot
        [InlineData(2, 1.3f, 4, 3)]
        [InlineData(3, 1.3f, 4, 2)]
        [InlineData(1, 1.3f, 2, 2)]   // never more than asked
        [InlineData(0, 2.4f, 4, 1)]   // an unknown tier counts as a track
        public void Files_fit_the_road(int tier, float file, int most, int files) => Assert.Equal(files, RoadKnots.Files(tier, file, most));

        [Fact]
        public void Every_file_of_a_laid_column_stands_on_the_road_even_keeping_right()
        {
            // (the jitter in Segment is at most 0.16 m each way)
            foreach (int tier in new[] { 1, 2, 3 })
                foreach (float file in new[] { 2.4f, 1.3f })
                    for (int most = 1; most <= 6; most++)
                    {
                        int w = RoadKnots.Files(tier, file, most);
                        for (int f = 0; f < w; f++)
                            for (int k = 0; k < 2; k++)
                            {
                                float side = RoadKnots.Side(tier, (f - (w - 1) / 2f) * file + (k == 0 ? -0.16f : 0.16f), true);
                                Assert.True(Math.Abs(side) <= RoadKnots.HalfWidth(tier) - RoadKnots.EdgeMargin + 1e-4f, $"tier {tier}, file {f} of {w}: {side:F2} m");
                            }
                        Assert.True((w - 1) * file <= 2f * RoadKnots.Room(tier) + 1e-4f, $"tier {tier}: {w} files of {file} m do not fit unclamped");
                    }
        }

        [Fact]
        public void A_villager_straying_wide_is_held_on_the_road_and_keeps_right()
        {
            Assert.Equal(RoadKnots.Room(2), RoadKnots.Side(2, 1.4f, true), 3);
            Assert.Equal(-RoadKnots.Room(3), RoadKnots.Side(3, -5f, false), 3);
            Assert.Equal(0.8f, RoadKnots.Side(1, 0f, true), 3);
            Assert.Equal(0f, RoadKnots.Side(1, 0f, false), 3);
        }
    }
}
