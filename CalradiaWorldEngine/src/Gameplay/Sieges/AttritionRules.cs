using System;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// A long siege's fever and desertion (SiegeAttrition's daily rules, moved here unchanged so tools/tests can check them).
    /// From day 6 a party's healthy men fall sick at a risk growing 0.4 % a day to at most 3 %: half again for besiegers short
    /// of food, doubled for a garrison with empty stores, half again in summer or winter, less up to 60 % with a surgeon
    /// (medicine / 500). Whole men at that risk, and one more with the fraction's chance; at most 25 a day; none under 10
    /// healthy. Besiegers past day 8 with morale under 25 and over 20 healthy lose a man in a hundred a night (at least one).
    /// </summary>
    public static class AttritionRules
    {
        public const int FromDay = 6, MaxSickADay = 25, MinHealthy = 10;

        /// <summary>The day's fever risk. <paramref name="medicine"/>: the surgeon's skill, or a negative number with no surgeon.</summary>
        public static float Risk(double siegeDays, bool besieger, bool shortOfFood, bool harshSeason, int medicine)
        {
            float risk = Math.Min(0.03f, 0.004f * (float)(siegeDays - FromDay + 1));
            if (shortOfFood) risk *= besieger ? 1.5f : 2f;
            if (harshSeason) risk *= 1.5f;
            if (medicine >= 0) risk *= 1f - Math.Min(0.6f, medicine / 500f);
            return risk;
        }

        /// <summary>The men who fall sick: whole men at the risk, one more when <paramref name="roll"/> (0..1) is under the fraction.</summary>
        public static int Sick(int healthy, float risk, float roll)
        {
            int sick = (int)Math.Floor(healthy * risk) + (roll < healthy * risk % 1f ? 1 : 0);
            return Math.Min(sick, MaxSickADay);
        }

        /// <summary>The men who slip away from a besiegers' camp tonight (0: none).</summary>
        public static int Deserters(bool besieger, double siegeDays, float morale, int healthy) =>
            besieger && siegeDays > 8 && morale < 25f && healthy > 20 ? Math.Max(1, healthy / 100) : 0;
    }
}
