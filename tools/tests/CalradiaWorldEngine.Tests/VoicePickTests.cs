using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Conversation;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 voice variety (Conversation/VoicePick.cs; tools/design/VOICE_VARIETY.md): one person keeps one stable voice; with neighbours
    /// heard, the next voice free in the pool; a crowd bigger than the pool falls back to the seed's own; and the Vlandian cast is wide enough
    /// that neighbours can differ (at least three young and two old voices of each sex among the townsfolk).</summary>
    public class VoicePickTests
    {
        private static readonly List<string> Pool = new List<string> { "towns1", "towns3", "towns5" };

        [Fact]
        public void TheSameSeedKeepsTheSameVoice()
        {
            for (uint s = 0; s < 50; s++) Assert.Equal(VoicePick.Pick(Pool, s, null), VoicePick.Pick(Pool, s, new HashSet<string>()));
            Assert.Equal(3, Enumerable.Range(0, 60).Select(s => VoicePick.Pick(Pool, (uint)s, null)).Distinct().Count());
        }

        [Fact]
        public void ANeighbourGetsAnotherVoice()
        {
            for (uint s = 0; s < 30; s++)
            {
                string first = VoicePick.Pick(Pool, s, null);
                string second = VoicePick.Pick(Pool, s, new HashSet<string> { first });
                Assert.NotEqual(first, second);
                string third = VoicePick.Pick(Pool, s, new HashSet<string> { first, second });
                Assert.DoesNotContain(third, new[] { first, second });
            }
        }

        [Fact]
        public void ACrowdBiggerThanThePoolFallsBackToTheSeed()
        {
            Assert.Equal(VoicePick.Pick(Pool, 7, null), VoicePick.Pick(Pool, 7, new HashSet<string>(Pool)));
            Assert.Null(VoicePick.Pick(new List<string>(), 7, null));
            Assert.Equal("only", VoicePick.Pick(new List<string> { "only" }, 7, new HashSet<string> { "only" }));
        }

        [Fact]
        public void TheVlandianCastHasRoomForNeighbours()
        {
            string cast = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "voice", "sargot_cast.json"));
            string json = File.ReadAllText(cast);
            var voices = Regex.Matches(json, "\\{\"name\": \"([a-z0-9]+)\", \"gender\": \"(male|female)\", \"persona\": \"[a-z]+\", \"role\": \"([a-z]+)\"")
                .Cast<Match>().Select(m => (name: m.Groups[1].Value, gender: m.Groups[2].Value, role: m.Groups[3].Value)).ToList();
            Assert.True(voices.Count >= 13, $"{voices.Count} voices in {cast}");
            Assert.All(voices, v => Assert.DoesNotContain("_", v.name));
            int Young(string g) => voices.Count(v => v.role == "towns" && v.gender == g && !v.name.StartsWith("townsold"));
            int Old(string g) => voices.Count(v => v.role == "towns" && v.gender == g && v.name.StartsWith("townsold"));
            Assert.True(Young("male") >= 3 && Young("female") >= 3, $"young townsfolk: {Young("male")} men, {Young("female")} women");
            Assert.True(Old("male") >= 2 && Old("female") >= 2, $"elders: {Old("male")} men, {Old("female")} women");
            // Every voice in the cast speaks the conversation lines too (one person keeps one voice in a talk and in passing).
            foreach (var v in voices) Assert.Contains("\"" + v.name + "\"", json.Substring(json.IndexOf("\"ask\"", StringComparison.Ordinal)));
        }
    }
}
