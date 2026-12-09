using CalradiaWorldEngine.Gameplay.Naval;
using Xunit;
using S = CalradiaWorldEngine.Gameplay.Naval.ShipPoolRules.Slot;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>naval_ship_pool: the raider camps' pool of ownerless ships, filled under the loading screen (ShipPoolRules).</summary>
    public class ShipPoolRulesTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(-3, 0)]
        [InlineData(2, 2)]
        [InlineData(4, 4)]
        [InlineData(9, 4)]
        public void The_size_is_off_to_four(int setting, int size) => Assert.Equal(size, ShipPoolRules.Size(setting));

        [Fact]
        public void The_switch_is_off_in_the_profile_and_clamped_as_the_rules()
        {
            Assert.Equal(2, BattleSettings.NavalShipPool);   // 0.2 fold: ships at 2 (Play's value)
            Assert.Equal(4, ShipPoolRules.MaxSize);   // (BattleSettings.NavalShipPool clamps to 4 itself: GameLibTests build it without the rules)
        }

        [Fact]
        public void The_pool_fills_only_under_the_loading_screen()
        {
            var slots = new[] { S.Empty, S.Empty };
            Assert.True(ShipPoolRules.FillNow(slots, 0, true));
            Assert.False(ShipPoolRules.FillNow(slots, 0, false));   // in play a fill is the very frame cost the pool is for
        }

        [Fact]
        public void The_pool_stops_filling_when_full_or_failing()
        {
            Assert.False(ShipPoolRules.FillNow(new[] { S.Parked, S.Parked }, 0, true));
            Assert.False(ShipPoolRules.FillNow(new[] { S.Parked, S.Empty }, ShipPoolRules.MaxFillFailures, true));
            Assert.True(ShipPoolRules.FillNow(new[] { S.Parked, S.Empty }, ShipPoolRules.MaxFillFailures - 1, true));
            Assert.False(ShipPoolRules.FillNow(null, 0, true));
        }

        [Fact]
        public void A_mooring_takes_a_parked_ship_never_one_in_use_or_dead()
        {
            Assert.Equal(2, ShipPoolRules.Take(new[] { S.InUse, S.Dead, S.Parked, S.Parked }));
            Assert.Equal(-1, ShipPoolRules.Take(new[] { S.InUse, S.Dead, S.Empty }));   // -1: spawned in play, as before
            Assert.Equal(-1, ShipPoolRules.Take(null));
        }

        [Fact]
        public void Taken_and_given_back_the_slot_is_parked_again()
        {
            var slots = new[] { S.Parked };
            int i = ShipPoolRules.Take(slots);
            slots[i] = S.InUse;
            Assert.Equal(-1, ShipPoolRules.Take(slots));
            slots[i] = ShipPoolRules.AfterReturn(parked: true);
            Assert.Equal(0, ShipPoolRules.Take(slots));
        }

        [Fact]
        public void A_failed_park_kills_the_slot_for_good()
        {
            var slots = new[] { S.InUse };
            slots[0] = ShipPoolRules.AfterReturn(parked: false);
            Assert.Equal(S.Dead, slots[0]);
            Assert.Equal(-1, ShipPoolRules.Take(slots));
            Assert.False(ShipPoolRules.FillNow(slots, 0, true));   // a dead slot is not refilled
        }

        [Theory]
        [InlineData(true, false, false, true)]
        [InlineData(true, true, false, false)]    // someone aboard: removed as before, never parked with him
        [InlineData(true, false, true, false)]    // the player's ship: removing it is what the HUD guard is for
        [InlineData(false, false, false, false)]  // spawned in play: removed as before
        public void Only_an_empty_pool_ship_goes_back(bool fromPool, bool aboard, bool player, bool park) =>
            Assert.Equal(park, ShipPoolRules.ParkOnReturn(fromPool, aboard, player));

        [Theory]
        [InlineData(false, true, true)]    // rule off: as before
        [InlineData(true, true, false)]    // in view: not yet
        [InlineData(true, false, true)]
        public void With_the_rule_on_a_ship_appears_or_goes_only_out_of_view(bool ruleOn, bool seen, bool may) =>
            Assert.Equal(may, ShipPoolRules.MayAppearOrGo(ruleOn, seen));

        [Theory]
        // rule on: never while seen, however far or long (a hull is over 4 px tall at 2.1 km; the old 150 s limit popped it in view)
        [InlineData(true, true, true, false, 500f, false)]
        [InlineData(true, false, true, false, 0f, true)]     // unseen past the hide radius: at once
        [InlineData(true, false, false, false, 10f, false)]  // unseen and near: its 20 s first
        [InlineData(true, false, false, false, 21f, true)]
        // rule off: the old rule exactly
        [InlineData(false, false, true, false, 0f, true)]
        [InlineData(false, false, false, true, 21f, true)]
        [InlineData(false, false, false, true, 10f, false)]
        [InlineData(false, false, false, false, 151f, true)]
        [InlineData(false, false, false, false, 149f, false)]
        public void A_ship_that_sailed_off_goes_only_unseen(bool ruleOn, bool seen, bool far, bool hiddenOld, float secs, bool gone) =>
            Assert.Equal(gone, ShipPoolRules.GoneAfterLeaving(ruleOn, seen, far, hiddenOld, secs));

        [Theory]
        [InlineData(true, false, false, false, true)]   // neither end seen: moved
        [InlineData(true, true, false, true, false)]    // seen where it leaves
        [InlineData(true, false, true, true, false)]    // seen where it lands
        [InlineData(false, true, true, true, true)]     // rule off: the old 500 m test
        [InlineData(false, false, false, false, false)]
        public void A_catch_up_moves_a_ship_only_between_unseen_spots(bool ruleOn, bool seenFrom, bool seenTo, bool oldFar, bool may) =>
            Assert.Equal(may, ShipPoolRules.MayCatchUp(ruleOn, seenFrom, seenTo, oldFar));
    }

    /// <summary>naval_pop_unseen (D076): the shared pop-in rule for ships (ShipSightRules): in view, not occluded, 4 px or taller at 1080p.</summary>
    public class ShipSightTests
    {
        private const float Vfov = 1.0f, Hfov = 1.59f;   // (1.59: the horizontal fov our runs log)

        [Fact]
        public void A_ship_is_four_px_tall_out_to_some_six_km_and_never_hidden_by_the_old_200_m_rule()
        {
            float at2100 = ShipSightRules.PixelsTall(ShipSightRules.ShipHeight, 2100f, Vfov);
            Assert.True(at2100 > 10f);   // the camps' hide radius: still plainly visible
            float limit = ShipSightRules.ShipHeight * ShipSightRules.ScreenLines / (2f * ShipSightRules.MinPixels * (float)System.Math.Tan(Vfov / 2));
            Assert.InRange(limit, 5000f, 9000f);
            Assert.True(ShipSightRules.PixelsTall(ShipSightRules.ShipHeight, limit * 0.99f, Vfov) >= ShipSightRules.MinPixels);
            Assert.True(ShipSightRules.PixelsTall(ShipSightRules.ShipHeight, limit * 1.01f, Vfov) < ShipSightRules.MinPixels);
        }

        [Fact]
        public void The_cone_reaches_past_the_screen_corner()
        {
            float half = ShipSightRules.HalfCone(Hfov, Vfov);
            Assert.True(half > Hfov / 2);                                  // wider than the screen's side edge
            Assert.True(ShipSightRules.InCone((float)System.Math.Cos(Hfov / 2 + 0.05f), half));   // just off the side edge: still in
            Assert.False(ShipSightRules.InCone(-1f, half));                // behind the camera
            Assert.False(ShipSightRules.InCone(0f, half));                 // square to the side
        }

        [Theory]
        [InlineData(true, true, false, 10f, true)]
        [InlineData(true, false, false, 10f, false)]   // out of the cone
        [InlineData(true, true, true, 10f, false)]     // behind land
        [InlineData(true, true, false, 3.9f, false)]   // too small
        [InlineData(false, false, false, 0f, true)]    // no camera known: counted seen, it waits
        public void Seen_is_in_view_not_occluded_and_four_px(bool camera, bool cone, bool occluded, float px, bool seen) =>
            Assert.Equal(seen, ShipSightRules.Seen(camera, cone, occluded, px));
    }
}
