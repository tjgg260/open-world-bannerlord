using System;
using CalradiaWorldEngine.Gameplay.Sieges;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>A long siege on the campaign map: the garrison's surrender (SurrenderRules) and the camp's fever and desertion
    /// (AttritionRules), both moved out of their behaviours unchanged. The "as before" tests run the old inline expressions.</summary>
    public class SiegeCampaignRulesTests
    {
        // ---- surrender ----

        [Theory]
        [InlineData(0f, 200, 100, false, false, -0.05f)]           // two to one, fed, no blockade: nothing but the -5 %
        [InlineData(1f, 200, 100, false, false, 0.07f)]            // a day starving
        [InlineData(0f, 300, 100, false, false, 0.07f)]            // three to one
        [InlineData(0f, 100, 100, false, false, -0.17f)]           // even odds count against
        [InlineData(0f, 200, 100, true, true, 0.20f)]              // stores empty and a blockade
        [InlineData(5f, 1000, 0, true, true, 120.56f)]     // no garrison counted: the odds over 1 man
        public void Surrender_chance_before_the_clamp(float starving, int besiegers, int garrison, bool empty, bool blockade, float want)
        {
            Assert.Equal(want, SurrenderRules.ChanceUnclamped(starving, besiegers, garrison, empty, blockade), 3);
        }

        [Fact]
        public void Surrender_chance_as_before()
        {
            var rng = new Random(4);
            for (int i = 0; i < 50_000; i++)
            {
                float starving = (float)rng.NextDouble() * 20f;
                int besiegers = rng.Next(0, 3000), garrison = Math.Max(1, rng.Next(0, 800));
                bool empty = rng.Next(2) == 0, blockade = rng.Next(2) == 0;
                float odds = besiegers / (float)garrison;
                float old = 0.12f * starving + 0.12f * (odds - 2f) + (empty ? 0.15f : 0f) + (blockade ? 0.1f : 0f) - 0.05f;
                Assert.Equal(old, SurrenderRules.ChanceUnclamped(starving, besiegers, garrison, empty, blockade));
            }
        }

        [Theory]
        [InlineData(5f, false, 5f)]
        [InlineData(5f, true, 3f)]     // a blockaded port gives up two days sooner
        [InlineData(2f, true, 1f)]     // never sooner than a day
        [InlineData(0f, false, 1f)]
        public void Days_before_terms(float setting, bool blockade, float want)
        {
            Assert.Equal(want, SurrenderRules.DaysBeforeTerms(setting, blockade));
        }

        [Theory]
        [InlineData(14.9f, 10f, 5f, false, false)]
        [InlineData(15f, 10f, 5f, false, true)]
        [InlineData(20f, 10f, 5f, true, false)]   // once a siege
        public void Terms_are_offered_once_after_the_days(float today, float since, float days, bool offered, bool want)
        {
            Assert.Equal(want, SurrenderRules.OffersTerms(today, since, days, offered));
        }

        // ---- fever ----

        [Theory]
        [InlineData(6.0, false, false, false, -1, 0.004f)]    // day 6: the first day of risk
        [InlineData(10.0, false, false, false, -1, 0.02f)]
        [InlineData(13.0, false, false, false, -1, 0.03f)]    // capped at 3 %
        [InlineData(40.0, false, false, false, -1, 0.03f)]
        [InlineData(40.0, true, true, false, -1, 0.045f)]     // besiegers short of food: half again
        [InlineData(40.0, false, true, false, -1, 0.06f)]     // a garrison with empty stores: doubled
        [InlineData(40.0, false, true, true, -1, 0.09f)]      // and a harsh season: half again
        [InlineData(40.0, false, false, false, 0, 0.03f)]     // a surgeon with no medicine
        [InlineData(40.0, false, false, false, 150, 0.021f)]  // 150 medicine: 30 % less
        [InlineData(40.0, false, false, false, 400, 0.012f)]  // at most 60 % less
        public void Fever_risk(double days, bool besieger, bool shortOfFood, bool harsh, int medicine, float want)
        {
            Assert.Equal(want, AttritionRules.Risk(days, besieger, shortOfFood, harsh, medicine), 5);
        }

        [Fact]
        public void Fever_risk_and_sick_as_before()
        {
            var rng = new Random(6);
            for (int i = 0; i < 50_000; i++)
            {
                double days = 6 + rng.NextDouble() * 60;
                bool besieger = rng.Next(2) == 0, shortOfFood = rng.Next(2) == 0, harsh = rng.Next(2) == 0;
                int medicine = rng.Next(-1, 400);
                float old = Math.Min(0.03f, 0.004f * (float)(days - 6 + 1));
                if (shortOfFood) old *= besieger ? 1.5f : 2f;
                if (harsh) old *= 1.5f;
                if (medicine >= 0) old *= 1f - Math.Min(0.6f, medicine / 500f);
                float risk = AttritionRules.Risk(days, besieger, shortOfFood, harsh, medicine);
                Assert.Equal(old, risk);
                int healthy = rng.Next(10, 3000);
                float roll = (float)rng.NextDouble();
                int oldSick = Math.Min((int)Math.Floor(healthy * old) + (roll < healthy * old % 1f ? 1 : 0), 25);
                Assert.Equal(oldSick, AttritionRules.Sick(healthy, risk, roll));
            }
        }

        [Theory]
        [InlineData(100, 0.03f, 0.99f, 3)]     // exactly 3 men: no fraction
        [InlineData(150, 0.03f, 0.49f, 5)]     // 4.5: the roll under the half adds one
        [InlineData(150, 0.03f, 0.51f, 4)]
        [InlineData(3000, 0.09f, 0f, 25)]      // at most 25 a day
        [InlineData(10, 0.004f, 0.5f, 0)]
        public void Sick_men(int healthy, float risk, float roll, int want)
        {
            Assert.Equal(want, AttritionRules.Sick(healthy, risk, roll));
        }

        [Theory]
        [InlineData(true, 9.0, 24f, 21, 1)]
        [InlineData(true, 9.0, 24f, 450, 4)]     // one in a hundred
        [InlineData(true, 8.0, 10f, 450, 0)]     // not before day 8 is over
        [InlineData(true, 9.0, 25f, 450, 0)]     // morale 25 holds
        [InlineData(true, 9.0, 10f, 20, 0)]      // 20 healthy or fewer stay
        [InlineData(false, 30.0, 0f, 900, 0)]    // a garrison doesn't desert
        public void Deserters(bool besieger, double days, float morale, int healthy, int want)
        {
            Assert.Equal(want, AttritionRules.Deserters(besieger, days, morale, healthy));
        }
    }
}
