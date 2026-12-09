using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Tests;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The tour spots' aim (the relay 12-02, VC15_SHOT_REVIEW.md): Gameplay/Tests/ShotAimRules.cs, no game types.</summary>
    public class ShotAimRulesTests
    {
        [Fact]
        public void Candidates_try_the_spots_own_side_first_then_fan_out()
        {
            List<ShotAimRules.Candidate> c = ShotAimRules.Candidates(100f, 200f, 90f);
            Assert.Equal(ShotAimRules.Radii.Length * 12, c.Count);
            Assert.Equal(40f, c[0].Radius);
            Assert.Equal(new[] { 90f, 120f, 60f, 150f, 30f }, c.Take(5).Select(x => x.Bearing).ToArray());
            Assert.Equal(140f, c[0].X, 3);   // bearing 90: due east, 40 m
            Assert.Equal(200f, c[0].Y, 3);
            Assert.Equal(12, c.Take(12).Select(x => x.Bearing).Distinct().Count());   // every bearing once a ring
        }

        [Fact]
        public void Every_candidate_is_20_to_80_m_from_the_subject()
        {
            foreach (var c in ShotAimRules.Candidates(0f, 0f, 0f))
            {
                float d = (float)System.Math.Sqrt(c.X * c.X + c.Y * c.Y);
                Assert.InRange(d, 19.99f, 80.01f);
            }
        }

        [Fact]
        public void A_big_subject_names_its_own_band()
        {
            Assert.True(ShotAimRules.TryParseLook("look:100,200,g,250,600", out float x, out float y, out float z, out float a, out float b));
            Assert.True(float.IsNaN(z));
            Assert.Equal(250f, a); Assert.Equal(600f, b);
            foreach (var c in ShotAimRules.Candidates(0f, 0f, 0f, a, b))
            {
                float d = (float)System.Math.Sqrt(c.X * c.X + c.Y * c.Y);
                Assert.InRange(d, 249.9f, 600.1f);
            }
            Assert.True(ShotAimRules.TryParseLook("look:1,2", out x, out y, out z, out a, out b));
            Assert.Equal(20f, a); Assert.Equal(80f, b);
            Assert.True(ShotAimRules.TryParseLook("look:1,2,,90,40", out x, out y, out z, out a, out b));   // a band upside down: the default
            Assert.Equal(20f, a);
        }

        [Fact]
        public void Bearing_and_pitch()
        {
            Assert.Equal(0f, ShotAimRules.Bearing(0, 0, 0, 10), 3);
            Assert.Equal(90f, ShotAimRules.Bearing(0, 0, 10, 0), 3);
            Assert.Equal(270f, ShotAimRules.Bearing(0, 0, -10, 0), 3);
            Assert.Equal(16.699f, ShotAimRules.Pitch(0f, 3f, 10f), 2);                    // atan(3/10) up
            Assert.Equal(-16.699f, ShotAimRules.Pitch(3f, 0f, 10f), 2);                   // and down
            Assert.Equal(ShotAimRules.MaxPitch, ShotAimRules.Pitch(0f, 10f, 10f));         // 45 deg up is clamped to 25 (round 7: the test said 45)
            Assert.Equal(-ShotAimRules.MaxPitch, ShotAimRules.Pitch(100f, 0f, 10f));
        }

        [Fact]
        public void Refusals_name_water_geometry_and_a_blocked_view()
        {
            // vc15: rim_s and ring_town_V7_far under the sea, ring_castle_B1_near inside the rock, valley_sargot_from_road in a weed
            Assert.Equal("water", ShotAimRules.Refusal(ground: 12f, water: 19.6f, near: 0, hitDistance: float.NaN, subjectDistance: 40f));
            Assert.Equal("inside or beside geometry", ShotAimRules.Refusal(50f, float.NaN, 1, float.NaN, 40f));
            Assert.Equal("view blocked", ShotAimRules.Refusal(50f, float.NaN, 0, 6f, 40f));
            Assert.Null(ShotAimRules.Refusal(50f, 20f, 0, 38f, 40f));          // water below the ground; the hit is the subject itself
            Assert.Null(ShotAimRules.Refusal(50f, float.NaN, 0, float.NaN, 40f));
            Assert.Null(ShotAimRules.Refusal(50f, float.NaN, 0, 250f, 300f));               // a town's walls 50 m before its middle
            Assert.Equal("view blocked", ShotAimRules.Refusal(50f, float.NaN, 0, 100f, 300f));   // a hill a third of the way
        }

        [Fact]
        public void Look_fields_parse()
        {
            Assert.True(ShotAimRules.TryParseLook("look:14654.8,19202.8", out float x, out float y, out float z));
            Assert.Equal(14654.8f, x, 2); Assert.Equal(19202.8f, y, 2); Assert.True(float.IsNaN(z));
            Assert.True(ShotAimRules.TryParseLook("look:1,2,3.5", out x, out y, out z));
            Assert.Equal(3.5f, z);
            Assert.False(ShotAimRules.TryParseLook("", out x, out y, out z));
            Assert.False(ShotAimRules.TryParseLook("look:1", out x, out y, out z));
            Assert.False(ShotAimRules.TryParseLook("45", out x, out y, out z));
        }
    }
}
