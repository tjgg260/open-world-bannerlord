using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-133 step 5: a ribbon's open end narrows to a point; an end that meets other water keeps its width.</summary>
    public class RibbonEndsTests
    {
        // sections of reaches along +x at y, 20 m apart, half width 10
        private static (int[] r, float[] lx, float[] ly, float[] rx, float[] ry) Lay(params (int reach, float x, float y)[] s)
        {
            int n = s.Length;
            var r = new int[n]; var lx = new float[n]; var ly = new float[n]; var rx = new float[n]; var ry = new float[n];
            for (int k = 0; k < n; k++) { r[k] = s[k].reach; lx[k] = s[k].x; rx[k] = s[k].x; ly[k] = s[k].y + 10f; ry[k] = s[k].y - 10f; }
            return (r, lx, ly, rx, ry);
        }

        [Fact]
        public void ALoneReachNarrowsAtBothEnds()
        {
            var g = Lay((0, 0, 0), (0, 20, 0), (0, 40, 0), (0, 60, 0), (0, 80, 0));
            float[] f = RibbonEnds.Factors(g.r, g.lx, g.ly, g.rx, g.ry);
            Assert.Equal(new[] { RibbonEnds.EndWidth, RibbonEnds.NextWidth, 1f, RibbonEnds.NextWidth, RibbonEnds.EndWidth }, f);
        }

        [Fact]
        public void AJoinedEndKeepsItsWidth()
        {
            // reach 1 starts where reach 0 ends (a fall or a continuation); reach 2's end lies beside reach 0's middle (a confluence)
            var g = Lay((0, 0, 0), (0, 20, 0), (0, 40, 0), (1, 45, 0), (1, 65, 0), (1, 85, 0), (2, 20, 60), (2, 20, 40), (2, 20, 18));
            float[] f = RibbonEnds.Factors(g.r, g.lx, g.ly, g.rx, g.ry);
            Assert.Equal(1f, f[2]);                 // reach 0's end meets reach 1's start
            Assert.Equal(1f, f[3]);                 // and reach 1's start meets it
            Assert.Equal(1f, f[8]);                 // reach 2's end meets reach 0
            Assert.Equal(RibbonEnds.EndWidth, f[0]);  // reach 0's head is open (reach 2's end is 30 m off, past 1.5 x 10 + 10)
            Assert.Equal(RibbonEnds.EndWidth, f[5]);  // reach 1's tail is open
            Assert.Equal(RibbonEnds.EndWidth, f[6]);  // reach 2's head is open
        }
    }
}
