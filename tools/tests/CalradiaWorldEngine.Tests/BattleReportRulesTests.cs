using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.BattleReportRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-146 no battle summary (battle_summary_in_world): native's "take all" split and the captain's report.</summary>
    public class BattleReportRulesTests
    {
        [Theory]
        [InlineData(10, 4, 4)]
        [InlineData(3, 4, 3)]     // the party is nearly full: the rest go free, as when native's screen is closed
        [InlineData(0, 4, 0)]
        [InlineData(-2, 4, 0)]    // over the limit already
        [InlineData(5, 0, 0)]
        public void Take_all_takes_what_fits(int room, int want, int got) => Assert.Equal(got, Fits(room, want));

        [Theory]
        [InlineData(50, 40, 10)]
        [InlineData(50, 55, 0)]
        public void Room_left(int limit, int held, int room) => Assert.Equal(room, Room(limit, held));

        [Theory]
        [InlineData(true, false, true, true)]     // the battle summary has the encounter: as before
        [InlineData(true, false, false, true)]
        [InlineData(false, true, true, true)]     // loot_screens_take_all in the open world: no screen over the world
        [InlineData(false, true, false, false)]   // a native battle or a settlement: native's screens stay
        [InlineData(false, false, true, false)]   // the switch off: 0.2's behaviour
        public void Loot_screens_are_answered_only_where_asked(bool pending, bool takeAll, bool openWorld, bool answered) =>
            Assert.Equal(answered, TakeAll(pending, takeAll, openWorld));

        [Fact]
        public void Nothing_taken_says_nothing() => Assert.Equal("", TakenLine(0, 0, 0));

        [Fact]
        public void The_taken_line_names_each_part() =>
            Assert.Equal("42 prisoners taken; 1 freed man joins you; 7 pieces of loot into the packs.", TakenLine(42, 1, 7));

        [Fact]
        public void One_prisoner_is_singular() => Assert.Equal("1 prisoner taken.", TakenLine(1, 0, 0));

        [Fact]
        public void One_lord_is_named_with_how_to_free_them() =>
            Assert.Equal("Taken prisoner: Derthert. Talk to them or open your party to let them go.", LordsLine(new[] { "Derthert" }));

        [Fact]
        public void Several_lords_are_listed() =>
            Assert.Equal("Taken prisoner: Derthert, Morcon and Romund. Talk to any of them or open your party to let them go.",
                         LordsLine(new[] { "Derthert", "Morcon", "Romund" }));

        [Fact]
        public void No_lords_says_nothing() => Assert.Equal("", LordsLine(new string[0]));

        [Fact]
        public void Freed_heroes_are_named() => Assert.Equal("Freed and back with you: Ira and Bors.", FreedHeroesLine(new[] { "Ira", "Bors" }));

        [Fact]
        public void A_clean_win_says_no_one_was_lost() =>
            Assert.Equal("It's done, my lord. We lost no one.", Report(0, 0, 0, 0, 0));

        [Fact]
        public void The_full_report()
        {
            Assert.Equal("It's done, my lord. We lost 3 men, and 5 more are hurt. We took 11 of them. 2 men of ours were freed and ride with us. " +
                         "Their gear is in the packs, 40 pieces.", Report(3, 5, 11, 2, 40));
        }

        [Theory]
        [InlineData(1, 0, "We lost one man.")]
        [InlineData(0, 1, "No one dead; one man hurt.")]
        [InlineData(1, 1, "We lost one man, and 1 more is hurt.")]
        public void Singulars(int dead, int wounded, string tail) => Assert.EndsWith(tail, Report(dead, wounded, 0, 0, 0));

        [Fact]
        public void One_freed_man() => Assert.Contains("One man of ours was freed and rides with us.", Report(0, 0, 0, 1, 0));

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, true)]
        public void Prisoner_lines_only_with_prisoners(int n, bool want) => Assert.Equal(want, AsksAboutPrisoners(n));
    }
}
