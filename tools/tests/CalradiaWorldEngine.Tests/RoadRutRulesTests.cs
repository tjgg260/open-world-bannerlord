using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// road_ruts (road phase 2, S5 11-26): the ruts table as road_decals.write_ruts writes it, the near query and the fade.
    /// </summary>
    public class RoadRutRulesTests
    {
        private const string Header = "# kind\tx\ty\tyaw_deg\thalf_length\thalf_width\ttexture\tu_scale\tv_scale\tu_offset\tv_offset (road_decals.rut_rows ...)";

        private static List<RoadRutRules.Piece> Table(out int bad) => RoadRutRules.Parse(new[]
        {
            Header,
            "road\t3928.80\t4679.20\t45.00\t4.00\t2.00\troad_mud_02_decal_d\t1.000\t1.000\t0.000\t0.000",
            "track\t3200.00\t3470.00\t180.00\t3.00\t0.22\tdecal_dirt_d\t1.000\t0.051\t0.000\t0.172",
            "track\t3200.00\t3471.50\t180.00\t3.00\t0.22\tdecal_dirt_d\t1.000\t0.051\t0.000\t0.172",
            "road\tx\t4679.20\t45.00\t4.00\t2.00\troad_mud_02_decal_d\t1\t1\t0\t0",
            "road\t1\t2\t3\t0\t2.00\troad_mud_02_decal_d\t1\t1\t0\t0",
            "road\t1\t2\t3\t4\t2.00\t\t1\t1\t0\t0",
            "",
        }, out bad);

        [Fact]
        public void Parse_ReadsRows_TheBandArgument_AndCountsBadOnes()
        {
            List<RoadRutRules.Piece> t = Table(out int bad);
            Assert.Equal(3, t.Count);
            Assert.Equal(3, bad);   // unreadable x, zero half length, no texture
            Assert.Equal("road", t[0].Kind);
            Assert.Equal(3928.8f, t[0].X, 2);
            Assert.Equal(45f, t[0].YawDeg, 2);
            Assert.Equal("decal_dirt_d", t[1].Texture);
            Assert.Equal(0.051f, t[1].Vs, 3);
            Assert.Equal(0.172f, t[1].Vo, 3);
        }

        [Fact]
        public void Parse_WithoutTheBandColumns_TakesTheWholeTexture()
        {
            List<RoadRutRules.Piece> t = RoadRutRules.Parse(new[] { "road\t1\t2\t3\t4\t2\troad_mud_02_decal_d" }, out int bad);
            Assert.Single(t);
            Assert.Equal(0, bad);
            Assert.Equal(1f, t[0].Us);
            Assert.Equal(1f, t[0].Vs);
            Assert.Equal(0f, t[0].Uo);
        }

        [Fact]
        public void Parse_TheAlphaColumn_ScalesAPiece_ClampedTo01_DefaultOne()
        {
            List<RoadRutRules.Piece> t = RoadRutRules.Parse(new[]
            {
                "hoof\t1\t2\t3\t3\t0.22\tdecal_dirt_d\t1.000\t0.055\t0.000\t0.037\t0.45",
                "road\t1\t2\t3\t3\t0.18\tdecal_dirt_d\t1.000\t0.082\t0.000\t0.783\t1.7",
                "road\t1\t2\t3\t3\t0.18\tdecal_dirt_d\t1.000\t0.082\t0.000\t0.783",
            }, out int bad);
            Assert.Equal(0, bad);
            Assert.Equal(0.45f, t[0].Alpha, 3);
            Assert.Equal(1f, t[1].Alpha);
            Assert.Equal(1f, t[2].Alpha);
            Assert.Equal(1f, t[0].Tint);
            List<RoadRutRules.Piece> u = RoadRutRules.Parse(new[] { "road\t1\t2\t3\t3\t0.32\troad_mud_02_decal_d\t1\t1\t0\t0\t1.00\t0.55" }, out int bad2);
            Assert.Equal(0, bad2);
            Assert.Equal(0.55f, u[0].Tint, 3);
        }

        [Fact]
        public void Near_FindsPiecesWithinTheRadius_NearestFirst_Capped()
        {
            var pieces = new List<RoadRutRules.Piece>();
            for (int i = 0; i < 100; i++) pieces.Add(new RoadRutRules.Piece { Kind = "road", X = i * 8f, Y = 0f, HalfLength = 4f, HalfWidth = 2f, Texture = "t" });
            var g = new RoadRutRules.Grid(pieces);
            List<int> near = g.Near(200f, 0f, 150f, 1000);
            Assert.Equal(pieces.Count(p => System.Math.Abs(p.X - 200f) <= 150f), near.Count);
            Assert.Equal(25, near[0]);              // x = 200: the nearest first
            Assert.True(near.All(i => System.Math.Abs(pieces[i].X - 200f) <= 150f));
            Assert.Equal(10, g.Near(200f, 0f, 150f, 10).Count);
            Assert.Empty(g.Near(5000f, 5000f, 150f, 10));
        }

        [Fact]
        public void Alpha_FullNear_FadesOverTheLastQuarter_ZeroPast()
        {
            Assert.Equal(1f, RoadRutRules.Alpha(50f, 150f));
            Assert.Equal(1f, RoadRutRules.Alpha(112.5f, 150f));
            Assert.Equal(0.5f, RoadRutRules.Alpha(131.25f, 150f), 3);
            Assert.Equal(0f, RoadRutRules.Alpha(150f, 150f));
            Assert.Equal(0f, RoadRutRules.Alpha(400f, 150f));
        }
    }
}
