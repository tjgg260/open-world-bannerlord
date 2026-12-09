using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// roads_move (R-125): a village party on a road walks in knots of people with a gap between, not one clump, so a rider meets its
    /// people over a stretch of the road. Game-free (xUnit RoadKnotsTests); the men and the campaign party are what they were.
    /// </summary>
    public static class RoadKnots
    {
        /// <summary>From this many people; the longest the knots may stretch the party; the ranks' step inside a knot; keep right, metres.</summary>
        public const int From = 12, Most = 5;
        public const float MaxLength = 200f, Step = 2.6f, MaxGap = 45f, MinGap = 15f, KeepRight = 0.8f;

        public static int Count(int people) => people < From ? 1 : Math.Min(Most, 3 + (people - From) / 10);

        /// <summary>The knot of the i-th person of n: equal shares, in order.</summary>
        public static int Of(int i, int n)
        {
            int k = Count(n);
            return Math.Min(k - 1, i * k / Math.Max(1, n));
        }

        /// <summary>Metres behind the head of the i-th of n (u in 0..1: his own scatter).</summary>
        public static float Back(int i, int n, float u)
        {
            int knots = Count(n);
            if (knots == 1) return (i / 2) * Step + u;
            int knot = Of(i, n), first = (knot * n + knots - 1) / knots;
            return knot * Pitch(n) + ((i - first) / 2) * Step + u;
        }

        /// <summary>From one knot's head to the next.</summary>
        public static float Pitch(int n)
        {
            int knots = Count(n);
            float body = KnotLength(n), room = (MaxLength - body) / Math.Max(1, knots - 1);
            return Math.Min(body + MaxGap, Math.Max(body + MinGap, room));
        }

        /// <summary>The length of one knot.</summary>
        public static float KnotLength(int n)
        {
            int each = (n + Count(n) - 1) / Count(n);
            return ((each + 1) / 2) * Step;
        }

        /// <summary>The whole party's length.</summary>
        public static float Length(int n) => Count(n) == 1 ? (n / 2 + 1) * Step : (Count(n) - 1) * Pitch(n) + KnotLength(n);

        // ---- D059: a column keeps to the road's width, never onto the crop beside it

        /// <summary>A man's centre stays this far inside the painted edge (his own half-width and a hand's breadth).</summary>
        public const float EdgeMargin = 0.5f;

        /// <summary>The painted half-width of a road of this tier, metres, as tools/world/native_ground.py ROAD_STRIPS lays it
        /// (tier 1 3.5, tier 2 2.0, tier 3 1.4); an unknown tier counts as the narrowest.</summary>
        public static float HalfWidth(int tier) => tier == 1 ? 3.5f : tier == 2 ? 2.0f : 1.4f;

        /// <summary>How far from the centre line a man may walk on this tier.</summary>
        public static float Room(int tier) => Math.Max(0f, HalfWidth(tier) - EdgeMargin);

        /// <summary>How many files abreast fit on the road at this file spacing, at most <paramref name="most"/>, at least one:
        /// a narrow road strings the column out rather than spill it over the edge.</summary>
        public static int Files(int tier, float file, int most)
        {
            int fit = 1 + (int)(2f * Room(tier) / Math.Max(0.1f, file) + 1e-4f);
            return Math.Max(1, Math.Min(most, fit));
        }

        /// <summary>A man's place across the road: keep right, then held inside the road's room.</summary>
        public static float Side(int tier, float side, bool keepRight)
        {
            float room = Room(tier);
            if (keepRight) side += KeepRight;
            return side < -room ? -room : side > room ? room : side;
        }

        // ---- D059, the field's end: S5's builder keeps crop off every way (tools/world/land_growth_build.py ROAD_VERGE, 17751423)

        /// <summary>Grass verge past a way's painted half-width before any crop strip or grove, metres (land_growth_build.ROAD_VERGE).</summary>
        public const float Verge = 1.5f;

        /// <summary>No crop texel's centre lies nearer a way's centre line than this (T1 5.0, T2 3.5, T3 2.9 m).</summary>
        public static float VergeReach(int tier) => HalfWidth(tier) + Verge;

        /// <summary>The nearest a crop's paint can come to the centre line: a texel just outside the reach paints half its diagonal
        /// nearer (<paramref name="pitch"/>: the weight map's metres a texel).</summary>
        public static float CropNearest(int tier, float pitch) => VergeReach(tier) - pitch * 0.70710678f;

        /// <summary>A column that runs from one way onto another must fit the narrower (tier 3 is the narrowest; 0 is no road).</summary>
        public static int Narrowest(int a, int b) => a <= 0 ? b : b <= 0 ? a : Math.Max(a, b);

        /// <summary>A way's own vertices (x, y interleaved, head first) as points every <paramref name="step"/> metres of its length,
        /// up to <paramref name="length"/> (the last step may pass it, as many points as the length needs), each one exactly on the
        /// centre line: the distance left over at a bend carries on round it rather than cutting the corner.</summary>
        public static List<float> Resample(float[] xy, float length, float step = 1f)
        {
            var o = new List<float>(2 * ((int)(length / step) + 2));
            if (xy == null || xy.Length < 2) return o;
            o.Add(xy[0]);
            o.Add(xy[1]);
            float need = step, done = 0f;
            for (int k = 2; k + 1 < xy.Length && done < length; k += 2)
            {
                float ax = xy[k - 2], ay = xy[k - 1], dx = xy[k] - ax, dy = xy[k + 1] - ay;
                float d = (float)Math.Sqrt(dx * dx + dy * dy), at = 0f;
                if (d < 1e-6f) continue;
                while (d - at >= need && done < length)
                {
                    at += need;
                    o.Add(ax + dx * (at / d));
                    o.Add(ay + dy * (at / d));
                    done += step;
                    need = step;
                }
                need -= d - at;
            }
            return o;
        }
    }
}
