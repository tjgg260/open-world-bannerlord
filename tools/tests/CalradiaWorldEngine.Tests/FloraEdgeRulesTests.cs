using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D072: flora_edge_guard keeps the grass square's built ground past the grass fade (cwe_s5/popin/grass_square_sim.py).</summary>
    public class FloraEdgeRulesTests
    {
        private const float Radius = 150f, View = 130f, Pad = 10f;   // the shipping square, flora_edge_fade's cap, the default pad

        [Fact]
        public void GuardStep_AtShipping_Is75()
        {
            Assert.Equal(75f, FloraEdgeRules.GuardStep(Radius, View, Pad), 3);
        }

        [Fact]
        public void TodaysStep_LetsTheEdgeInsideTheFade()
        {
            // the old 100 m step: a camera 100 m off the centre has the built grass end 115 m away, 15 m inside the 130 m fade
            Assert.True(FloraEdgeRules.Reach(Radius, View, 100f, 0f) < View);
        }

        [Theory]
        [InlineData(75f, 0f)]
        [InlineData(0f, -75f)]
        [InlineData(75f, 75f)]
        [InlineData(-60f, 40f)]
        public void WithinTheGuard_TheEdgeIsPastTheFadeAndPad(float dx, float dy)
        {
            Assert.True(FloraEdgeRules.Reach(Radius, View, dx, dy) >= View + Pad - 1e-3f);
            Assert.False(FloraEdgeRules.Strayed(dx, dy, FloraEdgeRules.GuardStep(Radius, View, Pad)));
        }

        [Fact]
        public void PastTheGuard_OnAnySide_Strays()
        {
            float g = FloraEdgeRules.GuardStep(Radius, View, Pad);
            Assert.True(FloraEdgeRules.Strayed(g + 0.5f, 0f, g));
            Assert.True(FloraEdgeRules.Strayed(0f, -(g + 0.5f), g));
        }

        [Fact]
        public void ATinySquare_StillHasAStep()
        {
            Assert.Equal(10f, FloraEdgeRules.GuardStep(60f, 130f, 10f), 3);
        }
    }
}
