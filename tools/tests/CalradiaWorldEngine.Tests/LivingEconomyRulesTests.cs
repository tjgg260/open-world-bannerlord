using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_living_economy: Living Economy's numbers turned into what the world shows (LivingEconomyRules).</summary>
    public class LivingEconomyRulesTests
    {
        [Fact]
        public void The_switch_ships_on()
        {
            Assert.True(BattleSettings.CompatLivingEconomy);
        }

        [Fact]
        public void Stock_over_target_is_one_at_target_and_zero_when_empty()
        {
            Assert.Equal(1f, LivingEconomyRules.StockRatio(40, 40));
            Assert.Equal(0f, LivingEconomyRules.StockRatio(0, 40));
            Assert.Equal(0.25f, LivingEconomyRules.StockRatio(10, 40));
            Assert.Equal(1f, LivingEconomyRules.StockRatio(5, 0));   // no target, none missed
            Assert.Equal(3f, LivingEconomyRules.StockRatio(900, 40));
        }

        [Fact]
        public void Severity_and_ratio_are_the_same_number_seen_two_ways()
        {
            // LE's severity is deficit over target, so 1 - severity is stock over target for any stock under it
            Assert.Equal(0.25f, LivingEconomyRules.RatioFromSeverity(0.75f), 5);
            Assert.Equal(LivingEconomyRules.StockRatio(10, 40), LivingEconomyRules.RatioFromSeverity(30f / 40f), 5);
            Assert.Equal(0f, LivingEconomyRules.RatioFromSeverity(1.4f));   // clamped
        }

        [Fact]
        public void The_dearth_starts_at_a_third_and_holds_until_a_quarter()
        {
            Assert.False(LivingEconomyRules.Dearth(0.30f, false));
            Assert.True(LivingEconomyRules.Dearth(0.35f, false));
            Assert.True(LivingEconomyRules.Dearth(0.30f, true));    // holds: no flicker around the threshold
            Assert.False(LivingEconomyRules.Dearth(0.20f, true));
        }

        [Fact]
        public void The_queue_is_five_at_dawn_and_five_to_ten_in_a_dearth()
        {
            Assert.Equal(5, LivingEconomyRules.QueueLength(0f, false));
            Assert.Equal(5, LivingEconomyRules.QueueLength(0.9f, false));   // not a dearth: the dawn line
            Assert.Equal(5, LivingEconomyRules.QueueLength(LivingEconomyRules.DearthStart, true));
            Assert.Equal(10, LivingEconomyRules.QueueLength(1f, true));
            int last = 0;
            for (float sev = 0.35f; sev <= 1.0001f; sev += 0.05f)
            {
                int n = LivingEconomyRules.QueueLength(sev, true);
                Assert.InRange(n, 5, 10);
                Assert.True(n >= last, "the line never shrinks as the shelves empty");
                last = n;
            }
        }

        [Fact]
        public void The_baker_is_slower_as_the_loaves_run_short()
        {
            Assert.Equal(12f, LivingEconomyRules.ServiceGap(0f, false, 0f));
            Assert.Equal(21f, LivingEconomyRules.ServiceGap(0.9f, false, 0.9f));    // the dawn gap, whatever the severity
            Assert.True(LivingEconomyRules.ServiceGap(0.9f, true, 0f) > LivingEconomyRules.ServiceGap(0.4f, true, 0f));
            Assert.True(LivingEconomyRules.ServiceGap(1f, true, 1f) <= 52f);
        }

        [Fact]
        public void The_queue_stands_to_half_past_five_in_a_dearth_and_to_half_past_seven_otherwise()
        {
            Assert.Equal(7.5f, LivingEconomyRules.CloseHour(false));
            Assert.Equal(17.5f, LivingEconomyRules.CloseHour(true));
        }

        [Fact]
        public void The_front_is_turned_away_only_at_the_last_loaf()
        {
            Assert.False(LivingEconomyRules.BakerOut(0.6f));
            Assert.True(LivingEconomyRules.BakerOut(0.95f));
        }

        [Fact]
        public void A_larger_town_is_busier_but_not_in_proportion()
        {
            Assert.Equal(1f, LivingEconomyRules.CrowdScale(1000f, 1000f), 5);
            Assert.Equal(1.4f, LivingEconomyRules.CrowdScale(1000000f, 1000f));    // capped
            Assert.Equal(0.6f, LivingEconomyRules.CrowdScale(1f, 1000f));          // capped
            Assert.InRange(LivingEconomyRules.CrowdScale(2000f, 1000f), 1.41f - 0.02f, 1.4f);   // twice the people: root two, to the cap
            Assert.Equal(1f, LivingEconomyRules.CrowdScale(0f, 1000f));            // not known: as before
            Assert.Equal(1f, LivingEconomyRules.CrowdScale(1000f, 0f));
        }

        [Fact]
        public void A_fair_fills_the_square_and_a_drought_does_nothing_to_it()
        {
            Assert.Equal(1.25f, LivingEconomyRules.EventCrowd(LivingEconomyRules.EvTradeFair));
            Assert.Equal(1.1f, LivingEconomyRules.EventCrowd(LivingEconomyRules.EvCaravanSeason));
            Assert.Equal(1f, LivingEconomyRules.EventCrowd(LivingEconomyRules.EvDrought));
            Assert.Equal(1f, LivingEconomyRules.EventCrowd(LivingEconomyRules.EvNone));
            Assert.Equal(1.5f, LivingEconomyRules.Crowd(1000000f, 1000f, LivingEconomyRules.EvTradeFair));   // 1.4 * 1.25 capped at 1.5
            Assert.Equal(0.6f, LivingEconomyRules.Crowd(1f, 1000f, LivingEconomyRules.EvNone));
        }

        [Fact]
        public void A_caravan_carries_the_load_its_specialty_names()
        {
            Assert.Equal("mule_load_c", LivingEconomyRules.LoadId(LivingEconomyRules.Grain, false, 0));
            Assert.Equal("mule_load_a", LivingEconomyRules.LoadId(LivingEconomyRules.RawMaterials, false, 1));
            Assert.Equal("mule_load_b", LivingEconomyRules.LoadId(LivingEconomyRules.Luxury, false, 2));
            Assert.Null(LivingEconomyRules.LoadId(LivingEconomyRules.General, false, 0));      // the old mix by slot
            Assert.Null(LivingEconomyRules.LoadId(LivingEconomyRules.Livestock, false, 0));
            Assert.Null(LivingEconomyRules.LoadId(-1, false, 0));                               // the mod does not know the party
            Assert.Equal("camel_saddle_a", LivingEconomyRules.LoadId(LivingEconomyRules.Grain, true, 0));
            Assert.Equal("camel_saddle_b", LivingEconomyRules.LoadId(LivingEconomyRules.Luxury, true, 1));
            Assert.Null(LivingEconomyRules.LoadId(LivingEconomyRules.General, true, 0));
        }

        [Fact]
        public void The_three_mule_loads_are_distinct_so_the_specialties_can_be_told_apart()
        {
            var ids = new System.Collections.Generic.HashSet<string>
            {
                LivingEconomyRules.LoadId(LivingEconomyRules.Grain, false, 0),
                LivingEconomyRules.LoadId(LivingEconomyRules.RawMaterials, false, 0),
                LivingEconomyRules.LoadId(LivingEconomyRules.Luxury, false, 0),
            };
            Assert.Equal(3, ids.Count);
        }
    }
}
