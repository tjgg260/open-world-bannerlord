using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// The health arithmetic of a fist fight (FistFights, fist_fights_damage), apart from the game so the xUnit project compiles it (FistFightRulesTests): the fighters are immortal
    /// and an immortal agent takes no health off from a blow, so the blow's own damage is taken off by hand, never below 1 (or below what he had, if that was less), and a fighter
    /// is out at a quarter of his health limit.
    /// </summary>
    public static class FistFightRules
    {
        public const float OutAt = 0.25f;

        /// <summary>The health after a blow of <paramref name="damage"/>: never below 1 (a man already under 1 keeps what he has), unchanged by no damage.</summary>
        public static float After(float health, int damage)
        {
            if (damage <= 0) return health;
            return Math.Max(Math.Min(health, 1f), health - damage);
        }

        /// <summary>Whether a fighter is out: at or under a quarter of his health limit.</summary>
        public static bool IsOut(float health, float healthLimit) => health <= healthLimit * OutAt;

        /// <summary>Blows it takes to put a man of <paramref name="healthLimit"/> out when each does <paramref name="damage"/>.</summary>
        public static int BlowsToPutOut(float healthLimit, int damage) => damage <= 0 ? int.MaxValue : (int)Math.Ceiling((healthLimit - healthLimit * OutAt) / damage);
    }
}
