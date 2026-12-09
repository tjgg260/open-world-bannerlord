using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-158 (tools/design/AII_BRIDGE.md): the AI Influence bridge's text, caps, snapshot and voice owner. The cases
    /// come from the audit's evening of 12-01: "settlement scene, , realm: .", the invented granary, two "Godric"s, two voices.</summary>
    public class AiiRulesTests
    {
        private static AiiRules.WhereIn Calioc(float m = 400f) => new AiiRules.WhereIn
        {
            Spot = "on the road", Settlement = "Calioc", SettlementKind = "village", MetresFrom = m, CompassFrom = "east",
            Lord = "Lord Aldric", Realm = "Vlandia", Time = "morning", Season = "summer", Weather = "dry",
        };

        [Fact]
        public void WhereNamesTheRealPlaceNotABlank()
        {
            string s = AiiRules.WhereLine(Calioc());
            Assert.Equal("You stand on the road 400 m east of Calioc, a village of Lord Aldric's, in the realm of Vlandia. Morning, summer, dry.", s);
            Assert.DoesNotContain(", ,", s);
            Assert.StartsWith("You stand on the road in Calioc,", AiiRules.WhereLine(Calioc(60f)));
            Assert.Contains("about 2 km east of Calioc", AiiRules.WhereLine(Calioc(2100f)));
        }

        [Fact]
        public void WhereInTheWildsAndWithGaps()
        {
            var w = new AiiRules.WhereIn { Spot = "in a wood", Time = "dusk" };
            Assert.Equal("You stand in a wood in the wilds, far from any settlement. Dusk.", AiiRules.WhereLine(w));
            var bare = new AiiRules.WhereIn { Settlement = "Sargot", SettlementKind = "town", MetresFrom = 0f };
            Assert.Equal("You stand out of doors in Sargot, a town.", AiiRules.WhereLine(bare));   // no lord, realm or time: nothing empty
        }

        [Fact]
        public void BearingsFromTheSpeakersFacing()
        {
            Assert.Equal("ahead", AiiRules.Bearing(1, 0, 10, 1));
            Assert.Equal("behind", AiiRules.Bearing(1, 0, -10, 1));
            Assert.Equal("to your left", AiiRules.Bearing(1, 0, 0, 10));    // facing east, north is on the left
            Assert.Equal("to your right", AiiRules.Bearing(1, 0, 0, -10));
            Assert.Equal("here", AiiRules.Bearing(1, 0, 0, 0));
            Assert.Equal("west", AiiRules.CompassOf(-100, 5));
            Assert.Equal("north-east", AiiRules.CompassOf(50, 50));
            Assert.Equal("south", AiiRules.CompassOf(0, -3));
        }

        [Fact]
        public void DistancesAsAPersonSaysThem()
        {
            Assert.Equal("close by", AiiRules.Distance(12f));
            Assert.Equal("110 m", AiiRules.Distance(108f));
            Assert.Equal("about 1 km", AiiRules.Distance(1040f));
            Assert.Equal("about 3 km", AiiRules.Distance(2700f));
        }

        [Fact]
        public void PlacesNearestFirstOncePerNameAndCapped()
        {
            var all = new List<AiiRules.Seen>
            {
                new AiiRules.Seen("the old timber tower mound", 1040f, "ahead"),
                new AiiRules.Seen("the chapel of ease", 110f, "to your left"),
                new AiiRules.Seen("the chapel of ease", 900f, "behind"),          // the same name further off: dropped
                new AiiRules.Seen("Jaculan", 5200f, "ahead"),                     // beyond sight: dropped
                new AiiRules.Seen("", 10f, "ahead"),                               // no name: dropped
                new AiiRules.Seen("the mill", 300f, "behind"),
                new AiiRules.Seen("the ford", 500f, "ahead"),
                new AiiRules.Seen("the well", 50f, "ahead"),
            };
            List<AiiRules.Seen> p = AiiRules.PickPlaces(all);
            Assert.Equal(AiiRules.MaxPlaces, p.Count);
            Assert.Equal(new[] { "the well", "the chapel of ease", "the mill", "the ford" }, p.ConvertAll(x => x.Name).ToArray());
            Assert.Equal(110f, p[1].Metres);
        }

        [Fact]
        public void SightNamesOnlyWhatIsThere()
        {
            var p = new List<AiiRules.Seen> { new AiiRules.Seen("the chapel of ease", 110f, "to your left"), new AiiRules.Seen("the old timber tower mound", 1040f, "ahead") };
            Assert.Equal("In sight: the chapel of ease, 110 m to your left; the old timber tower mound, about 1 km ahead. Name only these.", AiiRules.SightLine(p));
            // the granary case: with nothing in sight the model is told plainly not to name a building
            Assert.Equal("Nothing built is in sight here; do not name any building.", AiiRules.SightLine(new List<AiiRules.Seen>()));
        }

        [Fact]
        public void SightKeepsWholePlacesUnderTheCap()
        {
            var p = new List<AiiRules.Seen>();
            for (int i = 0; i < 4; i++) p.Add(new AiiRules.Seen(new string('x', 90) + i, 100f * (i + 1), "ahead"));
            string s = AiiRules.SightLine(p);
            Assert.True(s.Length <= AiiRules.SightCap, s.Length.ToString());
            Assert.EndsWith(". Name only these.", s);
            Assert.DoesNotContain("x3", s);   // the fourth did not fit and is left out whole
        }

        [Fact]
        public void WhoGivesOneNameAndTheRealHome()
        {
            var w = new AiiRules.WhoIn { Name = "Aldric", Trade = "reaper", Home = "Calioc", Age = "about 50", Voice = "old and soft-spoken" };
            Assert.Equal("Your name is Aldric, a reaper of Calioc, about 50; your voice is old and soft-spoken. You live in Calioc, not here.", AiiRules.WhoLine(w));
            w.AtHome = true;
            Assert.EndsWith("You are at home in Calioc.", AiiRules.WhoLine(w));
            Assert.Equal("You are an innkeeper.", AiiRules.WhoLine(new AiiRules.WhoIn { Trade = "innkeeper" }));
        }

        [Fact]
        public void TradesAgesTimesAndSpots()
        {
            Assert.Equal("villager", AiiRules.TradeOf("Villager", false, false));
            Assert.Equal("townswoman", AiiRules.TradeOf("Townsfolk", true, true));
            Assert.Equal("countryman", AiiRules.TradeOf("Townsfolk", false, false));
            Assert.Equal("innkeeper", AiiRules.TradeOf("Tavernkeeper", false, true));
            Assert.Null(AiiRules.TradeOf("Bandit", false, false));
            Assert.Null(AiiRules.TradeOf("NotAnOccupation", false, false));
            Assert.Equal("young", AiiRules.AgeWord(18f));
            Assert.Equal("about 50", AiiRules.AgeWord(47f));
            Assert.Equal("old", AiiRules.AgeWord(70f));
            Assert.Equal("", AiiRules.AgeWord(0f));
            Assert.Equal("dawn", AiiRules.TimeWord(6f));
            Assert.Equal("morning", AiiRules.TimeWord(9.5f));
            Assert.Equal("night", AiiRules.TimeWord(23f));
            Assert.Equal("night", AiiRules.TimeWord(-1f));
            Assert.Equal("on the road", AiiRules.SpotWord(true, 50f, true));
            Assert.Equal("in the fields", AiiRules.SpotWord(false, 400f, true));
            Assert.Equal("out in the country", AiiRules.SpotWord(false, 400f, false));
            Assert.Equal("out in the country", AiiRules.SpotWord(false, 3000f, true));
        }

        [Fact]
        public void KnowsMarksTruthAndKeepsWholeFacts()
        {
            var k = new List<AiiRules.Known>
            {
                new AiiRules.Known("The bridge toll is three coppers now.", true),
                new AiiRules.Known("bandits on the mill road", false),
            };
            Assert.Equal("You know: The bridge toll is three coppers now (true); bandits on the mill road (rumour).", AiiRules.KnowsLine(k));
            Assert.Equal("", AiiRules.KnowsLine(new List<AiiRules.Known>()));
            var many = new List<AiiRules.Known>();
            for (int i = 0; i < 9; i++) many.Add(new AiiRules.Known("fact number " + i + " " + new string('y', 60), i % 2 == 0));
            string s = AiiRules.KnowsLine(many);
            Assert.True(s.Length <= AiiRules.KnowsCap);
            Assert.DoesNotContain("fact number " + AiiRules.MaxFacts, s);   // at most MaxFacts
            Assert.EndsWith(").", s);
        }

        [Fact]
        public void ATurnStaysUnderItsBudget()
        {
            string longName = new string('n', 400);
            var w = Calioc(); w.Settlement = longName; w.Lord = longName; w.Realm = longName;
            string where = AiiRules.WhereLine(w);
            string who = AiiRules.WhoLine(new AiiRules.WhoIn { Name = longName, Trade = longName, Home = longName });
            Assert.True(where.Length <= AiiRules.WhereCap);
            Assert.True(who.Length <= AiiRules.WhoCap);
            Assert.True(AiiRules.TurnTotalCap <= 1200);
            Assert.True(AiiRules.WorldRules.Length <= AiiRules.WorldRulesCap);
        }

        [Fact]
        public void CapCutsAtAWord()
        {
            Assert.Equal("", AiiRules.Cap(null, 10));
            Assert.Equal("short", AiiRules.Cap(" short ", 10));
            Assert.Equal("one two.", AiiRules.Cap("one two three four", 10));
            Assert.Equal("abcdefghij", AiiRules.Cap("abcdefghijklmnop", 10));   // one long word: a hard cut
        }

        [Fact]
        public void ResidentIdsParse()
        {
            Assert.Equal(11, AiiRules.ResidentIndex("scene_agent_11"));
            Assert.Equal(0, AiiRules.ResidentIndex("scene_agent_0"));
            Assert.Equal(-1, AiiRules.ResidentIndex("lord_1_1"));
            Assert.Equal(-1, AiiRules.ResidentIndex("scene_agent_"));
            Assert.Equal(-1, AiiRules.ResidentIndex("scene_agent_1x"));
            Assert.Equal(-1, AiiRules.ResidentIndex(null));
            Assert.Equal(-1, AiiRules.ResidentIndex("scene_agent_99999999999"));
        }

        [Fact]
        public void NoTwoNearMenShareAName()
        {
            // the audit's two "Godric"s: the second asks again and gets another name
            var taken = new HashSet<string> { "Godric" };
            string[] picks = { "Godric", "Osric", "Ulf" };
            Assert.Equal("Osric", AiiRules.PickName(i => picks[i % picks.Length], taken, "Calioc"));
            // the same person (same seed) always gets the same name
            Assert.Equal(AiiRules.PickName(i => picks[i % 3], taken, "Calioc"), AiiRules.PickName(i => picks[i % 3], taken, "Calioc"));
            // a culture with one name left: a byname, never a clash
            Assert.Equal("Godric the Younger", AiiRules.PickName(i => "Godric", taken, "Calioc"));
            taken.Add("Godric the Younger"); taken.Add("Godric the Elder");
            Assert.Equal("Godric of Calioc", AiiRules.PickName(i => "Godric", taken, "Calioc"));
            Assert.Null(AiiRules.PickName(i => null, taken, "Calioc"));
        }

        [Fact]
        public void SnapshotGivesNotesByResidentAndNothingToStrangers()
        {
            var by = new Dictionary<int, AiiRules.Resident> { [11] = new AiiRules.Resident(11, 3, "Aldric", "Your name is Aldric.") };
            var turns = new Dictionary<int, string> { [11] = "You stand in the fields." };
            var s = new AiiRules.Snapshot(5f, by, turns, "You stand on the road.");
            Assert.Equal("Your name is Aldric.", s.NotesFor("scene_agent_11"));
            Assert.Equal("Aldric", s.NameFor("scene_agent_11"));
            Assert.Equal("", s.NotesFor("scene_agent_5"));       // not in the snapshot: no one else's notes
            Assert.Equal("", s.NotesFor("lord_1_1"));            // heroes are AI Influence's own
            Assert.Equal("You stand in the fields.", s.TurnFor("scene_agent_11"));
            Assert.Equal("You stand on the road.", s.TurnFor("lord_1_1"));
            Assert.Equal("", AiiRules.Snapshot.Empty.NotesFor("scene_agent_11"));
            Assert.Equal("", AiiRules.Snapshot.Empty.TurnFor("scene_agent_11"));
        }

        [Fact]
        public void RebuildOnlyWhileTalkingAndAtMostOnceASecond()
        {
            Assert.False(AiiRules.ShouldRebuild(false, false, 10f, 0f));   // no talk: never
            Assert.True(AiiRules.ShouldRebuild(true, false, 10f, 9.9f));   // a new talk: at once
            Assert.False(AiiRules.ShouldRebuild(true, true, 10f, 9.5f));
            Assert.True(AiiRules.ShouldRebuild(true, true, 10.5f, 9.5f));
        }

        [Fact]
        public void PersonKeysTellAReusedIndexApart()
        {
            Assert.NotEqual(AiiRules.PersonKey(11, 1), AiiRules.PersonKey(11, 2));
            Assert.NotEqual(AiiRules.PersonKey(1, 11), AiiRules.PersonKey(11, 1));
            Assert.NotEqual(AiiRules.PersonKey(0, -1), AiiRules.PersonKey(-1, 0));
        }

        [Fact]
        public void OneVoicePerPerson()
        {
            var v = new AiiRules.VoiceOwner();
            long peasant = AiiRules.PersonKey(11, 1), townsman = AiiRules.PersonKey(5, 1);
            Assert.True(v.MayVoiceOurs(peasant));
            // the peasant: AI Influence spoke first, then our bark nine seconds later must not voice him
            v.AiiSpoke(peasant);
            Assert.False(v.MayVoiceOurs(peasant));
            v.OursSpoke(peasant);
            Assert.False(v.MayVoiceOurs(peasant));
            Assert.False(v.OursFirst(peasant));
            // the townsman: ours voiced six lines first, then AI Influence spoke: ours steps back, and its persona is passed on
            v.OursSpoke(townsman);
            Assert.True(v.MayVoiceOurs(townsman));
            v.AiiSpoke(townsman);
            Assert.False(v.MayVoiceOurs(townsman));
            Assert.True(v.OursFirst(townsman));
            // the index goes to another man: he starts clean
            v.Forget(peasant);
            Assert.True(v.MayVoiceOurs(peasant));
            Assert.True(v.MayVoiceOurs(AiiRules.PersonKey(11, 2)));
        }
    }
}
