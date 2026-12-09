using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// Why no overheard line ever played in any test run (R-94, 11-27, run 20261127_173938): AmbientTalk plans a scene only when every line has a
    /// clip for its speaker's voice (HasClip, read from the voice pack's table cwe_voiced_lines_en.xml at game start). The table the module shipped
    /// listed the 33 conversation lines (156 clips); the 1,583 valley clips sat in the folder unlisted, so HasClip was false for every ambient line
    /// and PlanSecond never began a scene (no "begins:" line, in 8 runs). These tests read the shipped table and the shipped talk tables the way the
    /// game does, and plan scenes with the real rules: they fail on the 33-line table.
    /// </summary>
    public class AmbientTalkVoiceTableTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        private static readonly string VoiceTable = RepoPath("CalradiaWorldEngine", "ModuleData", "Voice", "ModuleData", "Languages", "VoicedLines", "cwe_voiced_lines_en.xml");

        /// <summary>The table's takes as "accent/voice|key" (the form VoiceLines.NoteClip keys them by), without the disk check.</summary>
        private static HashSet<string> Takes(out HashSet<string> voices)
        {
            var doc = new XmlDocument();
            doc.Load(VoiceTable);
            var takes = new HashSet<string>();
            voices = new HashSet<string>();
            foreach (XmlNode vo in doc.GetElementsByTagName("VoiceOver"))
            {
                string key = vo.Attributes?["id"]?.Value;
                foreach (XmlNode v in vo.ChildNodes)
                {
                    if (v.Name != "Voice") continue;
                    string path = v.Attributes?["path"]?.Value;
                    string name = path.Substring(path.LastIndexOf('/') + 1);
                    int k = name.IndexOf("_cwe_v_", StringComparison.Ordinal);
                    string[] p = name.Substring(0, k).Split('_');
                    string voice = p[p.Length - 1], accent = string.Join("_", p, 0, p.Length - 3);
                    takes.Add(accent + "/" + voice + "|" + key);
                    voices.Add(accent + "/" + voice);
                }
            }
            return takes;
        }

        private static TalkPerson Person(int id, string role, string voice, float x, float y) =>
            new TalkPerson { Id = id, Role = role, Voice = voice, X = x, Y = y, Dist = (float)Math.Sqrt(x * x + y * y), InFront = true, FacesPlayer = true, Free = true };

        [Fact]
        public void TheShippedVoiceTableListsTheTalkLinesItsClipsSay()
        {
            HashSet<string> takes = Takes(out HashSet<string> voices);
            Assert.True(voices.Count >= 7, $"{voices.Count} voices in the table: {string.Join(", ", voices)}");
            TalkTable vlandia = TalkTable.Parse(File.ReadAllText(RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv")));
            int voiced = vlandia.All.Count(l => takes.Contains("vlandian/towns1|" + l.Key) || takes.Contains("vlandian/towns2|" + l.Key) || takes.Contains("vlandian/guard1|" + l.Key) || takes.Contains("vlandian/merchant1|" + l.Key));
            Assert.True(voiced >= 200, $"only {voiced} of Vlandia's {vlandia.All.Count} talk lines have a take in the shipped voice table (the 33-line table gave 0: every scene refused for want of a clip)");
        }

        /// <summary>The planner with the real Vlandian table, the real voice table's takes, and two townsfolk standing in the ring: a scene begins.</summary>
        [Theory]
        [InlineData("street", "market")]
        [InlineData("village", "day")]
        public void TwoVoicedTownsfolkNearTheirTableBeginAScene(string place, string time)
        {
            HashSet<string> takes = Takes(out _);
            Func<string, string, bool> hasClip = (voice, key) => voice != null && takes.Contains(voice + "|" + key);
            TalkTable t = TalkTable.Parse(File.ReadAllText(RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv")));
            var tags = new HashSet<string> { "anywhere", place, time, "peace", "clear", "summer", "hot", "day", "fame0", "local" };
            int convo = 0, bark = 0;
            for (int seed = 1; seed <= 30; seed++)
            {
                var r = new AmbientTalkRules(t, seed);
                var people = new List<TalkPerson> { Person(1, "towns", "vlandian/towns1", 6, 4), Person(2, "towns", "vlandian/towns2", 8, 5), Person(3, "towns", "vlandian/townsold1", 3, 2) };   // (a bark needs someone within 5 m)
                for (double now = 0; now < 600 && convo == 0; now += 5)
                    if (r.PlanConvo(now, people, tags, hasClip) != null) convo++;
                for (double now = 0; now < 600 && bark == 0; now += 5)
                    if (r.PlanBark(now, people, tags, hasClip, false) != null) bark++;
            }
            Assert.True(convo > 0, "no conversation was ever planned from the shipped tables");
            Assert.True(bark > 0, "no bark was ever planned from the shipped tables");
        }

        /// <summary>The cause, kept as a test: with a table that lists only the conversation lines, nothing is planned.</summary>
        [Fact]
        public void WithoutTakesNothingIsPlanned()
        {
            TalkTable t = TalkTable.Parse(File.ReadAllText(RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv")));
            var tags = new HashSet<string> { "anywhere", "street", "market", "peace", "clear", "day", "fame0", "local" };
            var r = new AmbientTalkRules(t, 1);
            var people = new List<TalkPerson> { Person(1, "towns", "vlandian/towns1", 6, 4), Person(2, "towns", "vlandian/towns2", 8, 5), Person(3, "towns", "vlandian/townsold1", 3, 2) };   // (a bark needs someone within 5 m)
            for (double now = 0; now < 600; now += 5)
            {
                Assert.Null(r.PlanConvo(now, people, tags, (v, k) => false));
                Assert.Null(r.PlanBark(now, people, tags, (v, k) => false, false));
            }
        }
    }
}
