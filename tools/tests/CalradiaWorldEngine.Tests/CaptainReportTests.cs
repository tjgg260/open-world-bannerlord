using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The captain's report (captain_voice; tools/design/CAPTAIN_REPORT_VOICE.md): what he says from a fight's numbers, and that every
    /// sentence he can say has a line in tools/voice/captain_lines.tsv (so it has a clip in each captain voice) and no line there is dead.</summary>
    public class CaptainReportTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        private static List<(string Group, string Text, string Who)> Table()
        {
            var rows = new List<(string, string, string)>();
            foreach (string raw in File.ReadAllLines(RepoPath("tools", "voice", "captain_lines.tsv")).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string[] p = raw.Split('\t');
                rows.Add((p[0], p[1], p.Length > 3 ? p[3] : ""));
            }
            return rows;
        }

        [Fact]
        public void The_table_holds_exactly_what_the_rules_can_say()
        {
            var table = Table();
            var said = CaptainReportRules.AllLines().ToList();
            Assert.Equal(said.Count, said.Select(s => s.Text).Distinct().Count());
            Assert.Equal(table.Count, table.Select(t => t.Text).Distinct().Count());
            var missing = said.Select(s => s.Text).Except(table.Select(t => t.Text)).ToList();
            var dead = table.Select(t => t.Text).Except(said.Select(s => s.Text)).ToList();
            Assert.True(missing.Count == 0, "not in captain_lines.tsv: " + string.Join(" | ", missing));
            Assert.True(dead.Count == 0, "never said: " + string.Join(" | ", dead));
            foreach (var s in said)
            {
                var row = table.First(t => t.Text == s.Text);
                Assert.Equal(s.Group, row.Group);
                Assert.True(s.Mood == "" ? !row.Who.Contains("mood:") : row.Who.Contains("mood:" + s.Mood), $"{s.Text}: mood {s.Mood}, row says {row.Who}");
            }
        }

        [Fact]
        public void Any_fight_composes_only_table_lines()
        {
            var lines = new HashSet<string>(CaptainReportRules.AllLines().Select(l => l.Text));
            var rng = new Random(146);
            for (int i = 0; i < 5000; i++)
            {
                var o = (CaptainOutcome)rng.Next(3);
                var r = CaptainReportRules.Compose(o, rng.Next(0, 200), rng.Next(0, 200), rng.Next(0, 200), rng.Next(0, 80), rng.Next(2) == 0, rng.Next(2) == 0, rng.Next());
                foreach (string l in r.Lines) Assert.Contains(l, lines);
                foreach (CaptainOrder ord in Enum.GetValues(typeof(CaptainOrder)))
                    Assert.Contains(CaptainReportRules.Ack(ord, rng.Next(2) == 0, rng.Next()), lines);
            }
        }

        [Fact]
        public void The_design_example_reads_as_written()
        {
            // the user's moment: three dead, five hurt, eleven taken, no captives, no loot, a clean win, a man as lord
            var r = CaptainReportRules.Compose(CaptainOutcome.Clean, 3, 5, 11, 0, false, false, 0);
            Assert.Equal(5, r.Lines.Count);
            Assert.Contains(r.Lines[0], CaptainReportRules.OpenClean);
            Assert.Equal("We lost three.", r.Lines[1]);
            Assert.Equal("Five are wounded.", r.Lines[2]);
            Assert.Equal("We took eleven of them alive.", r.Lines[3]);
            Assert.Contains(r.Lines[4], CaptainReportRules.AskPrisoners);
            Assert.StartsWith(r.Lines[0], r.Text);
        }

        [Fact]
        public void Counts_are_exact_to_twelve_then_banded()
        {
            Assert.Equal("We lost no one.", CaptainReportRules.Dead(0));
            Assert.Equal("We lost one man.", CaptainReportRules.Dead(1));
            Assert.Equal("We lost twelve.", CaptainReportRules.Dead(12));
            Assert.Equal("We lost fifteen or so.", CaptainReportRules.Dead(13));
            Assert.Equal("We lost about a score.", CaptainReportRules.Dead(24));
            Assert.Equal("We lost near thirty.", CaptainReportRules.Dead(25));
            Assert.Equal("We lost two score or more.", CaptainReportRules.Dead(49));
            Assert.Equal("We lost more than fifty.", CaptainReportRules.Dead(500));
            Assert.Equal("None are badly hurt.", CaptainReportRules.Wounded(0));
            Assert.Equal("About a score are wounded.", CaptainReportRules.Wounded(20));
            Assert.Null(CaptainReportRules.Freed(0));
            Assert.Equal("We freed a good many of their captives.", CaptainReportRules.Freed(13));
        }

        [Fact]
        public void No_prisoners_asks_for_orders_and_a_lady_is_my_lady()
        {
            var r = CaptainReportRules.Compose(CaptainOutcome.Near, 1, 0, 0, 0, true, true, 7);
            Assert.Contains(r.Lines.Last(), CaptainReportRules.AskOrders.Select(a => a.Replace("my lord", "my lady")));
            Assert.DoesNotContain(r.Lines, l => l.Contains("my lord"));
            Assert.Contains(r.Lines, l => CaptainReportRules.Goods.Contains(l));
            Assert.DoesNotContain(r.Lines, l => l.Contains("captives"));
        }

        [Fact]
        public void The_same_fight_gives_the_same_words()
        {
            var a = CaptainReportRules.Compose(CaptainOutcome.Costly, 9, 4, 2, 1, true, false, 12345);
            var b = CaptainReportRules.Compose(CaptainOutcome.Costly, 9, 4, 2, 1, true, false, 12345);
            Assert.Equal(a.Text, b.Text);
            var openers = Enumerable.Range(0, 60).Select(s => CaptainReportRules.Compose(CaptainOutcome.Costly, 9, 4, 2, 1, true, false, s).Lines[0]).Distinct().Count();
            Assert.Equal(3, openers);
        }

        [Theory]
        [InlineData(40, 1, 2, 20, CaptainOutcome.Clean)]
        [InlineData(40, 6, 2, 20, CaptainOutcome.Costly)]    // 15% dead
        [InlineData(200, 10, 5, 100, CaptainOutcome.Costly)] // ten dead
        [InlineData(40, 2, 10, 20, CaptainOutcome.Costly)]   // 30% down
        [InlineData(40, 8, 12, 20, CaptainOutcome.Near)]     // half down
        [InlineData(40, 4, 8, 60, CaptainOutcome.Near)]      // 30% down against half again ours
        [InlineData(0, 0, 0, 0, CaptainOutcome.Clean)]
        public void How_the_fight_went(int ours, int dead, int wounded, int enemy, CaptainOutcome expect) =>
            Assert.Equal(expect, CaptainReportRules.OutcomeOf(ours, dead, wounded, enemy));

        [Fact]
        public void A_captain_voice_is_never_cast_for_anyone_else()
        {
            foreach (string name in new[] { "captain", "captainf" })
            {
                var v = VoiceCasting.FromName("vlandian", name, name == "captainf");
                Assert.Empty(v.Classes);
                foreach (string cls in new[] { "peasant", "townsfolk", "merchant", "keeper", "guard", "noble", "child" })
                    Assert.False(VoiceCasting.Fits(v, new VoiceCasting.Speaker { Accent = "vlandian", Female = v.Female, Age = 40f, Class = cls }));
            }
            var row = VoiceCasting.ParseRow("vlandian\tcaptain\tmale\tmiddle\tcaptain");
            Assert.False(VoiceCasting.Fits(row, new VoiceCasting.Speaker { Accent = "vlandian", Female = false, Age = 40f, Class = "guard" }));
        }
    }
}
