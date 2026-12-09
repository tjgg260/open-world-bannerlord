using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>terrain_ring_settlement_nodes: which nodes are a settlement's, and what the cap counts.</summary>
    public class TerrainRingSettlementRulesTests
    {
        private const float N = 1628f;

        [Fact]
        public void TownB1sNodeIsFound()
        {
            // vc13 run 2: town_B1 at window (8223, 7010) -> node 5,4, the one the 30-node cap left coarse
            var k = TerrainRingSettlementRules.Nodes(new[] { "town_B1\ttown\t8223.0\t7010.0" }, N, 6, 6);
            Assert.Contains(TerrainRingSettlementRules.Key(5, 4), k);
            // (x 8223 is 83 m past node 4's east edge at 8140: within the 200 m reach, so 4,4 is one of its nodes too)
            Assert.Equal(new HashSet<long> { TerrainRingSettlementRules.Key(4, 4), TerrainRingSettlementRules.Key(5, 4) }, k);
        }

        [Fact]
        public void ASettlementNearANodeEdgeTakesBothNodes()
        {
            var k = TerrainRingSettlementRules.Nodes(new[] { "village_X\tvillage\t1700.0\t800.0" }, N, 6, 6);   // 72 m past x = 1628
            Assert.Equal(new HashSet<long> { TerrainRingSettlementRules.Key(0, 0), TerrainRingSettlementRules.Key(1, 0) }, k);
        }

        [Fact]
        public void ACornerTakesANodeOnlyWithinReachOfItsCorner()
        {
            // 150 m from x = 1628 and 150 m from y = 1628: the diagonal node's corner is 212 m off, past the 200 m reach
            var k = TerrainRingSettlementRules.Nodes(new[] { "castle_X\tcastle\t1478.0\t1478.0" }, N, 6, 6);
            Assert.Contains(TerrainRingSettlementRules.Key(1, 0), k);
            Assert.Contains(TerrainRingSettlementRules.Key(0, 1), k);
            Assert.DoesNotContain(TerrainRingSettlementRules.Key(1, 1), k);
        }

        [Fact]
        public void OffTheGridAndBadRowsAreSkipped()
        {
            var k = TerrainRingSettlementRules.Nodes(new[] { "# id\tkind\tx\ty", "", "bad\trow", "far\ttown\t99999\t99999", "neg\ttown\tx\t1" }, N, 6, 6);
            Assert.Empty(k);
            Assert.Empty(TerrainRingSettlementRules.Nodes(null, N, 6, 6));
        }

        [Fact]
        public void TheCapCountsOnlyNonSettlementFineNodes()
        {
            var settle = new HashSet<long> { TerrainRingSettlementRules.Key(5, 4) };
            var nodes = new List<(long, bool)> { (TerrainRingSettlementRules.Key(5, 4), true), (TerrainRingSettlementRules.Key(2, 1), true), (TerrainRingSettlementRules.Key(3, 3), false) };
            Assert.Equal(1, TerrainRingSettlementRules.Capped(nodes, settle));
            Assert.Equal(2, TerrainRingSettlementRules.Capped(nodes, null));    // off: as before
        }

        [Fact]
        public void Reach_zero_is_the_whole_map_as_before()
        {
            Assert.True(TerrainRingSettlementRules.Promote(40000f, 0f));
            Assert.False(TerrainRingSettlementRules.Demote(40000f, 0f, 1628f));
        }

        [Fact]
        public void With_a_reach_a_settlement_node_is_fine_only_near_the_player()
        {
            Assert.True(TerrainRingSettlementRules.Promote(3999f, 4000f));
            Assert.False(TerrainRingSettlementRules.Promote(4001f, 4000f));
            // let go a node past the reach: no node is promoted and demoted at the same distance
            Assert.False(TerrainRingSettlementRules.Demote(4001f, 4000f, 1628f));
            Assert.False(TerrainRingSettlementRules.Demote(5628f, 4000f, 1628f));
            Assert.True(TerrainRingSettlementRules.Demote(5629f, 4000f, 1628f));
            for (float d = 0f; d < 12000f; d += 37f)
                Assert.False(TerrainRingSettlementRules.Promote(d, 4000f) && TerrainRingSettlementRules.Demote(d, 4000f, 1628f));
        }
    }
}
