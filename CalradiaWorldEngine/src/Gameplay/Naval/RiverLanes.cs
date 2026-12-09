using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The rivers' ship lanes (RIVERS_DESIGN.md 6.4, tools/world/ship_lanes.py: native_ship_lanes_&lt;scene&gt;.tsv in the
    /// world data): the navigable reaches' centrelines read from the carved world (bed at least 2 m under the sea,
    /// water at least 15 m wide), from each mouth up to the head of navigation (a bridge, or where the bed rises).
    /// Native sea path-finding can't run in our world (it routes over navmesh id 1, the settlements'), so ships on a
    /// river follow these: A* over the lane graph, one waypoint at a time. Edges point upstream (a is downstream of b).
    /// </summary>
    public static class RiverLanes
    {
        public sealed class Node
        {
            public int Id;
            public Vec2 At;
            public float Depth, Width;
            public Vec2 Flow;
            public bool Mouth, HeadBridge, HeadShallow, Shallow;
            /// <summary>river_lanes.py (perched rivers, R-133): the lane ends at a waterfall or rapids; portage carries a ship past.</summary>
            public bool HeadFall;
            /// <summary>ship_lanes.py --plan: the node at a bridge span (Bridge) and the deck's height over the sea there (NaN when unknown).</summary>
            public bool Bridge;
            public float Clearance = float.NaN;
            public readonly List<Node> Down = new List<Node>(), Up = new List<Node>();
            public bool Head => HeadBridge || HeadShallow || HeadFall;
            public IEnumerable<Node> Links => Down.Concat(Up);

            /// <summary>Downstream along the lane (toward the sea).</summary>
            public Vec2 Downstream
            {
                get
                {
                    Node d = Down.FirstOrDefault();
                    if (d != null) return (d.At - At).Normalized();
                    Node u = Up.FirstOrDefault();
                    return u != null ? (At - u.At).Normalized() : (Flow.IsNonZero() ? Flow.Normalized() : new Vec2(1f, 0f));
                }
            }
        }

        private static List<Node> _nodes;
        private static string _scene;
        private static Dictionary<long, List<Node>> _grid;
        private const float GridCell = 100f;

        public static string LastError { get; private set; }
        public static IReadOnlyList<Node> Nodes(string scene) => Load(scene);

        public static List<Node> Load(string scene)
        {
            if (_nodes != null && _scene == scene) return _nodes;
            _scene = scene;
            _nodes = new List<Node>();
            _grid = new Dictionary<long, List<Node>>();
            string path = System.IO.Path.Combine(ModulePaths.Data, $"native_ship_lanes_{scene}.tsv");
            if (!File.Exists(path))
            {
                LastError = $"no {System.IO.Path.GetFileName(path)} in the world data (tools/world/ship_lanes.py writes it)";
                Log.Info("river lanes: " + LastError);
                return _nodes;
            }
            var inv = CultureInfo.InvariantCulture;
            var byId = new Dictionary<int, Node>();
            var edges = new List<(int, int)>();
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                try
                {
                    if (f[0] == "N" && f.Length >= 9)
                    {
                        var flags = new HashSet<string>(f[8].Split(','));
                        var n = new Node
                        {
                            Id = int.Parse(f[1], inv), At = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv)),
                            Depth = float.Parse(f[4], inv), Width = float.Parse(f[5], inv), Flow = new Vec2(float.Parse(f[6], inv), float.Parse(f[7], inv)),
                            Mouth = flags.Contains("mouth"), HeadBridge = flags.Contains("head_bridge") || flags.Contains("bridge"), HeadShallow = flags.Contains("head_shallow"), Shallow = flags.Contains("shallow"),
                            HeadFall = flags.Contains("head_fall"),
                        };
                        // ship_lanes.py --plan: columns 10-11, a bridge deck's clearance over the sea (NaN elsewhere) and the plan's
                        // line. Recorded only: sailing is parked, so a 'bridge' node is a head as before (the graph is cut there below).
                        if (f.Length >= 10 && float.TryParse(f[9], NumberStyles.Float, inv, out float clr)) n.Clearance = clr;
                        n.Bridge = flags.Contains("bridge");
                        byId[n.Id] = n;
                        _nodes.Add(n);
                    }
                    else if (f[0] == "E" && f.Length >= 3) edges.Add((int.Parse(f[1], inv), int.Parse(f[2], inv)));
                }
                catch (FormatException)
                {
                }
            }
            foreach (var (a, b) in edges)
            {
                if (!byId.TryGetValue(a, out Node down) || !byId.TryGetValue(b, out Node up)) continue;
                if (down.Bridge) continue;   // (--plan lanes run on under bridges; ships stop at them as at the old lanes' head_bridge)
                down.Up.Add(up);
                up.Down.Add(down);
            }
            foreach (Node n in _nodes)
            {
                long key = Key(n.At);
                if (!_grid.TryGetValue(key, out var l)) _grid[key] = l = new List<Node>();
                l.Add(n);
            }
            Log.Info($"river lanes: {_nodes.Count} nodes, {edges.Count} edges, {_nodes.Count(n => n.Mouth)} mouths, {_nodes.Count(n => n.HeadBridge)} heads at bridges, {_nodes.Count(n => n.HeadShallow)} where the bed rises, {_nodes.Count(n => n.HeadFall)} at falls");
            return _nodes;
        }

        private static long Key(Vec2 p) => ((long)Math.Floor(p.x / GridCell) << 32) ^ (uint)(int)Math.Floor(p.y / GridCell);

        /// <summary>The nearest lane node within <paramref name="max"/> m, or null.</summary>
        public static Node Nearest(string scene, Vec2 p, float max)
        {
            Load(scene);
            if (_nodes.Count == 0) return null;
            int r = (int)Math.Ceiling(max / GridCell);
            int cx = (int)Math.Floor(p.x / GridCell), cy = (int)Math.Floor(p.y / GridCell);
            Node best = null;
            float bd = max * max;
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int y = cy - r; y <= cy + r; y++)
                {
                    long key = ((long)x << 32) ^ (uint)y;
                    if (!_grid.TryGetValue(key, out var l)) continue;
                    foreach (Node n in l)
                    {
                        float d = (n.At - p).LengthSquared;
                        if (d < bd) { bd = d; best = n; }
                    }
                }
            }
            return best;
        }

        /// <summary>The lane node a point is on: within its channel (half its width and a margin).</summary>
        public static Node On(string scene, Vec2 p, float margin = 15f)
        {
            Node n = Nearest(scene, p, 160f);
            return n != null && (n.At - p).Length <= n.Width * 0.5f + margin ? n : null;
        }

        /// <summary>A* over the lanes; null if not connected.</summary>
        public static List<Node> Path(Node from, Node to)
        {
            if (from == null || to == null) return null;
            if (from == to) return new List<Node> { from };
            var open = new SortedSet<(float, int, Node)>(Comparer<(float, int, Node)>.Create((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2)));
            var g = new Dictionary<Node, float> { [from] = 0f };
            var prev = new Dictionary<Node, Node>();
            open.Add(((to.At - from.At).Length, from.Id, from));
            while (open.Count > 0)
            {
                var cur = open.Min;
                open.Remove(cur);
                Node u = cur.Item3;
                if (u == to)
                {
                    var path = new List<Node> { to };
                    while (prev.TryGetValue(path[path.Count - 1], out Node p)) path.Add(p);
                    path.Reverse();
                    return path;
                }
                foreach (Node v in u.Links)
                {
                    float nd = g[u] + (v.At - u.At).Length;
                    if (g.TryGetValue(v, out float old) && old <= nd) continue;
                    if (g.ContainsKey(v)) open.Remove((old + (to.At - v.At).Length, v.Id, v));
                    g[v] = nd;
                    prev[v] = u;
                    open.Add((nd + (to.At - v.At).Length, v.Id, v));
                }
            }
            return null;
        }

        /// <summary>The mouth this node drains to (following the lane downstream).</summary>
        public static Node MouthOf(Node n)
        {
            var seen = new HashSet<Node>();
            while (n != null && !n.Mouth && seen.Add(n)) n = n.Down.FirstOrDefault();
            return n != null && n.Mouth ? n : null;
        }

        /// <summary>
        /// Where a ship at <paramref name="ship"/> heading for <paramref name="target"/> should steer next: straight at
        /// the target in open water; on or into a river, along the lanes (through the target's mouth when coming from the
        /// sea, out through the ship's mouth when leaving), <paramref name="ahead"/> m of lane ahead at a time.
        /// </summary>
        public static Vec2 Waypoint(string scene, Vec2 ship, Vec2 target, float ahead = 90f)
        {
            Load(scene);
            if (_nodes.Count == 0) return target;
            Node ns = On(scene, ship, 40f), nt = Nearest(scene, target, 250f);
            if (ns == null && nt == null) return target;
            if (ns == null)
            {
                Node mouth = MouthOf(nt);
                if (mouth == null) return target;
                if ((mouth.At - ship).Length > 120f) return mouth.At;   // across the sea to the river's mouth first
                ns = mouth;
            }
            Node goal = nt ?? MouthOf(ns);
            List<Node> path = Path(ns, goal);
            if (path == null) return target;
            float walked = 0f;
            Vec2 last = ship;
            foreach (Node n in path)
            {
                walked += (n.At - last).Length;
                last = n.At;
                if (walked >= ahead) return n.At;
            }
            return nt != null ? target : (goal != null ? goal.At + goal.Downstream * 150f : target);   // out of the mouth into the sea
        }

        public static void Reset() => _nodes = null;
    }
}
