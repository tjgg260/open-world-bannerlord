using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Conversation;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Conversation.VoiceCasting;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 casting (Conversation/VoiceCasting.cs; tools/design/VOICE_VARIETY.md "Casting rules"; the user, 12-01: "every line should
    /// sound like the character they're supposed to be"): accent, sex, age and class all fit or no voice; the speaker's own age band first;
    /// one person, one voice; neighbours differ; and the Vlandian cast covers the people of Sargot's valley.</summary>
    public class VoiceCastingTests
    {
        private static Voice V(string name, bool female, AgeBand age, params string[] classes)
        {
            var v = new Voice { Accent = "vlandian", Name = name, Female = female, Age = age };
            foreach (string c in classes) v.Classes.Add(c);
            return v;
        }

        private static Speaker S(bool female, float age, string cls, string accent = "vlandian") => new Speaker { Accent = accent, Female = female, Age = age, Class = cls };

        private static readonly List<Voice> Pack = new List<Voice>
        {
            V("guard1", false, AgeBand.Middle, "guard"),
            V("towns1", false, AgeBand.Young, "townsfolk", "peasant"),
            V("towns3", false, AgeBand.Young, "peasant"),
            V("towns5", false, AgeBand.Middle, "townsfolk", "peasant"),
            V("townsold1", false, AgeBand.Old, "townsfolk", "peasant"),
            V("towns2", true, AgeBand.Middle, "townsfolk", "peasant", "keeper"),
            V("townsold2", true, AgeBand.Old, "townsfolk", "peasant"),
        };

        private static Voice Cast(Speaker s, uint seed = 1, ICollection<string> avoid = null) => VoiceCasting.Cast(Pack, s, seed, avoid, new List<Voice>());

        [Theory]
        [InlineData(15.9f, AgeBand.Child)]
        [InlineData(16f, AgeBand.Young)]
        [InlineData(34.9f, AgeBand.Young)]
        [InlineData(35f, AgeBand.Middle)]
        [InlineData(49.9f, AgeBand.Middle)]
        [InlineData(50f, AgeBand.Old)]
        public void AgeBands(float years, AgeBand band) => Assert.Equal(band, BandOf(years));

        [Fact]
        public void AgeFitsTheSameBandOrTheNextNeverAcross()
        {
            Assert.True(AgeFits(AgeBand.Young, AgeBand.Middle));
            Assert.True(AgeFits(AgeBand.Middle, AgeBand.Old));
            Assert.False(AgeFits(AgeBand.Young, AgeBand.Old));
            Assert.False(AgeFits(AgeBand.Old, AgeBand.Young));
            Assert.False(AgeFits(AgeBand.Young, AgeBand.Child));
            Assert.True(AgeFits(AgeBand.Child, AgeBand.Child));
        }

        [Fact]
        public void EveryTraitMustFit()
        {
            Voice towns1 = Pack[1];
            Assert.True(Fits(towns1, S(false, 25, "peasant")));
            Assert.False(Fits(towns1, S(true, 25, "peasant")));                       // sex
            Assert.False(Fits(towns1, S(false, 65, "peasant")));                      // age: a young voice for an old man
            Assert.False(Fits(towns1, S(false, 25, "guard")));                        // class: a labourer's voice for a guard
            Assert.False(Fits(towns1, S(false, 25, "peasant", accent: "battanian"))); // accent: never another culture's voice
        }

        [Fact]
        public void TheSpeakersOwnAgeBandComesFirst()
        {
            // A man of 40, a peasant: towns5 (middle) before the young voices, every seed.
            for (uint seed = 0; seed < 20; seed++) Assert.Equal("towns5", Cast(S(false, 40, "peasant"), seed).Name);
            // A man of 25: the young voices (towns1, towns3), not towns5.
            var young = Enumerable.Range(0, 40).Select(i => Cast(S(false, 25, "peasant"), (uint)i).Name).Distinct().OrderBy(x => x).ToList();
            Assert.Equal(new[] { "towns1", "towns3" }, young);
        }

        [Fact]
        public void NoFittingVoiceMeansOnScreenOnly()
        {
            Assert.Null(Cast(S(false, 10, "child")));       // no child's voice in the pack
            Assert.Null(Cast(S(true, 30, "guard")));        // no woman guard's voice
            Assert.Null(Cast(S(false, 45, "noble")));       // lords are native's actors
            Assert.Null(Cast(S(false, 30, "merchant")));    // this pack has no merchant: not a labourer's voice instead
            Assert.Null(Cast(S(false, 30, "peasant", accent: "sturgian")));
            Assert.Equal("towns2", Cast(S(true, 22, "keeper")).Name);   // a young woman keeper: towns2 (middle, cast as a keeper too) fits, nothing else
        }

        [Fact]
        public void OnePersonOneVoiceAndNeighboursDiffer()
        {
            Speaker s = S(false, 25, "peasant");
            for (uint seed = 0; seed < 30; seed++)
            {
                string first = Cast(s, seed).Name;
                Assert.Equal(first, Cast(s, seed).Name);
                string second = Cast(s, seed, new HashSet<string> { first }).Name;
                Assert.NotEqual(first, second);
                Assert.Equal(first, Cast(s, seed, new HashSet<string> { "towns1", "towns3" }).Name);   // the pool exhausted: the seed's own
            }
        }

        [Theory]
        [InlineData("Tavernkeeper", 40f, true, "keeper")]
        [InlineData("Merchant", 40f, true, "merchant")]
        [InlineData("Blacksmith", 40f, false, "merchant")]
        [InlineData("Guard", 30f, true, "guard")]
        [InlineData("Soldier", 30f, false, "guard")]
        [InlineData("Villager", 30f, true, "peasant")]
        [InlineData("Townsfolk", 30f, true, "townsfolk")]
        [InlineData("Townsfolk", 30f, false, "peasant")]
        [InlineData("Headman", 55f, false, "peasant")]
        [InlineData("GangLeader", 35f, true, "townsfolk")]
        [InlineData("Lord", 45f, true, "noble")]
        [InlineData("Wanderer", 25f, false, "noble")]
        [InlineData("Townsfolk", 12f, true, "child")]
        public void ClassFromOccupationAndPlace(string occupation, float age, bool inTown, string cls) => Assert.Equal(cls, ClassOf(occupation, age, inTown));

        [Fact]
        public void APackWithNoCastTableIsCastByName()
        {
            Assert.Equal(AgeBand.Old, FromName("vlandian", "townsold2", true).Age);
            Assert.Contains("guard", FromName("vlandian", "guard1", false).Classes);
            Assert.Contains("keeper", FromName("vlandian", "merchant1", false).Classes);
            Assert.Equal(AgeBand.Young, FromName("vlandian", "towns4", true).Age);
        }

        [Fact]
        public void CastRowsParse()
        {
            Voice v = ParseRow("vlandian\ttowns6\tfemale\tmiddle\tpeasant townsfolk keeper merchant");
            Assert.Equal("towns6", v.Name);
            Assert.True(v.Female);
            Assert.Equal(AgeBand.Middle, v.Age);
            Assert.Equal(4, v.Classes.Count);
            Assert.Null(ParseRow("accent\tname\tgender\tage\tclasses"));
            Assert.Null(ParseRow("# a comment"));
            Assert.Null(ParseRow(""));
        }

        /// <summary>The Vlandian cast as written (tools/voice/sargot_cast.json): every voice has an age and classes, and the valley's people are covered.</summary>
        [Fact]
        public void TheVlandianCastCoversTheValley()
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "voice", "sargot_cast.json"));
            string json = File.ReadAllText(path);
            var voices = Regex.Matches(json, "\\{\"name\": \"([a-z0-9]+)\", \"gender\": \"(male|female)\", \"persona\": \"[a-z]+\", \"role\": \"[a-z]+\", \"age\": \"([a-z]+)\", \"classes\": \"([a-z ]+)\"")
                .Cast<Match>().Select(m => ParseRow($"vlandian\t{m.Groups[1].Value}\t{m.Groups[2].Value}\t{m.Groups[3].Value}\t{m.Groups[4].Value}")).ToList();
            int named = Regex.Matches(json, "\\{\"name\": ").Count;
            Assert.Equal(named, voices.Count);   // every voice carries its age and classes
            var want = new (bool female, float age, string cls, int atLeast)[]
            {
                (false, 22, "peasant", 2), (false, 40, "peasant", 1), (false, 65, "peasant", 2),
                (true, 22, "peasant", 2), (true, 40, "peasant", 2), (true, 65, "peasant", 2),
                (false, 25, "townsfolk", 2), (true, 30, "townsfolk", 2),
                (false, 35, "guard", 1), (false, 45, "merchant", 1), (false, 45, "keeper", 1), (true, 45, "keeper", 1),
            };
            foreach (var w in want)
            {
                var s = S(w.female, w.age, w.cls);
                int fit = voices.Count(v => Fits(v, s));
                Assert.True(fit >= w.atLeast, $"{(w.female ? "a woman" : "a man")} of {w.age}, {w.cls}: {fit} voices fit (want {w.atLeast})");
            }
        }
    }
}
