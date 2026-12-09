using System;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>pop_view_props (D122): props and lights change only where the player cannot see it happen.</summary>
    public class PopWaitRulesTests
    {
        private static readonly float Fov65 = (float)(65.0 * Math.PI / 180.0);

        [Fact]
        public void Unseen_changes_at_once()
        {
            Assert.True(PopWaitRules.MayChange(true, 0f, PopWaitRules.LightCapSeconds));
            Assert.True(PopWaitRules.MayChange(true, 0f, 0f));
        }

        [Fact]
        public void Seen_waits_until_its_cap()
        {
            Assert.False(PopWaitRules.MayChange(false, 0f, PopWaitRules.LightCapSeconds));
            Assert.False(PopWaitRules.MayChange(false, PopWaitRules.LightCapSeconds - 0.1f, PopWaitRules.LightCapSeconds));
            Assert.True(PopWaitRules.MayChange(false, PopWaitRules.LightCapSeconds, PopWaitRules.LightCapSeconds));
        }

        [Fact]
        public void No_cap_never_forces_a_change_in_view()
        {
            Assert.False(PopWaitRules.MayChange(false, 1e6f, 0f));
            Assert.False(PopWaitRules.MayChange(false, 1e6f, -1f));
            Assert.False(PopWaitRules.MayChange(false, float.NaN, 300f));
        }

        [Fact]
        public void A_camp_within_its_keep_is_kept()
        {
            Assert.Equal(PopWaitRules.CampFar.Keep, PopWaitRules.Far(0f, 520f, 950f));
            Assert.Equal(PopWaitRules.CampFar.Keep, PopWaitRules.Far(520f, 520f, 950f));
            Assert.Equal(PopWaitRules.CampFar.Keep, PopWaitRules.Far(float.NaN, 520f, 950f));
        }

        [Fact]
        public void A_camp_left_behind_is_struck_unseen_then_packed_where_too_small_to_see()
        {
            // The audit's case: the player 520 m off packed the whole camp in one frame.
            Assert.Equal(PopWaitRules.CampFar.StrikeUnseen, PopWaitRules.Far(521f, 520f, 950f));
            Assert.Equal(PopWaitRules.CampFar.StrikeUnseen, PopWaitRules.Far(950f, 520f, 950f));
            Assert.Equal(PopWaitRules.CampFar.PackNow, PopWaitRules.Far(951f, 520f, 950f));
        }

        [Fact]
        public void A_pack_range_nearer_than_the_keep_still_strikes_nothing_inside_the_keep()
        {
            Assert.Equal(PopWaitRules.CampFar.Keep, PopWaitRules.Far(500f, 520f, 100f));
            Assert.Equal(PopWaitRules.CampFar.PackNow, PopWaitRules.Far(521f, 520f, 100f));
        }

        [Fact]
        public void Pack_range_is_where_a_tent_is_under_four_pixels()
        {
            float pack = PopWaitRules.PackMetres(Fov65);
            Assert.Equal(PopView.TinyMetres(PopWaitRules.CampPropMetres, Fov65), pack, 3);
            Assert.InRange(pack, 900f, 1000f);   // (about 950 m at native's 65 degrees)
            // Zoomed in (a narrow field of view), a tent is seen farther, so it is packed farther out.
            Assert.True(PopWaitRules.PackMetres((float)(20.0 * Math.PI / 180.0)) > pack);
        }

        [Fact]
        public void Pack_range_is_never_under_600_m()
        {
            Assert.Equal(600f, PopWaitRules.PackMetres((float)(150.0 * Math.PI / 180.0)));
        }

        [Fact]
        public void A_tent_is_judged_taller_than_a_rider()
        {
            Assert.True(PopWaitRules.CampPropMetres > PopView.RiderMetres);
            Assert.True(PopView.TinyMetres(PopWaitRules.CampPropMetres, Fov65) > PopView.TinyMetres(PopView.RiderMetres, Fov65));
        }

        [Fact]
        public void A_worker_is_put_only_when_he_and_his_point_are_unseen()
        {
            Assert.True(PopWaitRules.MayPutWorker(true, true));
            Assert.False(PopWaitRules.MayPutWorker(true, false));
            Assert.False(PopWaitRules.MayPutWorker(false, true));
            Assert.False(PopWaitRules.MayPutWorker(false, false));
        }

        [Fact]
        public void A_flame_at_the_town_reach_is_still_big_enough_to_see()
        {
            // TownLights' reach is 450 m: a lit flame there must not count as tiny, or the reach's edge would pop torches.
            Assert.True(PopView.TinyMetres(PopWaitRules.FlameMetres, Fov65) > 450f);
            // A signpost goes beyond its 350 m hide radius before it is tiny.
            Assert.True(PopView.TinyMetres(PopWaitRules.SignpostMetres, Fov65) > 350f);
        }
    }
}
