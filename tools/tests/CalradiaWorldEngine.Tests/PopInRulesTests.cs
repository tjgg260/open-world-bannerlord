using CalradiaWorldEngine.Gameplay.PopIn;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>PopInRules: the pop-in gate's view, pixel-height and fade rules (look_qa POPIN.md section 3; the relay's ruling
    /// of 11-27: visible = in view, not occluded, at least 4 px tall at 1080 lines). No game types.</summary>
    public class PopInRulesTests
    {
        private static readonly PopVec3 Eye = new PopVec3(0f, 0f, 0f);
        private static readonly PopVec3 Ahead = new PopVec3(0f, 1f, 0f);

        // ---- pixel height and distance ----

        [Fact]
        public void A_ten_metre_house_at_2338_metres_is_four_pixels_at_60_degrees_vertical()
        {
            Assert.InRange(PopInRules.PixelHeight(10f, 2338f), 3.99f, 4.01f);
        }

        [Fact]
        public void The_visible_distance_is_the_inverse_of_the_pixel_height()
        {
            float d = PopInRules.VisibleDistance(10f);
            Assert.InRange(d, 2337f, 2340f);
            Assert.InRange(PopInRules.PixelHeight(10f, d), 3.99f, 4.01f);
        }

        [Fact]
        public void The_relay_figure_of_2_7_km_is_3_5_pixels_at_60_degrees_not_4()
        {
            // The relay's ruling said "about 4 px at roughly 2.7 km at 60 degrees". With a 60-degree VERTICAL field the same
            // house is 3.5 px there; 4 px is at 2.34 km. Recorded here so the figure is not used wrongly again.
            Assert.InRange(PopInRules.PixelHeight(10f, 2700f), 3.4f, 3.5f);
        }

        [Fact]
        public void With_a_60_degree_horizontal_field_the_house_is_four_pixels_at_about_4_15_km()
        {
            // The other reading: 60 degrees across the width at 16:9 is a vertical field of about 36 degrees.
            Assert.InRange(PopInRules.VisibleDistance(10f, 36f), 4140f, 4170f);
        }

        [Fact]
        public void Pixel_height_grows_with_height_and_falls_with_distance()
        {
            Assert.Equal(2f * PopInRules.PixelHeight(10f, 1500f), PopInRules.PixelHeight(20f, 1500f), 3);
            Assert.True(PopInRules.PixelHeight(10f, 800f) > PopInRules.PixelHeight(10f, 1600f));
        }

        [Fact]
        public void Zero_distance_is_infinitely_tall()
        {
            Assert.True(float.IsPositiveInfinity(PopInRules.PixelHeight(10f, 0f)));
        }

        // ---- the view cone ----

        [Fact]
        public void The_view_cone_is_the_diagonal_half_angle_for_60_degrees_at_16_by_9()
        {
            Assert.InRange(PopInRules.ViewConeDeg(60f, 16f / 9f), 49.5f, 49.9f);
        }

        [Fact]
        public void A_thing_straight_ahead_is_in_view()
        {
            Assert.True(PopInRules.InView(Eye, Ahead, new PopVec3(0f, 100f, 0f), 1f, 50f));
        }

        [Fact]
        public void A_thing_at_90_degrees_is_out_of_view()
        {
            Assert.False(PopInRules.InView(Eye, Ahead, new PopVec3(100f, 0f, 0f), 1f, 50f));
        }

        [Fact]
        public void A_thing_behind_the_eye_is_out_of_view()
        {
            Assert.False(PopInRules.InView(Eye, Ahead, new PopVec3(0f, -100f, 0f), 1f, 50f));
        }

        [Fact]
        public void The_margin_takes_in_a_thing_just_past_the_cone_edge()
        {
            // 55 degrees off, cone 50 + 10 margin: in view.
            var at = new PopVec3(100f * 0.81915f, 100f * 0.57358f, 0f);
            Assert.True(PopInRules.InView(Eye, Ahead, at, 1f, 50f));
        }

        [Fact]
        public void A_big_thing_at_the_edge_counts_by_its_radius()
        {
            // 65 degrees off, 100 m away: a 10 m radius reaches back inside the cone; a 1 m radius does not.
            var at = new PopVec3(100f * 0.90631f, 100f * 0.42262f, 0f);
            Assert.True(PopInRules.InView(Eye, Ahead, at, 10f, 50f));
            Assert.False(PopInRules.InView(Eye, Ahead, at, 1f, 50f));
        }

        // ---- visibility ----

        [Fact]
        public void A_thing_is_not_visible_when_occluded()
        {
            Assert.False(PopInRules.Visible(inView: true, occluded: true, pixelHeight: 50f));
        }

        [Fact]
        public void A_thing_is_not_visible_when_out_of_view()
        {
            Assert.False(PopInRules.Visible(inView: false, occluded: false, pixelHeight: 50f));
        }

        [Fact]
        public void A_thing_under_four_pixels_is_not_visible_even_in_view()
        {
            Assert.False(PopInRules.Visible(inView: true, occluded: false, pixelHeight: 3.9f));
            Assert.True(PopInRules.Visible(inView: true, occluded: false, pixelHeight: 4f));
        }

        // ---- fades ----

        [Theory]
        [InlineData(0f, false)]
        [InlineData(0.49f, false)]
        [InlineData(0.5f, true)]
        [InlineData(1f, true)]
        public void A_fade_counts_from_half_a_second(float seconds, bool faded)
        {
            Assert.Equal(faded, PopInRules.Faded(seconds));
        }

        [Theory]
        [InlineData(true, false, true)]    // visible and not faded: a pop
        [InlineData(true, true, false)]    // visible but faded: fine
        [InlineData(false, false, false)]  // not visible: nothing to see
        [InlineData(false, true, false)]
        public void A_pop_is_visible_and_not_faded(bool visible, bool faded, bool pop)
        {
            Assert.Equal(pop, PopInRules.IsPop(visible, faded));
        }

        // ---- the whole rule from geometry ----

        [Fact]
        public void A_house_at_1500_metres_in_view_with_no_fade_is_a_pop()
        {
            // 10 m high, 3 m radius: 6.2 px at 1500 m, so visible. A pop with no fade.
            Assert.True(PopInRules.IsPop(Eye, Ahead, new PopVec3(0f, 1500f, 0f), 10f, 3f, false, 0f));
        }

        [Fact]
        public void The_same_house_with_a_one_second_fade_is_not_a_pop()
        {
            Assert.False(PopInRules.IsPop(Eye, Ahead, new PopVec3(0f, 1500f, 0f), 10f, 3f, false, 1f));
        }

        [Fact]
        public void The_same_house_at_3000_metres_is_under_the_size_limit_so_it_is_not_a_pop()
        {
            // 10 m at 3000 m is 3.1 px: not visible, so no pop even with no fade.
            Assert.False(PopInRules.IsPop(Eye, Ahead, new PopVec3(0f, 3000f, 0f), 10f, 3f, false, 0f));
        }

        [Fact]
        public void A_narrower_vertical_field_makes_the_same_house_visible_at_3000_metres()
        {
            // The live field is read from the camera (PopLog). At 36 degrees vertical the 10 m house is 5.5 px at 3000 m:
            // visible, so an unfaded change there is a pop. At 60 degrees it is 3.1 px: not visible.
            var at = new PopVec3(0f, 3000f, 0f);
            Assert.True(PopInRules.IsPop(Eye, Ahead, at, 10f, 3f, false, 0f, 16f / 9f, 36f));
            Assert.False(PopInRules.IsPop(Eye, Ahead, at, 10f, 3f, false, 0f, 16f / 9f, 60f));
        }

        [Fact]
        public void An_occluded_house_at_1500_metres_is_not_a_pop()
        {
            Assert.False(PopInRules.IsPop(Eye, Ahead, new PopVec3(0f, 1500f, 0f), 10f, 3f, true, 0f));
        }

        [Fact]
        public void A_house_behind_the_eye_is_not_a_pop()
        {
            Assert.False(PopInRules.IsPop(Eye, Ahead, new PopVec3(0f, -1500f, 0f), 10f, 3f, false, 0f));
        }
    }
}
