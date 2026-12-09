using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>alive_foraging_sight (R-125, vc7 run 20261125_091805): a rider is told of a forage patch from 40 m, in the cone of his look, not only from 14 m.</summary>
    public class ForageSightTests
    {
        [Theory]
        // Beside him: told whatever he looks at, with or without the switch.
        [InlineData(10f, -1f, false, true)]
        [InlineData(14f, -1f, true, true)]
        [InlineData(14.5f, 1f, false, false)]
        // Switch off: nothing farther than 14 m.
        [InlineData(30f, 1f, false, false)]
        // Switch on: up to 40 m, within 75 degrees of where he looks (cosine 0.26).
        [InlineData(30f, 1f, true, true)]
        [InlineData(40f, 0.26f, true, true)]
        [InlineData(40.1f, 1f, true, false)]
        [InlineData(30f, 0.25f, true, false)]
        [InlineData(30f, -0.5f, true, false)]
        public void APatchIsInReachWhenNearOrInSight(float metres, float lookDot, bool sight, bool told)
        {
            Assert.Equal(told, ForageSight.InReach(metres, lookDot, sight));
        }

        [Theory]
        [InlineData(0.9f, "off to your left")]
        [InlineData(0.36f, "off to your left")]
        [InlineData(0.35f, "ahead")]
        [InlineData(0f, "ahead")]
        [InlineData(-0.35f, "ahead")]
        [InlineData(-0.36f, "off to your right")]
        [InlineData(-1f, "off to your right")]
        public void TheSideIsSaidAsPlacesSaysIt(float turn, string side)
        {
            Assert.Equal(side, ForageSight.Side(turn));
        }

        [Theory]
        [InlineData(14f, 15)]
        [InlineData(32.4f, 30)]
        [InlineData(32.6f, 35)]
        [InlineData(40f, 40)]
        // Never "0 paces".
        [InlineData(1f, 5)]
        public void PacesAreToTheNearestFive(float metres, int paces)
        {
            Assert.Equal(paces, ForageSight.Paces(metres));
        }

        [Fact]
        public void BesideHimItIsSaidHereAndFartherItNamesTheSideAndTheDistance()
        {
            Assert.Equal("Wild greens here. Get down to gather them.", ForageSight.Said("wild greens", 8f, 0.9f));
            Assert.Equal("Berries off to your right, some 30 paces away. Get down to gather them.", ForageSight.Said("berries", 31f, -0.8f));
            Assert.Equal("Healing herbs ahead, some 40 paces away. Get down to gather them.", ForageSight.Said("healing herbs", 39f, 0.1f));
        }

        [Fact]
        public void TheSightReachIsLongerThanTheOldOneAndTheShippedSwitchIsOn()
        {
            Assert.True(ForageSight.Far > ForageSight.Near);
            Assert.True(BattleSettings.AliveForagingSight);
        }
    }
}
