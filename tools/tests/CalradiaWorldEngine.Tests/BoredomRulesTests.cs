using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Tests;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-152 the boredom count (BRIEF_R147_ALIVE.md): the gaps between the interesting things met on the R1 ride, the crest
    /// finder and the sight line. Gameplay/Tests/BoredomRules.cs, no game types.
    /// </summary>
    public class BoredomRulesTests
    {
        [Fact]
        public void Gaps_run_from_the_start_through_each_event_to_the_end()
        {
            var g = BoredomRules.Gaps(new List<float> { 30f, 50f, 200f }, 0f, 300f);
            Assert.Equal(4, g.Gaps.Count);
            Assert.Equal(new[] { 30f, 20f, 150f, 100f }, g.Gaps.ConvertAll(x => x.Seconds));
            Assert.Equal(new[] { 0f, 30f, 50f, 200f }, g.Gaps.ConvertAll(x => x.Start));
            Assert.Equal(new[] { -1, 0, 1, 2 }, g.Gaps.ConvertAll(x => x.After));
            Assert.Equal(150f, g.Longest);
            Assert.Equal(2, g.Over);                       // 150 and 100 are over 90
            Assert.Equal(250f / 300f, g.OverShare, 4);
            Assert.Equal(300f, g.Ride);
        }

        [Fact]
        public void Gaps_sort_the_events_and_keep_their_own_index()
        {
            var g = BoredomRules.Gaps(new List<float> { 200f, 30f }, 0f, 210f);
            Assert.Equal(new[] { 30f, 170f, 10f }, g.Gaps.ConvertAll(x => x.Seconds));
            Assert.Equal(new[] { -1, 1, 0 }, g.Gaps.ConvertAll(x => x.After));
        }

        [Fact]
        public void A_gap_of_exactly_the_bar_is_not_over_it()
        {
            var g = BoredomRules.Gaps(new List<float> { 90f }, 0f, 180f);
            Assert.Equal(0, g.Over);
            Assert.Equal(0f, g.OverShare);
        }

        [Fact]
        public void No_events_is_one_gap_the_length_of_the_ride()
        {
            var g = BoredomRules.Gaps(new List<float>(), 20f, 620f);
            Assert.Single(g.Gaps);
            Assert.Equal(600f, g.Longest);
            Assert.Equal(600f, g.P90);
            Assert.Equal(1f, g.OverShare);
        }

        [Fact]
        public void Events_outside_the_ride_are_clamped_to_it()
        {
            var g = BoredomRules.Gaps(new List<float> { -5f, 400f }, 0f, 100f);
            Assert.Equal(new[] { 0f, 100f, 0f }, g.Gaps.ConvertAll(x => x.Seconds));
        }

        [Fact]
        public void A_party_man_or_a_soldier_by_trade_is_a_soldier_and_a_villager_is_not()
        {
            Assert.True(BoredomRules.IsSoldier("Soldier", false));
            Assert.True(BoredomRules.IsSoldier("Bandit", false));
            Assert.True(BoredomRules.IsSoldier("Villager", true));   // a villager-born recruit in a lord's party
            Assert.False(BoredomRules.IsSoldier("Villager", false));
            Assert.False(BoredomRules.IsSoldier("Townsfolk", false));
            Assert.False(BoredomRules.IsSoldier("RuralNotable", false));
            Assert.False(BoredomRules.IsSoldier("", false));
        }

        [Fact]
        public void Civilian_gaps_leave_the_soldiers_out()
        {
            var t = new List<float> { 10f, 50f, 120f, 200f };
            var k = new List<string> { "person", "soldier", "soldier", "sight" };
            List<float> c = BoredomRules.TimesWithout(t, k, "soldier");
            Assert.Equal(new List<float> { 10f, 200f }, c);
            Assert.Equal(190f, BoredomRules.Gaps(c, 0f, 300f).Longest, 3);
        }

        [Fact]
        public void P90_is_the_nearest_rank()
        {
            // ten gaps of 10..100 s: the 9th smallest is 90
            var times = new List<float>();
            float t = 0f;
            for (int i = 1; i <= 9; i++) { t += i * 10f; times.Add(t); }
            var g = BoredomRules.Gaps(times, 0f, t + 100f);
            Assert.Equal(10, g.Gaps.Count);
            Assert.Equal(90f, g.P90);
            Assert.Equal(100f, g.Longest);
            Assert.Equal(1, g.Over);
        }

        [Fact]
        public void A_crest_is_a_climb_of_8_m_then_a_fall_of_3_m_and_fires_once()
        {
            var c = new BoredomRules.Crests();
            var fired = new List<int>();
            float[] h = { 100, 102, 105, 108, 109, 108, 106, 104, 100, 95 };
            for (int i = 0; i < h.Length; i++) if (c.Feed(h[i])) fired.Add(i);
            Assert.Equal(new[] { 6 }, fired);   // the top is 109; 106 is the first 3 m below it
        }

        [Fact]
        public void A_small_bump_is_no_crest()
        {
            var c = new BoredomRules.Crests();
            float[] h = { 100, 103, 106, 103, 101, 104, 107, 104, 100 };
            foreach (float x in h) Assert.False(c.Feed(x));
        }

        [Fact]
        public void Two_hills_are_two_crests()
        {
            var c = new BoredomRules.Crests();
            int n = 0;
            float[] h = { 50, 60, 56, 52, 50, 55, 61, 65, 61, 58 };
            foreach (float x in h) if (c.Feed(x)) n++;
            Assert.Equal(2, n);
        }

        [Fact]
        public void A_long_descent_then_a_climb_counts_the_climb_from_the_bottom()
        {
            var c = new BoredomRules.Crests();
            int n = 0;
            float[] h = { 100, 90, 80, 70, 74, 78, 79, 75 };   // 70 -> 79 is 9 m up, then 4 m down
            foreach (float x in h) if (c.Feed(x)) n++;
            Assert.Equal(1, n);
        }

        [Fact]
        public void Sight_is_blocked_by_ground_over_the_line()
        {
            Assert.True(BoredomRules.InSight(10f, 10f, new List<float> { 0f, 5f, 9.4f, 3f }));
            Assert.False(BoredomRules.InSight(10f, 10f, new List<float> { 0f, 5f, 10.6f, 3f }));
        }

        [Fact]
        public void Sight_follows_the_slope_of_the_line()
        {
            // eye 0, target 30, three samples at 1/4, 2/4, 3/4: the line is at 7.5, 15, 22.5
            Assert.True(BoredomRules.InSight(0f, 30f, new List<float> { 7.9f, 15.4f, 22.9f }));
            Assert.False(BoredomRules.InSight(0f, 30f, new List<float> { 0f, 15.6f, 0f }));
        }

        [Fact]
        public void The_idle_share_sums_people_over_samples()
        {
            var t = new BoredomRules.Tally();
            Assert.Equal(0f, t.Share);
            t.Add(4, 1);
            t.Add(0, 0);
            t.Add(6, 5);
            Assert.Equal(3, t.Samples);
            Assert.Equal(10, t.Seen);
            Assert.Equal(6, t.Idle);
            Assert.Equal(0.6f, t.Share, 4);
        }

        [Fact]
        public void The_idle_count_never_exceeds_those_seen()
        {
            var t = new BoredomRules.Tally();
            t.Add(2, 5);
            t.Add(-1, 3);
            Assert.Equal(2, t.Seen);
            Assert.Equal(2, t.Idle);
            Assert.Equal(1f, t.Share);
        }
    }
}
