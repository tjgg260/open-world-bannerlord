using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Objects.Siege;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// One settlement's siege layer (tools/world/siege_layer.py) loaded into the running world while it is besieged,
    /// and removed again afterwards: its siege-only entities (deployment points, engine spawners, strategic areas,
    /// spawn sets, barricades), the tower and ram paths, and the scripted navmesh faces the world bake left out
    /// (ladders, tower ditch / soil faces). Peacetime memory is untouched: nothing of it exists until Load.
    /// Files: SiegeLayers/&lt;world&gt;/&lt;id&gt;.pack + .tsv and NavMeshPrefabs/cwe_siege_&lt;id&gt;.bin in this module's own folder
    /// (or the world data folder).
    /// </summary>
    public sealed class SiegeLayer
    {
        private static readonly Regex NavVar = new Regex("(<variable name=\"[^\"]*(?:[Nn]av[Mm]esh|NavigationMesh)[^\"]*\" value=\")(\\d+)(\")");

        public string Id { get; private set; }
        public Vec2 Centre { get; private set; }
        /// <summary>The walled interior + 30 m (native_settlements radius) and the settlement's own ground reach.</summary>
        public float Radius { get; private set; }
        public float Outer { get; private set; }
        public List<GameEntity> Roots { get; } = new List<GameEntity>();
        /// <summary>Mission objects the layer brought (spawned siege engines included), in registration order.</summary>
        public List<MissionObject> Objects { get; } = new List<MissionObject>();
        /// <summary>Authored scripted face id -> runtime face id.</summary>
        public Dictionary<int, int> NavIds { get; } = new Dictionary<int, int>();
        public List<string> Paths { get; } = new List<string>();
        /// <summary>The ladders' climb faces as the scene authored them ('climb' lines: authored id, the quad in world-scene
        /// coordinates, unsnapped; one per wall level where the scene has several), for <see cref="Breach.NativeClimbs"/>.</summary>
        public List<(int Authored, Vec3[] Quad)> ClimbQuads { get; } = new List<(int, Vec3[])>();

        /// <summary>W2: a wall piece's breach as the builder planned it ('breach' lines, tools/world/siege_layer.py): the piece
        /// (prefab, world origin), its broken variant (Sibling: the prefab's own '_broken' sibling, else the culture's
        /// straight), the direction into the town, and its rubble ramp's points off the native scene's navmesh.</summary>
        public sealed class BakedBreach
        {
            public string Prefab, Broken;
            public bool Sibling;
            public Vec3 Origin, Outside, Walk, Inside;
            public Vec2 Inward;
            public float Thick;
        }

        public List<BakedBreach> Breaches { get; } = new List<BakedBreach>();

        /// <summary>The builder's breach for a wall piece: same prefab, origin within 2 m (null: none).</summary>
        public BakedBreach BreachOf(string prefab, Vec3 origin)
        {
            BakedBreach best = null;
            float bestD = 4f;
            foreach (BakedBreach b in Breaches)
            {
                if (!string.Equals(b.Prefab, prefab, StringComparison.OrdinalIgnoreCase)) continue;
                float d = (b.Origin - origin).LengthSquared;
                if (d < bestD) { best = b; bestD = d; }
            }
            return best;
        }
        public HashSet<string> Tags { get; } = new HashSet<string>();
        /// <summary>Time spent in load steps (the work, spread over frames by <see cref="Step"/>).</summary>
        public long LoadMs { get; private set; }
        public string Report { get; private set; } = "";
        /// <summary>The ladders' face switch (round 3, not yet run): made once the engines are in, so the ladder faces
        /// are off from then on -- also while a preloaded layer waits for its assault.</summary>
        public LadderFaceGate Gate { get; private set; }
        private GameEntity _nav;
        private IDisposable _islands;   // NavIslandPatch for the layer's life: its import, attaches and engine toggles
        private readonly List<string> _folders = new List<string>();

        public static string LayerDir(string scene)
        {
            foreach (string root in new[] { ModulePaths.Own, ModulePaths.Data })
            {
                string d = Path.Combine(root, "SiegeLayers", scene);
                if (Directory.Exists(d)) return d;
            }
            return null;
        }

        public static bool Exists(string scene, string id) =>
            LayerDir(scene) is string d && File.Exists(Path.Combine(d, id + ".tsv")) && File.Exists(Path.Combine(d, id + ".pack"));

        /// <summary>Loads the layer in one go (all of <see cref="Begin"/>'s steps now). The mission objects it brings are
        /// registered but not started: call <see cref="Start"/> once the siege teams have their team AI
        /// (DeploymentPoint.AfterMissionStart reads Teams[0].TeamAI).</summary>
        public static SiegeLayer Load(Mission mission, string id)
        {
            SiegeLayer layer = Begin(mission, id);
            while (!layer.Step(mission, double.MaxValue)) { }
            return layer;
        }

        /// <summary>Reads the manifest and lays out the load as steps: the scripted navmesh, the peacetime copies, each
        /// piece group, then the script callbacks (walls, gates and markers first, then each group holding engine
        /// spawners: a siege tower or ram initialises in 1.5-6 s on the whole-map navmesh, a step of its own). Run them
        /// with <see cref="Step"/> over as many frames as it takes.</summary>
        /// <summary>The layer begun last (diagnostics: the settlement a native face-id change happens around).</summary>
        public static SiegeLayer Current { get; private set; }

        public static SiegeLayer Begin(Mission mission, string id)
        {
            string dir = LayerDir(mission.SceneName);
            var layer = new SiegeLayer { Id = id, _pack = Path.Combine(dir, id + ".pack") };
            Current = layer;
            layer._islands = CalradiaWorldEngine.NavIslandPatch.Scope("siege layer " + id);
            var inv = CultureInfo.InvariantCulture;
            string navPrefab = null;
            var navLocal = new Dictionary<int, int>();   // authored -> local group
            var replace = new List<(string Name, string Prefab, Vec3 At)>();
            var retag = new List<(string Prefab, Vec3 At, string[] Tags)>();
            foreach (string line in File.ReadAllLines(Path.Combine(dir, id + ".tsv")))
            {
                string[] f = line.Split('\t');
                switch (f[0])
                {
                    case "piece": layer._pieces.Add((f[1], f[2])); break;
                    case "nav":
                        navPrefab = f[1];
                        foreach (string kv in f.Skip(2))
                        {
                            string[] p = kv.Split('=');
                            navLocal[int.Parse(p[1], inv)] = int.Parse(p[0], inv);
                        }
                        break;
                    case "path":
                        layer._pathLines.Add(f);
                        break;
                    case "climb":
                        if (f.Length >= 14)
                        {
                            var q = new Vec3[4];
                            for (int k = 0; k < 4; k++)
                                q[k] = new Vec3(float.Parse(f[2 + 3 * k], inv), float.Parse(f[3 + 3 * k], inv), float.Parse(f[4 + 3 * k], inv));
                            layer.ClimbQuads.Add((int.Parse(f[1], inv), q));
                        }
                        break;
                    case "breach":
                        if (f.Length >= 19)
                        {
                            Vec3 V(int k) => new Vec3(float.Parse(f[k], inv), float.Parse(f[k + 1], inv), float.Parse(f[k + 2], inv));
                            layer.Breaches.Add(new BakedBreach
                            {
                                Prefab = f[1], Origin = V(2), Broken = f[5], Sibling = f[6] == "1",
                                Inward = new Vec2(float.Parse(f[7], inv), float.Parse(f[8], inv)),
                                Outside = V(9), Walk = V(12), Inside = V(15), Thick = float.Parse(f[18], inv),
                            });
                        }
                        break;
                    case "replace":
                        replace.Add((f[1], f[2], new Vec3(float.Parse(f[3], inv), float.Parse(f[4], inv), float.Parse(f[5], inv))));
                        break;
                    case "retag":
                        retag.Add((f[1], new Vec3(float.Parse(f[2], inv), float.Parse(f[3], inv), float.Parse(f[4], inv)), f[5].Split(',')));
                        break;
                    case "tags":
                        foreach (string t in f.Skip(1)) layer.Tags.Add(t);
                        break;
                    case "centre":
                        layer.Centre = new Vec2(float.Parse(f[1], inv), float.Parse(f[2], inv));
                        layer.Radius = float.Parse(f[3], inv);
                        layer.Outer = f.Length > 4 ? float.Parse(f[4], inv) : layer.Radius;
                        break;
                }
            }
            var steps = layer._steps;
            // Scripted faces first: their runtime ids go into the entities' script variables before those load.
            steps.Add(("navmesh and paths", m =>
            {
                foreach (string[] f in layer._pathLines) layer.AddPath(m.Scene, f[1], f.Skip(2));
                if (navPrefab != null && !layer.UseBaked(m, navLocal) && !layer.ReuseNav(m, navPrefab)) layer.ImportNav(m, navPrefab, navLocal);
            }));
            if (navPrefab != null)
            {
                for (int k = 0; k < (navLocal.Count + AttachesPerStep - 1) / AttachesPerStep; k++)
                    steps.Add(("navmesh attaches", m => layer.AttachSome(m)));
                steps.Add(("navmesh attach update", m => layer.FinishAttaches(m)));
            }
            steps.Add(("peacetime copies", m =>
            {
                layer.HidePeacetimeCopies(m, replace);
                layer.Retag(m, retag);
            }));
            foreach ((string scene, string group) in layer._pieces)
            {
                steps.Add(("piece " + scene, m => layer.ReadPiece(m, scene, group)));
            }
            // (The groups holding engine spawners are known once the pieces are in: this step adds a step for each.)
            steps.Add(("script callbacks", m => layer.CallbacksWithoutEngines(m)));
            return layer;
        }

        private readonly List<(string Name, Action<Mission> Run)> _steps = new List<(string, Action<Mission>)>();
        private int _next;
        private readonly List<(string Scene, string Group)> _pieces = new List<(string, string)>();
        private readonly List<string[]> _pathLines = new List<string[]>();
        private string _pack;
        private Dictionary<string, string> _texts;
        private Scene _scratch;
        private int _spawnedRemoved, _failed, _spawnedInitialised;
        private double _worstStepMs;
        private string _worstStep = "";
        private readonly System.Diagnostics.Stopwatch _since = new System.Diagnostics.Stopwatch();

        /// <summary>All steps done.</summary>
        public bool Loaded => _steps.Count > 0 && _next >= _steps.Count;
        public int StepsDone => _next;
        public int StepCount => _steps.Count;
        /// <summary>The longest single step (a frame's hitch while loading over frames).</summary>
        public double WorstStepMs => _worstStepMs;

        /// <summary>Runs load steps for up to <paramref name="budgetMs"/> (always at least one). Each step runs on its
        /// own, with tag queries narrowed to this settlement only while it runs (the rest of the world plays on between
        /// steps). Returns true once the layer is loaded.</summary>
        public bool Step(Mission mission, double budgetMs)
        {
            if (Loaded) return true;
            if (!_since.IsRunning) _since.Start();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                (string name, Action<Mission> run) = _steps[_next++];
                var w = System.Diagnostics.Stopwatch.StartNew();
                HangSampler.Beat($"siege layer {Id}: {name}");   // a stall in the step is sampled under this label
                try
                {
                    // Engines look up their walls, barriers and gates by scene-wide tag as they initialise (SiegeLadder /
                    // SiegeTower / BatteringRam.OnInit): only this settlement's entities may answer.
                    using (SiegeScope.Narrow(mission, Centre, Outer + 120f)) run(mission);
                }
                catch (Exception e)
                {
                    _failed++;
                    Log.Info($"siege layer {Id}: step '{name}' failed: {e.GetType().Name}: {e.Message} at {Short(e, 10)}");
                }
                double ms = w.Elapsed.TotalMilliseconds;
                LoadMs += (long)ms;
                if (ms > _worstStepMs)
                {
                    _worstStepMs = ms;
                    _worstStep = name;
                }
                if (ms > 150) Log.Info($"siege layer {Id}: step '{name}' took {ms:F0} ms");
            }
            while (_next < _steps.Count && clock.Elapsed.TotalMilliseconds < budgetMs);
            if (!Loaded) return false;
            Finish(mission);
            return true;
        }

        private bool _baked;

        /// <summary>The world bake's copy of this settlement's siege-layer faces (build_native_scene --bake-siege-nav,
        /// <see cref="BakedSiegeNav"/>): already in the static navmesh and its islands, so no import and no connected attach
        /// (11-40 s frames, run 20261020_022458). Taken only when it carries every authored id the layer's entities name;
        /// its faces are switched on as a fresh import leaves them.</summary>
        private bool UseBaked(Mission mission, Dictionary<int, int> navLocal)
        {
            if (!BattleSettings.SiegeUseBakedNav) return false;
            IReadOnlyDictionary<int, int> map = BakedSiegeNav.Map(Id);
            if (map == null || map.Count == 0) return false;
            List<int> missing = navLocal.Keys.Where(a => !map.ContainsKey(a)).ToList();
            if (missing.Count > 0)
            {
                Log.Info($"siege layer {Id}: the baked siege navmesh lacks {missing.Count} of {navLocal.Count} authored ids ({string.Join(",", missing.Take(8))}): imported instead");
                return false;
            }
            foreach (int a in navLocal.Keys) NavIds[a] = map[a];
            var w = System.Diagnostics.Stopwatch.StartNew();
            int on = BakedSiegeNav.SetEnabled(mission, Id, true);
            _baked = true;
            Log.Info($"siege layer {Id}: the baked siege navmesh used (no import): {NavIds.Count} ids, {on} faces switched on in {w.ElapsedMilliseconds} ms " +
                     $"({string.Join(",", NavIds.Select(kv => kv.Key + "->" + kv.Value))})");
            return true;
        }

        /// <summary>Each settlement's imported navmesh, kept after its layer unloads (holder entity included: the faces stay
        /// attached and joined), for the next load in the same mission.</summary>
        private static readonly Dictionary<string, (Mission Mission, string Prefab, Dictionary<int, int> Ids, GameEntity Holder)> KeptNav =
            new Dictionary<string, (Mission, string, Dictionary<int, int>, GameEntity)>();
        internal static readonly bool WorldStateKeptNav = WorldStatics.Register("SiegeLayer.KeptNav", KeptNav);
        private string _navPrefab;

        /// <summary>The navmesh this settlement's last load imported, taken up again: its ids, its faces switched back on (as
        /// a fresh import leaves them). False when there is none for this mission and prefab.</summary>
        private bool ReuseNav(Mission mission, string navPrefab)
        {
            _navPrefab = navPrefab;
            if (!KeptNav.TryGetValue(Id, out var kept)) return false;
            KeptNav.Remove(Id);
            if (kept.Mission != mission || kept.Prefab != navPrefab || kept.Holder == null) return false;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (KeyValuePair<int, int> kv in kept.Ids) NavIds[kv.Key] = kv.Value;
            _nav = kept.Holder;
            var each = new List<long>();
            var w = new System.Diagnostics.Stopwatch();
            foreach (int rid in NavIds.Values)
            {
                w.Restart();
                mission.Scene.SetAbilityOfFacesWithId(rid, true);
                each.Add(w.ElapsedMilliseconds);
            }
            Log.Info($"siege layer {Id}: navmesh {navPrefab} taken up again from the last load (no import): {NavIds.Count} ids switched on in " +
                     $"{clock.ElapsedMilliseconds} ms (each: {string.Join(",", each)})");
            return true;
        }

        private void ImportNav(Mission mission, string navPrefab, Dictionary<int, int> navLocal)
        {
            _navPrefab = navPrefab;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int idStart = mission.GetNextDynamicNavMeshIdStart();
            mission.Scene.ImportNavigationMeshPrefab(navPrefab, idStart);
            _nav = GameEntity.CreateEmpty(mission.Scene, false);
            MatrixFrame identity = MatrixFrame.Identity;
            _nav.SetFrame(ref identity);
            long importMs = clock.ElapsedMilliseconds;
            foreach (KeyValuePair<int, int> kv in navLocal)
            {
                int rid = idStart + kv.Value;
                NavIds[kv.Key] = rid;
                if (mission.Scene.IsAnyFaceWithId(rid)) _toAttach.Add(rid);
            }
            _attachPending = true;
            _importNote = $"navmesh {navPrefab} imported at {idStart} in {importMs} ms (id start % 10 = {idStart % 10}" +
                          $"{(NavIds.Values.Count(v => v % 10 == 1) is int inside && inside > 0 ? $"; {inside} scripted ids read as INSIDE THE CASTLE" : "")}), " +
                          $"{_toAttach.Count}/{navLocal.Count} scripted ids with faces ({string.Join(",", NavIds.Select(kv => kv.Key + "->" + kv.Value))})";
        }

        // The connected attaches, a few a load step (perf lane, 2026-10-20: each is a ~31 ms linear scan of the 5M-face
        // navmesh in 0x40F490 even with the island patch; 18 in one step made a 564 ms frame).
        private const int AttachesPerStep = 3;
        private readonly List<int> _toAttach = new List<int>();
        private readonly List<long> _attachMs = new List<long>();
        private bool _attachPending;
        private string _importNote = "";

        private void AttachSome(Mission mission)
        {
            if (!_attachPending || _nav == null) return;
            var w = new System.Diagnostics.Stopwatch();
            for (int n = 0; n < AttachesPerStep && _attachMs.Count < _toAttach.Count; n++)
            {
                int rid = _toAttach[_attachMs.Count];
                w.Restart();
                _nav.AttachNavigationMeshFaces(rid, isConnected: true);
                _nav.SetUpdateValidtyOnFrameChangedOfFacesWithId(rid, true);
                _attachMs.Add(w.ElapsedMilliseconds);
            }
        }

        private void FinishAttaches(Mission mission)
        {
            if (!_attachPending || _nav == null) return;
            while (_attachMs.Count < _toAttach.Count) AttachSome(mission);   // (more ids than the steps planned for)
            _attachPending = false;
            MatrixFrame identity = MatrixFrame.Identity;
            _nav.SetFrame(ref identity);
            var w = System.Diagnostics.Stopwatch.StartNew();
            _nav.UpdateAttachedNavigationMeshFaces();
            Log.Info($"siege layer {Id}: {_importNote}; {_attachMs.Count} connected attaches {_attachMs.Sum()} ms over load steps of {AttachesPerStep} " +
                     $"(each: {string.Join(",", _attachMs)}), the attach update {w.ElapsedMilliseconds} ms; {mission.Scene.GetNavMeshFaceCount()} faces in the scene; " +
                     SiegeNavFaces.Status);
        }

        private void Finish(Mission mission)
        {
            if (_scratch != null)
            {
                NativeSettlementLoader.PurgeMissionObjects(_scratch);
                _scratch.ClearAll();
                _scratch.ManualInvalidate();
                _scratch = null;
            }
            _texts = null;
            // The layer's mission objects, in registration order (other settlements stream in between steps, so the
            // mission's list is filtered rather than cut at a count).
            var mine = new HashSet<MissionObject>();
            foreach (GameEntity r in Roots)
            {
                var tree = new List<GameEntity>();
                r.GetChildrenRecursive(ref tree);
                tree.Add(r);
                foreach (GameEntity e in tree)
                {
                    foreach (ScriptComponentBehavior c in e.GetScriptComponents())
                    {
                        if (c is MissionObject mo) mine.Add(mo);
                    }
                }
            }
            Objects.Clear();
            Objects.AddRange(mission.MissionObjects.Where(mine.Contains));
            // Breachable wall sections in their intact state at once (native SiegeMissionPreparationHandler does it as the
            // siege scene loads): their faces came in with the layer, the rubble-ramp ones among them, and must not stay on.
            int intact = 0;
            foreach (WallSegment ws in Objects.OfType<WallSegment>().ToList())
            {
                if (!ws.GameEntity.GetChildren().Any(c => c.HasTag("broken_child")) || !ws.GameEntity.GetChildren().Any(c => c.HasTag("solid_child"))) continue;
                try
                {
                    ws.OnChooseUsedWallSegment(false);
                    intact++;
                }
                catch (Exception e)
                {
                    Log.Info($"siege layer {Id}: wall segment {ws.GameEntity.Name} intact state failed: {e.Message}");
                }
            }
            if (intact > 0) Log.Info($"siege layer {Id}: {intact} breachable wall sections set intact");
            // Breach points planned in the camp (Breach/BreachPoints, siege_breach_points): built now, before the ladder gate.
            try
            {
                Log.Info($"siege layer {Id}: native ladder climbs: {Breach.NativeClimbs.Replace(mission, this)}");
                Breach.BreachPoints.OnLayerLoaded(mission, this);
            }
            catch (Exception e)
            {
                Log.Info($"siege layer {Id}: breach points failed: {e.GetType().Name}: {e.Message}");
            }
            // Round 3: the ladders lie on the ground until an assault raises them -- their faces go off now (they were
            // imported on and attached first, which gave them their island ids).
            try
            {
                Gate = LadderFaceGate.For(mission, this);
            }
            catch (Exception e)
            {
                Log.Info($"siege layer {Id}: ladder face gate failed: {e.GetType().Name}: {e.Message}");
            }
            Report = $"{Roots.Count} piece groups, {Objects.Count} mission objects " +
                     $"({string.Join(", ", Objects.GroupBy(o => o.GetType().Name).OrderByDescending(g => g.Count()).Take(12).Select(g => g.Key + " " + g.Count()))}), " +
                     $"{Paths.Count} paths, {NavIds.Count} scripted face ids; {_steps.Count} steps, {LoadMs} ms of work over {_since.ElapsedMilliseconds} ms, " +
                     $"longest step {_worstStepMs:F0} ms ({_worstStep}); {_pieces.Count} pieces, {_failed} failures, {_spawnedRemoved} scratch-spawned engines " +
                     $"dropped before copying, {_spawnedInitialised} spawned engines initialised after the copy";
            Log.Info($"siege layer {Id}: loaded -- {Report}");
        }

        /// <summary>Peacetime entities the layer replaces with their siege form (hidden, collision off), restored on
        /// unload.</summary>
        public List<GameEntity> Hidden { get; } = new List<GameEntity>();

        private void HidePeacetimeCopies(Mission mission, List<(string Name, string Prefab, Vec3 At)> replace)
        {
            if (replace.Count == 0) return;
            NativeSettlementLoader loader = mission.GetMissionBehavior<NativeSettlementLoader>();
            List<GameEntity> live = loader?.StreamedEntities(Id) ?? new List<GameEntity>();
            var used = new HashSet<GameEntity>();
            // Indexed once by name and by prefab (the civilian-only roots alone are ~1,000 lines at town_EN1; a scan of every
            // streamed root per line, each asking the engine its name and prefab, was seconds).
            var byName = new Dictionary<string, List<(GameEntity E, Vec3 P)>>();
            var byPrefab = new Dictionary<string, List<(GameEntity E, Vec3 P)>>();
            foreach (GameEntity e in live)
            {
                Vec3 p = e.GlobalPosition;
                string n = e.Name ?? "", pf = e.GetPrefabName() ?? "";
                if (!byName.TryGetValue(n, out var ln)) byName[n] = ln = new List<(GameEntity, Vec3)>();
                ln.Add((e, p));
                if (pf.Length == 0) continue;
                if (!byPrefab.TryGetValue(pf, out var lp)) byPrefab[pf] = lp = new List<(GameEntity, Vec3)>();
                lp.Add((e, p));
            }
            foreach ((string name, string prefab, Vec3 at) in replace)
            {
                GameEntity best = null;
                float bd = 1.0f;
                IEnumerable<(GameEntity E, Vec3 P)> cands = byName.TryGetValue(name, out var cn) ? cn : Enumerable.Empty<(GameEntity, Vec3)>();
                if (prefab.Length > 0 && byPrefab.TryGetValue(prefab, out var cp)) cands = cands.Concat(cp);
                foreach ((GameEntity e, Vec3 p) in cands)
                {
                    if (used.Contains(e)) continue;
                    float d = (p.AsVec2 - at.AsVec2).Length;
                    if (d < bd && Math.Abs(p.z - at.z) < 3f)
                    {
                        best = e;
                        bd = d;
                    }
                }
                if (best == null) continue;
                used.Add(best);
                best.SetVisibilityExcludeParents(false);
                best.SetPhysicsState(false, true);
                Hidden.Add(best);
                SiegeScope.Hide(best);
            }
            Log.Info($"siege layer {Id}: {Hidden.Count} of {replace.Count} replaced peacetime roots found and hidden (of {live.Count} streamed roots)");
        }

        private readonly List<(GameEntity Entity, string Tag)> _addedTags = new List<(GameEntity, string)>();

        /// <summary>Gives the settlement's prefab-instance roots back the prefab tags the world bake overrode (its
        /// cwe_c / cwe_cs tag element replaces them): the outer gate's 'outer_gate', above all. Removed on unload.</summary>
        private void Retag(Mission mission, List<(string Prefab, Vec3 At, string[] Tags)> retag)
        {
            if (retag.Count == 0) return;
            List<GameEntity> live = mission.GetMissionBehavior<NativeSettlementLoader>()?.StreamedEntities(Id) ?? new List<GameEntity>();
            int found = 0;
            foreach ((string prefab, Vec3 at, string[] tags) in retag)
            {
                GameEntity e = live.Where(x => x.GetPrefabName() == prefab || x.Name == prefab)
                    .OrderBy(x => (x.GlobalPosition.AsVec2 - at.AsVec2).Length).FirstOrDefault();
                if (e == null || (e.GlobalPosition.AsVec2 - at.AsVec2).Length > 1.5f) continue;
                found++;
                foreach (string tag in tags)
                {
                    if (e.HasTag(tag)) continue;
                    e.AddTag(tag);
                    _addedTags.Add((e, tag));
                }
            }
            Log.Info($"siege layer {Id}: {found} of {retag.Count} prefab roots found, {_addedTags.Count} prefab tags given back " +
                     $"({string.Join(",", _addedTags.Select(x => x.Tag).Distinct().Take(20))})");
        }

        private void AddPath(Scene scene, string name, IEnumerable<string> points)
        {
            var inv = CultureInfo.InvariantCulture;
            scene.DeletePathWithName(name);
            scene.AddPath(name);
            foreach (string p in points)
            {
                float[] v = p.Split(',').Select(x => float.Parse(x, inv)).ToArray();
                var frame = new MatrixFrame(new Mat3(new Vec3(v[3], v[4], v[5]), new Vec3(v[6], v[7], v[8]), new Vec3(v[9], v[10], v[11])),
                                            new Vec3(v[0], v[1], v[2]));
                scene.AddPathPoint(name, frame);
            }
            Paths.Add(name);
        }

        private void ReadPiece(Mission mission, string scene, string group)
        {
            if (_texts == null)
            {
                byte[] data = File.ReadAllBytes(_pack);
                _texts = new Dictionary<string, string>();
                for (int o = 0; o < data.Length;)
                {
                    int n1 = Array.IndexOf(data, (byte)'\n', o), n2 = Array.IndexOf(data, (byte)'\n', n1 + 1);
                    string name = System.Text.Encoding.UTF8.GetString(data, o, n1 - o);
                    int len = int.Parse(System.Text.Encoding.UTF8.GetString(data, n1 + 1, n2 - n1 - 1), CultureInfo.InvariantCulture);
                    _texts[name] = System.Text.Encoding.UTF8.GetString(data, n2 + 1, len);
                    o = n2 + 1 + len;
                }
            }
            string obj = Path.Combine(ModulePaths.Own, "SceneObj");
            string module = Path.GetFileName(ModulePaths.Own.TrimEnd('\\', '/'));
            // Scripted face ids of this settlement's scene -> the ids they were imported under.
            string xml = NavVar.Replace(_texts[scene], m =>
                int.TryParse(m.Groups[2].Value, out int a) && NavIds.TryGetValue(a, out int r) ? m.Groups[1].Value + r + m.Groups[3].Value : m.Value);
            string folder = Path.Combine(obj, scene);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "scene.xscene"), xml);
            _folders.Add(folder);
            var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
            var w = System.Diagnostics.Stopwatch.StartNew();
            // A fresh scratch scene per piece: each Read walks every entity already in it (reads grew from 80 ms
            // to 8 s over 17 pieces), and entities removed from it must never meet another Read's script pass.
            if (_scratch != null)
            {
                NativeSettlementLoader.PurgeMissionObjects(_scratch);
                _scratch.ClearAll();
                _scratch.ManualInvalidate();
            }
            _scratch = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_siege_scratch");
            var before = NativeSettlementLoader.MissionObjectCounts();
            _scratch.Read(scene, module, ref init);
            NativeSettlementLoader.PurgeMissionObjects(_scratch, before.All, before.Active);
            long tRead = w.ElapsedMilliseconds;
            GameEntity src = _scratch.FindEntityWithName(group);
            if (src == null)
            {
                _failed++;
                Log.Info($"siege layer {Id}: piece {scene} has no group {group}");
                return;
            }
            // A spawner already spawned its engine in the scratch scene (SpawnerBase.OnPreInit); the world
            // copy spawns its own, so the scratch one must not be copied along.
            var tree = new List<GameEntity>();
            src.GetChildrenRecursive(ref tree);
            foreach (GameEntity e in tree)
            {
                if (!e.GetScriptComponents().Any(c => c is SpawnerBase)) continue;
                foreach (GameEntity c in e.GetChildren().ToList())
                {
                    if ((c.EntityFlags & EntityFlags.DontSaveToScene) != 0)
                    {
                        c.Remove(0);
                        _spawnedRemoved++;
                    }
                }
            }
            long tStrip = w.ElapsedMilliseconds;
            // Copied without script callbacks (native's runtime pattern: Mission.CreateMissionObjectFromPrefab,
            // VisualShipFactory); the callbacks run once every piece is in, because an engine finds the wall
            // it attacks by tag as it initialises, and that wall can be in a later piece.
            GameEntity copy = GameEntity.CopyFrom(mission.Scene, src, true, false);
            copy.SetGlobalFrame(src.GetGlobalFrame());
            copy.CreateVariableRatePhysics(true);
            Roots.Add(copy);
            long ms = w.ElapsedMilliseconds;
            if (ms > 150) Log.Info($"siege layer {Id}: slow piece {scene} {ms} ms (read {tRead}, strip {tStrip - tRead}, copy {ms - tStrip})");
        }

        private static bool HasSpawner(GameEntity root)
        {
            var tree = new List<GameEntity>();
            root.GetChildrenRecursive(ref tree);
            tree.Add(root);
            return tree.Any(e => e.GetScriptComponents().Any(c => c is SpawnerBase));
        }

        private readonly List<GameEntity> _withSpawners = new List<GameEntity>();

        /// <summary>Script callbacks: walls, gates, markers and deployment points first (this step); then a step per
        /// group holding engine spawners (their engines look up walls and gates as they initialise).</summary>
        private void CallbacksWithoutEngines(Mission mission)
        {
            _withSpawners.AddRange(Roots.Where(HasSpawner));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (GameEntity root in Roots.Except(_withSpawners))
            {
                try
                {
                    root.CallScriptCallbacks(true);
                }
                catch (Exception e)
                {
                    _failed++;
                    Log.Info($"siege layer {Id}: script callbacks of {root.Name} failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 10)}");
                }
            }
            Log.Info($"siege layer {Id}: script callbacks for {Roots.Count - _withSpawners.Count} piece groups in {clock.ElapsedMilliseconds} ms; " +
                     $"{_withSpawners.Count} with engine spawners to go");
            foreach (GameEntity root in _withSpawners)
            {
                GameEntity r = root;
                _steps.Add(("engines of " + r.Name, m => InitEngines(m, r)));
            }
        }

        /// <summary>The group's own callbacks, then the engines its spawners instantiated (callScriptCallbacks: false in
        /// SpawnerEntityMissionHelper) -- native scene loading reaches those in the same pass; a copy does not.</summary>
        private void InitEngines(Mission mission, GameEntity root)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                root.CallScriptCallbacks(true);
            }
            catch (Exception e)
            {
                _failed++;
                Log.Info($"siege layer {Id}: script callbacks of {root.Name} failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 10)}");
            }
            var all = new List<GameEntity>();
            root.GetChildrenRecursive(ref all);
            var registered = new HashSet<MissionObject>(mission.MissionObjects);
            foreach (GameEntity e in all.Where(e => e.GetScriptComponents().Any(c => c is SpawnerBase)).ToList())
            {
                foreach (GameEntity c in e.GetChildren().ToList())
                {
                    MissionObject mo = c.GetFirstScriptOfType<MissionObject>();
                    if (mo != null && registered.Contains(mo)) continue;
                    try
                    {
                        c.CallScriptCallbacks(true);
                        _spawnedInitialised++;
                    }
                    catch (Exception ex)
                    {
                        _failed++;
                        Log.Info($"siege layer {Id}: engine {c.Name} of {e.Name} failed to initialise: {ex.GetType().Name}: {ex.Message} at {SiegeLayer.Short(ex, 8)}");
                    }
                }
            }
            Log.Info($"siege layer {Id}: engines of {root.Name} initialised in {w.ElapsedMilliseconds} ms");
        }

        private readonly List<GameEntity> _shelved = new List<GameEntity>();

        /// <summary>The engines the spawners made (every engine any deployment point offers) out of sight and out of the
        /// way until an assault deploys the ones the campaign built: a layer loaded ahead of the assault, while the
        /// besiegers sit in their camp, shows none of them. False puts them back (before deployment picks).</summary>
        public void ShelveEngines(bool shelve)
        {
            if (!shelve)
            {
                foreach (GameEntity e in _shelved)
                {
                    try
                    {
                        e.SetVisibilityExcludeParents(true);
                        e.SetPhysicsState(true, true);
                    }
                    catch (Exception) { }
                }
                _shelved.Clear();
                return;
            }
            if (_shelved.Count > 0) return;
            foreach (GameEntity root in _withSpawners)
            {
                var all = new List<GameEntity>();
                root.GetChildrenRecursive(ref all);
                foreach (GameEntity e in all.Where(e => e.GetScriptComponents().Any(c => c is SpawnerBase)))
                {
                    foreach (GameEntity c in e.GetChildren())
                    {
                        if (!c.IsVisibleIncludeParents()) continue;
                        c.SetVisibilityExcludeParents(false);
                        c.SetPhysicsState(false, true);
                        _shelved.Add(c);
                    }
                }
            }
            Log.Info($"siege layer {Id}: {_shelved.Count} engines shelved until the assault");
        }

        /// <summary>What native does for scene objects once the mission has started (Mission.AfterStart): each of the
        /// layer's mission objects gets AfterMissionStart. Returns the number that threw.</summary>
        public int Start()
        {
            int failed = 0;
            foreach (MissionObject o in Objects.ToList())
            {
                try
                {
                    o.AfterMissionStart();
                }
                catch (Exception e)
                {
                    failed++;
                    if (failed <= 5) Log.Info($"siege layer {Id}: {o.GetType().Name} AfterMissionStart failed: {e.GetType().Name}: {e.Message} at {Short(e)}");
                }
            }
            return failed;
        }

        /// <summary>The ladder gate made again (ladders added since: breach points built at the assault).</summary>
        public void RefreshGate(Mission mission) => Gate = LadderFaceGate.For(mission, this);

        public void Unload(Mission mission)
        {
            if (Current == this) Current = null;
            try
            {
                Breach.NativeClimbs.OnUnload(mission, this);
                Breach.WallBreaches.OnUnload(mission, this);
                Breach.BreachPoints.OnUnload(mission, this);
            }
            catch (Exception e)
            {
                Log.Info($"siege layer {Id}: breach clean-up failed: {e.GetType().Name}: {e.Message}");
            }
            // (The island scope is disposed further down, after the layer's own faces are switched off: NavIslandPatch.)
            _shelved.Clear();
            if (_scratch != null)
            {
                NativeSettlementLoader.PurgeMissionObjects(_scratch);
                _scratch.ClearAll();
                _scratch.ManualInvalidate();
                _scratch = null;
            }
            foreach (GameEntity e in Roots)
            {
                try { e.Remove(0); } catch (Exception) { }
            }
            Roots.Clear();
            Objects.Clear();
            try
            {
                List<string> stale = SiegeAssault.StaleDetachments(mission, true);
                if (stale.Count > 0) Log.Info($"siege layer {Id}: {stale.Count} detachments on its removed machines dropped ({string.Join(", ", stale)})");
            }
            catch (Exception e)
            {
                Log.Info($"siege layer {Id}: stale detachments not checked: {e.GetType().Name}: {e.Message}");
            }
            foreach (GameEntity e in Hidden)
            {
                try
                {
                    e.SetVisibilityExcludeParents(true);
                    e.SetPhysicsState(true, true);
                }
                catch (Exception) { }
            }
            Hidden.Clear();
            SiegeScope.ClearHidden();
            foreach ((GameEntity e, string tag) in _addedTags)
            {
                try { e.RemoveTag(tag); } catch (Exception) { }
            }
            _addedTags.Clear();
            foreach (string p in Paths) mission.Scene.DeletePathWithName(p);
            Paths.Clear();
            Gate = null;
            if (_baked)
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                int off = BakedSiegeNav.SetEnabled(mission, Id, false);
                Log.Info($"siege layer {Id}: the baked siege navmesh switched off ({off} faces, {w.ElapsedMilliseconds} ms)");
                _baked = false;
            }
            if (_nav != null)
            {
                foreach (int rid in NavIds.Values) mission.Scene.SetAbilityOfFacesWithId(rid, false);
                // Kept for this settlement's next load in this mission (the next assault): its faces never leave the scene,
                // and a fresh import re-attaches them all over again (40.2 s on town_EN1's second load, run 20261020_022458).
                KeptNav[Id] = (mission, _navPrefab, new Dictionary<int, int>(NavIds), _nav);
                _nav = null;
            }
            // (Only now: the faces switched off above re-flood the world's islands without it -- 18 of them were 7 s.)
            _islands?.Dispose();
            _islands = null;
            foreach (string f in _folders)
            {
                try { Directory.Delete(f, true); } catch (Exception) { }
            }
            _folders.Clear();
            Log.Info($"siege layer {Id}: unloaded");
        }

        internal static string Short(Exception e, int lines = 4) =>
            string.Join(" | ", (e.StackTrace ?? "").Split('\n').Take(lines).Select(s => s.Trim()));
    }
}
