using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>carry_loads (R-144): what a carrier carries (CarryLoads.cs).</summary>
    public class CarryLoadsTests
    {
        [Fact]
        public void EveryLoadHasNativesWalk()
        {
            foreach (string load in CarryLoads.All) Assert.NotNull(CarryLoads.Walk(load));
            Assert.NotNull(CarryLoads.Walk(CarryLoads.Sack));
        }

        [Fact]
        public void StreetListsAreInAll()
        {
            foreach (string load in CarryLoads.Man.Concat(CarryLoads.Woman)) Assert.Contains(load, CarryLoads.All);
        }

        [Fact]
        public void NothingWieldedIsCarried()
        {
            // native's man list also holds practice_spear_t1 and simple_sparth_axe_t2: items, which would be wielded
            foreach (string load in CarryLoads.All) Assert.StartsWith("_to_carry_", load);
        }

        [Fact]
        public void StreetDrawsEveryLoadOfItsList()
        {
            var men = new HashSet<string>();
            var women = new HashSet<string>();
            var r = new Random(5);
            for (int i = 0; i < 2000; i++)
            {
                men.Add(CarryLoads.Street(false, r.Next()));
                women.Add(CarryLoads.Street(true, r.Next()));
            }
            Assert.Equal(CarryLoads.Man.Length, men.Count);
            Assert.Equal(CarryLoads.Woman.Length, women.Count);
            Assert.True(women.All(w => CarryLoads.Woman.Contains(w)));
        }

        [Fact]
        public void NoOneLoadTakesTheStreet()
        {
            // the defect this fixes: every carrier shouldered the same rolled bed
            var r = new Random(9);
            var counts = new Dictionary<string, int>();
            for (int i = 0; i < 700; i++)
            {
                string l = CarryLoads.Street(false, r.Next());
                counts.TryGetValue(l, out int n);
                counts[l] = n + 1;
            }
            Assert.True(counts.Values.Max() < 700 / 3, $"one load {counts.Values.Max()} of 700");
        }

        [Theory]
        [InlineData(int.MinValue)]
        [InlineData(-1)]
        [InlineData(int.MaxValue)]
        public void AnyDrawIsSafe(int draw)
        {
            Assert.Contains(CarryLoads.Street(false, draw), CarryLoads.Man);
            Assert.Contains(CarryLoads.Street(true, draw), CarryLoads.Woman);
            Assert.Contains(CarryLoads.ForWorkshop("smithy", draw), CarryLoads.Man);
        }

        [Theory]
        [InlineData("tannery", "_to_carry_merchandise_hides_b")]
        [InlineData("wool_weavery", "_to_carry_bd_fabric_c")]
        [InlineData("linen_weavery", "_to_carry_bd_fabric_c")]
        [InlineData("velvet_weavery", "_to_carry_bd_fabric_c")]
        [InlineData("wine_press", "_to_carry_kitchen_pitcher_a")]
        [InlineData("olive_press", "_to_carry_kitchen_pitcher_a")]
        [InlineData("brewery", "_to_carry_kitchen_pitcher_a")]
        [InlineData("pottery_shop", "_to_carry_kitchen_pot_c")]
        public void WorkshopCarriesItsTrade(string type, string load)
        {
            Assert.Equal(load, CarryLoads.ForWorkshop(type, 3));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("smithy")]
        [InlineData("silversmithy")]
        public void OtherTradesCarryAStreetLoad(string type)
        {
            Assert.Contains(CarryLoads.ForWorkshop(type, 11), CarryLoads.Man);
        }

        [Fact]
        public void CountKeepsTally()
        {
            int before = CarryLoads.Given.TryGetValue("_to_carry_foods_pumpkin_a", out int b) ? b : 0;
            CarryLoads.Count("_to_carry_foods_pumpkin_a");
            CarryLoads.Count("_to_carry_foods_pumpkin_a");
            Assert.Equal(before + 2, CarryLoads.Given["_to_carry_foods_pumpkin_a"]);
        }
    }
}
