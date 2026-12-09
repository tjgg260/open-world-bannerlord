using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125: the land simulation's anchors, causes and trips (LIVING_LAND.md sections 2.3 and 8).</summary>
    public class LandTablesTests
    {
        private const string TripHead = "# from\tto\tkind\tsrc\tper_day\tseason\thour_from\thour_to\tgoods\tpeople\tbeasts\tpath_ids";

        private static LandTrip Trip(string src, string perDay, string season = "", string hours = "6\t18") =>
            LandTrip.Read(new[] { TripHead, $"lp_farm_1\tlp_mill_2\tmill\t{src}\t{perDay}\t{season}\t{hours}\tgrain\t2\t1\tlg_1;lg_2" }, new List<string>()).Single();

        [Fact]
        public void ATripIsReadWhole()
        {
            LandTrip t = Trip("run", "3", "spring,summer");
            Assert.Equal("lp_farm_1", t.From);
            Assert.Equal("mill", t.Kind);
            Assert.Equal(2, t.People);
            Assert.Equal(1, t.Beasts);
            Assert.Equal(new[] { "lg_1", "lg_2" }, t.Paths);
            Assert.True(t.InSeason("spring"));
            Assert.False(t.InSeason("winter"));
            Assert.True(Trip("run", "3").InSeason("winter"));         // none named: all
        }

        [Fact]
        public void OnlyARunTripIsOursToShow()
        {
            Assert.True(Trip("run", "1").Ours);
            Assert.False(Trip("campaign", "1").Ours);                 // a villager party or a caravan: PartyPresence shows it
            Assert.False(Trip("", "1").Ours);                         // not said: not spawned
        }

        [Fact]
        public void DeparturesAreTheSameOnEveryMachineAndKeepToTheirHours()
        {
            LandTrip t = Trip("run", "3");
            List<float> day = t.Departures(57);
            Assert.Equal(3, day.Count);
            Assert.Equal(day, Trip("run", "3").Departures(57));
            Assert.All(day, h => Assert.InRange(h, 6f, 18f));
            Assert.Equal(day.OrderBy(h => h), day);                   // in order through the day
            Assert.NotEqual(day, t.Departures(58));                   // another day, other hours
        }

        [Fact]
        public void APartOfATripGoesOnSomeDaysInItsShare()
        {
            LandTrip t = Trip("run", "0.25");
            int went = Enumerable.Range(0, 400).Count(d => t.Departures(d).Count == 1);
            Assert.InRange(went, 70, 130);                            // about a quarter of 400
            Assert.All(Enumerable.Range(0, 50), d => Assert.InRange(t.Departures(d).Count, 0, 1));
            Assert.Empty(Trip("run", "0").Departures(1));
            Assert.Empty(Trip("run", "2", "", "18\t6").Departures(1)); // hours that make no sense: none
        }

        [Fact]
        public void ABadRowIsSaidAndTheRestIsRead()
        {
            var problems = new List<string>();
            List<LandTrip> ts = LandTrip.Read(new[] { TripHead, "a\t\tmill\trun\t1", "a\tb\tmill\trun\tmany", "a\tb\tmill\trun\t1" }, problems);
            Assert.Single(ts);
            Assert.Equal(2, problems.Count);
            problems.Clear();
            Assert.Empty(LandTrip.Read(new[] { "a\tb\tmill\trun\t1" }, problems));
            Assert.Contains("no header row", problems);
        }

        [Fact]
        public void AnchorsAreByPlace()
        {
            var problems = new List<string>();
            Dictionary<string, List<LandAnchor>> by = LandAnchor.Read(new[]
            {
                "# point_id\trole\tx\ty\tz\tfacing", "lp_mill_2\tapproach\t10\t20\t3\t90", "lp_mill_2\twork_1\t11\t21\t3\t", "lp_mill_2\t\t1\t1\t1\t",
                "lp_mill_2\tsit_1\tx\t1\t1\t",
            }, problems);
            Assert.Equal(new[] { "approach", "work_1" }, by["lp_mill_2"].Select(a => a.Role));
            Assert.Equal(90f, by["lp_mill_2"][0].Facing);
            Assert.Equal(2, problems.Count);
        }

        private static string Token(string name) => name == "YEAR" ? "1060" : name == "LINK:market" ? "Sargot" : null;

        [Fact]
        public void ACauseIsSaidWithItsTokensOrNotAtAll()
        {
            var problems = new List<string>();
            LandCauses c = LandCauses.Read(new[]
            {
                "# code\tsentence", "drinkers\tA house has stood here since {YEAR}, for the folk on the {LINK:market} road.", "drinkers\tAgain", "lonely\tNo one lives near.", "empty\t",
                "broken\tSince {YEAR",
            }, problems);
            Assert.Equal(3, c.Count);                                 // drinkers, lonely, broken
            Assert.Equal("A house has stood here since 1060, for the folk on the Sargot road.", c.Say("drinkers", Token));
            Assert.Equal("No one lives near.", c.Say("LONELY", Token));
            Assert.Null(c.Say("unknown", Token));
            Assert.Null(c.Say("broken", Token));                      // an unclosed token
            Assert.Null(LandCauses.Read(new[] { "# code\tsentence", "a\tBy {FOUNDER}." }, problems).Say("a", Token));   // a token nobody knows: never said with a hole
            Assert.Contains(problems, p => p.Contains("twice"));
            Assert.Contains(problems, p => p.Contains("'empty'"));
        }
    }
}
