using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// D158 farm_yard_work (R-140; src/Gameplay/Alive/FarmYardRules.cs; shared notes roadmap/D158_FARM_WORK.md): the farm yard
    /// row's home and farm columns, where a farm's worker starts and when he has gone in, and the wiring into WorkSites and
    /// WorkLife behind the switch.
    /// </summary>
    public class FarmYardRulesTests
    {
        private const string T = "\t";

        [Fact]
        public void A_farm_row_reads_its_door_and_farm()
        {
            string line = string.Join(T, "woodpile", "4050.5", "5690.25", "50.4", "90", "castle_village_B1_2", "3.5", "", "", "4046.1", "5688.0", "50.6", "lp_farmstead_0");
            Assert.True(WorkSiteRows.TryParse(line, out WorkSiteRow r));
            Assert.Equal("woodpile", r.Kind);
            Assert.Equal(3.5f, r.Radius);
            Assert.Equal("", r.Crop);
            Assert.Equal("", r.Furlong);
            Assert.True(r.HasHome);
            Assert.Equal(4046.1f, r.HomeX, 3);
            Assert.Equal(5688.0f, r.HomeY, 3);
            Assert.Equal(50.6f, r.HomeZ, 3);
            Assert.Equal("lp_farmstead_0", r.Farm);
        }

        [Theory]
        [InlineData("quarry\t1\t2\t3\t0\tv\t9")]                                  // an old row
        [InlineData("field\t1\t2\t3\t0\tv\t13\tvine\t4_4")]                        // a furlong
        [InlineData("yard\t1\t2\t3\t0\tv\t3\t\t\t5\tx\t7\tlp_farmstead_2")]        // a home that does not read
        [InlineData("yard\t1\t2\t3\t0\tv\t3\t\t\t5\t6")]                           // a home cut short
        public void Rows_without_a_whole_home_have_none(string line)
        {
            Assert.True(WorkSiteRows.TryParse(line, out WorkSiteRow r));
            Assert.False(r.HasHome);
        }

        [Fact]
        public void A_worker_comes_out_of_the_door_else_is_already_at_work_else_waits()
        {
            Assert.Equal(FarmYardRules.From.Door, FarmYardRules.Start(true, true, false, false));
            Assert.Equal(FarmYardRules.From.Door, FarmYardRules.Start(true, true, true, true));
            Assert.Equal(FarmYardRules.From.Spot, FarmYardRules.Start(false, true, true, true));      // the door in view
            Assert.Equal(FarmYardRules.From.Spot, FarmYardRules.Start(true, false, true, true));      // the door off the navmesh
            Assert.Equal(FarmYardRules.From.Wait, FarmYardRules.Start(false, true, false, true));     // both in view: never from the village
            Assert.Equal(FarmYardRules.From.Wait, FarmYardRules.Start(false, false, true, false));
        }

        [Fact]
        public void Going_home_he_goes_in_at_the_door_or_out_of_sight()
        {
            Assert.True(FarmYardRules.GoneIn(1.2f, false));
            Assert.True(FarmYardRules.GoneIn(40f, true));
            Assert.False(FarmYardRules.GoneIn(3f, false));
            Assert.Equal(1.5f, FarmYardRules.DoorReach);
        }

        [Fact]
        public void The_kinds_use_only_native_spots_the_other_sites_already_use_and_a_household_not_a_gang()
        {
            string sites = StubShapeTests.Source(@"Gameplay\Alive\WorkSites.cs");
            foreach (var kv in FarmYardRules.Prefabs)
                foreach (string prefab in kv.Value)
                    Assert.Contains("\"" + prefab + "\"", sites);
            Assert.Equal(new[] { "kitchen_garden", "well", "woodpile", "yard" }, new System.Collections.Generic.SortedSet<string>(FarmYardRules.Prefabs.Keys));
            Assert.True(FarmYardRules.PerSite <= 2);
            Assert.False(FarmYardRules.IsFarmKind("garden"));   // (a furlong's crop word, not a yard)
        }

        [Fact]
        public void Wired_behind_the_switch()
        {
            string sites = StubShapeTests.Source(@"Gameplay\Alive\WorkSites.cs");
            Assert.Matches(new Regex(@"FarmYardRules\.IsFarmKind\(kind\) && BattleSettings\.FarmYardWork"), sites);
            Assert.Matches(new Regex(@"HasOwnHome\(WorkSite site\) => site != null && site\.Home\.IsValid && BattleSettings\.FarmYardWork"), sites);
            string life = StubShapeTests.Source(@"Gameplay\Alive\WorkLife.cs");
            Assert.Matches(new Regex(@"bool farm = WorkSites\.HasOwnHome\(site\);"), life);
            Assert.Matches(new Regex(@"p\.FarmHome && FarmYardRules\.IsFarmKind\(p\.Site\.Kind\) \? FarmYardRules\.PerSite :"), life);
            // R-156 (relay 12-01): any site with a home is a holding's (a farm's or a village edge's), not only the yard kinds
            Assert.Matches(new Regex(@"Home = row\.HasHome \? new Vec3\(row\.HomeX, row\.HomeY, row\.HomeZ\) : Vec3\.Invalid"), sites);
            Assert.Matches(new Regex(@"FarmYardRules\.Start\(AlivePeople\.Hidden\(door\), OnMesh\(door\), AlivePeople\.Hidden\(pt\.Spot\.At\), OnMesh\(pt\.Spot\.At\)\)"), life);
            Assert.Matches(new Regex(@"if \(p\.FarmHome\) return p\.Homes\[0\]\.At;"), life);
            Assert.Matches(new Regex(@"p\.FarmHome \? FarmYardRules\.GoneIn\("), life);
        }
    }
}
