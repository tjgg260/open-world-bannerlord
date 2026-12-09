using System;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The pure rules of the village flock's pasture (R-121 week 5, P2, switch pasture_flocks: tools/design/SARGOT_PEOPLE.md): a village's shepherd grazes its flock on one of the nearest pasture furlongs R-122 laid for it,
    /// a different one by day of the year, and no more than three flocks graze round the player at once. No game types, so tests/CalradiaWorldEngine.Tests runs it. The caps are the budget's (3 shepherds and 18 sheep, 21 agents).
    /// </summary>
    public static class PastureRules
    {
        /// <summary>At most this many flocks round the player at once (a shepherd and <see cref="SheepPer"/> sheep each).</summary>
        public const int FlocksNear = 3, SheepPer = 6;

        /// <summary>A flock grazes the nearest this many furlongs of its village in turn, one a day, so a rider who comes by on two days sees the sheep in two places.</summary>
        public const int Rotation = 3;

        /// <summary>A pasture farther than this from the fold (metres) is not walked to between dawn and the morning: the old direction-by-hash pasture is used instead.</summary>
        public const float MaxMetres = 900f;

        /// <summary>A new flock may start while fewer than <see cref="FlocksNear"/> are out.</summary>
        public static bool MayStart(int liveFlocks) => liveFlocks < FlocksNear;

        /// <summary>
        /// The pasture a flock grazes today, as an index into <paramref name="metres"/> (the distance from the fold to each of the village's pasture furlongs, <paramref name="count"/> of them): the nearest <see cref="Rotation"/> within
        /// <see cref="MaxMetres"/> in order of distance, the day picking among them; -1 when none is near enough. Ties go to the lower index, so the same table gives the same answer. Allocation-free.
        /// </summary>
        public static int Pick(float[] metres, int count, int day)
        {
            int kept = Kept(metres, count);
            if (kept == 0) return -1;
            int want = day % kept;
            if (want < 0) want += kept;
            return PickRank(metres, count, want);
        }

        /// <summary>How many furlongs the rotation keeps: the near ones (within <see cref="MaxMetres"/>), at most <see cref="Rotation"/>.</summary>
        public static int Kept(float[] metres, int count)
        {
            if (metres == null || count <= 0) return 0;
            if (count > metres.Length) count = metres.Length;
            int valid = 0;
            for (int i = 0; i < count; i++) if (Near(metres[i])) valid++;
            return Math.Min(valid, Rotation);
        }

        /// <summary>The <paramref name="want"/>-th nearest near furlong (0 the nearest; ties by index), clamped to those kept; -1 when none
        /// (pasture_flocks_seasons asks for the farthest in summer and the nearest in winter: LivestockRules.PastureRank). Allocation-free.</summary>
        public static int PickRank(float[] metres, int count, int want)
        {
            int kept = Kept(metres, count);
            if (kept == 0) return -1;
            if (count > metres.Length) count = metres.Length;
            if (want < 0) want = 0;
            if (want >= kept) want = kept - 1;
            // the want-th nearest, by (distance, index): each pass takes the smallest pair after the last one taken
            int prev = -1;
            for (int rank = 0; rank <= want; rank++)
            {
                int next = -1;
                for (int i = 0; i < count; i++)
                {
                    if (!Near(metres[i])) continue;
                    if (prev >= 0 && !After(metres[i], i, metres[prev], prev)) continue;
                    if (next < 0 || After(metres[next], next, metres[i], i)) next = i;
                }
                prev = next;
            }
            return prev;
        }

        private static bool Near(float m) => m >= 0f && m <= MaxMetres;   // (NaN is neither)

        /// <summary>True when (m, i) comes after (pm, pi) in order of distance, ties by index.</summary>
        private static bool After(float m, int i, float pm, int pi) => m > pm || (m == pm && i > pi);
    }
}
