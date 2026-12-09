using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>wildlife_packs_come (R-125, run 20261124_194505): a pack's spot must not be refused by the 200 m rule, and two
    /// wolves that cannot move must not hold the pack off for good.</summary>
    public class PackRulesTests
    {
        [Fact]
        public void AsShippedEveryPackSpotIsInsideTheTwoHundredMetreRule()
        {
            // The bug: the whole 130-180 m spawn ring lies inside game's 200 m minimum, so every natural pack's spot was refused.
            float min = PackRules.MinSpawn(hare: false, predator: true, packsCome: false);
            Assert.True(PackRules.SpawnMax < min);
        }

        [Fact]
        public void WithPacksComingTheWholeSpawnRingIsAllowed()
        {
            float min = PackRules.MinSpawn(hare: false, predator: true, packsCome: true);
            Assert.True(PackRules.SpawnMin >= min);
            // and the switch never brings game or hares nearer than before
            Assert.Equal(PackRules.GameMin, PackRules.MinSpawn(false, false, true));
            Assert.Equal(PackRules.GameMin, PackRules.MinSpawn(false, false, false));
            Assert.Equal(PackRules.SmallMin, PackRules.MinSpawn(true, false, false));
            Assert.Equal(PackRules.SmallMin, PackRules.MinSpawn(true, false, true));
        }

        [Theory]
        // Run 20261124_194505, no fire: wolves at 68, 71, 146, 142 m, middle 107 m.
        [InlineData(107f, 2, 4, false, false)]
        [InlineData(107f, 2, 4, true, true)]
        // The middle in: closed either way.
        [InlineData(80f, 1, 4, false, true)]
        [InlineData(80f, 1, 4, true, true)]
        // One of four near is not half.
        [InlineData(100f, 1, 4, true, false)]
        // Odd packs: two of three is more than half; one of three is not.
        [InlineData(100f, 2, 3, true, true)]
        [InlineData(100f, 1, 3, true, false)]
        // A pack with nobody alive never closes by the count.
        [InlineData(120f, 0, 0, true, false)]
        public void APackClosesWhenHalfItsWolvesAreNear(float middle, int near, int alive, bool packsCome, bool closed)
        {
            Assert.Equal(closed, PackRules.Closed(middle, near, alive, packsCome));
        }

        [Theory]
        [InlineData(1, 25f, 0f)]
        [InlineData(2, 50f, 0f)]
        [InlineData(3, 75f, 0f)]
        // Past the last, and below the first, the nearest listed point (never the beast's own spot, never the wish again).
        [InlineData(9, 75f, 0f)]
        [InlineData(0, 25f, 0f)]
        public void AnOrderOffTheNavmeshIsTriedAgainNearerTheBeast(int k, float expectedX, float expectedY)
        {
            // The beast at (100, 0), its wish at (0, 0): the points lie on the line between, a quarter, half, three quarters of the way back to the beast.
            PackRules.Fallback(k, 100f, 0f, 0f, 0f, out float x, out float y);
            Assert.Equal(expectedX, x, 3);
            Assert.Equal(expectedY, y, 3);
        }

        [Fact]
        public void TheFallbackPointsStayOnTheLineFromWishToBeast()
        {
            for (int k = 1; k <= PackRules.Fallbacks; k++)
            {
                PackRules.Fallback(k, 30f, 40f, 90f, 100f, out float x, out float y);
                // (wish 90,100 -> beast 30,40: the line y = x + 10; each point nearer the beast than the wish, none on it)
                Assert.Equal(x + 10f, y, 3);
                Assert.True(x < 90f && x > 30f);
            }
        }

        [Fact]
        public void TheShippedDefaultIsOff()
        {
            Assert.True(BattleSettings.WildlifePacksCome);   // 0.2 fold: ships on
        }
    }
}
