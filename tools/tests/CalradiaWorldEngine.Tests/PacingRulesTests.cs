using CalradiaWorldEngine.Gameplay.Pacing;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The user, 2026-11-16: "Keep realistic pace". RealTimePacing's clock keeps a 100-man foot party at 1.4 m/s in the world,
    /// with Swift Travel (+25 % on every party, v1.5.7) and without; the old figure (T = 0.029, a campaign day in 47 minutes) is
    /// unchanged when the option is off.
    /// </summary>
    public class PacingRulesTests
    {
        private const float Dt = 0.25f, Metres = 50f;   // RealTimePacing.PlayDtPerSecond; the shipped world's 50 m a map unit

        private static float Walk(float scale, float factor, float speedShare = 1f) =>
            PacingRules.MetersPerSecond(PacingRules.ReferenceSpeed(PacingRules.NativeBaseSpeed) * factor * speedShare, scale, Dt, Metres);

        [Fact]
        public void Without_swift_travel_the_clock_is_as_before()
        {
            float scale = PacingRules.WalkScale(1.4f, PacingRules.NativeBaseSpeed, Dt, Metres, PacingRules.GlobalTravelFactor(false));
            Assert.InRange(scale, 0.0285f, 0.0290f);                    // T = 0.029 (RealTimePacing's summary; 0.02863)
            Assert.Equal(1.4f, Walk(scale, 1f), 3);
            float daySeconds = 24f / (Dt * (4320f / 3600f) * scale);
            Assert.InRange(daySeconds / 60f, 46f, 47f);                  // a campaign day in about 47 minutes
            Assert.Equal(1f, PacingRules.GlobalTravelFactor(false));
        }

        [Fact]
        public void With_swift_travel_parties_still_walk_and_sail_at_a_real_pace()
        {
            float factor = PacingRules.GlobalTravelFactor(true);
            Assert.Equal(1.25f, factor);
            float old = PacingRules.WalkScale(1.4f, PacingRules.NativeBaseSpeed, Dt, Metres, 1f);
            float scale = PacingRules.WalkScale(1.4f, PacingRules.NativeBaseSpeed, Dt, Metres, factor);
            Assert.Equal(1.75f, Walk(old, factor), 2);                   // the bug: +25 % in the world (a walk of 1.75 m/s)
            Assert.Equal(1.4f, Walk(scale, factor), 3);                  // fixed: the walk again
            Assert.Equal(1.4f * 1.3f, Walk(scale, factor, 1.3f), 3);    // riders (+30 %) as before the option
            Assert.Equal(old / 1.25f, scale, 5);                         // the clock 1/1.25: a campaign day takes 25 % longer in real time,
            float dayOld = 24f / (Dt * 1.2f * old), dayNew = 24f / (Dt * 1.2f * scale);   // and in it a party covers 25 % more of the map
            Assert.Equal(1.25f, dayNew / dayOld, 4);
        }

        [Fact]
        public void A_change_to_natives_base_speed_is_taken_in_by_itself()
        {
            // A game update that raises BaseSpeed 15 %: the reference speed reads it, so the walk stays 1.4.
            float raised = PacingRules.NativeBaseSpeed * 1.15f;
            float scale = PacingRules.WalkScale(1.4f, raised, Dt, Metres, 1f);
            Assert.Equal(1.4f, PacingRules.MetersPerSecond(PacingRules.ReferenceSpeed(raised), scale, Dt, Metres), 3);
            Assert.Equal(3.91f, PacingRules.ReferenceSpeed(PacingRules.NativeBaseSpeed), 2);
        }
    }
}
