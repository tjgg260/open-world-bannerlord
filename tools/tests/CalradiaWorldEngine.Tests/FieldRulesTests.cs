using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-121 week 5, P1 (tools/design/SARGOT_PEOPLE.md): the furlong's rules. The work-site table row (the reading must stay what WorkSites.Of read inline before: the radius default, the lower-cased kind, the facing
    /// in degrees) plus the new crop column, the crop's season table (a crop only narrows the calendar), the nearest-furlongs pick and the caps that sum to the budget's 24 workers.
    /// </summary>
    public class FieldRulesTests
    {
        private static WorkSiteRow Row(string line)
        {
            Assert.True(WorkSiteRows.TryParse(line, out WorkSiteRow r), line);
            return r;
        }

        [Fact]
        public void Row_OldKinds_ReadAsBefore()
        {
            WorkSiteRow r = Row("Quarry\t25400.5\t25440\t92.45\t281\tcastle_village_EN3_1\t9");
            Assert.Equal("quarry", r.Kind);
            Assert.Equal(25400.5f, r.X);
            Assert.Equal(25440f, r.Y);
            Assert.Equal(92.45f, r.Z);
            Assert.Equal(281f, r.FacingDeg);
            Assert.Equal("castle_village_EN3_1", r.Village);
            Assert.Equal(9f, r.Radius);
            Assert.Equal("", r.Crop);
        }

        [Theory]
        [InlineData("fold\t1\t2\t3\t0\tv")]            // no radius column
        [InlineData("fold\t1\t2\t3\t0\tv\t")]          // an empty one
        [InlineData("fold\t1\t2\t3\t0\tv\t1")]         // a radius of 1 m or less is no radius
        [InlineData("fold\t1\t2\t3\t0\tv\t0.5")]
        [InlineData("fold\t1\t2\t3\t0\tv\tx")]
        public void Row_RadiusDefaultsToSevenMetres(string line)
        {
            Assert.Equal(7f, Row(line).Radius);
        }

        [Fact]
        public void Row_VillageIsTrimmed_AndKindLowerCased()
        {
            WorkSiteRow r = Row("  VINES \t1\t2\t3\t45\t village_V1_1 \t12");
            Assert.Equal("vines", r.Kind);
            Assert.Equal("village_V1_1", r.Village);
            Assert.Equal(12f, r.Radius);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("# kind x y z facing_deg village_id radius")]
        [InlineData("fold\t1\t2\t3\t0")]               // five columns
        [InlineData("fold\tx\t2\t3\t0\tv")]            // a number that does not read
        [InlineData("fold\t1\ty\t3\t0\tv")]
        [InlineData("fold\t1\t2\tz\t0\tv")]
        [InlineData("fold\t1\t2\t3\tnorth\tv")]
        public void Row_UnreadableLines_AreRefused(string line)
        {
            Assert.False(WorkSiteRows.TryParse(line, out _));
        }

        [Fact]
        public void Row_Field_CarriesItsCrop()
        {
            WorkSiteRow r = Row("field\t15700\t20800\t88.1\t35\tvillage_V1_2\t14\twinter_corn");
            Assert.Equal("field", r.Kind);
            Assert.Equal(14f, r.Radius);
            Assert.Equal(FieldRules.WinterCorn, r.Crop);
            Assert.Equal(FieldRules.SpringCorn, Row("field\t1\t2\t3\t0\tv\t14\tSpring corn").Crop);
            Assert.Equal(FieldRules.Fallow, Row("field\t1\t2\t3\t0\tv\t14\t fallow ").Crop);
        }

        [Theory]
        [InlineData("winter corn", "winter_corn")]
        [InlineData("Winter_Corn", "winter_corn")]
        [InlineData(" spring-corn ", "spring_corn")]
        [InlineData("FALLOW", "fallow")]
        [InlineData("winter", "winter_corn")]
        [InlineData("Spring", "spring_corn")]
        [InlineData("grass", "grass")]
        [InlineData("Grass ", "grass")]
        [InlineData("oats", "")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void ParseCrop_ReadsTheThreeCrops(string text, string expected)
        {
            Assert.Equal(expected, FieldRules.ParseCrop(text));
        }

        [Fact]
        public void Row_AsTheBuilderWritesIt_ReadsTheShortCrops()
        {
            WorkSiteRow f = Row("field\t15700\t20800\t88.1\t35\tvillage_V1_2\t14\twinter");
            Assert.Equal(FieldRules.WinterCorn, f.Crop);
            WorkSiteRow p = Row("pasture\t15900\t20700\t90\t120\ttown_V1\t18\tgrass");
            Assert.Equal("pasture", p.Kind);
            Assert.Equal(FieldRules.Grass, p.Crop);
            Assert.Equal("town_V1", p.Village);
            Assert.Equal("", Row("field\t1\t2\t3\t0\t\t12\tspring").Village);   // a castle's furlong has no village: the runtime picks the nearest
        }

        [Fact]
        public void Row_S5sRealRows_ReadAsWritten()
        {
            // the first field rows of rm89c3's native_worksites (S5's round6 sample, 2026-11-22): a castle's furlong has no village, one decimal on the coordinates, the crop in short form
            WorkSiteRow a = Row("field\t6416.0\t52.0\t28.30\t161\t\t19\tfallow");
            Assert.Equal("field", a.Kind);
            Assert.Equal(6416f, a.X);
            Assert.Equal(52f, a.Y);
            Assert.Equal(28.3f, a.Z);
            Assert.Equal(161f, a.FacingDeg);
            Assert.Equal("", a.Village);
            Assert.Equal(19f, a.Radius);
            Assert.Equal(FieldRules.Fallow, a.Crop);
            WorkSiteRow b = Row("field\t6960.0\t384.0\t53.96\t171\tcastle_village_EW1_1\t25\twinter");
            Assert.Equal("castle_village_EW1_1", b.Village);
            Assert.Equal(25f, b.Radius);
            Assert.Equal(FieldRules.WinterCorn, b.Crop);
            Assert.Equal(FieldRules.SpringCorn, Row("field\t7272.0\t296.0\t47.19\t28\tcastle_village_EW1_1\t13\tspring").Crop);
            // an old countryside row in the same file keeps no crop
            Assert.Equal("", Row("horses\t7676.4\t970.3\t41.07\t315\tcastle_village_EW1_1\t7").Crop);
        }

        [Fact]
        public void CropShare_NoCrop_LeavesTheCalendarAlone()
        {
            for (int season = 0; season < 4; season++)
                foreach (FieldTask t in new[] { FieldTask.Dig, FieldTask.Harvest })
                {
                    Assert.Equal(1f, FieldRules.CropShare("", t, season, 3));
                    Assert.Equal(1f, FieldRules.CropShare(null, t, season, 3));
                }
        }

        [Fact]
        public void CropShare_SpringCorn_IsSownInSpring_HoedInSummer_StubbleInAutumn()
        {
            Assert.Equal(1f, FieldRules.CropShare(FieldRules.SpringCorn, FieldTask.Dig, FieldRules.Spring, 0));
            Assert.Equal(1f, FieldRules.CropShare(FieldRules.SpringCorn, FieldTask.Dig, FieldRules.Summer, 0));
            Assert.Equal(0.5f, FieldRules.CropShare(FieldRules.SpringCorn, FieldTask.Dig, FieldRules.Autumn, 0));
            Assert.Equal(0f, FieldRules.CropShare(FieldRules.SpringCorn, FieldTask.Dig, FieldRules.Winter, 0));
        }

        [Fact]
        public void CropShare_WinterCorn_IsSownInAutumn_NotInSpring()
        {
            Assert.Equal(1f, FieldRules.CropShare(FieldRules.WinterCorn, FieldTask.Dig, FieldRules.Autumn, 0));
            Assert.Equal(0.5f, FieldRules.CropShare(FieldRules.WinterCorn, FieldTask.Dig, FieldRules.Summer, 0));
            Assert.Equal(0f, FieldRules.CropShare(FieldRules.WinterCorn, FieldTask.Dig, FieldRules.Spring, 9));
            Assert.Equal(0f, FieldRules.CropShare(FieldRules.WinterCorn, FieldTask.Dig, FieldRules.Winter, 9));
        }

        [Fact]
        public void CropShare_Fallow_IsPloughedFromLateSpringThroughSummer_AndCarriesNoHarvest()
        {
            Assert.Equal(0f, FieldRules.CropShare(FieldRules.Fallow, FieldTask.Dig, FieldRules.Spring, 4));
            Assert.Equal(0.5f, FieldRules.CropShare(FieldRules.Fallow, FieldTask.Dig, FieldRules.Spring, 5));
            Assert.Equal(1f, FieldRules.CropShare(FieldRules.Fallow, FieldTask.Dig, FieldRules.Summer, 0));
            Assert.Equal(0f, FieldRules.CropShare(FieldRules.Fallow, FieldTask.Dig, FieldRules.Autumn, 0));
            for (int season = 0; season < 4; season++) Assert.Equal(0f, FieldRules.CropShare(FieldRules.Fallow, FieldTask.Harvest, season, 12));
        }

        [Fact]
        public void CropShare_BothCorns_AreReapedWhenTheCalendarSaysSo()
        {
            for (int season = 0; season < 4; season++)
            {
                Assert.Equal(1f, FieldRules.CropShare(FieldRules.SpringCorn, FieldTask.Harvest, season, 12));
                Assert.Equal(1f, FieldRules.CropShare(FieldRules.WinterCorn, FieldTask.Harvest, season, 12));
            }
        }

        [Fact]
        public void CropShare_Grass_IsNotAFieldCrop_NoEffect()
        {
            foreach (FieldTask t in new[] { FieldTask.Dig, FieldTask.Harvest }) Assert.Equal(1f, FieldRules.CropShare(FieldRules.Grass, t, FieldRules.Summer, 5));
        }

        [Fact]
        public void CropShare_OnlyEverNarrowsTheCalendar()
        {
            foreach (string crop in new[] { "", FieldRules.WinterCorn, FieldRules.SpringCorn, FieldRules.Fallow, "unknown" })
                for (int season = 0; season < 4; season++)
                    for (int day = 0; day < 30; day++)
                        foreach (FieldTask t in new[] { FieldTask.Dig, FieldTask.Harvest })
                        {
                            float v = FieldRules.CropShare(crop, t, season, day);
                            Assert.InRange(v, 0f, 1f);
                        }
        }

        private static List<KeyValuePair<string, float>> Furlongs(params (string id, float d)[] f) =>
            f.Select(x => new KeyValuePair<string, float>(x.id, x.d)).ToList();

        [Fact]
        public void Nearest_PicksTheNearestFew()
        {
            var set = new HashSet<string>();
            FieldRules.Nearest(Furlongs(("a", 300f), ("b", 50f), ("c", 120f), ("d", 40f), ("e", 500f)), 3, set);
            Assert.Equal(new[] { "b", "c", "d" }, set.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void Nearest_TiesKeepTheOrderGiven_AndAFewerThanMaxTakesAll()
        {
            var set = new HashSet<string>();
            FieldRules.Nearest(Furlongs(("a", 10f), ("b", 10f), ("c", 10f)), 2, set);
            Assert.Equal(new[] { "a", "b" }, set.OrderBy(x => x).ToArray());
            FieldRules.Nearest(Furlongs(("a", 10f), ("b", 20f)), 4, set);
            Assert.Equal(2, set.Count);
        }

        [Fact]
        public void Nearest_ClearsTheSetFirst_AndRepeatedIdsCountOnce()
        {
            var set = new HashSet<string> { "stale" };
            FieldRules.Nearest(Furlongs(("a", 5f), ("a", 6f), ("b", 7f)), 3, set);
            Assert.DoesNotContain("stale", set);
            Assert.Equal(new[] { "a", "b" }, set.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void Nearest_NothingToTake_LeavesTheSetEmpty()
        {
            var set = new HashSet<string> { "stale" };
            FieldRules.Nearest(null, 4, set);
            Assert.Empty(set);
            set.Add("stale");
            FieldRules.Nearest(Furlongs(("a", 1f)), 0, set);
            Assert.Empty(set);
            set.Add("stale");
            FieldRules.Nearest(new List<KeyValuePair<string, float>>(), 4, set);
            Assert.Empty(set);
        }

        [Fact]
        public void Caps_SumToTheBudgetsTwentyFourByDay()
        {
            Assert.Equal(24, FieldRules.FurlongsNear * FieldRules.WorkersPerFurlong);
            Assert.Equal(FieldRules.WorkersPerFurlong, FieldRules.Cap(true, 8));
            Assert.Equal(8, FieldRules.Cap(false, 8));
        }
    }
}
