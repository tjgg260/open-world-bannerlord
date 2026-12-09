using System.Collections.Generic;
using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    public class RideCarryRulesTests
    {
        private static RideCarryRules.Unit U(string id, bool tile, float d, float inM, int g) =>
            new RideCarryRules.Unit { Id = id, Tile = tile, Dist = d, InM = inM, Groups = g };

        [Fact]
        public void TheTownInTheMarginIsNamed()
        {
            // 20261124_124122 at 4.3 km: town_B5's 246 pieces held at ~2.9 km, everything else inside its load radius
            string l = RideCarryRules.Line(new List<RideCarryRules.Unit>
            {
                U("town_B5", false, 2900f, 2500f, 246),
                U("castle_EW5", false, 1800f, 2500f, 64),
                U("tile_c9_15", true, 300f, 500f, 9),
            });
            Assert.Equal("ridecarry: 3 units live, 319 pieces (9 tile, 310 other); held by the margin 1 units, 246 pieces: town_B5 (246, 2900 m, in 2500)", l);
        }

        [Fact]
        public void HeldUnitsBiggestFirstThenById_TopThree()
        {
            string l = RideCarryRules.Line(new List<RideCarryRules.Unit>
            {
                U("b", false, 2600f, 2500f, 10), U("a", false, 2600f, 2500f, 10), U("c", false, 2700f, 2500f, 50), U("d", false, 2550f, 2500f, 5),
            });
            Assert.EndsWith("held by the margin 4 units, 75 pieces: c (50, 2700 m, in 2500), a (10, 2600 m, in 2500), b (10, 2600 m, in 2500)", l);
        }

        [Fact]
        public void UnitsWithNoPiecesAndNothingHeld()
        {
            string l = RideCarryRules.Line(new List<RideCarryRules.Unit> { U("gone", false, 3000f, 2500f, 0), U("near", true, 100f, 500f, 3) });
            Assert.Equal("ridecarry: 1 units live, 3 pieces (3 tile, 0 other); held by the margin 0 units, 0 pieces", l);
        }
    }
}
