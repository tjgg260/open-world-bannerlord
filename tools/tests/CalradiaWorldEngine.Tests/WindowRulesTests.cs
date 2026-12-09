using System;
using System.Collections.Generic;
using System.IO;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>window_guard (Logic/WindowRules): the hero is never put beyond the land a window world holds. The audit of 2026-11-27 (gap1/gap4, sev 1):
    /// a real new game opened the world at the culture's starting point, and only Vlandia's and Battania's are in the rm89 valley. The numbers are the real
    /// ones: vc11's terrain element, its frame (native_scene_map: scale 50, cx0 11396, cy0 16280) and War Sails' starts (NavalDLC_SandBoxCore_SPCultures.xslt).</summary>
    public class WindowRulesTests
    {
        private const string Vc11Terrain = "<terrain enabled=\"true\" node_dimension_x=\"6\" node_dimension_y=\"6\" node_size=\"1628.000\" lod_multiplier=\"3.000\" min_height=\"-46.401\" max_height=\"250.019\">";

        private static readonly WindowBox Vc11 = WindowRules.FromTerrainElement(Vc11Terrain);

        /// <summary>LivingWorld.MapToScene through vc11's frame.</summary>
        private static (float x, float y) Scene(float mapX, float mapY) => (mapX * 50f - 11396f, mapY * 50f - 16280f);

        private static bool In((float x, float y) p) => WindowRules.Inside(Vc11, p.x, p.y);

        // The valley's towns at their gates (town_V1 as the runs spawn there, 20261127_184711 "spawned at scene (4209,4604)"; the others from
        // native_settlements_cwe_naval_rm89vc11.tsv), a castle, and a town far beyond the valley.
        private static List<StartSite> Vc11Sites() => new List<StartSite>
        {
            new StartSite("town_EW1", "Saneopa", true, 8113.75f, 4092.19f),
            new StartSite("town_V1", "Sargot", true, 4209f, 4604f),
            new StartSite("town_V7", "Ostican", true, 4129.71f, 2589.73f),
            new StartSite("town_B5", "Marunath", true, 5663.87f, 8242.55f),
            new StartSite("town_B2", "Dunglanys", true, 7054.30f, 9568.08f),
            new StartSite("castle_V2", "Hongard Castle", false, 161.94f, 5000f),
            new StartSite("town_EN1", "Lycaron", true, 20000f, 20000f),
        };

        [Fact]
        public void The_land_is_the_scenes_terrain()
        {
            Assert.NotNull(Vc11);
            Assert.Equal(0f, Vc11.X0);
            Assert.Equal(0f, Vc11.Y0);
            Assert.Equal(9768f, Vc11.X1, 3);
            Assert.Equal(9768f, Vc11.Y1, 3);
            Assert.Equal("0,0 to 9768,9768", Vc11.ToString());
            // In map units the land is the audit's x 227.2-423.3, y 324.4-521.0.
            Assert.Equal(227.9f, (Vc11.X0 + 11396f) / 50f, 1);
            Assert.Equal(423.3f, (Vc11.X1 + 11396f) / 50f, 1);
            Assert.Equal(325.6f, (Vc11.Y0 + 16280f) / 50f, 1);
            Assert.Equal(520.96f, (Vc11.Y1 + 16280f) / 50f, 1);
        }

        [Fact]
        public void A_bad_terrain_element_is_no_land()
        {
            Assert.Null(WindowRules.FromTerrainElement(null));
            Assert.Null(WindowRules.FromTerrainElement(""));
            Assert.Null(WindowRules.FromTerrainElement("<terrain enabled=\"true\" node_dimension_x=\"6\" node_size=\"1628.000\">"));
            Assert.Null(WindowRules.FromTerrainElement("<terrain node_dimension_x=\"0\" node_dimension_y=\"6\" node_size=\"1628\">"));
            Assert.Null(WindowRules.FromTerrainElement("<terrain node_dimension_x=\"6\" node_dimension_y=\"6\" node_size=\"-5\">"));
            Assert.Null(WindowRules.FromTerrainElement("<terrain node_dimension_x=\"6\" node_dimension_y=\"6\" node_size=\"1e40\">"));
            // A world whose land isn't known is all land: the rule then moves nobody.
            Assert.True(WindowRules.Inside(null, -1e6f, 1e6f));
        }

        [Fact]
        public void The_terrain_element_is_found_in_a_whole_scene_file()
        {
            string xscene = "<?xml version=\"1.0\"?>\n<scene name=\"cwe_naval_rm89vc11\" version=\"2\">\n\t<levels>\n\t\t<level name=\"base\" mask=\"1\"/>\n\t</levels>\n" +
                            "\t<entity name=\"node_size_probe\" node_size=\"3\"/>\n\t" + Vc11Terrain + "\n\t\t<layers/>\n\t</terrain>\n</scene>\n";
            WindowBox b = WindowRules.ReadTerrain(new StringReader(xscene));
            Assert.NotNull(b);
            Assert.Equal(9768f, b.X1, 3);
            // The element over several lines, as an editor may write it.
            string split = "<scene>\n<terrain enabled=\"true\"\n   node_dimension_x=\"4\"\n   node_dimension_y=\"5\"\n   node_size=\"1000.0\"\n   lod_multiplier=\"3\">\n</terrain>\n</scene>";
            b = WindowRules.ReadTerrain(new StringReader(split));
            Assert.NotNull(b);
            Assert.Equal(4000f, b.X1, 3);
            Assert.Equal(5000f, b.Y1, 3);
            Assert.Null(WindowRules.ReadTerrain(new StringReader("<scene>\n<entity name=\"x\"/>\n</scene>")));
        }

        [Fact]
        public void Only_Vlandia_and_Battania_start_in_the_valley()
        {
            Assert.False(In(Scene(776f, 280f)));   // empire, the screen's default: scene (27404,-2280)
            Assert.False(In(Scene(367f, 251f)));   // aserai: (6954,-3730)
            Assert.False(In(Scene(523f, 603f)));   // sturgia: (14754,13870)
            Assert.False(In(Scene(841f, 541f)));   // khuzait: (30654,10770)
            Assert.False(In(Scene(725f, 811f)));   // nord: (24854,24270)
            Assert.False(In(Scene(600f, 330f)));   // story mode's training field: (18604,220)
            Assert.False(In(Scene(582.6f, 512.9f)));   // the tests' defaults path (runs 20261127_184711, _183644)
            Assert.True(In(Scene(305f, 414f)));    // vlandia: (3854,4420), half a kilometre west of Sargot
            Assert.True(In(Scene(397f, 476f)));    // battania: (8454,7520), by Marunath
            Assert.True(In(Scene(312.0927f, 417.6775f)));   // Sargot's gate, where every test starts
        }

        [Fact]
        public void The_rim_is_kept_clear()
        {
            float r = WindowRules.Rim;
            Assert.Equal(250f, r);
            Assert.True(WindowRules.Inside(Vc11, r + 1f, 5000f));
            Assert.False(WindowRules.Inside(Vc11, r - 1f, 5000f));
            Assert.True(WindowRules.Inside(Vc11, 9768f - r - 1f, 5000f));
            Assert.False(WindowRules.Inside(Vc11, 9768f - r + 1f, 5000f));
            Assert.True(WindowRules.Inside(Vc11, 5000f, r + 1f));
            Assert.False(WindowRules.Inside(Vc11, 5000f, r - 1f));
            Assert.False(WindowRules.Inside(Vc11, 5000f, 9768f - r + 1f));
            Assert.False(WindowRules.Inside(Vc11, -37f, -60f));   // the scene box's corner: props past the terrain
            Assert.False(WindowRules.Inside(Vc11, float.NaN, 5000f));
            Assert.True(WindowRules.Inside(Vc11, 0f, 0f, rim: 0f));
        }

        [Fact]
        public void The_start_is_the_named_settlement_when_it_is_in_the_land()
        {
            List<StartSite> sites = Vc11Sites();
            int i = WindowRules.PickStart(Vc11, "town_V1", sites, out string why);
            Assert.Equal("town_V1", sites[i].Id);
            Assert.Equal("window_start", why);
            // The data names a village or castle: that one, if it is in the land.
            i = WindowRules.PickStart(Vc11, "town_V7", sites, out why);
            Assert.Equal("town_V7", sites[i].Id);
        }

        [Fact]
        public void A_start_the_world_does_not_hold_falls_to_the_town_nearest_the_middle()
        {
            List<StartSite> sites = Vc11Sites();
            int i = WindowRules.PickStart(Vc11, "town_X9", sites, out string why);
            Assert.Equal("town_V1", sites[i].Id);   // 731 m from the land's middle (4884,4884)
            Assert.Contains("not in this world", why);
            Assert.Contains("town nearest the land's middle", why);
            // Named but beyond the land: Lycaron far off, and Dunglanys 200 m from the north edge (inside the scene, inside the rim).
            i = WindowRules.PickStart(Vc11, "town_EN1", sites, out why);
            Assert.Equal("town_V1", sites[i].Id);
            Assert.Contains("beyond the land", why);
            i = WindowRules.PickStart(Vc11, "town_B2", sites, out why);
            Assert.Equal("town_V1", sites[i].Id);
            Assert.Contains("beyond the land", why);
            i = WindowRules.PickStart(Vc11, "", sites, out why);
            Assert.Equal("town_V1", sites[i].Id);
            Assert.Contains("no window_start", why);
            i = WindowRules.PickStart(Vc11, null, sites, out why);
            Assert.Equal("town_V1", sites[i].Id);
        }

        [Fact]
        public void With_no_town_in_the_land_a_castle_or_village_will_do_and_with_none_nobody_moves()
        {
            var sites = new List<StartSite>
            {
                new StartSite("town_EN1", "Lycaron", true, 20000f, 20000f),
                new StartSite("castle_a", "A", false, 6000f, 6000f),
                new StartSite("village_b", "B", false, 5000f, 5100f),
            };
            int i = WindowRules.PickStart(Vc11, "town_EN1", sites, out string why);
            Assert.Equal("village_b", sites[i].Id);
            Assert.Contains("settlement nearest", why);
            Assert.Equal(-1, WindowRules.PickStart(Vc11, "town_V1", new List<StartSite> { sites[0] }, out why));
            Assert.Equal(-1, WindowRules.PickStart(Vc11, "town_V1", new List<StartSite>(), out why));
            Assert.Equal(-1, WindowRules.PickStart(Vc11, "town_V1", null, out why));
            // Two at the same distance: by id, so the start is the same every time.
            var tie = new List<StartSite> { new StartSite("town_b", "B", true, 4884f, 5884f), new StartSite("town_a", "A", true, 4884f, 3884f) };
            Assert.Equal("town_a", tie[WindowRules.PickStart(Vc11, "", tie, out why)].Id);
        }

        [Fact]
        public void The_hero_faces_the_town_from_its_gate()
        {
            WindowRules.Facing(4209f, 4604f, 4382.55f, 4425.80f, out float dx, out float dy);
            Assert.Equal(1f, dx * dx + dy * dy, 3);
            Assert.True(dx > 0f && dy < 0f);   // Sargot's middle lies south-east of the gate the runs spawn at
            WindowRules.Facing(10f, 10f, 10.5f, 10f, out dx, out dy);
            Assert.Equal(0f, dx);
            Assert.Equal(1f, dy);
            WindowRules.Facing(float.NaN, 10f, 10f, 10f, out dx, out dy);
            Assert.Equal(1f, dy);
        }

        [Fact]
        public void The_lines_on_screen_read_plainly()
        {
            var lines = new[]
            {
                WindowRules.LineBeyond("Sargot"),
                WindowRules.LineOtherWorld("Sargot", true),
                WindowRules.LineOtherWorld("Sargot", false),
                WindowRules.LineArmyBeyond("Sargot"),
                WindowRules.LineInSettlement("Sargot", "Lycaron"),
            };
            foreach (string l in lines)
            {
                Assert.DoesNotContain("{", l);
                Assert.DoesNotContain("}", l);
                Assert.DoesNotContain("cwe_", l);
                Assert.EndsWith(".", l);
                Assert.True(l.Length < 160, l);
            }
            Assert.Contains("Sargot's gate", lines[0]);
            Assert.Contains("the Sargot valley", lines[0]);
            Assert.Contains("Sargot's gate", lines[1]);
            Assert.DoesNotContain("gate", lines[2]);
            Assert.Contains("no mark against you", lines[3]);
            Assert.Contains("Leave Lycaron", lines[4]);
        }

        [Fact]
        public void The_switch_is_off_and_every_path_asks_the_guard()
        {
            string settings = StubShapeTests.Source("BattleSettings.cs");
            Assert.Contains("Int(\"window_guard\", 1)", settings);
            Assert.Contains("Str(\"window_start\", \"town_V1\")", settings);
            string world = StubShapeTests.Source("LivingWorld.cs");
            int open = world.IndexOf("public static void OpenWorldMission()", StringComparison.Ordinal);
            int guard = world.IndexOf("WindowStart.BeforeOpen()", open, StringComparison.Ordinal);
            int active = world.IndexOf("Active = true;", open, StringComparison.Ordinal);
            Assert.True(open > 0 && guard > open && guard < active, "the world's opening asks the guard before anything opens");
            int plain = world.IndexOf("private void SpawnPlain(", StringComparison.Ordinal);
            Assert.True(world.IndexOf("WindowStart.KeepSpawn(", plain, StringComparison.Ordinal) < world.IndexOf("Mission.SpawnAgent(", plain, StringComparison.Ordinal),
                        "every spawn of the hero is kept in the land");
            string start = StubShapeTests.Source("Gameplay/Start/NewCampaignStart.cs");
            Assert.True(start.IndexOf("WindowStart.NewCampaign()", StringComparison.Ordinal) < start.IndexOf("if (AutoTest.Enabled || !BattleSettings.OpenWorldOnNewCampaign) return;", StringComparison.Ordinal),
                        "a new game's start is kept in the land before a test or the switch returns");
            Assert.Contains("WindowStart.Inside(", StubShapeTests.Source("Gameplay/Captivity/CaptivityPresence.cs"));
            Assert.Contains("WindowStart.ArmyBeyond(", StubShapeTests.Source("Gameplay/KingdomClan/ArmyMembership.cs"));
            Assert.Contains("TakeOtherWorld()", StubShapeTests.Source("Gameplay/Start/WindowStart.cs"));
        }
    }
}
