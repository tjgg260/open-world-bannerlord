using System.Collections.Generic;
using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    public class StreamMarginRulesTests
    {
        private const float In = 2500f, M = 100f;

        [Fact]
        public void OffOrIneligibleNeverHides()
        {
            Assert.False(StreamMarginRules.Hidden(false, true, 3100f, In, 0f));   // switch off
            Assert.False(StreamMarginRules.Hidden(true, true, 3100f, In, 0f));    // turned off while hidden: shown again
            Assert.False(StreamMarginRules.Hidden(false, false, 3100f, In, M));   // still loading, no stand-in, a tile, or removing
            Assert.False(StreamMarginRules.Hidden(true, false, 3100f, In, M));    // a stand-in gone (a port's shell dropped): shown again
        }

        [Fact]
        public void HidesOnlyPastTheMargin()
        {
            Assert.False(StreamMarginRules.Hidden(false, true, 2400f, In, M));
            Assert.False(StreamMarginRules.Hidden(false, true, 2550f, In, M));   // held, inside the margin: pieces stay
            Assert.False(StreamMarginRules.Hidden(false, true, 2600f, In, M));   // at the edge: not yet
            Assert.True(StreamMarginRules.Hidden(false, true, 2601f, In, M));
            Assert.True(StreamMarginRules.Hidden(false, true, 3150f, In, M));
        }

        [Fact]
        public void ShowsAgainOnlyBackWithinTheLoadRadius()
        {
            Assert.True(StreamMarginRules.Hidden(true, true, 2590f, In, M));    // turned back a little: no flicker
            Assert.True(StreamMarginRules.Hidden(true, true, 2500f, In, M));
            Assert.False(StreamMarginRules.Hidden(true, true, 2499f, In, M));   // where an approaching player's pieces load in today
        }

        [Fact]
        public void NeverSwappedInView_ShownAgainRuleUnchanged()
        {
            Assert.False(StreamMarginRules.Hidden(false, true, 2700f, In, M, inView: true));   // past the margin, seen: waits
            Assert.True(StreamMarginRules.Hidden(false, true, 2700f, In, M, inView: false));   // looked away: swaps
            Assert.True(StreamMarginRules.Hidden(true, true, 2700f, In, M, inView: true));     // already swapped: stays (no pop back)
            Assert.False(StreamMarginRules.Hidden(true, true, 2400f, In, M, inView: true));    // back within the load radius: shown
        }

        [Fact]
        public void InViewIsSeventyDegreesEitherSideOfTheCameraForward()
        {
            Assert.True(StreamMarginRules.InView(0f, 1f, 0f, 2600f));       // straight ahead
            Assert.True(StreamMarginRules.InView(0f, 1f, 2000f, 1000f));    // ~63 deg off: in
            Assert.False(StreamMarginRules.InView(0f, 1f, 2600f, 0f));      // 90 deg: out
            Assert.False(StreamMarginRules.InView(0f, 1f, 0f, -2600f));     // behind
            Assert.True(StreamMarginRules.InView(0f, 0f, 1f, 0f));          // a camera looking straight down sees everything
        }

        [Fact]
        public void TheLookCameraStandsInsideTheSwapOnTheHighestBearing()
        {
            Assert.Equal(2590f, StreamMarginRules.EyeDistance(In, M));
            Assert.False(StreamMarginRules.Hidden(false, true, StreamMarginRules.EyeDistance(In, M), In, M));        // the eye: pieces shown
            Assert.True(StreamMarginRules.Hidden(false, true, StreamMarginRules.EyeDistance(In, M) + 40f, In, M));   // 40 m out: swapped
            Assert.Equal(2, StreamMarginRules.BestBearing(new[] { -5f, 3f, 12f, 12f, 0f }));
            Assert.Equal(0, StreamMarginRules.BestBearing(new[] { 1f }));
        }

        [Fact]
        public void TheLookEyeStaysOnTheBuiltTerrain()
        {
            // D066, run 20261125_003143: the highest bearing's eye (7420,10099) was past rm89vc6's 9,780 m grid
            Assert.False(StreamMarginRules.OnTerrain(7420f, 10099f, 9780f, 9780f, 100f));
            Assert.True(StreamMarginRules.OnTerrain(7003f, 9600f, 9780f, 9780f, 100f));
            Assert.False(StreamMarginRules.OnTerrain(50f, 5000f, 9780f, 9780f, 100f));
            Assert.Equal(1, StreamMarginRules.BestBearing(new[] { 63f, 20f, 40f }, new[] { false, true, false }));
            Assert.Equal(2, StreamMarginRules.BestBearing(new[] { 63f, 20f, 40f }, new[] { false, true, true }));
            Assert.Equal(-1, StreamMarginRules.BestBearing(new[] { 63f }, new[] { false }));
            Assert.True(StreamMarginRules.AboveGround(152f, 150f, 1f));
            Assert.False(StreamMarginRules.AboveGround(149f, 150f, 1f));
        }

        [Fact]
        public void TheCarryLineCountsWhatIsBehindItsStandIn()
        {
            string l = RideCarryRules.Line(new List<RideCarryRules.Unit>
            {
                new RideCarryRules.Unit { Id = "town_B5", Dist = 2900f, InM = 2500f, Groups = 246, Hidden = true },
                new RideCarryRules.Unit { Id = "castle_EW5", Dist = 2550f, InM = 2500f, Groups = 64 },
            });
            Assert.Equal("ridecarry: 2 units live, 310 pieces (0 tile, 310 other); held by the margin 2 units, 310 pieces: town_B5 (246, 2900 m, in 2500, stand-in), " +
                         "castle_EW5 (64, 2550 m, in 2500); behind their stand-in (stream_margin_standin_m) 1 units, 246 pieces", l);
        }
    }
}
