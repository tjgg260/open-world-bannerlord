using System;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The water field's frame: a window's field with its origin in map metres is refused, and moved to scene metres on request,
    /// its vectors with it. The lookup's own arithmetic on the header (WaterField.Lookup's first lines) says whether a point lies in it.</summary>
    public class WaterFieldFrameTests
    {
        private const float Cx = 11396f, Cy = 16280f, Lat = 8f;
        private const uint Tiles = 39;                                   // rm89's window: 39 x 39 tiles of 256 m

        private static byte[] Header(float ox, float oy)
        {
            var d = new byte[64];
            void F32(int at, float v) => BitConverter.GetBytes(v).CopyTo(d, at);
            void U32(int at, uint v) => BitConverter.GetBytes(v).CopyTo(d, at);
            new byte[] { (byte)'C', (byte)'W', (byte)'W', (byte)'F' }.CopyTo(d, 0);
            U32(4, 2); F32(8, 26.9f); F32(12, Lat); U32(16, 32); U32(20, Tiles); U32(24, Tiles); F32(28, ox); F32(32, oy);
            return d;
        }

        /// <summary>The cell the lookup reads for (x, y), or null: outside the field (a miss: the sea).</summary>
        private static (long, long)? Cell(byte[] d, float x, float y)
        {
            double lat = BitConverter.ToSingle(d, 12);
            double fx = ((double)x - BitConverter.ToSingle(d, 28)) / lat, fy = ((double)y - BitConverter.ToSingle(d, 32)) / lat;
            if (!(fx >= 0.0) || !(fy >= 0.0) || fx >= 32.0 * BitConverter.ToUInt32(d, 20) || fy >= 32.0 * BitConverter.ToUInt32(d, 24)) return null;
            return ((long)fy, (long)fx);
        }

        [Fact]
        public unsafe void A_spot_inside_the_window_misses_at_a_map_origin_and_the_game_says_so()
        {
            byte[] d = Header(Cx, Cy);
            Assert.Null(Cell(d, 7555.7f, 5050.1f));                      // the river above Sargot's mouth, as the game asks
            Assert.NotNull(Cell(d, 7555.7f + Cx, 5050.1f + Cy));
            fixed (byte* p = d) Assert.Contains("origin (11396, 16280)", WaterFieldFrame.Error(p));
        }

        [Fact]
        public unsafe void Moved_to_scene_metres_it_reads_the_same_cells()
        {
            byte[] map = Header(Cx, Cy), scene = Header(Cx, Cy);
            fixed (byte* p = scene)
            {
                Assert.True(WaterFieldFrame.ToScene(p, Cx, Cy));
                Assert.Null(WaterFieldFrame.Error(p));
                Assert.False(WaterFieldFrame.ToScene(p, Cx, Cy));        // once: an origin of 0, 0 is never moved
            }
            Assert.Equal(Header(0f, 0f), scene);
            for (float x = 3.3f; x < 9984f; x += 997.7f)
            for (float y = 1.1f; y < 9984f; y += 811.9f)
            {
                Assert.NotNull(Cell(scene, x, y));
                Assert.Equal(Cell(map, x + Cx, y + Cy), Cell(scene, (x + Cx) - Cx, (y + Cy) - Cy));
            }
        }

        [Theory]
        [InlineData(0f, 0f, 0f, 0f)]
        [InlineData(0f, 0f, 11396f, 16280f)]
        [InlineData(11396f, 16280f, 0f, 0f)]
        [InlineData(11396f, 16280f, 11396f, 16000f)]
        [InlineData(-100.5f, 37.25f, 11396f, 16280f)]
        public unsafe void Another_origin_is_left_alone(float ox, float oy, float cx, float cy)
        {
            byte[] d = Header(ox, oy);
            fixed (byte* p = d) Assert.False(WaterFieldFrame.ToScene(p, cx, cy));
            Assert.Equal(Header(ox, oy), d);
        }

        [Fact]
        public unsafe void A_full_map_is_in_the_scenes_frame()
        {
            byte[] d = Header(0f, 0f);
            fixed (byte* p = d) Assert.Null(WaterFieldFrame.Error(p));
        }

        [Fact]
        public void The_vectors_move_with_it_and_nothing_else_does()
        {
            var raw = new byte[12 + 16 * 3];
            BitConverter.GetBytes(3).CopyTo(raw, 8);
            for (int i = 0; i < 3; i++)
            {
                BitConverter.GetBytes(Cx + 10f * i).CopyTo(raw, 12 + 16 * i);
                BitConverter.GetBytes(Cy + 20f * i).CopyTo(raw, 16 + 16 * i);
                BitConverter.GetBytes(29.93f).CopyTo(raw, 20 + 16 * i);
                raw[24 + 16 * i] = 2;
            }
            WaterFieldFrame.VectorsToScene(raw, Cx, Cy);
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(10f * i, BitConverter.ToSingle(raw, 12 + 16 * i));
                Assert.Equal(20f * i, BitConverter.ToSingle(raw, 16 + 16 * i));
                Assert.Equal(29.93f, BitConverter.ToSingle(raw, 20 + 16 * i));
                Assert.Equal(2, raw[24 + 16 * i]);
            }
        }
    }
}
