using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-147 (tools/design/ROADSIDE_MOMENTS.md): the roadside director's spacing rule.</summary>
    public class MomentRulesTests
    {
        [Theory]
        [InlineData(MomentRules.Morning, 60f, 120f)]
        [InlineData(MomentRules.Afternoon, 60f, 120f)]
        [InlineData(MomentRules.Dawn, 75f, 150f)]
        [InlineData(MomentRules.Evening, 75f, 150f)]
        [InlineData(MomentRules.Night, 180f, 360f)]
        public void GapBandsByPhase(int phase, float lo, float hi)
        {
            MomentRules.GapBand(phase, out float a, out float b);
            Assert.Equal(lo, a);
            Assert.Equal(hi, b);
            var r = new MomentRules(1, 1);
            r.StartGap(0f, phase);
            Assert.Equal(lo, r.GapTarget, 3);
            r.StartGap(0.5f, phase);
            Assert.Equal((lo + hi) / 2f, r.GapTarget, 3);
            r.StartGap(1f, phase);
            Assert.InRange(r.GapTarget, lo, hi);
        }

        [Fact]
        public void TheRidingClockRunsAtRealTimeFromACanterSlowerBelowAndStopsStanding()
        {
            var r = new MomentRules(1, 1);
            r.Advance(10f, 12f);
            Assert.Equal(10f, r.Clock, 3);          // a gallop: real time
            r.Advance(10f, 8f);
            Assert.Equal(20f, r.Clock, 3);          // a canter: real time
            r.Advance(10f, 2f);
            Assert.Equal(22.5f, r.Clock, 3);        // a walk: a quarter
            r.Advance(100f, 0f);
            Assert.Equal(22.5f, r.Clock, 3);        // standing: nothing
            r.Advance(1f, -3f);
            r.Advance(1f, float.NaN);
            Assert.Equal(22.5f, r.Clock, 3);        // nonsense speed counts as standing
            Assert.False(float.IsNaN(r.MeanSpeed));
        }

        [Fact]
        public void TheMeanSpeedFollowsThePace()
        {
            var r = new MomentRules(1, 1);
            for (int i = 0; i < 120; i++) r.Advance(1f, 10f);
            Assert.InRange(r.MeanSpeed, 9.9f, 10.01f);
            for (int i = 0; i < 120; i++) r.Advance(1f, 2f);
            Assert.InRange(r.MeanSpeed, 1.99f, 2.1f);
        }

        [Fact]
        public void TheStageDistanceIsTheGapAtThePaceClamped()
        {
            var r = new MomentRules(1, 1);
            for (int i = 0; i < 200; i++) r.Advance(1f, 10f);
            r.StartGap(0.5f, MomentRules.Morning);                 // 90 s
            Assert.InRange(r.StageDistance(), 899f, 901f);        // 90 s at 10 m/s
            for (int i = 0; i < 80; i++) r.Advance(1f, 10f);
            Assert.Equal(MomentRules.StageMin, r.StageDistance()); // 10 s left: never nearer than 450 m
            for (int i = 0; i < 50; i++) r.Advance(1f, 10f);
            Assert.Equal(0f, r.GapLeft);                           // overdue: still 450 m
            Assert.Equal(MomentRules.StageMin, r.StageDistance());
            r.StartGap(1f, MomentRules.Night);                     // 360 s at 10 m/s = 3.6 km
            Assert.Equal(MomentRules.StageMax, r.StageDistance());
        }

        [Fact]
        public void ASlowRiderGetsTheDistanceOfACanter()
        {
            var r = new MomentRules(1, 1);
            for (int i = 0; i < 200; i++) r.Advance(1f, 3f);
            r.StartGap(0.5f, MomentRules.Morning);                 // 90 riding seconds = 720 m at a canter's clock
            Assert.InRange(r.StageDistance(), 719f, 721f);
        }

        [Fact]
        public void NoSceneTwiceInAnHourNoKindWithinEightMinutes()
        {
            var r = new MomentRules(3, 2);
            Assert.True(r.Allowed(0, 0, 0f));
            r.Met(0, 0, 100f);
            Assert.False(r.Allowed(0, 0, 100f + MomentRules.KindRepeat + 1f));      // the same scene: an hour
            Assert.False(r.Allowed(1, 0, 100f + MomentRules.KindRepeat - 1f));      // the same kind: 8 minutes
            Assert.True(r.Allowed(1, 0, 100f + MomentRules.KindRepeat));
            Assert.True(r.Allowed(2, 1, 100f));                                       // another kind: at once
            Assert.False(r.Allowed(0, 0, 100f + MomentRules.SceneRepeat - 1f));
            Assert.True(r.Allowed(0, 0, 100f + MomentRules.SceneRepeat));
        }

        [Fact]
        public void TheLeastRecentKindWeighsMoreUpToTheCap()
        {
            var r = new MomentRules(2, 2);
            Assert.Equal(3f, r.WeightOf(1f, 0, 0f));                 // never met: the cap
            r.Met(0, 0, 0f);
            Assert.Equal(1f, r.WeightOf(1f, 0, 0f), 3);
            Assert.Equal(2f, r.WeightOf(1f, 0, 600f), 3);
            Assert.Equal(3f, r.WeightOf(1f, 0, 5000f), 3);
            Assert.Equal(0f, r.WeightOf(0f, 1, 0f));                 // no cause: no weight
        }

        [Fact]
        public void ChooseTakesOnlyAllowedCausedScenesAndFollowsTheRoll()
        {
            var r = new MomentRules(4, 4);
            int[] scenes = { 0, 1, 2, 3 };
            int[] kinds = { 0, 1, 2, 3 };
            float[] w = { 1f, 0f, 1f, 1f };                          // scene 1 has no cause here
            r.Met(0, 0, 0f);                                         // scene 0 met just now
            var seen = new HashSet<int>();
            for (int i = 0; i < 100; i++) seen.Add(r.Choose(scenes, kinds, w, 4, 10f, i / 100f));
            Assert.Equal(new HashSet<int> { 2, 3 }, seen);
            Assert.Equal(2, r.Choose(scenes, kinds, w, 4, 10f, 0f));
            Assert.Equal(3, r.Choose(scenes, kinds, w, 4, 10f, 0.999f));
            Assert.Equal(3, r.Choose(scenes, kinds, w, 4, 10f, 5f));  // a roll past the end clamps
            r.Met(2, 2, 10f);
            r.Met(3, 3, 10f);
            Assert.Equal(-1, r.Choose(scenes, kinds, w, 4, 20f, 0.5f)); // nothing allowed: the gap stays
            Assert.Equal(-1, r.Choose(scenes, kinds, w, 0, 20f, 0.5f));
        }

        [Fact]
        public void ChooseFavoursTheKindLongestUnmet()
        {
            var r = new MomentRules(2, 2);
            r.Met(0, 0, 0f);
            r.Met(1, 1, 3000f);
            int[] scenes = { 0, 1 };
            int[] kinds = { 0, 1 };
            float[] w = { 1f, 1f };
            // At 3,700 s scene 0 is allowed again (an hour) with weight 3 (capped); scene 1 isn't (its hour is not up).
            Assert.Equal(0, r.Choose(scenes, kinds, w, 2, 3700f, 0.9f));
            // Two fresh scenes of kinds met 3,000 s and 600 s ago: weights 3 and 2, so a roll of 0.55 lands on the first.
            var q = new MomentRules(4, 2);
            q.Met(2, 0, 1000f);
            q.Met(3, 1, 3400f);
            Assert.Equal(0, q.Choose(new[] { 0, 1 }, new[] { 0, 1 }, new[] { 1f, 1f }, 2, 4000f, 0.55f));
            Assert.Equal(1, q.Choose(new[] { 0, 1 }, new[] { 0, 1 }, new[] { 1f, 1f }, 2, 4000f, 0.65f));
        }

        [Theory]
        [InlineData(MomentRules.Morning, MomentRules.DayPhases, MomentRules.Dry, MomentRules.Dry, true)]
        [InlineData(MomentRules.Night, MomentRules.DayPhases, MomentRules.AnyWeather, MomentRules.Dry, false)]
        [InlineData(MomentRules.Night, MomentRules.AllPhases, MomentRules.AnyWeather, MomentRules.Snow, true)]
        [InlineData(MomentRules.Evening, MomentRules.Daylight, MomentRules.Dry, MomentRules.Rain, false)]
        [InlineData(MomentRules.Dawn, MomentRules.Daylight, MomentRules.Dry | MomentRules.Rain, MomentRules.Rain, true)]
        [InlineData(7, MomentRules.AllPhases, MomentRules.AnyWeather, MomentRules.Dry, false)]
        [InlineData(-1, MomentRules.AllPhases, MomentRules.AnyWeather, MomentRules.Dry, false)]
        public void FitsByPhaseAndWeather(int phase, int phaseMask, int weatherMask, int weather, bool fits) =>
            Assert.Equal(fits, MomentRules.Fits(phaseMask, phase, weatherMask, weather));

        /// <summary>
        /// An hour's gallop by day on one long road, 12 kinds of 5 variants, every one with a cause: each moment is staged at the distance the
        /// rule says, met when the rider gets there, and the next gap drawn. Every gap is in the day band, no scene comes twice, no kind within
        /// 8 minutes of itself, and the hour holds at least 30 moments.
        /// </summary>
        [Fact]
        public void AnHoursRideMeetsAMomentEveryOneToTwoMinutesWithNoRepeat()
        {
            const int kindsN = 12, variants = 5, n = kindsN * variants;
            var r = new MomentRules(n, kindsN);
            int[] scenes = new int[n], kinds = new int[n];
            float[] w = new float[n];
            for (int i = 0; i < n; i++) { scenes[i] = i; kinds[i] = i / variants; w[i] = 1f + (i % 3); }
            var rnd = new Random(147);
            const float speed = 9f, dt = 0.5f;
            float t = 0f, travelled = 0f, stagedAt = -1f, lastMetClock = 0f;
            int staged = -1, met = 0;
            var metAt = new Dictionary<int, float>();
            var kindAt = new Dictionary<int, float>();
            for (int i = 0; i < 600; i++) r.Advance(dt, speed);   // five minutes in the saddle first: the mean speed has settled
            lastMetClock = r.Clock;
            r.StartGap((float)rnd.NextDouble(), MomentRules.Morning);
            while (t < 3600f)
            {
                t += dt;
                travelled += speed * dt;
                r.Advance(dt, speed);
                if (staged < 0)
                {
                    int pick = r.Choose(scenes, kinds, w, n, t, (float)rnd.NextDouble());
                    Assert.True(pick >= 0, $"no scene allowed at {t:F0} s");
                    staged = pick;
                    stagedAt = travelled + r.StageDistance();
                }
                else if (travelled >= stagedAt)
                {
                    float gap = r.Clock - lastMetClock;
                    if (met > 0) Assert.InRange(gap, 60f - 1f, 120f + 1f);
                    Assert.False(metAt.TryGetValue(staged, out float before) && t - before < MomentRules.SceneRepeat, $"scene {staged} twice in an hour");
                    Assert.False(kindAt.TryGetValue(kinds[staged], out float kb) && t - kb < MomentRules.KindRepeat, $"kind {kinds[staged]} within 8 minutes");
                    metAt[staged] = t;
                    kindAt[kinds[staged]] = t;
                    r.Met(staged, kinds[staged], t);
                    lastMetClock = r.Clock;
                    met++;
                    staged = -1;
                    r.StartGap((float)rnd.NextDouble(), MomentRules.Morning);
                }
            }
            Assert.InRange(met, 30, 60);
        }

        [Fact]
        public void AnExhaustedPoolLeavesTheGapRatherThanRepeat()
        {
            // Two scenes of one kind: after both are met, nothing may be staged for the rest of the hour after the first.
            var r = new MomentRules(2, 1);
            r.Met(0, 0, 0f);
            r.Met(1, 0, 500f);
            Assert.Equal(-1, r.Choose(new[] { 0, 1 }, new[] { 0, 0 }, new[] { 1f, 1f }, 2, 1000f, 0.3f));
            Assert.Equal(0, r.Choose(new[] { 0, 1 }, new[] { 0, 0 }, new[] { 1f, 1f }, 2, 3600f, 0.3f));
        }

        [Fact]
        public void ResetForgetsEverything()
        {
            var r = new MomentRules(1, 1);
            r.Advance(10f, 10f);
            r.StartGap(0.5f, MomentRules.Morning);
            r.Met(0, 0, 5f);
            r.Reset();
            Assert.Equal(0f, r.Clock);
            Assert.Equal(0f, r.GapTarget);
            Assert.True(r.Allowed(0, 0, 5f));
            Assert.Throws<ArgumentException>(() => new MomentRules(0, 1));
        }
    }
}
