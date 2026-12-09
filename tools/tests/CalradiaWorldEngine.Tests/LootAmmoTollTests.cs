using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Looting;
using CalradiaWorldEngine.Gameplay.Sieges;
using CalradiaWorldEngine.Gameplay.Wilderness;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The battle-loot purses (PurseRules) and the tolls (TollLedger): each moved out
    /// of game code unchanged; the "as before" checks run the old inline expression beside the helper.</summary>
    public class LootAmmoTollTests
    {
        // ---- purses ----

        [Theory]
        [InlineData(0, 10, 1)]       // always one purse (LayPurses returns before this for no gold)
        [InlineData(24, 10, 1)]
        [InlineData(50, 10, 2)]
        [InlineData(1000, 10, 10)]   // at most one per body
        [InlineData(1000, 0, 1)]
        public void Purse_count(int gold, int bodies, int want)
        {
            Assert.Equal(want, PurseRules.Count(gold, bodies));
            Assert.Equal(Math.Max(1, Math.Min(bodies, gold / 25)), want);
        }

        /// <summary>Whatever the weights, the purses add up to the native gold, none is negative, and every purse but the last
        /// holds at least 1 while gold is left.</summary>
        [Fact]
        public void Purses_always_add_up_to_the_gold()
        {
            var rng = new Random(9);
            for (int round = 0; round < 20_000; round++)
            {
                int gold = rng.Next(1, 20_000);
                int n = PurseRules.Count(gold, rng.Next(0, 300));
                var weights = Enumerable.Range(0, n).Select(_ => 0.5f + (float)rng.NextDouble()).ToList();
                int[] shares = PurseRules.Shares(gold, weights);
                Assert.Equal(n, shares.Length);
                Assert.Equal(gold, shares.Sum());
                Assert.All(shares, s => Assert.True(s >= 0));
                Assert.Equal(Old(gold, weights), shares);
            }
        }

        /// <summary>LootField.LayPurses' loop as it was before the move.</summary>
        private static int[] Old(int gold, List<float> weights)
        {
            float total = 0f;
            foreach (float w in weights) total += w;
            var r = new int[weights.Count];
            int left = gold;
            for (int k = 0; k < weights.Count; k++)
            {
                int share = k == weights.Count - 1 ? left : Math.Min(left, Math.Max(1, (int)(gold * weights[k] / total)));
                r[k] = share;
                left -= share;
            }
            return r;
        }

        [Fact]
        public void No_bodies_no_purses()
        {
            Assert.Empty(PurseRules.Shares(100, new List<float>()));
        }

        // ---- tolls ----

        [Theory]
        [InlineData(0, 0)]          // carries nothing: passes
        [InlineData(3, 3)]          // less than the least toll: all it has
        [InlineData(100, 5)]        // 3 -> the least, 5
        [InlineData(1000, 30)]
        [InlineData(2699, 80)]      // 80.97 -> 80
        [InlineData(100_000, 80)]   // the most
        [InlineData(-50, -50)]      // (a caravan in debt: Frontier skips toll <= 0)
        public void Caravan_toll(int tradeGold, int want)
        {
            Assert.Equal(want, TollLedger.CaravanToll(tradeGold, 0.03f, 5, 80));
        }

        [Fact]
        public void Caravan_toll_as_before()
        {
            for (int g = -100; g <= 10_000; g++)
            {
                int old = Math.Min(Math.Max(5, Math.Min(80, (int)(g * 0.03f))), g);
                Assert.Equal(old, TollLedger.CaravanToll(g, 0.03f, 5, 80));
            }
        }

        [Theory]
        [InlineData(0, false, 9, 99999, 5)]     // tariff off: the load is free
        [InlineData(9, false, 0, 0, 5)]
        [InlineData(10, false, 0, 0, 6)]
        [InlineData(120, false, 0, 0, 17)]
        [InlineData(120, true, 0, 0, 17)]
        [InlineData(120, true, 3, 0, 23)]       // 2 a pack animal
        [InlineData(120, true, 0, 4000, 27)]    // 1 per 400 denars of goods
        [InlineData(120, true, 0, 1_000_000, 57)]   // the goods' part at most 40
        [InlineData(120, true, 30, 1_000_000, 117)] // pack animals are not capped
        public void Player_toll(int men, bool tariff, int packs, int goods, int want)
        {
            Assert.Equal(want, TollLedger.PlayerToll(men, tariff, packs, goods));
        }
    }
}
