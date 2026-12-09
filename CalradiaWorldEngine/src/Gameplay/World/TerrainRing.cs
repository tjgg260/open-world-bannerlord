using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Finer ground near the player (WORLD_ARCHITECTURE_V2 part 2, runtime): the nodes around the player are promoted to
    /// the world lane's fine heights (terrain_fine_&lt;scene&gt;/&lt;x&gt;_&lt;y&gt;.u16: level 10, x-major u16 over meta.txt's
    /// hmin..hmax) and demoted back to the coarse grid when the player is two nodes away (hysteresis). The ring: the
    /// player's node, its 8 neighbours and up to 2 nodes ahead along the player's movement.
    /// One swap at a time, at most one start per <see cref="StartEvery"/> s, each spread over 3 frames
    /// (<see cref="TerrainLod.Step"/>); the data (file decode, the coarse copy, the physics copy one level coarser,
    /// resampled materials) is prepared on a worker first. Agent-safe: a node is not swapped while an AI agent stands
    /// where coarse and fine differ by more than 1 m (they walk the navmesh baked from the coarse grid), for at most
    /// <see cref="MaxDefer"/> s. The coarse heights for a demotion are the fine grid at the coarse vertices (exact outside
    /// the settlements' native ground). battle_settings terrain_ring (0 = off), terrain_ring_physics_level (9).
    /// </summary>
    public class TerrainRing : MissionBehavior
    {
        private const float StartEvery = 0.5f, MaxDefer = 10f, AgentDiff = 1f;
        /// <summary>Each swap stage's usual cost (ms, a running mean: the engine-heap copies, the commit and height image,
        /// normals, physics fill, heightfield build; seeded from runs 20261021_175404 and 20261024_185942): the governor's
        /// estimates.</summary>
        private static readonly double[] StageMs = { 6.0, 6.0, 0.5, 6.0, 18.0 };

        private sealed class NodeState
        {
            public int X, Y, CoarseLevel = -1;
            public bool Fine;
            public int Level;              // the level it is drawn at while fine (10, or the town level)
            public long[] CoarseMats;      // the coarse level's per-vertex materials, read before the first promotion
            public float DeferredFor;
        }

        private sealed class Prepared
        {
            public NodeState Node;
            public bool Promote;
            public float[] Heights, PhysHeights, Coarse, FineH;
            public long[] Mats, PhysMats;
            public int Level, PhysLevel;
            public short[] Image;          // the CPU height image, made on the worker (TerrainLod.QuantiseImage)
            public float ImageMin, ImageMax;
            public float GivenMin = float.NaN, GivenMax;   // (town nodes: on the worker; 16.8M samples on the main thread was ~35 ms)
        }

        private bool _init, _off;
        private string _dir, _townDir;
        private int _townLevel;
        private float _hmin, _hmax, _nodeSize, _sinceStart;
        private int _v, _nx, _ny, _swaps, _deferrals;
        /// <summary>For tests (RingHop): the node size, fine nodes now, swaps so far, demotions so far.</summary>
        public static float NodeSize { get; private set; }
        public static int FineNodes { get; private set; }
        public static int Swaps { get; private set; }
        public static int Demotions { get; private set; }
        private static TerrainRing _ring;

        /// <summary>For tests (TownLevel): a fine node's state -- its coarse level and materials (read before its first
        /// promotion), the fine data file and the heights' range; null when the node is not fine.</summary>
        /// <summary>For tests (dn:ringground): the nodes fine now.</summary>
        public static List<(int X, int Y)> FineNodeList()
        {
            var l = new List<(int, int)>();
            TerrainRing r = _ring;
            if (r != null) foreach (NodeState n in r._nodes.Values) if (n.Fine) l.Add((n.X, n.Y));
            return l;
        }

        public static (int CoarseLevel, long[] CoarseMats, string File, float HMin, float HMax)? FineNode(int x, int y)
        {
            TerrainRing r = _ring;
            if (r == null || !r._nodes.TryGetValue(x * 1000L + y, out NodeState n) || !n.Fine) return null;
            return (n.CoarseLevel, n.CoarseMats, Path.Combine(r._dir, $"{x}_{y}.u16"), r._hmin, r._hmax);
        }
        private readonly Dictionary<long, NodeState> _nodes = new Dictionary<long, NodeState>();
        private HashSet<long> _settle;     // terrain_ring_settlement_nodes: the settlement nodes (null = off)
        private Task<Prepared> _prep;
        private TerrainLod.Swap _swap;
        private Prepared _current;
        private Vec2 _lastPos = Vec2.Invalid;
        private Vec2 _vel;
        private float _logIn = 60f, _calm;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission()
        {
            if (_init && !_off) TerrainLod.FreeDeferredObjects();
        }

        public override void OnMissionTick(float dt)
        {
            if (_off || Mission.Scene == null || Mission.MainAgent == null) return;
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e)
            {
                _off = true;
                WorldHealth.Fail(nameof(TerrainRing), e);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Init()
        {
            _init = true;
            NavIslandPatch.NavGridReport("open world");
            if (BattleSettings.TerrainRing <= 0 || !TerrainLod.Ready) { _off = true; return; }
            _dir = Path.Combine(WorldData.Root, "terrain_fine_" + Mission.SceneName);
            string meta = Path.Combine(_dir, "meta.txt");
            if (!File.Exists(meta)) { Log.Info($"terrain ring: no fine heights ({meta}) -- off"); _off = true; return; }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(meta))
            {
                string[] kv = line.Split(new[] { ' ', '=', '\t', ':' }, StringSplitOptions.RemoveEmptyEntries);
                if (kv.Length < 2) continue;
                if (kv[0] == "hmin") _hmin = float.Parse(kv[1], inv);
                else if (kv[0] == "hmax") _hmax = float.Parse(kv[1], inv);
                else if (kv[0] == "V") _v = int.Parse(kv[1], inv);
            }
            Mission.Scene.GetTerrainData(out Vec2i nodes, out _nodeSize, out _, out _);
            _nx = nodes.X; _ny = nodes.Y;
            NodeSize = _nodeSize;
            _ring = this;
            FineNodes = Swaps = Demotions = 0;
            if (_v != 1025 || _nodeSize <= 0f) { Log.Info($"terrain ring: unexpected fine data (V {_v}, node {_nodeSize}) -- off"); _off = true; return; }
            Log.Info($"terrain ring: on -- {_nx}x{_ny} nodes of {_nodeSize:F0} m, fine level 10 ({_nodeSize / 1024f:F2} m), physics level {BattleSettings.TerrainRingPhysicsLevel}, heights {_hmin:F1}..{_hmax:F1}");
            // terrain_ring_settlement_nodes (route A step 3): the nodes under the native settlements, fine after the ring.
            if (BattleSettings.TerrainRingSettlementNodes)
            {
                string tsv = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
                _settle = TerrainRingSettlementRules.Nodes(File.Exists(tsv) ? File.ReadAllLines(tsv) : null, _nodeSize, _nx, _ny);
                _settle.RemoveWhere(k => !HasFile((int)(k / 1000), (int)(k % 1000)));
                var names = new List<string>();
                foreach (long k in _settle) names.Add($"{k / 1000},{k % 1000}");
                names.Sort(StringComparer.Ordinal);
                Log.Info($"terrain ring: settlement nodes on -- {_settle.Count} nodes with fine data within {TerrainRingSettlementRules.Reach:F0} m of a settlement " +
                         $"({string.Join(" ", names)}), promoted after the ring and outside terrain_ring_max_fine={BattleSettings.TerrainRingMaxFine}" +
                         (File.Exists(tsv) ? "" : $"; no {tsv}"));
            }
            // Town nodes (terrain_ring_town_level, 0 = off): the nodes with data at that level (the scenes' own 0.79 m at 12)
            // go there instead of 10 when the ring promotes them -- as soon as the player is in a neighbouring node, or
            // riding towards it, 1-3 km before the town -- with the physics heightfield at terrain_ring_town_physics_level.
            _townLevel = BattleSettings.TerrainRingTownLevel;
            if (_townLevel > 10)
            {
                _townDir = Path.Combine(WorldData.Root, $"terrain_fine_{Mission.SceneName}_L{_townLevel}");
                int n = Directory.Exists(_townDir) ? Directory.GetFiles(_townDir, "*.u16").Length : 0;
                Log.Info($"terrain ring: town nodes at level {_townLevel} ({_nodeSize / (1 << _townLevel):F2} m, physics {BattleSettings.TerrainRingTownPhysicsLevel}): {n} nodes with data in {_townDir}");
                if (n == 0) _townDir = null;
            }
        }

        private NodeState State(int x, int y)
        {
            long key = x * 1000L + y;
            if (!_nodes.TryGetValue(key, out NodeState n)) _nodes[key] = n = new NodeState { X = x, Y = y };
            return n;
        }

        private bool HasFile(int x, int y) => x >= 0 && y >= 0 && x < _nx && y < _ny && File.Exists(Path.Combine(_dir, $"{x}_{y}.u16"));

        private float _probeIn;
        private int _probeTicks;
        private readonly Dictionary<long, string> _probeLast = new Dictionary<long, string>();

        /// <summary>15a (terrain_ring_town_level over 10): each fine town node's draw level and scale as the engine's LOD pass and
        /// balance last wrote them, logged when they change (and every 30 s): "right" when the scale is 2^(10 - level) times the
        /// parent's, "WRONG" otherwise (the engine's masked 1 &lt;&lt; (10 - level) above level 10; terrain_lod_fine_scale fixes it).</summary>
        private void ProbeTownScale()
        {
            try
            {
                _probeTicks++;
                IntPtr sp = TerrainLod.ScenePointer(Mission.Scene);
                foreach (NodeState n in _nodes.Values)
                {
                    if (!n.Fine || n.Level <= 10) continue;
                    IntPtr node = TerrainLod.FindNode(sp, n.X, n.Y);
                    if (node == IntPtr.Zero) continue;
                    var (lv, sc, want) = TerrainLod.DrawScale(node);
                    bool right = !float.IsNaN(want) && Math.Abs(sc - want) <= 1e-4f * Math.Max(1e-6f, Math.Abs(want));
                    string st = $"{lv}:{(right ? "right" : "WRONG")}";
                    long k = n.X * 1000L + n.Y;
                    bool changed = !_probeLast.TryGetValue(k, out string was) || was != st;
                    if (changed || _probeTicks % 30 == 0)
                        Log.Info($"terrain ring: town node {n.X},{n.Y} draw level {lv} scale {sc:G6} (want {want:G6}): {(right ? "right" : "WRONG")}" +
                                 (changed ? "" : " (still)"));
                    _probeLast[k] = st;
                }
            }
            catch (Exception e) { Log.Info($"terrain ring: town scale probe: {e.GetType().Name}: {e.Message}"); _townLevel = 0; }
        }

        private void Tick(float dt)
        {
            if (!_init) Init();
            if (_off) return;
            TerrainLod.Pump();
            Vec2 pos = FrameGovernor.Anchor.IsValid ? FrameGovernor.Anchor : Mission.MainAgent.Position.AsVec2;   // the one anchor
            // (A jump of over 50 m in a frame is a teleport, not movement: the estimate starts again, or the "ahead" nodes
            // land kilometres off -- node 12,9 promoted and dropped a second later after a test's teleport, run 160811.)
            // terrain_ring_teleport_calm (s, 0 = off): after a jump of over 50 m (a teleport: a battle, a door, fast travel)
            // swaps start at most every 2 s for that long -- a burst of promotions right after a teleport preceded the
            // allocator crash of run 20261025_121001.
            if (_lastPos.IsValid && (pos - _lastPos).Length > 50f) _calm = BattleSettings.TerrainRingTeleportCalm;
            _calm = Math.Max(0f, _calm - dt);
            _vel = FrameGovernor.Anchor.IsValid ? FrameGovernor.Velocity : _lastPos.IsValid && dt > 0f ? ((pos - _lastPos).Length > 50f ? Vec2.Zero : _vel * 0.9f + (pos - _lastPos) * (0.1f / dt)) : _vel;
            _lastPos = pos;
            if ((_logIn -= dt) <= 0f)
            {
                _logIn = 120f;
                int fine = 0;
                foreach (NodeState n in _nodes.Values) if (n.Fine) fine++;
                Log.Info($"terrain ring: {fine} nodes fine, {_swaps} swaps, {_deferrals} deferrals for agents; " +
                         $"physics built aside {TerrainLod.AsideBuilds}, old heightfields freed {TerrainLod.HeightfieldsFreed}");
            }
            if (_townLevel > 10 && (_probeIn -= dt) <= 0f) { _probeIn = 1f; ProbeTownScale(); }
            // A swap under way: one stage a frame.
            if (_swap != null)
            {
                // One stage a frame, started only when the frame governor's terrain grant covers that stage's usual cost
                // (or after a few refused frames).
                int stage = Math.Min(4, _swap.Stage);
                // (terrain_ring_paced=0, the default: every frame, as before the governor -- a node half-swapped over many
                // frames is the one state the old path never had.)
                if (BattleSettings.TerrainRingPaced && !FrameGovernor.MayStart(FrameGovernor.Slice.Terrain, StageMs[stage])) return;
                bool over = TerrainLod.Step(_swap);
                double took = _swap.Ms[stage];
                FrameGovernor.Spent(FrameGovernor.Slice.Terrain, took);
                StageMs[stage] = StageMs[stage] * 0.7 + took * 0.3;
                if (!over) return;
                Prepared p = _current;
                if (_swap.Error != null) Log.Info($"terrain ring: node {p.Node.X},{p.Node.Y} {(p.Promote ? "promotion" : "demotion")} failed: {_swap.Error}");
                else
                {
                    p.Node.Fine = p.Promote;
                    p.Node.Level = p.Promote ? p.Level : 0;
                    _swaps++;
                    Swaps = _swaps;
                    FineNodes += p.Promote ? 1 : -1;
                    if (!p.Promote) Demotions++;
                    // (The engine's state with it: the terrain's u16 quantisation range, the node's level, image and physics
                    // record -- heights outside that range would wrap in the height texture: "land gone", 2026-10-24.)
                    Log.Info($"terrain ring: node {p.Node.X},{p.Node.Y} {(p.Promote ? "fine" : "coarse")} -- {_swap}; {HeightCheck(p)}; " +
                             $"given {(float.IsNaN(p.GivenMin) ? Min(p.Heights) : p.GivenMin):F1}..{(float.IsNaN(p.GivenMin) ? Max(p.Heights) : p.GivenMax):F1}; {TerrainLod.Describe(Mission.Scene, p.Node.X, p.Node.Y)}");
                }
                _swap = null;
                _current = null;
                return;
            }
            if (_prep != null)
            {
                if (!_prep.IsCompleted) return;
                Prepared p = _prep.IsFaulted ? null : _prep.Result;
                if (_prep.IsFaulted) Log.Info($"terrain ring: preparing failed: {_prep.Exception?.GetBaseException().Message}");
                _prep = null;
                if (p == null) return;
                // Agent-safe: no AI agent where coarse and fine differ by more than 1 m.
                if (AgentsAtRisk(p) && p.Node.DeferredFor < MaxDefer)
                {
                    p.Node.DeferredFor += StartEvery;
                    _deferrals++;
                    return;
                }
                p.Node.DeferredFor = 0f;
                _current = p;
                _swap = p.Promote
                    ? TerrainLod.Begin(Mission.Scene, p.Node.X, p.Node.Y, p.Level, p.Heights, p.Mats, p.PhysLevel, p.PhysHeights, p.PhysMats)
                    : TerrainLod.Begin(Mission.Scene, p.Node.X, p.Node.Y, p.Level, p.Heights, p.Mats);
                if (p.Image != null) { _swap.HeightImage = p.Image; _swap.ImageMin = p.ImageMin; _swap.ImageMax = p.ImageMax; }
                return;
            }
            if ((_sinceStart += dt) < (_calm > 0f ? Math.Max(StartEvery, 2f) : StartEvery)) return;
            _sinceStart = 0f;
            int px = (int)Math.Floor(pos.x / _nodeSize), py = (int)Math.Floor(pos.y / _nodeSize);
            var want = new HashSet<long>();
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++) want.Add((px + dx) * 1000L + (py + dy));
            if (_vel.Length > 4f)
            {
                foreach (float secs in new[] { 25f, 45f })
                {
                    Vec2 a = pos + _vel * secs;
                    want.Add((long)Math.Floor(a.x / _nodeSize) * 1000L + (long)Math.Floor(a.y / _nodeSize));
                }
            }
            // Promotion first, nearest first.
            NodeState best = null;
            float bestD = float.MaxValue;
            foreach (long key in want)
            {
                int x = (int)(key / 1000), y = (int)(key % 1000);
                if (!HasFile(x, y)) continue;
                NodeState n = State(x, y);
                if (n.Fine) continue;
                var c = new Vec2((x + 0.5f) * _nodeSize, (y + 0.5f) * _nodeSize);
                float d = (c - pos).Length;
                if (d < bestD) { bestD = d; best = n; }
            }
            // (terrain_ring_max_fine: no promotion past that many fine nodes -- while demotion is off, the memory cap. With
            // terrain_ring_settlement_nodes the settlement nodes are outside it: Capped leaves them out.)
            int fineNow = 0;
            foreach (NodeState n in _nodes.Values) if (n.Fine && (_settle == null || !_settle.Contains(n.X * 1000L + n.Y))) fineNow++;
            bool bestIsSettle = best != null && _settle != null && _settle.Contains(best.X * 1000L + best.Y);
            if (best != null && (bestIsSettle || fineNow < BattleSettings.TerrainRingMaxFine)) { StartPromotion(best); return; }
            // Then the settlement nodes the ring does not want now, nearest first (terrain_ring_settlement_nodes).
            float settleReach = BattleSettings.TerrainRingSettlementReachM;
            if (_settle != null)
            {
                NodeState sBest = null;
                float sD = float.MaxValue;
                foreach (long key in _settle)
                {
                    NodeState n = State((int)(key / 1000), (int)(key % 1000));
                    if (n.Fine) continue;
                    float d = (new Vec2((n.X + 0.5f) * _nodeSize, (n.Y + 0.5f) * _nodeSize) - pos).Length;
                    if (!TerrainRingSettlementRules.Promote(d, settleReach)) continue;   // (terrain_ring_settlement_reach_m)
                    if (d < sD) { sD = d; sBest = n; }
                }
                if (sBest != null) { StartPromotion(sBest); return; }
            }
            // Then demotion of a fine node terrain_ring_demote_at or more nodes away (0: never -- the first demotions of a
            // real ride crashed the game, playtest 2026-10-24 14:20, a call through a null pointer ~1 s after them).
            int demoteAt = BattleSettings.TerrainRingDemoteAt;
            if (demoteAt <= 0) return;
            foreach (NodeState n in _nodes.Values)
            {
                if (!n.Fine || Math.Max(Math.Abs(n.X - px), Math.Abs(n.Y - py)) < demoteAt || want.Contains(n.X * 1000L + n.Y)) continue;
                // (settlement nodes stay fine, or with terrain_ring_settlement_reach_m until the player is a node past the reach)
                if (_settle != null && _settle.Contains(n.X * 1000L + n.Y) &&
                    !TerrainRingSettlementRules.Demote((new Vec2((n.X + 0.5f) * _nodeSize, (n.Y + 0.5f) * _nodeSize) - pos).Length, settleReach, _nodeSize)) continue;
                StartDemotion(n);
                return;
            }
        }

        private bool HasTownFile(int x, int y) => _townDir != null && File.Exists(Path.Combine(_townDir, $"{x}_{y}.u16"));

        private void StartPromotion(NodeState n)
        {
            if (HasTownFile(n.X, n.Y)) { StartTownPromotion(n); return; }
            Scene scene = Mission.Scene;
            IntPtr node = TerrainLod.FindNode(TerrainLod.ScenePointer(scene), n.X, n.Y);
            if (node == IntPtr.Zero) return;
            if (n.CoarseLevel < 0)
            {
                n.CoarseLevel = TerrainLod.Level(node);
                n.CoarseMats = TerrainLod.Materials(scene, n.X, n.Y);   // before any rebuild of the record
            }
            string file = Path.Combine(_dir, $"{n.X}_{n.Y}.u16");
            int physLevel = Math.Max(n.CoarseLevel, Math.Min(10, BattleSettings.TerrainRingPhysicsLevel));
            int v0 = (1 << n.CoarseLevel) + 1;
            long[] coarseMats = n.CoarseMats;
            float hmin = _hmin, span = (_hmax - _hmin) / 65535f;
            _prep = Task.Run(() =>
            {
                byte[] raw = File.ReadAllBytes(file);
                const int v = 1025;
                if (raw.Length != v * v * 2) throw new InvalidDataException($"{file}: {raw.Length} bytes");
                var h = new float[v * v];
                for (int i = 0; i < h.Length; i++) h[i] = hmin + (raw[2 * i] | (raw[2 * i + 1] << 8)) * span;
                var p = new Prepared { Node = n, Promote = true, Level = 10, Heights = h, FineH = h, PhysLevel = physLevel };
                p.Mats = TerrainLod.ResampleMaterials(coarseMats, v0, v);
                int vp = (1 << physLevel) + 1;
                p.PhysHeights = Sub(h, v, vp);
                p.PhysMats = TerrainLod.ResampleMaterials(coarseMats, v0, vp);
                p.Coarse = Sub(h, v, v0);
                return p;
            });
        }

        /// <summary>A town node: its data at the town level (V = 2^level + 1, the fine meta's range), the physics a level or two
        /// coarser, the height image quantised here on the worker (16.8M samples at level 12: the hitch's biggest managed part).</summary>
        private void StartTownPromotion(NodeState n)
        {
            Scene scene = Mission.Scene;
            IntPtr node = TerrainLod.FindNode(TerrainLod.ScenePointer(scene), n.X, n.Y);
            if (node == IntPtr.Zero) return;
            if (n.CoarseLevel < 0)
            {
                n.CoarseLevel = TerrainLod.Level(node);
                n.CoarseMats = TerrainLod.Materials(scene, n.X, n.Y);
            }
            string file = Path.Combine(_townDir, $"{n.X}_{n.Y}.u16");
            int level = _townLevel, physLevel = Math.Max(n.CoarseLevel, Math.Min(level, BattleSettings.TerrainRingTownPhysicsLevel));
            int v0 = (1 << n.CoarseLevel) + 1;
            long[] coarseMats = n.CoarseMats;
            float hmin = _hmin, span = (_hmax - _hmin) / 65535f;
            var (imgMin, imgMax) = TerrainLod.TerrainRange(scene);
            _prep = Task.Run(() =>
            {
                byte[] raw = File.ReadAllBytes(file);
                int v = (1 << level) + 1;
                if (raw.Length != v * v * 2) throw new InvalidDataException($"{file}: {raw.Length} bytes, level {level} wants {v * v * 2}");
                var h = new float[v * v];
                for (int i = 0; i < h.Length; i++) h[i] = hmin + (raw[2 * i] | (raw[2 * i + 1] << 8)) * span;
                var p = new Prepared { Node = n, Promote = true, Level = level, Heights = h, FineH = h, PhysLevel = physLevel };
                p.Mats = TerrainLod.ResampleMaterials(coarseMats, v0, v);
                int vp = (1 << physLevel) + 1;
                p.PhysHeights = physLevel == level ? h : Sub(h, v, vp);
                p.PhysMats = physLevel == level ? p.Mats : TerrainLod.ResampleMaterials(coarseMats, v0, vp);
                p.Coarse = Sub(h, v, v0);
                p.Image = TerrainLod.QuantiseImage(h, v, imgMin, imgMax);
                p.ImageMin = imgMin;
                p.ImageMax = imgMax;
                p.GivenMin = Min(h);
                p.GivenMax = Max(h);
                return p;
            });
        }

        private void StartDemotion(NodeState n)
        {
            string file = Path.Combine(_dir, $"{n.X}_{n.Y}.u16");
            int level = n.CoarseLevel, v0 = (1 << level) + 1;
            long[] mats = n.CoarseMats;
            float hmin = _hmin, span = (_hmax - _hmin) / 65535f;
            _prep = Task.Run(() =>
            {
                byte[] raw = File.ReadAllBytes(file);
                const int v = 1025;
                var h = new float[v * v];
                for (int i = 0; i < h.Length; i++) h[i] = hmin + (raw[2 * i] | (raw[2 * i + 1] << 8)) * span;
                float[] c = Sub(h, v, v0);
                return new Prepared { Node = n, Promote = false, Level = level, Heights = c, Mats = mats, Coarse = c, FineH = h };
            });
        }

        /// <summary>The engine's ground height (its physics heightfield) against the heights just given, at 25 points over
        /// the node: max and mean difference (the physics level is one coarser than the visual on a promotion).</summary>
        private string HeightCheck(Prepared p)
        {
            try
            {
                int v = (int)Math.Round(Math.Sqrt(p.Heights.Length));
                double max = 0, sum = 0;
                int n = 0;
                for (int i = 1; i <= 5; i++)
                    for (int k = 1; k <= 5; k++)
                    {
                        float u = i / 6f, w = k / 6f;
                        var at = new Vec2((p.Node.X + u) * _nodeSize, (p.Node.Y + w) * _nodeSize);
                        float engine = Mission.Scene.GetTerrainHeight(at, true);
                        float want = Bilinear(p.Heights, v, u, w);
                        double d = Math.Abs(engine - want);
                        max = Math.Max(max, d); sum += d; n++;
                    }
                return $"ground check: max {max:F2} m, mean {sum / n:F2} m off the given heights at 25 points";
            }
            catch (Exception e) { return "ground check failed: " + e.Message; }
        }

        /// <summary>The fine grid at a coarser level's vertices (every (v-1)/(n-1)-th vertex: the grids share them).</summary>
        private static float[] Sub(float[] h, int v, int n)
        {
            int step = (v - 1) / (n - 1);
            var d = new float[n * n];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++) d[i * n + k] = h[(i * step) * v + k * step];
            return d;
        }

        private bool AgentsAtRisk(Prepared p)
        {
            float x0 = p.Node.X * _nodeSize, y0 = p.Node.Y * _nodeSize;
            int v0 = (int)Math.Round(Math.Sqrt(p.Coarse.Length));
            foreach (Agent a in Mission.Agents)
            {
                if (a == null || !a.IsActive() || a.IsMainAgent) continue;
                Vec3 q = a.Position;
                float u = (q.x - x0) / _nodeSize, w = (q.y - y0) / _nodeSize;
                if (u < 0f || w < 0f || u > 1f || w > 1f) continue;
                float fine = Bilinear(p.FineH, (int)Math.Round(Math.Sqrt(p.FineH.Length)), u, w);
                float coarse = Bilinear(p.Coarse, v0, u, w);
                if (float.IsNaN(fine) || Math.Abs(fine - coarse) > AgentDiff) return true;
            }
            return false;
        }

        private static float Min(float[] a) { float m = float.MaxValue; foreach (float x in a) if (x < m) m = x; return m; }
        private static float Max(float[] a) { float m = float.MinValue; foreach (float x in a) if (x > m) m = x; return m; }

        private static float Bilinear(float[] g, int v, float u, float w)
        {
            if (g == null) return float.NaN;
            float fx = u * (v - 1), fy = w * (v - 1);
            int i = Math.Min((int)fx, v - 2), k = Math.Min((int)fy, v - 2);
            float tx = fx - i, ty = fy - k;
            float a = g[i * v + k], b = g[i * v + k + 1], c = g[(i + 1) * v + k], d = g[(i + 1) * v + k + 1];
            return (a * (1 - ty) + b * ty) * (1 - tx) + (c * (1 - ty) + d * ty) * tx;
        }
    }
}
