using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// spot_fine_ground (R-140, D137/D150): the fine ground read from terrain_fine_&lt;scene&gt; node files (src/Gameplay/World/
    /// FineGroundRules.cs), as tools/world/inspector/grounds.fine reads them, and its wiring into WorkSites, WorkLife and LandMarks.
    /// </summary>
    public class FineGroundTests
    {
        // A 2 x 1 scene of 64 m nodes, V = 65 (1 m grid), heights 0..655.35 (0.01 m a step). Node (0,0): h = 10 + 0.5 x (a slope up
        // east); node (1,0): flat 40. Files are x-major: h[xi * V + yi].
        private const int V = 65;
        private static byte[] Node(Func<int, int, float> h)
        {
            var b = new byte[V * V * 2];
            for (int xi = 0; xi < V; xi++)
                for (int yi = 0; yi < V; yi++)
                {
                    int u = (int)Math.Round(h(xi, yi) / 0.01f);
                    b[2 * (xi * V + yi)] = (byte)(u & 255);
                    b[2 * (xi * V + yi) + 1] = (byte)(u >> 8);
                }
            return b;
        }

        private static FineGroundRules Scene(Dictionary<(int, int), byte[]> files, List<string> reads = null)
        {
            return new FineGroundRules(64f, 2, 1, V, 0f, 655.35f, (x, y, off, n) =>
            {
                reads?.Add($"{x}_{y}@{off}");
                if (!files.TryGetValue((x, y), out byte[] f) || off + n > f.Length) return null;
                var r = new byte[n];
                Array.Copy(f, off, r, 0, n);
                return r;
            });
        }

        private static readonly Dictionary<(int, int), byte[]> Files = new Dictionary<(int, int), byte[]>
        {
            [(0, 0)] = Node((xi, yi) => 10f + 0.5f * xi),
            [(1, 0)] = Node((xi, yi) => 40f),
        };

        [Fact]
        public void Reads_the_grid_x_major_and_bilinear_between_vertices()
        {
            FineGroundRules g = Scene(Files);
            Assert.Equal(10f, g.At(0f, 0f), 2);
            Assert.Equal(20f, g.At(20f, 33f), 2);       // x-major: the slope is along x, not y
            Assert.Equal(20.25f, g.At(20.5f, 7.3f), 2);   // between vertices
            Assert.Equal(40f, g.At(64f, 10f), 2);        // the next node's own file
            Assert.Equal(40f, g.At(100.7f, 63.9f), 2);
        }

        [Fact]
        public void No_file_or_off_the_scene_is_NaN_so_the_game_falls_back_to_the_terrain()
        {
            FineGroundRules g = Scene(new Dictionary<(int, int), byte[]> { [(0, 0)] = Files[(0, 0)] });
            Assert.True(float.IsNaN(g.At(80f, 10f)));     // node (1,0) has no file (a sea node)
            Assert.True(float.IsNaN(g.At(-1f, 10f)));
            Assert.True(float.IsNaN(g.At(10f, 64.5f)));   // off the scene's one row of nodes
            Assert.False(float.IsNaN(g.At(10f, 10f)));
        }

        [Fact]
        public void A_block_is_read_once_and_kept()
        {
            var reads = new List<string>();
            FineGroundRules g = Scene(Files, reads);
            g.At(3f, 3f);
            int first = reads.Count;
            g.At(5f, 9f);       // same 32 x 32 block
            Assert.Equal(first, reads.Count);
            Assert.Equal(1, g.BlocksRead);
            Assert.Equal(FineGroundRules.Block, first);   // one read a row of the block
        }

        [Fact]
        public void Meta_reads_the_world_lanes_meta_txt()
        {
            (int v, float hmin, float hmax) = FineGroundRules.Meta(new[] { "level 10", "V 1025", "hmin -46.401", "hmax 250.019", "quad 1.589844" });
            Assert.Equal(1025, v);
            Assert.Equal(-46.401f, hmin, 3);
            Assert.Equal(250.019f, hmax, 3);
        }

        [Fact]
        public void Wired_behind_the_switch_into_spots_slopes_and_land_marks()
        {
            string fg = StubShapeTests.Source(@"Gameplay\World\FineGround.cs");
            Assert.Matches(new Regex(@"Spot\(Scene scene, Vec2 p\) => BattleSettings\.SpotFineGround \? Height\(scene, p\) : scene\.GetTerrainHeight\(p, true\)"), fg);
            string sites = StubShapeTests.Source(@"Gameplay\Alive\WorkSites.cs");
            Assert.Matches(new Regex(@"WorkSiteGround\.SpotZ\(g\.z, FineGround\.Spot\(m\.Scene, g\.AsVec2\), true\)"), sites);
            string life = StubShapeTests.Source(@"Gameplay\Alive\WorkLife.cs");
            Assert.Equal(2, Regex.Matches(life, @"FineGround\.Spot\(scene, (pt\.Entity|kids\[i\])\.GlobalPosition\.AsVec2\)").Count);
            string marks = StubShapeTests.Source(@"Gameplay\Alive\LandMarks.cs");
            Assert.Matches(new Regex(@"m\.origin = new Vec3\(at\.x, at\.y, FineGround\.Spot\(Mission\.Scene, at\)\)"), marks);
            Assert.Matches(new Regex(@"BattleSettings\.SpotFineGround && key\.StartsWith\(""#spoil"""), marks);
        }
    }
}
