using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Roads;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-159 part A, ai_road_warmstart: the gate pairs built at the load, the reversed leg, and native's way onto and off the road.</summary>
    public class RoadWarmRulesTests
    {
        private static List<(int A, int B)> Pairs(params (int id, float x, float y)[] gates) =>
            RoadWarmRules.Pairs(gates.Select(g => g.id).ToList(), gates.Select(g => g.x).ToList(), gates.Select(g => g.y).ToList());

        [Fact]
        public void Every_unordered_pair_once_lower_id_first()
        {
            var p = Pairs((7, 0, 0), (3, 100, 0), (9, 0, 500), (1, 2000, 0));
            Assert.Equal(6, p.Count);
            Assert.All(p, t => Assert.True(t.A < t.B));
            Assert.Equal(6, p.Distinct().Count());
        }

        [Fact]
        public void The_vc14_graph_has_1953_pairs_for_63_gates()
        {
            var ids = Enumerable.Range(0, 63).Select(i => i * 3).ToList();
            var xs = ids.Select(i => (float)(i * 37 % 900)).ToList();
            var ys = ids.Select(i => (float)(i * 53 % 700)).ToList();
            Assert.Equal(1953, RoadWarmRules.Pairs(ids, xs, ys).Count);
        }

        [Fact]
        public void Nearest_pairs_come_first()
        {
            var p = Pairs((1, 0, 0), (2, 100, 0), (3, 5000, 0));
            Assert.Equal((1, 2), p[0]);
            Assert.Equal((2, 3), p[1]);
            Assert.Equal((1, 3), p[2]);
        }

        [Fact]
        public void Ties_go_by_the_ids_so_every_machine_builds_in_one_order()
        {
            var p = Pairs((5, 0, 0), (2, 100, 0), (8, 0, 100), (1, 100, 100));
            var q = Pairs((1, 100, 100), (8, 0, 100), (2, 100, 0), (5, 0, 0));
            Assert.Equal(p, q);
            Assert.Equal((1, 2), p[0]);   // four pairs 100 m apart; the lowest ids first
        }

        [Fact]
        public void A_gate_listed_twice_counts_once()
        {
            var p = Pairs((4, 0, 0), (4, 0, 0), (6, 50, 0));
            Assert.Single(p);
            Assert.Equal((4, 6), p[0]);
        }

        [Fact]
        public void No_pairs_from_one_gate_or_none()
        {
            Assert.Empty(Pairs((1, 0, 0)));
            Assert.Empty(Pairs());
        }

        [Fact]
        public void The_key_is_from_high_to_low_and_differs_by_direction()
        {
            Assert.Equal((3L << 32) | 7L, RoadWarmRules.Key(3, 7));
            Assert.NotEqual(RoadWarmRules.Key(3, 7), RoadWarmRules.Key(7, 3));
        }

        [Fact]
        public void The_reversed_leg_is_the_same_corners_the_other_way_and_leaves_the_original_alone()
        {
            var corners = new List<int> { 1, 2, 3, 4 };
            Assert.Equal(new[] { 4, 3, 2, 1 }, RoadWarmRules.Reversed(corners));
            Assert.Equal(new[] { 1, 2, 3, 4 }, corners);
            Assert.Null(RoadWarmRules.Reversed<int>(null));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]    // the path is only the point it leads to
        [InlineData(5, 4)]
        public void A_splice_adds_its_points_but_the_last(int size, int want) => Assert.Equal(want, RoadWarmRules.SplicePoints(size));

        [Fact]
        public void A_splice_costs_its_path_over_the_straight_walk_it_replaces()
        {
            Assert.Equal(1000f, RoadWarmRules.SplicedTime(1000f, 200f, 200f, 50f, 50f));   // nothing spliced: the same
            Assert.Equal(1400f, RoadWarmRules.SplicedTime(1000f, 200f, 500f, 50f, 150f));
        }

        [Fact]
        public void A_long_way_round_onto_the_road_loses_to_native()
        {
            // the road's way 1,000 against native's 950 at slack 1.15 (1,092.5): taken straight, not with a 300 m longer walk onto it
            Assert.True(RoadJoin.Takes(RoadWarmRules.SplicedTime(1000f, 100f, 100f, 0f, 0f), 950f, 1.15f));
            Assert.False(RoadJoin.Takes(RoadWarmRules.SplicedTime(1000f, 100f, 400f, 0f, 0f), 950f, 1.15f));
        }

        [Fact]
        public void The_points_must_fit_a_campaign_path()
        {
            Assert.True(RoadWarmRules.Fits(100, 10, 10, 6, RoadJoin.MaxPoints));
            Assert.False(RoadWarmRules.Fits(100, 10, 10, 7, RoadJoin.MaxPoints));
        }
    }
}
