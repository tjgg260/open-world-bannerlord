using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The world's roads as polylines in scene metres (native_roads_&lt;scene&gt;.tsv: one road per line, "x,y" points
    /// ~4 m apart, written by the world build), with a 256 m grid for the nearest-road look-up. The roadside director
    /// (<see cref="Happenings"/>) uses it to find the road the player is on and a point ahead along it.
    /// </summary>
    internal sealed class RoadLines
    {
        private const float Cell = 256f;

        public readonly List<Vec2[]> Roads = new List<Vec2[]>();
        /// <summary>Distance along each road at each point.</summary>
        public readonly List<float[]> Along = new List<float[]>();
        private readonly Dictionary<long, List<(int Road, int Seg)>> _grid = new Dictionary<long, List<(int, int)>>();
        private readonly Dictionary<long, List<(int Road, bool AtEnd)>> _ends = new Dictionary<long, List<(int, bool)>>();
        private const float EndCell = 32f, JoinMetres = 12f;

        public int Count => Roads.Count;

        public static RoadLines Load(string scene)
        {
            var r = new RoadLines();
            string file = Path.Combine(WorldData.Root, $"native_roads_{scene}.tsv");
            if (!File.Exists(file)) return r;
            CultureInfo inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(file))
            {
                var pts = new List<Vec2>();
                foreach (string tok in line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int c = tok.IndexOf(',');
                    if (c <= 0) continue;
                    if (float.TryParse(tok.Substring(0, c), NumberStyles.Float, inv, out float x) && float.TryParse(tok.Substring(c + 1), NumberStyles.Float, inv, out float y))
                        pts.Add(new Vec2(x, y));
                }
                if (pts.Count >= 2) r.Add(pts.ToArray());
            }
            return r;
        }

        private static long Key(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

        private void Add(Vec2[] pts)
        {
            int road = Roads.Count;
            Roads.Add(pts);
            var along = new float[pts.Length];
            for (int i = 1; i < pts.Length; i++) along[i] = along[i - 1] + (pts[i] - pts[i - 1]).Length;
            Along.Add(along);
            AddEnd(pts[0], road, false);
            AddEnd(pts[pts.Length - 1], road, true);
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vec2 m = (pts[i] + pts[i + 1]) * 0.5f;
                long k = Key((int)Math.Floor(m.x / Cell), (int)Math.Floor(m.y / Cell));
                if (!_grid.TryGetValue(k, out var list)) _grid[k] = list = new List<(int, int)>();
                list.Add((road, i));
            }
        }

        private void AddEnd(Vec2 p, int road, bool atEnd)
        {
            long k = Key((int)Math.Floor(p.x / EndCell), (int)Math.Floor(p.y / EndCell));
            if (!_ends.TryGetValue(k, out var list)) _ends[k] = list = new List<(int, bool)>();
            list.Add((road, atEnd));
        }

        /// <summary>From a distance along a road, the point `metres` on in a direction, carrying on over junctions into the
        /// piece that goes on most nearly straight (the world's roads come in pieces from junction to junction, 630 m on
        /// average). False when the road ends first: the out values are then where it ends.</summary>
        public bool Walk(int road, float along, int dir, float metres, out int endRoad, out float endAlong, out int endDir)
        {
            endRoad = road;
            endAlong = along;
            endDir = dir;
            float left = metres;
            for (int hop = 0; hop < 16; hop++)
            {
                float room = endDir > 0 ? Length(endRoad) - endAlong : endAlong;
                if (room >= left)
                {
                    endAlong += endDir * left;
                    return true;
                }
                left -= room;
                endAlong = endDir > 0 ? Length(endRoad) : 0f;
                Vec2 at = PointAt(endRoad, endAlong, out Vec2 heading);
                if (endDir < 0) heading = -heading;
                int nextRoad = -1;
                bool nextAtEnd = false;
                float best = -0.2f;   // (no turning back on oneself)
                int cx = (int)Math.Floor(at.x / EndCell), cy = (int)Math.Floor(at.y / EndCell);
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (!_ends.TryGetValue(Key(cx + dx, cy + dy), out var list)) continue;
                        foreach ((int Road, bool AtEnd) e in list)
                        {
                            if (e.Road == endRoad) continue;
                            float len = Length(e.Road);
                            if ((PointAt(e.Road, e.AtEnd ? len : 0f, out _) - at).Length > JoinMetres) continue;
                            PointAt(e.Road, e.AtEnd ? len - 1f : 1f, out Vec2 h);
                            float straight = Vec2.DotProduct(e.AtEnd ? -h : h, heading);
                            if (straight > best) { best = straight; nextRoad = e.Road; nextAtEnd = e.AtEnd; }
                        }
                    }
                }
                if (nextRoad < 0) return false;
                endRoad = nextRoad;
                endAlong = nextAtEnd ? Length(nextRoad) : 0f;
                endDir = nextAtEnd ? -1 : 1;
            }
            return false;
        }

        /// <summary>At a road piece's end (<paramref name="fromEnd"/>: its far end, else its start), the piece joined there whose other
        /// end lies nearest <paramref name="goal"/>, not <paramref name="skip"/>. <paramref name="nextFromEnd"/>: the join is at that
        /// piece's far end (walk it backwards). False when nothing joins there.</summary>
        public bool NextToward(int road, bool fromEnd, Vec2 goal, int skip, out int next, out bool nextFromEnd)
        {
            next = -1;
            nextFromEnd = false;
            Vec2 at = PointAt(road, fromEnd ? Length(road) : 0f, out _);
            float best = float.MaxValue;
            int cx = (int)Math.Floor(at.x / EndCell), cy = (int)Math.Floor(at.y / EndCell);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (!_ends.TryGetValue(Key(cx + dx, cy + dy), out var list)) continue;
                    foreach ((int Road, bool AtEnd) e in list)
                    {
                        if (e.Road == road || e.Road == skip) continue;
                        float len = Length(e.Road);
                        if ((PointAt(e.Road, e.AtEnd ? len : 0f, out _) - at).Length > JoinMetres) continue;
                        float d = (PointAt(e.Road, e.AtEnd ? 0f : len, out _) - goal).Length;
                        if (d < best) { best = d; next = e.Road; nextFromEnd = e.AtEnd; }
                    }
                }
            }
            return next >= 0;
        }

        /// <summary>The nearest road point within maxDistance: its road, and its distance along that road.</summary>
        public bool Nearest(Vec2 p, float maxDistance, out int road, out float along, out float distance)
        {
            road = -1;
            along = 0f;
            distance = float.MaxValue;
            int cx = (int)Math.Floor(p.x / Cell), cy = (int)Math.Floor(p.y / Cell);
            int r = (int)Math.Ceiling(maxDistance / Cell);
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (!_grid.TryGetValue(Key(cx + dx, cy + dy), out var list)) continue;
                    foreach ((int Road, int Seg) s in list)
                    {
                        Vec2 a = Roads[s.Road][s.Seg], b = Roads[s.Road][s.Seg + 1];
                        Vec2 ab = b - a;
                        float len2 = ab.LengthSquared;
                        float t = len2 > 0.0001f ? MathF.Clamp(Vec2.DotProduct(p - a, ab) / len2, 0f, 1f) : 0f;
                        float d = (a + ab * t - p).Length;
                        if (d < distance && d <= maxDistance)
                        {
                            distance = d;
                            road = s.Road;
                            along = Along[s.Road][s.Seg] + (float)Math.Sqrt(len2) * t;
                        }
                    }
                }
            }
            return road >= 0;
        }

        public float Length(int road) => Along[road][Along[road].Length - 1];

        /// <summary>The point at a distance along a road (clamped to its ends), and the road's heading there.</summary>
        public Vec2 PointAt(int road, float along, out Vec2 heading)
        {
            Vec2[] pts = Roads[road];
            float[] a = Along[road];
            along = MathF.Clamp(along, 0f, a[a.Length - 1]);
            int lo = 0, hi = a.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (a[mid] <= along) lo = mid; else hi = mid;
            }
            float seg = a[hi] - a[lo];
            heading = (pts[hi] - pts[lo]).Normalized();
            return seg > 0.0001f ? pts[lo] + (pts[hi] - pts[lo]) * ((along - a[lo]) / seg) : pts[lo];
        }
    }
}
