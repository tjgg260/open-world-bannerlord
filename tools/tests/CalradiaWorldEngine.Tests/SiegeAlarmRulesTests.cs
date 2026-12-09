using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.SiegeAlarmRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-146 Phase 1 (siege_alarm): who the walls see, what a party means to the garrison, and when the bell rings
    /// and the gates shut and open again.</summary>
    public class SiegeAlarmRulesTests
    {
        // ---- who sees whom

        [Theory]
        [InlineData(false, 0f, 2500f)]
        [InlineData(true, 0f, 800f)]
        [InlineData(false, 50f, 3000f)]     // +20 % per 50 m over the land
        [InlineData(false, 1000f, 4000f)]   // at most +60 %
        [InlineData(true, -30f, 800f)]      // a hollow is no worse than flat land
        public void Sight_by_day_night_and_height(bool night, float height, float want) =>
            Assert.Equal(want, Sight(night, height), 1);

        [Theory]
        [InlineData(2400f, false, true)]
        [InlineData(2600f, false, false)]
        [InlineData(2600f, true, true)]      // kept in mind once alarmed
        [InlineData(3300f, true, false)]     // but not past 1.3 x
        [InlineData(-1f, false, false)]      // no distance: unseen
        public void Walls_see_within_sight(float d, bool alarmed, bool want) => Assert.Equal(want, Sees(d, DaySight, alarmed));

        [Theory]
        [InlineData(4000f, 2000f, false, true)]
        [InlineData(7000f, 2000f, false, false)]   // the friend is too far from home to bring word
        [InlineData(4000f, 2000f, true, false)]    // at night the friend sees only 800 m
        [InlineData(4000f, 700f, true, true)]
        public void A_friendly_party_reports(float home, float threat, bool night, bool want) =>
            Assert.Equal(want, Reported(home, threat, night));

        // ---- what a party means

        [Theory]
        [InlineData(5, 50f, 1000f, false, Level.None)]      // a handful: nothing
        [InlineData(30, 100f, 1000f, false, Level.Watch)]   // small: the watch
        [InlineData(60, 100f, 1000f, false, Level.Alarm)]   // a host: the alarm
        [InlineData(30, 600f, 1000f, false, Level.Alarm)]   // few but strong against a weak garrison
        [InlineData(30, 100f, 0f, false, Level.Alarm)]      // no garrison at all
        [InlineData(39, 400f, 100f, true, Level.Watch)]     // bandits under 40 only set the watch
        [InlineData(40, 100f, 1000f, true, Level.Alarm)]
        public void Weigh_against_the_garrison(int men, float str, float garrison, bool bandit, Level want) =>
            Assert.Equal(want, Weigh(men, str, garrison, bandit));

        [Theory]
        [InlineData(64, true, Level.Watch)]     // corsairs off the coast: men on the walls, gates open
        [InlineData(300, false, Level.Watch)]   // a lord's fleet still at sea
        [InlineData(5, true, Level.None)]       // too few to matter, at sea or not
        public void A_host_at_sea_is_a_watch_at_most(int men, bool bandit, Level want) =>
            Assert.Equal(want, Weigh(men, 1000f, 100f, bandit, atSea: true));

        [Theory]
        [InlineData(Level.Alarm, 119, Level.Alarm, 40, true)]    // the lord's host over the deserters seen first
        [InlineData(Level.Alarm, 40, Level.Alarm, 119, false)]
        [InlineData(Level.Alarm, 40, Level.Alarm, 40, false)]    // a tie keeps the one named
        [InlineData(Level.Alarm, 40, Level.Watch, 300, true)]    // a worse level beats any number (a fleet at sea is a watch)
        [InlineData(Level.Watch, 300, Level.Alarm, 40, false)]
        [InlineData(Level.Watch, 10, Level.None, 0, true)]
        [InlineData(Level.None, 500, Level.None, 0, false)]      // nothing is never named
        public void The_town_names_the_worst_then_the_biggest(Level lvl, int men, Level worst, int worstMen, bool want) =>
            Assert.Equal(want, Outranks(lvl, men, worst, worstMen));

        [Theory]
        [InlineData(State.Alarm, State.Watch, true)]      // ships still off the coast: the alarm is over, the watch stays
        [InlineData(State.Alarm, State.Calm, true)]
        [InlineData(State.Watch, State.Calm, true)]
        [InlineData(State.Watch, State.Alarm, false)]
        [InlineData(State.Calm, State.Watch, false)]
        [InlineData(State.Alarm, State.Besieged, false)]  // the siege's now, not a stand-down
        [InlineData(State.Besieged, State.Calm, false)]
        public void What_counts_as_a_stand_down(State was, State now, bool want) => Assert.Equal(want, StoodDown(was, now));

        // ---- when the bell rings and the gates shut and open

        private static Wants Run(Track t, Level seen, double hours, float now, bool night = false, bool besieged = false, bool handsOut = false, bool gates = true) =>
            Step(t, seen, hours, now, night, besieged, handsOut, gates);

        [Fact]
        public void An_alarm_rings_three_strokes_and_mans_the_walls()
        {
            var t = new Track();
            int strokes = 0;
            for (float now = 0f; now < 60f; now += 1f) if (Run(t, Level.Alarm, 0, now).Bell) strokes++;
            Assert.Equal(BellStrokes, strokes);
            Assert.Equal(State.Alarm, t.State);
            Assert.True(Run(t, Level.Alarm, 0, 61f).Walls);
            Assert.Equal(1, t.Alarms);
        }

        [Fact]
        public void Gates_wait_for_the_field_hands_then_shut()
        {
            var t = new Track();
            Assert.False(Run(t, Level.Alarm, 0, 100f, handsOut: true).ShutGates);
            Assert.False(Run(t, Level.Alarm, 0, 120f, handsOut: true).ShutGates);
            Assert.True(Run(t, Level.Alarm, 0, 125f, handsOut: false).ShutGates);   // the last one in
            Assert.True(t.GatesShut);
            Assert.False(Run(t, Level.Alarm, 0, 130f).ShutGates);                   // once
        }

        [Fact]
        public void Gates_shut_after_the_grace_with_hands_still_out()
        {
            var t = new Track();
            Run(t, Level.Alarm, 0, 100f, handsOut: true);
            Assert.False(Run(t, Level.Alarm, 0, 100f + GateGrace - 1f, handsOut: true).ShutGates);
            Assert.True(Run(t, Level.Alarm, 0, 100f + GateGrace, handsOut: true).ShutGates);
        }

        [Fact]
        public void A_watch_mans_the_walls_but_keeps_the_gates_open()
        {
            var t = new Track();
            Wants w = Run(t, Level.Watch, 0, 100f);
            Assert.Equal(State.Watch, t.State);
            Assert.True(w.Walls);
            Assert.False(w.HandsIn);
            Assert.False(w.ShutGates || w.Bell);
        }

        [Fact]
        public void Stands_down_two_game_hours_after_the_threat_and_opens_by_day()
        {
            var t = new Track();
            Run(t, Level.Alarm, 10.0, 0f);
            Run(t, Level.Alarm, 10.0, 50f);
            Assert.True(t.GatesShut);
            Run(t, Level.None, 10.5, 100f);
            Assert.Equal(State.Alarm, t.State);                         // 0 h clear
            Run(t, Level.None, 11.9, 200f);
            Assert.Equal(State.Alarm, t.State);                         // 1.4 h clear
            Wants w = Run(t, Level.None, 12.6, 300f);                   // 2.1 h clear
            Assert.Equal(State.Calm, t.State);
            Assert.True(w.OpenGates);
            Assert.False(t.GatesShut);
        }

        [Fact]
        public void A_threat_seen_again_resets_the_stand_down_clock()
        {
            var t = new Track();
            Run(t, Level.Alarm, 10.0, 0f);
            Run(t, Level.None, 11.5, 100f);
            Run(t, Level.Alarm, 11.8, 200f);
            Run(t, Level.None, 12.6, 300f);
            Assert.Equal(State.Alarm, t.State);                         // the clock began again at 12.6
            Run(t, Level.None, 14.7, 400f);
            Assert.Equal(State.Calm, t.State);
            Assert.Equal(1, t.Alarms);                                  // one alarm, never two bells
        }

        [Fact]
        public void Standing_down_at_night_keeps_the_gates_shut_till_day()
        {
            var t = new Track();
            Run(t, Level.Alarm, 20.0, 0f);
            Run(t, Level.Alarm, 20.0, 50f);
            Run(t, Level.None, 23.0, 100f, night: true);
            Wants w = Run(t, Level.None, 25.1, 200f, night: true);
            Assert.Equal(State.Calm, t.State);
            Assert.False(w.OpenGates);
            Assert.True(t.GatesShut);
            Assert.True(Run(t, Level.None, 30.0, 300f, night: false).OpenGates);
        }

        [Fact]
        public void Gates_never_swing_twice_within_the_cooldown()
        {
            var t = new Track();
            Run(t, Level.Alarm, 0.0, 0f, handsOut: true);
            Assert.True(Run(t, Level.Alarm, 0.0, 50f, handsOut: true).ShutGates);
            // A short-lived threat gone and the clock run out at once (a big jump of game time): no opening within 30 s.
            Assert.False(Run(t, Level.None, 0.1, 60f).OpenGates);
            Assert.False(Run(t, Level.None, 3.0, 70f).OpenGates);
            Assert.Equal(State.Calm, t.State);
            Assert.True(Run(t, Level.None, 3.0, 80f).OpenGates);
        }

        [Fact]
        public void A_siege_takes_the_gates_and_the_alarm_lets_go()
        {
            var t = new Track();
            Run(t, Level.Alarm, 0.0, 0f);
            Run(t, Level.Alarm, 0.0, 50f);
            Wants w = Run(t, Level.Alarm, 1.0, 60f, besieged: true);
            Assert.Equal(State.Besieged, t.State);
            Assert.False(t.GatesShut);                                  // the siege's now: the alarm will not open them
            Assert.False(w.OpenGates || w.ShutGates || w.Walls || w.Bell);
            Run(t, Level.None, 30.0, 500f);                             // the siege over and no one in sight
            Assert.Equal(State.Calm, t.State);
        }

        [Fact]
        public void A_settlement_without_gates_still_rings_and_mans()
        {
            var t = new Track();
            Wants w = Run(t, Level.Alarm, 0.0, 0f, gates: false);
            Assert.True(w.Bell && w.Walls && w.HandsIn);
            Assert.False(Run(t, Level.Alarm, 0.0, 100f, gates: false).ShutGates);
        }

        [Fact]
        public void A_watch_turning_to_an_alarm_rings()
        {
            var t = new Track();
            Run(t, Level.Watch, 0.0, 0f);
            Assert.True(Run(t, Level.Alarm, 0.0, 10f).Bell);
            Assert.Equal(State.Alarm, t.State);
            // and an alarm whose host goes, leaving a band in sight, falls back to the watch
            Run(t, Level.Watch, 0.5, 20f);
            Run(t, Level.Watch, 2.6, 30f);
            Assert.Equal(State.Watch, t.State);
        }
    }
}
