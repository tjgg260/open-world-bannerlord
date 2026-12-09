using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// "What news?" (news_ask, Knowledge/NewsTellRules, tools/design/NEWS_ASK.md): who knows what, which fact is told first (gravest,
    /// newest, nearest), what is said when there is nothing to tell, and the tell lines of the shipped Vlandian table (said only as an
    /// answer, never in passing).
    /// </summary>
    public class NewsTellRulesTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        private static readonly Lazy<TalkTable> Vlandia = new Lazy<TalkTable>(() => TalkTable.Parse(File.ReadAllText(RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv"))));
        private static readonly Lazy<TalkNames> Names = new Lazy<TalkNames>(() => TalkNames.Parse(File.ReadAllText(RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", "names.tsv"))));

        private static int _id;

        private static Fact F(FactKind kind, Importance imp, double when, string heardAt = null, double heard = double.NaN, string party = null)
        {
            var f = new Fact { Id = ++_id, Kind = kind, Importance = imp, When = when, Text = kind.ToString() };
            if (heardAt != null) f.Settlements[heardAt] = double.IsNaN(heard) ? when : heard;
            if (party != null) f.Parties[party] = double.IsNaN(heard) ? when : heard;
            return f;
        }

        private static string NameOf(string kind) => Names.Value.ById.Values.First(n => n.Kind == kind).Id;

        // ---------------------------------------------------------------- who knows what

        [Fact]
        public void APlaceKnowsOnlyFromTheHourTheNewsReachedIt()
        {
            Fact raid = F(FactKind.Raid, Importance.Regional, 100, "town_V1", 130);
            Assert.False(NewsTellRules.Knows(raid, "town_V1", null, 120, out _));    // happened, not yet arrived
            Assert.True(NewsTellRules.Knows(raid, "town_V1", null, 131, out double since));
            Assert.Equal(130, since);
            Assert.False(NewsTellRules.Knows(raid, "town_V2", null, 131, out _));    // another place has not heard
        }

        [Fact]
        public void APartyKnowsWhatItsMenCarry()
        {
            Fact battle = F(FactKind.Battle, Importance.Regional, 50, party: "caravan_1", heard: 60);
            Assert.True(NewsTellRules.Knows(battle, null, "caravan_1", 61, out _));
            Assert.False(NewsTellRules.Knows(battle, "town_V1", "caravan_2", 61, out _));
        }

        [Fact]
        public void ASightingOrAMonthOldFactIsNotNews()
        {
            Assert.False(NewsTellRules.Knows(F(FactKind.Sighting, Importance.Local, 10, "town_V1"), "town_V1", null, 11, out _));
            Assert.False(NewsTellRules.Knows(F(FactKind.War, Importance.Realm, 0, "town_V1"), "town_V1", null, NewsTellRules.NewsHours + 1, out _));
            Assert.True(NewsTellRules.Knows(F(FactKind.War, Importance.Realm, 0, "town_V1"), "town_V1", null, NewsTellRules.NewsHours - 1, out _));
        }

        // ---------------------------------------------------------------- which first

        [Fact]
        public void GraverNewsComesFirstAtTheSameAgeAndDistance()
        {
            Fact local = F(FactKind.Bandits, Importance.Local, 90, "t"), realm = F(FactKind.War, Importance.Realm, 90, "t"), regional = F(FactKind.Raid, Importance.Regional, 90, "t");
            List<Fact> o = NewsTellRules.Order(new[] { local, regional, realm }, "t", null, 100, f => 10);
            Assert.Equal(new[] { realm.Id, regional.Id, local.Id }, o.Select(f => f.Id));
        }

        [Fact]
        public void NewerComesFirstAtTheSameImportance()
        {
            Fact old = F(FactKind.Raid, Importance.Regional, 10, "t"), fresh = F(FactKind.Raid, Importance.Regional, 90, "t");
            Assert.Equal(fresh.Id, NewsTellRules.Order(new[] { old, fresh }, "t", null, 100, f => 10)[0].Id);
        }

        [Fact]
        public void NearerComesFirstAtTheSameImportanceAndAge()
        {
            Fact far = F(FactKind.Raid, Importance.Regional, 90, "t"), near = F(FactKind.Raid, Importance.Regional, 90, "t");
            List<Fact> o = NewsTellRules.Order(new[] { far, near }, "t", null, 100, f => f == far ? 200 : 15);
            Assert.Equal(near.Id, o[0].Id);
        }

        [Fact]
        public void TodaysRaidNearbyOutranksLastWeeksFarWar()
        {
            // A step of importance is two days of age, a day's ride a day: a raid 20 km off this morning beats a war declared a week ago far away.
            Fact war = F(FactKind.War, Importance.Realm, 100 - 7 * 24, "t"), raid = F(FactKind.Raid, Importance.Regional, 96, "t");
            List<Fact> o = NewsTellRules.Order(new[] { war, raid }, "t", null, 100, f => f == raid ? 20 : 300);
            Assert.Equal(raid.Id, o[0].Id);
        }

        [Fact]
        public void TiesGoToTheNewerThenTheFirstRecorded()
        {
            Fact a = F(FactKind.Raid, Importance.Regional, 90, "t"), b = F(FactKind.Raid, Importance.Regional, 90, "t");
            Assert.Equal(a.Id, NewsTellRules.Order(new[] { b, a }, "t", null, 100, f => 10)[0].Id);
        }

        // ---------------------------------------------------------------- what is told

        [Fact]
        public void KnowingNothingIsNothingHeard()
        {
            Assert.Equal(NewsTellRules.Outcome.NothingHeard, NewsTellRules.Choose(new List<Fact>(), out Fact none));
            Assert.Null(none);
            Assert.Equal("Nothing that I've heard.", NewsTellRules.NoneText(NewsTellRules.Outcome.NothingHeard));
        }

        [Fact]
        public void TheFirstThePlayerHasNotHeardIsTold()
        {
            Fact heard = F(FactKind.War, Importance.Realm, 90, "t"), fresh = F(FactKind.Raid, Importance.Regional, 90, "t");
            heard.PlayerKnows = true;
            Assert.Equal(NewsTellRules.Outcome.Tell, NewsTellRules.Choose(new List<Fact> { heard, fresh }, out Fact told));
            Assert.Same(fresh, told);
        }

        [Fact]
        public void WhenThePlayerHasHeardItAllThereIsNothingNew()
        {
            Fact heard = F(FactKind.War, Importance.Realm, 90, "t");
            heard.PlayerKnows = true;
            Assert.Equal(NewsTellRules.Outcome.NothingNew, NewsTellRules.Choose(new List<Fact> { heard }, out _));
        }

        // ---------------------------------------------------------------- the lines (the shipped Vlandian table)

        [Fact]
        public void TheVlandianTableParsesWithItsTellLines()
        {
            Assert.Empty(Vlandia.Value.Problems);
            Assert.True(Vlandia.Value.Barks.Count(l => l.Set.StartsWith("frame_tell_") || l.Set.StartsWith("frame_lord_tell_")) >= 10);
        }

        [Theory]
        [InlineData("keeper")]
        [InlineData("towns")]
        [InlineData("merchant")]
        public void ARaidIsToldWithItsVillageAndWhen(string role)
        {
            var raid = new TalkFact { Kind = "raid", Place = NameOf("village"), HoursAgo = 30 };
            TalkLine l = NewsTellRules.PickTell(Vlandia.Value, role, raid, Names.Value, "vlandian/keeper1", (v, k) => true, 3, out bool spoken);
            Assert.NotNull(l);
            Assert.True(spoken);
            Assert.StartsWith("frame_tell_raid", l.Set);
            string said = TalkFrames.Render(l, raid, Names.Value);
            Assert.Contains(Names.Value.Get(raid.Place).Text, said);
            Assert.DoesNotContain("{", said);
        }

        [Fact]
        public void WithoutClipsTheLineIsShownNotSpoken()
        {
            var raid = new TalkFact { Kind = "raid", Place = NameOf("village"), HoursAgo = 30 };
            TalkLine l = NewsTellRules.PickTell(Vlandia.Value, "keeper", raid, Names.Value, "vlandian/keeper1", (v, k) => false, 3, out bool spoken);
            Assert.NotNull(l);
            Assert.False(spoken);
        }

        [Fact]
        public void AGuardHasNoTellLineSoTheAnswerFallsBackToWords()
        {
            var raid = new TalkFact { Kind = "raid", Place = NameOf("village"), HoursAgo = 30 };
            Assert.Null(NewsTellRules.PickTell(Vlandia.Value, "guard", raid, Names.Value, "vlandian/guard1", (v, k) => true, 3, out _));
        }

        [Fact]
        public void ARaidWhosePlaceIsNotAVillageFindsNoFrame()
        {
            var raid = new TalkFact { Kind = "raid", Place = NameOf("town"), HoursAgo = 30 };   // {village} cannot fill from a town
            Assert.Null(NewsTellRules.PickTell(Vlandia.Value, "keeper", raid, Names.Value, "v", (v, k) => true, 3, out _));
        }

        [Fact]
        public void AWarIsOursOrFarOff()
        {
            string k1 = Names.Value.ById.Values.Where(n => n.Kind == "kingdom").Select(n => n.Id).First();
            string k2 = Names.Value.ById.Values.Where(n => n.Kind == "kingdom").Select(n => n.Id).Skip(1).First();
            TalkLine ours = NewsTellRules.PickTell(Vlandia.Value, "keeper", new TalkFact { Kind = "war", Kingdom = k1, Kingdom2 = k2, Ours = true, HoursAgo = 5 }, Names.Value, "v", (v, k) => true, 1, out _);
            TalkLine far = NewsTellRules.PickTell(Vlandia.Value, "keeper", new TalkFact { Kind = "war", Kingdom = k1, Kingdom2 = k2, Ours = false, HoursAgo = 5 }, Names.Value, "v", (v, k) => true, 1, out _);
            Assert.Equal("frame_tell_war1", ours.Set);
            Assert.Equal("frame_tell_war2", far.Set);
        }

        [Fact]
        public void ALordsDeathNamesThemOnlyWhereTheyAreKnownWithTheRightTitle()
        {
            string lord = NameOf("lord");
            var known = new TalkFact { Kind = "death", Kingdom = NameOf("kingdom"), Hero = lord, HeroKnown = true, Lady = true, HoursAgo = 20 };
            for (int seed = 0; seed < 6; seed++)
            {
                TalkLine l = NewsTellRules.PickTell(Vlandia.Value, "keeper", known, Names.Value, "v", (v, k) => true, seed, out _);
                Assert.NotEqual("frame_lord_tell_death1", l.Set);   // never "Lord" of a lady
            }
            var unknown = new TalkFact { Kind = "death", Kingdom = NameOf("kingdom"), Hero = lord, HeroKnown = false, HoursAgo = 20 };
            Assert.Equal("frame_tell_death1", NewsTellRules.PickTell(Vlandia.Value, "keeper", unknown, Names.Value, "v", (v, k) => true, 0, out _).Set);
        }

        [Fact]
        public void NothingToTellHasItsOwnLines()
        {
            TalkLine none = NewsTellRules.PickNone(Vlandia.Value, "keeper", NewsTellRules.Outcome.NothingHeard, "v", (v, k) => true, out bool spoken);
            Assert.Equal("Nothing that I've heard.", none.Text);
            Assert.True(spoken);
            TalkLine known = NewsTellRules.PickNone(Vlandia.Value, "towns", NewsTellRules.Outcome.NothingNew, "v", (v, k) => false, out spoken);
            Assert.Equal("bark_tell_known", known.Set);
            Assert.False(spoken);
        }

        [Fact]
        public void TellLinesAreNeverSaidInPassing()
        {
            // Every tag ambient talk can set, the fact tags too, but never "tell": no tell line's condition holds.
            var everything = new HashSet<string>(AmbientTalkRules.KnownTags);
            everything.Remove(NewsTellRules.TellTag);
            foreach (TalkLine l in Vlandia.Value.All.Where(l => l.When.Source.Split(' ').Contains(NewsTellRules.TellTag)))
                Assert.False(l.When.Holds(everything), $"{l} would be said in passing");
            // And the planner, with a raid the town has heard and every clip, never picks one.
            var r = new AmbientTalkRules(Vlandia.Value, 7)
            {
                Facts = new List<TalkFact> { new TalkFact { Kind = "raid", Place = NameOf("village"), HoursAgo = 10 } },
                Names = Names.Value,
            };
            var people = new List<TalkPerson> { new TalkPerson { Id = 1, Role = "towns", Voice = "v", X = 2, Y = 2, Dist = 2.8f, InFront = true, FacesPlayer = true, Free = true } };
            var tags = new HashSet<string> { "anywhere", "street", "day", "raid", "local" };
            for (double now = 0; now < 3000; now += 7)
            {
                TalkScene s = r.PlanBark(now, people, tags, (v, k) => true, false);
                if (s == null) continue;
                foreach (TalkTurn t in s.Turns) Assert.DoesNotContain("tell", t.Line.Set);
            }
        }
    }
}
