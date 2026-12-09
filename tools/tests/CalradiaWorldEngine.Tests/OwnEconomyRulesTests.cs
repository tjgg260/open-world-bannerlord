using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.OwnEconomyRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-156 own_economy: the ledger's hooks feed the root's native economy, one stacking line each.</summary>
    public class OwnEconomyRulesTests
    {
        private static string Here([CallerFilePath] string path = "") => path;

        private static readonly string[] Hooks =
        {
            "hook_id\tbid\tmodel\ttarget\teffect\tlabel\trequires\titem",
            "# made_by ledger_l3.py",
            "ho_v_1\tmill1\tVillageProduction\tvillage_A\t+8%\tMill on its stream\tnot_raided\tgrain",
            "ho_v_2\tmill1\tHearth\tvillage_A\t+0.1\tMill\tnot_raided\t",
            "ho_t_1\tinn1\tProsperity\ttown_A\t+0.4\tInn on the road\tnot_raided\t",
            "ho_t_2\tinn1\tTownTax\ttown_A\t+15\tInn on the road\tnot_raided\t",
            "ho_t_3\tinn2\tProsperity\ttown_A\t+0.4\tInn at the ford\tnot_raided\t",
            "ho_x\tgone1\tLoyalty\ttown_A\t+0.5\tAbbey\tnot_raided\t",
            "ho_bad\tinn1\tLoyalty\ttown_A\tlots\tBad\tnot_raided\t",
        };

        private static readonly string[] Buildings =
        {
            "bid\tkind\tsettlement\thousehold\tplot\tfronts\tfacing\tdoor\tasset\tcause\thook\tstood",
            "mill1\tmill\tvillage_A\th1\t\tw\t0\t\t\tfall\t\t1",
            "inn1\tinn\ttown_A\th2\t\tw\t0\t\t\tjunction\t\t1",
            "inn2\tinn\ttown_A\th3\t\tw\t0\t\t\tford\t\t1",
            "gone1\tabbey\ttown_A\th4\t\tw\t0\t\t\twater\t\t0",
        };

        [Theory]
        [InlineData("+8%", 0.08f, true)]
        [InlineData("+0.4", 0.4f, false)]
        [InlineData("-2", -2f, false)]
        [InlineData(" +10% ", 0.10f, true)]
        public void Effects_parse(string s, float amount, bool factor)
        {
            Assert.True(ParseEffect(s, out float a, out bool f));
            Assert.Equal(amount, a, 4);
            Assert.Equal(factor, f);
        }

        [Theory]
        [InlineData("")]
        [InlineData("lots")]
        [InlineData("%")]
        [InlineData(null)]
        public void Bad_effects_are_refused(string s) => Assert.False(ParseEffect(s, out _, out _));

        [Fact]
        public void Only_standing_buildings_with_good_effects_count()
        {
            List<Hook> hooks = Parse(Hooks, Stood(Buildings));
            Assert.Equal(new[] { "ho_v_1", "ho_v_2", "ho_t_1", "ho_t_2", "ho_t_3" }, hooks.Select(h => h.Id).ToArray());
            Assert.Equal(6, Parse(Hooks, null).Count);    // no buildings table: every good row
        }

        [Fact]
        public void Two_inns_of_one_town_both_add_their_line()
        {
            var by = Index(Parse(Hooks, Stood(Buildings)));
            Assert.Equal(2, by[Key(Prosperity, "town_A")].Count);
            Assert.Single(by[Key(TownTax, "town_A")]);
            Assert.False(by.ContainsKey(Key(Prosperity, "village_A")));
        }

        [Theory]
        [InlineData("grain", "grain", true)]
        [InlineData("olive", "olives", true)]
        [InlineData("olives", "olives", true)]
        [InlineData("wool", "grain", false)]
        [InlineData("", "grain", false)]
        public void A_production_hook_moves_only_its_family(string family, string item, bool match)
        {
            Assert.Equal(match, ItemMatches(family, item));
        }

        [Fact]
        public void A_raided_root_loses_its_hooks()
        {
            Hook h = Parse(Hooks, null)[0];
            Assert.True(Acts(h, false));
            Assert.False(Acts(h, true));
            h.Requires = "";
            Assert.True(Acts(h, true));
        }

        /// <summary>AI Influence postfixes the prosperity and hearth models too (AIINFLUENCE_COMPAT.md row 20): Harmony runs
        /// both postfixes on one ref __result, so ours stacks only if it never assigns __result. A source check.</summary>
        [Fact]
        public void Our_postfixes_add_to_the_result_and_never_replace_it()
        {
            string dir = Path.GetDirectoryName(Here());
            string src = null;
            for (string d = dir; d != null && src == null; d = Path.GetDirectoryName(d))
            {
                string p = Path.Combine(d, "CalradiaWorldEngine", "src", "Gameplay", "World", "OwnEconomy.cs");
                if (File.Exists(p)) src = File.ReadAllText(p);
            }
            Assert.NotNull(src);
            Assert.DoesNotMatch(new Regex(@"__result\s*=(?!=)"), src);        // no plain assignment
            Assert.Matches(new Regex(@"__result\s*\*=\s*1f\s*\+"), src);        // the volunteer chance is scaled, not set
            Assert.Contains("result.AddFactor(", src);
            Assert.Contains("result.Add(", src);
        }
    }
}
