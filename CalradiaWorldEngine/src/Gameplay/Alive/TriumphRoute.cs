using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The avenue a triumph takes (CITIES_1200.md 4.6): a polyline from the gate the column enters by to the keep's door, with its length,
    /// the places a forum or stand stands at, and the street's half width. From the plan's `native_triumph_&lt;world&gt;.tsv` where the town
    /// has rows (tab separated: <code>settlement  index  x  y  z  kind  [half_width]</code>, kind gate, way, forum, stand or keep; the world
    /// builder writes them from the plan's `triumph` waypoints once the Mese exists); else any street of the town's spots: the shortest way
    /// along the spots, 22 m at most between two, from the gate farthest from the keep to the keep's door (or the town's middle), smoothed.
    /// </summary>
    internal sealed class TriumphRoute
    {
        public readonly List<Vec3> Points = new List<Vec3>();
        public readonly List<float> At = new List<float>();   // cumulative distance of each point
        public readonly List<float> Forums = new List<float>();   // distances of the fora and stands
        public float HalfWidth = 4f;
        public bool FromPlan;

        public float Length => At.Count == 0 ? 0f : At[At.Count - 1];

        /// <summary>The point at a distance along the route (clamped to its ends) and the direction of travel there.</summary>
        public Vec3 Sample(float s, out Vec2 dir)
        {
            dir = new Vec2(1f, 0f);
            if (Points.Count == 0) return Vec3.Invalid;
            if (Points.Count == 1) return Points[0];
            s = Math.Max(0f, Math.Min(Length, s));
            int i = 0, hi = At.Count - 1;
            while (i < hi - 1)
            {
                int mid = (i + hi) / 2;
                if (At[mid] <= s) i = mid; else hi = mid;
            }
            float span = Math.Max(0.01f, At[i + 1] - At[i]);
            float t = (s - At[i]) / span;
            Vec3 a = Points[i], b = Points[i + 1];
            Vec2 d = (b - a).AsVec2;
            dir = d.LengthSquared > 1e-4f ? d.Normalized() : new Vec2(1f, 0f);
            return new Vec3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
        }

        /// <summary>The distance along the route nearest a point.</summary>
        public float Project(Vec2 p)
        {
            float best = float.MaxValue, bs = 0f;
            for (int i = 0; i + 1 < Points.Count; i++)
            {
                Vec2 a = Points[i].AsVec2, b = Points[i + 1].AsVec2, ab = b - a;
                float len2 = ab.LengthSquared;
                float t = len2 < 1e-4f ? 0f : Math.Max(0f, Math.Min(1f, Vec2.DotProduct(p - a, ab) / len2));
                float d = (a + ab * t - p).LengthSquared;
                if (d < best) { best = d; bs = At[i] + (At[i + 1] - At[i]) * t; }
            }
            return bs;
        }

        private void Add(Vec3 p)
        {
            At.Add(Points.Count == 0 ? 0f : At[At.Count - 1] + (p - Points[Points.Count - 1]).AsVec2.Length);
            Points.Add(p);
        }

        /// <summary>The route of a town, or null while it has no way (no plan rows, too few spots).</summary>
        public static TriumphRoute For(Mission m, Settlement town, NativeSettlementLoader loader, List<Spot> spots)
        {
            TriumphRoute r = FromFile(m, town.StringId);
            if (r != null) return r;
            return FromSpots(m, town, loader, spots);
        }

        /// <summary>Whether the town has plan rows for a triumph (a stand-in is staged while its capital has none).</summary>
        public static bool HasPlan(Mission m, string settlementId)
        {
            string path = Path.Combine(WorldData.Root, $"native_triumph_{m.SceneName}.tsv");
            if (!File.Exists(path)) return false;
            return File.ReadLines(path).Any(l => l.StartsWith(settlementId + "\t"));
        }

        private static TriumphRoute FromFile(Mission m, string id)
        {
            string path = Path.Combine(WorldData.Root, $"native_triumph_{m.SceneName}.tsv");
            if (!File.Exists(path)) return null;
            var inv = CultureInfo.InvariantCulture;
            var rows = new List<(int Index, Vec3 P, string Kind, float Half)>();
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 6 || f[0] != id) continue;
                if (!int.TryParse(f[1], out int idx) || !float.TryParse(f[2], NumberStyles.Float, inv, out float x) || !float.TryParse(f[3], NumberStyles.Float, inv, out float y) ||
                    !float.TryParse(f[4], NumberStyles.Float, inv, out float z)) continue;
                float half = f.Length > 6 && float.TryParse(f[6], NumberStyles.Float, inv, out float h) ? h : 0f;
                rows.Add((idx, new Vec3(x, y, z), f[5], half));
            }
            if (rows.Count < 2) return null;
            var r = new TriumphRoute { FromPlan = true };
            foreach (var row in rows.OrderBy(x => x.Index))
            {
                r.Add(row.P);
                if (row.Kind == "forum" || row.Kind == "stand") r.Forums.Add(r.Length);
                if (row.Half > 0f) r.HalfWidth = row.Half;
            }
            return r;
        }

        private static TriumphRoute FromSpots(Mission m, Settlement town, NativeSettlementLoader loader, List<Spot> all)
        {
            if (all == null || all.Count < 6) return null;
            Vec2 centre = loader?.Centre(town.StringId) ?? Vec2.Invalid;
            if (!centre.IsValid) centre = AliveSpots.Of(town.StringId, all).Centre;
            var door = Interiors.Interiors.DoorFrame(town.StringId, "lordshall");
            Vec3 goalAt = door != null ? door.Value.Door : new Vec3(centre.x, centre.y, m.Scene.GetTerrainHeight(centre, true));
            List<Vec3> gates = loader?.GatePositions(town.StringId) ?? new List<Vec3>();
            Vec3 startAt = gates.Count > 0 ? gates.OrderByDescending(g => (g.AsVec2 - goalAt.AsVec2).LengthSquared).First() : Vec3.Invalid;
            if (!startAt.IsValid) return null;
            // The spots near the town, the gate and the keep's door as the ends.
            var nodes = new List<Vec3> { startAt };
            nodes.AddRange(all.Where(x => (x.At.AsVec2 - centre).Length < 260f).Select(x => x.At));
            nodes.Add(goalAt);
            int n = nodes.Count, end = n - 1;
            var dist = new float[n];
            var prev = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
            dist[0] = 0f;
            for (float reach = 22f; reach <= 44f; reach += 22f)
            {
                for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; prev[i] = -1; done[i] = false; }
                dist[0] = 0f;
                for (int step = 0; step < n; step++)
                {
                    int u = -1;
                    float best = float.MaxValue;
                    for (int i = 0; i < n; i++) if (!done[i] && dist[i] < best) { best = dist[i]; u = i; }
                    if (u < 0 || u == end) break;
                    done[u] = true;
                    for (int v = 0; v < n; v++)
                    {
                        if (done[v]) continue;
                        float d = (nodes[v].AsVec2 - nodes[u].AsVec2).Length;
                        if (d > reach || d < 0.5f) continue;
                        float nd = dist[u] + d;
                        if (nd < dist[v]) { dist[v] = nd; prev[v] = u; }
                    }
                }
                if (dist[end] < float.MaxValue) break;
            }
            if (dist[end] >= float.MaxValue) return null;
            var path = new List<Vec3>();
            for (int v = end; v >= 0; v = prev[v]) path.Add(nodes[v]);
            path.Reverse();
            // Smoothed (a moving average over three points, twice), then resampled every 3 m.
            for (int pass = 0; pass < 2; pass++)
                for (int i = 1; i + 1 < path.Count; i++)
                    path[i] = new Vec3((path[i - 1].x + path[i].x * 2f + path[i + 1].x) / 4f, (path[i - 1].y + path[i].y * 2f + path[i + 1].y) / 4f, path[i].z);
            var r = new TriumphRoute();
            r.Add(path[0]);
            for (int i = 1; i < path.Count; i++)
            {
                Vec3 a = r.Points[r.Points.Count - 1], b = path[i];
                float len = (b - a).AsVec2.Length;
                int k = (int)(len / 3f);
                for (int j = 1; j <= k; j++) r.Add(new Vec3(a.x + (b.x - a.x) * j / (k + 1f), a.y + (b.y - a.y) * j / (k + 1f), a.z + (b.z - a.z) * j / (k + 1f)));
                if (len > 0.5f) r.Add(b);
            }
            return r.Length < 60f ? null : r;
        }
    }
}
