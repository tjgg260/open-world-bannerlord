using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The rules of the new-game villager warm start (villager_warmstart, R-159 B1, tools/design/ROAD_TRAFFIC.md), game-free for the xUnit tests.
    /// Native makes a village's villager party only once its storehouse is full, days into a new game (the first trip to or from
    /// Sargot leaves on day 3.4). The warm start runs native's own create-and-send once for each village of the world on a new game:
    /// <list type="bullet">
    /// <item>half the villages send theirs at a stable hour within the first <see cref="Hours"/> game hours;</item>
    /// <item>the other half start theirs part-way along the road to their town, at a stable fraction, out of the player's sight.</item>
    /// </list>
    /// Every draw is a stable hash of the village's id, so a new game in the same world always opens the same way.
    /// </summary>
    public static class VillagerWarmRules
    {
        /// <summary>The departures are spread over this many game hours from the first.</summary>
        public const float Hours = 6f;
        /// <summary>A party started on the road is placed between these fractions of its way.</summary>
        public const float MidFrom = 0.2f, MidTo = 0.8f;
        /// <summary>A party is never placed nearer the player than this (metres): PartyPresence shows parties well inside it.</summary>
        public const float AwayFromPlayer = 1000f;
        /// <summary>Tries at a fraction out of the player's sight before the party leaves from its village instead.</summary>
        public const int Tries = 3;

        /// <summary>The game hour (from the first) at which a village's party leaves, in [0, <see cref="Hours"/>).</summary>
        public static float LeaveHour(string village) => Unit(village, 1) * Hours;

        /// <summary>Whether a village's party starts part-way along its road (about half of them) instead of at its village.</summary>
        public static bool StartsOnTheRoad(string village) => Unit(village, 2) < 0.5f;

        /// <summary>The fraction of the way at which a party starts, one for each try: in [<see cref="MidFrom"/>, <see cref="MidTo"/>).</summary>
        public static float Fraction(string village, int attempt) => MidFrom + Unit(village, 3 + attempt) * (MidTo - MidFrom);

        /// <summary>Whether a party is due: the hours since the warm start began have reached its hour. One placed on the road is due at once.</summary>
        public static bool Due(string village, double hoursSince) => StartsOnTheRoad(village) || hoursSince >= LeaveHour(village);

        /// <summary>Whether a place this far from the player may take a party without it appearing in view.</summary>
        public static bool OutOfSight(float metresFromPlayer) => metresFromPlayer >= AwayFromPlayer;

        /// <summary>The point at a fraction of a polyline's length (clamped to its ends); false for fewer than one point.</summary>
        public static bool PointAlong(IReadOnlyList<float> xs, IReadOnlyList<float> ys, float fraction, out float x, out float y)
        {
            x = y = 0f;
            int n = Math.Min(xs?.Count ?? 0, ys?.Count ?? 0);
            if (n == 0) return false;
            x = xs[0]; y = ys[0];
            if (n == 1) return true;
            float total = 0f;
            for (int i = 1; i < n; i++) total += Len(xs[i] - xs[i - 1], ys[i] - ys[i - 1]);
            float want = Math.Max(0f, Math.Min(1f, fraction)) * total;
            for (int i = 1; i < n; i++)
            {
                float l = Len(xs[i] - xs[i - 1], ys[i] - ys[i - 1]);
                if (want <= l || i == n - 1)
                {
                    float t = l > 1e-6f ? Math.Min(1f, want / l) : 0f;
                    x = xs[i - 1] + (xs[i] - xs[i - 1]) * t;
                    y = ys[i - 1] + (ys[i] - ys[i - 1]) * t;
                    return true;
                }
                want -= l;
            }
            return true;
        }

        private static float Len(float dx, float dy) => (float)Math.Sqrt(dx * dx + dy * dy);

        /// <summary>A number in [0, 1) from a village's id and a salt: a stable hash, not a roll.</summary>
        private static float Unit(string id, int salt)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in id ?? "") h = (h ^ ch) * 16777619;
                h = (h ^ (uint)salt) * 16777619;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }
    }
}
