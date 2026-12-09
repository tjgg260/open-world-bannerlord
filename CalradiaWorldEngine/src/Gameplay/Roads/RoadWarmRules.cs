using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// The rules of ai_road_warmstart (R-159 part A, tools/design/ROAD_TRAFFIC.md), game-free so the xUnit tests reach them:
    /// <list type="bullet">
    /// <item>which road legs are built at the load (every pair of gate nodes, nearest first);</item>
    /// <item>the reversed leg (the same road, published for the other way at no cost);</item>
    /// <item>the walk onto and off the road along native's own path when the straight line is not walkable: its points
    /// and its time against native's way.</item>
    /// </list>
    /// </summary>
    public static class RoadWarmRules
    {
        /// <summary>The build budget a frame while the loading screen is up (ms). A load's frames are not play frames; the
        /// streamers keep their own boosted budget beside it.</summary>
        public const double ScreenBudgetMs = 8.0;

        /// <summary>A node pair's key in RoadRouting's leg table: from in the high half, to in the low.</summary>
        public static long Key(int from, int to) => ((long)from << 32) | (uint)to;

        /// <summary>Every unordered pair of the given nodes (a lower id first), nearest pair first; ties by the ids, so the order is the
        /// same on every machine. A node listed twice counts once.</summary>
        public static List<(int A, int B)> Pairs(IReadOnlyList<int> ids, IReadOnlyList<float> xs, IReadOnlyList<float> ys)
        {
            var seen = new HashSet<int>();
            var at = new List<int>();
            for (int i = 0; i < ids.Count; i++) if (seen.Add(ids[i])) at.Add(i);
            var all = new List<(float D, int A, int B)>(at.Count * (at.Count - 1) / 2);
            for (int p = 0; p < at.Count; p++)
            {
                for (int q = p + 1; q < at.Count; q++)
                {
                    int i = at[p], j = at[q];
                    float dx = xs[i] - xs[j], dy = ys[i] - ys[j];
                    int a = Math.Min(ids[i], ids[j]), b = Math.Max(ids[i], ids[j]);
                    all.Add(((float)Math.Sqrt(dx * dx + dy * dy), a, b));
                }
            }
            all.Sort((u, v) => u.D != v.D ? u.D.CompareTo(v.D) : u.A != v.A ? u.A.CompareTo(v.A) : u.B.CompareTo(v.B));
            var o = new List<(int A, int B)>(all.Count);
            foreach (var t in all) o.Add((t.A, t.B));
            return o;
        }

        /// <summary>A leg's corners the other way round: the same road, and every straight between two corners is the same line, so
        /// what was walkable one way is walkable the other (RoadRouting.Walkable samples the same points either way).</summary>
        public static List<T> Reversed<T>(List<T> corners)
        {
            if (corners == null) return null;
            var o = new List<T>(corners);
            o.Reverse();
            return o;
        }

        /// <summary>How many of native's path points go into the campaign path before the point they lead to: all but its last, which
        /// is that point itself (the join, the leave point or the trip's end). 0 for an empty path.</summary>
        public static int SplicePoints(int pathSize) => Math.Max(0, pathSize - 1);

        /// <summary>The way's time (metres at walking pace) with its straight walks onto and off the road replaced by native's paths.
        /// A walk that stayed straight passes the same number for both.</summary>
        public static float SplicedTime(float wayTime, float straightOnto, float pathOnto, float straightOff, float pathOff) =>
            wayTime - straightOnto + pathOnto - straightOff + pathOff;

        /// <summary>Whether the road's points, both splices and native's kept points fit a campaign path of at most max points.</summary>
        public static bool Fits(int road, int onto, int off, int rest, int max) => road + onto + off + rest <= max;
    }
}
