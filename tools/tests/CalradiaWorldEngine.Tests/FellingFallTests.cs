using System;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>anim_fell_physics (R-144): a felled trunk hinged at its stump (FellingFall.cs).</summary>
    public class FellingFallTests
    {
        private const float Flat = (float)(Math.PI / 2);

        [Theory]
        [InlineData(5f, 2.5f, 4.0f)]
        [InlineData(15f, 4.0f, 6.0f)]
        [InlineData(30f, 5.5f, 8.0f)]
        public void Fall_time_is_a_real_trees(float height, float lo, float hi)
        {
            float s = FellingFall.Seconds(height, Flat);
            Assert.InRange(s, lo, hi);
        }

        [Fact]
        public void Taller_trees_take_longer_and_downhill_longer_than_uphill()
        {
            Assert.True(FellingFall.Seconds(20f, Flat) > FellingFall.Seconds(10f, Flat));
            Assert.True(FellingFall.Seconds(15f, Flat + 0.4f) > FellingFall.Seconds(15f, Flat - 0.4f));
        }

        [Theory]
        [InlineData(6f, 1.2f)]
        [InlineData(15f, 1.5708f)]
        [InlineData(25f, 2.1f)]
        public void Angle_rises_without_going_back_and_lands_at_rest(float height, float rest)
        {
            float fall = FellingFall.Seconds(height, rest);
            float prev = 0f;
            for (float t = 0f; t < fall; t += 0.01f)
            {
                float a = FellingFall.Angle(t, height, rest);
                Assert.True(a >= prev - 1e-5f, $"went back at {t:F2} s ({a} < {prev})");
                Assert.True(a <= rest + 1e-4f, $"past the ground at {t:F2} s");
                prev = a;
            }
            Assert.InRange(FellingFall.Angle(fall - 0.005f, height, rest), rest - 0.12f, rest);
            Assert.Equal(rest, FellingFall.Angle(fall + FellingRules.BounceSeconds + 0.1f, height, rest), 4);
        }

        [Fact]
        public void The_hinge_holds_then_the_fall_speeds_up()
        {
            const float h = 15f;
            // The lean: about 4.6 degrees by the end of the hold, still at its end (the speed there under 0.02 rad/s).
            Assert.Equal(FellingFall.LeanRadians, FellingFall.Angle(FellingFall.HoldSeconds, h, Flat), 3);
            float a1 = FellingFall.Angle(FellingFall.HoldSeconds - 0.01f, h, Flat), a2 = FellingFall.Angle(FellingFall.HoldSeconds + 0.01f, h, Flat);
            Assert.True((a2 - a1) / 0.02f < 0.02f, $"jerk where gravity takes over: {(a2 - a1) / 0.02f} rad/s");
            // Most of the time goes in the first third of the angle; the last third goes fast (the timber moment).
            float fall = FellingFall.Seconds(h, Flat);
            float third = 0f, twoThirds = 0f;
            for (float t = 0f; t < fall; t += 0.005f)
            {
                float a = FellingFall.Angle(t, h, Flat);
                if (third == 0f && a >= Flat / 3f) third = t;
                if (twoThirds == 0f && a >= Flat * 2f / 3f) twoThirds = t;
            }
            Assert.True(third > 0.5f * fall, $"first third by {third:F2} of {fall:F2} s");
            Assert.True(fall - twoThirds < 0.2f * fall, $"last third took {fall - twoThirds:F2} of {fall:F2} s");
        }

        [Fact]
        public void Matches_the_rod_equation_by_energy()
        {
            // A uniform rod hinged at one end: omega^2 = (3g/L)(cos a0 - cos a). Check the curve's speed at 60 degrees.
            const float h = 12f;
            float fall = FellingFall.Seconds(h, Flat);
            float target = (float)(Math.PI / 3), tAt = 0f;
            for (float t = FellingFall.HoldSeconds; t < fall; t += 0.001f)
                if (FellingFall.Angle(t, h, Flat) >= target) { tAt = t; break; }
            float w = (FellingFall.Angle(tAt + 0.002f, h, Flat) - FellingFall.Angle(tAt - 0.002f, h, Flat)) / 0.004f;
            double want = Math.Sqrt(3.0 * FellingFall.G / h * (Math.Cos(FellingFall.LeanRadians) - Math.Cos(target)));
            Assert.InRange(w, want * 0.97, want * 1.03);
            Assert.InRange(FellingFall.TipSpeedAtImpact(15f, Flat), 19f, 23f);   // (a hinged tip outruns a free fall: sqrt(3gL) vs sqrt(2gL))
        }

        [Fact]
        public void Off_path_is_unchanged()
        {
            // FellingRules' own sweep is what plays with the switch off; FellingFall never touches it.
            Assert.Equal(0.25f * Flat, FellingRules.Angle(1f, 2f, Flat), 5);
        }
    }
}
