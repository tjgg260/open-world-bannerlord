using System;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The test archers' aim (R-125, vc6 run 20261125_014037): an arrow falls, so a shot at range is held over, and a moving animal is led.</summary>
    public class ArrowAimTests
    {
        private const float Speed = 64f;   // the hunting bow's missile speed in the log

        private static (float ax, float ay, float az, float flight, float drop) Aim(float range, float height, float vx = 0f, float vy = 0f)
        {
            ArrowAim.Hold(0f, 0f, 1.7f, range, 0f, height, vx, vy, 0f, Speed, out float ax, out float ay, out float az, out float flight, out float drop);
            return (ax, ay, az, flight, drop);
        }

        /// <summary>Where a ballistic arrow aimed at (ax, ay, az) from the eye is, when it has travelled as far as the target is: a flat shot with drop.</summary>
        private static float ArrivalHeight(float range, float height, float vx, float vy)
        {
            var a = Aim(range, height, vx, vy);
            float dx = a.ax, dy = a.ay, dz = a.az - 1.7f;
            float len = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            // At time t it has gone (dir * speed * t) and fallen 0.5 g t^2; the target is at t = flight along the led line.
            float t = a.flight;
            return 1.7f + dz / len * Speed * t - 0.5f * ArrowAim.Gravity * t * t;
        }

        [Theory]
        [InlineData(10f, 0.05f, 0.25f)]
        [InlineData(30f, 1.0f, 1.2f)]
        [InlineData(60f, 4.0f, 4.6f)]
        [InlineData(90f, 9.0f, 10.5f)]
        public void TheShotIsHeldOverByTheDropAtThatRange(float range, float low, float high)
        {
            var a = Aim(range, 0.9f);
            Assert.InRange(a.drop, low, high);
            Assert.Equal(0.9f + a.drop, a.az, 3);
        }

        [Fact]
        public void TheOldStraightAimWouldHaveStruckTheTurfAtThirtyMetres()
        {
            // The vc6 failure: aimed at the chest (0.6 m up) with no drop, an arrow lands about 1.1 m under it, in the turf in front of the deer.
            var a = Aim(30f, 0.6f);
            Assert.True(0.6f - a.drop < 0f);
        }

        [Fact]
        public void ABallisticArrowAimedByTheRuleReachesTheMark()
        {
            foreach (float range in new[] { 12f, 30f, 55f, 70f })
            {
                float h = ArrivalHeight(range, 0.6f, 0f, 0f);
                Assert.InRange(h, 0.45f, 0.75f);
            }
        }

        [Fact]
        public void AWalkingOrRunningAnimalIsLedByTheFlight()
        {
            // A deer crossing at 5 m/s, 30 m off: the aim point is a flight's worth of its walk ahead of it.
            var still = Aim(30f, 0.6f);
            var crossing = Aim(30f, 0.6f, 0f, 5f);
            Assert.True(crossing.ay > still.ay + 2f);
            Assert.InRange(crossing.ay, 2.0f, 3.2f);
            // and one running away leads farther out, so the flight is longer
            var away = Aim(30f, 0.6f, 5f, 0f);
            Assert.True(away.flight > still.flight);
        }

        [Fact]
        public void TheLeadSettlesInAFewPasses()
        {
            var a = Aim(30f, 0.6f, 6f, 0f);
            // The target moved to where the arrow now ends up: its distance over the speed is the flight.
            float dx = a.ax - 0f, dz = (a.az - a.drop) - 1.7f;
            float flight = (float)Math.Sqrt(dx * dx + dz * dz) / Speed;
            Assert.Equal(flight, a.flight, 2);
        }

        [Theory]
        [InlineData(0f, 0.6f, 0.45f)]
        [InlineData(0.5f, 0.6f, 0.45f)]
        [InlineData(1.2f, 0.6f, 0.72f)]
        [InlineData(1.8f, 0.9f, 1.62f)]
        public void TheMarkIsNeverIntoTheTurf(float chest, float fraction, float expected) => Assert.Equal(expected, ArrowAim.MarkHeight(chest, fraction), 2);

        [Fact]
        public void ASlowSpeedIsNotDividedByZero()
        {
            ArrowAim.Hold(0f, 0f, 1.7f, 10f, 0f, 0.5f, 0f, 0f, 0f, 0f, out _, out _, out float az, out float flight, out _);
            Assert.False(float.IsNaN(az) || float.IsInfinity(az) || float.IsNaN(flight));
        }

        [Theory]
        [InlineData("pack_3", true)]
        [InlineData("test_pack_1", false)]
        [InlineData("test", false)]
        [InlineData(null, true)]
        public void APackATestSetDoesNotPauseTheNightsOwn(string key, bool pauses) => Assert.Equal(pauses, PackRules.Pauses(key));
    }
}
