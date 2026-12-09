using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>A settlement where the world placed it (world metres).</summary>
    public sealed class Place
    {
        public Settlement Settlement;
        public string Id, Kind;
        public Vec2 Centre;
        public float Radius;
    }

    /// <summary>
    /// The world's geography as the map and the "where are we" model need it, in world metres:
    /// settlements at our placed centres (native_settlements_&lt;scene&gt;.tsv; hideouts, which the world doesn't place, at
    /// their campaign position) and the world's roads (native_roads_&lt;scene&gt;.tsv: one polyline per line), indexed in
    /// 200 m cells for "is the player on a road".
    /// </summary>
    public static class WorldPlaces
    {
        public static readonly List<Place> All = new List<Place>();
        public static readonly Dictionary<string, Place> ById = new Dictionary<string, Place>();
        private static readonly Dictionary<long, List<(Vec2 A, Vec2 B)>> RoadCells = new Dictionary<long, List<(Vec2, Vec2)>>();
        private const float RoadCell = 200f;
        private static string _loadedFor;
        /// <summary>The campaign the places' Settlement objects belong to (another save or a new game makes new ones).</summary>
        private static readonly WeakReference<Campaign> _loadedCampaign = new WeakReference<Campaign>(null);

        public static void Load(string scene)
        {
            if (_loadedFor == scene && All.Count > 0 && _loadedCampaign.TryGetTarget(out Campaign had) && had == Campaign.Current) return;
            _loadedFor = scene;
            _loadedCampaign.SetTarget(Campaign.Current);
            All.Clear();
            ById.Clear();
            RoadCells.Clear();
            var inv = CultureInfo.InvariantCulture;
            string path = Path.Combine(WorldData.Root, $"native_settlements_{scene}.tsv");
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 7) continue;
                    Settlement s = Settlement.Find(f[0]);
                    if (s == null) continue;
                    var p = new Place { Settlement = s, Id = f[0], Kind = f[1], Centre = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv)), Radius = float.Parse(f[6], inv) };
                    All.Add(p);
                    ById[p.Id] = p;
                }
            }
            foreach (Settlement s in Settlement.All.Where(s => s.IsHideout && !ById.ContainsKey(s.StringId)))
            {
                var p = new Place { Settlement = s, Id = s.StringId, Kind = "hideout", Centre = LivingWorld.MapToScene(s.Position.ToVec2()), Radius = 60f };
                All.Add(p);
                ById[p.Id] = p;
            }
            string roads = Path.Combine(WorldData.Root, $"native_roads_{scene}.tsv");
            int segs = 0;
            if (File.Exists(roads))
            {
                foreach (string line in File.ReadAllLines(roads))
                {
                    Vec2? last = null;
                    foreach (string tok in line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int c = tok.IndexOf(',');
                        if (c < 0 || !float.TryParse(tok.Substring(0, c), NumberStyles.Float, inv, out float x) ||
                            !float.TryParse(tok.Substring(c + 1), NumberStyles.Float, inv, out float y)) continue;
                        var p = new Vec2(x, y);
                        if (last.HasValue && (p - last.Value).LengthSquared > 1f)
                        {
                            AddSegment(last.Value, p);
                            segs++;
                            last = p;
                        }
                        else if (!last.HasValue) last = p;
                    }
                }
            }
            Log.Info($"world map: {All.Count} places ({All.Count(p => p.Kind == "hideout")} hideouts at their campaign position), {segs} road segments");
        }

        private static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        private static void AddSegment(Vec2 a, Vec2 b)
        {
            int i0 = (int)Math.Floor(Math.Min(a.x, b.x) / RoadCell), i1 = (int)Math.Floor(Math.Max(a.x, b.x) / RoadCell);
            int j0 = (int)Math.Floor(Math.Min(a.y, b.y) / RoadCell), j1 = (int)Math.Floor(Math.Max(a.y, b.y) / RoadCell);
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                {
                    if (!RoadCells.TryGetValue(Key(i, j), out var l)) RoadCells[Key(i, j)] = l = new List<(Vec2, Vec2)>();
                    l.Add((a, b));
                }
        }

        /// <summary>Distance to the nearest road within 200 m, or float.MaxValue.</summary>
        public static float RoadDistance(Vec2 p)
        {
            float best = float.MaxValue;
            int ci = (int)Math.Floor(p.x / RoadCell), cj = (int)Math.Floor(p.y / RoadCell);
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    if (!RoadCells.TryGetValue(Key(i, j), out var l)) continue;
                    foreach ((Vec2 a, Vec2 b) in l)
                    {
                        Vec2 ab = b - a;
                        float t = MathF.Clamp(Vec2.DotProduct(p - a, ab) / Math.Max(1e-3f, ab.LengthSquared), 0f, 1f);
                        best = Math.Min(best, (a + ab * t - p).Length);
                    }
                }
            return best;
        }

        public static bool OnRoad(Vec2 p) => RoadDistance(p) < 25f;

        /// <summary>The nearest place of the given kinds (null: any) to a world point.</summary>
        public static Place Nearest(Vec2 p, Func<Place, bool> filter = null)
        {
            Place best = null;
            float bd = float.MaxValue;
            foreach (Place q in All)
            {
                if (filter != null && !filter(q)) continue;
                float d = (q.Centre - p).LengthSquared;
                if (d < bd)
                {
                    bd = d;
                    best = q;
                }
            }
            return best;
        }

        /// <summary>The settlement whose region (its Voronoi cell among towns, castles and villages) a point lies in.</summary>
        public static Place RegionOf(Vec2 p) => Nearest(p, q => q.Kind != "hideout");
    }
}
