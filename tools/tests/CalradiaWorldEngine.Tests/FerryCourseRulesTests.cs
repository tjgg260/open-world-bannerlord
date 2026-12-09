using System.Collections.Generic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Naval.FerryCourseRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The ferry's own course (Gameplay/Naval/FerryCourseRules.cs, compiled here unchanged; Ferry.Carry calls it): when the
    /// party in ferry state makes no way (the 0.1.2 release run: 174 campaign hours at the departure port), the ferry carries
    /// it along native's sea path at native's pace, so the crossing ends at the target's port.
    /// </summary>
    public class FerryCourseRulesTests
    {
        [Fact]
        public void The_release_runs_crossing_is_stuck()
        {
            // 174 h, not a hair of way.
            Assert.True(Stuck(174f, 0f, 4f));
            // Two hours in, still at the port.
            Assert.True(Stuck(WatchHours, 0.01f, 4f));
        }

        [Fact]
        public void A_crossing_making_way_is_left_to_native()
        {
            // Native at 4 an hour: ~6.7 map units in two hours; half of that is plainly moving.
            Assert.False(Stuck(WatchHours, 3.3f, 4f));
            // Slow but moving (a quarter of native's pace) is still native's crossing.
            Assert.False(Stuck(WatchHours, 0.25f * Distance(WatchHours, 4f), 4f));
        }

        [Fact]
        public void Not_judged_before_the_watch_is_up()
        {
            Assert.False(Stuck(WatchHours - 0.01f, 0f, 4f));
            Assert.False(Stuck(0f, 0f, 4f));
        }

        [Fact]
        public void A_party_with_no_usable_speed_crosses_at_war_sails_shipless_pace()
        {
            Assert.Equal(FallbackSpeed, Speed(0f));
            Assert.Equal(FallbackSpeed, Speed(float.NaN));
            Assert.Equal(FallbackSpeed, Speed(float.PositiveInfinity));
            Assert.Equal(MaxSpeed, Speed(25f));
            Assert.Equal(5.5f, Speed(5.5f));
            // A stalled party whose speed reads 0 is still judged by a real pace (else 0 moved < 0 expected: never stuck).
            Assert.True(Stuck(WatchHours, 0f, 0f));
        }

        [Fact]
        public void Distance_is_natives_speed_times_tick_units()
        {
            // Native moves Speed x dt, and one dt unit is 1.2 campaign hours: 6 h at 4 = 20 map units.
            Assert.Equal(20f, Distance(6f, 4f), 3);
            Assert.Equal(0f, Distance(0f, 4f));
            Assert.Equal(0f, Distance(-1f, 4f));
        }

        [Fact]
        public void A_course_follows_the_sea_path_and_ends_at_the_port()
        {
            // Around a headland: (0,0) -> (10,0) -> (10,10) -> port (20,10). Length 30.
            var c = new Course(0f, 0f, new List<float> { 10f, 0f, 10f, 10f }, 20f, 10f);
            Assert.Equal(4, c.Points);
            Assert.Equal(30f, c.Length, 3);
            Assert.False(c.Advance(5f, out float x, out float y));
            Assert.Equal(5f, x, 3); Assert.Equal(0f, y, 3);
            Assert.False(c.Advance(10f, out x, out y));   // round the corner
            Assert.Equal(10f, x, 3); Assert.Equal(5f, y, 3);
            Assert.True(c.Advance(100f, out x, out y));   // never past the port
            Assert.Equal(20f, x, 3); Assert.Equal(10f, y, 3);
            Assert.True(c.Ended);
            Assert.Equal(c.Length, c.Along, 3);
        }

        [Fact]
        public void No_sea_path_leaves_the_party_to_native()
        {
            // A line across the map could cross land (coordinator-3, 11-30): no path found, or an empty one, is no carry.
            Assert.False(CanCarry(false, 0));
            Assert.False(CanCarry(false, 7));
            Assert.False(CanCarry(true, 0));
            Assert.True(CanCarry(true, 3));
        }

        [Fact]
        public void A_course_with_no_points_between_is_one_leg()
        {
            var c = new Course(0f, 0f, null, 3f, 4f);
            Assert.Equal(5f, c.Length, 3);
            c.Advance(2.5f, out float x, out float y);
            Assert.Equal(1.5f, x, 3); Assert.Equal(2f, y, 3);
        }

        [Fact]
        public void Repeated_points_and_a_path_ending_at_the_port_add_nothing()
        {
            // Native's path repeats the party's own point and ends on the port: no zero-length legs, same length.
            var c = new Course(0f, 0f, new List<float> { 0f, 0f, 6f, 0f, 6f, 8f }, 6f, 8f);
            Assert.Equal(3, c.Points);
            Assert.Equal(14f, c.Length, 3);
            c.Advance(7f, out float x, out float y);
            Assert.Equal(6f, x, 3); Assert.Equal(1f, y, 3);
        }

        [Fact]
        public void Already_at_the_port_ends_at_once()
        {
            var c = new Course(2f, 2f, null, 2f, 2f);
            Assert.Equal(0f, c.Length);
            Assert.True(c.Advance(0f, out float x, out float y));
            Assert.Equal(2f, x); Assert.Equal(2f, y);
        }

        [Fact]
        public void A_whole_crossing_lands_in_natives_time()
        {
            // A straight course 39 map units long at 4 an hour: 11.7 h by native's
            // reckoning, landed on the 12th hourly step and not before.
            var c = new Course(0f, 0f, null, 39f, 0f);
            int steps = 0;
            bool ended = false;
            while (!ended && steps < 100) { ended = c.Advance(Distance(1f, 4f), out _, out _); steps++; }
            Assert.Equal(12, steps);
        }
    }
}
