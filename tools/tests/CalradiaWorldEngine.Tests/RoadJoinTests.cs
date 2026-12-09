using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Roads;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125, roads_move: where a trip joins and leaves a road (RoadJoin).</summary>
    public class RoadJoinTests
    {
        [Theory]
        [InlineData(200f, 100f)]    // never under 100 m
        [InlineData(300f, 100f)]
        [InlineData(900f, 300f)]
        [InlineData(1499f, 499.67f)]
        [InlineData(1500f, 1500f)]  // a long trip as before
        [InlineData(9000f, 1500f)]
        public void A_short_trip_may_walk_a_third_of_itself_to_the_road(float trip, float want) => Assert.Equal(want, RoadJoin.JoinLimit(trip), 1);

        [Fact]
        public void The_time_along_a_road_runs_from_the_join_to_each_end()
        {
            float[] cum = { 0f, 100f, 250f, 600f };
            Assert.Equal(100f, RoadJoin.StretchTime(cum, 1, true, 1f), 3);
            Assert.Equal(500f, RoadJoin.StretchTime(cum, 1, false, 1f), 3);
            Assert.Equal(500f / 1.2f, RoadJoin.StretchTime(cum, 1, false, 1.2f), 2);
            Assert.Equal(500f, RoadJoin.BetweenTime(cum, 3, 1, 1f), 3);
            Assert.Equal(0f, RoadJoin.StretchTime(cum, 0, true, 1f), 3);
        }

        [Theory]
        [InlineData(0, 9)]
        [InlineData(9, 0)]
        [InlineData(2, 7)]
        [InlineData(7, 2)]
        [InlineData(3, 3)]
        [InlineData(0, 1)]
        [InlineData(4, 5)]
        public void The_kept_points_between_two_join_in_travel_order_and_never_include_either(int i, int j)
        {
            int[] keep = { 0, 2, 3, 5, 7, 9 };
            var want = keep.Where(k => k > Math.Min(i, j) && k < Math.Max(i, j)).ToList();
            if (i > j) want.Reverse();
            int n = RoadJoin.CountBetween(keep, i, j);
            Assert.Equal(want.Count, n);
            for (int k = 0; k < n; k++) Assert.Equal(want[k], RoadJoin.Between(keep, i, j, k));
        }

        [Fact]
        public void A_join_off_a_kept_point_goes_both_ways_without_a_step_back()
        {
            int[] keep = { 0, 4, 10 };
            Assert.Equal(1, RoadJoin.CountBetween(keep, 2, 10));
            Assert.Equal(4, RoadJoin.Between(keep, 2, 10, 0));
            Assert.Equal(0, RoadJoin.CountBetween(keep, 2, 0));    // the end itself is the node's corner, not a stretch point
            Assert.Equal(1, RoadJoin.CountBetween(keep, 6, 0));    // 4
            Assert.Equal(4, RoadJoin.Between(keep, 6, 0, 0));
        }

        [Theory]
        [InlineData(100f, 100f, 1f, true)]
        [InlineData(151f, 100f, 1.5f, false)]
        [InlineData(199f, 100f, 2f, true)]
        public void The_slack_is_the_same_test_as_ever(float road, float native, float slack, bool want) => Assert.Equal(want, RoadJoin.Takes(road, native, slack));

        [Fact]
        public void A_straight_road_keeps_its_ends_and_a_bend_keeps_its_corner()
        {
            float[] xs = Enumerable.Range(0, 21).Select(k => (float)k * 10f).ToArray();
            float[] flat = new float[21];
            Assert.Equal(new[] { 0, 20 }, RoadJoin.KeepIndices(xs, flat, 12f));
            var bend = xs.Select((x, k) => k <= 10 ? 0f : (k - 10) * 10f).ToArray();
            Assert.Equal(new[] { 0, 10, 20 }, RoadJoin.KeepIndices(xs, bend, 12f));
        }

        [Fact]
        public void Every_point_of_a_wandering_road_is_within_the_tolerance_of_the_kept_line()
        {
            var r = new Random(7);
            int n = 400;
            float[] xs = new float[n], ys = new float[n];
            for (int k = 1; k < n; k++) { xs[k] = xs[k - 1] + 4f; ys[k] = ys[k - 1] + (float)(r.NextDouble() - 0.5) * 4f + (float)Math.Sin(k * 0.05) * 1.5f; }
            int[] keep = RoadJoin.KeepIndices(xs, ys, 12f);
            Assert.True(keep.Length < n / 3 && keep[0] == 0 && keep[keep.Length - 1] == n - 1);
            for (int s = 1; s < keep.Length; s++)
            {
                int a = keep[s - 1], b = keep[s];
                for (int k = a; k <= b; k++)
                {
                    float dx = xs[b] - xs[a], dy = ys[b] - ys[a], t = Math.Max(0f, Math.Min(1f, ((xs[k] - xs[a]) * dx + (ys[k] - ys[a]) * dy) / (dx * dx + dy * dy)));
                    float ex = xs[k] - xs[a] - dx * t, ey = ys[k] - ys[a] - dy * t;
                    Assert.True(ex * ex + ey * ey <= 12.01f * 12.01f);
                }
            }
        }

        [Fact]
        public void Degenerate_roads_do_not_break_the_kept_points()
        {
            Assert.Equal(new[] { 0 }, RoadJoin.KeepIndices(new[] { 5f }, new[] { 5f }, 12f));
            Assert.Equal(new[] { 0, 1 }, RoadJoin.KeepIndices(new[] { 0f, 1f }, new[] { 0f, 0f }, 12f));
            Assert.Empty(RoadJoin.KeepIndices(new float[0], new float[0], 12f));
        }
    }
}
