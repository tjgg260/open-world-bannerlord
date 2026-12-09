using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// The world build's road network (tools/world/roads.py, ROADS_DESIGN.md 5.5), read once per world scene:
    /// <list type="bullet">
    /// <item><c>native_road_graph_&lt;scene&gt;.tsv</c>: segments -- id, tier (T1 highway, T2 trade road, T3 village track),
    /// culture, surface, flags, from node, to node, the polyline in world metres;</item>
    /// <item><c>native_road_nodes_&lt;scene&gt;.tsv</c>: nodes -- id, kind (gate:&lt;settlement&gt;, junction, bridge, end), x, y;</item>
    /// <item><c>road_tier_&lt;scene&gt;.png</c>: the tier per 25 m cell of world metres (0 none, 1-3), for cheap lookups.</item>
    /// </list>
    /// The files are in map metres (campaign map x scale); they are moved to scene metres on load (scene = map x scale -
    /// origin, LivingWorld). Ferry legs (flag "ferry") are left out of land routes.
    /// Used by the road speed (<see cref="RoadSpeed"/>), the AI routing (<see cref="RoadRouting"/>), columns on roads
    /// (PartyPresence) and the signposts (<see cref="Signposts"/>). Everything is in world (scene) metres.
    /// </summary>
    public sealed class RoadNetwork
    {
        public sealed class Node
        {
            public int Id;
            public string Kind;
            public Vec2 Pos;
            public readonly List<int> Segments = new List<int>();
            /// <summary>"gate:town_EN1" -> town_EN1; null for junctions and ends.</summary>
            public string Settlement => Kind != null && Kind.StartsWith("gate:") ? Kind.Substring(5) : null;
        }

        public sealed class Segment
        {
            public int Index, Tier, From, To;
            public string Culture, Surface, Flags;
            public Vec2[] Points;
            public float Length;
            /// <summary>T3 tracks: the town or castle whose Roads and Paths building keeps them (a village end's bound
            /// fortification); null otherwise.</summary>
            public string Keeper;
            /// <summary>roads_move (PrepareJoins): metres from From at each point; the points kept at 12 m; not a ferry leg.</summary>
            public float[] Cum;
            public int[] Keep;
            public bool Land;
            public bool IsFerry => Flags != null && Flags.Contains("ferry");
            public bool IsBridge => Flags != null && Flags.Contains("bridge");
            /// <summary>A mountain pass (the builder's T5 col stretch).</summary>
            public bool IsPass => Flags != null && Flags.Contains("pass");
        }

        private const float RasterCell = 25f, IndexCell = 100f;

        public readonly List<Node> Nodes = new List<Node>();
        public readonly List<Segment> Segments = new List<Segment>();
        private byte[] _tier;
        private int _tierSize;
        /// <summary>Spatial index: per 100 m cell, (segment, point index) pairs.</summary>
        private readonly Dictionary<long, List<(int Seg, int Pt)>> _index = new Dictionary<long, List<(int, int)>>();
        private readonly Dictionary<long, List<int>> _nodeIndex = new Dictionary<long, List<int>>();

        public string Scene { get; private set; }
        /// <summary>Map metres minus scene metres (LivingWorld's origin): the raster is indexed in map metres.</summary>
        private Vec2 _origin;
        public bool HasRaster => _tier != null;

        // ------------------------------------------------------------------ loading

        private static RoadNetwork _current;
        private static string _tried;

        private static readonly object LoadLock = new object();

        /// <summary>The network of the current world scene, or null when it has none (read once, on first use). Thread
        /// safe: the campaign ticks moving parties in parallel (CampaignTickCacheDataStore), and both the speed model and
        /// ComputePath run there.</summary>
        public static RoadNetwork Current
        {
            get
            {
                string scene = LivingWorld.Scene;
                RoadNetwork net = _current;
                if (net != null && net.Scene == scene) return net;
                lock (LoadLock)
                {
                    if (_current != null && _current.Scene == scene) return _current;
                    if (_tried == scene) return null;
                    _tried = scene;
                    try { _current = Load(scene); }
                    catch (Exception e) { Log.Info($"roads: the road network of {scene} would not load: {e.GetType().Name}: {e.Message}"); _current = null; }
                    return _current;
                }
            }
        }

        /// <summary>The network of the current world scene if it is loaded already, else null -- never loads (the load reads files and
        /// allocates, and the campaign's worker threads must not do that: <see cref="RoadRouting.MainTick"/> loads it on the main thread).</summary>
        public static RoadNetwork Published
        {
            get
            {
                RoadNetwork net = _current;
                return net != null && net.Scene == LivingWorld.Scene ? net : null;
            }
        }

        private static RoadNetwork Load(string scene)
        {
            string root = WorldData.Root;
            string graph = Path.Combine(root, $"native_road_graph_{scene}.tsv"), nodes = Path.Combine(root, $"native_road_nodes_{scene}.tsv");
            if (!File.Exists(graph) || !File.Exists(nodes))
            {
                Log.Info($"roads: no road graph for {scene}");
                return null;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Vec2 origin = -LivingWorld.MapToScene(Vec2.Zero);
            var net = new RoadNetwork { Scene = scene, _origin = origin };
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(nodes))
            {
                string[] f = line.Split('\t');
                if (f.Length < 4) continue;
                int id = int.Parse(f[0], inv);
                while (net.Nodes.Count <= id) net.Nodes.Add(null);
                net.Nodes[id] = new Node { Id = id, Kind = f[1], Pos = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv)) - origin };
            }
            for (int i = 0; i < net.Nodes.Count; i++) if (net.Nodes[i] == null) net.Nodes[i] = new Node { Id = i, Kind = "end", Pos = Vec2.Invalid };
            foreach (string line in File.ReadAllLines(graph))
            {
                string[] f = line.Split('\t');
                if (f.Length < 8) continue;
                string[] pts = f[7].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (pts.Length < 2) continue;
                var poly = new Vec2[pts.Length];
                float len = 0f;
                for (int k = 0; k < pts.Length; k++)
                {
                    string[] xy = pts[k].Split(',');
                    poly[k] = new Vec2(float.Parse(xy[0], inv), float.Parse(xy[1], inv)) - origin;
                    if (k > 0) len += (poly[k] - poly[k - 1]).Length;
                }
                var s = new Segment
                {
                    Index = net.Segments.Count,
                    Tier = int.TryParse(f[1].TrimStart('T'), out int t) ? t : 3,
                    Culture = f[2], Surface = f[3], Flags = f[4],
                    From = int.Parse(f[5], inv), To = int.Parse(f[6], inv),
                    Points = poly, Length = len,
                };
                if (s.From >= net.Nodes.Count || s.To >= net.Nodes.Count) continue;
                net.Segments.Add(s);
                net.Nodes[s.From].Segments.Add(s.Index);
                net.Nodes[s.To].Segments.Add(s.Index);
                for (int k = 0; k < poly.Length; k++)
                {
                    long key = Key(poly[k], IndexCell);
                    if (!net._index.TryGetValue(key, out var list)) net._index[key] = list = new List<(int, int)>();
                    list.Add((s.Index, k));
                }
            }
            foreach (Node n in net.Nodes)
            {
                if (!n.Pos.IsValid || n.Segments.Count == 0) continue;
                long key = Key(n.Pos, IndexCell);
                if (!net._nodeIndex.TryGetValue(key, out var list)) net._nodeIndex[key] = list = new List<int>();
                list.Add(n.Id);
            }
            net.FindKeepers();
            net.LoadRaster(Path.Combine(root, $"road_tier_{scene}.png"));
            Log.Info($"roads: {scene} -- {net.Segments.Count} segments ({net.Segments.Sum(s => s.Length) / 1000f:F0} km: " +
                     string.Join(", ", net.Segments.GroupBy(s => s.Tier).OrderBy(g => g.Key).Select(g => $"T{g.Key} {g.Sum(s => s.Length) / 1000f:F0} km")) +
                     $"), {net.Nodes.Count} nodes, tier raster {(net.HasRaster ? $"{net._tierSize}²" : "missing")}; read in {sw.ElapsedMilliseconds} ms");
            return net;
        }

        /// <summary>The tier raster (8-bit grey PNG, one byte a 25 m cell). Read through System.Drawing (no engine texture).</summary>
        private void LoadRaster(string png)
        {
            if (!File.Exists(png)) return;
            using (var bmp = new System.Drawing.Bitmap(png))
            {
                int n = bmp.Width;
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, n, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var row = new int[n];
                    _tier = new byte[n * bmp.Height];
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, n);
                        for (int x = 0; x < n; x++) _tier[y * n + x] = (byte)(row[x] & 0xFF);   // grey: any channel
                    }
                    _tierSize = n;
                }
                finally { bmp.UnlockBits(data); }
            }
        }

        /// <summary>T3 tracks: the fortification keeping them (Roads and Paths) -- a village end's bound town or castle.</summary>
        private void FindKeepers()
        {
            foreach (Segment s in Segments)
            {
                if (s.Tier != 3) continue;
                foreach (int nid in new[] { s.From, s.To })
                {
                    string id = Nodes[nid].Settlement;
                    if (id == null) continue;
                    Settlement st = Settlement.Find(id);
                    if (st == null) continue;
                    if (st.IsVillage && st.Village.Bound != null) { s.Keeper = st.Village.Bound.StringId; break; }
                    if (st.IsTown || st.IsCastle) s.Keeper = st.StringId;
                }
            }
        }

        private static long Key(Vec2 p, float cell) => ((long)Math.Floor(p.x / cell) << 32) ^ (uint)(int)Math.Floor(p.y / cell);


        // ------------------------------------------------------------------ joins (roads_move: RoadJoin, RoadRouting.TryMove)

        private int _joinsReady;
        private Vec2 _min = new Vec2(float.MaxValue, float.MaxValue), _max = new Vec2(float.MinValue, float.MinValue);
        private bool _tierChecked;
        /// <summary>Whether the roads' distances and kept points are there (written once on the main thread, then read only).</summary>
        public bool JoinsReady => System.Threading.Volatile.Read(ref _joinsReady) != 0;

        /// <summary>Main thread, once a network (about 1.5 MB for the whole map): each land road's distance at every point, its points
        /// kept at 12 m, and the graph's bounds.</summary>
        public void PrepareJoins()
        {
            if (JoinsReady) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int points = 0;
            foreach (Segment s in Segments)
            {
                int n = s.Points.Length;
                var xs = new float[n];
                var ys = new float[n];
                var cum = new float[n];
                for (int k = 0; k < n; k++)
                {
                    Vec2 p = s.Points[k];
                    xs[k] = p.x;
                    ys[k] = p.y;
                    if (k > 0) cum[k] = cum[k - 1] + (p - s.Points[k - 1]).Length;
                    _min = new Vec2(Math.Min(_min.x, p.x), Math.Min(_min.y, p.y));
                    _max = new Vec2(Math.Max(_max.x, p.x), Math.Max(_max.y, p.y));
                }
                s.Cum = cum;
                s.Keep = RoadJoin.KeepIndices(xs, ys, 12f);
                s.Land = !s.IsFerry;
                points += n;
            }
            System.Threading.Volatile.Write(ref _joinsReady, 1);
            Log.Info($"roads: joins prepared, {points} points in {sw.ElapsedMilliseconds} ms (roads_move)");
        }

        public bool InBounds(Vec2 p) => p.x >= _min.x && p.x <= _max.x && p.y >= _min.y && p.y <= _max.y;

        /// <summary>The land road point nearest a place within radius metres, outwards cell by cell (it stops at the first ring that cannot
        /// be nearer). Worker safe once <see cref="JoinsReady"/>.</summary>
        public bool NearestJoin(Vec2 world, float radius, out Segment segment, out int point, out float distance)
        {
            segment = null;
            point = -1;
            distance = radius;
            int rings = (int)Math.Ceiling(radius / IndexCell);
            long cx = (long)Math.Floor(world.x / IndexCell), cy = (long)Math.Floor(world.y / IndexCell);
            for (int r = 0; r <= rings; r++)
            {
                if ((r - 1) * IndexCell > distance) break;
                for (int dx = -r; dx <= r; dx++)
                {
                    int step = Math.Abs(dx) == r ? 1 : Math.Max(1, 2 * r);
                    for (int dy = -r; dy <= r; dy += step)
                    {
                        if (!_index.TryGetValue(((cx + dx) << 32) ^ (uint)(int)(cy + dy), out var list)) continue;
                        for (int k = 0; k < list.Count; k++)
                        {
                            Segment s = Segments[list[k].Seg];
                            if (!s.Land) continue;
                            float d = (s.Points[list[k].Pt] - world).Length;
                            if (d < distance) { distance = d; segment = s; point = list[k].Pt; }
                        }
                    }
                }
            }
            return segment != null;
        }

        /// <summary>Main thread, once a network: the tier raster must hold the roads (every 8th point of them); a window's was empty until
        /// 2026-11-22, so that no road had a tier there. One that does not is dropped and TierAt looks the roads up.</summary>
        public void CheckTier()
        {
            if (_tierChecked) return;
            _tierChecked = true;
            if (_tier == null) return;
            int hit = 0, all = 0;
            foreach (Segment s in Segments)
            {
                for (int k = 0; k < s.Points.Length; k += 8)
                {
                    all++;
                    if (TierAt(s.Points[k]) > 0) hit++;
                }
            }
            if (all == 0 || hit * 2 >= all) return;
            Log.Info($"roads: the tier raster of {Scene} holds {hit} of {all} road points: it is not used (roads_move)");
            _tier = null;
        }
        // ------------------------------------------------------------------ lookups

        /// <summary>The road tier at a world point (0: off road); a 25 m cell and its neighbours (roads are drawn one cell
        /// wide), the best (lowest) tier among them.</summary>
        public int TierAt(Vec2 world)
        {
            byte[] tier = _tier;   // (CheckTier may drop it)
            if (tier == null) return NearestRoad(world, 20f, out Segment s, out _, out _) ? s.Tier : 0;
            int cx = (int)Math.Floor((world.x + _origin.x) / RasterCell), cy = (int)Math.Floor((world.y + _origin.y) / RasterCell);
            int best = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= _tierSize || y >= _tierSize) continue;
                    int t = tier[y * _tierSize + x];
                    if (t > 0 && (best == 0 || t < best)) best = t;
                }
            }
            return best;
        }

        /// <summary>The road point nearest a world point within <paramref name="radius"/> metres.</summary>
        public bool NearestRoad(Vec2 world, float radius, out Segment segment, out int point, out float distance)
        {
            segment = null;
            point = -1;
            distance = radius;
            int r = (int)Math.Ceiling(radius / IndexCell);
            long cx = (long)Math.Floor(world.x / IndexCell), cy = (long)Math.Floor(world.y / IndexCell);
            for (long dx = -r; dx <= r; dx++)
            {
                for (long dy = -r; dy <= r; dy++)
                {
                    if (!_index.TryGetValue(((cx + dx) << 32) ^ (uint)(int)(cy + dy), out var list)) continue;
                    foreach (var (si, pi) in list)
                    {
                        float d = (Segments[si].Points[pi] - world).Length;
                        if (d < distance) { distance = d; segment = Segments[si]; point = pi; }
                    }
                }
            }
            return segment != null;
        }

        /// <summary>The road node nearest a world point within radius metres (junctions, gates, ends).</summary>
        public Node NearestNode(Vec2 world, float radius, Func<Node, bool> where = null)
        {
            Node best = null;
            float bd = radius;
            int r = (int)Math.Ceiling(radius / IndexCell);
            long cx = (long)Math.Floor(world.x / IndexCell), cy = (long)Math.Floor(world.y / IndexCell);
            for (long dx = -r; dx <= r; dx++)
            {
                for (long dy = -r; dy <= r; dy++)
                {
                    if (!_nodeIndex.TryGetValue(((cx + dx) << 32) ^ (uint)(int)(cy + dy), out var list)) continue;
                    foreach (int id in list)
                    {
                        Node n = Nodes[id];
                        float d = (n.Pos - world).Length;
                        if (d < bd && (where == null || where(n))) { bd = d; best = n; }
                    }
                }
            }
            return best;
        }

        /// <summary>Nodes within radius metres.</summary>
        public IEnumerable<Node> NodesNear(Vec2 world, float radius)
        {
            int r = (int)Math.Ceiling(radius / IndexCell);
            long cx = (long)Math.Floor(world.x / IndexCell), cy = (long)Math.Floor(world.y / IndexCell);
            for (long dx = -r; dx <= r; dx++)
            {
                for (long dy = -r; dy <= r; dy++)
                {
                    if (!_nodeIndex.TryGetValue(((cx + dx) << 32) ^ (uint)(int)(cy + dy), out var list)) continue;
                    foreach (int id in list)
                    {
                        if ((Nodes[id].Pos - world).Length <= radius) yield return Nodes[id];
                    }
                }
            }
        }

        // ------------------------------------------------------------------ routes

        /// <summary>Road speed factor of a tier (the speed bonus, 7.1): travel time along a segment is length / factor.</summary>
        public static float SpeedFactor(int tier) => tier == 1 ? 1.20f : tier == 2 ? 1.12f : tier == 3 ? 1.06f : 1f;

        private readonly Dictionary<long, List<int>> _routeCache = new Dictionary<long, List<int>>();

        /// <summary>Dijkstra over the graph by travel time (length / tier factor): the segments from one node to another,
        /// in order, or null when they are not connected. Cached per node pair (thread safe; the lists are shared, read only).</summary>
        public List<int> Route(int from, int to)
        {
            if (from == to) return new List<int>();
            lock (_routeCache) return RouteLocked(from, to);
        }

        private List<int> RouteLocked(int from, int to)
        {
            long key = ((long)from << 32) | (uint)to;
            if (_routeCache.TryGetValue(key, out var cached)) return cached;
            int n = Nodes.Count;
            var dist = new float[n];
            var via = new int[n];
            for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; via[i] = -1; }
            dist[from] = 0f;
            var heap = new SortedSet<(float D, int N)>();
            heap.Add((0f, from));
            while (heap.Count > 0)
            {
                var top = heap.Min;
                heap.Remove(top);
                if (top.N == to) break;
                if (top.D > dist[top.N]) continue;
                foreach (int si in Nodes[top.N].Segments)
                {
                    Segment s = Segments[si];
                    if (s.IsFerry) continue;
                    int other = s.From == top.N ? s.To : s.From;
                    float d = top.D + s.Length / SpeedFactor(s.Tier);
                    if (d >= dist[other]) continue;
                    if (dist[other] != float.MaxValue) heap.Remove((dist[other], other));
                    dist[other] = d;
                    via[other] = si;
                    heap.Add((d, other));
                }
            }
            List<int> route = null;
            if (via[to] >= 0)
            {
                route = new List<int>();
                for (int cur = to; cur != from;)
                {
                    int si = via[cur];
                    route.Add(si);
                    cur = Segments[si].From == cur ? Segments[si].To : Segments[si].From;
                }
                route.Reverse();
            }
            if (_routeCache.Count > 20000) _routeCache.Clear();
            _routeCache[key] = route;
            return route;
        }

        /// <summary>A route's points from one node to another, in travel order.</summary>
        public List<Vec2> RoutePoints(int from, List<int> route)
        {
            var pts = new List<Vec2> { Nodes[from].Pos };
            int at = from;
            foreach (int si in route)
            {
                Segment s = Segments[si];
                bool forward = s.From == at;
                for (int k = 1; k < s.Points.Length; k++) pts.Add(forward ? s.Points[k] : s.Points[s.Points.Length - 1 - k]);
                at = forward ? s.To : s.From;
            }
            return pts;
        }

        /// <summary>The road behind a point heading somewhere (a column's head on a road): sample points every metre back
        /// along the polyline for <paramref name="length"/> metres, first the nearest road point; null when no road
        /// within 20 m or the road runs across the heading (a crossing, not a column on it).</summary>
        public List<Vec2> BehindAlongRoad(Vec2 head, Vec2 heading, float length, out int tier)
        {
            tier = 0;
            if (!NearestRoad(head, 20f, out Segment s, out int p, out _)) return null;
            if (s.Points.Length < 2) return null;
            int q = Math.Min(p + 1, s.Points.Length - 1), q0 = Math.Max(p - 1, 0);
            Vec2 along = (s.Points[q] - s.Points[q0]).Normalized();
            float dot = along.x * heading.x + along.y * heading.y;
            if (Math.Abs(dot) < 0.5f) return null;
            int step = dot > 0 ? -1 : 1;   // walking back against the heading
            tier = s.Tier;
            // D059: the way's own vertices first (the tier the narrowest way the column reaches onto), then points a metre apart
            // exactly on its centre line (RoadKnots.Resample: until 11-24 a bend's leftover was dropped, cutting each corner by up
            // to a metre, towards the verge).
            var chain = new List<Vec2> { s.Points[p] };
            float run = 0f;
            int i = p;
            Segment seg = s;
            int guard = 0;
            while (run < length && guard++ < 4000)
            {
                int ni = i + step;
                if (ni < 0 || ni >= seg.Points.Length)
                {
                    // Into the next segment at the node: the one continuing straightest.
                    int node = ni < 0 ? seg.From : seg.To;
                    Vec2 dir = (seg.Points[i] - seg.Points[Math.Max(0, Math.Min(seg.Points.Length - 1, i - step))]).Normalized();
                    Segment next = null;
                    float bestDot = 0.3f;
                    foreach (int si in Nodes[node].Segments)
                    {
                        if (si == seg.Index) continue;
                        Segment c = Segments[si];
                        bool fromHere = c.From == node;
                        Vec2 a = fromHere ? c.Points[0] : c.Points[c.Points.Length - 1];
                        Vec2 b = fromHere ? c.Points[Math.Min(1, c.Points.Length - 1)] : c.Points[Math.Max(0, c.Points.Length - 2)];
                        float d = Vec2.DotProduct((b - a).Normalized(), dir);
                        if (d > bestDot) { bestDot = d; next = c; }
                    }
                    if (next == null) break;
                    seg = next;
                    tier = RoadKnots.Narrowest(tier, seg.Tier);
                    bool startHere = seg.From == node;
                    i = startHere ? 0 : seg.Points.Length - 1;
                    step = startHere ? 1 : -1;
                    continue;
                }
                Vec2 nxt = seg.Points[ni];
                run += (nxt - chain[chain.Count - 1]).Length;
                chain.Add(nxt);
                i = ni;
            }
            var xy = new float[chain.Count * 2];
            for (int k = 0; k < chain.Count; k++) { xy[2 * k] = chain[k].x; xy[2 * k + 1] = chain[k].y; }
            List<float> pts = RoadKnots.Resample(xy, length);
            var outPts = new List<Vec2>(pts.Count / 2 + 1);
            for (int k = 0; k + 1 < pts.Count; k += 2) outPts.Add(new Vec2(pts[k], pts[k + 1]));
            // (Past the road's end: straight on.)
            float left = length - (outPts.Count - 1);
            Vec2 cur = outPts[outPts.Count - 1];
            Vec2 last = outPts.Count > 1 ? (outPts[outPts.Count - 1] - outPts[outPts.Count - 2]).Normalized() : -heading;
            while (left > 0f) { cur += last; outPts.Add(cur); left -= 1f; }
            return outPts;
        }
    }
}
