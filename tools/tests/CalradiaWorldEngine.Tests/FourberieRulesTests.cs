using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using R = CalradiaWorldEngine.Gameplay.Logic.FourberieRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_fourberie_rumours (F3) and compat_fourberie_witnesses (F4) (Logic/FourberieRules; tools/design/COMPAT_FOURBERIE.md):
    /// which result menu is which scheme, what the market says, how late, how often, and what a crime leaves.</summary>
    public class FourberieRulesTests
    {
        [Fact]
        public void The_switches_are_on_in_the_profile()
        {
            Assert.True(BattleSettings.CompatFourberieRumours);
            Assert.True(BattleSettings.CompatFourberieWitnesses);
        }

        // ---------------- the result menus ----------------

        [Theory]
        [InlineData("town_scamsuccess", R.Scheme.Scam, true, R.Where.Town)]
        [InlineData("town_scamfailed", R.Scheme.Scam, false, R.Where.Town)]
        [InlineData("town_plotsuccess", R.Scheme.Plot, true, R.Where.Town)]
        [InlineData("village_extosuccess", R.Scheme.Extortion, true, R.Where.Village)]
        [InlineData("village_exto_fail", R.Scheme.Extortion, false, R.Where.Village)]
        [InlineData("town_assasuccess", R.Scheme.Assassination, true, R.Where.Town)]
        [InlineData("town_asstrapsucc", R.Scheme.Assassination, true, R.Where.Town)]
        [InlineData("castle_robsuccess", R.Scheme.Robbery, true, R.Where.Castle)]
        [InlineData("castle_rob_fail", R.Scheme.Robbery, false, R.Where.Castle)]
        [InlineData("fb_prison_break_success", R.Scheme.PrisonBreak, true, R.Where.Town)]
        public void A_result_menu_says_which_scheme_and_how(string id, R.Scheme scheme, bool success, R.Where where)
        {
            Assert.True(R.TryResult(id, out R.Result r));
            Assert.Equal(scheme, r.Scheme);
            Assert.Equal(success, r.Success);
            Assert.Equal(where, r.Where);
        }

        [Theory]
        [InlineData("town_scansuccess")]   // the spy scan: nobody in the town hears of it
        [InlineData("town_fourberie")]     // the Scheme Room itself
        [InlineData("town_robattack")]     // a fight, not a result
        [InlineData("")]
        [InlineData(null)]
        [InlineData("TOWN_SCAMSUCCESS")]   // ids are exact
        public void Other_menus_are_not_results(string id) => Assert.False(R.TryResult(id, out _));

        [Fact]
        public void Every_known_menu_is_either_a_rumour_or_a_crime_and_is_told_of()
        {
            Assert.Equal(16, R.KnownMenus);
            foreach (string id in R.MenuIds)
            {
                Assert.True(R.TryResult(id, out R.Result r));
                string rumour = R.RumourText(r, "Calioc"), deed = R.DeedText(r, "Calioc"), unnamed = R.UnnamedNews(r, "Calioc");
                if (r.IsCrime) { Assert.Equal("", rumour); Assert.NotEqual("", deed); if (r.Success) Assert.NotEqual("", unnamed); }
                else { Assert.Equal("", deed); Assert.Equal("", unnamed); }
            }
        }

        // ---------------- F3 ----------------

        [Fact]
        public void The_market_speaks_in_hearsay_and_names_no_one()
        {
            Assert.True(R.TryResult("town_scamsuccess", out R.Result scam));
            Assert.Equal("They say someone has been cheating the stalls of Calioc. Count your change.", R.RumourText(scam, "Calioc"));
            Assert.True(R.TryResult("town_plotsuccess", out R.Result plot));
            Assert.StartsWith("They say the people of Calioc", R.RumourText(plot, "Calioc"));
            foreach (string id in R.MenuIds)
            {
                R.TryResult(id, out R.Result r);
                string t = R.RumourText(r, "Calioc");
                if (t.Length == 0) continue;
                Assert.StartsWith("They say", t);
                Assert.DoesNotContain("{", t);
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(t, @"\byou\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase), t);   // never the player ("your change" is an aside to whoever listens)
                Assert.True(t.Length <= R.TextCap, t);
            }
        }

        [Fact]
        public void No_place_no_rumour()
        {
            R.TryResult("town_scamsuccess", out R.Result scam);
            Assert.Equal("", R.RumourText(scam, null));
            Assert.Equal("", R.RumourText(scam, "  "));
        }

        [Fact]
        public void A_failed_tribute_leaves_no_gossip()
        {
            Assert.False(R.TryResult("town_tributefailed", out _));   // (there is no such menu; the rule holds for the scheme anyway)
            Assert.Equal("", R.RumourText(new R.Result(R.Scheme.Tribute, false, R.Where.Town), "Calioc"));
            Assert.Equal("", R.RumourText(new R.Result(R.Scheme.GangTrial, false, R.Where.Town), "Calioc"));
        }

        [Fact]
        public void The_delay_is_the_next_day_and_the_same_for_the_same_seed()
        {
            for (int seed = -50; seed < 200; seed++)
            {
                int h = R.DelayHours(seed);
                Assert.InRange(h, R.DelayMin, R.DelayMin + R.DelaySpread - 1);
                Assert.Equal(h, R.DelayHours(seed));
            }
            Assert.True(Enumerable.Range(0, 24).Select(R.DelayHours).Distinct().Count() > 6);
        }

        [Fact]
        public void The_queue_holds_a_rumour_until_it_is_due()
        {
            var q = new R.RumourQueue();
            Assert.True(q.Plant(100.0, "village_A", "They say x.", 0));
            Assert.Empty(q.Due(100.0 + R.DelayMin - 0.1));
            Assert.Equal(1, q.Count);
            List<R.Pending> due = q.Due(100.0 + R.DelayMin + 0.1);
            Assert.Single(due);
            Assert.Equal("village_A", due[0].SettlementId);
            Assert.Equal(0, q.Count);
        }

        [Fact]
        public void Three_a_day_and_the_same_line_not_twice()
        {
            var q = new R.RumourQueue();
            Assert.True(q.Plant(100.0, "a", "one", 1));
            Assert.False(q.Plant(101.0, "a", "one", 1));   // already on its way
            Assert.True(q.Plant(101.0, "a", "two", 2));
            Assert.True(q.Plant(102.0, "b", "one", 3));      // the same words in another place are another rumour
            Assert.False(q.Plant(103.0, "c", "three", 4));   // the day's three are planted
            Assert.True(q.Plant(100.0 + 24.0, "c", "three", 4));   // the next day (hour 124: day 5)
        }

        [Fact]
        public void Nothing_planted_without_a_place_or_words()
        {
            var q = new R.RumourQueue();
            Assert.False(q.Plant(1.0, null, "x", 0));
            Assert.False(q.Plant(1.0, "a", "", 0));
            Assert.False(q.Plant(1.0, "a", null, 0));
            Assert.Equal(0, q.Count);
        }

        [Fact]
        public void The_queue_is_bounded_and_late_news_is_stale()
        {
            var q = new R.RumourQueue();
            int planted = 0;
            for (int day = 0; day < 10; day++)
                for (int i = 0; i < R.RumoursPerDay; i++)
                    if (q.Plant(day * 24.0 + 1, "s" + i, "w" + day + "_" + i, i)) planted++;
            Assert.Equal(R.PendingMax, planted);
            Assert.Equal(R.PendingMax, q.Count);
            // everything due long ago: told if not stale, dropped if more than 72 h late
            List<R.Pending> due = q.Due(10 * 24.0 + 1000.0);
            Assert.Empty(due);
            Assert.Equal(0, q.Count);
        }

        [Fact]
        public void Due_rumours_come_oldest_first()
        {
            var q = new R.RumourQueue();
            q.Plant(0.0, "a", "late one", 11);    // due at 0 + 21
            q.Plant(1.0, "b", "early one", 0);    // due at 1 + 10 = 11
            List<R.Pending> due = q.Due(40.0);
            Assert.Equal(new[] { "early one", "late one" }, due.Select(p => p.Text).ToArray());
        }

        // ---------------- F4 ----------------

        [Fact]
        public void A_crime_seen_or_failed_is_the_players_deed_and_one_unseen_is_unnamed_news()
        {
            R.TryResult("castle_robsuccess", out R.Result done);
            R.TryResult("castle_rob_fail", out R.Result failed);
            Assert.True(R.IsSeen(done, true));
            Assert.False(R.IsSeen(done, false));
            Assert.True(R.IsSeen(failed, false));   // caught: seen by definition
            Assert.False(R.IsSeen(new R.Result(R.Scheme.Scam, true, R.Where.Town), true));   // a scam is no crime of this kind: a rumour
        }

        [Fact]
        public void The_deed_says_what_was_done_without_the_doer()
        {
            R.TryResult("castle_robsuccess", out R.Result done);
            R.TryResult("castle_rob_fail", out R.Result failed);
            Assert.Equal("broke into the strongroom at Sargot Castle", R.DeedText(done, "Sargot Castle"));
            Assert.Equal("was caught breaking into the strongroom at Sargot Castle", R.DeedText(failed, "Sargot Castle"));
            R.TryResult("town_assasuccess", out R.Result kill);
            Assert.Equal("killed a man in the alleys of Calioc", R.DeedText(kill, "Calioc"));
            Assert.Equal("", R.DeedText(done, null));
        }

        [Fact]
        public void Unnamed_news_says_no_one_saw()
        {
            foreach (string id in R.MenuIds)
            {
                R.TryResult(id, out R.Result r);
                string t = R.UnnamedNews(r, "Calioc");
                if (t.Length == 0) continue;
                Assert.EndsWith("No one saw who did it.", t);
                Assert.True(r.IsCrime && r.Success, id);
                Assert.DoesNotContain("{", t);
                Assert.True(t.Length <= R.TextCap, t);
            }
            R.TryResult("castle_rob_fail", out R.Result failed);
            Assert.Equal("", R.UnnamedNews(failed, "Calioc"));   // a failure was seen: it is a deed
        }

        // ---------------- both ----------------

        [Fact]
        public void The_same_result_in_the_same_place_is_one_scheme()
        {
            var g = new R.RepeatGuard();
            Assert.True(g.TryTake("town_scamsuccess", "town_A", 10.0));
            Assert.False(g.TryTake("town_scamsuccess", "town_A", 10.5));   // the menu opened again (back from an inventory)
            Assert.True(g.TryTake("town_scamsuccess", "town_B", 10.5));    // another town
            Assert.True(g.TryTake("town_plotsuccess", "town_A", 10.5));    // another scheme
            Assert.True(g.TryTake("town_scamsuccess", "town_A", 10.0 + R.WindowHours + 0.1));
            Assert.False(g.TryTake(null, "town_A", 99.0));
        }
    }
}
