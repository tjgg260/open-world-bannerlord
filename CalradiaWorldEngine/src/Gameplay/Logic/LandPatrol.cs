using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (ambush_lurks_patrol): the chance a band spends a day on a lonely stretch rather than round its hideout, from what passes there worth robbing a
    /// day: half of them at <see cref="HalfAt"/>, never more than <see cref="Most"/>, none where nobody passes. The busier the stretch, the more of its days a
    /// band spends there; never all bands, never all days. A reasoned rate, not measured: the pair (patrol off and on) shows what it does to robberies.
    /// </summary>
    public static class LandPatrol
    {
        public const float HalfAt = 50f, Most = 0.6f;

        public static float Chance(float passersADay) => passersADay <= 0f || float.IsNaN(passersADay) ? 0f : Math.Min(Most, passersADay / (passersADay + HalfAt));
    }
}
