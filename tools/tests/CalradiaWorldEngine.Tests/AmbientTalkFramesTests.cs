using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 frames (Gameplay/Alive/AmbientTalkFrames.cs; AMBIENT_TALK.md section 4b; the user, 11-14: "Ok extend voice to place
    /// names and news"): slots that end their clauses, one fact per frame and only the slots it fills, the names table, every frame
    /// of every culture fillable, and scenes bound to what the town has heard.</summary>
    public class AmbientTalkFramesTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "CalradiaWorldEngine", "ModuleData", "AmbientTalk" }.Concat(parts).ToArray()));

        private static readonly Lazy<TalkNames> ShippedNames = new Lazy<TalkNames>(() => TalkNames.Parse(File.ReadAllText(RepoPath("names.tsv"))));
        private static TalkTable Culture(string c) => TalkTable.Parse(File.ReadAllText(RepoPath(c + ".tsv")));
        public static IEnumerable<object[]> CultureIds => AmbientTalkRules.Cultures.Select(c => new object[] { c });
        private static readonly Func<string, string, bool> AllVoiced = (v, k) => v != null && k != null;
        private static HashSet<string> Tags(params string[] t) => new HashSet<string>(t) { "anywhere" };   // (the runtime always has "anywhere" true)

        private static TalkPerson P(int id, float x) =>
            new TalkPerson { Id = id, Role = "towns", Voice = "towns" + (id % 2 + 1), X = x, Y = 0, Dist = Math.Abs(x), InFront = true, FacesPlayer = true, Free = true };

        [Fact]
        public void SlotsEndTheirClauses()
        {
            var problems = new List<string>();
            List<TalkPart> parts = TalkFrames.Split("They've closed the road to {town}.", problems);
            Assert.Empty(problems);
            Assert.Equal(2, parts.Count);
            Assert.Equal("They've closed the road to", parts[0].Text);
            Assert.Equal(TalkTable.Key("They've closed the road to"), parts[0].Key);
            Assert.Equal("town", parts[1].Slot);

            parts = TalkFrames.Split("They say the gates were opened without a fight, {when}. It was {castle}.", problems);
            Assert.Empty(problems);
            Assert.Equal(new[] { "They say the gates were opened without a fight,", null, "It was", null }, parts.Select(p => p.Text).ToArray());
            Assert.Equal(new[] { null, "when", null, "castle" }, parts.Select(p => p.Slot).ToArray());

            Assert.Null(TalkFrames.Split("No slot here.", problems));
            TalkFrames.Split("{town} has fallen.", problems);
            Assert.Contains(problems, p => p.Contains("must end its clause"));
            problems.Clear();
            TalkFrames.Split("They spoke of {duke}.", problems);
            Assert.Contains(problems, p => p.Contains("unknown slot"));
        }

        [Fact]
        public void FramesNameOneFactAndOnlyItsSlots()
        {
            string H = TalkTable.Header + "\n";
            TalkTable t = TalkTable.Parse(H +
                "frame_a\tbark\tline\t\ttowns\tfact_war\tWe're at war with {kingdom}.\n" +            // fine
                "frame_b\tbark\tline\t\ttowns\t-\tWe're at war with {kingdom}.!\n" +               // no fact tag
                "frame_c\tbark\tline\t\ttowns\tfact_war fact_siege\tThey say it's {kingdom}.\n" +   // two
                "frame_d\tbark\tline\t\ttowns\tfact_war\tThey burned {village}.\n" +               // war fills no village
                "frame_e\tbark\tline\t\ttowns\tfact_raid\tSmoke in the east again.\n" +            // a fact on a bark with no slot
                "open\tconvo\topen\t\ttowns\tfact_war\tWar with {kingdom}?\n" +                     // openers have no slots
                "frame_f\tconvo\tbody\tA\ttowns/towns\tfact_raid\tThey burned {village}.\n" +
                "frame_f\tconvo\tbody\tB\ttowns/towns\tfact_raid\tGods help them.\n" +             // a reply without a slot: fine
                "frame_g\tconvo\tbody\tA\ttowns/towns\tfact_raid\tSmoke again.\n" +
                "frame_g\tconvo\tbody\tB\ttowns/towns\tfact_raid\tGods help them, again.\n" +      // a fact set naming nothing
                "news_h\tconvo\tbody\tA\ttowns/towns\twar !war\tStrange times.\n" +
                "news_h\tconvo\tbody\tB\ttowns/towns\twar !war\tAye.\n");                          // a clash
            Assert.Contains(t.All, l => l.Set == "frame_a" && l.FactKind == "war" && l.Parts.Count == 2);
            Assert.Contains(t.Problems, p => p.Contains("exactly one known fact_ tag") && p.Contains("{kingdom}.!"));
            Assert.Contains(t.Problems, p => p.Contains("exactly one known fact_ tag (2)"));
            Assert.Contains(t.Problems, p => p.Contains("a war fact cannot fill {village}"));
            Assert.Contains(t.Problems, p => p.Contains("Smoke in the east again."));
            Assert.Contains(t.Problems, p => p.Contains("openers and closers have no slots"));
            Assert.Contains(t.All, l => l.Text == "Gods help them." && l.FactKind == "raid" && l.Parts == null);
            Assert.Contains(t.Problems, p => p.Contains("set frame_g"));
            Assert.Contains(t.Problems, p => p.Contains("clash"));
        }

        [Fact]
        public void TheNamesTable()
        {
            TalkNames n = ShippedNames.Value;
            Assert.Empty(n.Problems);
            int Count(string kind) => n.ById.Values.Count(x => x.Kind == kind);
            Assert.Equal(57, Count("town"));
            Assert.Equal(76, Count("castle"));
            Assert.Equal(307, Count("village"));
            Assert.Equal(9, Count("kingdom"));
            Assert.Equal(11, Count("when"));
            Assert.Equal("Sargot.", n.Get("town_V1").Spoken);
            Assert.Equal("vlandia", n.Get("town_V1").Culture);
            foreach (TalkName x in n.ById.Values)
            {
                Assert.EndsWith(".", x.Spoken);                 // said as a clause's end
                Assert.DoesNotContain("{", x.Spoken);
                Assert.Equal(TalkTable.Key(x.Spoken), x.Key);
            }
            // every time word the frames can ask for exists
            foreach (double h in new double[] { 0, 20, 40, 70, 100, 120, 150, 250, 400, 800, 5000 })
                Assert.NotNull(n.Get(TalkFrames.WhenWord(h)));
            Assert.Equal("when_yesterday", TalkFrames.WhenWord(30));
            Assert.Equal("when_lastweek", TalkFrames.WhenWord(200));
        }

        [Fact]
        public void FillAndRender()
        {
            TalkNames n = ShippedNames.Value;
            TalkTable t = TalkTable.Parse(TalkTable.Header + "\n" +
                "frame_s\tconvo\tbody\tA\ttowns/towns\tfact_siege\tThey've closed the road to {town}.\n" +
                "frame_s\tconvo\tbody\tB\ttowns/towns\tfact_siege\tBy the army of {kingdom}, {when}?\n");
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            var f = new TalkFact { Kind = "siege", Place = "town_V1", Kingdom = "empire", HoursAgo = 30 };
            TalkLine a = t.Bodies[0].Lines[0], b = t.Bodies[0].Lines[1];
            Assert.Equal("They've closed the road to Sargot.", TalkFrames.Render(a, f, n));
            Assert.Equal("By the army of the Northern Empire, yesterday?", TalkFrames.Render(b, f, n));
            var segs = TalkFrames.Segments(b, f, n);
            Assert.Equal(new[] { "By the army of", "The Northern Empire.", "Yesterday." }, segs.Select(x => x.Value).ToArray());
            Assert.True(TalkFrames.CanSay(a, "towns1", f, n, AllVoiced));
            Assert.False(TalkFrames.CanSay(a, "towns1", new TalkFact { Kind = "siege", Place = "castle_EN1" }, n, AllVoiced));   // {town} is no castle
            Assert.False(TalkFrames.CanSay(a, "towns1", new TalkFact { Kind = "raid", Place = "town_V1" }, n, AllVoiced));     // another fact
            string sargot = n.Get("town_V1").Key;
            Assert.False(TalkFrames.CanSay(a, "towns1", f, n, (v, k) => k != sargot));                                       // the name not voiced
        }

        /// <summary>Every frame of every culture can be filled: for its fact a fact exists that fills every slot of its set (a place
        /// of the right kind, two different kingdoms), and no set asks for two kinds of place at once (a town and a castle).</summary>
        [Theory]
        [MemberData(nameof(CultureIds))]
        public void EveryFrameHasAValidFiller(string culture)
        {
            TalkTable t = Culture(culture);
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            TalkNames n = ShippedNames.Value;
            int frames = 0;
            var kinds = new HashSet<string>();
            IEnumerable<List<TalkLine>> groups = t.Bodies.Where(s => s.Lines[0].FactKind != null).Select(s => s.Lines)
                .Concat(t.Barks.Where(l => l.FactKind != null).Select(l => new List<TalkLine> { l }));
            foreach (List<TalkLine> set in groups)
            {
                var places = new HashSet<string>(set.Where(l => l.Parts != null).SelectMany(l => l.Parts).Where(p => p.IsSlot && (p.Slot == "town" || p.Slot == "castle" || p.Slot == "village")).Select(p => p.Slot));
                Assert.True(places.Count <= 1, $"{culture} {set[0].Set}: asks for {string.Join(" and ", places)} at once");
                string Any(string k) => n.ById.Values.First(x => x.Kind == k).Id;   // ids from the War Sails names table itself
                string place = places.Contains("castle") ? Any("castle") : places.Contains("village") ? Any("village") : "town_V1";
                string kind = set[0].FactKind;
                kinds.Add(kind);
                // a lord's news names a lord the town knows (KnownLords); any lord of the names table will do for the slot
                string lord = n.ById.Values.First(x => x.Kind == "lord").Id;
                var f = new TalkFact { Kind = kind, Place = place, Kingdom = "sturgia", Kingdom2 = "vlandia", HoursAgo = 50, Ours = true,
                                       Hero = lord, HeroKnown = true };
                foreach (TalkLine l in set)
                {
                    if (l.Parts == null) continue;
                    frames++;
                    foreach (TalkPart p in l.Parts.Where(p => p.IsSlot))
                        Assert.True(TalkFrames.Fill(p.Slot, f, n) != null, $"{culture}: {{{p.Slot}}} unfilled by a {kind} fact: {l.Text}");
                    string shown = TalkFrames.Render(l, f, n);
                    Assert.DoesNotContain("{", shown);
                    Assert.True(TalkFrames.CanSay(l, "towns1", f, n, AllVoiced), l.Text);
                }
            }
            Assert.True(frames >= 30, $"{culture}: {frames} framed lines");
            foreach (string k in TalkFrames.SlotsOf.Keys) Assert.Contains(k, kinds);
        }

        /// <summary>The user's decision 12 (11-14): a lord's name only where the town would know it.</summary>
        [Fact]
        public void ALordsNameOnlyWhereTheTownWouldKnowIt()
        {
            var town = new TalkTownView { OwnerClan = "clan_vlandia_1", Kingdom = "vlandia" };
            TalkLordView Lord(string clan, string kingdom, bool ruler = false, int tier = 3, float fief = float.MaxValue) =>
                new TalkLordView { Clan = clan, Kingdom = kingdom, Ruler = ruler, ClanTier = tier, NearestFief = fief };
            Assert.True(KnownLords.WouldKnow(Lord("clan_vlandia_1", "vlandia"), town, out string why));   // our own lord's clan
            Assert.Equal("the town's own lord's clan", why);
            Assert.True(KnownLords.WouldKnow(Lord("clan_vlandia_9", "vlandia", ruler: true), town));       // our realm's ruler
            Assert.False(KnownLords.WouldKnow(Lord("clan_sturgia_1", "sturgia", ruler: true), town));      // another realm's ruler, far off
            Assert.True(KnownLords.WouldKnow(Lord("clan_sturgia_4", "sturgia", fief: 100f), town));        // a neighbour's fief, a day's ride
            Assert.False(KnownLords.WouldKnow(Lord("clan_sturgia_4", "sturgia", fief: 101f), town));
            Assert.True(KnownLords.WouldKnow(Lord("clan_vlandia_5", "vlandia", tier: 5), town));           // famous in our realm
            Assert.False(KnownLords.WouldKnow(Lord("clan_vlandia_5", "vlandia", tier: 4), town));
            Assert.False(KnownLords.WouldKnow(Lord("clan_aserai_2", "aserai", tier: 6), town));            // famous, but elsewhere
            Assert.False(KnownLords.WouldKnow(Lord(null, null), town));
        }

        [Fact]
        public void AnUnknownOrUnrecordedLordFallsBackToALordOfTheKingdom()
        {
            TalkNames n = ShippedNames.Value;
            Assert.True(n.ById.Values.Count(x => x.Kind == "lord") >= 400);
            string lordId = n.ById.Values.First(x => x.Kind == "lord" && x.Culture == "vlandia").Id;
            TalkTable t = TalkTable.Parse(TalkTable.Header + "\n" +
                "frame_named\tconvo\tbody\tA\ttowns/towns\tfact_death !ourlord !lady\tThey're mourning Lord {lord}.\n" +
                "frame_named\tconvo\tbody\tB\ttowns/towns\tfact_death !ourlord !lady\tGods rest him.\n" +
                "frame_ours\tconvo\tbody\tA\ttowns/towns\tfact_death ourlord\tOur lord is dead, {when}.\n" +
                "frame_ours\tconvo\tbody\tB\ttowns/towns\tfact_death ourlord\tWho will hold the town now?\n" +
                "frame_any\tconvo\tbody\tA\ttowns/towns\tfact_death\tThey say a lord died in {kingdom}.\n" +
                "frame_any\tconvo\tbody\tB\ttowns/towns\tfact_death\tThey do die, the great ones.\n");
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            TalkLine named = t.Bodies.First(b => b.Id == "frame_named").Lines[0];
            var known = new TalkFact { Kind = "death", Kingdom = "vlandia", Hero = lordId, HeroKnown = true, HoursAgo = 20 };
            var unknown = new TalkFact { Kind = "death", Kingdom = "vlandia", Hero = lordId, HeroKnown = false, HoursAgo = 20 };
            var ours = new TalkFact { Kind = "death", Kingdom = "vlandia", Hero = lordId, HeroKnown = true, OurLord = true, HoursAgo = 20 };
            var lady = new TalkFact { Kind = "death", Kingdom = "vlandia", Hero = lordId, HeroKnown = true, Lady = true, HoursAgo = 20 };
            Assert.Equal($"They're mourning Lord {n.Get(lordId).Text}.", TalkFrames.Render(named, known, n));
            Assert.Null(TalkFrames.Fill("lord", unknown, n));                                                 // not known here: no name
            Assert.Null(TalkFrames.Fill("lord", new TalkFact { Kind = "death", Hero = "town_V1", HeroKnown = true }, n));   // not a lord
            Assert.False(TalkFrames.CanSay(named, "towns1", known, n, (v, k) => k != n.Get(lordId).Key));    // a name never recorded

            HashSet<string> Sets(TalkFact f, Func<string, string, bool> clip)
            {
                var seen = new HashSet<string>();
                for (int seed = 0; seed < 60; seed++)
                {
                    var r = new AmbientTalkRules(t, seed) { Facts = new List<TalkFact> { f }, Names = n };
                    TalkScene s = r.PlanConvo(0, new List<TalkPerson> { P(1, 10), P(2, 11) }, Tags("day", "street"), clip);
                    if (s != null) seen.Add(s.SetId);
                }
                return seen;
            }
            Assert.Equal(new[] { "frame_any", "frame_named" }, Sets(known, AllVoiced).OrderBy(x => x).ToArray());
            Assert.Equal(new[] { "frame_any" }, Sets(unknown, AllVoiced).ToArray());                            // the fallback
            Assert.Equal(new[] { "frame_any" }, Sets(known, (v, k) => k != n.Get(lordId).Key).ToArray());       // the name not voiced
            Assert.Equal(new[] { "frame_any", "frame_ours" }, Sets(ours, AllVoiced).OrderBy(x => x).ToArray());   // our own lord
            Assert.Equal(new[] { "frame_any" }, Sets(lady, AllVoiced).ToArray());                               // "Lord" is never said of a lady
        }

        /// <summary>Every culture: a lord's title and pronouns follow the lady tag, so "Lord" is never said of a lady nor "Lady" of a lord;
        /// {lord} is only in death and marriage frames.</summary>
        [Theory]
        [MemberData(nameof(CultureIds))]
        public void LordsTitlesFollowTheLadyTag(string culture)
        {
            TalkTable t = Culture(culture);
            int lordFrames = 0;
            foreach (TalkLine l in t.All.Where(x => x.Set.StartsWith("frame_lord_")))
            {
                var tokens = new HashSet<string>(l.When.Source.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
                if (l.Text.Contains("Lord {lord}")) Assert.True(tokens.Contains("!lady"), $"{culture}: {l.Text} [{l.When.Source}]");
                if (l.Text.Contains("Lady {lord}")) Assert.True(tokens.Contains("lady"), $"{culture}: {l.Text} [{l.When.Source}]");
                if (System.Text.RegularExpressions.Regex.IsMatch(l.Text, @"\b(he|his|him|wife|she|her|husband)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    Assert.True(tokens.Contains("lady") || tokens.Contains("!lady"), $"{culture}: a pronoun without its tag: {l.Text}");
                if (l.Parts != null && l.Parts.Any(p => p.Slot == "lord")) { lordFrames++; Assert.Contains(l.FactKind, new[] { "death", "marriage" }); }
            }
            Assert.True(lordFrames >= 8, $"{culture}: {lordFrames} frames name a lord");
        }

        /// <summary>A scene is bound to what the town heard: with a siege known, two townsfolk soon name the place; with none, no frame
        /// is ever said; "ours" lines only about our own realm.</summary>
        [Theory]
        [MemberData(nameof(CultureIds))]
        public void ScenesNameWhatTheTownHeard(string culture)
        {
            TalkTable t = Culture(culture);
            TalkNames n = ShippedNames.Value;
            var siege = new TalkFact { Kind = "siege", Place = "town_V1", Kingdom = "sturgia", HoursAgo = 30, Ours = true };
            int named = 0, sargot = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new AmbientTalkRules(t, seed) { Facts = new List<TalkFact> { siege }, Names = n };
                TalkScene s = r.PlanConvo(0, new List<TalkPerson> { P(1, 10), P(2, 11) }, Tags("day", "street", "market", "siege"), AllVoiced);
                if (s?.Fact == null) continue;
                named++;
                Assert.Same(siege, s.Fact);
                if (s.Turns.Any(x => TalkFrames.Render(x.Line, s.Fact, n).Contains("Sargot") || TalkFrames.Render(x.Line, s.Fact, n).Contains("Sturgia"))) sargot++;
            }
            Assert.True(named >= 10, $"{culture}: {named} of 60 conversations named the siege");
            Assert.True(sargot >= named / 2, $"{culture}: the names said in {sargot} of {named}");

            var none = new AmbientTalkRules(t, 1) { Facts = new List<TalkFact>(), Names = n };
            for (double now = 0; now < 1800; now += 1)
            {
                TalkScene s = none.PlanConvo(now, new List<TalkPerson> { P(10 + (int)(now / 40) * 2, 10), P(11 + (int)(now / 40) * 2, 11) }, Tags("day", "street"), AllVoiced);
                if (s == null) continue;
                Assert.Null(s.Fact);
                Assert.All(s.Turns, x => Assert.Null(x.Line.Parts));
                none.Ended(s, now + 5, Tags("day", "street"));
            }

            var far = new TalkFact { Kind = "war", Kingdom = "khuzait", Kingdom2 = "aserai", HoursAgo = 100, Ours = false };
            for (int seed = 0; seed < 40; seed++)
            {
                var r = new AmbientTalkRules(t, seed) { Facts = new List<TalkFact> { far }, Names = n };
                TalkScene s = r.PlanConvo(0, new List<TalkPerson> { P(1, 10), P(2, 11) }, Tags("day", "street"), AllVoiced);
                if (s?.Fact == null) continue;
                Assert.All(s.Turns.Where(x => x.Line.FactKind != null), x => Assert.DoesNotContain("ours", x.Line.When.Source.Replace("!ours", "")));
            }
        }
    }
}
