using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.SiegeWordRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-146 Phase 2 (siege_by_dialogue): every line runs a native option that exists in its menu, every hidden menu
    /// has a way out by word, and the captain speaks up when he should.</summary>
    public class SiegeWordRulesTests
    {
        /// <summary>menu -> its options, from the installed game's decompiled siege menus (Fixtures/native_siege_menu_options.tsv).</summary>
        private static Dictionary<string, HashSet<string>> Native()
        {
            string file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", "native_siege_menu_options.tsv"));
            var d = new Dictionary<string, HashSet<string>>();
            foreach (string line in File.ReadAllLines(file))
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                string[] f = line.Split('\t');
                if (!d.TryGetValue(f[0], out var set)) d[f[0]] = set = new HashSet<string>();
                set.Add(f[1]);
            }
            return d;
        }

        public static IEnumerable<object[]> AllLines() => Lines.Select(l => new object[] { l.Id });

        [Theory]
        [MemberData(nameof(AllLines))]
        public void Every_line_runs_an_option_its_menu_has(string id)
        {
            Line l = Lines.Single(x => x.Id == id);
            Assert.False(string.IsNullOrWhiteSpace(l.Text));
            Assert.False(string.IsNullOrWhiteSpace(l.Reply));
            if (l.Kind == Kind.Build)
            {
                Assert.Contains(l.Strategy, new[] { "PrepareAssault", "BreachWalls", "WearOutDefenders", "PreserveStrength" });
                return;
            }
            var native = Native();
            foreach (string menu in Alternatives(l.Menu))
            {
                Assert.True(native.ContainsKey(menu), $"{id}: no native menu {menu}");
                Assert.True(Alternatives(l.Option).Any(o => native[menu].Contains(o)), $"{id}: {menu} has none of {l.Option}");
            }
        }

        [Fact]
        public void Line_ids_are_unique() => Assert.Equal(Lines.Length, Lines.Select(l => l.Id).Distinct().Count());

        [Fact]
        public void Every_hidden_menu_has_a_line()
        {
            foreach (string menu in HiddenMenus)
                Assert.True(Lines.Any(l => Fits(l, menu) && l.Kind != Kind.Besiege), $"{menu} is hidden but nothing can be said in it");
        }

        [Fact]
        public void The_captain_has_a_question_for_every_hidden_menu()
        {
            foreach (string menu in HiddenMenus) Assert.True(Asks.ContainsKey(menu) && Asks[menu].Length > 0, $"{menu}: no question");
            Assert.Empty(Asks.Keys.Where(k => !HiddenMenus.Contains(k)));
        }

        [Fact]
        public void The_follow_up_options_exist()
        {
            var native = Native();
            Assert.Contains("menu_siege_strategies_break_siege_go_on", native["menu_siege_strategies_break_siege"]);
            Assert.Contains("request_meeting_with", native["request_meeting_with_besiegers"]);
        }

        [Fact]
        public void The_four_build_orders_cover_natives_attacker_strategies()
        {
            string[] want = { "PrepareAssault", "BreachWalls", "WearOutDefenders", "PreserveStrength" };
            Assert.Equal(want.OrderBy(x => x), Lines.Where(l => l.Kind == Kind.Build).Select(l => l.Strategy).OrderBy(x => x));
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("town_outside", true)]
        [InlineData("castle_outside", true)]
        [InlineData("menu_siege_strategies", false)]   // already besieging
        public void Besiege_fits_outside_only(string menu, bool want) =>
            Assert.Equal(want, Fits(Lines.Single(l => l.Id == "cwe_sw_besiege"), menu));

        [Fact]
        public void Lines_fit_only_their_menu()
        {
            Line assault = Lines.Single(l => l.Id == "cwe_sw_assault");
            Assert.True(Fits(assault, SiegeMenu));
            Assert.False(Fits(assault, "join_siege_event"));
            Assert.False(Fits(assault, null));
            Line back = Lines.Single(l => l.Id == "cwe_sw_relieved_back");
            Assert.True(Fits(back, "siege_attacker_left") && Fits(back, "siege_attacker_defeated"));
            Assert.Equal("siege_attacker_defeated_return_to_settlement",
                         OptionIn(back, o => o == "siege_attacker_defeated_return_to_settlement"));
            Assert.Null(OptionIn(back, o => false));
        }

        [Theory]
        [InlineData(300f, true, true, false, 99.0, false, true)]
        [InlineData(500f, true, true, false, 99.0, false, false)]   // too far from the gate
        [InlineData(300f, false, true, false, 99.0, false, false)]  // not at war
        [InlineData(300f, true, false, false, 99.0, false, false)]  // the gates are open: no alarm, nothing to say yet
        [InlineData(300f, true, true, true, 99.0, false, false)]    // already besieging
        [InlineData(300f, true, true, false, 5.0, false, false)]    // said no 5 h ago
        [InlineData(300f, true, true, false, 99.0, true, false)]    // in a fight or a talk
        public void The_captain_offers_the_siege(float m, bool war, bool alarmed, bool besieged, double since, bool busy, bool want) =>
            Assert.Equal(want, OfferSiege(m, war, alarmed, besieged, since, busy));

        [Fact]
        public void Lifting_a_siege_holds_the_offer()
        {
            Assert.True(EndsSiege("cwe_sw_lift_yes") && EndsSiege("cwe_sw_leave_army") && EndsSiege("cwe_sw_go"));
            Assert.False(EndsSiege("cwe_sw_lift") || EndsSiege("cwe_sw_lift_no") || EndsSiege("cwe_sw_besiege"));
            // every line it names exists
            foreach (string id in new[] { "cwe_sw_lift_yes", "cwe_sw_leave_army", "cwe_sw_go" }) Assert.Contains(Lines, l => l.Id == id);
        }

        [Theory]
        [InlineData("menu_siege_strategies", 5f, 999f, false, true)]
        [InlineData("menu_siege_strategies", 2f, 999f, false, false)]    // give the player a moment
        [InlineData("menu_siege_strategies", 5f, 30f, false, false)]     // asked half a minute ago
        [InlineData("menu_siege_strategies", 5f, 999f, true, false)]
        [InlineData("encounter", 5f, 999f, false, false)]                // not a hidden menu: native shows it
        [InlineData(null, 5f, 999f, false, false)]
        public void The_captain_brings_a_waiting_decision(string menu, float waiting, float since, bool busy, bool want) =>
            Assert.Equal(want, BringDecision(menu, waiting, since, busy));
    }
}
