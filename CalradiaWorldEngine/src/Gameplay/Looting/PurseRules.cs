using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Looting
{
    /// <summary>
    /// The battle's held gold laid in purses on the enemy fallen (LootField.LayPurses' rules, moved here unchanged so
    /// tools/tests can check them): about one purse per 25 denars, at most one per body, at least one; each purse a weighted
    /// share; the last takes what is left, so the purses always add up to the native amount.
    /// </summary>
    public static class PurseRules
    {
        /// <summary>How many purses for this much gold over this many bodies.</summary>
        public static int Count(int gold, int bodies) => Math.Max(1, Math.Min(bodies, gold / 25));

        /// <summary>Each purse's gold for the given weights (one per purse, each 0.5..1.5 in the game).</summary>
        public static int[] Shares(int gold, IList<float> weights)
        {
            float total = 0f;
            foreach (float w in weights) total += w;
            var shares = new int[weights.Count];
            int left = gold;
            for (int k = 0; k < weights.Count; k++)
            {
                int share = k == weights.Count - 1 ? left : Math.Min(left, Math.Max(1, (int)(gold * weights[k] / total)));
                shares[k] = share;
                left -= share;
            }
            return shares;
        }
    }
}
