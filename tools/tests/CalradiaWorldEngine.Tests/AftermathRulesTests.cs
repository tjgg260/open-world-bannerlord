using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CalradiaWorldEngine.Gameplay.Aftermath;
using Xunit;
using B = CalradiaWorldEngine.Gameplay.Aftermath.AftermathRules.Beast;
using R = CalradiaWorldEngine.Gameplay.Aftermath.AftermathRules.Refusal;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-143 (tools/design/AFTERMATH.md): AftermathRules, compiled unchanged -- the sacks, the carcasses, the medic tent,
    /// the ground rules at placement, the prison wagon's trailer; and from the files, that the rules' prefab names and the
    /// wagon's measures match the prefab XML they place.</summary>
    public class AftermathRulesTests
    {
        // ------------------------------------------------------------------ sacks and purse

        [Theory]
        [InlineData(0, 0)]
        [InlineData(3, 0)]     // stripped where they lay
        [InlineData(4, 1)]
        [InlineData(9, 1)]
        [InlineData(10, 2)]
        [InlineData(25, 3)]
        [InlineData(70, 8)]
        [InlineData(200, 8)]   // BattleSites.MaxBodies: the cap holds
        public void Sacks_by_the_dead(int dead, int sacks) => Assert.Equal(sacks, AftermathRules.SacksFor(dead));

        [Fact]
        public void A_purse_only_on_a_big_field()
        {
            Assert.False(AftermathRules.PurseFor(19));
            Assert.True(AftermathRules.PurseFor(20));
        }

        // ------------------------------------------------------------------ livestock

        [Theory]
        [InlineData("cattle_farm", B.Cow)]
        [InlineData("sheep_farm", B.Sheep)]
        [InlineData("swine_farm", B.Hog)]
        [InlineData("wheat_farm", B.Chicken)]
        [InlineData("europe_horse_ranch", B.Chicken)]
        [InlineData(null, B.Chicken)]
        public void The_herd_by_village_type(string type, B herd) => Assert.Equal(herd, AftermathRules.HerdOf(type));

        [Fact]
        public void Carcasses_only_in_the_ruins_and_fewer_as_it_heals()
        {
            Assert.Empty(AftermathRules.RaidedLivestock("cattle_farm", 0.2f, 1));
            Assert.Empty(AftermathRules.RaidedLivestock("cattle_farm", 0.5f, 1));
            Assert.Empty(AftermathRules.RaidedLivestock("cattle_farm", -1f, 1));
            Assert.Equal(AftermathRules.MaxCarcasses, AftermathRules.RaidedLivestock("cattle_farm", 0f, 1).Count);
            Assert.Equal(5, AftermathRules.RaidedLivestock("cattle_farm", 0.1f, 1).Count);
            Assert.Equal(2, AftermathRules.RaidedLivestock("cattle_farm", 0.199f, 1).Count);   // at least two while it lies in ruins
            int last = int.MaxValue;
            for (float hp = 0f; hp < 0.2f; hp += 0.01f)
            {
                int n = AftermathRules.RaidedLivestock("sheep_farm", hp, 7).Count;
                Assert.True(n <= last, $"hp {hp}: {n} after {last}");
                last = n;
            }
        }

        [Fact]
        public void The_same_village_lays_the_same_beasts_and_mostly_its_herd()
        {
            List<B> a = AftermathRules.RaidedLivestock("cattle_farm", 0f, 12345), b = AftermathRules.RaidedLivestock("cattle_farm", 0f, 12345);
            Assert.Equal(a, b);
            int cows = 0, total = 0;
            for (int seed = 0; seed < 200; seed++)
                foreach (B x in AftermathRules.RaidedLivestock("cattle_farm", 0f, seed))
                {
                    total++;
                    if (x == B.Cow) cows++;
                    Assert.True(x == B.Cow || x == B.Chicken || x == B.Goose, x.ToString());
                }
            double share = (double)cows / total;
            Assert.InRange(share, 0.55, 0.65);
        }

        // ------------------------------------------------------------------ medic tent

        [Theory]
        [InlineData(0, false, 0)]
        [InlineData(4, false, 0)]
        [InlineData(5, true, 2)]
        [InlineData(8, true, 2)]
        [InlineData(9, true, 3)]
        [InlineData(24, true, 6)]
        [InlineData(300, true, 6)]
        public void The_tent_and_its_wounded(int wounded, bool tent, int shown)
        {
            Assert.Equal(tent, AftermathRules.MedicTent(wounded));
            Assert.Equal(shown, AftermathRules.WoundedShown(wounded));
        }

        [Fact]
        public void The_wounded_lie_apart_before_the_door()
        {
            var spots = Enumerable.Range(0, AftermathRules.MaxWoundedShown).Select(AftermathRules.WoundedSpot).ToList();
            foreach (var s in spots) Assert.True(s.Y >= 3f, "out of the tent (its radius is 3.5 m with the door at 3)");
            for (int i = 0; i < spots.Count; i++)
                for (int j = i + 1; j < spots.Count; j++)
                {
                    float dx = spots[i].X - spots[j].X, dy = spots[i].Y - spots[j].Y;
                    Assert.True(Math.Sqrt(dx * dx + dy * dy) >= 1.05, $"{i} and {j} overlap");
                }
        }

        // ------------------------------------------------------------------ the ground (inspector rules at placement)

        private static readonly float[] Flat = { 10f, 10f, 10f, 10f, 10f };

        [Fact]
        public void Open_dry_flat_ground_takes_a_piece() =>
            Assert.Equal(R.None, AftermathRules.Spot(false, float.NaN, float.MaxValue, 1f, 3f, Flat));

        [Fact]
        public void Each_rule_refuses_on_its_own_edge()
        {
            Assert.Equal(R.Settlement, AftermathRules.Spot(true, float.NaN, float.MaxValue, 1f, 0f, Flat));
            Assert.Equal(R.None, AftermathRules.Spot(false, 10.19f, float.MaxValue, 1f, 0f, Flat));      // W8: 0.2 m is tolerated
            Assert.Equal(R.Water, AftermathRules.Spot(false, 10.21f, float.MaxValue, 1f, 0f, Flat));
            Assert.Equal(R.None, AftermathRules.Spot(false, -10000f, float.MaxValue, 1f, 0f, Flat));     // DRY in the field
            Assert.Equal(R.Road, AftermathRules.Spot(false, float.NaN, 5.99f, 1f, 0f, Flat));             // R2: RoadClear + radius
            Assert.Equal(R.None, AftermathRules.Spot(false, float.NaN, 6f, 1f, 0f, Flat));
            Assert.Equal(R.Slope, AftermathRules.Spot(false, float.NaN, float.MaxValue, 1f, 12.1f, Flat));
            Assert.Equal(R.None, AftermathRules.Spot(false, float.NaN, float.MaxValue, 1f, 12f, Flat));
            Assert.Equal(R.Uneven, AftermathRules.Spot(false, float.NaN, float.MaxValue, 1f, 0f, new[] { 10f, 10.31f, 10f, 10f, 10f }));
            Assert.Equal(R.None, AftermathRules.Spot(false, float.NaN, float.MaxValue, 1f, 0f, new[] { 10f, 10.29f, 10f, 10f, 10f }));
        }

        [Fact]
        public void Water_is_judged_at_the_lowest_corner()
        {
            // A bank: one corner dips to the water's edge.
            Assert.Equal(R.Water, AftermathRules.Spot(false, 9.95f, float.MaxValue, 1f, 0f, new[] { 10f, 10f, 9.7f, 10f, 10f }));
        }

        [Fact]
        public void The_sit_height_keeps_float_and_burial_inside_the_inspector_bars()
        {
            float[] g = { 10f, 10.3f, 10f, 10.15f, 10.05f };
            float z = AftermathRules.SitHeight(g);
            Assert.True(z - g.Min() <= AftermathRules.FloatTolerance * 2f / 3f + 1e-5f, "S1: floats no more than 0.2 m");
            Assert.True(g.Max() - z <= AftermathRules.FloatTolerance * 2f / 3f + 1e-5f, "S2: buried no more than 0.2 m");
            Assert.Equal(10f, AftermathRules.SitHeight(Flat));
        }

        // ------------------------------------------------------------------ the prison wagon

        [Theory]
        [InlineData(true, false, false, 10, 0, true)]
        [InlineData(true, false, false, 9, 0, false)]
        [InlineData(true, false, false, 1, 1, true)]    // a lord held: always
        [InlineData(false, false, false, 40, 2, false)] // bandits, caravans: no wagon
        [InlineData(true, true, false, 40, 0, false)]   // in a town
        [InlineData(true, false, true, 40, 0, false)]   // at sea
        public void Who_brings_a_wagon(bool lord, bool inTown, bool atSea, int prisoners, int lords, bool want) =>
            Assert.Equal(want, AftermathRules.WantsWagon(lord, inTown, atSea, prisoners, lords));

        [Fact]
        public void The_tow_bar_keeps_its_length_and_the_wagon_follows_a_turn()
        {
            float L = AftermathRules.HitchToRear;
            float rx = 0f, ry = -L;
            // The hitch drives north 20 m, then turns east and drives 30 m.
            float hx = 0f, hy = 0f;
            for (int i = 0; i < 200; i++) { hy += 0.1f; (rx, ry) = AftermathRules.DragRear(hx, hy, rx, ry, L); }
            Assert.Equal(0f, rx, 3);
            Assert.Equal(hy - L, ry, 3);
            for (int i = 0; i < 300; i++)
            {
                hx += 0.1f;
                (rx, ry) = AftermathRules.DragRear(hx, hy, rx, ry, L);
                float d = (float)Math.Sqrt((hx - rx) * (hx - rx) + (hy - ry) * (hy - ry));
                Assert.Equal(L, d, 3);
                Assert.True(rx <= hx + 1e-4f, "the rear never passes the hitch");
            }
            Assert.True(Math.Abs(ry - hy) < 0.1f, $"straightened out behind the hitch going east ({rx:F2},{ry:F2})");
        }

        [Fact]
        public void A_hitch_on_the_axle_leaves_it()
        {
            Assert.Equal((3f, 4f), AftermathRules.DragRear(3f, 4f, 3f, 4f, 5f));
        }

        [Fact]
        public void Wheels_turn_by_the_distance_and_wrap()
        {
            float full = (float)(2 * Math.PI * AftermathRules.WheelRadius);
            float once = AftermathRules.WheelTurn(0f, full);
            Assert.True(once < 1e-3f || once > 2 * Math.PI - 1e-3, $"a full turn wraps ({once})");
            Assert.Equal((float)Math.PI, AftermathRules.WheelTurn(0f, full / 2f), 3);
            float back = AftermathRules.WheelTurn(0.1f, -0.2f * AftermathRules.WheelRadius);
            Assert.InRange(back, 0f, (float)(2 * Math.PI));
            Assert.Equal((float)(2 * Math.PI - 0.1), back, 3);
        }

        [Fact]
        public void Pitch_from_the_axles()
        {
            Assert.Equal(0f, AftermathRules.Pitch(5f, 5f));
            Assert.True(AftermathRules.Pitch(6f, 5f) > 0f, "nose up uphill");
            Assert.Equal(Math.Atan2(1, AftermathRules.FrontAxleAhead + AftermathRules.RearAxleBehind), AftermathRules.Pitch(6f, 5f), 4);
        }

        // ------------------------------------------------------------------ the rules agree with the prefab files

        private static string Repo()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "CalradiaWorldEngine", "Prefabs", "cwe_aftermath.xml"))) return d.FullName;
            throw new DirectoryNotFoundException("CalradiaWorldEngine/Prefabs/cwe_aftermath.xml not found above " + AppContext.BaseDirectory);
        }

        private static float[] Pos(XElement e)
        {
            string p = e.Element("transform")?.Attribute("position")?.Value ?? "0,0,0";
            return p.Split(',').Select(s => float.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
        }

        [Fact]
        public void Every_carcass_prefab_exists_with_pb_mesh_and_an_identity_root()
        {
            XElement root = XElement.Load(Path.Combine(Repo(), "CalradiaWorldEngine", "Prefabs", "cwe_aftermath.xml"));
            var byName = root.Elements("game_entity").ToDictionary(e => (string)e.Attribute("name"));
            foreach (B b in Enum.GetValues(typeof(B)))
            {
                string name = AftermathRules.Prefab(b);
                Assert.True(byName.ContainsKey(name), name);
                string mesh = byName[name].Descendants("meta_mesh_component").Single().Attribute("name").Value;
                Assert.Equal("pb_" + b.ToString().ToLowerInvariant() + "_corpse", mesh);
                Assert.Equal(new[] { 0f, 0f, 0f }, Pos(byName[name]));
            }
            Assert.True(byName.ContainsKey("cwe_purse"));
            Assert.Equal(new[] { 0f, 0f, 0f }, Pos(byName["cwe_purse"]));
        }

        [Fact]
        public void The_wagon_measures_match_PB_prefab()
        {
            string p = Path.Combine(Repo(), "companion", "CalradiaWorldEnginePB", "Prefabs", "pb_prisoner_wagon.xml");
            if (!File.Exists(p)) return;   // (a tree without R-139's companion: nothing to compare)
            XElement wagon = XElement.Load(p).Elements("game_entity").Single(e => (string)e.Attribute("name") == "pb_prisoner_wagon");
            Assert.Equal(new[] { 0f, 0f, 0f }, Pos(wagon));
            XElement Child(string n) => wagon.Element("children").Elements("game_entity").Single(e => (string)e.Attribute("name") == n);
            Assert.Equal(AftermathRules.HitchAhead, Pos(Child("pb_cart_attach_point"))[1], 3);
            Assert.Equal(-AftermathRules.RearAxleBehind, Pos(Child("pb_axle_rear"))[1], 3);
            Assert.Equal(AftermathRules.FrontAxleAhead, Pos(Child("pb_axle_front"))[1], 3);
            Assert.Equal(AftermathRules.WheelRadius, Pos(Child("pb_axle_rear"))[2], 3);
            foreach (string axle in new[] { "pb_axle_rear", "pb_axle_front" })
                Assert.Contains(Child(axle).Descendants("tag"), t => (string)t.Attribute("name") == "pb_axle");
        }

        [Fact]
        public void The_placed_PB_prefabs_exist_with_identity_roots()
        {
            string dir = Path.Combine(Repo(), "companion", "CalradiaWorldEnginePB", "Prefabs");
            if (!Directory.Exists(dir)) return;
            var all = Directory.GetFiles(dir, "*.xml").SelectMany(f => XElement.Load(f).Elements("game_entity")).ToDictionary(e => (string)e.Attribute("name"));
            foreach (string name in new[] { "pb_loot", "pb_medic_tent", "pb_prisoner_wagon" })
            {
                Assert.True(all.ContainsKey(name), name);
                Assert.Equal(new[] { 0f, 0f, 0f }, Pos(all[name]));
            }
        }
    }
}
