using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Tests;
using Xunit;
using V = CalradiaWorldEngine.Gameplay.Tests.ModWordRules.Verdict;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-163 run words play:things_sas and play:things_diplomacy (Gameplay/Tests/ModWordRules.cs, no game types): what the world did by
    /// itself in the run is judged; what it did not bring about is a skip with its reason, never a pass and never forced.
    /// </summary>
    public class ModWordRulesTests
    {
        [Fact]
        public void A_column_with_no_men_shown_fails_even_when_halted()
        {
            Assert.Equal(V.Fail, ModWordRules.Column(0f, 0, 0).Verdict);
            Assert.Equal(V.Fail, ModWordRules.Column(50f, 0, 0).Verdict);
        }

        [Fact]
        public void A_halted_host_is_not_judged_a_marching_one_is()
        {
            Assert.Equal(V.Skip, ModWordRules.Column(ModWordRules.MarchMetres - 0.1f, 40, 0).Verdict);
            Assert.Equal(V.Pass, ModWordRules.Column(60f, 40, 25).Verdict);
            Assert.Equal(V.Fail, ModWordRules.Column(60f, 40, 0).Verdict);   // (the party moved, its men stood: no column)
        }

        [Fact]
        public void No_envoy_sent_is_a_skip_never_a_pass()
        {
            ModWordRules.Result r = ModWordRules.Envoy(0, 0, 0, 0);
            Assert.Equal(V.Skip, r.Verdict);
            Assert.Contains("not forced", r.Why);
        }

        [Fact]
        public void Diplomacys_own_messenger_going_is_a_fail_whatever_else()
        {
            Assert.Equal(V.Fail, ModWordRules.Envoy(0, 1, 0, 0).Verdict);
            Assert.Equal(V.Fail, ModWordRules.Envoy(2, 1, 2, 2).Verdict);
        }

        [Fact]
        public void An_envoy_without_a_party_fails_one_still_riding_is_not_judged_one_arrived_passes()
        {
            Assert.Equal(V.Fail, ModWordRules.Envoy(2, 0, 1, 1).Verdict);
            Assert.Equal(V.Skip, ModWordRules.Envoy(1, 0, 1, 0).Verdict);
            Assert.Equal(V.Pass, ModWordRules.Envoy(1, 0, 1, 1).Verdict);
        }

        [Fact]
        public void News_is_judged_only_when_something_was_made()
        {
            Assert.Equal(V.Skip, ModWordRules.News(0, 0).Verdict);
            Assert.Equal(V.Fail, ModWordRules.News(2, 1).Verdict);
            Assert.Equal(V.Pass, ModWordRules.News(2, 2).Verdict);
        }

        [Fact]
        public void The_home_crier_needs_news_and_a_reading_hour_in_town()
        {
            Assert.Equal(V.Skip, ModWordRules.ReadAtHome(0, 0, 3).Verdict);
            Assert.Equal(V.Skip, ModWordRules.ReadAtHome(2, 0, 0).Verdict);
            Assert.Equal(V.Fail, ModWordRules.ReadAtHome(2, 0, 1).Verdict);
            Assert.Equal(V.Pass, ModWordRules.ReadAtHome(2, 1, 1).Verdict);
        }

        [Fact]
        public void Quiet_fails_on_any_menu_or_popup()
        {
            Assert.Equal(V.Pass, ModWordRules.Quiet(0, 0, "").Verdict);
            Assert.Equal(V.Fail, ModWordRules.Quiet(1, 0, "party_wait").Verdict);
            Assert.Equal(V.Fail, ModWordRules.Quiet(0, 1, "a pop-up").Verdict);
            Assert.Contains("party_wait", ModWordRules.Quiet(3, 2, "party_wait").Why);
        }

        [Fact]
        public void Reading_hours_are_counted_in_the_half_open_span()
        {
            Assert.Equal(0, ModWordRules.ReadingHoursCrossed(9, 11.9));
            Assert.Equal(1, ModWordRules.ReadingHoursCrossed(7.5, 8));        // (8:00 itself counts)
            Assert.Equal(0, ModWordRules.ReadingHoursCrossed(8, 11));         // (from 8:00 it does not)
            Assert.Equal(3, ModWordRules.ReadingHoursCrossed(7, 17));
            Assert.Equal(2, ModWordRules.ReadingHoursCrossed(24 * 5 + 16, 24 * 6 + 9));   // 17:00, then 8:00 the next day
            Assert.Equal(0, ModWordRules.ReadingHoursCrossed(10, 10));
            Assert.Equal(0, ModWordRules.ReadingHoursCrossed(12, 10));
        }

        [Fact]
        public void Pair_keys_are_the_same_both_ways_and_changes_are_read_from_them()
        {
            Assert.Equal(ModWordRules.PairKey("vlandia", "battania"), ModWordRules.PairKey("battania", "vlandia"));
            var before = new Dictionary<string, bool>
            {
                [ModWordRules.PairKey("vlandia", "battania")] = false,
                [ModWordRules.PairKey("vlandia", "sturgia")] = true,
                [ModWordRules.PairKey("aserai", "khuzait")] = false,
            };
            var after = new Dictionary<string, bool>(before)
            {
                [ModWordRules.PairKey("battania", "vlandia")] = true,
                [ModWordRules.PairKey("sturgia", "vlandia")] = false,
                [ModWordRules.PairKey("new_realm", "aserai")] = true,   // (a realm born in the run: left out)
            };
            List<(string A, string B, bool War)> ch = ModWordRules.Changes(before, after);
            Assert.Equal(2, ch.Count);
            Assert.Contains(("battania", "vlandia", true), ch);
            Assert.Contains(("sturgia", "vlandia", false), ch);
            Assert.Empty(ModWordRules.Changes(before, before));
            Assert.Empty(ModWordRules.Changes(null, after));
        }

        [Fact]
        public void A_matter_is_cried_in_both_only_when_each_realm_names_the_other()
        {
            var news = new List<(string, string)>
            {
                ("Vlandia", "Derthert, King of Vlandia, proclaims peace with Battania. The roads are open again."),
            };
            Assert.False(ModWordRules.CriedInBoth(news, "Vlandia", "Battania"));
            news.Add(("Battania", "Caladog, King of Battania, proclaims peace with Vlandia. The roads are open again."));
            Assert.True(ModWordRules.CriedInBoth(news, "Vlandia", "Battania"));
            Assert.True(ModWordRules.CriedInBoth(news, "Battania", "Vlandia"));
            Assert.False(ModWordRules.CriedInBoth(news, "Vlandia", "Sturgia"));
            Assert.False(ModWordRules.CriedInBoth(null, "Vlandia", "Battania"));
        }
    }
}
