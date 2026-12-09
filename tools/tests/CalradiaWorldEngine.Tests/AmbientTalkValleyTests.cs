using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 in the valley (AmbientTalkRules' work pairs and valley tags, ValleyTags; tools/design/VALLEY_SOUND_TALK.md): gangs talk while they
    /// work, the valley's places give their tags, and valley lines play only where their tag is true and in their season.</summary>
    public class AmbientTalkValleyTests
    {
        private static readonly Func<string, string, bool> AllVoiced = (v, k) => v != null && k != null;

        private static HashSet<string> Tags(params string[] t) => new HashSet<string>(t) { "anywhere" };   // (the runtime always has "anywhere" true)

        private static TalkPerson P(int id, float x, float y, bool atWork = false, string role = "towns") =>
            new TalkPerson { Id = id, Role = role, Voice = "towns" + (id % 2 + 1), X = x, Y = y, Dist = (float)Math.Sqrt(x * x + y * y), InFront = true, FacesPlayer = true, Free = true, AtWork = atWork };

        private const string Table = TalkTable.Header + "\n" +
            "open\tconvo\topen\t\ttowns\t-\tMorning to you.\n" +
            "close\tconvo\tclose\t\ttowns\t-\tMind how you go.\n" +
            "valley_field\tconvo\tbody\tA\ttowns/towns\tfield spring\tThe ground's still heavy for the plough.\n" +
            "valley_field\tconvo\tbody\tB\ttowns/towns\tfield spring\tHeavy or not, the oxen know their day.\n" +
            "valley_vines\tconvo\tbody\tA\ttowns/towns\tvines winter\tFrost has nipped the old stock again.\n" +
            "valley_vines\tconvo\tbody\tB\ttowns/towns\tvines winter\tThen we cut it back and pray.\n" +
            "road_plain\tconvo\tbody\tA\ttowns/towns\troad\tThe road's all ruts again.\n" +
            "road_plain\tconvo\tbody\tB\ttowns/towns\troad\tThe lord's carts, not ours.\n" +
            "bark_plain\tbark\tline\t\ttowns\t-\tGood day.\n" +
            "valley_mill\tbark\tline\t\ttowns\tmill day\tThe wind's good for the sails today.\n";

        [Fact]
        public void TagsOfWorkSitesAndPlaces()
        {
            Assert.Equal("field", ValleyTags.ForSite("field", "winter_corn"));
            Assert.Equal("field", ValleyTags.ForSite("field", "meadow"));
            Assert.Equal("vines", ValleyTags.ForSite("field", "vine"));
            Assert.Equal("vines", ValleyTags.ForSite("field", "olive"));
            Assert.Equal("vines", ValleyTags.ForSite("vines", ""));
            Assert.Equal("pasture", ValleyTags.ForSite("fold", ""));
            Assert.Null(ValleyTags.ForSite("quarry", ""));
            Assert.Null(ValleyTags.ForSite("mine", ""));
            Assert.Equal("inn", ValleyTags.ForPlace("inn", out float r1));
            Assert.Equal("inn", ValleyTags.ForPlace("alehouse", out _));
            Assert.Equal(ValleyTags.InnReach, r1);
            Assert.Equal("mill", ValleyTags.ForPlace("windmill", out float r2));
            Assert.Equal("mill", ValleyTags.ForPlace("mill", out _));
            Assert.Equal(ValleyTags.MillReach, r2);
            Assert.Null(ValleyTags.ForPlace("farmstead", out float r3));
            Assert.Equal(0f, r3);
            foreach (string t in ValleyTags.All) Assert.Contains(t, AmbientTalkRules.KnownTags);
            foreach (string t in ValleyTags.All) Assert.Contains(t, AmbientTalkRules.OwnPlaces);
            foreach (string s in new[] { "spring", "summer", "autumn", "winter" }) Assert.Contains(s, AmbientTalkRules.KnownTags);
        }

        [Fact]
        public void TheTableParsesWithTheValleyTags()
        {
            TalkTable t = TalkTable.Parse(Table);
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            Assert.Equal(3, t.Bodies.Count);
        }

        [Fact]
        public void TwoAtWorkAtTheirSpotsAreAPairAtNineMetresButTwoStrollersAreNot()
        {
            // (only the field's body, so the draw cannot pick the road's)
            TalkTable t = TalkTable.Parse(string.Join("\n", Table.Split('\n').Where(l => !l.StartsWith("road_plain") && !l.StartsWith("valley_vines"))));
            var tags = Tags("road", "field", "spring", "day");
            // 9 m apart, 12 m and 14 m from the player
            var workers = new List<TalkPerson> { P(1, 12, 0, atWork: true), P(2, 12, 9, atWork: true) };
            TalkScene s = new AmbientTalkRules(t, 3).PlanConvo(0, workers, tags, AllVoiced);
            Assert.NotNull(s);
            Assert.True(s.AtWork, "both at work: no turning round");
            Assert.Equal("valley_field", s.SetId);
            var strollers = new List<TalkPerson> { P(1, 12, 0), P(2, 12, 9) };
            Assert.Null(new AmbientTalkRules(t, 3).PlanConvo(0, strollers, tags, AllVoiced));   // 9 m > 5 m
            // one at work and one not: the market pair's reach applies
            var mixed = new List<TalkPerson> { P(1, 12, 0, atWork: true), P(2, 12, 9) };
            Assert.Null(new AmbientTalkRules(t, 3).PlanConvo(0, mixed, tags, AllVoiced));
            // 11 m: beyond even the work pair
            var far = new List<TalkPerson> { P(1, 12, 0, atWork: true), P(2, 12, 11, atWork: true) };
            Assert.Null(new AmbientTalkRules(t, 3).PlanConvo(0, far, tags, AllVoiced));
        }

        [Fact]
        public void ValleyLinesPlayOnlyWhereTheirTagIsTrueAndInTheirSeason()
        {
            TalkTable t = TalkTable.Parse(Table);
            var pair = new List<TalkPerson> { P(1, 12, 0), P(2, 12, 3) };
            HashSet<string> Sets(params string[] tags)
            {
                var seen = new HashSet<string>();
                for (int seed = 0; seed < 80; seed++)
                {
                    TalkScene s = new AmbientTalkRules(t, seed).PlanConvo(0, pair, Tags(tags), AllVoiced);
                    if (s != null) seen.Add(s.SetId);
                }
                return seen;
            }
            // on the road by a field in spring: the field's talk and the road's
            Assert.Equal(new[] { "road_plain", "valley_field" }, Sets("road", "field", "spring").OrderBy(x => x).ToArray());
            // in summer by the field: its spring talk is out of season, the road's stays
            Assert.Equal(new[] { "road_plain" }, Sets("road", "field", "summer").ToArray());
            // away from any gang: no valley talk at all
            Assert.Equal(new[] { "road_plain" }, Sets("road", "spring").ToArray());
            // by a vine plot in winter
            Assert.Equal(new[] { "road_plain", "valley_vines" }, Sets("road", "vines", "winter").OrderBy(x => x).ToArray());
            // a bark's place: the mill's talk needs the mill tag and the day
            var near = new List<TalkPerson> { P(1, 3, 0) };
            TalkScene b = new AmbientTalkRules(t, 1).PlanBark(0, near, Tags("road", "mill", "day"), AllVoiced, false);
            Assert.NotNull(b);
            // on the road only a line that names a place of its own can be said: "Good day." (no place) is not, the mill's is
            Assert.Equal("The wind's good for the sails today.", b.Turns[0].Line.Text);
            // not at night, and not away from the mill
            for (int seed = 0; seed < 40; seed++)
            {
                TalkScene n = new AmbientTalkRules(t, seed).PlanBark(0, near, Tags("road", "mill", "night"), AllVoiced, false);
                if (n != null) Assert.DoesNotContain("sails", n.Turns[0].Line.Text);
                TalkScene f = new AmbientTalkRules(t, seed).PlanBark(0, near, Tags("road", "day"), AllVoiced, false);
                if (f != null) Assert.DoesNotContain("sails", f.Turns[0].Line.Text);
            }
        }

        [Fact]
        public void LinesForAnyPlaceCanBeSaidOnTheRoadAndInTheStreetButAMarketLineOnlyInTheStreet()
        {
            TalkTable t = TalkTable.Parse(TalkTable.Header + "\n" +
                "small_weather\tconvo\tbody\tA\ttowns/towns\train anywhere\tThe ditch is a brook again.\n" +
                "small_weather\tconvo\tbody\tB\ttowns/towns\train anywhere\tAnd the wheat lies down.\n" +
                "small_bread\tconvo\tbody\tA\ttowns/towns\t-\tThe baker's raised his loaf again.\n" +
                "small_bread\tconvo\tbody\tB\ttowns/towns\t-\tHe'd charge for the smell.\n");
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            TalkSet weather = t.Bodies.First(b => b.Id == "small_weather"), bread = t.Bodies.First(b => b.Id == "small_bread");
            Assert.True(AmbientTalkRules.PlaceFits(weather.When, Tags("road", "anywhere", "rain")));
            Assert.True(AmbientTalkRules.PlaceFits(weather.When, Tags("village", "field", "anywhere", "rain")));
            Assert.True(AmbientTalkRules.PlaceFits(weather.When, Tags("street", "anywhere", "rain")));
            Assert.False(AmbientTalkRules.PlaceFits(bread.When, Tags("road", "anywhere")));         // out of town: no street talk
            Assert.False(AmbientTalkRules.PlaceFits(bread.When, Tags("village", "field", "anywhere")));
            Assert.True(AmbientTalkRules.PlaceFits(bread.When, Tags("street", "anywhere")));        // "anywhere" is no place of its own
            Assert.True(AmbientTalkRules.PlaceFits(bread.When, Tags("anywhere")));
        }

        [Fact]
        public void VlandiasTableHasTalkForTheRoadAndTheFieldsNotOnlyForTheStreet()
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv"));
            TalkTable t = TalkTable.Parse(File.ReadAllText(path));
            // on a bare road (no gang, no mill beside it) a line must name the road or be for any place
            int roadLines = t.All.Count(l => l.Part != "open" && l.Part != "close" && AmbientTalkRules.PlaceFits(l.When, Tags("road", "anywhere")));
            Assert.True(roadLines >= 140, $"{roadLines} lines can be said on a bare road");
            // no line that names a street place carries "anywhere"
            foreach (TalkLine l in t.All.Where(x => x.When.Tags().Contains("anywhere")))
                Assert.DoesNotMatch(@"\b(market|stall|baker|tavern|gate|harbou?r|church|quay)\b", l.Text.ToLowerInvariant());
        }

        [Fact]
        public void VlandiasValleyLinesCoverEveryValleyTagAndItsSeasons()
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv"));
            TalkTable t = TalkTable.Parse(File.ReadAllText(path));
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            var valley = t.All.Where(l => l.Set.StartsWith("valley_")).ToList();
            Assert.True(valley.Count >= 60, $"{valley.Count} valley lines");
            foreach (string tag in ValleyTags.All)
            {
                var of = valley.Where(l => l.When.Tags().Contains(tag)).ToList();
                Assert.True(of.Count >= 8, $"{tag}: {of.Count} lines");
            }
            // the arable's talk has something for every season (the gangs work all year)
            foreach (string season in new[] { "spring", "summer", "autumn", "winter" })
                Assert.Contains(valley, l => l.When.Tags().Contains("field") && l.When.Holds(Tags("field", season, "day", "morning", "clear")));
            // every valley line plays in some place with its own tag (never a street line)
            foreach (TalkLine l in valley)
                Assert.True(AmbientTalkRules.PlaceFits(l.When, Tags(l.When.Tags().First(x => ValleyTags.All.Contains(x)), "road")), l.ToString());
        }
    }
}
