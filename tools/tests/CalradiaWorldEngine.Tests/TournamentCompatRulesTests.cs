using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.TournamentCompatRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Workstream 8 (compat_tournaments): the practice numbers a mod may set, the team-tournament refusal and the herald's words.</summary>
    public class TournamentCompatRulesTests
    {
        [Fact]
        public void Native_is_six_alive_thirty_in_all_two_left_every_fourteen_seconds()
        {
            Assert.Equal(6, Native.MaxAlive);
            Assert.Equal(30, Native.Total);
            Assert.Equal(2, Native.MinAlive);
            Assert.False(Native.MinIsAtMost);   // native tests "== 2"
            Assert.Equal(14f, Native.Seconds);
            Assert.Equal(6, Native.FirstWave);
        }

        [Fact]
        public void A_mods_good_numbers_are_kept()
        {
            Practice p = Sanitise(10, 50, 3, true, 8f, 4);
            Assert.Equal(10, p.MaxAlive);
            Assert.Equal(50, p.Total);
            Assert.Equal(3, p.MinAlive);
            Assert.True(p.MinIsAtMost);
            Assert.Equal(8f, p.Seconds);
            Assert.Equal(4, p.FirstWave);
        }

        [Theory]
        [InlineData(0, 6)]        // zero alive: native's six
        [InlineData(-4, 6)]
        [InlineData(100, 24)]     // a flood is capped
        public void The_number_alive_is_made_safe(int given, int got) => Assert.Equal(got, Sanitise(given, 30, 2, false, 14f, 6).MaxAlive);

        [Theory]
        [InlineData(0, 30)]
        [InlineData(5000, 200)]
        public void The_total_is_made_safe(int given, int got) => Assert.Equal(got, Sanitise(6, given, 2, false, 14f, 1).Total);

        [Fact]
        public void The_first_wave_is_never_more_than_the_number_alive_and_the_total_never_less_than_the_wave()
        {
            Practice p = Sanitise(3, 2, 2, false, 14f, 9);
            Assert.Equal(3, p.FirstWave);
            Assert.Equal(3, p.Total);
            Assert.Equal(6, Sanitise(0, 30, 2, false, 14f, 0).FirstWave);   // native's six
            Assert.Equal(2, Sanitise(2, 30, 2, false, 14f, 0).FirstWave);   // (native's six, not more than the two alive)
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(0f)]
        [InlineData(-3f)]
        [InlineData(3600f)]
        [InlineData(float.NaN)]
        public void A_bad_spawn_interval_is_native(float given) => Assert.Equal(14f, Sanitise(6, 30, 2, false, given, 6).Seconds);

        [Fact]
        public void The_few_left_never_exceeds_the_number_alive()
        {
            Assert.Equal(2, Sanitise(2, 30, 9, true, 14f, 2).MinAlive);
            Assert.Equal(2, Sanitise(6, 30, -1, true, 14f, 6).MinAlive);   // bad: native's two
        }

        [Theory]
        [InlineData(0, 1)]       // a lone player: one opponent at a time (More Arena Events)
        [InlineData(1, 1)]
        [InlineData(4, 4)]
        [InlineData(24, 24)]
        [InlineData(60, 24)]
        public void More_Arena_Events_sends_as_many_as_stand_on_the_players_side(int side, int alive) => Assert.Equal(alive, MaeAlive(side));

        [Theory]
        [InlineData(false, 3, 6)]    // a plain practice keeps native's first wave
        [InlineData(true, 0, 1)]
        [InlineData(true, 2, 3)]
        [InlineData(true, 9, 6)]
        public void The_first_wave_of_a_training_fight(bool training, int heroes, int wave) => Assert.Equal(wave, MaeFirstWave(training, heroes));

        [Theory]
        [InlineData(0, 0)]
        [InlineData(3, 3)]
        [InlineData(9, 5)]
        [InlineData(-1, 0)]
        public void At_most_five_heroes_come_into_the_arena(int fit, int come) => Assert.Equal(come, Allies(fit));

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]    // an arena that holds teams (phase 2) would run it
        [InlineData(false, false, false)]
        public void A_team_tournament_is_refused_where_only_brackets_are_held(bool started, bool supported, bool refused) =>
            Assert.Equal(refused, RefuseTeamTournament(started, supported));

        [Theory]
        [InlineData(10.0, 10.0, 0)]
        [InlineData(9.0, 10.0, 0)]
        [InlineData(10.2, 10.0, 1)]
        [InlineData(13.0, 10.0, 3)]
        public void Days_ahead_are_whole_days_rounded_up(double start, double now, int days) => Assert.Equal(days, DaysAhead(start, now));

        [Theory]
        [InlineData(0.0, false, true, true)]
        [InlineData(2.5, false, true, false)]     // old news
        [InlineData(0.0, true, true, false)]      // cried already
        [InlineData(0.0, false, false, false)]    // no realm, no crier
        public void The_herald_cries_a_new_tournament_once(double age, bool before, bool realm, bool cries) => Assert.Equal(cries, Announces(age, before, realm));

        [Fact]
        public void The_herald_names_the_town_the_host_the_days_and_the_prize()
        {
            Assert.Equal("A grand tournament is proclaimed at Epicrotea by order of King Derthert! The lists open in 3 days, outside the walls. The prize: a silvered helm. All who can bear arms are welcome.",
                         Announcement("Epicrotea", "King Derthert", 3, "a silvered helm", true));
            Assert.Equal("A tournament is to be held at Sargot! The lists open tomorrow, outside the walls. All who can bear arms are welcome.", Announcement("Sargot", "", 1, "  ", false));
            Assert.Contains("The lists are open now", Announcement("Sargot", "X", 0, null, false));
        }
    }
}
