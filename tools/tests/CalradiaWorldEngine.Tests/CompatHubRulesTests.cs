using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The master compat patch (compat_hub; tools/design/MASTER_COMPAT.md): the shipped manifest is whole and well formed, and the
    /// hub's report says the right thing for each kind of mod.</summary>
    public class CompatHubRulesTests
    {
        private static string ModuleData(string file) =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "CalradiaWorldEngine", "ModuleData", file));

        private static CompatHubRules.Manifest Shipped() => CompatHubRules.Parse(File.ReadAllText(ModuleData("compat_manifest.tsv")));

        private const string Head = "# test\n";
        private static string Row(string id, string name, string verdict, string bridges = "", string submod = "", string min = "", string note = "") =>
            $"{id}\t{name}\t3\t1\t{verdict}\tEconomy\t{bridges}\t{submod}\t{min}\t{note}\n";

        [Fact]
        public void ShippedManifestHasNoProblems()
        {
            CompatHubRules.Manifest m = Shipped();
            Assert.Empty(m.Problems);
            Assert.True(m.Rows.Count > 300, $"{m.Rows.Count} rows");
            Assert.DoesNotContain("\r", File.ReadAllText(ModuleData("compat_manifest.tsv")));
        }

        [Theory]
        [InlineData("ServeAsSoldier", "sas")]
        [InlineData("Bannerlord.Diplomacy", "diplomacy")]
        [InlineData("BellumCivile", "bellum")]
        [InlineData("Fourberie", "fourberie")]
        [InlineData("BetterEconomy", "living_economy")]
        [InlineData("CustomSpawns", "customspawns")]
        [InlineData("CalradiaAtWar", "customspawns")]
        [InlineData("AIInfluence", "aii")]
        [InlineData("Retinues", "retinues")]
        [InlineData("FeastMod", "feastmod")]
        [InlineData("TournamentsXPanded", "tournaments")]
        public void EveryBigModHasItsSubmod(string id, string submod)
        {
            CompatHubRules.Row r = Shipped().Find(id, null);
            Assert.NotNull(r);
            Assert.Equal(submod, r.Submod);
        }

        [Fact]
        public void EveryMenusAsTalkModIsInTheManifestWithThatBridge()
        {
            CompatHubRules.Manifest m = Shipped();
            var mods = File.ReadAllLines(ModuleData(Path.Combine("ModMenuTalk", "mod_menu_talk.tsv")))
                .Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')[0].Trim()).Distinct().ToList();
            Assert.NotEmpty(mods);
            foreach (string id in mods)
            {
                CompatHubRules.Row r = m.Find(id, null);
                if (r == null) continue;   // a mod the menu scan read that the audit has under a name only
                if (r.Verdict == "in" || r.Verdict == "in-unread" || r.Verdict == "needs-port")
                    Assert.Contains("menus_as_talk", r.Bridges);
            }
        }

        [Fact]
        public void OursIsLastAndTheGameIsKnown()
        {
            CompatHubRules.Manifest m = Shipped();
            CompatHubRules.Row ours = m.Find("CalradiaWorldEngine", null);
            Assert.Equal("ours", ours.Verdict);
            Assert.True(m.Rows.Where(r => r.Order > 0).All(r => r.Order <= ours.Order));
            Assert.Equal("game", m.Find("Native", null).Verdict);
        }

        [Fact]
        public void ParseFlagsBadRows()
        {
            var m = CompatHubRules.Parse(Head + Row("A", "A", "maybe") + Row("B", "B", "in", "telepathy") + Row("C", "C", "in", "", "nope") +
                                         Row("D", "D", "in") + Row("D", "D2", "in") + "short\tline\n");
            Assert.Equal(5, m.Problems.Count);
            Assert.Null(CompatHubRules.Parse(null).Find("x", "x"));
        }

        [Theory]
        [InlineData("v1.5.7.2", "1.5.7.2", true)]
        [InlineData("v1.4.5.1", "1.5.7.2", false)]
        [InlineData("e1.6", "1.5.7.2", true)]
        [InlineData("1.5.7", "1.5.7.0", true)]
        [InlineData("1.5.7", "1.5.7.1", false)]
        [InlineData("", "1.5.7.2", true)]
        [InlineData("v1.5.10", "1.5.9", true)]
        public void Versions(string have, string least, bool ok) => Assert.Equal(ok, CompatHubRules.AtLeast(have, least));

        [Fact]
        public void NameKeyDropsBracketsVersionsAndPunctuation()
        {
            Assert.Equal("bellumcivile", CompatHubRules.NameKey("Bellum Civile 1.5.5 (core; the user installed it)"));
            Assert.Equal(CompatHubRules.NameKey("Free Company - Mercenary Overhaul"), CompatHubRules.NameKey("free company mercenary overhaul"));
        }

        [Fact]
        public void ReportSaysTheRightThingPerMod()
        {
            var m = CompatHubRules.Parse(Head +
                Row("Good", "Good Mod", "in", "notices,popups_as_talk") +
                Row("Big", "Big Mod", "in", "popups_as_talk", "sas") +
                Row("Off", "Off Mod", "alternative", note: "fights RBM") +
                Row("Old", "Old Mod", "needs-port", min: "1.5.7.2") +
                Row("Map", "Map Mod", "in", "map_only") +
                Row("", "Named Only", "skip", note: "dead") +
                Row("Native", "game", "game") +
                Row("CalradiaWorldEngine", "ours", "ours"));
            var loaded = new List<CompatHubRules.Loaded>
            {
                new CompatHubRules.Loaded("Native", "Native", "v1.5.7"),
                new CompatHubRules.Loaded("Good", "Good Mod", "v1.0"),
                new CompatHubRules.Loaded("Big", "Big Mod", "v2.0"),
                new CompatHubRules.Loaded("Off", "Off Mod", "v1.0"),
                new CompatHubRules.Loaded("Old", "Old Mod", "v1.4.5.1"),
                new CompatHubRules.Loaded("Map", "Map Mod", ""),
                new CompatHubRules.Loaded("NamedOnlyX", "Named Only", ""),
                new CompatHubRules.Loaded("Stranger", "Stranger", "v1"),
                new CompatHubRules.Loaded("CalradiaWorldEngine", "Open World", "v0.2"),
                new CompatHubRules.Loaded("LateOne", "Late", ""),
            };
            List<CompatHubRules.Line> lines = CompatHubRules.Report(m, loaded, s => s == "sas" ? (bool?)false : null);
            CompatHubRules.Line Of(string id) => lines.Single(l => l.Id == id);
            Assert.Equal(CompatHubRules.Level.Ok, Of("Native").Level);
            Assert.Equal(CompatHubRules.Level.Ok, Of("Good").Level);
            Assert.Contains("notices", Of("Good").Text);
            Assert.Equal(CompatHubRules.Level.Attention, Of("Big").Level);   // its submod didn't come on
            Assert.Contains("NOT on", Of("Big").Text);
            Assert.Equal(CompatHubRules.Level.Attention, Of("Off").Level);
            Assert.Contains("fights RBM", Of("Off").Text);
            Assert.Equal(CompatHubRules.Level.Attention, Of("Old").Level);
            Assert.Equal(CompatHubRules.Level.Info, Of("Map").Level);
            Assert.Equal(CompatHubRules.Level.Attention, Of("NamedOnlyX").Level);   // matched by name
            Assert.Equal(CompatHubRules.Level.Info, Of("Stranger").Level);
            Assert.Contains("LateOne", Of("CalradiaWorldEngine").Text);
            Assert.Equal(5, CompatHubRules.Count(lines, CompatHubRules.Level.Attention));
        }

        [Fact]
        public void OurWorldLastGivesNoOrderLine()
        {
            var m = CompatHubRules.Parse(Head + Row("A", "A", "in"));
            var lines = CompatHubRules.Report(m, new List<CompatHubRules.Loaded>
            {
                new CompatHubRules.Loaded("A", "A", ""), new CompatHubRules.Loaded("CalradiaWorldEngine", "w", ""),
            }, null);
            Assert.Single(lines);
            Assert.Equal(CompatHubRules.Level.Ok, lines[0].Level);
        }
    }
}
