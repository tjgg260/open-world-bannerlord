using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Menus;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Mod menu options as talk (mod_menus_as_talk; tools/design/MOD_MENUS_AS_TALK.md): the table, who counts as which kind of
    /// person, and what a person offers.</summary>
    public class ModMenuTalkRulesTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        private const string Head = "mod\tmenu\toption\tspeaker\tline\tanswer\thow\tnote\n";

        [Fact]
        public void Every_shipped_table_parses_with_no_problems()
        {
            string[] files = Directory.GetFiles(RepoPath("CalradiaWorldEngine", "ModuleData", "ModMenuTalk"), "*.tsv");
            Assert.Contains(files, f => Path.GetFileName(f) == "mod_menu_talk.tsv");
            foreach (string f in files)
            {
                var t = ModMenuTalkRules.Parse(File.ReadAllText(f));
                Assert.True(t.Problems.Count == 0, Path.GetFileName(f) + ": " + string.Join(" | ", t.Problems));
                Assert.NotEmpty(t.Rows);
            }
        }

        [Fact]
        public void A_row_reads_its_columns_in_any_order()
        {
            var t = ModMenuTalkRules.Parse("# a comment\noption\tspeaker\tmenu\tmod\nfoo_recruit\tnotable|lord\ttown\tFooMod\n");
            Assert.Empty(t.Problems);
            var r = Assert.Single(t.Rows);
            Assert.Equal("FooMod", r.Mod);
            Assert.Equal("town", r.Menu);
            Assert.Equal("foo_recruit", r.Option);
            Assert.Equal(new[] { "notable", "lord" }, r.Speakers);
            Assert.Equal(ModMenuTalkRules.Hows.Run, r.How);
        }

        [Theory]
        [InlineData("FooMod\ttown\tfoo\tbaker\t\t\t\t", "speaker 'baker'")]
        [InlineData("FooMod\ttown\tfoo\t\t\t\t\t", "no speaker")]
        [InlineData("\ttown\tfoo\tmerchant\t\t\t\t", "mod, menu and option")]
        [InlineData("FooMod\ttown\tfoo\tmerchant\t\t\tjump\t", "how 'jump'")]
        [InlineData("FooMod\ttown\tfoo\tmerchant\t\t\tmenu\t", "would open nothing")]
        public void A_bad_row_is_left_out_and_named(string row, string why)
        {
            var t = ModMenuTalkRules.Parse(Head + row + "\n");
            Assert.Empty(t.Rows);
            Assert.Contains(t.Problems, p => p.Contains(why));
        }

        [Fact]
        public void The_same_mods_option_twice_is_a_problem_but_two_versions_of_a_mod_may_both_name_it()
        {
            var t = ModMenuTalkRules.Parse(Head + "A\ttown\tfoo\tmerchant\t\t\t\t\nA\ttown\tfoo\tlord\t\t\t\t\n");
            Assert.Single(t.Rows);
            Assert.Contains(t.Problems, p => p.Contains("twice"));
            var two = ModMenuTalkRules.Parse(Head + "BannerKings\ttown\tbk_go\tlord\t\t\t\t\nBannerKings.Redux\ttown\tbk_go\tlord\t\t\t\t\n");
            Assert.Empty(two.Problems);
            Assert.Equal(2, two.Rows.Count);
            Assert.Single(ModMenuTalkRules.Offer(two.Rows, new[] { "lord" }, r => true, r => true));   // the game holds one bk_go: offered once
        }

        [Fact]
        public void No_header_is_a_problem()
        {
            Assert.Contains(ModMenuTalkRules.Parse("").Problems, p => p.Contains("no header"));
            Assert.Contains(ModMenuTalkRules.Parse("mod\tmenu\toption\n").Problems, p => p.Contains("'speaker'"));
        }

        [Theory]
        [InlineData("Tavernkeeper", false, false, false, "innkeeper")]
        [InlineData("ArenaMaster", false, false, false, "arena")]
        [InlineData("GoodsTrader", false, false, false, "merchant")]
        [InlineData("Weaponsmith", false, false, false, "merchant")]
        [InlineData("Guard", false, false, false, "guard")]
        [InlineData("PrisonGuard", false, false, false, "guard")]
        [InlineData("Lord", true, false, true, "lord")]
        [InlineData("Lady", true, false, false, "lord")]
        [InlineData("Headman", true, true, false, "notable")]
        [InlineData("Merchant", true, true, false, "notable|merchant")]
        [InlineData("Townsfolk", false, false, false, "")]
        [InlineData("Guard", true, false, false, "")]
        public void Who_counts_as_which_kind(string occupation, bool hero, bool notable, bool lord, string expect)
        {
            var k = ModMenuTalkRules.KindsOf(occupation, hero, notable, lord);
            Assert.Equal(expect.Length == 0 ? new string[0] : expect.Split('|'), k.ToArray());
        }

        private static List<ModMenuTalkRules.Row> Rows(params string[] lines) => ModMenuTalkRules.Parse(Head + string.Join("\n", lines) + "\n").Rows;

        [Fact]
        public void A_person_offers_only_their_kinds_options_that_exist_and_are_available_in_table_order()
        {
            var rows = Rows("A\ttown\tbuy_cart\tmerchant\t\t\t\t", "B\ttown\thire_band\tnotable\t\t\t\t", "C\ttown\tmissing\tmerchant\t\t\t\t",
                            "D\ttown\tclosed\tmerchant\t\t\t\t", "E\tcastle\tsell_fief\tlord|merchant\t\t\t\t");
            var o = ModMenuTalkRules.Offer(rows, new[] { "merchant" }, r => r.Option != "missing", r => r.Option != "closed");
            Assert.Equal(new[] { "buy_cart", "sell_fief" }, o.Select(r => r.Option).ToArray());
            Assert.Empty(ModMenuTalkRules.Offer(rows, new string[0], r => true, r => true));
            Assert.Empty(ModMenuTalkRules.Offer(rows, new[] { "guard" }, r => true, r => true));
        }

        [Fact]
        public void A_person_offers_at_most_the_slots()
        {
            var rows = Rows(Enumerable.Range(0, 30).Select(i => $"M\ttown\topt{i}\tinnkeeper\t\t\t\t").ToArray());
            var o = ModMenuTalkRules.Offer(rows, new[] { "innkeeper" }, r => true, r => true);
            Assert.Equal(ModMenuTalkRules.MaxOffered, o.Count);
            Assert.Equal("opt0", o[0].Option);
        }

        [Theory]
        [InlineData("mod_fourberie_gang", true)]
        [InlineData("mod_x1", true)]
        [InlineData("mod_", false)]
        [InlineData("mod-gang", false)]
        [InlineData("mod_gang leader", false)]
        [InlineData("gang", false)]
        [InlineData(null, false)]
        public void A_compat_modules_own_kind_is_mod_and_a_name(string kind, bool ok) => Assert.Equal(ok, ModMenuTalkRules.IsModKind(kind));

        [Fact]
        public void A_row_may_name_a_compat_kind_and_only_that_person_offers_it()
        {
            var t = ModMenuTalkRules.Parse(Head + "Fourberie\ttown_fourberie\ttown_visitscam\tmod_fourberie_gang\tI've a scam in mind.\t\t\t\n");
            Assert.Empty(t.Problems);
            var r = Assert.Single(t.Rows);
            Assert.Empty(ModMenuTalkRules.Offer(t.Rows, new[] { "notable" }, x => true, x => true));
            Assert.Single(ModMenuTalkRules.Offer(t.Rows, new[] { "notable", "mod_fourberie_gang" }, x => true, x => true));
            Assert.False(string.IsNullOrEmpty(ModMenuTalkRules.AnswerFor(r, new[] { "mod_fourberie_gang" }, 1)));   // a notable's words
        }

        [Fact]
        public void The_answer_is_the_rows_own_else_a_stock_one_of_a_shared_kind()
        {
            var r = Rows("A\ttown\tx\tlord|merchant\t\tVery good, my friend.\t\t", "B\ttown\ty\tlord|merchant\t\t\t\t");
            Assert.Equal("Very good, my friend.", ModMenuTalkRules.AnswerFor(r[0], new[] { "merchant" }, 3));
            string a = ModMenuTalkRules.AnswerFor(r[1], new[] { "merchant" }, 3);
            Assert.Contains(a, new[] { "Of course. Let's see to it.", "Certainly. This way." });
            Assert.Equal(a, ModMenuTalkRules.AnswerFor(r[1], new[] { "merchant" }, 3));   // the same seed, the same words
            Assert.False(string.IsNullOrEmpty(ModMenuTalkRules.AnswerFor(r[1], new[] { "nobody" }, -7)));
        }

        // ---- R-163 B4: the mods' own menus ----

        private const string Head2 = "mod\tmenu\toption\tspeaker\tline\tanswer\thow\tkind\thours\tnote\n";

        [Fact]
        public void A_row_with_no_kind_is_a_visit_row_and_a_kind_and_hours_are_read()
        {
            var t = ModMenuTalkRules.Parse(Head + "A\ttown\tx\tmerchant\t\t\t\t\n");
            Assert.Equal(ModMenuTalkRules.RowKinds.Visit, Assert.Single(t.Rows).Kind);
            var o = ModMenuTalkRules.Parse(Head2 + "Smith\ttown\ttown_wait\tinnkeeper\t\t\ttime\twait\t8\tscan\n");
            Assert.Empty(o.Problems);
            var r = Assert.Single(o.Rows);
            Assert.Equal("wait", r.Kind);
            Assert.Equal(ModMenuTalkRules.Hows.Time, r.How);
            Assert.Equal(8, r.Hours);
        }

        [Theory]
        [InlineData("A\tm\tx\tpriest\t\t\ttime\twait\t\t", "needs hours")]
        [InlineData("A\tm\tx\tpriest\t\t\ttime\twait\t0\t", "needs hours")]
        [InlineData("A\tm\tx\tpriest\t\t\ttime\twait\t169\t", "needs hours")]
        [InlineData("A\tm\tx\tpriest\t\t\trun\tsomewhere\t\t", "kind 'somewhere'")]
        public void A_bad_own_menu_row_is_left_out_and_named(string row, string why)
        {
            var t = ModMenuTalkRules.Parse(Head2 + row + "\n");
            Assert.Empty(t.Rows);
            Assert.Contains(t.Problems, p => p.Contains(why));
        }

        [Fact]
        public void An_own_menu_row_may_use_how_menu_but_a_visit_menu_row_may_not()
        {
            Assert.Empty(ModMenuTalkRules.Parse(Head2 + "A\tbank_menu\tgo\tbanker\t\t\tmenu\tother\t\t\n").Problems);
            Assert.NotEmpty(ModMenuTalkRules.Parse(Head2 + "A\ttown\tgo\tbanker\t\t\tmenu\tother\t\t\n").Problems);
        }

        [Fact]
        public void The_new_kinds_are_read_and_the_old_kinds_of_a_person_do_not_change()
        {
            Assert.Equal(new[] { "merchant" }, ModMenuTalkRules.KindsOf("Weaponsmith", false, false, false).ToArray());   // the old call: untouched
            Assert.Equal(new[] { "merchant", "quartermaster" }, ModMenuTalkRules.KindsOf("Weaponsmith", false, false, false, false, false).ToArray());
            Assert.Equal(new[] { "priest" }, ModMenuTalkRules.KindsOf("Preacher", false, false, false, false, false).ToArray());
            Assert.Equal(new[] { "notable", "merchant", "banker" }, ModMenuTalkRules.KindsOf("Merchant", true, true, false, false, false).ToArray());
            Assert.Equal(new[] { "companion", "family" }, ModMenuTalkRules.KindsOf("Wanderer", true, false, false, true, true).ToArray());
            Assert.Equal(new[] { "merchant" }, ModMenuTalkRules.KindsOf("Merchant", false, false, false, false, false).ToArray());   // a shop hand is no banker
        }

        [Fact]
        public void The_switch_hides_every_own_menu_row_and_the_time_verb_gates_the_time_rows()
        {
            var rows = Rows("A\ttown\tvisit_opt\tinnkeeper\t\t\t\t");
            rows.AddRange(ModMenuTalkRules.Parse(Head2 + "B\tparty_wait\town_opt\tinnkeeper\t\t\trun\twait\t\t\nC\ttown\ttown_wait\tinnkeeper\t\t\ttime\twait\t8\t\n").Rows);
            Assert.Equal(3, rows.Count);
            var all = ModMenuTalkRules.Offer(rows, new[] { "innkeeper" }, r => true, r => true, true, true);
            Assert.Equal(new[] { "visit_opt", "own_opt", "town_wait" }, all.Select(r => r.Option).ToArray());
            var off = ModMenuTalkRules.Offer(rows, new[] { "innkeeper" }, r => true, r => true, false, true);
            Assert.Equal(new[] { "visit_opt" }, off.Select(r => r.Option).ToArray());
            var noTime = ModMenuTalkRules.Offer(rows, new[] { "innkeeper" }, r => true, r => true, true, false);
            Assert.Equal(new[] { "visit_opt", "own_opt" }, noTime.Select(r => r.Option).ToArray());
        }

        [Fact]
        public void The_shipped_own_menu_table_is_wellformed_and_every_row_has_a_fitting_speaker()
        {
            string f = RepoPath("CalradiaWorldEngine", "ModuleData", "ModMenuTalk", "mod_own_menus_talk.tsv");
            var t = ModMenuTalkRules.Parse(File.ReadAllText(f));
            Assert.Empty(t.Problems);
            Assert.True(t.Rows.Count >= 60, "rows: " + t.Rows.Count);
            Assert.All(t.Rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Line), r + " has no wording of its own (a menu button read aloud sounds like a button)"));
            Assert.All(t.Rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Answer), r + " has no answer"));
            Assert.All(t.Rows.Where(r => r.Kind == ModMenuTalkRules.RowKinds.Visit), r => Assert.Contains(r.Menu, ModMenuTalkRules.VisitMenus));
            Assert.All(t.Rows.Where(r => r.How == ModMenuTalkRules.Hows.Time), r => Assert.NotEqual(ModMenuTalkRules.RowKinds.Visit, r.Kind));
            // the four mods the plan names first, and the eighteen's biggest
            foreach (string mod in new[] { "ServeAsSoldier", "TournamentsXPanded", "FaithsOfCalradia", "SimpleBank", "AutoTrader", "HideoutPlus" })
                Assert.Contains(t.Rows, r => r.Mod == mod);
            Assert.True(t.Rows.Count(r => r.Mod == "ServeAsSoldier") >= 12);
        }

        [Fact]
        public void No_row_of_the_own_menu_table_repeats_one_in_another_shipped_table()
        {
            string dir = RepoPath("CalradiaWorldEngine", "ModuleData", "ModMenuTalk");
            var seen = new Dictionary<string, string>();
            foreach (string f in Directory.GetFiles(dir, "*.tsv").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                foreach (var r in ModMenuTalkRules.Parse(File.ReadAllText(f)).Rows)
                {
                    if (seen.TryGetValue(r.ToString(), out string other)) Assert.Fail($"{r} is in {other} and {Path.GetFileName(f)}");
                    seen[r.ToString()] = Path.GetFileName(f);
                }
        }

        [Fact]
        public void The_answers_of_the_new_kinds_are_their_own_words()
        {
            var r = ModMenuTalkRules.Parse(Head2 + "A\tfaiths_place\tfaiths_pray\tpriest\t\t\trun\twait\t\t\n").Rows[0];
            Assert.Contains(ModMenuTalkRules.AnswerFor(r, new[] { "priest" }, 5), new[] { "As the faith asks. Let us begin.", "Peace be with you. Come." });
        }
    }
}
