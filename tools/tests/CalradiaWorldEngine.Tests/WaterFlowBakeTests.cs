using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-133 step 4: the 2D bake's flow file as WaterRibbons reads it (water_flow_&lt;scene&gt;.tsv from
    /// tools/world/water_bake.py: write_flow; the colour packing is water_bake.encode_colour).</summary>
    public class WaterFlowBakeTests
    {
        // a row as water_bake.write_flow writes it: reach, i (its place in the reach), 5 colours, 5 speeds, 5 foams, 5 depths
        private const string Row3 = "0\t3\t00FF8000\t13FF80C8\t40F07AD9\t13FF80C8\t00FF8000\t0.000\t1.120\t1.400\t1.120\t0.000\t0.00\t0.08\t0.25\t0.08\t0.00\t0.000\t0.650\t0.900\t0.640\t0.010";

        [Fact]
        public void ParsesRowsAndSkipsCommentsAndBadRows()
        {
            var b = WaterFlowBake.Parse(new[] { "# water_flow v2", "# reach\ti", "", Row3, "1\t2\tnot\tenough" });
            Assert.Equal(1, b.Count);
            Assert.Equal(1, b.Bad);
            Assert.True(b.TryGet(0, 3, out var r));
            Assert.False(b.TryGet(0, 4, out _));
            Assert.Equal(0x40F07AD9u, r.Colours[2]);
            Assert.Equal(1.4f, r.Speed[2], 3);
            Assert.Equal(0.25f, r.Foam[2], 3);
            Assert.Equal(0.9f, r.Depth[2], 3);
        }

        [Fact]
        public void V1FileJoinedByLinePointIsRefused()
        {
            // v1 keyed rows by the line point k, which a fall's face and foot and the end caps share: a v1 row would land on
            // the wrong section, so none is kept
            var b = WaterFlowBake.Parse(new[] { "# water_flow v1 (R-133 step 4, water_bake.py)", "# reach\tk", Row3 });
            Assert.True(b.OldKeys);
            Assert.Equal(0, b.Count);
            Assert.False(b.TryGet(0, 3, out _));
            Assert.False(WaterFlowBake.Parse(new[] { "# water_flow v2", Row3 }).OldKeys);
        }

        [Fact]
        public void MeanSpeedOverWetVerticesOnly()
        {
            var b = WaterFlowBake.Parse(new[] { Row3 });
            b.TryGet(0, 3, out var r);
            // the left vertex (0.000 m) and the right (0.010 m, under 2 cm) are dry
            Assert.Equal((1.12f + 1.4f + 1.12f) / 3f, r.MeanWetSpeed, 4);
            Assert.Equal(0.25f, r.MaxFoam, 4);
        }

        [Fact]
        public void NativeGetsAlpha255OurShaderGetsTheBake()
        {
            var b = WaterFlowBake.Parse(new[] { Row3 });
            b.TryGet(0, 3, out var r);
            Assert.Equal(0xFFF07AD9u, WaterFlowBake.Vertex(r, 2, false, 1f));
            Assert.Equal(0x40F07AD9u, WaterFlowBake.Vertex(r, 2, true, 1f));
            Assert.Equal(0xFFFFFFFFu, WaterFlowBake.Vertex(null, 2, false, 1f));     // no bake, native: as today
        }

        [Fact]
        public void NeutralIsDownstreamWithoutFoam()
        {
            uint c = WaterFlowBake.Vertex(null, 0, true, 1.0f);
            Assert.Equal(0u, c >> 24);                    // never white: alpha is foam in our shader
            Assert.Equal(255u, (c >> 16) & 255);          // along +1
            Assert.Equal(128u, (c >> 8) & 255);           // across 0
            Assert.Equal((uint)System.Math.Round(255 * 0.675), c & 255);
            Assert.Equal(0u, WaterFlowBake.Neutral(0f) & 255);   // still water: no strength
            Assert.Equal(0x00FF80ACu, WaterFlowBake.Neutral(1f));  // = water_bake.encode_colour(1, 0, 1.0, 0) (test_water_bake: the same number)
        }
    }
}
