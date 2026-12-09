using System;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// party_near_walkers (R-125, army-movement-roads): the men shown near the player have a cap of their own, given out nearest
    /// party first; a party past it shows only its representatives (as the thin tier does), so three lords' hosts meeting the
    /// player at a town's gate cost no more frame than one. The campaign's parties and their routes are untouched: only how many
    /// of a party's men walk in the world. Game-free (xUnit ShownCapTests).
    /// Why: run 20261123_182144 (Sim, rm89v5b), 328 men within 300 m at 600-800 m out of Sargot, three lords' parties: the
    /// 360-720 m window mean 25.5 / p95 44.2 ms against 15.9 / 20.6 with 179 men (20261123_135258).
    /// </summary>
    public static class ShownCap
    {
        /// <summary>Representatives a party keeps whatever the cap, as the thin tier: 3, and one more a 40 men, at most 10.</summary>
        public static int Representatives(int men) => Math.Min(men, Math.Max(3, Math.Min(10, 3 + men / 40)));

        /// <summary>How many of the <paramref name="want"/> men of a party in the full tier are shown, given what is left of the near
        /// cap (<paramref name="nearLeft"/>, taken from); a cap of 0 or less (switch off) shows them all.</summary>
        public static int Share(int want, int cap, ref int nearLeft)
        {
            if (cap <= 0) return want;
            // The nearest host is shown whole, whatever its size (a 221-man host shown as ten reads wrong when it is in sight);
            // those behind it share what is left, down to their representatives.
            int keep = nearLeft >= cap ? want : Math.Min(want, Math.Max(Representatives(want), nearLeft));
            nearLeft = Math.Max(0, nearLeft - keep);
            return keep;
        }
    }
}
