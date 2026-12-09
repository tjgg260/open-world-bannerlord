using System.Collections.Generic;
using CalradiaWorldEngine;
using CalradiaWorldEngine.Gameplay.Naval;
using Xunit;
using S = CalradiaWorldEngine.Gameplay.Naval.ShipPoolRules.Slot;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>naval_mirror_pool (D117): NavalPartyMirror's pool of ownerless ships for passing fleets.</summary>
    public class MirrorPoolRulesTests
    {
        [Fact]
        public void The_switch_ships_at_four_in_the_profile_and_clamps_as_the_rules_do()
        {
            Assert.Equal(4, BattleSettings.NavalMirrorPool);   // shipped 12-02 (vc17): on 20261202_173221 vs off 20261202_092713
            Assert.Equal(6, MirrorPoolRules.MaxSize);   // (BattleSettings.NavalMirrorPool clamps to 6 itself)
        }

        [Theory]
        [InlineData(-3, 0)]
        [InlineData(0, 0)]
        [InlineData(4, 4)]
        [InlineData(6, 6)]
        [InlineData(40, 6)]
        public void The_size_is_zero_to_six(int setting, int size) => Assert.Equal(size, MirrorPoolRules.Size(setting));

        private static MirrorPoolRules.Fleet F(string hull, int type, float d) => new MirrorPoolRules.Fleet(hull, type, d);

        [Fact]
        public void One_hull_of_each_class_first_then_the_nearest_fleets()
        {
            var fleets = new List<MirrorPoolRules.Fleet>
            {
                F("med_a", 1, 300f), F("med_a", 1, 400f), F("light_a", 0, 2500f), F("heavy_a", 2, 9000f), F("med_b", 1, 500f),
            };
            Assert.Equal(new[] { "med_a", "light_a", "heavy_a", "med_a", "med_b" }, MirrorPoolRules.PickHulls(fleets, 6));
            Assert.Equal(new[] { "med_a", "light_a", "heavy_a", "med_a" }, MirrorPoolRules.PickHulls(fleets, 4));
            Assert.Equal(new[] { "med_a", "light_a" }, MirrorPoolRules.PickHulls(fleets, 2));   // classes nearest first
        }

        [Fact]
        public void No_fleets_or_no_size_pick_nothing_and_hull_less_fleets_are_skipped()
        {
            Assert.Empty(MirrorPoolRules.PickHulls(null, 4));
            Assert.Empty(MirrorPoolRules.PickHulls(new List<MirrorPoolRules.Fleet> { F("a", 0, 1f) }, 0));
            Assert.Equal(new[] { "b" }, MirrorPoolRules.PickHulls(new List<MirrorPoolRules.Fleet> { F(null, 0, 1f), F("", 1, 2f), F("b", 2, 3f) }, 4));
        }

        [Fact]
        public void Equal_distances_keep_the_fleets_order()
        {
            var fleets = new List<MirrorPoolRules.Fleet> { F("x", 0, 100f), F("y", 0, 100f) };
            Assert.Equal(new[] { "x", "y" }, MirrorPoolRules.PickHulls(fleets, 2));
        }

        [Fact]
        public void A_fleet_takes_its_own_hull_first_then_its_class_then_nothing()
        {
            var slots = new[] { S.Parked, S.Parked, S.InUse, S.Dead };
            var hulls = new[] { "light_a", "med_b", "med_a", "med_a" };
            var types = new[] { 0, 1, 1, 1 };
            Assert.Equal(1, MirrorPoolRules.Take(slots, hulls, types, "med_b", 1));   // its hull
            Assert.Equal(1, MirrorPoolRules.Take(slots, hulls, types, "med_a", 1));   // its own in use, dead: one of its class
            Assert.Equal(0, MirrorPoolRules.Take(slots, hulls, types, "light_z", 0));
            Assert.Equal(-1, MirrorPoolRules.Take(slots, hulls, types, "heavy_a", 2)); // no heavy parked: prepared in play
            Assert.Equal(-1, MirrorPoolRules.Take(null, hulls, types, "med_b", 1));
        }

        [Fact]
        public void Only_empty_slots_are_adopted()
        {
            Assert.Equal(2, MirrorPoolRules.Adopt(new[] { S.Dead, S.InUse, S.Empty, S.Empty }));
            Assert.Equal(-1, MirrorPoolRules.Adopt(new[] { S.Dead, S.Parked, S.InUse }));
            Assert.Equal(-1, MirrorPoolRules.Adopt(null));
        }

        [Theory]
        [InlineData(10, 3, 3)]
        [InlineData(2, 3, 2)]
        [InlineData(5, 0, 0)]
        [InlineData(0, 3, 0)]
        public void The_crew_boards_within_the_frame_budget(int waiting, int budget, int now) =>
            Assert.Equal(now, MirrorPoolRules.CrewNow(waiting, budget));

        [Fact]
        public void A_deck_crew_of_ten_takes_four_frames()
        {
            int waiting = 10, frames = 0;
            while (waiting > 0) { waiting -= MirrorPoolRules.CrewNow(waiting, MirrorPoolRules.CrewPerFrame); frames++; }
            Assert.Equal(4, frames);
        }

        [Theory]
        [InlineData(false, true, MirrorPoolRules.PrepStep.Drop)]
        [InlineData(false, false, MirrorPoolRules.PrepStep.Drop)]
        [InlineData(true, false, MirrorPoolRules.PrepStep.Wait)]
        [InlineData(true, true, MirrorPoolRules.PrepStep.Spawn)]
        public void A_prepared_fleet_spawns_waits_or_is_dropped(bool wanted, bool canSpawn, MirrorPoolRules.PrepStep step) =>
            Assert.Equal(step, MirrorPoolRules.PrepNext(wanted, canSpawn));
    }
}
