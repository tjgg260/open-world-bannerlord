using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// field_work_plan (S5, tools/design/VALLEY_PEOPLE.md): S5's land plan read for field work. The table as land_growth_labour.write writes it (header by name, rows, the made_by line), the campaign's year as the plan's,
    /// who works a furlong at a day and hour (rows summed, capped, the largest gang's task), the operations' tasks, and the furlong id of the work-site row the plan is keyed by.
    /// </summary>
    public class LandWorkPlanTests
    {
        private const string Header = "# id\tkind\tcrop\tx\ty\tradius\tvillage\top\tday_from\tday_to\thour_from\thour_to\tpeople\tcarts\tteams\tarea_ha\twalk_m\tfurlong";

        private static string Row(string furlong, string op, int d0, int d1, int h0, int h1, int people, string kind = "field") =>
            $"{furlong}_{kind}\t{kind}\tfallow\t6327.6\t108.1\t90\tcastle_village_EW1_1\t{op}\t{d0}\t{d1}\t{h0}\t{h1}\t{people}\t0\t1\t2.8\t920\t{furlong}";

        private static LandWorkPlan Plan(params string[] rows)
        {
            var lines = new List<string> { Header };
            lines.AddRange(rows);
            lines.Add("# made_by land_growth_labour.py 06a021cb1600");
            return LandWorkPlan.Parse(lines);
        }

        [Fact]
        public void Parse_ReadsColumnsByName_SkipsCommentsAndBadRows()
        {
            LandWorkPlan p = Plan(Row("0_28", "ploughing the fallow", 35, 40, 6, 18, 3), Row("0_27", "carting dung", 65, 65, 8, 16, 6),
                                  "0_29_field\tfield\tfallow\tx", Row("0_30", "reaping", 50, 40, 6, 18, 3), Row("0_31", "reaping", 30, 31, 18, 6, 3));
            Assert.Equal(2, p.Rows);
            Assert.Equal(3, p.Bad);   // too short, days the wrong way round, hours the wrong way round
            Assert.Equal(2, p.Furlongs);
            Assert.True(p.Has("0_28"));
            Assert.False(p.Has("0_29"));
            Assert.False(p.Has(""));
        }

        [Fact]
        public void Parse_ColumnsMayMove()
        {
            var p = LandWorkPlan.Parse(new[] { "# furlong\top\tday_from\tday_to\thour_from\thour_to\tpeople", "5_5\treaping\t40\t45\t6\t19\t4" });
            Assert.True(p.Active("5_5", 42, 10f, 6, out int n, out FieldTask t, out string op));
            Assert.Equal(4, n);
            Assert.Equal(FieldTask.Harvest, t);
            Assert.Equal("reaping", op);
        }

        [Fact]
        public void Parse_NoHeader_IsAllBad()
        {
            var p = LandWorkPlan.Parse(new[] { Row("0_28", "reaping", 1, 2, 6, 18, 3) });
            Assert.Equal(0, p.Rows);
            Assert.Equal(1, p.Bad);
        }

        [Theory]
        [InlineData(0, 0, 0)]      // the first of spring
        [InlineData(1, 0, 21)]     // summer
        [InlineData(2, 20, 62)]    // the last of autumn: the flock's last day (0..62)
        [InlineData(3, 20, 83)]    // the year's last
        [InlineData(3, 30, 83)]    // a day past the season's end is its last
        [InlineData(4, 0, 0)]      // a season number past winter wraps
        public void DayOfYear_IsTheCampaignsFourSeasonsOf21Days(int season, int day, int want)
        {
            Assert.Equal(want, LandWorkPlan.DayOfYear(season, day));
        }

        [Fact]
        public void Active_DaysInclusive_HoursFromInclusiveToExclusive()
        {
            LandWorkPlan p = Plan(Row("0_28", "ploughing the fallow", 35, 40, 6, 18, 3));
            Assert.True(p.Active("0_28", 35, 6f, 6, out int n, out _, out _));
            Assert.Equal(3, n);
            Assert.True(p.Active("0_28", 40, 17.9f, 6, out _, out _, out _));
            Assert.False(p.Active("0_28", 40, 18f, 6, out n, out _, out _));
            Assert.Equal(0, n);
            Assert.False(p.Active("0_28", 34, 10f, 6, out _, out _, out _));
            Assert.False(p.Active("0_28", 41, 10f, 6, out _, out _, out _));
            Assert.False(p.Active("0_28", 36, 5.9f, 6, out _, out _, out _));
            Assert.False(p.Active("9_9", 36, 10f, 6, out _, out _, out _));   // no row: idle
            Assert.False(p.Active(null, 36, 10f, 6, out _, out _, out _));
        }

        [Fact]
        public void Active_GangsOnOneFurlongAddUp_ToTheCap_TheLargestGangsTask()
        {
            LandWorkPlan p = Plan(Row("1_1", "weeding", 20, 30, 6, 18, 2), Row("1_1", "reaping", 25, 30, 6, 18, 3), Row("1_1", "hoeing", 28, 30, 6, 18, 4));
            Assert.True(p.Active("1_1", 22, 10f, 6, out int n, out FieldTask t, out string op));
            Assert.Equal(2, n);
            Assert.Equal(FieldTask.Dig, t);
            Assert.True(p.Active("1_1", 26, 10f, 6, out n, out t, out op));
            Assert.Equal(5, n);
            Assert.Equal(FieldTask.Harvest, t);
            Assert.Equal("reaping", op);
            Assert.True(p.Active("1_1", 29, 10f, 6, out n, out t, out op));
            Assert.Equal(6, n);                 // 2 + 3 + 4 = 9, the furlong holds 6
            Assert.Equal("hoeing", op);          // the largest gang's
            Assert.Equal(FieldTask.Dig, t);
        }

        [Fact]
        public void Active_ATieGoesToTheEarlierRow_AndZeroPeopleIsIdle()
        {
            LandWorkPlan p = Plan(Row("2_2", "reaping", 10, 12, 6, 18, 3), Row("2_2", "weeding", 10, 12, 6, 18, 3), Row("3_3", "weeding", 10, 12, 6, 18, 0));
            Assert.True(p.Active("2_2", 11, 9f, 6, out _, out FieldTask t, out string op));
            Assert.Equal("reaping", op);
            Assert.Equal(FieldTask.Harvest, t);
            Assert.False(p.Active("3_3", 11, 9f, 6, out int n, out _, out _));
            Assert.Equal(0, n);
        }

        [Fact]
        public void Active_ByKind_AFieldRowTakesItsFieldsGangs_AVineRowItsVines()
        {
            LandWorkPlan p = Plan(Row("4_4", "hoeing", 20, 30, 6, 18, 3, "field"), Row("4_4", "tying and weeding", 20, 30, 6, 18, 6, "vine"), Row("4_4", "garden work", 0, 50, 7, 18, 1, "garden"));
            Assert.True(p.Active("4_4", 25, 10f, 6, out int all, out _, out _));
            Assert.Equal(6, all);   // 3 + 6 + 1 = 10, capped: every kind on the furlong (the kind left out)
            Assert.True(p.Active("4_4", 25, 10f, 6, out int f, out FieldTask t, out string op, "field"));
            Assert.Equal(3, f);
            Assert.Equal("hoeing", op);
            Assert.True(p.Active("4_4", 25, 10f, 6, out int v, out _, out op, "vine"));
            Assert.Equal(6, v);
            Assert.Equal("tying and weeding", op);
            Assert.True(p.Active("4_4", 40, 10f, 6, out int g, out _, out _, "garden"));
            Assert.Equal(1, g);
            Assert.False(p.Active("4_4", 40, 10f, 6, out _, out _, out _, "vine"));
            Assert.False(p.Active("4_4", 25, 10f, 6, out _, out _, out _, "olive"));
        }

        [Theory]
        [InlineData("winter_corn", "field")]
        [InlineData("fallow", "field")]
        [InlineData("", "field")]
        [InlineData(null, "field")]
        [InlineData("vine", "vine")]
        [InlineData("garden", "garden")]
        [InlineData("meadow", "meadow")]
        public void LandKind_OfAFieldRowsCrop(string crop, string want)
        {
            Assert.Equal(want, FieldRules.LandKind(crop));
        }

        [Fact]
        public void PlanOnlyCrops_AreRead_AndTheCalendarNeverWorksThem()
        {
            Assert.True(WorkSiteRows.TryParse("field	1	2	3	0	v	13	vine	4_4", out WorkSiteRow r));
            Assert.Equal(FieldRules.Vine, r.Crop);
            Assert.Equal("4_4", r.Furlong);
            foreach (string c in new[] { "vine", "olive", "flax", "garden", "meadow" })
            {
                Assert.Equal(c, FieldRules.ParseCrop(" " + c.ToUpperInvariant() + " "));
                Assert.True(FieldRules.PlanOnly(c));
                for (int s = 0; s < 4; s++) Assert.Equal(0f, FieldRules.CropShare(c, FieldTask.Dig, s, 5));
            }
            Assert.Equal("", FieldRules.ParseCrop("oats"));
            Assert.False(FieldRules.PlanOnly(FieldRules.WinterCorn));
        }

        [Theory]
        [InlineData("reaping", FieldTask.Harvest)]
        [InlineData("carting dung", FieldTask.Harvest)]
        [InlineData("haymaking", FieldTask.Harvest)]
        [InlineData("the vintage", FieldTask.Harvest)]
        [InlineData("pulling flax", FieldTask.Harvest)]
        [InlineData("beating the olives", FieldTask.Harvest)]
        [InlineData("ploughing and sowing", FieldTask.Dig)]
        [InlineData("ploughing the fallow", FieldTask.Dig)]
        [InlineData("hoeing", FieldTask.Dig)]
        [InlineData("weeding", FieldTask.Dig)]
        [InlineData("garden work", FieldTask.Dig)]
        [InlineData("digging the vines", FieldTask.Dig)]
        [InlineData("", FieldTask.Dig)]
        [InlineData(null, FieldTask.Dig)]
        public void TaskOf_EveryOperationOfTheTable(string op, FieldTask want)
        {
            Assert.Equal(want, LandWorkPlan.TaskOf(op));
        }

        [Fact]
        public void WorkSiteRow_ReadsTheFurlongId_TheNinthColumn()
        {
            Assert.True(WorkSiteRows.TryParse("field\t6416.0\t56.0\t28.30\t161\t\t25\tfallow\t-1_27", out WorkSiteRow r));
            Assert.Equal("-1_27", r.Furlong);
            Assert.Equal("fallow", r.Crop);
            Assert.True(WorkSiteRows.TryParse("field\t6416.0\t56.0\t28.30\t161\tv\t25\twinter", out r));
            Assert.Equal("", r.Furlong);   // an older row: no furlong, idle under the plan
        }
    }
}
