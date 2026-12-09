using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>V2 on rivers: the river cells' texels, the edge under the banks and the waves' easing into the sea.</summary>
    public class WaterMaskRiversTests
    {
        private const int N = 64, Sea = 26;
        private const float Cell = 8f;
        private static int Code(byte[] px, int p) => (px[p * 4 + 1] << 8) | px[p * 4 + 2];

        /// <summary>A river 3 texels wide along row 30 (columns 10..40), from 30.0 m down to the sea's level, everything else class SEA.</summary>
        private static (byte[] px, byte[] kind) River(bool rivers)
        {
            var px = new byte[N * N * 4];
            var kind = new byte[N * N];
            for (int i = 0; i < N; i++)
            for (int j = 0; j < N; j++)
            {
                bool river = i >= 29 && i <= 31 && j >= 10 && j <= 40;
                float level = river ? Sea + 0.1f * (40 - j) : float.NaN;
                bool perched = WaterMaskCode.Write(px, (i * N + j) * 4, level, river ? WaterFieldReader.L : WaterFieldReader.Sea, 0,
                    river ? WaterFieldReader.FlagRibbon : 0, WaterMaskCode.LevelCode(Sea), rivers);
                Assert.Equal(river && rivers, perched);
                kind[i * N + j] = perched ? WaterMaskRivers.River : WaterMaskRivers.None;
            }
            return (px, kind);
        }

        [Fact]
        public void Off_a_river_cell_is_written_as_the_sea()
        {
            var (px, _) = River(false);
            Assert.Equal(WaterMaskCode.LevelCode(Sea), Code(px, 30 * N + 20));
            Assert.Equal(0, px[(30 * N + 20) * 4 + 3]);
        }

        [Fact]
        public void On_it_has_its_own_level_and_is_calm()
        {
            var (px, _) = River(true);
            Assert.Equal(WaterMaskCode.LevelCode(Sea + 2f), Code(px, 30 * N + 20));
            Assert.Equal(1, px[(30 * N + 20) * 4 + 3]);
        }

        [Fact]
        public void A_river_on_G_water_is_calm_too()
        {
            var px = new byte[4];
            Assert.True(WaterMaskCode.Write(px, 0, 30f, WaterFieldReader.G, 255, WaterFieldReader.FlagRibbon, 1, true));
            Assert.Equal(1, px[3]);
            Assert.True(WaterMaskCode.Write(px, 0, 30f, WaterFieldReader.G, 255, 0, 1, true));
            Assert.Equal(255, px[3]);
        }

        [Fact]
        public void The_edge_is_one_texel_round_the_river()
        {
            var (_, kind) = River(true);
            var edge = WaterMaskRivers.Edge(kind, N);
            Assert.Equal(2 * (31 + 2) + 2 * 3, edge.Count);
            Assert.All(edge, p => Assert.Equal(WaterMaskRivers.None, kind[p]));
        }

        [Fact]
        public void A_bank_takes_the_level_beside_it_and_the_sea_keeps_its_own()
        {
            var (px, kind) = River(true);
            var edge = WaterMaskRivers.Edge(kind, N);
            var sea = edge.Select(p => p % N == 41).ToArray();
            WaterMaskRivers.Finish(px, kind, N, Cell, edge, sea, 200f);
            int bank = 28 * N + 20, mouth = 30 * N + 41;
            Assert.InRange(Code(px, bank) - WaterMaskCode.LevelCode(Sea + 2f), -1, 1);
            Assert.True(WaterMaskCode.Perched(px[bank * 4 + 3], Code(px, bank)));
            Assert.Equal(WaterMaskCode.LevelCode(Sea), Code(px, mouth));
            Assert.Equal(0, px[mouth * 4 + 3]);
        }

        [Fact]
        public void The_waves_ease_from_the_sea_to_calm_over_the_distance()
        {
            var (px, kind) = River(true);
            var edge = WaterMaskRivers.Edge(kind, N);
            var sea = edge.Select(p => p % N == 41).ToArray();
            WaterMaskRivers.Finish(px, kind, N, Cell, edge, sea, 200f);
            byte W(int j) => px[(30 * N + j) * 4 + 3];
            Assert.True(W(40) > 245);
            for (int j = 12; j <= 40; j++) Assert.True(W(j) >= W(j - 1), $"column {j}: {W(j)} after {W(j - 1)}");
            Assert.InRange(W(40 - 12), 100, 160);      // about half way
            Assert.Equal(1, W(40 - 26));               // past 200 m: calm
        }

        [Fact]
        public void No_sea_beside_it_stays_calm_everywhere()
        {
            var (px, kind) = River(true);
            var edge = WaterMaskRivers.Edge(kind, N);
            WaterMaskRivers.Finish(px, kind, N, Cell, edge, new bool[edge.Count], 200f);
            for (int p = 0; p < N * N; p++) Assert.True(px[p * 4 + 3] <= 1);
        }

        [Fact]
        public void A_river_across_the_window_seam_is_one_river()
        {
            var px = new byte[N * N * 4];
            var kind = new byte[N * N];
            foreach (int j in new[] { N - 2, N - 1, 0, 1 })
            {
                WaterMaskCode.Write(px, (5 * N + j) * 4, 30f, WaterFieldReader.L, 0, WaterFieldReader.FlagRibbon, 1, true);
                kind[5 * N + j] = WaterMaskRivers.River;
            }
            var edge = WaterMaskRivers.Edge(kind, N);
            Assert.Equal(2 * 6 + 2, edge.Count);
            WaterMaskRivers.Finish(px, kind, N, Cell, edge, edge.Select(p => p == 5 * N + 2).ToArray(), 200f);
            Assert.True(px[(5 * N + N - 2) * 4 + 3] > 1);
        }
    }
}
