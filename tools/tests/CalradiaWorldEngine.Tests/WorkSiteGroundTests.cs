using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// Countryside work spots on the terrain (src/Gameplay/Alive/WorkSiteGround.cs, worksite_ground, R-140). Off, a spot is
    /// AlivePeople.Ground of the navmesh probe point, 0.35 m above the terrain, and every work-site prop floated by that.
    /// </summary>
    public class WorkSiteGroundTests
    {
        [Theory]
        [InlineData(100f)]
        [InlineData(-3.25f)]
        [InlineData(812.6f)]
        public void Off_the_spot_floats_0_35_m_as_before_and_on_it_stands_on_the_terrain(float terrain)
        {
            float probe = terrain + WorkSiteGround.ProbeLift;   // what Ambush.Hiding.OnNavmesh returns
            Assert.Equal(terrain + 0.35f, WorkSiteGround.SpotZ(probe, terrain, false), 3);
            Assert.Equal(terrain, WorkSiteGround.SpotZ(probe, terrain, true));
        }

        [Fact]
        public void Off_is_AlivePeople_Ground_bit_for_bit_terrain_well_above_wins()
        {
            Assert.Equal(20f, WorkSiteGround.SpotZ(10f, 20f, false));            // h > p.z + 3: h
            Assert.Equal(10.05f, WorkSiteGround.SpotZ(10f, 12.9f, false));       // else p.z + 0.05
        }

        [Fact]
        public void The_lifts_are_the_ones_the_game_code_uses()
        {
            string probe = StubShapeTests.Source(@"Gameplay\Ambush\Detection.cs");
            Assert.Matches(new Regex(@"GetTerrainHeight\(q, true\) \+ 0\.3f"), probe);
            Assert.Equal(0.3f, WorkSiteGround.ProbeLift);
            string ground = StubShapeTests.Source(@"Gameplay\Alive\AliveSpots.cs");
            Assert.Matches(new Regex(@"h > p\.z \+ 3f \? h : p\.z \+ 0\.05f"), ground);
            Assert.Equal(0.05f, WorkSiteGround.GroundLift);
        }

        [Fact]
        public void Layout_uses_the_rule_only_behind_the_switch()
        {
            string s = StubShapeTests.Source(@"Gameplay\Alive\WorkSites.cs");
            Assert.Matches(new Regex(@"At = BattleSettings\.WorksiteGround\s*\?\s*new Vec3\(g\.x, g\.y, WorkSiteGround\.SpotZ\(g\.z, FineGround\.Spot\(m\.Scene, g\.AsVec2\), true\)\)\s*:\s*AlivePeople\.Ground\(m, g\)"), s);
        }

        // worksite_slope (D137). The heights are vc13's coarse terrain (GetTerrainHeight) under the props, measured offline
        // by the r140 lane on vc13: castle_village_EW4_2's vine cart and castle_village_V1_1's quarry cart.
        [Fact]
        public void Slope_gentle_ground_settles_each_prop_by_the_rise_under_it()
        {
            var dz = new float[3];
            Assert.True(WorkSiteGround.SettleChildren(57.69f, new[] { 57.60f, 57.69f, 57.74f }, dz));   // EW4_2 vines site 5
            Assert.Equal(-0.09f, dz[0], 3);
            Assert.Equal(0f, dz[1], 3);
            Assert.Equal(0.05f, dz[2], 3);
        }

        [Fact]
        public void Slope_too_steep_refuses_the_spot()
        {
            var dz = new float[3];
            Assert.False(WorkSiteGround.SettleChildren(35.72f, new[] { 36.32f, 36.05f, 36.14f }, dz));  // V1_1 quarry site 39: 0.6 m up
            Assert.False(WorkSiteGround.SettleChildren(10f, new[] { 10.1f, 9.74f }, dz));                  // 0.26 m down
            Assert.True(WorkSiteGround.SettleChildren(10f, new[] { 10.25f, 9.75f }, dz));                  // the step itself is kept
        }

        [Fact]
        public void Slope_no_props_or_a_missing_height()
        {
            Assert.True(WorkSiteGround.SettleChildren(10f, new float[0], new float[0]));
            Assert.False(WorkSiteGround.SettleChildren(float.NaN, new[] { 10f }, new float[1]));
            Assert.False(WorkSiteGround.SettleChildren(10f, new[] { float.NaN }, new float[1]));
            Assert.Equal(0.25f, WorkSiteGround.SlopeMaxStep);
        }

        [Fact]
        public void Slope_is_wired_behind_both_switches_and_only_for_work_spots_on_the_terrain()
        {
            string life = StubShapeTests.Source(@"Gameplay\Alive\WorkLife.cs");
            Assert.Matches(new Regex(@"if \(BattleSettings\.WorksiteSlope && pt\.Spot\.OnTerrain && !SettleOnSlope\(pt\)\)"), life);
            Assert.Matches(new Regex(@"WorkSiteGround\.SettleChildren\(root, h, dz\)"), life);
            Assert.Matches(new Regex(@"GetFirstScriptOfType<StandingPoint>\(\) == null"), life);
            string sites = StubShapeTests.Source(@"Gameplay\Alive\WorkSites.cs");
            Assert.Single(Regex.Matches(sites, @"OnTerrain = BattleSettings\.WorksiteGround"));
        }
    }
}
