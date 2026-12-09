using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-137 the chopping block (alive_woodchop): blows, bundles, pay, camp morale, the rest, and the village spot rules.</summary>
    public class WoodChopRulesTests
    {
        // ---- a blow is the clip passing its hit point ----

        [Fact]
        public void A_blow_lands_when_the_clip_passes_the_hit_point()
        {
            Assert.True(WoodChopRules.BlowCrossed(0.50f, 0.56f, 0.55f));
            Assert.True(WoodChopRules.BlowCrossed(0.50f, 0.55f, 0.55f));
            Assert.False(WoodChopRules.BlowCrossed(0.55f, 0.60f, 0.55f));   // already past: no second blow
            Assert.False(WoodChopRules.BlowCrossed(0.10f, 0.40f, 0.55f));
        }

        [Fact]
        public void A_loop_that_wraps_counts_its_blow_once()
        {
            Assert.True(WoodChopRules.BlowCrossed(0.90f, 0.60f, 0.55f));    // wrapped and passed the hit in the new loop
            Assert.True(WoodChopRules.BlowCrossed(0.40f, 0.10f, 0.55f));    // passed the hit before the wrap
            Assert.False(WoodChopRules.BlowCrossed(0.90f, 0.10f, 0.55f));   // wrapped, the hit not reached yet
        }

        [Fact]
        public void The_first_reading_never_lands_a_free_blow()
        {
            Assert.False(WoodChopRules.BlowCrossed(-1f, 0.80f, 0.55f));
            Assert.False(WoodChopRules.BlowCrossed(0.5f, -1f, 0.55f));
        }

        [Fact]
        public void A_whole_loop_sampled_at_30_fps_gives_one_blow_a_loop()
        {
            int blows = 0;
            float prev = -1f;
            for (int frame = 0; frame < 300; frame++)   // ten 1-second loops
            {
                float p = (frame % 30) / 30f;
                if (WoodChopRules.BlowCrossed(prev, p, WoodChopRules.HitAtDefault)) blows++;
                prev = p;
            }
            Assert.Equal(10, blows);
        }

        // ---- bundles and the spent arms ----

        [Fact]
        public void Ten_blows_make_a_bundle()
        {
            var s = new ChopSession();
            for (int i = 1; i < WoodChopRules.BlowsPerBundle; i++) Assert.False(s.Blow());
            Assert.True(s.Blow());
            Assert.Equal(1, s.Bundles);
            Assert.Equal(WoodChopRules.BlowsPerBundle, s.Blows);
        }

        [Fact]
        public void Six_bundles_spend_the_arms_and_further_blows_count_nothing()
        {
            var s = new ChopSession();
            int bundles = 0;
            for (int i = 0; i < 200; i++) if (s.Blow()) bundles++;
            Assert.Equal(WoodChopRules.SessionCap, bundles);
            Assert.True(s.Spent);
            Assert.Equal(WoodChopRules.SessionCap * WoodChopRules.BlowsPerBundle, s.Blows);
        }

        [Fact]
        public void A_spent_player_rests_two_hours()
        {
            var l = new ChopLedger();
            Assert.True(l.Rested(100.0));
            l.Spend(100.0);
            Assert.False(l.Rested(101.9));
            Assert.True(l.Rested(102.0));
        }

        // ---- what a bundle yields ----

        [Theory]
        [InlineData(0f, 2)]
        [InlineData(250f, 2)]
        [InlineData(400f, 3)]
        [InlineData(900f, 4)]
        [InlineData(1200f, 5)]
        [InlineData(5000f, 5)]
        [InlineData(-3f, 2)]
        [InlineData(float.NaN, 2)]
        public void A_village_pays_two_to_five_denars_by_its_hearths(float hearth, int pay)
        {
            Assert.Equal(pay, WoodChopRules.Pay(hearth));
        }

        [Fact]
        public void A_village_pays_for_four_bundles_a_day_then_nothing_till_the_next_day()
        {
            var l = new ChopLedger();
            int sum = 0;
            for (int i = 0; i < 6; i++) sum += l.PayFor("village_v1", 10, 900f);
            Assert.Equal(WoodChopRules.VillagePaysPerDay * 4, sum);
            Assert.Equal(0, l.PayFor("village_v1", 10, 900f));
            Assert.Equal(4, l.PayFor("village_v1", 11, 900f));       // a new day
            Assert.Equal(2, l.PayFor("village_v2", 10, 0f));         // another village pays on its own
        }

        [Fact]
        public void Past_the_villages_fill_the_wood_is_carried_for_the_camp_six_at_most()
        {
            var l = new ChopLedger();
            var got = new List<(int, bool)>();
            for (int i = 0; i < 12; i++) got.Add(l.Bundle("village_v1", 10, 0f));
            for (int i = 0; i < 4; i++) Assert.Equal((2, false), got[i]);                  // paid
            for (int i = 4; i < 10; i++) Assert.Equal((0, true), got[i]);                  // carried
            for (int i = 10; i < 12; i++) Assert.Equal((0, false), got[i]);                // packs full: left on the heap
            Assert.Equal(WoodChopRules.MaxCarried, l.Carried);
        }

        [Fact]
        public void The_next_camp_burns_the_carried_wood_one_morale_a_bundle_three_at_most()
        {
            var l = new ChopLedger();
            Assert.Equal((0, 0), l.Burn());                                                // nothing carried, nothing happens
            for (int i = 0; i < 6; i++) l.Bundle("v", 1, 0f);                              // 4 paid, 2 carried
            Assert.Equal((2, 2), l.Burn());
            Assert.Equal(0, l.Carried);
            for (int i = 0; i < 10; i++) l.Bundle("v", 2, 0f);                             // 4 paid, 6 carried
            Assert.Equal((6, 3), l.Burn());
            Assert.Equal(0, WoodChopRules.CampMorale(-2));
        }

        [Fact]
        public void The_words_say_what_became_of_the_bundle()
        {
            Assert.Contains("3 denars", WoodChopRules.BundleWords(3, false, 0));
            Assert.Contains("2 carried", WoodChopRules.BundleWords(0, true, 2));
            Assert.Contains("leave the bundle", WoodChopRules.BundleWords(0, false, 6));
            Assert.Contains("glad", WoodChopRules.CampWords(3, 2));
            Assert.Equal("", WoodChopRules.CampWords(0, 0));
        }

        // ---- where a village's block stands ----

        [Fact]
        public void A_spot_must_be_level_dry_bare_and_in_the_ring()
        {
            Assert.True(WoodChopRules.SpotQualifies(4f, 0.05f, false, 30f));
            Assert.False(WoodChopRules.SpotQualifies(14f, 0.05f, false, 30f));   // steep
            Assert.False(WoodChopRules.SpotQualifies(4f, 2.5f, false, 30f));     // a roof or a fence there
            Assert.False(WoodChopRules.SpotQualifies(4f, 0.05f, true, 30f));     // wet
            Assert.False(WoodChopRules.SpotQualifies(4f, 0.05f, false, 10f));    // in the middle of the village
            Assert.False(WoodChopRules.SpotQualifies(4f, 0.05f, false, 80f));    // out in the fields
            Assert.False(WoodChopRules.GroundClear(float.NaN, 0f, false));
        }

        [Fact]
        public void A_village_tries_the_same_spots_in_the_same_order_every_time()
        {
            for (int i = 0; i < WoodChopRules.SpotAttempts; i++)
                Assert.Equal(WoodChopRules.Candidate("village_ES1_1", i), WoodChopRules.Candidate("village_ES1_1", i));
            Assert.NotEqual(WoodChopRules.Candidate("village_ES1_1", 0), WoodChopRules.Candidate("village_ES1_2", 0));
            Assert.Equal(2166136261u, WoodChopRules.Hash(""));   // FNV-1a's offset basis: stable on every runtime
        }

        [Fact]
        public void Every_candidate_lies_in_the_ring_and_the_tries_spread_round_it()
        {
            var quarters = new HashSet<int>();
            for (int i = 0; i < WoodChopRules.SpotAttempts; i++)
            {
                (float a, float r) = WoodChopRules.Candidate("village_x", i);
                Assert.True(WoodChopRules.InRing(r), $"try {i}: radius {r}");
                Assert.InRange(a, 0f, 2f * (float)System.Math.PI);
                quarters.Add((int)(a / (System.Math.PI / 2)));
            }
            Assert.Equal(4, quarters.Count);
        }

        [Fact]
        public void The_log_and_heap_stand_where_native_puts_them_by_a_lumberjack()
        {
            // SandBoxCore's 47 sp_npc_villager_lumberjack points (read 11-29): the log 0.9-1.5 m ahead, a heap about 2 m out.
            Assert.InRange(WoodChopRules.BlockAhead, 0.9f, 1.5f);
            Assert.InRange(WoodChopRules.HeapAhead, 1.5f, 2.5f);
            Assert.True(WoodChopRules.KeepMetres > WoodChopRules.ApproachMetres);   // no flicker at the edge
        }
    }
}
