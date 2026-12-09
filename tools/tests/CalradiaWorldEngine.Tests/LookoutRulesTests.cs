using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The land's lookouts (R-125, alive_places_land_lookouts): the table's reading and the cairn on each top.</summary>
    public class LookoutRulesTests
    {
        private const string Header = "# land_lookouts v1 frame scene 11396.000 16280.000 sp=12.7188 (lookouts_table.py)\n# id\tx\ty\tz\tradius\tsight_mean\tsight_min\troad_m\trise_m";

        [Fact]
        public void TheTablesRowsAreRead()
        {
            string text = Header + "\nlk_0\t4006.4\t2670.9\t89.38\t6\t2475\t801\t130\t86\nlk_1\t8000.1\t4998.5\t93.38\t6\t2122\t394\t109\t88\n";
            var rows = LookoutRules.Parse(text.Split('\n'), out int problems);
            Assert.Equal(0, problems);
            Assert.Equal(2, rows.Count);
            Assert.Equal("lk_0", rows[0].Id);
            Assert.Equal(4006.4f, rows[0].X, 1);
            Assert.Equal(2670.9f, rows[0].Y, 1);
            Assert.Equal(89.38f, rows[0].Z, 2);
            Assert.Equal(6f, rows[0].Radius);
            Assert.Equal(130f, rows[0].RoadMetres);
        }

        [Theory]
        [InlineData("lk_0\t4006.4\t2670.9\t89.38\t6\t2475\t801\t130")]                    // a column short
        [InlineData("lk_0\tx\t2670.9\t89.38\t6\t2475\t801\t130\t86")]                      // not a number
        [InlineData("lk_0\t4006.4\t2670.9\t89.38\t0\t2475\t801\t130\t86")]                 // no radius
        [InlineData("lk_0\t4006.4\t2670.9\t89.38\t900\t2475\t801\t130\t86")]               // a radius that is not a cairn's
        [InlineData("lk_0\t-5\t2670.9\t89.38\t6\t2475\t801\t130\t86")]                     // off the window
        [InlineData("lk_0\tNaN\t2670.9\t89.38\t6\t2475\t801\t130\t86")]
        [InlineData("\t4006.4\t2670.9\t89.38\t6\t2475\t801\t130\t86")]                     // no id
        public void ABadRowIsCountedAndLeftOut(string row)
        {
            var rows = LookoutRules.Parse(new[] { Header, row }, out int problems);
            Assert.Empty(rows);
            Assert.Equal(1, problems);
        }

        /// <summary>v2 (vc9 run 20261127_074415): the road a lookout is seen from -- where a rider on it is first told of it, where it passes nearest.</summary>
        [Fact]
        public void AVersionTwoRowCarriesTheRoadItIsSeenFrom()
        {
            // lk_1 of vc9's heights, as lookouts_table.py v2 writes it
            var rows = LookoutRules.Parse(new[] { "lk_1\t1488.1\t4324.4\t125.79\t6\t2077\t801\t81\t113\t1522.9\t4483.1\t162\t1545.5\t4381.4" }, out int problems);
            Assert.Equal(0, problems);
            Assert.Single(rows);
            Assert.True(rows[0].HasRoad);
            Assert.Equal(1522.9f, rows[0].ToldX, 1);
            Assert.Equal(4483.1f, rows[0].ToldY, 1);
            Assert.Equal(162f, rows[0].ToldMetres);
            Assert.Equal(1545.5f, rows[0].PassX, 1);
            Assert.Equal(4381.4f, rows[0].PassY, 1);
        }

        [Fact]
        public void AVersionOneRowHasNoRoad()
        {
            var rows = LookoutRules.Parse(new[] { "lk_0\t4006.4\t2670.9\t89.38\t6\t2475\t801\t130\t86" }, out int problems);
            Assert.Equal(0, problems);
            Assert.False(rows[0].HasRoad);
            Assert.True(float.IsNaN(rows[0].ToldX));
            Assert.Empty(LookoutRules.ChordRide(rows[0]));
        }

        [Theory]
        [InlineData("lk_1\t1488.1\t4324.4\t125.79\t6\t2077\t801\t81\t113\tx\t4483.1\t162\t1545.5\t4381.4")]
        [InlineData("lk_1\t1488.1\t4324.4\t125.79\t6\t2077\t801\t81\t113\t1522.9\t4483.1\t162\t1545.5\tNaN")]
        public void ABadRoadFieldIsCountedAndLeftOut(string row)
        {
            var rows = LookoutRules.Parse(new[] { row }, out int problems);
            Assert.Empty(rows);
            Assert.Equal(1, problems);
        }

        /// <summary>The chord ride: 150 m out beyond the told point, the told point, the road's nearest point, 120 m on -- one straight line.</summary>
        [Fact]
        public void TheChordRideRunsFromBeyondTheToldPointPastTheNearest()
        {
            var r = LookoutRules.Parse(new[] { "lk_9\t1000\t1000\t50\t6\t2000\t500\t80\t60\t1000\t1240\t250\t1000\t1080" }, out _)[0];
            var line = LookoutRules.ChordRide(r);
            Assert.Equal(4, line.Count);
            Assert.Equal((1000f, 1390f), (line[0].X, line[0].Y));
            Assert.Equal((1000f, 1240f), (line[1].X, line[1].Y));
            Assert.Equal((1000f, 1080f), (line[2].X, line[2].Y));
            Assert.Equal((1000f, 960f), (line[3].X, line[3].Y));
        }

        [Fact]
        public void ASecondRowOfTheSameIdIsLeftOut()
        {
            var rows = LookoutRules.Parse(new[] { "lk_0\t1\t1\t1\t6\t1\t1\t1\t1", "lk_0\t2\t2\t2\t6\t1\t1\t1\t1" }, out int problems);
            Assert.Single(rows);
            Assert.Equal(1, problems);
        }

        [Fact]
        public void NoFileIsNoRows()
        {
            var rows = LookoutRules.Parse(new string[0], out int problems);
            Assert.Empty(rows);
            Assert.Equal(0, problems);
        }

        [Theory]
        [InlineData("battania", "stone_pile_green_a")]
        [InlineData("sturgia", "stone_pile_green_b")]
        [InlineData("nord", "nord_rock_pile_03")]
        [InlineData("empire", "stone_pile_b")]
        [InlineData("aserai", "stone_pile_desert_a")]
        [InlineData("khuzait", "stone_pile_c")]
        [InlineData("vlandia", "stone_pile_a")]
        [InlineData("", "stone_pile_a")]
        [InlineData(null, "stone_pile_a")]
        [InlineData("neverheardof", "stone_pile_a")]
        public void EachCultureHasItsHeapAndAnUnknownOneTheVlandian(string culture, string prefab) => Assert.Equal(prefab, LookoutRules.CairnPrefab(culture));

        [Fact]
        public void ACairnIsTheSameEveryTime()
        {
            var a = LookoutRules.Cairn("lk_3");
            var b = LookoutRules.Cairn("lk_3");
            Assert.Equal(a.Select(p => p.Dx), b.Select(p => p.Dx));
            Assert.Equal(a.Select(p => p.Dy), b.Select(p => p.Dy));
            Assert.Equal(a.Select(p => p.Yaw), b.Select(p => p.Yaw));
            Assert.Equal(a.Select(p => p.Scale), b.Select(p => p.Scale));
            var c = LookoutRules.Cairn("lk_4");
            Assert.NotEqual(a[1].Dx, c[1].Dx);
        }

        [Fact]
        public void ACairnIsABigHeapOnTheTopAndThreeLesserRoundIt()
        {
            for (int k = 0; k < 20; k++)
            {
                var p = LookoutRules.Cairn("lk_" + k);
                Assert.Equal(4, p.Length);
                Assert.Equal(0f, p[0].Dx);
                Assert.Equal(0f, p[0].Dy);
                Assert.InRange(p[0].Scale, 1.1f, 1.4f);
                for (int i = 1; i < 4; i++)
                {
                    float d = (float)Math.Sqrt(p[i].Dx * p[i].Dx + p[i].Dy * p[i].Dy);
                    Assert.InRange(d, 1.19f, 2.01f);
                    Assert.InRange(p[i].Scale, 0.5f, 0.85f);
                    Assert.True(p[i].Scale < p[0].Scale);
                }
            }
        }

        [Theory]
        [InlineData(100f, false, true)]
        [InlineData(320f, false, true)]
        [InlineData(330f, false, false)]
        [InlineData(330f, true, true)]
        [InlineData(380f, true, true)]
        [InlineData(390f, true, false)]
        public void ACairnIsRaisedNearAndKeptALittleBeyond(float metres, bool shown, bool expected) => Assert.Equal(expected, LookoutRules.Show(metres, shown));
    }
}
