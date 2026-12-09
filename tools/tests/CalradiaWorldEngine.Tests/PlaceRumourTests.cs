using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>VALLEY_RPG_PLAN.md item 2: a tavern's rumours and a notice board's sheets name the valley's real places (tavern_place_rumours, board_places).</summary>
    public class PlaceRumourTests
    {
        private const string Head = "# id\tkind\tx\ty\tz\tfacing\tuse_x\tuse_y\tradius\tbuilt\towner\towner2\tfounder\tculture\tcause_code\tfounded\tchanged\tfate\tdied\thouseholds\tharvest\tstock\tflow\tmakes\tgrudge\tlinks\troles\troad\tref";

        // id kind x y built owner changed households flow; what the land's events ask of a place is filled in by kind unless the test says otherwise
        // (null: the usual, "": the row is silent about it)
        private static string Row(string id, string kind, float x, float y, int built = 1, string owner = "", string changed = "", string households = null, string flow = "", string cause = null, string fate = null)
        {
            households = households ?? (kind == "mill" || kind == "windmill" ? "200" : kind == "smithy" ? "30" : kind == "hamlet" ? "5" : "");
            cause = cause ?? (kind == "cross" ? "cart_over" : "");
            fate = fate ?? (kind == "deserted" || kind == "deserted_hamlet" ? "deserted" : kind == "hamlet" ? "lived_in" : "");
            return $"{id}	{kind}	{x}	{y}	30					{(built < 0 ? "" : built.ToString())}	{owner}			vlandia	{cause}		{changed}	{fate}		{households}			{flow}							";
        }

        private static LandPlaceTable Table(params string[] rows) =>
            LandPlaceTable.Read(new[] { "# run_year=300", Head }.Concat(rows));

        private static string Name(LandPlace p) => p.Owner == "village_V1_1" ? "Wayhyll" : p.Owner == "castle_V1" ? "Usanc" : "";

        [Fact]
        public void AnInnIsSaidByItsVillageAndTheWayThere()
        {
            LandPlaceTable t = Table(Row("lp_inn_0", "inn", 3000, 4000, owner: "village_V1_1"));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 2000, 3000, PlaceRumours.Reach, "Sargot", Name);
            PlaceLead l = Assert.Single(leads);
            Assert.Equal("the inn by Wayhyll", l.What);
            Assert.Equal("a quarter of an hour's walk to the north-east of Sargot", l.Where);   // 1000 east, 1000 north: 1414 m
            Assert.Contains("the inn by Wayhyll", l.Rumour, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(l.Where, l.Rumour);
            Assert.Equal(1414f, l.Distance, 0);
        }

        [Fact]
        public void AWindmillIsItsLordsAndAGapIsNotMadeUp()
        {
            LandPlaceTable t = Table(Row("lp_windmill_0", "windmill", 3000, 3300, owner: "castle_V1"), Row("lp_windmill_1", "windmill", 3000, 3900));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name);
            Assert.Equal("Usanc's windmill", leads.First(l => l.PlaceId == "lp_windmill_0").What);
            PlaceLead anon = leads.First(l => l.PlaceId == "lp_windmill_1");
            Assert.Equal("a windmill", anon.What);                    // no owner known: no name is invented
            Assert.DoesNotContain("by ,", anon.Rumour);
            Assert.DoesNotContain("'s ", anon.What);
        }

        [Fact]
        public void OnlyPlacesThatStandAndAreNeitherInSightNorOutOfTheValleyAreTold()
        {
            LandPlaceTable t = Table(
                Row("lp_inn_far", "inn", 3000 + 7000, 3000),                   // out of the valley
                Row("lp_inn_here", "inn", 3100, 3000),                         // in sight of the tavern door
                Row("lp_inn_unbuilt", "inn", 4500, 3000, built: 0),            // marked, not built: nothing there
                Row("lp_inn_unknown", "inn", 4600, 3000, built: -1),           // the table doesn't say it stands
                Row("lp_stone", "boundary_stone", 4000, 3000),                 // not worth a word
                Row("lp_lurk", "lurk", 3000, 5000, built: -1),                 // a lonely stretch is natural ground: it stands
                Row("lp_inn_ok", "inn", 3000, 4500));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name);
            Assert.Equal(new[] { "lp_inn_ok", "lp_lurk" }, leads.Select(l => l.PlaceId).OrderBy(x => x).ToArray());
        }

        [Fact]
        public void LeadsAreNearestFirst()
        {
            LandPlaceTable t = Table(Row("lp_c", "inn", 6000, 3000), Row("lp_a", "inn", 3500, 3000), Row("lp_b", "inn", 4500, 3000));
            Assert.Equal(new[] { "lp_a", "lp_b", "lp_c" }, PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name).Select(l => l.PlaceId).ToArray());
        }

        [Fact]
        public void ALonelyStretchSaysHowManyPassOnlyWhenTheTableKnows()
        {
            LandPlaceTable t = Table(Row("lp_lurk_1", "lurk", 3000, 4000, built: -1, flow: "40"), Row("lp_lurk_2", "lurk", 3000, 4500, built: -1));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name);
            Assert.Contains("Some fifty pass there", leads.First(l => l.PlaceId == "lp_lurk_1").Rumour);
            Assert.DoesNotContain("pass there", leads.First(l => l.PlaceId == "lp_lurk_2").Rumour);
        }

        [Fact]
        public void AHamletAndAnEmptyHoldingTellTheirYearsFromTheRun()
        {
            LandPlaceTable t = Table(
                Row("lp_hamlet_1", "hamlet", 3000, 4000, changed: "296", households: "7"),
                Row("lp_deserted_1", "deserted", 3000, 5000, owner: "castle_V1", changed: "250"));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name);
            string h = leads.First(l => l.Kind == "hamlet").Rumour;
            Assert.Contains("seven households", h);
            Assert.Contains("settled four years ago", h);
            Assert.Contains("still raising roofs", h);
            Assert.DoesNotContain("new hamlet", h);
            LandPlaceTable old = Table(Row("lp_hamlet_2", "hamlet", 3000, 4000, changed: "7", households: "10"));
            string o = PlaceRumours.Leads(old, 3000, 3000, PlaceRumours.Reach, "Sargot", Name)[0].Rumour;
            Assert.Contains("older than anyone living remembers", o);   // a hamlet the run founded 293 years ago is not "new" and not "still raising roofs"
            Assert.DoesNotContain("raising roofs", o);
            string d = leads.First(l => l.Kind == "deserted").Rumour;
            Assert.Contains("these fifty years", d);
            Assert.Contains("the empty holding by Usanc", d, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void AWordIsTheSameEveryTimeForTheSamePlace()
        {
            LandPlaceTable t = Table(Row("lp_mill_3", "mill", 3000, 4000, owner: "village_V1_1"));
            string a = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name)[0].Rumour;
            string b = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name)[0].Rumour;
            Assert.Equal(a, b);
            Assert.Equal(PlaceRumours.Hash("lp_mill_3"), PlaceRumours.Hash("lp_mill_3"));
            Assert.Equal(0xE40C292Cu, PlaceRumours.Hash("a"));   // FNV-1a("a"), so a run on another machine says the same
        }

        [Fact]
        public void APatronGivesEveryPlaceOnceBeforeRepeating()
        {
            LandPlaceTable t = Table(
                Row("lp_inn_0", "inn", 3000, 4000), Row("lp_inn_1", "inn", 3000, 4100),
                Row("lp_mill_0", "mill", 3000, 4200), Row("lp_cross_0", "cross", 3000, 4300), Row("lp_lurk_0", "lurk", 3000, 4400, built: -1));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name);
            var told = new HashSet<string>();
            int fresh = leads.Count;
            for (int i = 0; i < 40; i++)
            {
                PlaceLead l = PlaceRumours.Pick(leads, told, i * 7919 + 3);
                Assert.NotNull(l);
                if (fresh > 0)
                {
                    Assert.DoesNotContain(l.PlaceId, told);   // untold ones first, however the seed falls
                    told.Add(l.PlaceId);
                    fresh--;
                }
                else Assert.Contains(l.PlaceId, told);       // all told: he repeats himself
            }
            Assert.Equal(leads.Count, told.Count);
        }

        [Fact]
        public void PlacesOutsideTheWindowAreNotNamedBecauseNobodyCanRideThere()
        {
            LandPlaceTable t = Table(Row("lp_inn_in", "inn", 4000, 4000), Row("lp_inn_out", "inn", 5400, 4000), Row("lp_inn_edge", "inn", 5283, 4000));
            float[] w = PlaceRumours.ParseWindow("1046,2115,5283,7467");
            Assert.Equal(new[] { 1046f, 2115f, 5283f, 7467f }, w);
            Assert.Equal(new[] { "lp_inn_edge", "lp_inn_in" }, PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name, w).Select(l => l.PlaceId).OrderBy(x => x).ToArray());
            Assert.Equal(3, PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name, null).Count);   // no window: the whole table
        }

        [Fact]
        public void AWindowIsReadFromASettingOrATablesHeaderAndNothingElse()
        {
            Assert.Equal(new[] { 1f, 2f, 3f, 4f }, PlaceRumours.ParseWindow("# window=1,2,3,4"));
            Assert.Equal(new[] { 1f, 2f, 3f, 4f }, PlaceRumours.ParseWindow(" 1, 2 ,3;4 "));
            Assert.Null(PlaceRumours.ParseWindow(""));
            Assert.Null(PlaceRumours.ParseWindow(null));
            Assert.Null(PlaceRumours.ParseWindow("1,2,3"));
            Assert.Null(PlaceRumours.ParseWindow("1,2,a,4"));
            Assert.Null(PlaceRumours.ParseWindow("5,5,1,9"));   // not a rectangle
        }

        [Fact]
        public void ALeadGoesOnlyWhereTheLandsEventsAskSomethingOfTheRider()
        {
            LandPlaceTable t = Table(
                Row("lp_mill_small", "windmill", 3000, 4000, households: "45"),           // a mill the district doesn't depend on: no event there
                Row("lp_mill_blank", "mill", 3000, 4100, households: ""),                 // the table is silent: an event can't ask
                Row("lp_mill_ok", "mill", 3000, 4200),
                Row("lp_cross_plain", "cross", 3000, 4300, cause: "boundary"),            // a cross no event is about
                Row("lp_cross_ok", "cross", 3000, 4400),
                Row("lp_hamlet_gone", "hamlet", 3000, 4500, fate: "deserted"),
                Row("lp_hamlet_tiny", "hamlet", 3000, 4600, households: "2"),
                Row("lp_hamlet_ok", "hamlet", 3000, 4700),
                Row("lp_smithy_small", "smithy", 3000, 4800, households: "10"),
                Row("lp_deserted_lived", "deserted", 3000, 4900, fate: "lived_in"),
                Row("lp_deserted_ok", "deserted", 3000, 5000));
            Assert.Equal(new[] { "lp_cross_ok", "lp_deserted_ok", "lp_hamlet_ok", "lp_mill_ok" }, PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name).Select(l => l.PlaceId).OrderBy(x => x).ToArray());
        }

        [Fact]
        public void EveryKindWeNameHasAnEventInTheLandsEventFile()
        {
            string xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cwe_land_events.xml"));
            // the finds each tale is about: find="lurk,robbery"
            var finds = new HashSet<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(xml, @"<tale [^>]*\sfind=""([^""]+)"""))
                foreach (string k in m.Groups[1].Value.Split(',')) finds.Add(k.Trim());
            // inn and alehouse are the "house" tales' finds; the tales name them directly
            foreach (string kind in PlaceRumours.Kinds) Assert.True(finds.Contains(kind), $"no tale of cwe_land_events.xml is about a {kind}: a patron would send a rider to nothing");
            foreach (string cause in PlaceRumours.CrossCauses) Assert.Contains($"cause={cause}", xml);   // the crosses named have a tale each
        }

        [Fact]
        public void NoPlacesMeansNoLead()
        {
            Assert.Null(PlaceRumours.Pick(new List<PlaceLead>(), new HashSet<string>(), 1));
            Assert.Null(PlaceRumours.Pick(null, null, 1));
            Assert.Empty(PlaceRumours.Leads(null, 0, 0, PlaceRumours.Reach, "Sargot", Name));
            Assert.Empty(PlaceRumours.Sheets(null, 3));
        }

        [Fact]
        public void ABoardCarriesTheNearestOfEachKindAndAnInnBeforeAnAlehouse()
        {
            LandPlaceTable t = Table(
                Row("lp_ale_0", "alehouse", 3000, 3500), Row("lp_inn_0", "inn", 3000, 5000), Row("lp_inn_1", "inn", 3000, 4000),
                Row("lp_mill_0", "mill", 3000, 3600), Row("lp_cross_0", "cross", 3000, 3700), Row("lp_lurk_0", "lurk", 3000, 3800, built: -1));
            List<PlaceLead> leads = PlaceRumours.Leads(t, 3000, 3000, PlaceRumours.Reach, "Sargot", Name);
            List<PlaceLead> sheets = PlaceRumours.Sheets(leads, 3);
            Assert.Equal(new[] { "lp_inn_1", "lp_mill_0", "lp_cross_0" }, sheets.Select(s => s.PlaceId).ToArray());   // nearest inn, no alehouse beside an inn
            Assert.StartsWith("Beds and a hearth: a wayside inn, ", PlaceRumours.Sheet(sheets[0]), StringComparison.Ordinal);
            Assert.EndsWith("of Sargot.", PlaceRumours.Sheet(sheets[0]));
            Assert.Equal(sheets.Select(s => s.PlaceId), PlaceRumours.Sheets(leads, 3).Select(s => s.PlaceId));       // the same every visit
            Assert.Equal(4, PlaceRumours.Sheets(leads, 9).Count);   // inn, mill, cross, lurk
        }

        /// <summary>S5's real table, when it is on this machine: every place that would be told must make a whole sentence with its way, none says "by ." or "NaN".</summary>
        [Fact]
        public void EveryPlaceOfS5sRealTableReadsAsASentence()
        {
            string file = Environment.GetEnvironmentVariable("CWE_LAND_PLACES");
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;   // (the table lives with the world data, not the repo)
            LandPlaceTable t = LandPlaceTable.Read(File.ReadAllLines(file));
            // Where the speaker stands and who is near, when the machine has the world's own data (CWE_LAND_ORIGIN "x,y"; CWE_LAND_SETTLEMENTS native_settlements_<scene>.tsv: id, kind, x, y);
            // otherwise a point of the table and each place's owner.
            float ox = 3000f, oy = 4000f, reach = 20000f;
            string origin = Environment.GetEnvironmentVariable("CWE_LAND_ORIGIN");
            var named = new List<(string Id, float X, float Y)>();
            string setl = Environment.GetEnvironmentVariable("CWE_LAND_SETTLEMENTS");
            if (!string.IsNullOrEmpty(origin) && !string.IsNullOrEmpty(setl) && File.Exists(setl))
            {
                string[] xy = origin.Split(',');
                ox = float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture); oy = float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture); reach = PlaceRumours.Reach;
                foreach (string line in File.ReadAllLines(setl))
                {
                    string[] f = line.Split('	');
                    if (f.Length > 3 && float.TryParse(f[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sx) && float.TryParse(f[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sy)
                        && !named.Any(n => n.Id == f[0]) && Math.Abs(sx - ox) + Math.Abs(sy - oy) > 300f) named.Add((f[0], sx, sy));   // (the speaker's own town is no anchor)
                }
            }
            Func<LandPlace, string> anchor = p =>
            {
                if (named.Count == 0) return p.Owner.Replace("_", " ");
                var own = named.FirstOrDefault(n => n.Id == p.Owner);
                if (own.Id != null && Math.Sqrt((own.X - p.X) * (own.X - p.X) + (own.Y - p.Y) * (own.Y - p.Y)) <= 2500) return own.Id;
                var near = named.OrderBy(n => (n.X - p.X) * (n.X - p.X) + (n.Y - p.Y) * (n.Y - p.Y)).First();
                return Math.Sqrt((near.X - p.X) * (near.X - p.X) + (near.Y - p.Y) * (near.Y - p.Y)) <= 1500 ? near.Id : "";
            };
            float[] window = PlaceRumours.ParseWindow(Environment.GetEnvironmentVariable("CWE_LAND_WINDOW"));
            List<PlaceLead> leads = PlaceRumours.Leads(t, ox, oy, reach, "Sargot", anchor, window);
            Assert.NotEmpty(leads);
            string outFile = Environment.GetEnvironmentVariable("CWE_LAND_PLACES_OUT");   // (a look at what would be said, one line a place)
            if (!string.IsNullOrEmpty(outFile)) File.WriteAllLines(outFile, leads.Select(l => $"{l.Kind}	{l.PlaceId}	{l.Distance:F0}	{l.Rumour}	| {PlaceRumours.Sheet(l)}"));
            foreach (PlaceLead l in leads)
            {
                Assert.EndsWith(".", l.Rumour);
                Assert.DoesNotContain("NaN", l.Rumour);
                Assert.DoesNotContain("by .", l.Rumour);
                Assert.DoesNotContain("  ", l.Rumour);
                Assert.DoesNotContain("by ,", l.Rumour);
                Assert.False(string.IsNullOrWhiteSpace(l.What));
            }
        }
    }
}
