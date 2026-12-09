using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The rules of the road walkers (road_traffic, R-159, LAND_MODEL step 9, tools/design/ROAD_TRAFFIC.md), game-free for the xUnit tests.
    /// The settlement ledger's trips (<see cref="TrafficTrip"/>; land_trips until a world has a ledger) say which ways ordinary people use
    /// and which way they go; P3's <see cref="RoadLifeRules"/> say how many groups a stretch shows and of what kind, under LAND_MODEL's caps.
    /// A campaign day is about 47 real minutes, so the table is weights, never one walker for each trip.
    /// </summary>
    public static class RoadTrafficRules
    {
        /// <summary>LAND_MODEL's caps for the traffic: at most this many groups and people near the player at once.</summary>
        public const int MaxGroups = 4, MaxAgents = 20;
        /// <summary>Edges within this many metres of the player count; a group is spawned between the next two along its way, and dropped
        /// beyond the last (metres).</summary>
        public const float Near = 600f, SpawnFrom = 400f, SpawnTo = 700f, DropBeyond = 700f;
        /// <summary>The leader's scripted move goes this far ahead along the way (metres); walking speed on foot and with a beast (m/s).</summary>
        public const float Lead = 20f, WalkSpeed = 1.2f, BeastSpeed = 1.0f;
        /// <summary>A group still in view this long after it should have gone is dropped anyway, and logged (seconds).</summary>
        public const float InViewMaxSeconds = 180f;
        /// <summary>The spawn candidates along a way are tried this far apart (metres).</summary>
        public const float SpawnStep = 25f;

        /// <summary>The groups the roads round the player want: the sum of each stretch's expected groups
        /// (<see cref="RoadLifeRules.ExpectedGroups"/>) rounded once, at most <see cref="MaxGroups"/>. Rounding each stretch on its own made
        /// every stretch away from a town want none (0.2 density x a 600 m stretch is under half a group): run 20261202_193334 spawned 0.</summary>
        public static int WantedOf(float expectedSum) =>
            expectedSum <= 0f ? 0 : Math.Min(MaxGroups, (int)Math.Round(expectedSum, MidpointRounding.AwayFromZero));

        /// <summary>Whether a trip walks now: not a campaign journey (a real party), in season (1-4), with departures a day, in its hours.</summary>
        public static bool Active(TrafficTrip t, int season, float hour) =>
            t != null && t.Ours && t.PerDay > 0f && t.InSeason(season) && hour >= t.HourFrom && hour < t.HourTo;

        /// <summary>The edges' polylines chained into one: each turned so it starts at the end of the one before that is nearer, the shared
        /// point kept once. The first is turned to meet the second. Empty for no edges.</summary>
        public static void Chain(IReadOnlyList<float[]> xs, IReadOnlyList<float[]> ys, List<float> outX, List<float> outY)
        {
            outX.Clear(); outY.Clear();
            int n = Math.Min(xs.Count, ys.Count);
            for (int k = 0; k < n; k++)
            {
                float[] ex = xs[k], ey = ys[k];
                if (ex == null || ey == null || ex.Length == 0) continue;
                bool flip;
                if (outX.Count == 0)
                {
                    // The first: its end that is nearer the next edge goes last.
                    int next = k + 1;
                    while (next < n && (xs[next] == null || xs[next].Length == 0)) next++;
                    if (next < n)
                    {
                        float[] nx = xs[next], ny = ys[next];
                        float dStart = Math.Min(D2(ex[0], ey[0], nx[0], ny[0]), D2(ex[0], ey[0], nx[nx.Length - 1], ny[ny.Length - 1]));
                        float dEnd = Math.Min(D2(ex[ex.Length - 1], ey[ex.Length - 1], nx[0], ny[0]), D2(ex[ex.Length - 1], ey[ex.Length - 1], nx[nx.Length - 1], ny[ny.Length - 1]));
                        flip = dStart < dEnd;
                    }
                    else flip = false;
                }
                else
                {
                    float lx = outX[outX.Count - 1], ly = outY[outY.Count - 1];
                    flip = D2(lx, ly, ex[ex.Length - 1], ey[ex.Length - 1]) < D2(lx, ly, ex[0], ey[0]);
                }
                for (int i = 0; i < ex.Length; i++)
                {
                    int j = flip ? ex.Length - 1 - i : i;
                    if (outX.Count > 0 && D2(outX[outX.Count - 1], outY[outY.Count - 1], ex[j], ey[j]) < 0.01f) continue;
                    outX.Add(ex[j]); outY.Add(ey[j]);
                }
            }
        }

        /// <summary>A weighted pick: the index whose share of the weights' sum holds the seed's draw; -1 when no weight is above 0.</summary>
        public static int Pick(IReadOnlyList<float> weights, uint seed)
        {
            float sum = 0f;
            for (int i = 0; i < weights.Count; i++) if (weights[i] > 0f) sum += weights[i];
            if (sum <= 0f) return -1;
            float r = (seed % 1000003u) / 1000003f * sum;
            int last = -1;
            for (int i = 0; i < weights.Count; i++)
            {
                if (weights[i] <= 0f) continue;
                last = i;
                if (r < weights[i]) return i;
                r -= weights[i];
            }
            return last;
        }

        /// <summary>The metres along a polyline at each point (0 at the first).</summary>
        public static float[] Cumulative(IReadOnlyList<float> xs, IReadOnlyList<float> ys)
        {
            var c = new float[xs.Count];
            for (int i = 1; i < xs.Count; i++) c[i] = c[i - 1] + (float)Math.Sqrt(D2(xs[i - 1], ys[i - 1], xs[i], ys[i]));
            return c;
        }

        /// <summary>The point at a distance along a polyline (clamped to its ends).</summary>
        public static void At(IReadOnlyList<float> xs, IReadOnlyList<float> ys, float[] cum, float along, out float x, out float y)
        {
            int n = xs.Count;
            if (n == 0) { x = y = 0f; return; }
            if (along <= 0f || n == 1) { x = xs[0]; y = ys[0]; return; }
            if (along >= cum[n - 1]) { x = xs[n - 1]; y = ys[n - 1]; return; }
            int i = 1;
            while (i < n - 1 && cum[i] < along) i++;
            float l = cum[i] - cum[i - 1], t = l > 1e-6f ? (along - cum[i - 1]) / l : 0f;
            x = xs[i - 1] + (xs[i] - xs[i - 1]) * t;
            y = ys[i - 1] + (ys[i] - ys[i - 1]) * t;
        }

        /// <summary>Where a group may be spawned on its way: the distances along it, every <see cref="SpawnStep"/> m, whose point is between
        /// <see cref="SpawnFrom"/> and <see cref="SpawnTo"/> m from the player in a straight line, and not in the last
        /// <see cref="SpawnFrom"/> m of the way (it would arrive at once). Nearest the player's own place along the way first, so a group
        /// is met soon.</summary>
        public static List<float> SpawnSpots(IReadOnlyList<float> xs, IReadOnlyList<float> ys, float[] cum, float px, float py)
        {
            var o = new List<(float Score, float Along)>();
            int n = xs.Count;
            if (n < 2) return new List<float>();
            float end = cum[n - 1] - SpawnFrom;
            for (float s = 0f; s <= end; s += SpawnStep)
            {
                At(xs, ys, cum, s, out float x, out float y);
                float d = (float)Math.Sqrt(D2(x, y, px, py));
                if (d >= SpawnFrom && d <= SpawnTo) o.Add((d, s));
            }
            o.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : a.Along.CompareTo(b.Along));
            var r = new List<float>(o.Count);
            foreach (var t in o) r.Add(t.Along);
            return r;
        }

        /// <summary>The group a trip makes, by the ledger's purpose: garrison and levy errands are the messenger; wood and mill the carter;
        /// a pilgrim the pilgrims; field, grazing, water and work trips the baskets; kin, home, church and the rest carters, pedlars,
        /// baskets or pilgrims by P3's roll (its messenger, by day, becomes baskets: the messenger is the castle's).</summary>
        public static LocalKind Kind(string purpose, uint seed, int phase)
        {
            switch (purpose)
            {
                case "garrison": case "levy": return LocalKind.Messenger;
                case "wood": case "mill": return LocalKind.Carter;
                case "pilgrim": return LocalKind.Pilgrims;
                case "field": case "grazing": case "water": case "work": return LocalKind.Basket;
            }
            LocalKind k = RoadLifeRules.KindFor(seed, phase);
            return k == LocalKind.Messenger ? LocalKind.Basket : k;
        }

        /// <summary>Whether a group leads a mule: the carter always, others when their trip carries beasts.</summary>
        public static bool Beast(LocalKind kind, int tripBeasts) => kind == LocalKind.Carter || tripBeasts > 0;

        /// <summary>Whether another group of this size fits under the caps.</summary>
        public static bool Fits(int groups, int agents, int size, int groupCap, int agentCap) => groups < groupCap && agents + size <= agentCap;

        private static float D2(float ax, float ay, float bx, float by) => (ax - bx) * (ax - bx) + (ay - by) * (ay - by);
    }
}
