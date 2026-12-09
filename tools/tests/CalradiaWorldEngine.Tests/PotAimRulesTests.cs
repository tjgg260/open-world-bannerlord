using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    // The pot is aimed at over its foot (runs 20261125_020713 / 021319: ten arrows through the foot, none touched the pot).
    public class PotAimRulesTests
    {
        [Fact]
        public void The_boxs_centre_over_the_foot_is_used()
        {
            Assert.Equal(0.22f, PotAimRules.Rise(0.01f, -0.02f, 0.22f), 3);
        }

        [Theory]
        [InlineData(0f, 0f, 0f)]        // box at the foot: nothing to go by
        [InlineData(0f, 0f, -0.3f)]     // below the foot
        [InlineData(0f, 0f, 1.4f)]      // a post's height up
        [InlineData(0.9f, 0f, 0.2f)]    // not over it
        [InlineData(float.NaN, 0f, 0.2f)]
        public void An_unbelievable_box_falls_back_to_the_pots_own_height(float dx, float dy, float dz)
        {
            Assert.False(PotAimRules.Plausible(dx, dy, dz));
            Assert.Equal(PotAimRules.FootToMiddle, PotAimRules.Rise(dx, dy, dz));
        }

        [Fact]
        public void The_fallback_is_over_the_foot_by_a_hands_breadth_or_two()
        {
            Assert.InRange(PotAimRules.FootToMiddle, 0.1f, 0.35f);
        }

        // a pot's box: 0.4 m across, from 1.0 to 1.5 m up, at x 10
        private static bool Through(float ax, float ay, float az, float bx, float by, float bz, out float t) =>
            PotAimRules.SegmentHitsBox(ax, ay, az, bx, by, bz, 9.8f, -0.2f, 1.0f, 10.2f, 0.2f, 1.5f, out t);

        [Fact]
        public void AnArrowStepThroughThePotHitsIt()
        {
            Assert.True(Through(9f, 0f, 1.25f, 11f, 0f, 1.25f, out float t));   // straight through its middle in one tick
            Assert.Equal(0.4f, t, 3);                                            // entering at x 9.8
            Assert.True(Through(9.9f, 0.1f, 1.3f, 9.95f, 0.1f, 1.3f, out _));    // a step wholly inside
            Assert.True(Through(9f, 0f, 1.6f, 11f, 0f, 1.4f, out _));            // dropping through its top
        }

        [Fact]
        public void AnArrowPastThePotMissesIt()
        {
            Assert.False(Through(9f, 0.3f, 1.25f, 11f, 0.3f, 1.25f, out _));     // 0.1 m to its side
            Assert.False(Through(9f, 0f, 1.6f, 11f, 0f, 1.55f, out _));          // over its top
            Assert.False(Through(7f, 0f, 1.25f, 9.5f, 0f, 1.25f, out _));        // short of it this tick
            Assert.False(Through(10.5f, 0f, 1.25f, 12f, 0f, 1.25f, out _));      // already past
            Assert.False(Through(float.NaN, 0f, 1.25f, 11f, 0f, 1.25f, out _));
        }

        [Fact]
        public void ABoxMustLookLikeAPot()
        {
            Assert.True(PotAimRules.BoxPlausible(-0.2f, -0.2f, 0.9f, 0.2f, 0.2f, 1.4f));
            Assert.False(PotAimRules.BoxPlausible(0f, 0f, 0f, 0f, 0f, 0f));       // empty
            Assert.False(PotAimRules.BoxPlausible(-0.2f, -0.2f, 0f, 0.2f, 0.2f, 2.5f));   // the post and the pot
            Assert.False(PotAimRules.BoxPlausible(float.NaN, 0f, 0f, 1f, 1f, 1f));
        }
    }
}
