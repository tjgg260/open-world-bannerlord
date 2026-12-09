using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125 (LIVING_LAND.md section 11): the rules of the meetings at the land's places: what is true now, real robberies, the words of a lead.</summary>
    public class LandMeetTests
    {
        private const string Head = "# id\tkind\tx\ty\tz\tcause_code\tfounded\tflow\tbuilt";

        private static LandPlaceTable Table(params string[] rows) => LandPlaceTable.Read(new[] { "# run_year=240 (trial)", Head }.Concat(rows));

        // ---------------------------------------------------------------- the run's year and what stands

        [Fact]
        public void TheRunsYearGivesAPlaceItsAge()
        {
            LandPlaceTable t = Table("c1\tcross\t1\t2\t3\tcart_over\t214\t\t1", "c2\tcross\t1\t2\t3\tcart_over\t\t\t1");
            Assert.Empty(t.Problems);
            Assert.Equal(240, t.RunYear);
            Assert.Equal(26, t.Age(t.Get("c1")));
            Assert.Null(t.Age(t.Get("c2")));
            Assert.Null(t.Age(null));
        }

        [Fact]
        public void AFacingOfNothingIsNotAFacingEast()
        {
            LandPlaceTable t = LandPlaceTable.Read(new[] { "# id\tkind\tx\ty\tz\tfacing", "a\tlurk\t1\t2\t3\t0", "b\tlurk\t1\t2\t3\t" });
            Assert.True(t.Get("a").HasFacing);
            Assert.False(t.Get("b").HasFacing);
        }

        [Fact]
        public void ATableThatDoesNotSayItsYearHasNoAges()
        {
            LandPlaceTable t = LandPlaceTable.Read(new[] { Head, "c1\tcross\t1\t2\t3\tcart_over\t214\t\t1" });
            Assert.Equal(int.MinValue, t.RunYear);
            Assert.Null(t.Age(t.Get("c1")));
            Assert.Contains(LandPlaceTable.Read(new[] { "# run_year=soon", Head }).Problems, p => p.Contains("run_year"));
        }

        [Fact]
        public void ALeadIsOnlyToAPlaceThatStands()
        {
            LandPlaceTable t = Table("h1\talehouse\t100\t0\t0\t\t\t20\t0", "h2\tinn\t400\t0\t0\t\t\t20\t6", "h3\tinn\t900\t0\t0\t\t\t20\t6", "l1\tlurk\t50\t0\t0\tlonely\t\t40\t");
            string[] house = { "inn", "alehouse" };
            Assert.Equal("h2", t.Nearest(0, 0, 4000, house).Id);          // h1 isn't built yet
            Assert.Equal("h3", t.Nearest(0, 0, 4000, house, "h2").Id);
            Assert.Null(t.Nearest(0, 0, 300, house));
            Assert.Equal("l1", t.Nearest(0, 0, 300, new[] { "lurk" }).Id);   // natural ground
            Assert.Null(t.Nearest(0, 0, 4000, new[] { "mill" }));
        }

        // ---------------------------------------------------------------- conditions on now

        private static bool Holds(string condition, LandPlace p, float? age = null, float? robbed = null)
        {
            PlaceCondition c = PlaceCondition.Parse(condition, out string error);
            Assert.True(c != null, error);
            return c.Holds(p, name => name == "age" ? age : name == "robbed" ? robbed : null);
        }

        [Fact]
        public void AgeAndRobbedAreAskedOfTheMoment()
        {
            LandPlace p = Table("c1\tcross\t1\t2\t3\tcart_over\t214\t12\t1").Get("c1");
            Assert.True(Holds("cause=cart_over;age<=40;built>=1", p, age: 26));
            Assert.False(Holds("cause=cart_over;age<=40;built>=1", p, age: 41));
            Assert.True(Holds("robbed<=3", p, robbed: 0.2f));
            Assert.False(Holds("robbed<=3", p, robbed: 3.5f));
            Assert.True(Holds("flow>=10", p));
        }

        [Fact]
        public void WhatIsNotKnownNowIsNeverTrue()
        {
            LandPlace p = Table("l1\tlurk\t1\t2\t3\tlonely\t\t\t").Get("l1");
            Assert.False(Holds("robbed<=3", p));
            Assert.False(Holds("age>0", p));
            Assert.False(Holds("built>=1", p));
            Assert.False(Holds("flow>=10", p));
            Assert.False(PlaceCondition.Parse("robbed<=3", out _).Holds(p));     // asked without a moment at all
        }

        [Fact]
        public void AConditionKnowsWhatItIsAbout()
        {
            Assert.True(PlaceCondition.Parse("robbed<=3;flow>1", out _).Asks("robbed"));
            Assert.False(PlaceCondition.Parse("flow>1", out _).Asks("robbed"));
        }

        [Fact]
        public void EveryShippedEventsConditionIsReadAndHangsOnAState()
        {
            var doc = new XmlDocument();
            doc.Load(Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "cwe_land_events.xml"));
            var seen = new List<string>();
            foreach (XmlNode t in doc.DocumentElement.SelectNodes("tale"))
            {
                string id = t.Attributes["id"].Value;
                PlaceCondition c = PlaceCondition.Parse(t.Attributes["place"]?.Value, out string error);
                Assert.True(c != null && c.Count > 0, $"{id}: {error}");
                seen.Add(id);
            }
            Assert.Contains("land_company", seen);
            Assert.Contains("land_house", seen);
            Assert.True(seen.Count >= 17);
        }

        [Fact]
        public void AKitsSpotIsPickedByRoleInOrder()
        {
            var bad = new List<string>();
            var by = LandAnchor.Read(new[] { "# point_id\trole\tx\ty\tz\tfacing", "lp_inn_1\tsit_1\t1\t1\t0\t0", "lp_inn_1\twork_1\t2\t2\t0\t90", "lp_inn_1\tapproach\t3\t3\t0\t180" }, bad);
            Assert.Empty(bad);
            Assert.Equal(3f, LandAnchor.Pick(by["lp_inn_1"], "approach", "work_1").X);
            Assert.Equal(2f, LandAnchor.Pick(by["lp_inn_1"], "door", "work_1").X);
            Assert.Null(LandAnchor.Pick(by["lp_inn_1"], "door"));
            Assert.Null(LandAnchor.Pick(null, "approach"));
        }

        // ---------------------------------------------------------------- who is there now

        [Fact]
        public void SomeoneIsThereForItsShareOfTheTimeAndTheSameForAWholeWatch()
        {
            foreach (float share in new[] { 0.1f, 0.2f, 0.5f, 0.8f })
            {
                int here = 0, n = 0;
                for (int place = 0; place < 49; place++)
                    for (int watch = 0; watch < 400; watch++, n++)
                        if (LandPresence.Here("lp_lurk_" + place, "land_company", watch * LandPresence.WatchHours + 0.5, share)) here++;
                Assert.InRange(here / (float)n, share - 0.02f, share + 0.02f);
            }
            for (int place = 0; place < 49; place++)
                Assert.Equal(LandPresence.Here("p" + place, "e", 30.0, 0.5f), LandPresence.Here("p" + place, "e", 32.9, 0.5f));
            Assert.True(LandPresence.Here("p", "e", 5.0, 1f));
            Assert.False(LandPresence.Here("p", "e", 5.0, 0f));
        }

        [Fact]
        public void PresenceIsTheSameAsThePlanners()
        {
            // (tools/design/things_to_do/ride_meetings.py mirrors it; these numbers are in its test too)
            Assert.Equal(0.5084872841835022f, LandPresence.Unit("lp_lurk_3|land_company|10"), 6);
            Assert.Equal(0.6964163184165955f, LandPresence.Unit("a|b|0"), 6);
        }

        [Fact]
        public void NeighbouringStretchesAndWatchesAreNotAllAlike()
        {
            var seen = new HashSet<bool>();
            int changes = 0;
            for (int w = 1; w < 60; w++)
                if (LandPresence.Here("lp_lurk_3", "land_company", w * 3.0, 0.5f) != LandPresence.Here("lp_lurk_3", "land_company", (w - 1) * 3.0, 0.5f)) changes++;
            for (int p = 0; p < 12; p++) seen.Add(LandPresence.Here("lp_lurk_" + p, "land_company", 10.0, 0.5f));
            Assert.Equal(2, seen.Count);
            Assert.InRange(changes, 15, 45);
        }

        // ---------------------------------------------------------------- real robberies

        private static Robbery At(float x, float y, double day, string home = "village_V1_1") => new Robbery { X = x, Y = y, Day = day, Kind = "villagers", Home = home, Camp = "hideout_1" };

        [Fact]
        public void TheFreshestRobberyInReachAndDaysIsFound()
        {
            var log = new RobberyLog();
            log.Add(At(0, 0, 100.0, "a"), 100.0);
            log.Add(At(900, 0, 102.0, "b"), 102.0);
            log.Add(At(5000, 0, 102.5, "c"), 102.5);
            Assert.Equal("b", log.Near(0, 0, 1500, 12, 103.0).Home);
            Assert.Equal("a", log.Near(0, 0, 500, 12, 103.0).Home);
            Assert.Null(log.Near(0, 0, 500, 2, 103.0));                   // three days old
            Assert.Null(log.Near(-9000, 0, 1500, 12, 103.0));
        }

        [Fact]
        public void FreshRobberiesNearAreListedNewestFirstAndKeepTheirIdThroughASave()
        {
            var log = new RobberyLog();
            log.Add(At(0, 0, 100.0, "old"), 100.0);
            log.Add(At(300, 0, 102.0, "a"), 102.0);
            log.Add(At(-200, 100, 102.5, "b"), 102.5);
            log.Add(At(9000, 0, 102.6, "far"), 102.6);
            var near = new List<Robbery>();
            log.Fresh(0, 0, 2500, 3.0, 103.5, near);
            Assert.Equal(new[] { "b", "a" }, near.Select(r => r.Home).ToArray());      // the old one is past three days, the far one out of reach
            var back = new RobberyLog();
            back.Load(log.Rows());
            Assert.Equal(log.All.Select(r => r.Id).ToArray(), back.All.Select(r => r.Id).ToArray());
            Assert.Equal(4, back.All.Select(r => r.Id).Distinct().Count());
            foreach (float x in new[] { 12.96f, 12.04f, -7.96f, 0.05f, 5371.55f, 13.449f })
            {
                var r = new Robbery { X = x, Y = -x, Day = 101.09996, Kind = "caravan" };
                Assert.Equal(r.Id, Robbery.Parse(r.Row()).Id);
                Assert.Equal(r.Id, Robbery.Parse(Robbery.Parse(r.Row()).Row()).Id);
            }
        }

        [Fact]
        public void ARobberyFromAnotherSavesFutureIsNone()
        {
            var log = new RobberyLog();
            log.Load(new[] { At(0, 0, 500.0).Row() });
            Assert.Null(log.Near(0, 0, 1500, 12, 400.0));
        }

        [Fact]
        public void TheLogKeepsDaysAndANumberAndForgetsTheOldest()
        {
            var log = new RobberyLog();
            for (int i = 0; i < 400; i++) log.Add(At(i, 0, 100.0 + i * 0.01, "h" + i), 100.0 + i * 0.01);
            Assert.Equal(RobberyLog.Keep, log.Count);
            Assert.Equal("h399", log.All.Last().Home);
            log.Trim(100.0 + 4.0 + RobberyLog.KeepDays + 1.0);
            Assert.Equal(0, log.Count);
        }

        [Fact]
        public void TheLogIsSavedAndReadBackExactly()
        {
            var log = new RobberyLog();
            log.Add(At(12.5f, -4.2f, 101.125, "village_V1_1"), 101.2);
            log.Add(new Robbery { X = 1, Y = 2, Day = 101.2, Kind = "caravan", Home = "town_V1", Camp = "" }, 101.2);
            var back = new RobberyLog();
            back.Load(log.Rows().Concat(new[] { "", "nonsense", "1|2" }));
            Assert.Equal(2, back.Count);
            Assert.Equal(log.Rows(), back.Rows());
            Assert.Equal("caravan", back.All[1].Kind);
            Assert.Equal("", back.All[1].Camp);
            Assert.Null(Robbery.Parse(null));
        }

        [Fact]
        public void NewsOfARobberyFindsItAndAnOldSavesRowHasNone()
        {
            var log = new RobberyLog();
            Robbery r = At(1, 2, 101.0);
            r.News = 77;
            log.Add(r, 101.0);
            var back = new RobberyLog();
            back.Load(log.Rows().Concat(new[] { "5|6|101|villagers|village_V1_2|hideout_1" }));   // (a row without the news)
            Assert.Equal(2, back.Count);
            Assert.Equal(1f, back.OfNews(77).X);
            Assert.Null(back.OfNews(0));
            Assert.Null(back.OfNews(78));
        }

        // ---------------------------------------------------------------- a band and the way its quarry really takes (ambush_lurks)

        private static readonly Pt[] Road = { new Pt(0, 0), new Pt(1000, 0), new Pt(1000, 1000), new Pt(3000, 1000) };

        [Fact]
        public void SitesAreThoseThePathReallyPassesAndHowFarAlong()
        {
            // the straight line from (0,0) to (3000,1000) passes neither: the first lies on the road's first leg, the second on its second
            Pt[] sites = { new Pt(600, 20), new Pt(1010, 500), new Pt(1500, 500), new Pt(2900, 1000), new Pt(500, 40) };
            var way = AmbushPlan.OnWay(Road, sites);
            Assert.Equal(new[] { 0, 1 }, way.Select(w => w.Site).ToArray());         // off the road; too near the end; 40 m off
            Assert.Equal(600f, way[0].Along, 1);
            Assert.Equal(1500f, way[1].Along, 1);
        }

        [Fact]
        public void ARoadRoutesSitesAreWithinItsOwnTolerance()
        {
            // a road route's path is the road cut to 128 points: the site 80 m off the chord is on the road all the same
            Pt[] sites = { new Pt(500, 80) };
            Assert.Empty(AmbushPlan.OnWay(Road, sites));
            Assert.Equal(500f, AmbushPlan.OnWay(Road, sites, AmbushPlan.OnRoadMetres).Single().Along, 1);
        }

        [Fact]
        public void CornersAlreadyPassedAreCutByWhereTheQuarryIs()
        {
            // its path still holds the corner behind it: without the cut, the way runs back 400 m and the site ahead looks 1,200 m on
            var at = new Pt(700, 0);
            List<Pt> ahead = AmbushPlan.Ahead(at, Road);
            Assert.Equal(new[] { 700f, 1000f, 1000f, 3000f }, ahead.Select(p => p.X).ToArray());
            Assert.Equal(300f, AmbushPlan.OnWay(ahead, new[] { new Pt(1000, 10) }).Single().Along, 1);
            // between two corners of the second leg; near the end; a path not begun; a path of one
            Assert.Equal(new[] { 1000f, 1000f, 3000f }, AmbushPlan.Ahead(new Pt(1005, 400), Road).Select(p => p.X < 1010 ? 1000f : p.X).ToArray());
            Assert.Equal(2, AmbushPlan.Ahead(new Pt(2500, 1000), Road).Count);
            Assert.Equal(5, AmbushPlan.Ahead(new Pt(-500, 0), Road).Count);
            Assert.Equal(2, AmbushPlan.Ahead(new Pt(5, 5), new[] { new Pt(9, 9) }).Count);
            Assert.Single(AmbushPlan.Ahead(new Pt(5, 5), new Pt[0]));
        }

        [Fact]
        public void APathPassedTwiceCountsFromTheFirst()
        {
            Pt[] there = { new Pt(0, 0), new Pt(1000, 0), new Pt(0, 0), new Pt(0, 2000) };
            var way = AmbushPlan.OnWay(there, new[] { new Pt(500, 10) });
            Assert.Equal(500f, way.Single().Along, 1);
            Assert.Empty(AmbushPlan.OnWay(new Pt[0], new[] { new Pt(0, 0) }));
            Assert.Empty(AmbushPlan.OnWay(new[] { new Pt(0, 0) }, new[] { new Pt(0, 0) }));
        }

        [Fact]
        public void ABandTakesASiteOnTheWayItCanReachFirst()
        {
            Pt[] sites = { new Pt(600, 0), new Pt(1000, 500) };
            var quarry = new AmbushPlan.Quarry { At = new Pt(0, 0), To = new Pt(3000, 1000), Mph = 1000f, Strength = 1f, Way = AmbushPlan.OnWay(Road, sites) };
            AmbushPlan.Choice? pick = AmbushPlan.Choose(new Pt(700, 100), 1000f, 10f, new[] { quarry }, sites, sites);
            Assert.True(pick.HasValue);
            Assert.Equal(0, pick.Value.Site);                                        // 141 m off, and the quarry 600 m from it
            pick = AmbushPlan.Choose(new Pt(1600, 600), 400f, 10f, new[] { quarry }, sites, sites);
            Assert.False(pick.HasValue);                                             // 608 m at 400 m an hour is longer than the quarry needs
        }

        [Fact]
        public void WithNoPathTheStraightLineDecidesAsBefore()
        {
            Pt[] sites = { new Pt(600, 0) };
            var quarry = new AmbushPlan.Quarry { At = new Pt(0, 0), To = new Pt(3000, 0), Mph = 1000f, Strength = 1f };
            Assert.True(AmbushPlan.Choose(new Pt(700, 100), 1000f, 10f, new[] { quarry }, sites, sites).HasValue);
            quarry.Way = new List<(int Site, float Along)>();                        // a path that passes no site: none, whatever the line says
            Assert.False(AmbushPlan.Choose(new Pt(700, 100), 1000f, 10f, new[] { quarry }, sites, sites).HasValue);
        }

        [Fact]
        public void APartysSpeedIsUnitsADtAndADtIsMoreThanAnHour()
        {
            Assert.Equal(5f * 50f / 1.2f, AmbushPlan.MetresPerHour(5f, 50f), 3);         // not 250 m
            Assert.Equal(0.5f * 50f / 1.2f, AmbushPlan.MetresPerHour(0f, 50f), 3);       // a party that stands still is not waited for ever
        }

        [Fact]
        public void AQuarryThatCannotComeByWithinTheWaitIsNotWaitedFor()
        {
            Pt[] sites = { new Pt(600, 0) };
            var far = new AmbushPlan.Quarry { At = new Pt(0, 0), To = new Pt(3000, 0), Mph = 130f, Strength = 1f, Way = AmbushPlan.OnWay(new[] { new Pt(0, 0), new Pt(3000, 0) }, sites) };
            Assert.False(AmbushPlan.Choose(new Pt(700, 100), 200f, 10f, new[] { far }, sites, sites, 4f).HasValue);              // 600 m at 130 m an hour is 4.6 h: over the 4 h wait
            Assert.True(AmbushPlan.Choose(new Pt(700, 100), 200f, 10f, new[] { far }, sites, sites, 11f).HasValue);
            Assert.True(AmbushPlan.Choose(new Pt(700, 100), 200f, 10f, new[] { far }, sites, sites).HasValue);                   // no limit asked: as before
            far.Way = null;                                                                                                     // the straight line likewise
            Assert.False(AmbushPlan.Choose(new Pt(700, 100), 200f, 10f, new[] { far }, sites, sites, 4f).HasValue);
        }

        [Fact]
        public void ABandTakesAStretchForItsTrafficAndNeverAlways()
        {
            Assert.Equal(0f, LandPatrol.Chance(0f));
            Assert.Equal(0f, LandPatrol.Chance(float.NaN));
            Assert.Equal(0.5f, LandPatrol.Chance(50f), 3);
            Assert.True(LandPatrol.Chance(20f) < LandPatrol.Chance(40f));
            Assert.Equal(LandPatrol.Most, LandPatrol.Chance(5000f), 3);
            int days = 0, taken = 0;
            for (int band = 0; band < 40; band++)
                for (int day = 0; day < 50; day++, days++)
                    if (LandPresence.Unit("band_" + band + "|patrol|" + day) < LandPatrol.Chance(30f)) taken++;
            Assert.InRange(taken / (float)days, 0.33f, 0.42f);                 // 30 / 80 = 0.375 of the days
        }

        // ---------------------------------------------------------------- words

        [Theory]
        [InlineData(0f, 10f, "north")]
        [InlineData(10f, 10f, "north-east")]
        [InlineData(10f, 0f, "east")]
        [InlineData(0f, -10f, "south")]
        [InlineData(-10f, -10f, "south-west")]
        [InlineData(-10f, 0f, "west")]
        [InlineData(-1f, 100f, "north")]
        public void TheWay(float dx, float dy, string way) => Assert.Equal(way, LandWords.Compass(dx, dy));

        [Fact]
        public void HowFarGrowsAndNeverShrinks()
        {
            var said = new List<string>();
            for (float m = 10f; m < 9000f; m += 10f)
            {
                string s = LandWords.Far(m);
                if (said.Count == 0 || said.Last() != s) { Assert.DoesNotContain(s, said); said.Add(s); }
            }
            Assert.Equal(7, said.Count);
            Assert.Equal("half an hour's walk to the east", LandWords.Where(2000f, 0f));
        }

        [Fact]
        public void NumbersDaysAndYearsAsPeopleSayThem()
        {
            Assert.Equal("seven", LandWords.Count(7));
            Assert.Equal("fourteen", LandWords.Count(14));
            Assert.Equal("eighteen", LandWords.Count(18));
            Assert.Equal("forty", LandWords.Count(40));
            Assert.Equal("ninety-nine", LandWords.Count(99));
            Assert.Equal("120", LandWords.Count(120));
            Assert.Equal("today", LandWords.Ago(0.3));
            Assert.Equal("yesterday", LandWords.Ago(1.2));
            Assert.Equal("three days ago", LandWords.Ago(2.8));
            Assert.Equal("this year", LandWords.Years(0));
            Assert.Equal("eleven years ago", LandWords.Years(11));
            Assert.Equal("some twenty years ago", LandWords.Years(26));
            Assert.Equal("longer ago than anyone living remembers", LandWords.Years(180));
            Assert.Equal("some fifty", LandWords.Passers(52f));
        }
    }
}
