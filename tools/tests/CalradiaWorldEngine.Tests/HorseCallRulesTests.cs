using System;
using CalradiaWorldEngine.Gameplay.Party;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-153 horse_call: the called horse's rules (Party/HorseCallRules).</summary>
    public class HorseCallRulesTests
    {
        [Fact]
        public void It_canters_far_off_trots_nearer_and_walks_at_the_last()
        {
            Assert.Equal(HorseCallRules.Canter, HorseCallRules.Pace(200));
            Assert.Equal(HorseCallRules.Trot, HorseCallRules.Pace(40));
            Assert.Equal(HorseCallRules.Walk, HorseCallRules.Pace(10));
            Assert.Equal(HorseCallRules.Walk, HorseCallRules.Pace(float.NaN));
            Assert.True(HorseCallRules.Canter > HorseCallRules.Trot && HorseCallRules.Trot > HorseCallRules.Walk);
            float last = float.MaxValue;
            for (float d = 300; d >= 0; d -= 5) { float p = HorseCallRules.Pace(d); Assert.True(p <= last); last = p; }   // (it only slows as it nears)
        }

        [Fact]
        public void It_comes_on_its_own_feet_when_it_heard_and_the_way_is_fair()
        {
            Assert.Equal(HorseCallRules.Way.OwnFeet, HorseCallRules.Choose(true, true, 100, 300, true, 140));
            Assert.Equal(HorseCallRules.Way.OwnFeet, HorseCallRules.Choose(true, false, 100, 300, true, 240));   // (2.5 x 100 + 40 = 290)
        }

        [Fact]
        public void Out_of_range_no_path_or_a_long_detour_it_comes_from_out_of_sight()
        {
            Assert.Equal(HorseCallRules.Way.OutOfSight, HorseCallRules.Choose(true, true, 500, 300, true, 520));   // (not heard)
            Assert.Equal(HorseCallRules.Way.OutOfSight, HorseCallRules.Choose(true, true, 100, 300, false, 0));    // (no path)
            Assert.Equal(HorseCallRules.Way.OutOfSight, HorseCallRules.Choose(true, true, 100, 300, true, 400));   // (a long way round)
            Assert.Equal(HorseCallRules.Way.OutOfSight, HorseCallRules.Choose(false, true, float.NaN, 300, false, 0));   // (gone: brought)
            Assert.Equal(HorseCallRules.Way.None, HorseCallRules.Choose(false, false, float.NaN, 300, false, 0));   // (no horse at all)
            Assert.Equal(HorseCallRules.Way.None, HorseCallRules.Choose(true, false, 500, 300, true, 520));
            Assert.Equal(HorseCallRules.Way.OutOfSight, HorseCallRules.Choose(true, true, 100, 300, true, float.NaN));
        }

        [Fact]
        public void Stuck_is_no_headway_over_six_seconds()
        {
            Assert.False(HorseCallRules.Stuck(50, 49.5f, 3));    // (too soon to say)
            Assert.True(HorseCallRules.Stuck(50, 49.5f, 6));
            Assert.False(HorseCallRules.Stuck(50, 40, 6));
            Assert.True(HorseCallRules.Stuck(50, 52, 7));        // (further off)
        }

        [Fact]
        public void Arrival_and_the_cooldown()
        {
            Assert.True(HorseCallRules.Arrived(2.4f));
            Assert.False(HorseCallRules.Arrived(3f));
            Assert.True(HorseCallRules.CoolingDown(10f, 8f));
            Assert.False(HorseCallRules.CoolingDown(10f, 6.9f));
        }

        [Fact]
        public void Hidden_spots_start_behind_and_stay_in_the_range()
        {
            Assert.True(HorseCallRules.HiddenSpot(0, 0, 1, out float x0, out float y0));
            Assert.Equal(0, x0, 3);
            Assert.Equal(-40, y0, 3);   // (straight behind a rider facing +y)
            float prev = 0;
            for (int i = 0; i < HorseCallRules.HiddenSpots; i++)
            {
                Assert.True(HorseCallRules.HiddenSpot(i, 0.6f, 0.8f, out float x, out float y));
                float d = (float)Math.Sqrt(x * x + y * y);
                Assert.InRange(d, 39.9f, 120.1f);
                Assert.True(d >= prev - 0.01f);   // (nearer rings first)
                prev = d;
                float ahead = x * 0.6f + y * 0.8f;
                Assert.True(ahead < 0.35f * d);   // (never ahead of the rider: behind or beside)
            }
            Assert.False(HorseCallRules.HiddenSpot(HorseCallRules.HiddenSpots, 0, 1, out _, out _));
            Assert.False(HorseCallRules.HiddenSpot(-1, 0, 1, out _, out _));
            Assert.True(HorseCallRules.HiddenSpot(0, 0, 0, out _, out float yz));   // (no facing: +y assumed)
            Assert.Equal(-40, yz, 3);
        }

        [Fact]
        public void A_positive_bearing_is_to_the_riders_right()
        {
            HorseCallRules.RightOf(0, 1, out float rx, out float ry);
            Assert.Equal(1, rx, 3);
            Assert.Equal(0, ry, 3);
            Assert.True(HorseCallRules.HiddenSpot(3, 0, 1, out float x, out _));   // (bearing +70 on the first ring)
            Assert.True(x > 0);
            Assert.True(HorseCallRules.HiddenSpot(4, 0, 1, out float xl, out _));  // (-70)
            Assert.True(xl < 0);
        }
    }
}
