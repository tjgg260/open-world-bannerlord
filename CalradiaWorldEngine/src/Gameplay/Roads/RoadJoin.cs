using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// roads_move (R-125, tools/design/ROAD_PARTIES.md): where a trip joins a road and leaves it, and the corners of the stretch between
    /// the join and the road's node. Game-free (xUnit RoadJoinTests); nothing here allocates except <see cref="KeepIndices"/>, which
    /// runs once a road when the graph is prepared. A road is its points' distance from the start (cum) and the indices kept by a
    /// 12 m simplification (keep: first and last included, rising).
    /// </summary>
    public static class RoadJoin
    {
        /// <summary>The shortest trip that looks for a road, the trip from which a join may be as far as <see cref="FarJoin"/>.</summary>
        public const float MinTrip = 200f, LongTrip = 1500f, FarJoin = 1500f, MinJoin = 100f;
        /// <summary>A NavigationPath holds 128 points; two are kept spare.</summary>
        public const int MaxPoints = 126;

        /// <summary>How far from each end of a trip a road may be joined: a third of a short trip (S5's run 7: settlements 917 m apart).</summary>
        public static float JoinLimit(float trip) => trip >= LongTrip ? FarJoin : Math.Max(MinJoin, trip / 3f);

        /// <summary>The time (metres at walking pace) along a road from its point i to one of its ends.</summary>
        public static float StretchTime(float[] cum, int i, bool toFrom, float factor) =>
            (toFrom ? cum[i] : cum[cum.Length - 1] - cum[i]) / factor;

        /// <summary>The time along a road between two of its points.</summary>
        public static float BetweenTime(float[] cum, int i, int j, float factor) => Math.Abs(cum[i] - cum[j]) / factor;

        /// <summary>The first place in keep whose index is over i (keep.Length when none).</summary>
        private static int FirstOver(int[] keep, int i)
        {
            int lo = 0, hi = keep.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (keep[mid] > i) hi = mid; else lo = mid + 1;
            }
            return lo;
        }

        /// <summary>The first place in keep whose index is i or over.</summary>
        private static int FirstFrom(int[] keep, int i) => FirstOver(keep, i - 1);

        /// <summary>How many kept points lie strictly between two points of a road (its ends count when they are passed, not reached).</summary>
        public static int CountBetween(int[] keep, int i, int j)
        {
            int a = Math.Min(i, j), b = Math.Max(i, j);
            return Math.Max(0, FirstFrom(keep, b) - FirstOver(keep, a));
        }

        /// <summary>The n-th (from 0) of those points, going from i to j.</summary>
        public static int Between(int[] keep, int i, int j, int n) =>
            i <= j ? keep[FirstOver(keep, i) + n] : keep[FirstFrom(keep, i) - 1 - n];

        /// <summary>Whether a trip takes the road: its time there at most slack x its time by native's way.</summary>
        public static bool Takes(float roadTime, float nativeTime, float slack) => roadTime <= nativeTime * slack;

        /// <summary>Douglas-Peucker at a tolerance: the indices kept, in order.</summary>
        public static int[] KeepIndices(float[] xs, float[] ys, float tolerance)
        {
            int n = xs.Length;
            var keep = new bool[n];
            if (n > 0) keep[0] = keep[n - 1] = true;
            var stack = new Stack<int>();
            if (n > 2) { stack.Push(0); stack.Push(n - 1); }
            while (stack.Count > 0)
            {
                int b = stack.Pop(), a = stack.Pop();
                float dx = xs[b] - xs[a], dy = ys[b] - ys[a], l2 = dx * dx + dy * dy, best = -1f;
                int at = -1;
                for (int i = a + 1; i < b; i++)
                {
                    float px = xs[i] - xs[a], py = ys[i] - ys[a];
                    float t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, (px * dx + py * dy) / l2)) : 0f;
                    float ex = px - dx * t, ey = py - dy * t, d = ex * ex + ey * ey;
                    if (d > best) { best = d; at = i; }
                }
                if (at < 0 || best <= tolerance * tolerance) continue;
                keep[at] = true;
                stack.Push(a); stack.Push(at);
                stack.Push(at); stack.Push(b);
            }
            int count = 0;
            for (int i = 0; i < n; i++) if (keep[i]) count++;
            var outIdx = new int[count];
            for (int i = 0, k = 0; i < n; i++) if (keep[i]) outIdx[k++] = i;
            return outIdx;
        }
    }
}
