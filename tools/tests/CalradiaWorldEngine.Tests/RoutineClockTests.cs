using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Routines;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>RoutineClock (compiled here unchanged): the settlements' day -- its parts, the guard shifts at 06, 14 and 22, and
    /// the events fired as the clock moves (forwards, over midnight; a test's jump back fires nothing).</summary>
    [Collection("RoutineClock")]   // process-wide clock state
    public class RoutineClockTests
    {
        [Theory]
        [InlineData(3f, true, DayPhase.Night)]
        [InlineData(12f, true, DayPhase.Night)]      // dark wins over the hour (an eclipse-dark sky, a forced dark)
        [InlineData(5f, false, DayPhase.Dawn)]
        [InlineData(7.99f, false, DayPhase.Dawn)]
        [InlineData(8f, false, DayPhase.Morning)]
        [InlineData(11.99f, false, DayPhase.Morning)]
        [InlineData(12f, false, DayPhase.Afternoon)]
        [InlineData(17.99f, false, DayPhase.Afternoon)]
        [InlineData(18f, false, DayPhase.Evening)]
        [InlineData(21f, false, DayPhase.Evening)]   // a summer evening, still light
        public void The_part_of_the_day(float hour, bool dark, DayPhase want)
        {
            Assert.Equal(want, RoutineClock.PhaseOf(hour, dark));
        }

        [Theory]
        [InlineData(5.9f, 6.1f, 6f, true)]
        [InlineData(5.9f, 6f, 6f, true)]      // landing on the mark crosses it
        [InlineData(6f, 6.5f, 6f, false)]     // leaving the mark does not (it was crossed on the way in)
        [InlineData(5f, 5.5f, 6f, false)]
        [InlineData(23.5f, 0.5f, 22f, false)]
        [InlineData(21.9f, 22.1f, 22f, true)]
        [InlineData(23.9f, 0.1f, 0f, true)]   // over midnight
        [InlineData(23.9f, 6.1f, 6f, true)]   // a long step (a rest), still forwards
        [InlineData(10f, 9f, 6f, false)]     // a jump back: 23 h forward reads as a jump, crosses nothing
        [InlineData(-1f, 7f, 6f, false)]     // the clock not known yet
        [InlineData(7f, 7f, 6f, false)]      // no move
        [InlineData(5f, 17.5f, 6f, false)]   // over 12 h at once: a jump, not a step
        public void Crossed(float from, float to, float mark, bool want)
        {
            Assert.Equal(want, RoutineClock.Crossed(from, to, mark));
        }

        /// <summary>A whole day in one-minute ticks: three shifts, each once, in order; the phases in order; dark twice.</summary>
        [Fact]
        public void A_day_fires_each_event_once_in_order()
        {
            var shifts = new List<int>();
            var phases = new List<DayPhase>();
            var dark = new List<bool>();
            void OnShift(int h) => shifts.Add(h);
            void OnPhase(DayPhase a, DayPhase b) => phases.Add(b);
            void OnDark(bool d) => dark.Add(d);
            RoutineClock.ShiftChange += OnShift;
            RoutineClock.PhaseChanged += OnPhase;
            RoutineClock.DarkChanged += OnDark;
            try
            {
                RoutineClock.Reset();
                for (int minute = 0; minute <= 24 * 60; minute++)
                {
                    float h = (minute / 60f) % 24f;
                    CampaignTicker.Hour = h;
                    WorldClock.StubDark = h < 5.5f || h >= 20.5f;   // a spring night
                    RoutineClock.Update();
                }
            }
            finally
            {
                RoutineClock.ShiftChange -= OnShift;
                RoutineClock.PhaseChanged -= OnPhase;
                RoutineClock.DarkChanged -= OnDark;
                RoutineClock.Reset();
            }
            Assert.Equal(new[] { 6, 14, 22 }, shifts);
            Assert.Equal(new[] { DayPhase.Dawn, DayPhase.Morning, DayPhase.Afternoon, DayPhase.Evening, DayPhase.Night }, phases);
            Assert.Equal(new[] { false, true }, dark);
        }

        [Fact]
        public void The_first_reading_fires_nothing()
        {
            int fired = 0;
            void OnShift(int h) => fired++;
            void OnPhase(DayPhase a, DayPhase b) => fired++;
            RoutineClock.ShiftChange += OnShift;
            RoutineClock.PhaseChanged += OnPhase;
            try
            {
                RoutineClock.Reset();
                CampaignTicker.Hour = 14.5f; WorldClock.StubDark = false;
                RoutineClock.Update();
                Assert.Equal(0, fired);
                Assert.True(RoutineClock.Known);
                Assert.Equal(DayPhase.Afternoon, RoutineClock.Phase);
                // a mission ends and the next starts far later: Reset, so no stale shifts fire
                RoutineClock.Reset();
                CampaignTicker.Hour = 23f; WorldClock.StubDark = true;
                RoutineClock.Update();
                Assert.Equal(0, fired);
            }
            finally
            {
                RoutineClock.ShiftChange -= OnShift;
                RoutineClock.PhaseChanged -= OnPhase;
                RoutineClock.Reset();
            }
        }
    }
}
