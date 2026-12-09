using System;
using CalradiaWorldEngine.Gameplay.Survival;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>SurvivalRules (moved out of SurvivalBehavior unchanged): the march's fatigue, the horses' fodder, the foragers'
    /// haul and what fatigue costs.</summary>
    public class SurvivalRulesTests
    {
        [Theory]
        [InlineData(false, false, false, 100f / 14f)]
        [InlineData(true, false, false, 150f / 14f)]
        [InlineData(false, true, false, 130f / 14f)]
        [InlineData(true, true, true, 100f / 14f * 1.5f * 1.3f * 1.5f)]
        public void March_rate(bool dark, bool mud, bool thirsty, float want)
        {
            Assert.Equal(want, SurvivalRules.MarchRate(dark, mud, thirsty), 4);
        }

        [Fact]
        public void A_fresh_party_is_full_after_14_hours_of_march()
        {
            float f = 0f, rate = SurvivalRules.MarchRate(false, false, false);
            for (int h = 0; h < 14; h++) f = Math.Min(100f, Math.Max(0f, SurvivalRules.Step(f, true, false, rate, 1f)));
            Assert.Equal(100f, f, 3);
        }

        [Theory]
        [InlineData(50f, false, true, 1f, 37.5f)]    // an hour's rest
        [InlineData(50f, false, false, 1f, 46f)]     // standing
        [InlineData(10f, false, true, 1f, -2.5f)]    // below 0 before the clamp (the camp's foraging adds before it)
        [InlineData(50f, false, true, 0.5f, 43.75f)]
        public void Rest_and_standing(float before, bool moving, bool resting, float hours, float want)
        {
            Assert.Equal(want, SurvivalRules.Step(before, moving, resting, 99f, hours), 4);
        }

        [Fact]
        public void Step_as_before()
        {
            var rng = new Random(12);
            for (int i = 0; i < 20_000; i++)
            {
                float f = (float)rng.NextDouble() * 100f, h = (float)rng.NextDouble() * 1.5f;
                bool dark = rng.Next(2) == 0, mud = rng.Next(2) == 0, thirsty = rng.Next(2) == 0;
                int mode = rng.Next(3);
                float old = f;
                if (mode == 0)
                {
                    float rate = 100f / 14f;
                    if (dark) rate *= 1.5f;
                    if (mud) rate *= 1.3f;
                    if (thirsty) rate *= 1.5f;
                    old += rate * h;
                }
                else if (mode == 1) old -= 12.5f * h;
                else old -= 4f * h;
                Assert.Equal(old, SurvivalRules.Step(f, mode == 0, mode == 1, SurvivalRules.MarchRate(dark, mud, thirsty), h));
            }
        }

        [Theory]
        [InlineData(20f, 26f, true)]     // into "tiring"
        [InlineData(26f, 30f, false)]    // the same quarter
        [InlineData(74f, 75f, true)]
        [InlineData(80f, 70f, false)]    // falling: no message
        [InlineData(99f, 100f, true)]    // 100 is a quarter of its own
        public void Warn_on_a_rise_into_a_new_quarter(float before, float after, bool warn)
        {
            Assert.Equal(warn, SurvivalRules.WarnOnRise(before, after));
        }

        [Theory]
        [InlineData(0f, "fresh")]
        [InlineData(24.9f, "fresh")]
        [InlineData(25f, "tiring")]
        [InlineData(50f, "tired")]
        [InlineData(75f, "exhausted")]
        [InlineData(100f, "exhausted")]
        public void Words(float f, string word)
        {
            Assert.Equal(word, SurvivalRules.Word(f));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(6, 1)]
        [InlineData(7, 2)]
        [InlineData(60, 10)]
        public void Grain_for_horses(int mounts, int grain)
        {
            Assert.Equal(grain, SurvivalRules.GrainNeeded(mounts));
        }

        [Theory]
        [InlineData(0, false, 1)]
        [InlineData(2, false, 3)]
        [InlineData(3, false, 3)]   // at most 3 days short
        [InlineData(3, true, 2)]    // a day fed: one back
        [InlineData(0, true, 0)]
        public void Fodder_days(int before, bool fed, int after)
        {
            Assert.Equal(after, SurvivalRules.FodderDaysAfter(before, fed));
        }

        [Theory]
        [InlineData(100, false, false, false, false, false, false, 4)]
        [InlineData(10, false, false, false, false, false, false, 1)]    // a small party still brings one
        [InlineData(100, true, false, false, false, false, false, 1)]    // winter: 1.2 -> 1
        [InlineData(100, false, true, true, false, false, true, 9)]      // autumn forest with the perk: 4 * 1.2 * 1.2 * 1.5 = 8.64
        [InlineData(100, false, false, false, true, false, false, 1)]    // desert: 1.2 -> 1
        [InlineData(250, false, false, false, false, true, false, 4)]    // snow: 10 * 0.4
        [InlineData(10, true, false, false, true, false, false, 0)]      // a small party in the winter desert: 0.09 -> nothing
        public void Forage(int men, bool winter, bool autumn, bool forest, bool desert, bool snow, bool perk, int want)
        {
            Assert.Equal(want, SurvivalRules.ForageFood(men, winter, autumn, forest, desert, snow, perk));
        }

        [Fact]
        public void Forage_as_before()
        {
            for (int men = 0; men <= 600; men++)
                for (int s = 0; s < 3; s++)
                    for (int g = 0; g < 4; g++)
                        for (int k = 0; k < 2; k++)
                        {
                            float season = s == 0 ? 0.3f : s == 1 ? 1.2f : 1f;
                            float land = g == 0 ? 1.2f : g == 1 ? 0.3f : g == 2 ? 0.4f : 1f;
                            float perk = k == 1 ? 1.5f : 1f;
                            int old = (int)Math.Round(Math.Max(1f, men / 25f) * season * land * perk);
                            Assert.Equal(old, SurvivalRules.ForageFood(men, s == 0, s == 1, g == 0, g == 1, g == 2, k == 1));
                        }
        }

        [Theory]
        [InlineData(0f, 0, 0f)]
        [InlineData(100f, 0, 0.25f)]
        [InlineData(100f, 3, 0.40f)]   // the most: 25 % and 3 days short
        [InlineData(40f, 1, 0.15f)]
        public void Speed_penalty(float fatigue, int fodder, float want)
        {
            Assert.Equal(want, SurvivalRules.SpeedPenalty(fatigue, fodder), 5);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(55f, 5.5f)]
        [InlineData(100f, 10f)]
        public void Morale_penalty(float fatigue, float want)
        {
            Assert.Equal(want, SurvivalRules.MoralePenalty(fatigue), 5);
        }
    }
}
