using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 ambient talk's rules (Gameplay/Alive/AmbientTalkRules.cs, tools/design/AMBIENT_TALK.md): the shipped line table,
    /// conditions, who speaks, distance, frequency, no repeats, priority and ducking.</summary>
    public class AmbientTalkRulesTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        private static string TablePath(string culture) => RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", culture + ".tsv");

        private static TalkTable Shipped(string culture = "vlandia") => TalkTable.Parse(File.ReadAllText(TablePath(culture)));

        public static IEnumerable<object[]> CultureIds => AmbientTalkRules.Cultures.Select(c => new object[] { c });

        private static readonly Func<string, string, bool> AllVoiced = (v, k) => v != null;

        private static HashSet<string> Tags(params string[] t) => new HashSet<string>(t) { "anywhere" };   // (the runtime always has "anywhere" true)

        private static TalkPerson P(int id, string role, float x, float y, string voice = null, bool front = true, bool faces = true) =>
            new TalkPerson { Id = id, Role = role, Voice = voice ?? (role == "merchant" ? "merchant1" : role == "guard" ? "guard1" : "towns" + (id % 2 + 1)),
                             X = x, Y = y, Dist = (float)Math.Sqrt(x * x + y * y), InFront = front, FacesPlayer = faces, Free = true };

        private const string Small = TalkTable.Header + "\n" +
            "open\tconvo\topen\t\ttowns\t-\tMorning to you.\n" +
            "close\tconvo\tclose\t\ttowns\t-\tMind how you go.\n" +
            "plain\tconvo\tbody\tA\ttowns/towns\t-\tBread's gone up.\n" +
            "plain\tconvo\tbody\tB\ttowns/towns\t-\tIt's the millers.\n" +
            "war\tconvo\tbody\tA\ttowns/towns\twar\tMore men called up.\n" +
            "war\tconvo\tbody\tB\ttowns/towns\twar\tAgain?\n" +
            "b\tbark\tline\t\ttowns\t-\tGood day.\n" +
            "b\tbark\tline\t\ttowns\tcrime\tKeep away from me.\n" +
            "h\thawk\tline\t\tmerchant\tday\tFresh bread!\n";

        [Fact]
        public void ShippedTableParsesCleanly()
        {
            TalkTable t = Shipped();
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            Assert.True(t.Bodies.Count >= 6, $"{t.Bodies.Count} conversation bodies");
            Assert.True(t.Openers.Count >= 8 && t.Closers.Count >= 6);
            Assert.True(t.Barks.Count(b => b.Kind == TalkKind.Bark) >= 20);
            Assert.True(t.Barks.Count(b => b.Kind == TalkKind.Hawk) >= 4);
            // every body alternates speakers: nobody answers themself
            foreach (TalkSet s in t.Bodies)
                for (int i = 1; i < s.Lines.Count; i++) Assert.NotEqual(s.Lines[i - 1].Speaker, s.Lines[i].Speaker);
        }

        /// <summary>Every culture's table: clean, alternating, and each family's budget (AMBIENT_TALK.md section 4; tools/voice/check_ambient.py
        /// holds the same rules for the writers).</summary>
        [Theory]
        [MemberData(nameof(CultureIds))]
        public void EveryCultureTableIsCleanAndFull(string culture)
        {
            string raw = File.ReadAllText(TablePath(culture));
            Assert.False(raw.Contains('\r'), $"{culture}: CRLF line endings (the repo is LF)");
            TalkTable t = TalkTable.Parse(raw);
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            foreach (TalkSet s in t.Bodies)
                for (int i = 1; i < s.Lines.Count; i++) Assert.NotEqual(s.Lines[i - 1].Speaker, s.Lines[i].Speaker);
            int Lines(string prefix) => t.All.Count(l => l.Set == prefix || l.Set.StartsWith(prefix));
            var least = new Dictionary<string, int> { ["open"] = 10, ["close"] = 8, ["small_"] = 36, ["news_"] = 48, ["bark_"] = 40, ["guard_"] = 25,
                                                      ["hawk"] = 20, ["tavern_"] = 30, ["road_"] = 20, ["work_"] = 20, ["frame_"] = 36 };
            foreach (var kv in least) Assert.True(Lines(kv.Key) >= kv.Value, $"{culture}: {kv.Key} has {Lines(kv.Key)} lines, at least {kv.Value}");
            Assert.InRange(t.All.Count, 290, 700);
            var modern = new System.Text.RegularExpressions.Regex(@"\b(ok|okay|guys?|kids?|hello|yeah|minutes?|o'clock|police|gun|coffee|potato(es)?)\b",
                                                                  System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (TalkLine l in t.All)
            {
                Assert.False(modern.IsMatch(l.Text), $"{culture}: out of period: {l.Text}");
                int words = l.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                Assert.InRange(words, 1, 20);
            }
            Assert.Equal(t.All.Count, t.All.Select(l => l.Key).Distinct().Count());   // no line twice in a culture
        }

        [Fact]
        public void TheVoicedSliceIsStillInVlandiasTable()
        {
            var keys = new HashSet<string>(Shipped("vlandia").All.Select(l => l.Key));
            string[] slice = File.ReadAllLines(RepoPath("tools", "voice", "ambient_slice_sargot.txt")).Where(x => x.Trim().Length > 0).ToArray();
            Assert.Equal(67, slice.Length);
            foreach (string text in slice) Assert.True(keys.Contains(TalkTable.Key(text)), $"a voiced line left the table: {text}");
        }

        /// <summary>The world shows: with a piece of news true, two townsfolk soon talk about it, in every culture.</summary>
        [Theory]
        [MemberData(nameof(CultureIds))]
        public void EachCultureTalksAboutTheNews(string culture)
        {
            TalkTable t = Shipped(culture);
            foreach (string news in new[] { "war", "battle", "famine", "raid", "siege", "unrest", "festival" })
            {
                int about = 0;
                for (int seed = 0; seed < 80; seed++)
                {
                    var r = new AmbientTalkRules(t, seed);
                    TalkScene s = r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0) }, Tags(news, "day", "street", "market"), AllVoiced);
                    if (s != null && t.Bodies.First(b => b.Id == s.SetId).When.Tags().Contains(news)) about++;
                }
                Assert.True(about >= 12, $"{culture}: with {news} true, only {about} of 80 conversations were about it");   // one in seven at least (measured 21-66 %)
            }
        }

        /// <summary>The tavern and the road have talk of their own, and the street's market calls stay out of the tavern.</summary>
        [Theory]
        [MemberData(nameof(CultureIds))]
        public void PlacesHaveTheirOwnTalk(string culture)
        {
            TalkTable t = Shipped(culture);
            var tavern = Tags("tavern", "evening");
            Assert.Contains(t.All, l => l.When.Source.Contains("tavern") && l.When.Holds(tavern));
            Assert.Contains(t.All, l => (l.When.Source.Contains("road") || l.When.Source.Contains("village")) && l.When.Holds(Tags("road", "day")) || l.When.Holds(Tags("village", "day")) && l.Set.StartsWith("road_"));
            var r = new AmbientTalkRules(t);
            int heard = 0;
            // an evening and then a night in the tavern, a patron near the player and the keeper at the bar
            for (double now = 0; now < 2400; now += 1)
            {
                var tags = now < 1200 ? tavern : Tags("tavern", "night");
                var people = new List<TalkPerson> { P(500 + (int)(now / 40), "towns", 2, 0), P(9000 + (int)(now / 600), "keeper", 3, 1) };
                TalkScene s = r.PlanBark(now, people, tags, AllVoiced, false);
                if (s == null) continue;
                heard++;
                Assert.NotEqual(TalkKind.Hawk, s.Kind);
                Assert.True(s.Turns[0].Line.When.Tags().Contains("tavern") || s.Turns[0].Line.When.Tags().Contains("anywhere"), s.Turns[0].Line.ToString());   // a line written for the tavern or for any place, never the street's
                r.Heard(s.Turns[0].Line, now);
                r.Ended(s, now + 3, tags);
            }
            Assert.True(heard >= 3, $"{culture}: {heard} barks in a tavern evening and night");
        }

        [Fact]
        public void KeyMatchesTheVoicePack()
        {
            // tools/voice/voice_pack.py keys: "Ask away." -> cwe_v_20d0a445 (the Sargot pack's clip name)
            Assert.Equal("cwe_v_20d0a445", TalkTable.Key("Ask away."));
            Assert.Equal(TalkTable.Key("Ask   away."), TalkTable.Key("{=x}<b>ASK away.</b>"));
        }

        [Fact]
        public void TableRefusesBadRows()
        {
            TalkTable t = TalkTable.Parse(TalkTable.Header + "\n" +
                "x\tconvo\tbody\tA\ttowns/towns\t-\tHello {NAME}.\n" +
                "y\tconvo\tbody\tC\ttowns/towns\t-\tWho am I?\n" +
                "z\tbark\tline\t\ttowns\tsunny\tNice day.\n" +
                "w\tbark\tline\t\tbaker\t-\tBread.\n" +
                "v\tconvo\tbody\tA\ttowns/towns\t-\tAlone.\n");
            Assert.Contains(t.Problems, p => p.Contains("unknown slot {NAME}"));   // a name slot is a frame's, and NAME is none of them
            Assert.Contains(t.Problems, p => p.Contains("speaker"));
            Assert.Contains(t.Problems, p => p.Contains("unknown tag"));
            Assert.Contains(t.Problems, p => p.Contains("unknown role"));
            Assert.Contains(t.Problems, p => p.Contains("two lines or more"));
        }

        [Fact]
        public void Conditions()
        {
            var c = new TalkCondition("war !siege day|morning");
            Assert.True(c.Holds(Tags("war", "day")));
            Assert.False(c.Holds(Tags("war", "siege", "day")));
            Assert.False(c.Holds(Tags("war", "night")));
            Assert.True(TalkCondition.Always.Holds(Tags()));
            Assert.True(new TalkCondition("-").Holds(Tags()));
            Assert.True(c.NamesTrueNews(Tags("war", "day")));
            Assert.False(new TalkCondition("!war").NamesTrueNews(Tags("war")));
            Assert.False(new TalkCondition("day").NamesTrueNews(Tags("day")));
        }

        [Fact]
        public void APairInFrontTalksInTurns()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small));
            var people = new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11.5f, 0.5f) };
            TalkScene s = r.PlanConvo(0, people, Tags("day"), AllVoiced);
            Assert.NotNull(s);
            Assert.Equal("plain", s.SetId);   // the war set needs "war"
            Assert.Equal(new[] { "Morning to you.", "Bread's gone up.", "It's the millers.", "Mind how you go." }, s.Turns.Select(x => x.Line.Text).ToArray());
            // the opener is the one who does not open the body; the closer the one who did not end it
            Assert.Equal(s.B, s.Turns[0].Person);
            Assert.Equal(s.A, s.Turns[1].Person);
            Assert.Equal(s.B, s.Turns[2].Person);
            Assert.Equal(s.A, s.Turns[3].Person);
            Assert.Null(r.PlanConvo(1, people, Tags("day"), AllVoiced));   // one at a time
        }

        [Fact]
        public void NoPairTooFarApartTooFarAwayOrBehind()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small));
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 16, 0) }, Tags(), AllVoiced));          // 6 m apart
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 23, 0), P(2, "towns", 24, 0) }, Tags(), AllVoiced));          // 23 m off
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0, front: false), P(2, "towns", 11, 0, front: false) }, Tags(), AllVoiced)); // behind
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 2, 0), P(2, "towns", 3, 0) }, Tags(), AllVoiced));            // right beside you
            var unvoiced = new List<TalkPerson> { P(1, "towns", 10, 0),
                                                  new TalkPerson { Id = 2, Role = "towns", Voice = null, X = 11, Y = 0, Dist = 11, InFront = true, Free = true } };
            Assert.Null(r.PlanConvo(0, unvoiced, Tags(), AllVoiced));   // no voice: silent, never text alone
        }

        [Fact]
        public void ASetWithOneUnvoicedLineIsNotPlayed()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small));
            string missing = TalkTable.Key("It's the millers.");
            var people = new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0) };
            Assert.Null(r.PlanConvo(0, people, Tags(), (v, k) => k != missing));
            TalkScene s = r.PlanConvo(0, people, Tags("war"), (v, k) => k != missing);
            Assert.Equal("war", s.SetId);
        }

        [Fact]
        public void NoRepeatsAndGaps()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small));
            var tags = Tags();
            var people = new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0), P(3, "towns", 12, 1), P(4, "towns", 12.5f, 2) };
            TalkScene s = r.PlanConvo(0, people, tags, AllVoiced);
            foreach (TalkTurn t in s.Turns) r.Heard(t.Line, 1);
            r.Ended(s, 10, tags);
            Assert.True(r.NextConvoAt >= 10 + r.ConvoGapMin && r.NextConvoAt <= 10 + r.ConvoGapMax);
            Assert.Null(r.PlanConvo(r.NextConvoAt - 1, people, tags, AllVoiced));       // the gap
            Assert.Null(r.PlanConvo(r.NextConvoAt + 1, people, tags, AllVoiced));       // the only plain set was heard: silence, not a repeat
            Assert.Null(r.PlanConvo(r.SetFresh - 1, people, tags, AllVoiced));
            TalkScene again = r.PlanConvo(r.SetFresh + 5, people, tags, AllVoiced);    // an hour on, it may come back
            Assert.NotNull(again);
            Assert.Equal("plain", again.SetId);
        }

        [Fact]
        public void APersonIsNotInTwoScenesWithinTheCooldown()
        {
            TalkTable t = TalkTable.Parse(Small + "plain2\tconvo\tbody\tA\ttowns/towns\t-\tCold today.\nplain2\tconvo\tbody\tB\ttowns/towns\t-\tColder tomorrow.\n");
            var r = new AmbientTalkRules(t);
            var tags = Tags();
            var people = new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0) };
            TalkScene s = r.PlanConvo(0, people, tags, AllVoiced);
            r.Ended(s, 5, tags);
            Assert.Null(r.PlanConvo(r.NextConvoAt + 1, people, tags, AllVoiced));         // same two, under 180 s
            Assert.NotNull(r.PlanConvo(5 + r.PersonSceneCooldown + r.ConvoGapMax, people, tags, AllVoiced));
        }

        [Fact]
        public void NewsIsLouderThanSmallTalk()
        {
            int war = 0, n = 400;
            for (int seed = 0; seed < n; seed++)
            {
                var r = new AmbientTalkRules(TalkTable.Parse(Small), seed);
                TalkScene s = r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0) }, Tags("war"), AllVoiced);
                if (s.SetId == "war") war++;
            }
            Assert.InRange(war, n * 0.70, n * 0.90);   // war weighs 4 against small talk's 1: four times in five
        }

        [Fact]
        public void BarksNearFacingOncePerPerson()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small));
            var tags = Tags("night");
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { P(1, "towns", 6, 0) }, tags, AllVoiced, false));               // 6 m on foot
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { P(1, "towns", 3, 0, faces: false) }, tags, AllVoiced, false)); // back turned
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { P(1, "towns", 3, 0) }, tags, AllVoiced, true));                // a conversation is heard
            TalkScene s = r.PlanBark(0, new List<TalkPerson> { P(1, "towns", 3, 0), P(2, "towns", 2, 0) }, tags, AllVoiced, false);
            Assert.Equal(2, s.A);   // the nearer
            Assert.Equal("Good day.", s.Turns[0].Line.Text);
            r.Heard(s.Turns[0].Line, 0);
            r.Ended(s, 2, tags);
            Assert.True(r.NextBarkAt >= 2 + r.BarkGapMin * 2 - 0.01);   // night halves the pace
            var crime = Tags("crime");
            TalkScene c = r.PlanBark(r.NextBarkAt + 1, new List<TalkPerson> { P(2, "towns", 2, 0) }, crime, AllVoiced, false);
            Assert.Null(c);   // person 2 barked under 600 s ago
            c = r.PlanBark(r.NextBarkAt + 1, new List<TalkPerson> { P(3, "towns", 7, 0) }, Tags("crime", "mounted"), AllVoiced, false);
            Assert.Equal("Keep away from me.", c.Turns[0].Line.Text);   // 7 m reaches a rider; "Good day." was just heard
        }

        [Fact]
        public void HawkersCallByDayAtTheirOwnPace()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small)) { BarkGapMin = 5, BarkGapMax = 5 };   // the bark gap well inside the hawker's own 30-60 s
            var m = new List<TalkPerson> { P(7, "merchant", 12, 0, faces: false) };
            Assert.Null(r.PlanBark(0, m, Tags("night"), AllVoiced, false));
            TalkScene s = r.PlanBark(0, m, Tags("day"), AllVoiced, false);
            Assert.Equal(TalkKind.Hawk, s.Kind);
            r.Ended(s, 2, Tags("day"));
            Assert.Null(r.PlanBark(r.NextBarkAt + 0.5, m, Tags("day"), AllVoiced, false));   // its own 30-60 s
        }

        // ---- D107 (ambient_talk_passing): a walker who faces the player may remark in passing; never more than that

        /// <summary>Someone walking in a settlement, as Gather sees them with ambient_talk_passing on (free, walking).</summary>
        private static TalkPerson W(int id, string role, float x, float y, bool front = true, bool faces = true)
        {
            TalkPerson p = P(id, role, x, y, front: front, faces: faces);
            p.Walking = true;
            return p;
        }

        [Fact]
        public void Passing_AWalkerRemarksOnlyWithTheSwitch()
        {
            var off = new AmbientTalkRules(TalkTable.Parse(Small));
            Assert.Null(off.PlanBark(0, new List<TalkPerson> { W(1, "towns", 3, 0) }, Tags("day"), AllVoiced, false));
            var on = new AmbientTalkRules(TalkTable.Parse(Small)) { PassingBarks = true };
            TalkScene s = on.PlanBark(0, new List<TalkPerson> { W(1, "towns", 3, 0) }, Tags("day"), AllVoiced, false);
            Assert.NotNull(s);
            Assert.Equal(TalkKind.Bark, s.Kind);
            Assert.True(s.Passing);
            Assert.Equal(1, s.A);
            // someone standing still barks as before, not "in passing"
            var still = new AmbientTalkRules(TalkTable.Parse(Small)) { PassingBarks = true };
            TalkScene t = still.PlanBark(0, new List<TalkPerson> { P(2, "towns", 3, 0) }, Tags("day"), AllVoiced, false);
            Assert.False(t.Passing);
        }

        [Fact]
        public void Passing_AWalkerNeverStartsOrJoinsAConversation()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small)) { PassingBarks = true };
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { W(1, "towns", 10, 0), W(2, "towns", 11, 0) }, Tags("day"), AllVoiced));   // two walkers
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0), W(2, "towns", 11, 0) }, Tags("day"), AllVoiced));   // one stands, one walks by
            Assert.NotNull(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0) }, Tags("day"), AllVoiced)); // two standing: as before
        }

        [Fact]
        public void Passing_KeepsTheBarkRules()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small)) { PassingBarks = true };
            var tags = Tags("night");
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { W(1, "towns", 6, 0) }, tags, AllVoiced, false));               // 6 m on foot
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { W(1, "towns", 3, 0, faces: false) }, tags, AllVoiced, false)); // walking away
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { W(1, "towns", 3, 0) }, tags, AllVoiced, true));                // a conversation is heard
            TalkScene s = r.PlanBark(0, new List<TalkPerson> { W(1, "towns", 4, 0), P(2, "towns", 2, 0) }, tags, AllVoiced, false);
            Assert.Equal(2, s.A);            // the nearer, standing or walking
            Assert.False(s.Passing);
            r.Ended(s, 2, tags);
            Assert.Null(r.PlanBark(r.NextBarkAt - 1, new List<TalkPerson> { W(3, "towns", 3, 0) }, tags, AllVoiced, false));   // the gap holds
            TalkScene m = r.PlanBark(r.NextBarkAt + 1, new List<TalkPerson> { W(3, "towns", 7, 0) }, Tags("crime", "mounted"), AllVoiced, false);
            Assert.NotNull(m);               // 7 m reaches a rider
            Assert.True(m.Passing);
            r.Ended(m, r.NextBarkAt + 2, tags);
            Assert.Null(r.PlanBark(r.NextBarkAt + 1, new List<TalkPerson> { W(3, "towns", 3, 0) }, Tags("crime"), AllVoiced, false));   // once in 10 minutes each
        }

        [Fact]
        public void Passing_AWalkingTraderDoesNotHawk()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small)) { PassingBarks = true };
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { W(7, "merchant", 12, 0, faces: false) }, Tags("day"), AllVoiced, false));
            Assert.Equal(TalkKind.Hawk, r.PlanBark(0, new List<TalkPerson> { P(7, "merchant", 12, 0, faces: false) }, Tags("day"), AllVoiced, false).Kind);
        }

        [Fact]
        public void APlaceWithTalkOfItsOwnTakesOnlyItsLines()
        {
            TalkTable t = TalkTable.Parse(Small + "tb\tbark\tline\t\ttowns\ttavern\tAnother cup here.\n" +
                "rd\tconvo\tbody\tA\ttowns/towns\troad\tLong way yet.\nrd\tconvo\tbody\tB\ttowns/towns\troad\tAye, and the bridge is out.\n");
            var r = new AmbientTalkRules(t);
            TalkScene b = r.PlanBark(0, new List<TalkPerson> { P(1, "towns", 2, 0) }, Tags("tavern", "crime"), AllVoiced, false);
            Assert.Equal("Another cup here.", b.Turns[0].Line.Text);   // not the street's "Good day." nor "Keep away from me."
            TalkScene c = r.PlanConvo(0, new List<TalkPerson> { P(3, "towns", 10, 0), P(4, "towns", 11, 0) }, Tags("road", "day"), AllVoiced);
            Assert.Equal("rd", c.SetId);
            Assert.Equal("Morning to you.", c.Turns[0].Line.Text);   // an opener goes anywhere
            Assert.Null(new AmbientTalkRules(t).PlanBark(0, new List<TalkPerson> { P(7, "merchant", 9, 0) }, Tags("road", "day"), AllVoiced, false));   // no market calls on the road
        }

        [Fact]
        public void RateZeroIsSilent()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small)) { Rate = 0 };
            Assert.Null(r.PlanConvo(0, new List<TalkPerson> { P(1, "towns", 10, 0), P(2, "towns", 11, 0) }, Tags(), AllVoiced));
            Assert.Null(r.PlanBark(0, new List<TalkPerson> { P(1, "towns", 2, 0) }, Tags(), AllVoiced, false));
        }

        [Fact]
        public void HearingAndDucking()
        {
            var r = new AmbientTalkRules(TalkTable.Parse(Small));
            Assert.True(r.KeepPlaying(25f));
            Assert.False(r.KeepPlaying(25.5f));
            Assert.True(r.Subtitle(12f));
            Assert.False(r.Subtitle(13f));
            Assert.Null(new TalkDuck().Reason);
            Assert.Equal("a conversation", new TalkDuck { InConversation = true, InCombat = true }.Reason);
            Assert.Equal("combat", new TalkDuck { InCombat = true }.Reason);
            Assert.Equal("an interior", new TalkDuck { InInterior = true }.Reason);
        }

        [Fact]
        public void ShippedTableWalkInTheMarketNeverRepeatsALine()
        {
            // An hour's walk of plans over the shipped table: every heard line is new within its 30 minutes.
            TalkTable t = Shipped();
            var r = new AmbientTalkRules(t, 5);
            var heardAt = new Dictionary<string, double>();
            var tags = Tags("day", "market", "war", "armed");
            int convos = 0, barks = 0;
            for (double now = 0; now < 3600; now += 1)
            {
                int k = (int)(now / 40);   // new people every 40 s, as a walk brings them
                var people = new List<TalkPerson> { P(100 + k * 3, "towns", 10, 1), P(101 + k * 3, "merchant", 11, 2), P(102 + k * 3, "towns", 3, 0) };
                foreach (TalkScene s in new[] { r.PlanConvo(now, people, tags, AllVoiced), r.PlanBark(now, people, tags, AllVoiced, false) })
                {
                    if (s == null) continue;
                    if (s.Kind == TalkKind.Convo) convos++; else barks++;
                    foreach (TalkTurn turn in s.Turns)
                    {
                        if (heardAt.TryGetValue(turn.Line.Key, out double was)) Assert.True(now - was >= r.LineFresh, $"\"{turn.Line.Text}\" again after {now - was} s");
                        heardAt[turn.Line.Key] = now;
                        r.Heard(turn.Line, now);
                    }
                    r.Ended(s, now + 8, tags);
                }
            }
            // the slice's table holds three bodies a towns/merchant pair may say: three conversations, then silence until they are fresh
            Assert.InRange(convos, 2, 40);
            Assert.InRange(barks, 10, 200);
        }
    }
}
