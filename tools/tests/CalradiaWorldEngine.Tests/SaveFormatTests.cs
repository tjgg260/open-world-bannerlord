using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using CalradiaWorldEngine.Gameplay.Sieges;
using CalradiaWorldEngine.Gameplay.WarMarks;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Strings the mod writes into campaign saves (moved out of the behaviours' SyncData unchanged): they must read back as
    /// written, in any Windows language, and a damaged row must be skipped, not throw.</summary>
    [Collection("Culture")]   // sets the thread's culture
    public class SaveFormatTests
    {
        // ---- battle mounds: "id|x|y|born|attackers|defenders;" ----

        private static MoundSave.Row R(string id, float x, float y, double born, int a, int d) =>
            new MoundSave.Row { Id = id, X = x, Y = y, Born = born, Attackers = a, Defenders = d };

        [Fact]
        public void Mounds_read_back_exactly()
        {
            var rng = new Random(21);
            var rows = Enumerable.Range(0, 200).Select(i => R("battle_wreckage_" + i, (float)(rng.NextDouble() * 900 - 50), (float)(rng.NextDouble() * 900),
                rng.NextDouble() * 1e6, rng.Next(0, 3000), rng.Next(0, 3000))).ToList();
            List<MoundSave.Row> back = MoundSave.Parse(MoundSave.Write(rows));
            Assert.Equal(rows.Count, back.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.Equal(rows[i].Id, back[i].Id);
                // "R" (.NET Framework x64 documents that "R" may miss the last bit: within one unit of the last place)
                Assert.True(Math.Abs(rows[i].X - back[i].X) <= Math.Abs(rows[i].X) * 2e-7f, $"{rows[i].X} -> {back[i].X}");
                Assert.True(Math.Abs(rows[i].Y - back[i].Y) <= Math.Abs(rows[i].Y) * 2e-7f, $"{rows[i].Y} -> {back[i].Y}");
                Assert.True(Math.Abs(rows[i].Born - back[i].Born) <= Math.Abs(rows[i].Born) * 4e-16, $"{rows[i].Born:R} -> {back[i].Born:R}");
                Assert.Equal(rows[i].Attackers, back[i].Attackers);
                Assert.Equal(rows[i].Defenders, back[i].Defenders);
            }
        }

        /// <summary>A German or French Windows writes 1,5 for 1.5: the save must not depend on it (a save moved between machines).</summary>
        [Theory]
        [InlineData("de-DE")]
        [InlineData("fr-FR")]
        [InlineData("tr-TR")]
        public void Mounds_do_not_depend_on_the_windows_language(string culture)
        {
            CultureInfo was = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                string s = MoundSave.Write(new[] { R("w1", 1.5f, -2.25f, 1234.5, 7, 9) });
                Assert.Equal("w1|1.5|-2.25|1234.5|7|9;", s);
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                Assert.Equal(1.5f, MoundSave.Parse(s).Single().X);
            }
            finally { Thread.CurrentThread.CurrentCulture = was; }
        }

        [Fact]
        public void Damaged_mound_rows_are_skipped()
        {
            string s = "good|1|2|3|4|5;short|1|2;badx|x|2|3|4|5;bady|1|y|3|4|5;badborn|1|2|z|4|5;badcounts|1|2|3|q|r;;" + "tail|1|2|3|4|5";
            List<MoundSave.Row> back = MoundSave.Parse(s);
            Assert.Equal(new[] { "good", "badcounts", "tail" }, back.Select(r => r.Id));
            Assert.Equal(0, back[1].Attackers);   // unreadable counts read as 0
            Assert.Empty(MoundSave.Parse(null));
            Assert.Empty(MoundSave.Parse(""));
        }

        // ---- siege surrender: "id=day;..." and "id,..." ----

        [Fact]
        public void Surrender_state_reads_back()
        {
            var starving = new Dictionary<string, float> { ["town_V1"] = 12.25f, ["castle_E3"] = 0f, ["town_S2"] = 1001.5f };
            var offered = new HashSet<string> { "town_V1", "castle_E3" };
            var s2 = new Dictionary<string, float>();
            var o2 = new HashSet<string>();
            SurrenderRules.ReadStarving(SurrenderRules.WriteStarving(starving), s2);
            SurrenderRules.ReadOffered(SurrenderRules.WriteOffered(offered), o2);
            Assert.Equal(starving.OrderBy(k => k.Key), s2.OrderBy(k => k.Key));
            Assert.True(offered.SetEquals(o2));
        }

        /// <summary>The day is written with float's default 7 significant digits (not "R"): a campaign day reads back within a
        /// thousandth of a day (under two minutes), enough for "days starving".</summary>
        [Fact]
        public void Surrender_days_keep_seven_digits()
        {
            var rng = new Random(22);
            for (int i = 0; i < 5000; i++)
            {
                float day = (float)(rng.NextDouble() * 5000);
                var back = new Dictionary<string, float>();
                SurrenderRules.ReadStarving(SurrenderRules.WriteStarving(new Dictionary<string, float> { ["s"] = day }), back);
                Assert.True(Math.Abs(back["s"] - day) < 1e-3f, $"{day} read back as {back["s"]}");
            }
        }

        [Fact]
        public void Damaged_surrender_rows_are_skipped()
        {
            var s = new Dictionary<string, float>();
            SurrenderRules.ReadStarving("a=1.5;=2;b;c=x;d=3;;", s);
            Assert.Equal(new[] { "a", "d" }, s.Keys.OrderBy(k => k));
            var o = new HashSet<string>();
            SurrenderRules.ReadOffered(",x,,y,", o);
            Assert.True(o.SetEquals(new[] { "x", "y" }));
            SurrenderRules.ReadStarving(null, s);
            SurrenderRules.ReadOffered(null, o);
        }

        [Theory]
        [InlineData("de-DE")]
        [InlineData("fr-FR")]
        public void Surrender_days_do_not_depend_on_the_windows_language(string culture)
        {
            CultureInfo was = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                Assert.Equal("t=2.5", SurrenderRules.WriteStarving(new Dictionary<string, float> { ["t"] = 2.5f }));
                var back = new Dictionary<string, float>();
                SurrenderRules.ReadStarving("t=2.5", back);
                Assert.Equal(2.5f, back["t"]);
            }
            finally { Thread.CurrentThread.CurrentCulture = was; }
        }
    }
}
