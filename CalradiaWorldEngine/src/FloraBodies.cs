using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>A flora cell's trunk or big rock that can take a body. Body null = a rock (native's flora rocks have none): a low dome.</summary>
    internal sealed class FloraBodySpot
    {
        public FloraBodySpot[] Owner;   // its cell's list when its body was made: another list on the row = another season
        public FloraCellRow Row;
        public PhysicsShape Body;
        public float Rock, X, Y, Z, Rx, Ry, Yaw, Scale;
        public GameEntity Live;
        public bool Far;                // far_tree_bodies_near: a map-wide flora tree (FarTreeBodies.cs), of the index below
        public FarTreeIndex Index;
        public bool Tree, Felled;   // flora_bodies_trees: a cell tree of our flora managers (its frame below); felled: never again
        public MatrixFrame Frame;
    }

    /// <summary>
    /// Bodies for the hand-placed trunks and big rocks of the map-wide flora cells, only round the player (battle_settings
    /// flora_bodies; FLORA_ENTITY_STREAMING.md step 5). The cells' meshes have none and 5 M instances could not carry them:
    /// a worker reads each cell's spots as it inflates the cell (a mesh's body is its variation's body_name in flora_kinds.xml;
    /// bushes and grass have none), and within flora_bodies_radius_m, nearest first and at most flora_bodies_budget wanted, each
    /// spot becomes one static entity with one variable-rate body (agents meet nothing else), which goes again 15 % further
    /// out. Only where the cell's meshes are in the world (no invisible walls), never on top of an agent, a few a frame, and
    /// none on a frame the loader read or removed a piece or that follows a long one unless a body is close. The PhysX cost
    /// follows static bodies and their churn (WORLD_ARCHITECTURE_V2 part 3), which the radius, the cap and the 15 % bound.
    /// </summary>
    public partial class NativeSettlementLoader
    {
        private const float BodyRecheckMove = 8f, BodyHysteresis = 1.15f, BodyClearM = 3f;
        private static float BodyUrgentM => BattleSettings.FloraBodiesUrgentM;
        private const int BodyStarveFrames = 8;
        private Dictionary<string, (string Body, float Rock)> _floraBodyKinds;
        private readonly Dictionary<string, PhysicsShape> _floraShapes = new Dictionary<string, PhysicsShape>();
        private readonly Dictionary<int, Vec3[]> _rockDomes = new Dictionary<int, Vec3[]>();
        private readonly List<FloraBodySpot> _bodyLive = new List<FloraBodySpot>();
        private readonly List<FloraBodySpot> _bodyAdd = new List<FloraBodySpot>();
        private readonly List<GameEntity> _bodyGone = new List<GameEntity>();
        private readonly List<(float D, FloraBodySpot Spot)> _bodyNear = new List<(float, FloraBodySpot)>();
        private readonly MBList<Agent> _bodyAgents = new MBList<Agent>();
        private readonly System.Diagnostics.Stopwatch _bodyClock = new System.Diagnostics.Stopwatch();
        private Vec2 _bodyAt = Vec2.Invalid;
        private DateTime _bodyCheck, _bodyLog;
        private PhysicsMaterial _woodMaterial, _stoneMaterial;
        private float _bodyReach;
        private int _bodyStarved, _bodyAdded, _bodyRemoved, _bodyDeferred, _bodyFailed, _bodyShown, _bodyLoggedAt, _bodyHeld;
        private double _bodyAddMs, _bodyWorstMs, _bodyRemoveMs, _bodyRemoveWorstMs;

        /// <summary>On the loading screen (FloraRegionsInit): flora_kinds' body names read and their shapes loaded, so that no
        /// first use reads one from disk in play.</summary>
        private void FloraBodiesInit()
        {
            _floraBodyKinds = null;
            _floraShapes.Clear();
            _bodyLive.Clear();
            _bodyAdd.Clear();
            _bodyGone.Clear();
            _bodyAt = Vec2.Invalid;
            _bodyReach = BattleSettings.FloraBodiesRadiusM;
            _bodyAdded = _bodyRemoved = _bodyDeferred = _bodyFailed = _bodyShown = _bodyLoggedAt = _bodyHeld = 0;
            _bodyAddMs = _bodyWorstMs = _bodyRemoveMs = _bodyRemoveWorstMs = 0;
            if (!BattleSettings.FloraBodies) { FarBodiesInit(); return; }
            var w = System.Diagnostics.Stopwatch.StartNew();
            var kinds = new Dictionary<string, (string, float)>();
            try
            {
                foreach (string m in new[] { "Native", "SandBoxCore", "SandBox", "NavalDLC" })
                {
                    string f = Path.Combine(BasePath.Name, "Modules", m, "ModuleData", "flora_kinds.xml");
                    if (File.Exists(f)) ReadBodyKinds(f, kinds);
                }
                // far_tree_bodies_near: the map-wide woods are our module's own kinds (cwe_near_*: the stock meshes and bodies under
                // other kind names); without them no far trunk found its body (ride 20261207_195450: 22 spots in 4 km)
                string own = Path.Combine(ModulePaths.Own, "ModuleData", "flora_kinds.xml");
                if (BattleSettings.FarTreeBodiesNear && File.Exists(own)) ReadBodyKinds(own, kinds);
            }
            catch (Exception e)
            {
                Log.Info($"flora bodies: flora_kinds unreadable, no bodies: {e.GetType().Name}: {e.Message}");
                return;
            }
            var names = new HashSet<string>();
            foreach ((string body, float _) in kinds.Values) if (body != null) names.Add(body);
            foreach (string b in names) PhysicsShape.AddPreloadQueueWithName(b, new Vec3(1f, 1f, 1f));
            PhysicsShape.ProcessPreloadQueue();
            int missing = 0;
            foreach (string b in names)
            {
                PhysicsShape s = PhysicsShape.GetFromResource(b, true);
                if (s != null) _floraShapes[b] = s;
                else missing++;
            }
            _woodMaterial = PhysicsMaterial.GetFromName("wood");
            _stoneMaterial = PhysicsMaterial.GetFromName("stone");
            _floraBodyKinds = kinds;
            FarBodiesInit();
            Log.Info($"flora bodies: {kinds.Count} meshes can take a body, {_floraShapes.Count} shapes loaded ({missing} missing) in {w.ElapsedMilliseconds} ms; radius {BattleSettings.FloraBodiesRadiusM:F0} m, at most {BattleSettings.FloraBodiesBudget}");
        }

        /// <summary>mesh -> (its body, or null and its bounding radius for a big rock). Only meshes with a body or of a kind
        /// that can be a big rock: everything else (bushes, grass, saplings, stones) stays out of the table.</summary>
        private static void ReadBodyKinds(string file, Dictionary<string, (string, float)> into)
        {
            var inv = CultureInfo.InvariantCulture;
            bool rock = false, grass = false;
            using (XmlReader r = XmlReader.Create(file, new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true }))
            {
                while (r.Read())
                {
                    if (r.NodeType != XmlNodeType.Element) continue;
                    if (r.Name == "flora_kind")
                    {
                        rock = (r.GetAttribute("name") ?? "").StartsWith("rock_new", StringComparison.Ordinal);   // native's only flora rocks near 1 m of radius
                        grass = false;
                    }
                    else if (r.Name == "flag" && r.GetAttribute("name") == "is_grass" && r.GetAttribute("value") == "true") grass = true;
                    else if (r.Name == "flora_variation" && !grass)
                    {
                        string mesh = r.GetAttribute("name"), body = r.GetAttribute("body_name");
                        if (string.IsNullOrEmpty(mesh)) continue;
                        if (!string.IsNullOrEmpty(body)) into[mesh] = (body, 0f);
                        else if (rock && float.TryParse(r.GetAttribute("bb_radius"), NumberStyles.Float, inv, out float bb)) into[mesh] = (null, bb);
                    }
                }
            }
        }

        /// <summary>On the worker that inflates a cell's scene: its spots. The cell scenes are ours (flora_cells._comp), so a plain
        /// scan: attributes name, position, rotation, scale in that order, the position relative to the cell's centre.</summary>
        private void ReadBodySpots(byte[] xml, int length, FloraCellRow row, List<FloraBodySpot> spots)
        {
            string s = Encoding.ASCII.GetString(xml, 0, length);
            const string Tag = "<meta_mesh_component name=\"";
            float rockMin = BattleSettings.FloraBodiesRockMinM;
            int at = 0;
            while ((at = s.IndexOf(Tag, at, StringComparison.Ordinal)) >= 0)
            {
                at += Tag.Length;
                int end = s.IndexOf('"', at);
                if (end < 0) break;
                if (!_floraBodyKinds.TryGetValue(s.Substring(at, end - at), out (string Body, float Rock) kind)) { at = end; continue; }
                PhysicsShape shape = null;
                if (kind.Body != null && !_floraShapes.TryGetValue(kind.Body, out shape)) { at = end; continue; }
                float[] v = new float[9];
                int vi = 0, p = end;
                foreach (string attr in BodyAttrs)
                {
                    p = s.IndexOf(attr, p, StringComparison.Ordinal) + attr.Length;
                    int q = s.IndexOf('"', p);
                    string[] parts = s.Substring(p, q - p).Split(',');
                    for (int i = 0; i < 3; i++) v[vi++] = float.Parse(parts[i], CultureInfo.InvariantCulture);
                    p = q;
                }
                at = p;
                float sc = v[6];
                if (shape == null && kind.Rock * sc < rockMin) continue;
                spots.Add(new FloraBodySpot
                {
                    Row = row,
                    Body = shape,
                    Rock = shape == null ? kind.Rock * sc : 0f,
                    X = row.Centre.x + v[0],
                    Y = row.Centre.y + v[1],
                    Z = v[2],
                    Rx = v[3],
                    Ry = v[4],
                    Yaw = v[5],
                    // In steps: the engine's shape preload takes a scale, so its cache may hold one body per scale.
                    Scale = Math.Max(0.4f, (float)Math.Round(sc * 5f) / 5f),
                });
            }
        }

        private static readonly string[] BodyAttrs = { "position=\"", "rotation=\"", "scale=\"" };

        private static bool BodyCellLive(Settlement s, FloraBodySpot[] owner) =>
            s != null && owner != null && s.Complete && !s.Removing && s.FloraRow.BodySpots == owner;

        /// <summary>Whether a spot's source is still in: its cell's scene (the cells' own trunks) or its cell's trees (a tree spot).</summary>
        private static bool SpotLive(FloraBodySpot spot, FloraBodySpot[] owner) =>
            spot.Far ? spot.Index != null && spot.Index == _farIndexNow :
            spot.Tree ? !spot.Felled && owner != null && spot.Row.TreeEntries != null && spot.Row.TreeBodySpots == owner
                      : BodyCellLive(spot.Row.Active as Settlement, owner);

        private readonly List<(FloraCellRow Row, List<FloraBodySpot> Spots)> _treeBodyReady = new List<(FloraCellRow, List<FloraBodySpot>)>();
        private int _treeBodyRows, _treeBodyFaults;

        /// <summary>flora_bodies_trees: a near cell's trees read again on a worker (ReadTrees: the felled left out) as body spots,
        /// the trees whose variation's mesh has a body_name only. Read-only tables on the worker (set on the loading screen).</summary>
        private void TreeBodyRead(FloraCellRow row)
        {
            if (row.TreeBodyReading || _floraBodyKinds == null) return;
            if (!Gameplay.Alive.KindMeshes.Ready) { Gameplay.Alive.KindMeshes.Begin(); return; }   // (a lookup before it is read finds no mesh)
            row.TreeBodyReading = true;
            string season = Gameplay.Alive.Felling.Season();
            System.Threading.Tasks.Task.Run(() =>
            {
                var spots = new List<FloraBodySpot>();
                try
                {
                    foreach ((int kind, int var, MatrixFrame f) in ReadTrees(row))
                    {
                        if (!_treeKindName.TryGetValue(kind, out string kn)) continue;
                        string mesh = Gameplay.Alive.KindMeshes.Mesh(kn, season, var);
                        if (mesh == null || !_floraBodyKinds.TryGetValue(mesh, out (string Body, float Rock) k) || k.Body == null) continue;
                        if (!_floraShapes.TryGetValue(k.Body, out PhysicsShape shape)) continue;
                        float sc = TreeBodyRules.Scale(f.rotation.s.Length);
                        MatrixFrame frame = f;
                        frame.rotation.Orthonormalize();
                        frame.rotation.ApplyScaleLocal(sc);
                        spots.Add(new FloraBodySpot { Row = row, Body = shape, Tree = true, X = f.origin.x, Y = f.origin.y, Z = f.origin.z, Scale = sc, Frame = frame });
                    }
                }
                catch (Exception) { spots = null; }
                lock (_treeBodyReady) _treeBodyReady.Add((row, spots));
            });
        }

        /// <summary>The worker's reads in (main thread): a row still in takes its spots, less any felled since the read.</summary>
        private void TreeBodyTake()
        {
            lock (_treeBodyReady)
            {
                if (_treeBodyReady.Count == 0) return;
                Gameplay.Alive.FelledSet felled = BattleSettings.TreeFelling ? Felled : Gameplay.Alive.FelledSet.Empty;
                foreach ((FloraCellRow row, List<FloraBodySpot> spots) in _treeBodyReady)
                {
                    row.TreeBodyReading = false;
                    if (spots == null) { _treeBodyFaults++; row.TreeBodySpots = new FloraBodySpot[0]; continue; }
                    if (row.TreeEntries == null) continue;   // (gone while it was read: read again when it is back and near)
                    if (felled.Count > 0)
                        foreach (FloraBodySpot s in spots)
                            if (!Standing(row, s.X, s.Y)) s.Felled = true;
                    row.TreeBodySpots = spots.ToArray();
                    _treeBodyRows++;
                }
                _treeBodyReady.Clear();
            }
        }

        /// <summary>Whether a tree at (x, y) is still among the row's records (tree_felling keeps them; without it nothing is felled).</summary>
        private static bool Standing(FloraCellRow row, float x, float y)
        {
            if (row.TreeRecs == null) return true;
            foreach (var r in row.TreeRecs)
                if (Math.Abs(r.Frame.origin.x - x) < 0.01f && Math.Abs(r.Frame.origin.y - y) < 0.01f) return true;
            return false;
        }

        /// <summary>R-137: a felled cell tree's trunk body goes at once (the copy falls through where it stood).</summary>
        private void TreeBodyFelled(FloraCellRow row, float x, float y)
        {
            if (row.TreeBodySpots == null) return;
            foreach (FloraBodySpot s in row.TreeBodySpots)
            {
                if (s.Felled || Math.Abs(s.X - x) > 0.01f || Math.Abs(s.Y - y) > 0.01f) continue;
                s.Felled = true;
                if (s.Live != null)
                {
                    _bodyLive.Remove(s);
                    try { s.Live.Remove(0); s.Live.ManualInvalidate(); } catch (Exception) { }
                    s.Live = null;
                    _bodyRemoved++;
                }
                return;
            }
        }

        /// <summary>R-137: the body a felled trunk takes once it lies at rest (its variation's body_name at the trunk's frame, scaled
        /// as the standing ones are); null when it has none or flora_bodies is off.</summary>
        internal GameEntity LyingTrunkBody(string mesh, MatrixFrame at)
        {
            if (mesh == null || _floraBodyKinds == null || !_floraBodyKinds.TryGetValue(mesh, out (string Body, float Rock) k) || k.Body == null) return null;
            if (!_floraShapes.TryGetValue(k.Body, out PhysicsShape shape)) return null;
            try
            {
                GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
                e.Name = "cwe_felled_body";
                MatrixFrame f = at;
                float sc = TreeBodyRules.Scale(f.rotation.s.Length);
                f.rotation.Orthonormalize();
                f.rotation.ApplyScaleLocal(sc);
                e.SetGlobalFrame(f);
                e.AddPhysics(1f, Vec3.Zero, shape, Vec3.Zero, Vec3.Zero, _woodMaterial, true, 0);
                e.CreateVariableRatePhysics(true);
                return e;
            }
            catch (Exception ex)
            {
                Log.Info($"felling: the lying trunk's body failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>The loader's tick, after its streaming step.</summary>
        private void FloraBodiesStep(Vec2 player)
        {
            if (_floraBodyKinds == null || _floraDir == null) return;
            _bodyClock.Restart();
            if (!_bodyAt.IsValid || (player - _bodyAt).Length >= BodyRecheckMove || DateTime.UtcNow >= _bodyCheck) BodyRefresh(player);
            if (_bodyGone.Count > 0 || _bodyAdd.Count > 0) BodyWork(player);
            if (BodyLogOn && DateTime.UtcNow >= _bodyLogNext) BodyLogLine(player);
            double ms = _bodyClock.Elapsed.TotalMilliseconds;
            StreamSpentMs += ms;
            Gameplay.World.FrameGovernor.Spent(Gameplay.World.FrameGovernor.Slice.Settlements, ms);
            if (DateTime.UtcNow >= _bodyLog && _bodyAdded != _bodyLoggedAt)
            {
                _bodyLog = DateTime.UtcNow.AddSeconds(30);
                _bodyLoggedAt = _bodyAdded;
                Log.Info($"flora bodies: {_bodyLive.Count} live{(FarTreeGate.ThisWorld ? $" ({FarBodiesLive} far-tier trunks of {_farMade} spots made)" : "")}, reach {_bodyReach:F0} m, {_bodyAdd.Count} to add; {_bodyAdded} added (mean {_bodyAddMs / Math.Max(1, _bodyAdded):F3} ms, worst {_bodyWorstMs:F2} ms), {_bodyRemoved} removed (mean {_bodyRemoveMs / Math.Max(1, _bodyRemoved):F3} ms, worst {_bodyRemoveWorstMs:F2} ms), {_bodyDeferred} waits on an agent, {_bodyHeld} frames held for a settlement, {_bodyFailed} failed");
            }
        }

        /// <summary>What should stand now: live spots out of reach or whose cell is going are taken off, the rest in range wait
        /// nearest first. In a thick wood the nearest flora_bodies_budget set the reach (the trunks hide what is further anyway).</summary>
        private void BodyRefresh(Vec2 player)
        {
            _bodyAt = player;
            _bodyCheck = DateTime.UtcNow.AddSeconds(0.25);
            // far_tree_bodies_near on this world: one wider ring and cap for every trunk (the user, 12-07: no party seen walking through trees)
            bool wide = FarTreeGate.ThisWorld;
            float radius = wide ? BattleSettings.FarTreeBodiesRadiusM : BattleSettings.FloraBodiesRadiusM;
            float reach2 = radius * radius * BodyHysteresis * BodyHysteresis;
            _bodyNear.Clear();
            foreach (Settlement s in _floraActive)
            {
                FloraBodySpot[] spots = s.FloraRow.BodySpots;
                if (!BodyCellLive(s, spots)) continue;
                float half = FloraIsNear(s.Id) ? 91f : 182f;   // half a cell's diagonal
                if ((s.Centre - player).Length > radius * BodyHysteresis + half) continue;
                foreach (FloraBodySpot spot in spots)
                {
                    float dx = spot.X - player.x, dy = spot.Y - player.y, d = dx * dx + dy * dy;
                    if (d <= reach2) _bodyNear.Add((d, spot));
                }
            }
            if (BattleSettings.FloraBodiesTrees && BattleSettings.FloraCellsTreesNative)
            {
                TreeBodyTake();
                foreach (FloraCellRow row in _treeRows)
                {
                    if (row.TreeEntries == null || !TreeBodyRules.RowNear((row.Centre - player).Length, radius * BodyHysteresis)) continue;
                    FloraBodySpot[] spots = row.TreeBodySpots;
                    if (spots == null) { TreeBodyRead(row); continue; }
                    foreach (FloraBodySpot spot in spots)
                    {
                        if (spot.Felled) continue;
                        float dx = spot.X - player.x, dy = spot.Y - player.y, d = dx * dx + dy * dy;
                        if (d <= reach2) _bodyNear.Add((d, spot));
                    }
                }
            }
            _farIndexNow = _farIndex;
            if (BattleSettings.FarTreeBodiesNear) FarBodyNear(player, radius * BodyHysteresis, reach2);
            _bodyNear.Sort((a, b) => a.D.CompareTo(b.D));
            int budget = wide ? BattleSettings.FarTreeBodiesBudget : BattleSettings.FloraBodiesBudget;
            float reach = radius;
            // (what stays out to the keep ring counts too: at even density, a quarter of the budget, so the live count holds to it.)
            if (_bodyNear.Count > budget * 3 / 4) reach = Math.Min(radius, (float)Math.Sqrt(_bodyNear[budget * 3 / 4].D));
            _bodyReach = reach;
            float keep = reach * reach * BodyHysteresis * BodyHysteresis, add = reach * reach;
            for (int i = _bodyLive.Count - 1; i >= 0; i--)
            {
                FloraBodySpot spot = _bodyLive[i];
                float dx = spot.X - player.x, dy = spot.Y - player.y;
                if (SpotLive(spot, spot.Owner) && dx * dx + dy * dy <= keep) continue;
                _bodyGone.Add(spot.Live);
                spot.Live = null;
                _bodyLive[i] = _bodyLive[_bodyLive.Count - 1];
                _bodyLive.RemoveAt(_bodyLive.Count - 1);
            }
            _bodyAdd.Clear();
            foreach ((float d, FloraBodySpot spot) in _bodyNear)
            {
                if (d > add) break;
                if (spot.Live == null) _bodyAdd.Add(spot);
            }
        }

        /// <summary>Removals, then the nearest additions, a few a frame within flora_bodies_budget_ms; nothing on a frame that is
        /// already heavy unless the next body is close or the queue has waited BodyStarveFrames frames. With
        /// flora_bodies_adds_first the additions go first and on heavy frames too; only the removals wait.</summary>
        private void BodyWork(Vec2 player)
        {
            bool close = false;
            if (_bodyAdd.Count > 0)
            {
                float dx = _bodyAdd[0].X - player.x, dy = _bodyAdd[0].Y - player.y;
                close = dx * dx + dy * dy < BodyUrgentM * BodyUrgentM;
            }
            float skipOver = BattleSettings.StreamSkipOverMs;
            bool heavy = StreamedThisFrame || (skipOver > 0f && _lastFrameMs > skipOver);
            // The rides' long frames are a settlement's own bodies and copies while flora bodies churn (FLORA_ENTITY_STREAMING.md).
            bool hold = BattleSettings.FloraBodiesHold && (WorkingOnSettlement() || _settlementBodiesLater.Count > 0);
            if (hold) _bodyHeld++;
            if (hold && !close) return;
            // Adds first: a body costs ~0.06 ms and a removal ~0.4 ms (perf's rides 2026-11-02), and a far body left a while longer
            // costs the player nothing, so additions go on even on a heavy frame and removals wait for a light one.
            bool addsFirst = BattleSettings.FloraBodiesAddsFirst;
            bool skip = heavy && !close && ++_bodyStarved <= BodyStarveFrames;
            if (skip && !addsFirst) return;
            int ops = heavy && !addsFirst ? 1 : BattleSettings.FloraBodiesPerFrame;
            if (!skip) _bodyStarved = 0;
            double budget = BattleSettings.FloraBodiesBudgetMs;
            if (addsFirst) ops = BodyAddSome(player, hold, ops, budget);
            if (skip) return;
            if (addsFirst && heavy) ops = Math.Min(ops, 1);
            while (!hold && _bodyGone.Count > 0 && ops > 0 && _bodyClock.Elapsed.TotalMilliseconds < budget)
            {
                GameEntity e = _bodyGone[_bodyGone.Count - 1];
                _bodyGone.RemoveAt(_bodyGone.Count - 1);
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    e.Remove(0);
                    e.ManualInvalidate();
                }
                catch (Exception ex)
                {
                    Log.Info($"flora bodies: remove failed: {ex.GetType().Name}: {ex.Message}");
                }
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                _bodyRemoveMs += ms;
                if (ms > _bodyRemoveWorstMs) _bodyRemoveWorstMs = ms;
                _bodyRemoved++;
                ops--;
            }
            if (!addsFirst) BodyAddSome(player, hold, ops, budget);
        }

        /// <summary>The nearest additions, up to ops and the frame's time; returns the ops left.</summary>
        private int BodyAddSome(Vec2 player, bool hold, int ops, double budget)
        {
            int next = 0;
            while (next < _bodyAdd.Count && ops > 0 && _bodyClock.Elapsed.TotalMilliseconds < budget)
            {
                FloraBodySpot spot = _bodyAdd[next];
                if (hold && (spot.X - player.x) * (spot.X - player.x) + (spot.Y - player.y) * (spot.Y - player.y) >= BodyUrgentM * BodyUrgentM) break;
                next++;
                if (spot.Live != null || !SpotLive(spot, spot.Far ? null : spot.Tree ? spot.Row.TreeBodySpots : spot.Row.BodySpots)) continue;
                ops--;
                if (BodyAgentOnTop(spot)) _bodyDeferred++;   // (back in the queue at the next refresh)
                else BodyCreate(spot);
            }
            if (next > 0) _bodyAdd.RemoveRange(0, next);
            return ops;
        }

        // Test word "bodylog": every 5 s how many spots within the radius have their body, and what holds the rest back.
        private static readonly bool BodyLogOn = AutoTest.Enabled && Array.IndexOf(AutoTest.Arguments, "bodylog") >= 0;
        private DateTime _bodyLogNext;
        private void BodyLogLine(Vec2 player)
        {
            _bodyLogNext = DateTime.UtcNow.AddSeconds(5);
            float r2 = BattleSettings.FloraBodiesRadiusM * BattleSettings.FloraBodiesRadiusM;
            int near = 0, have = 0;
            float nearestWithout = -1f;
            foreach ((float d, FloraBodySpot spot) in _bodyNear)
            {
                if (d > r2) break;
                near++;
                if (spot.Live != null) have++;
                else if (nearestWithout < 0f) nearestWithout = (float)Math.Sqrt(d);
            }
            bool hold = BattleSettings.FloraBodiesHold && (WorkingOnSettlement() || _settlementBodiesLater.Count > 0);
            Log.Info($"flora bodies log: at ({player.x:F0},{player.y:F0}), {have} of {near} spots within {BattleSettings.FloraBodiesRadiusM:F0} m have a body, nearest without {nearestWithout:F0} m; {_bodyLive.Count} live, reach {_bodyReach:F0} m, {_bodyAdd.Count} to add, {_bodyGone.Count} to remove; {_floraActive.Count} cells active; hold {hold}, working {_working ?? "none"}, {_settlementBodiesLater.Count} settlement bodies later");
        }

        internal int FloraBodiesLive => _bodyLive.Count;
        // Test word "trunkfar" (with trunkhit:): only a far-tier trunk (far_tree_bodies_near) is charged.
        private static readonly bool TrunkFarOnly = AutoTest.Enabled && Array.IndexOf(AutoTest.Arguments, "trunkfar") >= 0;

        /// <summary>The trunkhit test: the nearest live trunk 12-35 m away with no other live body within 2.5 m of the line to it.</summary>
        internal bool FloraBodyToCharge(Vec2 from, out Vec2 trunk, out int live)
        {
            trunk = Vec2.Invalid;
            live = _bodyLive.Count;
            float best = float.MaxValue;
            FloraBodySpot pick = null;
            foreach (FloraBodySpot spot in _bodyLive)
            {
                if (spot.Body == null || (TrunkFarOnly && !spot.Far)) continue;
                var at = new Vec2(spot.X, spot.Y);
                float d = (at - from).Length;
                if (d < 12f || d > 35f || d >= best) continue;
                Vec2 dir = (at - from).Normalized();
                bool clear = true;
                foreach (FloraBodySpot other in _bodyLive)
                {
                    if (other == spot) continue;
                    var o = new Vec2(other.X, other.Y);
                    float along = (o - from).DotProduct(dir);
                    if (along > 0f && along < d + 1f && Math.Abs((o - from).DotProduct(new Vec2(-dir.y, dir.x))) < 2.5f + other.Rock) { clear = false; break; }
                }
                if (!clear) continue;
                best = d;
                trunk = at;
                pick = spot;
            }
            if (pick != null)
                Log.Info($"flora bodies: trunk to charge at ({pick.X:F1},{pick.Y:F1}){(pick.Far ? " (a far-tier tree)" : "")}: {pick.Body.GetName()} scale {pick.Scale:F1}, {ShapeReach(pick.Body, pick.Scale, HorseCapsuleZ, out _)}");
            return trunk.IsValid;
        }

        // Native monsters.xml: the horse's one body capsule (radius 0.4) runs 1.15 m above its feet.
        private const float HorseCapsuleZ = 1.15f;

        /// <summary>How far a body reaches out from its spot's centre at height z above its foot, in metres at the instance's scale,
        /// from the shape's own capsules, spheres and triangle meshes (trunks stand near upright, so the tilt is left out).</summary>
        private static string ShapeReach(PhysicsShape s, float scale, float z, out float reach)
        {
            reach = 0f;
            float zl = z / scale;
            int nc = s.CapsuleCount(), ns = s.SphereCount(), nm = s.TriangleMeshCount(), tris = 0;
            var c = new CapsuleData();
            for (int i = 0; i < nc; i++)
            {
                s.GetCapsule(ref c, i);
                if (zl < Math.Min(c.P1.z, c.P2.z) - c.Radius || zl > Math.Max(c.P1.z, c.P2.z) + c.Radius) continue;
                float dz = c.P2.z - c.P1.z, t = Math.Abs(dz) < 1e-4f ? 0.5f : Math.Max(0f, Math.Min(1f, (zl - c.P1.z) / dz));
                Vec3 a = c.P1 + (c.P2 - c.P1) * t;
                reach = Math.Max(reach, (a.AsVec2.Length + c.Radius) * scale);
            }
            var sp = new SphereData();
            for (int i = 0; i < ns; i++)
            {
                s.GetSphere(ref sp, i);
                float h = sp.Radius * sp.Radius - (zl - sp.Origin.z) * (zl - sp.Origin.z);
                if (h > 0f) reach = Math.Max(reach, (sp.Origin.AsVec2.Length + (float)Math.Sqrt(h)) * scale);
            }
            var tri = new Vec3[3];
            for (int m = 0; m < nm; m++)
            {
                int n = s.TriangleCountInTriangleMesh(m);
                tris += n;
                for (int i = 0; i < n; i++)
                {
                    s.GetTriangle(tri, m, i);
                    foreach (Vec3 v in tri) if (Math.Abs(v.z - zl) < 0.5f) reach = Math.Max(reach, v.AsVec2.Length * scale);
                }
            }
            return $"{nc} capsules, {ns} spheres, {nm} triangle meshes ({tris} triangles); reaches {reach:F2} m from its centre at {z:F2} m up";
        }

        private bool WorkingOnSettlement() =>
            _working != null && _settlements.TryGetValue(_working, out Settlement s) && (s.Kind != "tile" || s.Cell);

        private bool BodyAgentOnTop(FloraBodySpot spot)
        {
            float clear = BodyClearM + spot.Rock;
            var at = new Vec2(spot.X, spot.Y);
            Agent me = Mission.MainAgent;
            if (me != null && (me.Position.AsVec2 - at).Length < clear) return true;
            _bodyAgents.Clear();
            Mission.GetNearbyAgents(at, clear, _bodyAgents);
            foreach (Agent a in _bodyAgents) if (a.IsActive() && Math.Abs(a.Position.z - spot.Z) < 8f) return true;
            return false;
        }

        private void BodyCreate(FloraBodySpot spot)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
                e.Name = "cwe_flora_body";
                MatrixFrame frame = MatrixFrame.Identity;
                frame.origin = new Vec3(spot.X, spot.Y, spot.Z);
                if (spot.Tree)
                {
                    e.SetGlobalFrame(spot.Frame);
                    e.AddPhysics(1f, Vec3.Zero, spot.Body, Vec3.Zero, Vec3.Zero, _woodMaterial, true, 0);
                }
                else if (spot.Body != null)
                {
                    frame.rotation.ApplyEulerAngles(new Vec3(spot.Rx, spot.Ry, spot.Yaw));
                    frame.rotation.ApplyScaleLocal(spot.Scale);
                    e.SetGlobalFrame(frame);
                    e.AddPhysics(1f, Vec3.Zero, spot.Body, Vec3.Zero, Vec3.Zero, _woodMaterial, true, 0);
                }
                else
                {
                    e.SetGlobalFrame(frame);
                    AddRockDome(e, spot.Rock);
                }
                e.CreateVariableRatePhysics(true);
                spot.Owner = spot.Far ? null : spot.Tree ? spot.Row.TreeBodySpots : spot.Row.BodySpots;
                spot.Live = e;
                _bodyLive.Add(spot);
                if (BodyLogOn && _bodyShown < 6)   // (test word bodylog: the shape calls stay off the shipping path)
                {
                    _bodyShown++;
                    // (not ComputeGlobalPhysicsBoundingBoxMinMax: it gives the rotated corners, so widths came out negative)
                    Log.Info($"flora bodies: {(spot.Body != null ? spot.Body.GetName() : "rock dome")} scale {spot.Scale:F1}: " +
                             (spot.Body != null ? ShapeReach(spot.Body, spot.Scale, HorseCapsuleZ, out _) : $"radius {spot.Rock:F2} m"));
                }
            }
            catch (Exception ex)
            {
                if (_bodyFailed++ < 5) Log.Info($"flora bodies: create failed: {ex.GetType().Name}: {ex.Message}");
            }
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _bodyAdded++;
            FloraBodiesMade++;
            _bodyAddMs += ms;
            if (ms > _bodyWorstMs) _bodyWorstMs = ms;
        }

        private static readonly int[] DomeIndices = BuildDomeIndices();

        private static int[] BuildDomeIndices()
        {
            var t = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                t.AddRange(new[] { i, j, i + 6, j, j + 6, i + 6, i + 6, j + 6, 12 });
            }
            return t.ToArray();
        }

        /// <summary>A rock's body: six sides from under the ground to a narrower ring, a centre on top, in 25 cm steps of its
        /// mesh's bounding radius: cooked collision, the road agents are known to collide with (CustomAssets.AddCollision).</summary>
        private void AddRockDome(GameEntity e, float bounding)
        {
            int key = (int)Math.Round(bounding * 4f);
            if (!_rockDomes.TryGetValue(key, out Vec3[] verts))
            {
                float r = key / 4f * 0.8f;
                verts = new Vec3[13];
                for (int i = 0; i < 6; i++)
                {
                    float a = i * (float)Math.PI / 3f, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    verts[i] = new Vec3(c * r, s * r, -0.5f * r);
                    verts[i + 6] = new Vec3(c * r * 0.7f, s * r * 0.7f, r * 0.8f);
                }
                verts[12] = new Vec3(0f, 0f, r * 1.1f);
                _rockDomes[key] = verts;
            }
            GCHandle vh = GCHandle.Alloc(verts, GCHandleType.Pinned), ih = GCHandle.Alloc(DomeIndices, GCHandleType.Pinned);
            try
            {
                e.ReplacePhysicsBodyWithQuadPhysicsBody((UIntPtr)(ulong)vh.AddrOfPinnedObject().ToInt64(), verts.Length,
                    _stoneMaterial, BodyFlags.None, (UIntPtr)(ulong)ih.AddrOfPinnedObject().ToInt64(), DomeIndices.Length);
            }
            finally
            {
                vh.Free();
                ih.Free();
            }
        }
    }
}
