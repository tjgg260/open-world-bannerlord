using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Naval;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Naval.PortageRouteRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The portage a test word asks of a world (Gameplay/Naval/PortageRouteRules.cs, compiled here unchanged; play:riverportage
    /// calls it): two shores at the sea's level with a neck of land between them that rises into a ridge men can haul over.
    /// The worlds here are made of plain height functions; the sea lies at 0.
    /// </summary>
    public class PortageRouteRulesTests
    {
        private const float Sea = 0f;

        /// <summary>A neck of land along y, 300 m across (|x| &lt; 150), 2 m high at its shores rising to 2 + <paramref name="ridge"/>
        /// m on its spine; the sea either side.</summary>
        private static Func<float, float, float> Neck(float ridge, float half = 150f) =>
            (x, y) => Math.Abs(x) < half ? 2f + ridge * (1f - Math.Abs(x) / half) : -5f;

        private static Shore At(float landX, float landY, float waterX, float waterY, float level = Sea, bool river = false, float landZ = 3f) =>
            new Shore { LandX = landX, LandY = landY, LandZ = landZ, WaterX = waterX, WaterY = waterY, Level = level, River = river };

        private static readonly Shore West = At(-140f, 0f, -170f, 0f), East = At(140f, 0f, 170f, 0f);

        [Fact]
        public void A_neck_with_a_ridge_is_a_portage()
        {
            var t = new Tally();
            List<Pick> p = Choose(new[] { West, East }, Neck(15f), Sea, null, 4, t);
            Assert.Single(p);
            Assert.InRange(p[0].Land, 279f, 281f);
            Assert.InRange(p[0].Rise, 12f, 15f);
            Assert.True(p[0].Grade < MaxGrade, $"grade {p[0].Grade}");
            Assert.Equal(1, t.Good);
            Assert.Equal(1, t.Pairs);
        }

        [Fact]
        public void A_flat_neck_has_no_ridge()
        {
            var t = new Tally();
            Assert.Empty(Choose(new[] { West, East }, Neck(1f), Sea, null, 4, t));
            Assert.Equal(1, t.Flat);
        }

        [Fact]
        public void A_cliff_is_too_steep_to_haul_over()
        {
            var t = new Tally();
            Assert.Empty(Choose(new[] { West, East }, Neck(100f), Sea, null, 4, t));
            Assert.Equal(1, t.Steep);
        }

        [Fact]
        public void Water_above_the_sea_floats_no_ship()
        {
            var t = new Tally();
            Assert.Empty(Choose(new[] { At(-140f, 0f, -170f, 0f, level: 40f), East }, Neck(15f), Sea, null, 4, t));
            Assert.Equal(1, t.Upland);
            Assert.Equal(0, t.Pairs);
        }

        [Fact]
        public void A_shore_by_a_port_would_dock_not_haul()
        {
            var t = new Tally();
            Assert.Empty(Choose(new[] { West, East }, Neck(15f), Sea, new List<float[]> { new[] { 500f, 200f } }, 4, t));
            Assert.Equal(1, t.NearPort);
        }

        [Fact]
        public void Too_near_and_too_far()
        {
            var t = new Tally();
            Assert.Empty(Choose(new[] { At(-50f, 0f, -170f, 0f), At(50f, 0f, 170f, 0f) }, Neck(15f), Sea, null, 4, t));
            Assert.Equal(1, t.TooNear);
            t = new Tally();
            Assert.Empty(Choose(new[] { At(-290f, 0f, -320f, 0f), At(290f, 0f, 320f, 0f) }, Neck(15f, 300f), Sea, null, 4, t));
            Assert.Equal(1, t.TooFar);
        }

        [Fact]
        public void A_channel_through_the_neck_is_wet_ground()
        {
            Func<float, float, float> cut = (x, y) => Math.Abs(x) < 10f ? -5f : Neck(15f)(x, y);
            var t = new Tally();
            Assert.Empty(Choose(new[] { West, East }, cut, Sea, null, 4, t));
            Assert.Equal(1, t.Wet);
        }

        [Fact]
        public void Two_shores_on_one_open_coast_are_a_sail_not_a_portage()
        {
            // Land for x < 0 with a hill at y = 0 by the shore; the sea for x >= 0. The walk crosses the hill, the water line
            // between the two ships (x = 10) is open sea all the way.
            Func<float, float, float> coast = (x, y) => x < 0f ? 2f + 15f * (float)Math.Exp(-(y * y) / (2f * 50f * 50f)) : -5f;
            var t = new Tally();
            Assert.Empty(Choose(new[] { At(-10f, -150f, 10f, -150f), At(-10f, 150f, 10f, 150f) }, coast, Sea, null, 4, t));
            Assert.Equal(1, t.OneWater);
        }

        [Fact]
        public void A_river_shore_comes_first_and_is_the_launch_end()
        {
            // On a 400 m neck: a coast pair across it, and a pair whose east end is a river's, 18 m longer: the river pair wins,
            // launched from its river end.
            Shore w = At(-190f, 0f, -220f, 0f), e = At(190f, 0f, 220f, 0f), riverEast = At(190f, 120f, 220f, 120f, river: true);
            Shore[] shores = { w, e, riverEast };
            List<Pick> p = Choose(shores, Neck(15f, 200f), Sea, null, 4, new Tally());
            Assert.True(p.Count >= 2, $"{p.Count} picks");
            Assert.Equal(2, p[0].A);
            Assert.True(shores[p[0].A].River);
        }

        [Fact]
        public void One_pick_per_launch_shore()
        {
            // West to each of three east shores is one launch shore three times: kept once. West2 to East is a second launch shore.
            Shore[] shores = { West, East, At(140f, 60f, 170f, 60f), At(140f, -60f, 170f, -60f), At(-140f, 200f, -170f, 200f) };
            List<Pick> p = Choose(shores, Neck(15f), Sea, null, 8, new Tally());
            var seen = new HashSet<int>();
            foreach (Pick q in p) Assert.True(seen.Add(q.A), $"launch shore {q.A} twice");
            Assert.True(p.Count >= 2, $"{p.Count} picks");
        }

        [Fact]
        public void The_tally_says_why()
        {
            var t = new Tally();
            Choose(new[] { West, East }, Neck(1f), Sea, null, 4, t);
            Assert.Contains("1 no ridge", t.ToString());
        }
    }
}
