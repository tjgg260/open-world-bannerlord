using System;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-133 step 5 (water_surface.rs): the bake's flow rasterised into the world-space texture our pixel shader reads.</summary>
    public class RiverFlowTextureTests
    {
        private const int Across = 5;

        // one straight reach of n sections, centre line from (x0, y0) along (dx, dy), half width hw; every vertex's bake colour c
        private static RiverFlowTexture.Result Reach(float dx, float dy, float speed, uint c, int n = 6, float hw = 10f, int size = 256)
        {
            float l = (float)Math.Sqrt(dx * dx + dy * dy);
            dx /= l; dy /= l;
            float ax = dy, ay = -dx;                                   // left -> right when facing downstream
            var lx = new float[n]; var ly = new float[n]; var rx = new float[n]; var ry = new float[n]; var sp = new float[n];
            var col = new uint[n * Across];
            for (int k = 0; k < n; k++)
            {
                float cx = 100f + k * 20f * dx, cy = 100f + k * 20f * dy;
                lx[k] = cx - ax * hw; ly[k] = cy - ay * hw; rx[k] = cx + ax * hw; ry[k] = cy + ay * hw; sp[k] = speed;
                for (int m = 0; m < Across; m++) col[k * Across + m] = c;
            }
            return RiverFlowTexture.Build(lx, ly, rx, ry, sp, col, Across, new[] { 0 }, new[] { n - 1 }, size, 30f);
        }

        // the bake's colour: along 1, across 0, foam f (r = 0.5 + 0.5 along, g = 0.5 - 0.5 across)
        private static uint Along(float foam) => ((uint)Math.Round(255 * foam) << 24) | (255u << 16) | (128u << 8) | 200u;

        private static (float dx, float dy, float speed, float foam, bool water) At(RiverFlowTexture.Result r, float x, float y)
        {
            int i = (int)((x - r.OriginX) * r.InvExtent * r.Size), j = (int)((y - r.OriginY) * r.InvExtent * r.Size);
            int p = (j * r.Size + i) * 4;
            return (r.Rgba[p] / 255f * 2 - 1, r.Rgba[p + 1] / 255f * 2 - 1, r.Rgba[p + 2] / 255f * RiverFlowTexture.MaxSpeed, r.Rgba[p + 3] / 255f, r.Rgba[p + 2] > 0);
        }

        [Fact]
        public void AFlowAlongTheReachPointsDownstreamInTheWorld()
        {
            foreach (var (dx, dy) in new[] { (1f, 0f), (0f, 1f), (-1f, 0f), (0.6f, -0.8f) })
            {
                var r = Reach(dx, dy, 1.5f, Along(0f));
                var t = At(r, 100f + 50f * dx, 100f + 50f * dy);          // mid reach, on the centre line
                Assert.True(t.water, $"({dx},{dy}) water");
                Assert.InRange(t.dx * dx + t.dy * dy, 0.97f, 1.01f);      // the world direction is the reach's downstream
                Assert.InRange(t.speed, 1.45f, 1.55f);
                Assert.InRange(t.foam, 0f, 0.01f);
            }
        }

        [Fact]
        public void AcrossTurnsTheFlowToTheRightBankAndFoamComesThrough()
        {
            // along 0, across +1 (g = 0.5 - 0.5 x 1 = 0): the flow points left -> right, i.e. (dy, -dx) for a reach along (dx, dy)
            uint c = (255u << 24) | (128u << 16) | (0u << 8) | 200u;
            var r = Reach(1f, 0f, 1f, c);
            var t = At(r, 150f, 100f);
            Assert.InRange(t.dx, -0.05f, 0.05f);
            Assert.InRange(t.dy, -1.01f, -0.97f);
            Assert.InRange(t.foam, 0.98f, 1f);
        }

        [Fact]
        public void DryGroundIsNoFlowAndTheBankGrowsAFewTexels()
        {
            var r = Reach(1f, 0f, 2f, Along(0.5f));
            Assert.False(At(r, 150f, 160f).water);                      // 60 m off the centre line: dry
            float px = 1f / (r.InvExtent * r.Size);                       // metres a texel
            Assert.True(At(r, 150f, 100f + 10f + 1.5f * px).water);       // just past the 10 m half width: grown
            Assert.True(r.Filled > 0);
            // every water texel has b > 0 (still water too), so the shader's "b > 0" means "a ribbon is here"
            var still = Reach(1f, 0f, 0f, Along(0f));
            Assert.True(At(still, 150f, 100f).water);
        }
    }
}
