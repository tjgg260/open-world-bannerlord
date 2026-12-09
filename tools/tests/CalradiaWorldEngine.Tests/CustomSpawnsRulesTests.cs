using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_customspawns: Custom Spawns' night stepped one party a frame, its sites capped near the player (CustomSpawnsRules).</summary>
    public class CustomSpawnsRulesTests
    {
        [Fact]
        public void The_switches_are_off_in_the_profile()
        {
            Assert.True(BattleSettings.CompatCustomSpawns);   // 0.2: ships on (D165 pair)
            Assert.True(BattleSettings.PartyInsideBuiltLand);   // 0.2 fold: ships on
            Assert.Equal(6, BattleSettings.CompatCustomSpawnsNearMax);
        }

        [Fact]
        public void A_night_steps_every_roll_of_every_entry_in_order()
        {
            var night = new CustomSpawnsRules.Night(new[] { 2, 0, 1 });
            var got = new System.Collections.Generic.List<(int, int)>();
            while (night.Next(out int e, out int r)) got.Add((e, r));
            Assert.Equal(new[] { (0, 0), (0, 1), (2, 0) }, got);
            Assert.True(night.Done);
            Assert.Equal(3, night.Steps);
        }

        [Fact]
        public void A_spawn_with_escorts_takes_one_step_for_each_escort_before_the_next_roll()
        {
            var night = new CustomSpawnsRules.Night(new[] { 1, 1 });
            Assert.True(night.Next(out int e, out _));
            Assert.Equal(0, e);
            night.Spawned(2);
            Assert.False(night.Done);
            Assert.True(night.Next(out e, out _)); Assert.Equal(-1, e);   // escort
            Assert.True(night.Next(out e, out _)); Assert.Equal(-1, e);   // escort
            Assert.True(night.Next(out e, out _)); Assert.Equal(1, e);
            Assert.False(night.Next(out _, out _));
        }

        [Fact]
        public void An_entry_ended_early_skips_its_other_rolls_as_the_original_breaks()
        {
            var night = new CustomSpawnsRules.Night(new[] { 3, 1 });
            Assert.True(night.Next(out int e, out _)); Assert.Equal(0, e);
            night.EndEntry();
            Assert.True(night.Next(out e, out _)); Assert.Equal(1, e);
            Assert.False(night.Next(out _, out _));
            Assert.Equal(2, night.Steps);
        }

        [Fact]
        public void An_empty_night_is_done_at_once()
        {
            var night = new CustomSpawnsRules.Night(new int[0]);
            Assert.True(night.Done);
            Assert.False(night.Next(out _, out _));
            Assert.True(new CustomSpawnsRules.Night(null).Done);
        }

        [Theory]
        [InlineData(500f, 5, 6, true)]
        [InlineData(500f, 6, 6, false)]     // the cap reached: no new band within 3 km
        [InlineData(2999f, 9, 6, false)]
        [InlineData(3000f, 9, 6, true)]     // far sites always
        [InlineData(100f, 0, 0, false)]     // cap 0: never near the player
        public void A_site_near_the_player_is_refused_at_the_cap(float metres, int near, int max, bool allowed) =>
            Assert.Equal(allowed, CustomSpawnsRules.SiteAllowed(metres, near, max));

        [Theory]
        [InlineData(false, 0.10f, 0.02f, 6f, true)]   // 0.10 < 0.12: their multiplier 6 kept
        [InlineData(false, 0.13f, 0.02f, 6f, false)]
        [InlineData(true, 0.99f, 0.0f, 1f, true)]     // all-spawn mode
        public void The_roll_is_theirs(bool all, float roll, float chance, float mult, bool spawns) =>
            Assert.Equal(spawns, CustomSpawnsRules.RollSpawns(all, roll, chance, mult));

        [Theory]
        [InlineData(18, 18, false)]   // theirs is ">": one over the maximum still spawns
        [InlineData(19, 18, true)]
        public void The_cap_on_the_map_is_theirs_off_by_one_included(int onMap, int max, bool over) =>
            Assert.Equal(over, CustomSpawnsRules.OverCap(onMap, max));

        [Theory]
        [InlineData(0, 0.0, true)]
        [InlineData(0, 0.5, false)]
        [InlineData(3, 3.0, true)]
        [InlineData(3, 3.1, false)]
        public void The_day_minimum_is_theirs(int minDays, double elapsed, bool early) =>
            Assert.Equal(early, CustomSpawnsRules.TooEarly(minDays, elapsed));

        [Theory]
        [InlineData(500f, 500f, true)]
        [InlineData(50f, 500f, false)]     // inside the 100 m margin
        [InlineData(500f, 1950f, false)]
        [InlineData(-10f, 500f, false)]    // beyond the window
        public void A_party_is_shown_only_inside_the_built_land(float x, float y, bool inside) =>
            Assert.Equal(inside, CustomSpawnsRules.InsideBuilt(x, y, 0f, 0f, 2000f, 2000f, 100f));

        [Fact]
        public void A_scene_smaller_than_its_margins_has_no_inside() =>
            Assert.False(CustomSpawnsRules.InsideBuilt(50f, 50f, 0f, 0f, 150f, 150f, 100f));
    }
}
