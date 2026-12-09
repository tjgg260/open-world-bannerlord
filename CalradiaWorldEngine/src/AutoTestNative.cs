using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "nativetest &lt;scene&gt;": the battle was opened on a scene we wrote ourselves (SceneObj in this module). Records
    /// whether it loaded with terrain and navmesh, where the player stands, frame time, and a screenshot; then quits.
    /// </summary>
    public class AutoTestNative : MissionBehavior
    {
        private readonly List<string> _results = new List<string>();
        private float _t, _frameTimeSum;
        private int _frames, _phase;
        private bool _deployFinishRequested;
        private bool _lateShot;
        private string _lastVisit = "";
        private Vec3? _approachPoint;
        /// <summary>A real AI route between two points: start/end navmesh faces and islands, the engine's route
        /// (waypoints) and its length against the straight-line distance. PASS only if a route reaches the end.</summary>
        private string PathReport(string label, Vec3 from, Vec3 to, int[] excluded = null)
        {
            PathFaceRecord fa = PathFaceRecord.NullFaceRecord, fb = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref fa, from, true);
            Mission.Scene.GetNavMeshFaceIndex(ref fb, to, true);
            WorldPosition wFrom = new WorldPosition(Mission.Scene, from), wTo = new WorldPosition(Mission.Scene, to);
            bool exists = Mission.Scene.DoesPathExistBetweenPositions(wFrom, wTo);
            var route = new NavigationPath();
            bool got = fa.IsValid() && fb.IsValid() &&
                       Mission.Scene.GetPathBetweenAIFaces(fa.FaceIndex, fb.FaceIndex, from.AsVec2, to.AsVec2, 0.3f, route, excluded ?? new int[0], 1f);
            float len = 0f;
            Vec2 prev = from.AsVec2;
            for (int i = 0; got && i < route.Size; i++)
            {
                len += (route[i] - prev).Length;
                prev = route[i];
            }
            bool reaches = got && route.Size > 0 && (prev - to.AsVec2).Length < 3f;
            float straight = (to.AsVec2 - from.AsVec2).Length;
            // Same query through the face-pointer overload, and the distance query with a generous limit.
            var route2 = new NavigationPath();
            UIntPtr pa = wFrom.GetNavMesh(), pb = wTo.GetNavMesh();
            bool got2 = pa != UIntPtr.Zero && pb != UIntPtr.Zero &&
                        Mission.Scene.GetPathBetweenAIFaces(pa, pb, from.AsVec2, to.AsVec2, 0.3f, route2, excluded ?? new int[0]);
            float dist = -1f;
            bool gotDist = fa.IsValid() && fb.IsValid() &&
                           Mission.Scene.GetPathDistanceBetweenAIFaces(fa.FaceIndex, fb.FaceIndex, from.AsVec2, to.AsVec2, 0.3f, 20000f, out dist, excluded ?? new int[0], 0, 0);
            return $"[{(reaches ? "PASS" : "FAIL")}] AI path {label}: startFace={fa.FaceIndex} island={fa.FaceIslandIndex} endFace={fb.FaceIndex} island={fb.FaceIslandIndex} " +
                   $"exists={exists} route={got} points={route.Size} length={len:F0} m straight={straight:F0} m end={(prev - to.AsVec2).Length:F1} m from target | " +
                   $"ptrRoute={got2} points={route2.Size} | distQuery={gotDist} dist={dist:F0} m";
        }

        /// <summary>The nearest point (rings of 4 m out to 40 m) that lies on a navmesh face; the input if none.</summary>
        private Vec3 SnapToNavMesh(Vec3 p)
        {
            for (float r = 0f; r <= 40f; r += 4f)
            {
                int steps = r == 0f ? 1 : 16;
                for (int i = 0; i < steps; i++)
                {
                    float a = i * MathF.PI * 2f / steps;
                    Vec3 q = p + new Vec3(MathF.Cos(a) * r, MathF.Sin(a) * r, 0f);
                    q.z = Mission.Scene.GetTerrainHeight(q.AsVec2, true) + 0.3f;
                    if (Mission.Scene.GetNavigationMeshForPosition(q) != UIntPtr.Zero) return q;
                }
            }
            return p;
        }

        /// <summary>At a settlement centre: the AI route from the approach point outside, and the no-bridge control.</summary>
        private void PathChecks(Vec3 p)
        {
            if (_lastVisit.EndsWith("_centre") && _approachPoint.HasValue)
            {
                // Countryside -> settlement centre: is there an AI path through the bridge and the town's navmesh?
                Vec3 from = _approachPoint.Value, to = p + new Vec3(0f, 0f, 0.3f);
                // Sanity: a 100 m route across open countryside must PASS, or the query itself is being misused.
                Vec3 side = from + new Vec3(70f, 70f, 0f);
                side.z = Mission.Scene.GetTerrainHeight(side.AsVec2, true) + 0.3f;
                Record("sanity (expect PASS): " + PathReport("countryside -> countryside", from, side));
                Record(PathReport($"countryside -> {_lastVisit}", from, to));
                // Control: the same route with the generated bridge faces excluded must FAIL -- proving the bridge
                // is what joins the settlement's navmesh to the countryside.
                int bridge = Mission.GetMissionBehavior<NativeSettlementLoader>()?.BridgeFaceId(_lastVisit.Substring(0, _lastVisit.Length - "_centre".Length)) ?? -1;
                if (bridge >= 0) Record("control (expect FAIL): " + PathReport($"{_lastVisit} without bridge", from, to, new[] { bridge }));
            }
        }

        private WorldPosition _wpTmp;
        private ref WorldPosition Unsafe(Vec3 v) { _wpTmp = new WorldPosition(Mission.Scene, v); return ref _wpTmp; }
        private List<string[]> _settlementsCache;
        private List<string[]> _settlements
        {
            get
            {
                if (_settlementsCache == null)
                {
                    _settlementsCache = new List<string[]>();
                    string path = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
                    if (File.Exists(path))
                    {
                        // "nativetest <scene> [id ...]": visit the named settlements, else the first three.
                        var wanted = new HashSet<string>(System.Linq.Enumerable.Skip(AutoTest.Arguments, 1));
                        foreach (string line in File.ReadAllLines(path))
                        {
                            string[] f = line.Split('	');
                            if (f.Length < 7) continue;
                            if (wanted.Count > 0 ? wanted.Contains(f[0]) : _settlementsCache.Count < 3) _settlementsCache.Add(f);
                        }
                    }
                }
                return _settlementsCache;
            }
        }

        private bool _endCheckDisabled;
        private readonly System.Diagnostics.Stopwatch _tickWall = System.Diagnostics.Stopwatch.StartNew();
        private double _lastTickWall;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private Vec3? _watchA, _watchB;
        private float _watchTimer;
        private bool? _watchOk;

        public override void OnMissionTick(float dt)
        {
            // Any frame over half a second, by the wall clock (the engine's dt is clamped), with what the settlement
            // loader was last doing.
            HangSampler.Arm();
            HangSampler.Beat("native test tick");
            double wall = _tickWall.Elapsed.TotalSeconds;
            if (_lastTickWall > 0 && wall - _lastTickWall > 0.5)
                Record($"LONG FRAME {(wall - _lastTickWall) * 1000:F0} ms at t={_t:F0}s; settlement loader last: {NativeSettlementLoader.Step}");
            _lastTickWall = wall;
            NativeSettlementLoader.Step = "";
            _t += dt;
            if (_copyPair.Id != null && (_copyPair.Wait -= dt) <= 0f) CompareCopy();
            if (_libQueue.Count > 0) LibraryCopyStep(dt);
            TerrainLod.Pump();
            if (_leak.Cycles > 0 && _t > 45f && (_leakWait -= dt) <= 0f) LeakStep();
            if (_pieceTest != null && _t > 45f)
            {
                string scene = _pieceTest;
                _pieceTest = null;
                Vec3 p = Mission.MainAgent?.Position ?? Vec3.Zero;
                _pieceCheck = NativeSettlementLoader.TestPieceChildren(scene, Record, new Vec3(p.x + 40f, p.y + 40f, 0f));
                _pieceCheckWait = 3f;
            }
            if (_pieceCheck != null && (_pieceCheckWait -= dt) <= 0f)
            {
                _pieceCheck();
                _pieceCheck = null;
                StartWalkInto();
            }
            if (_walkWait > 0f) WalkStep(dt);
            if (_cycleId != null) CycleStep();
            if (_tswapOrig != null && (_tswapWait -= dt) <= 0f) TerrainSwapUp();
            if (_tswapCheck != null && (_tswapCheckWait -= dt) <= 0f)
            {
                (string tag, float[] expect) = _tswapCheck.Value;
                _tswapCheck = null;
                Record($"tswap {tag} check 3 s later (pending uploads {TerrainLod.PendingCount}): " + HeightCheck(_tswap.X, _tswap.Y, expect));
                Shot($"tswap_{Mission.SceneName}_{tag}");
            }
            if (_chunkQueue.Count > 0) LoadNextChunk(dt);
            else if (_chunkCopies.Count > 0 && (_chunkCompareWait -= dt) <= 0f) CompareChunks();
            // Route watchdog: a fixed 40 m countryside route far from any settlement, re-queried every 2 s; logs each
            // PASS/FAIL flip so it lands next to the settlement navmesh load/unload that caused it.
            if (_watchA.HasValue && (_watchTimer -= dt) <= 0f)
            {
                _watchTimer = 2f;
                var route = new NavigationPath();
                PathFaceRecord fa = PathFaceRecord.NullFaceRecord, fb = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref fa, _watchA.Value, true);
                Mission.Scene.GetNavMeshFaceIndex(ref fb, _watchB.Value, true);
                bool ok = fa.IsValid() && fb.IsValid() && Mission.Scene.GetPathBetweenAIFaces(fa.FaceIndex, fb.FaceIndex, _watchA.Value.AsVec2, _watchB.Value.AsVec2, 0.3f, route, new int[0], 1f);
                if (ok != _watchOk)
                {
                    Record($"route watchdog: {(ok ? "PASS" : "FAIL")} at t={_t:F1}s (faces {fa.FaceIndex}->{fb.FaceIndex}, scene faces {Mission.Scene.GetNavMeshFaceCount()})");
                    _watchOk = ok;
                }
            }
            if (!_endCheckDisabled)
            {
                // First frame: the open world must not end when the lone test enemy dies or wanders off.
                BattleEndLogic end = Mission.GetMissionBehavior<BattleEndLogic>();
                if (end != null)
                {
                    end.ChangeCanCheckForEndCondition(false);
                    _endCheckDisabled = true;
                }
            }
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                _deployFinishRequested = true;
                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
            }
            Agent agent = Mission.MainAgent;
            if (_walkWait > 0f) return;   // walk-into-it test running: no other moves
            if (_bumpId != null)
            {
                BumpStep(dt, agent);
                return;
            }
            if (_phase == 999 || agent == null || !agent.IsActive())
            {
                return;
            }
            if (_ride == null && _rideDist == 0f) _ride = RideArg();
            if (_t > 10f)
            {
                _frameTimeSum += dt;
                _frames++;
            }
            if (_phase == 0 && _t > 14f)
            {
                _phase = 1;
                // Route-query probe at the spawn (works the same in a vanilla scene): 40 m across the deployment
                // area, and to the enemy that the battle spawned (vanilla AI walks there).
                Vec3 me = SnapToNavMesh(agent.Position + new Vec3(0f, 0f, 0.3f));
                Record("spawn probe (expect PASS): " + PathReport("spawn -> 40 m", me, SnapToNavMesh(me + new Vec3(40f, 0f, 0f))));
                Agent enemy = System.Linq.Enumerable.FirstOrDefault(Mission.Agents, x => x.IsHuman && x.Team != agent.Team && x.IsActive());
                if (enemy != null) Record("spawn probe (expect PASS): " + PathReport("spawn -> enemy", me, SnapToNavMesh(enemy.Position + new Vec3(0f, 0f, 0.3f))));
                _watchA = SnapToNavMesh(new Vec3(4000f, 4000f, 0f));
                _watchB = SnapToNavMesh(_watchA.Value + new Vec3(40f, 0f, 0f));
                // Does routing depend on where in the scene it happens? 40 m routes from near the origin outwards.
                foreach (float d in new[] { 150f, 500f, 1000f, 2000f, 3000f, 4000f, 6000f, 8000f, 12000f })
                {
                    Vec3 a = SnapToNavMesh(new Vec3(d, d, 0f));
                    Record($"range probe {d:F0}: " + PathReport($"({d:F0},{d:F0}) -> 40 m", a, SnapToNavMesh(a + new Vec3(40f, 0f, 0f))));
                }
                // It is a real 1v1 battle: remove everyone else so the probe player is not killed mid-test.
                Mission.GetMissionBehavior<BattleEndLogic>()?.ChangeCanCheckForEndCondition(false);
                // Open world: no battle boundary (otherwise "You are leaving the area!" ends the mission).
                Mission.Boundaries.Clear();
                foreach (Agent other in System.Linq.Enumerable.ToList(Mission.Agents))
                {
                    if (other != agent && other != agent.MountAgent && other.IsActive())
                    {
                        other.FadeOut(true, true);
                    }
                }
                Scene scene = Mission.Scene;
                Vec3 p = agent.Position;
                scene.GetTerrainData(out Vec2i nodes, out float nodeSize, out int layers, out _);
                scene.GetTerrainMinMaxHeight(out float minH, out float maxH);
                float ground = scene.GetTerrainHeight(p.AsVec2, false);
                Record($"scene={Mission.SceneName} terrain={scene.ContainsTerrain} nodes={nodes.X}x{nodes.Y} nodeSize={nodeSize} layers={layers} heightRange={minH:F1}..{maxH:F1}");
                Record(PhysicsBounds(scene));
                foreach (string arg in AutoTest.Arguments)
                {
                    if (arg.StartsWith("copy:")) CopyExperiment(scene, arg.Substring(5));
                    if (arg.StartsWith("piece:")) _pieceTest = arg.Substring(6);   // piece:<piece scene name>
                    if (arg == "asyncphysx") { Mission.Scene.EnableInclusiveAsyncPhysx(); Record("scene: EnableInclusiveAsyncPhysx called"); }
                    if (arg.StartsWith("bump:")) _bumpId = arg.Substring(5);       // bump:<settlement id>: ride into its buildings
                    if (arg.StartsWith("leak:"))
                    {
                        string[] lp2 = arg.Substring(5).Split(':');   // leak:<settlement>:<stage read|copy>:<cycles>
                        _leak = (lp2[0], lp2[1], int.Parse(lp2[2]));
                    }
                    if (arg.StartsWith("cycle:"))
                    {
                        string[] cp2 = arg.Substring(6).Split(':');   // cycle:<settlement id>:<times>
                        _cycleId = cp2[0];
                        _cycleLeft = int.Parse(cp2[1]);
                        _cycleStartMb = PrivateMb();
                    }
                    if (arg.StartsWith("tswapfile:"))
                    {
                        string[] tp = arg.Substring(10).Split(':');   // tswapfile:<x>:<y>: the world lane's fine heights for the node
                        _tswap = (int.Parse(tp[0]), int.Parse(tp[1]), 10);
                        _tswapFile = true;
                        TerrainSwapDown();
                    }
                    if (arg.StartsWith("tswap:"))
                    {
                        string[] tp = arg.Substring(6).Split(':');   // tswap:<x>:<y>:<level>
                        _tswap = (int.Parse(tp[0]), int.Parse(tp[1]), int.Parse(tp[2]));
                        TerrainSwapDown();
                    }
                    if (arg.StartsWith("lib:"))
                    {
                        string[] lp = arg.Substring(4).Split(':');   // lib:<id>:<top-level pieces per frame>
                        LibraryLoad(lp[0], int.Parse(lp[1]));
                    }
                    if (arg.StartsWith("chunks:"))
                    {
                        string[] cp = arg.Substring(7).Split(':');   // chunks:<id>:<count>
                        for (int k = 0; k < int.Parse(cp[1]); k++) _chunkQueue.Enqueue((cp[0], k));
                        _chunkClock = System.Diagnostics.Stopwatch.StartNew();
                    }
                }
                Record("native entry points: " + NativeRvas("ManagedCallbacks.ScriptingInterfaceOfIScene",
                    "call_SetDontLoadInvisibleEntitiesDelegate", "call_ForceLoadResourcesDelegate", "call_PreloadForRenderingDelegate") +
                    " " + NativeRvas("ManagedCallbacks.ScriptingInterfaceOfIGameEntity", "call_CopyFromDelegate", "call_RemoveDelegate",
                        "call_AttachNavigationMeshFacesDelegate", "call_UpdateAttachedNavigationMeshFacesDelegate", "call_SetUpdateValidtyOnFrameChangedOfFacesWithIdDelegate",
                        "call_DetachAllAttachedNavigationMeshFacesDelegate", "call_SetFrameDelegate", "call_CreateEmptyDelegate") +
                    " " + NativeRvas("ManagedCallbacks.ScriptingInterfaceOfIScene", "call_ImportNavigationMeshPrefabDelegate", "call_GetNavMeshFaceIndexDelegate",
                        "call_GetNavMeshFaceIndex3Delegate", "call_IsAnyFaceWithIdDelegate"));
                using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                {
                    Record($"memory after load: private {proc.PrivateMemorySize64 >> 20} MB, working set {proc.WorkingSet64 >> 20} MB, " +
                           $"peak working set {proc.PeakWorkingSet64 >> 20} MB, managed {GC.GetTotalMemory(false) >> 20} MB, " +
                           $"engine terrain memory {scene.GetTerrainMemoryUsage()}");
                    Record(SceneRegistryReport(Mission.Scene));
                    Record(RenderReport.Describe(Mission));
                }
                // Height probe: the engine's terrain height every 50 m over the whole scene, for offline comparison
                // with the heights we wrote into terrain.bin.
                try
                {
                    float extent = nodes.X * nodeSize;
                    var lines = new List<string>();
                    for (float y = 0f; y <= extent; y += 50f)
                    {
                        for (float x = 0f; x <= extent; x += 50f)
                        {
                            lines.Add($"{x:F0}\t{y:F0}\t{scene.GetTerrainHeight(new Vec2(x, y), false):F3}");
                        }
                    }
                    File.WriteAllLines(Path.Combine(WorldData.Root, "height_probe_" + Mission.SceneName + ".tsv"), lines);
                    Record($"height probe: {lines.Count} samples written");
                }
                catch (Exception e)
                {
                    Record("height probe failed: " + e.Message);
                }
                Record($"navmeshFaces={scene.GetNavMeshFaceCount()} entities={scene.RootEntityCount} player=({p.x:F1},{p.y:F1},{p.z:F2}) terrainUnderPlayer={ground:F2} standing={Math.Abs(p.z - ground) < 2f}");
                Shot("native_" + Mission.SceneName);
            }
            if (_phase >= 1 && _phase < 99 && (_leak.Cycles > 0 || _leakDone > 0))
            {
                if (_leak.Cycles == 0) _phase = 99;   // leak test done: no visits, straight to the end
                return;
            }
            if (_phase >= 1 && _phase < 999 && _ride != null && _t > 40f)
            {
                RideStep(agent, dt);
                return;
            }
            if (_phase == 1 && !_lateShot && _t > 38f)
            {
                // Same spot ~25 s later: separates terrain still streaming in from wrong terrain data.
                _lateShot = true;
                Shot("native_" + Mission.SceneName + "_spawn_late");
                Record($"late spawn check: player z={agent.Position.z:F2} terrain={Mission.Scene.GetTerrainHeight(agent.Position.AsVec2, false):F2}");
            }
            if (_phase >= 1 && _phase <= 3 && _t > 40f + 6f * _phase)
            {
                // Visit the middle and the far corner of the terrain: is it there, does the player stand on it, how fast?
                Mission.Scene.GetTerrainData(out Vec2i nodes, out float nodeSize, out _, out _);
                float size = nodes.X * nodeSize;
                Vec2 target = _phase == 1 ? new Vec2(size * 0.5f, size * 0.5f) : _phase == 2 ? new Vec2(size * 0.92f, size * 0.92f) : new Vec2(size * 0.08f, size * 0.85f);
                if (_phase > 1)
                {
                    Vec3 p = agent.Position;
                    float g = Mission.Scene.GetTerrainHeight(p.AsVec2, false);
                    Record($"at ({p.x:F0},{p.y:F0}) z={p.z:F2} terrain={g:F2} standing={Math.Abs(p.z - g) < 2f} avg frame {1000f * _frameTimeSum / Math.Max(1, _frames):F1} ms");
                    Shot($"native_{Mission.SceneName}_{_phase}");
                    _frameTimeSum = 0f;
                    _frames = 0;
                }
                float tz = Mission.Scene.GetTerrainHeight(target, false);
                agent.TeleportToPosition(new Vec3(target.x, target.y, tz + 1f));
                _phase++;
                return;
            }
            if (_phase >= 4 && _phase < 4 + 3 * _settlements.Count && _t > 66f + 6f * (_phase - 4))
            {
                // Settlement visits: 150 m outside the gate, at the gate, in the centre (screenshot after each move).
                int k = (_phase - 4) / 3, step = (_phase - 4) % 3;
                if (_phase > 4)
                {
                    Vec3 p = agent.Position;
                    float g = Mission.Scene.GetTerrainHeight(p.AsVec2, false);
                    NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                    Record($"visit {_lastVisit}: at ({p.x:F0},{p.y:F0}) z={p.z:F1} terrain={g:F1} navFace={(Mission.Scene.GetNavigationMeshForPosition(p + new Vec3(0f, 0f, 0.5f)) != UIntPtr.Zero)} spawned={loader?.Spawned} failed={loader?.Failed}");
                    PathChecks(p);
                    if (_lastVisit.EndsWith("_approach"))
                    {
                        _approachPoint = SnapToNavMesh(p + new Vec3(0f, 0f, 0.3f));
                    }
                    Shot($"native_{Mission.SceneName}_{_lastVisit}");
                }
                string[] s = _settlements[k];
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                Vec2 centre = new Vec2(float.Parse(s[2], inv), float.Parse(s[3], inv)), gate = new Vec2(float.Parse(s[4], inv), float.Parse(s[5], inv));
                Vec2 outward = (gate - centre).Normalized();
                Vec2 target = step == 0 ? gate + outward * 150f : step == 1 ? gate + outward * 8f : centre;
                _lastVisit = s[0] + (step == 0 ? "_approach" : step == 1 ? "_gate" : "_centre");
                agent.TeleportToPosition(new Vec3(target.x, target.y, Mission.Scene.GetTerrainHeight(target, false) + 1.5f));
                // Face the settlement on approach.
                agent.LookDirection = new Vec3(-outward.x, -outward.y, 0f).NormalizedCopy();
                _phase++;
                return;
            }
            if (_phase == 4 + 3 * _settlements.Count && _t > 66f + 6f * (_phase - 4))
            {
                if (_settlements.Count > 0)
                {
                    Vec3 p = agent.Position;
                    Record($"visit {_lastVisit}: at ({p.x:F0},{p.y:F0}) z={p.z:F1}");
                    PathChecks(p);
                    Shot($"native_{Mission.SceneName}_{_lastVisit}");
                }
                _phase = 99;
            }
            if (_phase == 99)
            {
                _phase = 999;
                Record($"avg frame {1000f * _frameTimeSum / Math.Max(1, _frames):F1} ms over {_frames} frames");
                using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                {
                    Record($"memory at end: private {proc.PrivateMemorySize64 >> 20} MB, working set {proc.WorkingSet64 >> 20} MB");
                }
                DumpSettlementBoxes();
                Record("AUTOTEST DONE");
                Utilities.QuitGame();
            }
        }

        /// <summary>Every top-level piece of every baked settlement group (cwe_set_/cwe_setx_) with its world bounding box
        /// and the lowest ground under the box (corners + centre) -> native_boxes_&lt;scene&gt;.tsv. A piece whose
        /// bottom is far above some of that ground hangs over land the world lowered (floating walls); the builder
        /// reads the boxes so each settlement's own ground reaches past its real outline, not just its pivots.</summary>
        private void DumpSettlementBoxes()
        {
            try
            {
                Scene scene = Mission.Scene;
                var lines = new List<string>();
                int floating = 0;
                var worst = new List<KeyValuePair<float, string>>();
                foreach (string[] s in AllSettlementRows())
                {
                    foreach (string prefix in new[] { "cwe_set_", "cwe_setx_" })
                    {
                        GameEntity group = scene.FindEntityWithName(prefix + s[0]);
                        if (group == null) continue;
                        foreach (GameEntity e in group.GetChildren())
                        {
                            Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                            if (hi.x - lo.x > 2000f || hi.y - lo.y > 2000f || hi.x < lo.x) continue;   // empty or unbounded
                            float ground = float.MaxValue;
                            foreach (Vec2 c in new[] { new Vec2(lo.x, lo.y), new Vec2(hi.x, lo.y), new Vec2(lo.x, hi.y), new Vec2(hi.x, hi.y), new Vec2((lo.x + hi.x) / 2, (lo.y + hi.y) / 2) })
                            {
                                ground = Math.Min(ground, scene.GetTerrainHeight(c, false));
                            }
                            float gap = lo.z - ground;
                            string name = e.GetPrefabName();
                            if (string.IsNullOrEmpty(name)) name = e.Name;
                            lines.Add($"{s[0]}\t{name}\t{lo.x:F1}\t{lo.y:F1}\t{lo.z:F1}\t{hi.x:F1}\t{hi.y:F1}\t{hi.z:F1}\t{gap:F1}");
                            if (gap > 4f && Math.Max(hi.x - lo.x, hi.y - lo.y) > 8f)
                            {
                                floating++;
                                worst.Add(new KeyValuePair<float, string>(gap, $"{s[0]} {name} {gap:F0} m over ground, {Math.Max(hi.x - lo.x, hi.y - lo.y):F0} m long at ({(lo.x + hi.x) / 2:F0},{(lo.y + hi.y) / 2:F0})"));
                            }
                        }
                    }
                }
                File.WriteAllLines(Path.Combine(WorldData.Root, $"native_boxes_{Mission.SceneName}.tsv"), lines);
                worst.Sort((a, b) => b.Key.CompareTo(a.Key));
                Record($"settlement boxes: {lines.Count} pieces, {floating} larger than 8 m hang more than 4 m over the ground");
                for (int i = 0; i < Math.Min(12, worst.Count); i++) Record("   " + worst[i].Value);
            }
            catch (Exception e)
            {
                Record("settlement boxes failed: " + e.Message);
            }
        }

        private List<string[]> AllSettlementRows()
        {
            var rows = new List<string[]>();
            string path = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 4) rows.Add(f);
                }
            }
            return rows;
        }

        /// <summary>"copy:&lt;id&gt;": loads SceneObj/cwe_s_&lt;id&gt; (the settlement's baked group on its own) into a
        /// temporary scene with the engine's scene loader, copies the group into the mission scene (GameEntity.CopyFrom)
        /// and compares it with the baked group entity by entity: count, meshes, global positions. Times each step.</summary>
        private void CopyExperiment(Scene scene, string id)
        {
            try
            {
                GC.Collect();
                long m0 = PrivateMb();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Scene temp = Scene.CreateNewScene(true, false, DecalAtlasGroup.All, "cwe_copy_temp");
                var init = new SceneInitializationData(true);
                temp.Read("cwe_s_" + id, ref init);
                long tRead = clock.ElapsedMilliseconds;
                long m1 = PrivateMb();
                GameEntity src = temp.FindEntityWithName("cwe_set_" + id);
                if (src == null) { Record($"copy {id}: group not found in cwe_s_{id}"); return; }
                GameEntity copy = GameEntity.CopyFrom(scene, src, true, true);
                MatrixFrame rootFrame = src.GetGlobalFrame();
                copy.SetGlobalFrame(rootFrame);                     // CopyFrom copies the contents, not the root's placement
                long tCopy = clock.ElapsedMilliseconds - tRead;
                temp.ClearAll();
                long tClear = clock.ElapsedMilliseconds - tRead - tCopy;
                GameEntity baked = scene.FindEntityWithName("cwe_set_" + id);
                long m2 = PrivateMb();
                Record($"copy {id}: read {tRead} ms (+{m1 - m0} MB), copy {tCopy} ms, clear {tClear} ms; after copy+clear {m2 - m0:+0;-0} MB vs before; comparing in 5 s");
                _copyPair = (id, baked, copy, 5f);
            }
            catch (Exception e)
            {
                Record($"copy {id} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private (string Id, GameEntity Baked, GameEntity Copy, float Wait) _copyPair;

        // "tswap:x:y:level": node (x, y) taken down to the given heightmap level at runtime (TerrainLod), checked, then
        // 8 s later restored to its original level and heights, checked again. Screenshots after each change.
        private (int X, int Y, int Level) _tswap;
        private bool _tswapFile;

        /// <summary>terrain_fine_&lt;scene&gt;/&lt;x&gt;_&lt;y&gt;.u16 (world lane, Arch v2 part 2): V*V little-endian u16, x-major
        /// (h[xi*V + yi] from the node's south-west corner), over meta.txt's hmin..hmax. Null when absent.</summary>
        private float[] FineHeights(int x, int y, out int v)
        {
            v = 0;
            string dir = System.IO.Path.Combine(WorldData.Root, "terrain_fine_" + Mission.SceneName);
            string file = System.IO.Path.Combine(dir, $"{x}_{y}.u16"), meta = System.IO.Path.Combine(dir, "meta.txt");
            if (!System.IO.File.Exists(file) || !System.IO.File.Exists(meta)) { Record($"tswap: no fine heights at {file}"); return null; }
            float hmin = 0f, hmax = 0f;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in System.IO.File.ReadAllLines(meta))
            {
                string[] kv = line.Split(new[] { ' ', '=', '	', ':' }, StringSplitOptions.RemoveEmptyEntries);
                if (kv.Length < 2) continue;
                if (kv[0] == "hmin") hmin = float.Parse(kv[1], inv);
                else if (kv[0] == "hmax") hmax = float.Parse(kv[1], inv);
                else if (kv[0] == "V") v = int.Parse(kv[1], inv);
            }
            byte[] raw = System.IO.File.ReadAllBytes(file);
            if (v <= 0) v = (int)Math.Round(Math.Sqrt(raw.Length / 2));
            if (raw.Length != v * v * 2) { Record($"tswap: {file} is {raw.Length} bytes, not {v}x{v} u16"); return null; }
            var h = new float[v * v];
            float span = (hmax - hmin) / 65535f;
            for (int i = 0; i < h.Length; i++) h[i] = hmin + (raw[2 * i] | (raw[2 * i + 1] << 8)) * span;
            Record($"tswap: fine heights {file}: {v}x{v}, range {hmin:F2}..{hmax:F2}");
            return h;
        }
        private float[] _tswapOrig;
        private long[] _tswapMats;
        private int _tswapV0;
        private float _tswapWait;
        private (string Tag, float[] Expect)? _tswapCheck;
        private float _tswapCheckWait;

        private string HeightCheck(int x, int y, float[] expect)
        {
            float[] now = TerrainLod.Heights(Mission.Scene, x, y);
            if (now.Length != expect.Length) return $"physics data {now.Length} values, expected {expect.Length}";
            float worst = 0f;
            for (int i = 0; i < now.Length; i++) worst = Math.Max(worst, Math.Abs(now[i] - expect[i]));
            Vec3 p = Mission.MainAgent?.Position ?? Vec3.Zero;
            // Probes across the node: height query vs a physics ray cast straight down.
            Mission.Scene.GetTerrainData(out Vec2i _, out float ns, out int _, out int _);
            var probes = new List<string>();
            foreach ((float fx, float fy) in new[] { (0.25f, 0.25f), (0.5f, 0.5f), (0.75f, 0.3f) })
            {
                var at = new Vec2((x + fx) * ns, (y + fy) * ns);
                float q = Mission.Scene.GetTerrainHeight(at, false);
                bool hit = Mission.Scene.RayCastForClosestEntityOrTerrain(new Vec3(at.x, at.y, 2000f), new Vec3(at.x, at.y, -2000f), out float dist, 0.01f, BodyFlags.None);
                int r = (int)Math.Round(fx * (Math.Sqrt(expect.Length) - 1)), k = (int)Math.Round(fy * (Math.Sqrt(expect.Length) - 1));
                int vv = (int)Math.Round(Math.Sqrt(expect.Length));
                probes.Add($"({at.x:F0},{at.y:F0}) query {q:F1} ray {(hit ? 2000f - dist : float.NaN):F1} data[r,k] {expect[r * vv + k]:F1} data[k,r] {expect[k * vv + r]:F1}");
            }
            return $"physics heights match to {worst:F3} m; player z {p.z:F2}, ground {Mission.Scene.GetTerrainHeight(p.AsVec2, false):F2}; " +
                   string.Join("; ", probes) + " | " + TerrainLod.Describe(Mission.Scene, x, y);
        }

        private void TerrainSwapDown()
        {
            try
            {
                if (!TerrainLod.Ready) { Record("tswap: TerrainLod not ready (engine build?)"); return; }
                Scene scene = Mission.Scene;
                (int x, int y, int level) = _tswap;
                scene.GetTerrainNodeData(x, y, out int v0, out float quad, out float mn, out float mx);
                IntPtr node = TerrainLod.FindNode(TerrainLod.ScenePointer(scene), x, y);
                Record($"tswap: node {x},{y}: {v0}x{v0}, quad {quad:F2} m, heights {mn:F1}..{mx:F1}; native node {(node == IntPtr.Zero ? "NOT FOUND" : $"level {TerrainLod.Level(node)} V {TerrainLod.Vertices(node)}")}");
                if (node == IntPtr.Zero) return;
                Record("tswap before: " + HeightCheck(x, y, TerrainLod.Heights(scene, x, y)));
                Log.Info("tswap step: reading heights");
                _tswapOrig = TerrainLod.HeightsByQuery(scene, x, y, v0, true);
                Log.Info("tswap step: reading materials");
                _tswapMats = TerrainLod.Materials(scene, x, y);
                Record($"tswap: height scale {TerrainLod.HeightScale(scene)}, default material {TerrainLod.DefaultMaterial():X}, distinct materials {System.Linq.Enumerable.Count(System.Linq.Enumerable.Distinct(_tswapMats))}");
                _tswapV0 = v0;
                int n = (1 << level) + 1;
                Log.Info("tswap step: resampling");
                float[] low = TerrainLod.Resample(_tswapOrig, v0, n);
                long[] lowMats = TerrainLod.ResampleMaterials(_tswapMats, v0, n);
                if (_tswapFile)
                {
                    low = FineHeights(x, y, out int vf);
                    if (low == null || vf != n) { Record($"tswap: fine heights unusable (V {vf}, level {level} wants {n})"); _tswapOrig = null; return; }
                }
                Log.Info("tswap step: calling SetNode");
                GC.Collect();
                long m0 = PrivateMb();
                Record("tswap down: " + TerrainLod.SetNode(scene, x, y, level, low, lowMats) + $"; private {m0} -> {PrivateMb()} MB");
                Record("tswap down check: " + HeightCheck(x, y, low));
                _tswapCheck = ("down", low);
                _tswapCheckWait = 3f;
                _tswapWait = 8f;
            }
            catch (Exception e)
            {
                Record($"tswap failed: {e.GetType().Name}: {e.Message}");
                _tswapOrig = null;
            }
        }

        private void TerrainSwapUp()
        {
            float[] orig = _tswapOrig;
            _tswapOrig = null;
            try
            {
                (int x, int y, int _) = _tswap;
                int level = (int)Math.Round(Math.Log(_tswapV0 - 1, 2));
                long m0 = PrivateMb();
                Record("tswap up: " + TerrainLod.SetNode(Mission.Scene, x, y, level, orig, _tswapMats) + $"; private {m0} -> {PrivateMb()} MB");
                Record("tswap up check: " + HeightCheck(x, y, orig));
                _tswapCheck = ("up", orig);
                _tswapCheckWait = 3f;
            }
            catch (Exception e)
            {
                Record($"tswap up failed: {e.GetType().Name}: {e.Message}");
            }
        }

        // "leak:<id>:<stage>:<n>": NativeSettlementLoader.TestCycle n times on one far settlement, private memory after each.
        private (string Id, string Stage, int Cycles) _leak;
        private int _leakDone;
        private float _leakWait;
        private long _leakStart;

        private string _pieceTest;
        private Action _pieceCheck;
        private float _pieceCheckWait;
        private float _walkWait, _walkLog;
        private Vec2 _walkFrom, _walkTo, _walkDir, _walkMid;
        private float _walkExtent;
        private double _walkFrameSum, _walkLastWall;
        private int _walkFrames;

        /// <summary>Walk-into-it test: the player, AI-driven, is sent along a straight line through the middle of the
        /// copied entity's physics box (the test map's navmesh knows nothing of it, so the route goes straight
        /// through). Solid for agents = it stops at the wall instead of coming out the other side.</summary>
        private int _walkIdx, _walksDone;
        private string _bumpId;
        private float _runoff = -1f;
        private Vec2 _runoffDir;
        private readonly List<GameEntity> _bumpEntities = new List<GameEntity>();
        private bool _bumpStarted, _bumpQueued;
        private float _bumpWait = -1f, _bumpStartT;

        /// <summary>Diagnostics: the scene's entity registry at rglScene+0x990c8 (every root entity removal walks its
        /// set at +0x98 under a lock, Native 0x407740): sizes of its lists and the classes of the set's first entries.</summary>
        [System.Runtime.InteropServices.DllImport("kernel32")]
        private static extern bool IsBadReadPtr(IntPtr p, UIntPtr size);

        internal static string SceneRegistryReport(Scene scene)
        {
            try
            {
                long R(long a) => a > 0x10000 && !IsBadReadPtr(new IntPtr(a), (UIntPtr)8) ? System.Runtime.InteropServices.Marshal.ReadInt64(new IntPtr(a)) : throw new InvalidOperationException($"bad read 0x{a:X}");
                long o = (long)scene.Pointer.ToUInt64() + 0x990c8;
                long v78 = (R(o + 0x80) - R(o + 0x78)) / 8, vc8 = (R(o + 0xd0) - R(o + 0xc8)) / 8, set = R(o + 0xb8);
                long nativeBase = 0;
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (m.ModuleName.Equals("TaleWorlds.Native.dll", StringComparison.OrdinalIgnoreCase)) nativeBase = m.BaseAddress.ToInt64();
                string Class(long obj)
                {
                    if (obj < 0x10000) return "null";
                    long vt = R(obj), col = R(vt - 8);
                    long td = nativeBase + (uint)System.Runtime.InteropServices.Marshal.ReadInt32(new IntPtr(col + 12));
                    return System.Runtime.InteropServices.Marshal.PtrToStringAnsi(new IntPtr(td + 16));
                }
                var classes = new Dictionary<string, int>();
                long head = o + 0x98, node = R(o + 0xa0);
                // In-order successor exactly as Native 0x7624d0 (node: [0] / [8] children, [0x10] parent), walked the way
                // 0x407740 does from [set + 8] until it reaches the set's head.
                long Next(long n)
                {
                    long c = R(n);
                    if (c != 0)
                    {
                        long a = R(c + 8);
                        while (a != 0) { c = a; a = R(a + 8); }
                        return c;
                    }
                    long x = n, par = R(x + 0x10), d = 0;
                    if (x == R(par))
                    {
                        do { x = par; d = par; par = R(par + 0x10); } while (x == R(par));
                        d = R(x);
                    }
                    return d != par ? par : x;
                }
                int walked = 0;
                for (; walked < 3000 && node != head; walked++)
                {
                    string c;
                    try { c = Class(R(node + 0x20)); } catch { c = "?"; }
                    classes[c] = classes.TryGetValue(c, out int n) ? n + 1 : 1;
                    node = Next(node);
                }
                return $"scene registry: list@78 {v78}, set@98 {set} entries, list@c8 {vc8}; first set entries by class: " +
                       string.Join(", ", classes.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} x{kv.Value}"));
            }
            catch (Exception ex)
            {
                return "scene registry: failed " + ex.Message;
            }
        }

        private void EndBump(string msg)
        {
            Record(msg);
            _bumpId = null;
            _phase = 99;   // straight to the end report
        }

        /// <summary>bump:<id>: in the open world, the player goes to the settlement, waits until its streamed pieces and
        /// its navmesh are in, then rides into up to 6 of its buildings (the walk-into-it test).</summary>
        private void BumpStep(float dt, Agent agent)
        {
            if (_bumpId == "runoff")
            {
                // Ride straight ahead for 40 s from wherever the player is: does an open navmesh edge stop the rider?
                if (agent == null || _t < 15f) return;
                if (_runoff < 0f)
                {
                    _runoff = 0f;
                    _runoffDir = agent.Frame.rotation.f.AsVec2.Normalized();
                    agent.Controller = TaleWorlds.Core.AgentControllerType.None;
                    Record($"runoff: riding ({_runoffDir.x:F2}, {_runoffDir.y:F2}) from ({agent.Position.x:F0}, {agent.Position.y:F0})");
                }
                agent.LookDirection = new Vec3(_runoffDir.x, _runoffDir.y, 0f);
                agent.MovementFlags = Agent.MovementControlFlag.Forward;
                agent.MovementInputVector = new Vec2(0f, 1f);
                _runoff += dt;
                if ((_walkLog -= dt) <= 0f)
                {
                    _walkLog = 1f;
                    Vec3 p = agent.Position;
                    var here = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref here, p, true);
                    var near = new List<GameEntity>();
                    Record($"runoff t={_runoff:F0}: at ({p.x:F1}, {p.y:F1}, {p.z:F1}) speed {agent.MovementVelocity.Length:F1} m/s, face at its feet {(here.IsValid() ? $"#{here.FaceIndex} id {here.FaceGroupIndex}" : "NONE")}");
                }
                if (_runoff > 40f) EndBump("runoff: done");
                return;
            }
            if (_bumpId == "native")
            {
                // Control: a native scene's own buildings (loaded with the scene), ridden into the same way.
                if (agent == null || _bumpQueued || _t < 15f) return;
                var natives = new List<GameEntity>();
                Mission.Scene.GetEntities(ref natives);
                Vec2 me = agent.Position.AsVec2;
                var nt = NativeSettlementLoader.WalkTargets;
                nt.Clear();
                _bumpEntities.Clear();
                int withPhys = 0;
                foreach (GameEntity e in natives.Where(e => e.Parent == null).OrderBy(e => e.GlobalPosition.AsVec2.Distance(me)))
                {
                    (Vec3 mn, Vec3 mx) = e.ComputeGlobalPhysicsBoundingBoxMinMax();
                    bool phys = mx.z - mn.z > 0.1f;
                    if (phys) withPhys++;
                    else { mn = e.GlobalBoxMin; mx = e.GlobalBoxMax; }
                    float sx = Math.Abs(mx.x - mn.x), sy = Math.Abs(mx.y - mn.y), sz = mx.z - mn.z;
                    if (sz < 4f || Math.Max(sx, sy) < 5f || Math.Max(sx, sy) > 40f) continue;
                    if (!e.Name.Contains("house") && !e.Name.Contains("wall") || e.Name.Contains("spawner") || e.Name.StartsWith("sp_") || e.Name.Contains("interior")) continue;
                    nt.Add(($"native {e.Name} ({(phys ? "physics" : "render")} box)", mn, mx));
                    _bumpEntities.Add(e);
                    if (nt.Count >= 40) break;
                }
                for (int i = 0; i < Math.Min(4, _bumpEntities.Count); i++)
                {
                    NativeSettlementLoader.RayTest("native control " + _bumpEntities[i].Name, _bumpEntities[i], Record);
                    var kids = new List<GameEntity>();
                    _bumpEntities[i].GetChildrenRecursive(ref kids);
                    kids.Add(_bumpEntities[i]);
                    Record($"collision: native {_bumpEntities[i].Name}: {kids.Count} entities, physics body {kids.Count(x => x.HasPhysicsBody())}, static body {kids.Count(x => x.HasStaticPhysicsBody())}, " +
                           $"batched-raycast {kids.Count(x => x.WeakEntity.HasBatchedRayCastPhysicsFlag())}, physics state on {kids.Count(x => x.GetPhysicsState())}");
                }
                Record($"bump: native scene {Mission.SceneName}: {natives.Count} entities, {withPhys} roots with a physics box, {nt.Count} candidates; player navmesh face {agent.GetCurrentNavigationFaceId()}");
                _bumpQueued = true;
                _walkIdx = 0;
                StartWalkInto();
                return;
            }
            var loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || agent == null || _bumpQueued) return;
            if (!_bumpStarted)
            {
                if (_t < 12f) return;
                Vec2 c = loader.Centre(_bumpId);
                if (!c.IsValid) { EndBump($"bump: no settlement {_bumpId}"); return; }
                agent.TeleportToPosition(new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true) + 1f));
                _bumpStarted = true;
                _bumpStartT = _t;
                Record($"bump: waiting at {_bumpId} ({c.x:F0}, {c.y:F0}) for its pieces and navmesh");
                return;
            }
            bool ready = loader.StreamComplete(_bumpId) && loader.NavLoaded(_bumpId);
            if (!ready)
            {
                if (_t - _bumpStartT > 150f) EndBump($"bump: {_bumpId} not ready after 150 s (pieces {loader.StreamComplete(_bumpId)}, navmesh {loader.NavLoaded(_bumpId)})");
                return;
            }
            if (_bumpWait < 0f) _bumpWait = 5f;
            if ((_bumpWait -= dt) > 0f) return;
            Vec2 centre = loader.Centre(_bumpId);
            var targets = NativeSettlementLoader.WalkTargets;
            targets.Clear();
            var all = loader.StreamedEntities(_bumpId);
            foreach (GameEntity e in all.OrderBy(e => e.GlobalPosition.AsVec2.Distance(centre)))
            {
                (Vec3 mn, Vec3 mx) = e.ComputeGlobalPhysicsBoundingBoxMinMax();
                float sx = Math.Abs(mx.x - mn.x), sy = Math.Abs(mx.y - mn.y), sz = mx.z - mn.z;
                if (sz < 4f || Math.Max(sx, sy) < 5f || Math.Max(sx, sy) > 40f) continue;
                targets.Add(($"{_bumpId} {e.Name}", mn, mx));
                if (targets.Count >= 40) break;
            }
            Record($"bump: {_bumpId} ready ({all.Count} streamed entities, {targets.Count} building-sized candidates); player navmesh face {agent.GetCurrentNavigationFaceId()}");
            // Is the settlement's navmesh joined to the countryside? Islands at its centre and in a ring around it.
            string Island(Vec2 p)
            {
                var r = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref r, new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true)), true);
                return r.IsValid() ? r.FaceIslandIndex.ToString() : "none";
            }
            var ring = new System.Text.StringBuilder();
            foreach (float d in new[] { 150f, 300f, 500f })
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * (float)Math.PI / 4f;
                    ring.Append($" {d:F0}m@{k * 45}:{Island(centre + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * d)}");
                }
            Record($"bump: navmesh islands -- centre {Island(centre)}, player {Island(agent.Position.AsVec2)};{ring}");
            _bumpQueued = true;
            _walkIdx = 0;
            StartWalkInto();
        }

        private void StartWalkInto()
        {
            Agent a = Mission.MainAgent;
            var targets = NativeSettlementLoader.WalkTargets;
            if (a == null) return;
            string what = null;
            Vec3 mn = Vec3.Zero, mx = Vec3.Zero;
            for (; _walkIdx < targets.Count; _walkIdx++)
            {
                if (_bumpId != null && _walksDone >= 6) { EndBump($"bump: {_walksDone} rides done"); return; }
                (what, mn, mx) = targets[_walkIdx];
                if (_bumpId == null) break;
                // Open world: the run-up must start on the navmesh, outside every other candidate's box.
                Vec2 d = a.Frame.rotation.f.AsVec2.Normalized(), mid = new Vec2((mn.x + mx.x) * 0.5f, (mn.y + mx.y) * 0.5f);
                float ext = Math.Abs(d.x) * Math.Abs(mx.x - mn.x) * 0.5f + Math.Abs(d.y) * Math.Abs(mx.y - mn.y) * 0.5f;
                Vec2 st = mid - d * (ext + 15f);
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, new Vec3(st.x, st.y, Mission.Scene.GetTerrainHeight(st, true)), true);
                bool clear = targets.All(t => Math.Min(t.Item2.x, t.Item3.x) > st.x || Math.Max(t.Item2.x, t.Item3.x) < st.x ||
                                              Math.Min(t.Item2.y, t.Item3.y) > st.y || Math.Max(t.Item2.y, t.Item3.y) < st.y);
                if (face.IsValid() && clear) break;
            }
            if (_walkIdx >= targets.Count) { if (_bumpId != null) EndBump($"bump: {_walksDone} rides done (no more candidates with a clear run-up)"); return; }
            _walksDone++;
            if (_bumpId == "native" && _walksDone % 2 == 0 && _walkIdx < _bumpEntities.Count)
            {
                // Every second ride: the same kind of wall with its physics switched off -- still blocked means the
                // navmesh does the blocking, going through means the physics body does.
                // (Walls come in overlapping siege-level variants: every root entity overlapping the box is switched off.)
                var roots = new List<GameEntity>();
                Mission.Scene.GetEntities(ref roots);
                float bx0 = Math.Min(mn.x, mx.x), bx1 = Math.Max(mn.x, mx.x), by0 = Math.Min(mn.y, mx.y), by1 = Math.Max(mn.y, mx.y);
                int off = 0;
                foreach (GameEntity r in roots)
                {
                    if (r.Parent != null) continue;
                    Vec3 rmin = r.GlobalBoxMin, rmax = r.GlobalBoxMax;
                    if (rmax.x < bx0 || rmin.x > bx1 || rmax.y < by0 || rmin.y > by1 || rmax.x - rmin.x > 300f) continue;
                    r.AddBodyFlags(BodyFlags.Disabled, true);
                    off++;
                }
                what += $" [PHYSICS DISABLED on {off} overlapping entities]";
            }
            // Along the rider's own heading (a horse does not turn to a set look direction), through the box centre.
            _walkDir = a.Frame.rotation.f.AsVec2.Normalized();
            _walkMid = new Vec2((mn.x + mx.x) * 0.5f, (mn.y + mx.y) * 0.5f);
            _walkExtent = Math.Abs(_walkDir.x) * Math.Abs(mx.x - mn.x) * 0.5f + Math.Abs(_walkDir.y) * Math.Abs(mx.y - mn.y) * 0.5f;
            float x0 = Math.Min(mn.x, mx.x), x1 = Math.Max(mn.x, mx.x), cy = _walkMid.y;
            _walkFrom = _walkMid - _walkDir * (_walkExtent + 15f);
            _walkTo = _walkMid + _walkDir * (_walkExtent + 15f);
            a.TeleportToPosition(new Vec3(_walkFrom.x, _walkFrom.y, Mission.Scene.GetTerrainHeight(_walkFrom, true) + 0.3f));
            a.Controller = TaleWorlds.Core.AgentControllerType.None;   // driven below: forward, every frame
            {
                Vec2 cc = new Vec2((mn.x + mx.x) * 0.5f, (mn.y + mx.y) * 0.5f);
                var under = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref under, new Vec3(cc.x, cc.y, Mission.Scene.GetTerrainHeight(cc, true)), true);
                what += under.IsValid() ? $" {{navmesh UNDER it: face {under.FaceIndex} id {under.FaceGroupIndex}}}" : " {no navmesh under it}";
            }
            Record($"walk test {_walkIdx} [{what}]: box x {x0:F1}..{x1:F1}, y {Math.Min(mn.y, mx.y):F1}..{Math.Max(mn.y, mx.y):F1}, " +
                   $"z {mn.z:F1}..{mx.z:F1}; ground {Mission.Scene.GetTerrainHeight(new Vec2((x0 + x1) / 2, cy), true):F1}; " +
                   $"riding ({_walkFrom.x:F0}, {_walkFrom.y:F0}) -> ({_walkTo.x:F0}, {_walkTo.y:F0})");
            _walkWait = 5f;
            _walkLog = 1f;
        }

        private void WalkStep(float dt)
        {
            Agent a = Mission.MainAgent;
            if (a == null) { _walkWait = 0f; return; }
            _walkWait -= dt;
            double nowW = _tickWall.Elapsed.TotalSeconds;
            if (_walkLastWall > 0) { _walkFrameSum += nowW - _walkLastWall; _walkFrames++; }
            _walkLastWall = nowW;
            a.LookDirection = new Vec3(_walkDir.x, _walkDir.y, 0f);
            a.MovementFlags = Agent.MovementControlFlag.Forward;
            a.MovementInputVector = new Vec2(0f, 1f);
            Vec3 p = a.Position;
            if ((_walkLog -= dt) <= 0f)
            {
                _walkLog = 1f;
                var here = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref here, p, true);
                Record($"walk test {_walkIdx}: at ({p.x:F1}, {p.y:F1}, {p.z:F1}) speed {a.MovementVelocity.Length:F1} m/s, agent face id {a.GetCurrentNavigationFaceId()}, " +
                       $"face at its feet {(here.IsValid() ? $"#{here.FaceIndex} id {here.FaceGroupIndex}" : "NONE")}, terrain {Mission.Scene.GetTerrainHeight(p.AsVec2, true):F1}");
            }
            if (_walkWait > 0f) return;
            (string what, Vec3 mn, Vec3 mx) = NativeSettlementLoader.WalkTargets[_walkIdx];
            float s = (p.AsVec2 - _walkMid).DotProduct(_walkDir), off = Math.Abs((p.AsVec2 - _walkMid).DotProduct(new Vec2(-_walkDir.y, _walkDir.x)));
            bool through = s > _walkExtent + 1f && off < _walkExtent;
            Record($"walk test {_walkIdx} frames: {_walkFrames}, avg {1000 * _walkFrameSum / Math.Max(1, _walkFrames):F1} ms (wall clock)");
            _walkFrames = 0; _walkFrameSum = 0; _walkLastWall = 0;
            Record($"walk test {_walkIdx} result [{what}]: ended {s:F1} m along the line past the centre, {off:F1} m off it (box reaches {_walkExtent:F1} m) -> " +
                   (off >= _walkExtent ? "rode past it (missed, inconclusive)" : through ? "WENT THROUGH (no agent collision)" : s < -_walkExtent + 1.5f ? "BLOCKED at the wall (agent collision works)" : "stopped inside the box (inconclusive)"));
            a.MovementFlags = Agent.MovementControlFlag.None;
            a.MovementInputVector = Vec2.Zero;
            a.Controller = TaleWorlds.Core.AgentControllerType.Player;
            _walkIdx++;
            StartWalkInto();
        }

        private void LeakStep()
        {
            var loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (_leakDone == 0) { GC.Collect(); _leakStart = PrivateMb(); Record($"leak {_leak.Id} {_leak.Stage}: start {_leakStart} MB"); }
            string r = loader.TestCycle(_leak.Id, _leak.Stage);
            _leakDone++;
            _leakWait = 2f;
            Record($"leak cycle {_leakDone} ({_leak.Stage}): {r}; private {PrivateMb()} MB ({PrivateMb() - _leakStart:+0;-0} MB)");
            if (_leakDone == 2 || _leakDone == _leak.Cycles) DumpNativeMemory($"leak_{_leakDone}");
            if (_leakDone >= _leak.Cycles) _leak.Cycles = 0;
        }

        // "cycle:<id>:<n>": the settlement's piece scenes (native_stream_<scene>.tsv) loaded into the world and removed
        // again, n times, through one scratch scene exactly as the streamed loader does; private memory after each
        // cycle tells a per-load leak from a cache that fills once.
        private string _cycleId;
        private int _cycleLeft, _cycleDone;
        private long _cycleStartMb;
        private Scene _cycleScratch;
        private List<(string Scene, string Group)> _cyclePieces;
        private readonly List<GameEntity> _cycleLive = new List<GameEntity>();
        private int _cycleNext;
        private bool _cycleRemoving;
        private float _cycleSettle;

        private void CycleStep()
        {
            if (_cyclePieces == null)
            {
                _cyclePieces = new List<(string, string)>();
                foreach (string line in File.ReadAllLines(Path.Combine(WorldData.Root, $"native_stream_{Mission.SceneName}.tsv")))
                {
                    string[] f = line.Split('	');
                    if (f.Length > 2 && f[0] == _cycleId) _cyclePieces.Add((f[1], f[2]));
                }
                _cycleScratch = Scene.CreateNewScene(true, false, DecalAtlasGroup.All, "cwe_cycle_scratch");
                Record($"cycle {_cycleId}: {_cyclePieces.Count} pieces, {_cycleLeft} cycles; private {_cycleStartMb} MB");
            }
            if (_cycleSettle > 0f) { _cycleSettle -= 0.016f; return; }
            var w = System.Diagnostics.Stopwatch.StartNew();
            if (!_cycleRemoving)
            {
                while (_cycleNext < _cyclePieces.Count && w.ElapsedMilliseconds < 30)
                {
                    (string scene, string group) = _cyclePieces[_cycleNext++];
                    var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
                    _cycleScratch.Read(scene, ref init);
                    GameEntity src = _cycleScratch.FindEntityWithName(group);
                    if (src == null) continue;
                    GameEntity copy = GameEntity.CopyFrom(Mission.Scene, src, true, true);
                    copy.SetGlobalFrame(src.GetGlobalFrame());
                    src.Remove(0);
                    _cycleLive.Add(copy);
                }
                if (_cycleNext >= _cyclePieces.Count) { _cycleRemoving = true; _cycleSettle = 1f; Record($"cycle {_cycleDone + 1}: loaded, private {PrivateMb()} MB"); }
            }
            else
            {
                while (_cycleLive.Count > 0 && w.ElapsedMilliseconds < 30)
                {
                    _cycleLive[_cycleLive.Count - 1].Remove(0);
                    _cycleLive.RemoveAt(_cycleLive.Count - 1);
                }
                if (_cycleLive.Count == 0)
                {
                    _cycleDone++;
                    _cycleRemoving = false;
                    _cycleNext = 0;
                    _cycleSettle = 1f;
                    GC.Collect();
                    Record($"cycle {_cycleDone}: removed, private {PrivateMb()} MB");
                    if (--_cycleLeft <= 0) { _cycleId = null; Record($"cycle: done, {PrivateMb() - _cycleStartMb:+0;-0} MB over the start"); }
                }
            }
        }

        // "ride:x0,y0,x1,y1,speed": after load, the player is carried along the line at speed (m/s) at ground level --
        // settlements stream in and out as they would on horseback. Every frame time is kept: the stutter report.
        private float[] _ride;
        private float _rideDist;
        private readonly List<float> _rideFrames = new List<float>();
        private readonly System.Diagnostics.Stopwatch _rideWall = System.Diagnostics.Stopwatch.StartNew();
        private double _rideLastWall;
        private int _rideLong;
        private long _ridePeakMb, _rideStartMb;
        private float _rideMemTimer;
        private bool _rideLastLoaded;
        private int _rideSlowLoading, _rideSlowIdle, _rideLoadingFrames;

        private float[] RideArg()
        {
            foreach (string a in AutoTest.Arguments)
            {
                if (a.StartsWith("ride:"))
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    return System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(a.Substring(5).Split(','), v => float.Parse(v, inv)));
                }
            }
            return null;
        }

        private static string CategoryList()
        {
            var lines = new List<string>();
            for (int c = 0; c < 256; c++)
            {
                int m = Utilities.GetMemoryUsageOfCategory(c);
                if (m != 0) lines.Add($"{c} {m}");
            }
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>The engine's own memory statistics (by category) -> native_memory_&lt;tag&gt;.txt in the module folder.</summary>
        private int _rideLaps;
        private readonly Queue<float> _rideWindow = new Queue<float>();
        private int _rideOffNavmesh;
        private int _rideSpikes, _rideSpikesGc, _rideSpikesLoading, _rideLastGc;
        private readonly SortedDictionary<int, (int N, float Sum, int Slow)> _rideBins = new SortedDictionary<int, (int, float, int)>();

        [System.Runtime.InteropServices.DllImport("kernel32")]
        private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation info, UIntPtr length);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public UIntPtr RegionSize;
            public uint State, Protect, Type;
        }

        /// <summary>The process's committed private memory by allocation (VirtualAlloc reservation): one line per
        /// allocation base with its committed bytes -- diffing two dumps shows which allocations grew or appeared.</summary>
        private static string PrivateMap()
        {
            var byBase = new Dictionary<long, long>();
            long addr = 0x10000;
            while (addr < 0x7FFFFFFF0000L)
            {
                if (VirtualQuery(new IntPtr(addr), out MemoryBasicInformation mbi, (UIntPtr)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MemoryBasicInformation))) == UIntPtr.Zero) break;
                long size = (long)mbi.RegionSize.ToUInt64();
                if (mbi.State == 0x1000 && mbi.Type == 0x20000)   // MEM_COMMIT, MEM_PRIVATE
                {
                    long b0 = mbi.AllocationBase.ToInt64();
                    byBase[b0] = (byBase.TryGetValue(b0, out long c) ? c : 0) + size;
                }
                addr = mbi.BaseAddress.ToInt64() + size;
            }
            var sb = new System.Text.StringBuilder();
            foreach (var kv in byBase) sb.AppendLine($"{kv.Key:X} {kv.Value}");
            return sb.ToString();
        }

        private void DumpNativeMemory(string tag)
        {
            try
            {
                File.WriteAllText(Path.Combine(WorldData.Root, $"private_map_{tag}.txt"), PrivateMap());
                AllocTrace.Dump(tag);
                File.WriteAllText(Path.Combine(WorldData.Root, $"native_memory_{tag}.txt"),
                    $"private {PrivateMb()} MB{Environment.NewLine}--- native ---{Environment.NewLine}{Utilities.GetNativeMemoryStatistics()}{Environment.NewLine}--- application ---{Environment.NewLine}{Utilities.GetApplicationMemoryStatistics()}{Environment.NewLine}" +
                    $"gpu {Utilities.GetGPUMemoryMB()} MB, vertex buffer chunks {Utilities.GetVertexBufferChunkSystemMemoryUsage()}{Environment.NewLine}--- categories ---{Environment.NewLine}" +
                    CategoryList() + Environment.NewLine);
            }
            catch (Exception e)
            {
                Record($"memory dump {tag} failed: {e.Message}");
            }
        }

        private void RideStep(Agent agent, float dt)
        {
            float x0 = _ride[0], y0 = _ride[1], x1 = _ride[2], y1 = _ride[3], speed = _ride[4];
            float len = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            if (_rideDist == 0f)
            {
                _rideStartMb = PrivateMb();
                Record($"ride start: root entities {Mission.Scene.RootEntityCount}");
                var agentInfo = new System.Text.StringBuilder($"ride agents: {Mission.Agents.Count}:");
                foreach (Agent a in Mission.Agents)
                {
                    if (agentInfo.Length > 1500) break;
                    agentInfo.Append($" [{a.Name}{(a == agent ? " (rider)" : "")}{(a.IsMount ? " mount" : "")} at {a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F0} face {a.GetCurrentNavigationFaceId()} team {a.Team?.Side}]");
                }
                Record(agentInfo.ToString());
                agent.SetMortalityState(Agent.MortalityState.Invulnerable);   // deep fjords / falls must not end the ride
                DumpNativeMemory("ride_start");
                Record($"ride: {len:F0} m from ({x0:F0},{y0:F0}) to ({x1:F0},{y1:F0}) at {speed:F0} m/s; private {_rideStartMb} MB");
            }
            else
            {
                // Frame times by the wall clock: the engine's dt is clamped (66.7 ms), so a freeze of seconds showed as
                // one ordinary slow frame.
                double nowWall = _rideWall.Elapsed.TotalSeconds;
                float real = _rideLastWall > 0 ? (float)(nowWall - _rideLastWall) : dt;
                _rideLastWall = nowWall;
                if (real > 0.25f)
                {
                    _rideLong++;
                    Record($"ride: LONG FRAME {real * 1000f:F0} ms at {_rideDist:F0} m (engine dt {dt * 1000f:F0} ms){(_rideLastLoaded ? ", after streaming work" : "")}");
                }
                _rideFrames.Add(real);
                // Spike = frame over 33 ms and over twice the median of the previous 60 (a hitch, not a slow area);
                // per 250 m of route: frames, mean, slow frames, spikes; GCs during spikes.
                float ms = real * 1000f;
                if (_rideWindow.Count >= 60)
                {
                    var w = new List<float>(_rideWindow);
                    w.Sort();
                    float med = w[w.Count / 2];
                    if (ms > 33f && ms > 2f * med)
                    {
                        _rideSpikes++;
                        int gc = GC.CollectionCount(0) + GC.CollectionCount(1) * 100 + GC.CollectionCount(2) * 10000;
                        if (gc != _rideLastGc) _rideSpikesGc++;
                        if (_rideLastLoaded) _rideSpikesLoading++;
                    }
                    _rideWindow.Dequeue();
                }
                _rideWindow.Enqueue(ms);
                _rideLastGc = GC.CollectionCount(0) + GC.CollectionCount(1) * 100 + GC.CollectionCount(2) * 10000;
                int bin = (int)(_rideDist / 250f) + (_rideLaps * 1000);
                _rideBins.TryGetValue(bin, out var bs);
                _rideBins[bin] = (bs.N + 1, bs.Sum + ms, bs.Slow + (ms > 50f ? 1 : 0));
                bool loading = Mission.GetMissionBehavior<NativeSettlementLoader>()?.StreamedThisFrame == true;
                if (ms > 50f) { if (_rideLastLoaded) _rideSlowLoading++; else _rideSlowIdle++; }
                if (_rideLastLoaded) _rideLoadingFrames++;
                _rideLastLoaded = loading;   // work done in tick N shows up in frame N+1's dt
            }
            if ((_rideMemTimer -= dt) <= 0f)
            {
                _rideMemTimer = 5f;
                _ridePeakMb = Math.Max(_ridePeakMb, PrivateMb());
            }
            _rideDist += Math.Max(dt, 0.001f) * speed;
            float f = Math.Min(1f, _rideDist / len);
            var at = new Vec2(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f);
            // Only onto the navmesh, as a real rider moves: an agent off every navmesh face makes the engine search all
            // faces of the world for the nearest one each frame (0x4041c0, ~50 ms here). Off-navmesh stretches of the
            // line (water, walled-off ground) are skipped: the rider waits at its last point on the navmesh.
            var target = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, false) + 0.2f);
            var face = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref face, target, false);
            if (face.IsValid()) agent.TeleportToPosition(target);
            else _rideOffNavmesh++;
            agent.LookDirection = new Vec3((x1 - x0) / len, (y1 - y0) / len, 0f);
            if (f >= 1f && _ride.Length > 5 && _ride[5] > 1f)
            {
                // More laps: turn round (x0,y0 <-> x1,y1), memory after each lap (settlements behind are unloading).
                _ride[5] -= 1f;
                _ride = new[] { x1, y1, x0, y0, speed, _ride[5] };
                _rideDist = 0.001f;
                GC.Collect();
                DumpNativeMemory($"ride_lap{_rideLaps++}");
                Record($"ride lap done: private {PrivateMb()} MB, working set {System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 >> 20} MB, root entities {Mission.Scene.RootEntityCount}; {_ride[5]:F0} laps to go");
                return;
            }
            if (f >= 1f)
            {
                var sorted = new List<float>(_rideFrames);
                sorted.Sort();
                float Pct(double q) => sorted.Count == 0 ? 0f : sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))] * 1000f;
                int Over(float ms) => sorted.FindAll(v => v * 1000f > ms).Count;
                float sum = 0f;
                foreach (float v in sorted) sum += v;
                NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                Record($"ride done: {sorted.Count} frames, avg {1000f * sum / Math.Max(1, sorted.Count):F1} ms, median {Pct(0.5):F1}, p99 {Pct(0.99):F1}, p99.9 {Pct(0.999):F1}, max {Pct(1.0):F1} ms; " +
                       $"frames over 33 ms {Over(33f)}, over 50 ms {Over(50f)}, over 100 ms {Over(100f)}");
                Record($"ride stutter attribution: {_rideLoadingFrames} frames after streaming work, {_rideSlowLoading} of them over 50 ms; " +
                       $"{sorted.Count - _rideLoadingFrames} other frames, {_rideSlowIdle} of them over 50 ms");
                Record($"ride: {_rideOffNavmesh} frames with the line off the navmesh (rider held at its last navmesh point)");
                Record($"ride spikes (over 33 ms and twice the median of the last 60 frames): {_rideSpikes}, {_rideSpikesLoading} after streaming work, {_rideSpikesGc} with a GC; frames over 250 ms (wall clock): {_rideLong}");
                var sbBins = new System.Text.StringBuilder("ride frame time per 250 m (lap.km: mean ms / frames over 50 ms):");
                foreach (var kv in _rideBins) sbBins.Append($" {kv.Key / 1000}.{kv.Key % 1000 * 0.25f:F2}:{kv.Value.Sum / Math.Max(1, kv.Value.N):F0}/{kv.Value.Slow}");
                Record(sbBins.ToString());
                Record($"ride memory: start {_rideStartMb} MB, peak {Math.Max(_ridePeakMb, PrivateMb())} MB, end {PrivateMb()} MB; " +
                       $"streamed pieces loaded {loader?.PiecesLoaded}, worst piece {loader?.WorstPieceMs} ms");
                DumpNativeMemory("ride_end");
                long before = PrivateMb();
                Utilities.ClearOldResourcesAndObjects();
                GC.Collect();
                Record($"ride: ClearOldResourcesAndObjects {before} -> {PrivateMb()} MB private");
                DumpNativeMemory("ride_after_clear");
                _ride = null;
                _phase = 99;
            }
        }

        // "chunks:<id>:<n>": the settlement split into n scene files (cwe_s_<id>_00..), one loaded per frame.
        private readonly Queue<(string Id, int K)> _chunkQueue = new Queue<(string, int)>();
        private readonly List<GameEntity> _chunkCopies = new List<GameEntity>();
        private readonly List<string> _chunkTimes = new List<string>();
        private System.Diagnostics.Stopwatch _chunkClock;
        private float _chunkCompareWait = 5f, _chunkMaxDt;
        private string _chunkId;
        private long _chunkMaxMs, _chunkSumMs;

        // Chunk loader, main thread: one temporary scene for all chunks; each chunk file is read into it (its group
        // named cwe_chunk_<id>_<k>), copied into the world, then just that group is removed from the temporary scene.
        private Scene _chunkTemp;

        private void LoadNextChunk(float dt)
        {
            if (_chunkCopies.Count > 0) _chunkMaxDt = Math.Max(_chunkMaxDt, dt);   // frame time while loading
            (string id, int k) = _chunkQueue.Dequeue();
            _chunkId = id;
            var w = System.Diagnostics.Stopwatch.StartNew();
            if (_chunkTemp == null) _chunkTemp = Scene.CreateNewScene(true, false, DecalAtlasGroup.All, "cwe_chunk_temp");
            long s0 = w.ElapsedMilliseconds;
            var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };   // lean: entities only
            _chunkTemp.Read($"cwe_s_{id}_{k:0000}", ref init);
            long r = w.ElapsedMilliseconds - s0;
            GameEntity src = _chunkTemp.FindEntityWithName($"cwe_chunk_{id}_{k:0000}");
            if (src != null)
            {
                GameEntity copy = GameEntity.CopyFrom(Mission.Scene, src, true, true);
                copy.SetGlobalFrame(src.GetGlobalFrame());
                _chunkCopies.Add(copy);
            }
            long c = w.ElapsedMilliseconds - s0 - r;
            src?.Remove(0);
            long total = w.ElapsedMilliseconds;
            _chunkMaxMs = Math.Max(_chunkMaxMs, total);
            _chunkSumMs += total;
            if (_chunkTimes.Count < 6) _chunkTimes.Add($"{s0}+{r}+{c}+{total - s0 - r - c}");
            if (_chunkQueue.Count == 0)
            {
                Record($"chunks {id}: {_chunkCopies.Count} loaded over {_chunkClock.ElapsedMilliseconds} ms; per chunk avg {_chunkSumMs / Math.Max(1, _chunkCopies.Count)} ms, " +
                       $"max {_chunkMaxMs} ms (create+read+copy+remove: {string.Join(", ", _chunkTimes)}); worst frame while loading {_chunkMaxDt * 1000f:F0} ms");
            }
        }

        // "lib:<id>:<n>": the settlement's own scene file read once into a library scene (no physics, never drawn) --
        // in the real loader during the loading screen -- then copied into the world n top-level pieces per frame.
        private Scene _lib;
        private readonly Queue<GameEntity> _libQueue = new Queue<GameEntity>();
        private int _libPerFrame, _libCopied;
        private long _libSumMs, _libMaxMs;
        private float _libMaxDt;
        private System.Diagnostics.Stopwatch _libClock;

        private static long PrivateMb()
        {
            using (var proc = System.Diagnostics.Process.GetCurrentProcess()) return proc.PrivateMemorySize64 >> 20;
        }

        private void LibraryLoad(string id, int perFrame)
        {
            try
            {
                GC.Collect();
                long m0 = PrivateMb();
                var w = System.Diagnostics.Stopwatch.StartNew();
                _lib = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_library");
                long m1 = PrivateMb();
                var init = new SceneInitializationData(true);
                _lib.Read("cwe_s_" + id, ref init);
                long tRead = w.ElapsedMilliseconds;
                long m2 = PrivateMb();
                GameEntity root = _lib.FindEntityWithName("cwe_set_" + id);
                foreach (GameEntity c in root.GetChildren()) _libQueue.Enqueue(c);
                _chunkId = id;
                _libPerFrame = perFrame;
                _libClock = System.Diagnostics.Stopwatch.StartNew();
                _libRoot = root;
                Record($"library {id}: empty library scene {m1 - m0} MB; read {tRead} ms adds {m2 - m1} MB private; {_libQueue.Count} top-level pieces to copy, {perFrame} per frame");
            }
            catch (Exception e)
            {
                Record($"library {id} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private GameEntity _libRoot;

        private void LibraryCopyStep(float dt)
        {
            if (_libCopied > 0) _libMaxDt = Math.Max(_libMaxDt, dt);
            var w = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < _libPerFrame && _libQueue.Count > 0; i++)
            {
                GameEntity src = _libQueue.Dequeue();
                GameEntity copy = GameEntity.CopyFrom(Mission.Scene, src, true, true);
                copy.SetGlobalFrame(src.GetGlobalFrame());
                _chunkCopies.Add(copy);
                _libCopied++;
            }
            long ms = w.ElapsedMilliseconds;
            _libSumMs += ms;
            _libMaxMs = Math.Max(_libMaxMs, ms);
            if (_libQueue.Count == 0)
            {
                Record($"library {_chunkId}: {_libCopied} pieces copied over {_libClock.ElapsedMilliseconds} ms; per frame avg {(double)_libSumMs / Math.Max(1, (_libCopied + _libPerFrame - 1) / _libPerFrame):F1} ms, " +
                       $"max {_libMaxMs} ms; worst frame while copying {_libMaxDt * 1000f:F0} ms; private now {PrivateMb()} MB");
            }
        }

        private void CompareChunks()
        {
            GameEntity baked = Mission.Scene.FindEntityWithName("cwe_set_" + _chunkId);
            var a = Signature(baked);
            var counts = new Dictionary<string, int>();
            int total = 0;
            foreach (GameEntity c in _chunkCopies)
            {
                var sig = Signature(c);
                if (_libCopied > 0) sig.Add(Describe(c));       // library copies are the pieces themselves
                foreach (string k in sig) { counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1; total++; }
            }
            int same = 0;
            foreach (string k in a)
            {
                if (counts.TryGetValue(k, out int n) && n > 0) { counts[k] = n - 1; same++; }
            }
            Record($"chunks {_chunkId}: baked {a.Count} entities, chunks {total}; {same} identical (mesh + position to 5 cm)");
            _chunkCopies.Clear();
        }

        private void CompareCopy()
        {
            string id = _copyPair.Id; GameEntity baked = _copyPair.Baked, copy = _copyPair.Copy;
            Record($"copy {id}: 5 s later private {PrivateMb()} MB");
            _copyPair = default;
            try
            {
                var a = Signature(baked);
                var b = Signature(copy);
                int same = 0;
                var missing = new List<string>();
                var counts = new Dictionary<string, int>();
                foreach (string k in b) counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1;
                foreach (string k in a)
                {
                    if (counts.TryGetValue(k, out int n) && n > 0) { counts[k] = n - 1; same++; }
                    else if (missing.Count < 8) missing.Add(k);
                }
                Record($"copy {id}: baked {a.Count} entities, copy {b.Count}; " +
                       $"{same} identical (mesh + position to 5 cm); first differences: {string.Join(" | ", missing)}; " +
                       $"root baked {baked?.GlobalPosition} copy {copy?.GlobalPosition}; copy sample: {string.Join(" | ", b.GetRange(0, Math.Min(4, b.Count)))}");
                baked?.SetVisibilityExcludeParents(false);
                copy?.SetVisibilityExcludeParents(true);
            }
            catch (Exception e)
            {
                Record($"copy {id} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static string Describe(GameEntity e)
        {
            var meshes = new List<string>();
            for (int i = 0; i < e.MultiMeshComponentCount; i++) meshes.Add(e.GetMetaMesh(i)?.GetName() ?? "?");
            meshes.Sort();
            Vec3 p = e.GlobalPosition;
            return $"{string.Join("+", meshes)}@{Math.Round(p.x * 20) / 20:F2},{Math.Round(p.y * 20) / 20:F2},{Math.Round(p.z * 20) / 20:F2}";
        }

        /// <summary>Every entity under root as "meshes@x,y,z" (global position rounded to 5 cm).</summary>
        private static List<string> Signature(GameEntity root)
        {
            var list = new List<string>();
            if (root == null) return list;
            var stack = new Stack<GameEntity>();
            foreach (GameEntity c in root.GetChildren()) stack.Push(c);
            while (stack.Count > 0)
            {
                GameEntity e = stack.Pop();
                list.Add(Describe(e));
                foreach (GameEntity c in e.GetChildren()) stack.Push(c);
            }
            return list;
        }

        /// <summary>Where the engine functions behind managed scripting-interface delegates live: RVA inside
        /// TaleWorlds.Native.dll (for reading their code offline).</summary>
        internal static string NativeRvas(string typeName, params string[] fields)
        {
            var parts = new List<string>();
            try
            {
                Type t = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    t = asm.GetType(typeName);
                    if (t != null) break;
                }
                long native = 0;
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                {
                    if (string.Equals(m.ModuleName, "TaleWorlds.Native.dll", StringComparison.OrdinalIgnoreCase)) native = m.BaseAddress.ToInt64();
                }
                foreach (string f in fields)
                {
                    var d = t?.GetField(f, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(null) as Delegate;
                    if (d == null) { parts.Add(f + "=?"); continue; }
                    long p = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(d).ToInt64();
                    parts.Add($"{f}={(p - native):X}");
                }
            }
            catch (Exception e)
            {
                parts.Add("failed: " + e.Message);
            }
            return string.Join(" ", parts);
        }

        /// <summary>The native scene's physics world box (TaleWorlds.Native 0x6ac88eb2: scene+0x994d8 min, +0x994e0 max,
        /// set at load by 0x1aa010 from scene+0x71c / min(scene+0x72c, [scene+0x994f0]+0x20)), plus those sources.</summary>
        private static string PhysicsBounds(Scene scene)
        {
            try
            {
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object ptr = null;
                for (Type ty = typeof(Scene); ty != null && ptr == null; ty = ty.BaseType)
                {
                    ptr = ty.GetProperty("Pointer", all)?.GetValue(scene) ?? ty.GetField("Pointer", all)?.GetValue(scene);
                }
                long p = (long)(ulong)(UIntPtr)ptr;
                float F(long a) => BitConverter.ToSingle(BitConverter.GetBytes(System.Runtime.InteropServices.Marshal.ReadInt32(new IntPtr(a))), 0);
                string V(long a, int n) => string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, n), i => F(a + 4 * i).ToString("F1")));
                long t = System.Runtime.InteropServices.Marshal.ReadInt64(new IntPtr(p + 0x994f0));
                return $"physics world: min ({V(p + 0x994d8, 2)}) max ({V(p + 0x994e0, 2)}) | +0x71c ({V(p + 0x71c, 6)}) +0x72c ({V(p + 0x72c, 2)}) | " +
                       $"[+0x994f0]={t:X}" + (t != 0 ? $" +0x10 ({V(t + 0x10, 4)}) +0x20 ({V(t + 0x20, 4)})" : "");
            }
            catch (Exception e)
            {
                return "physics world: read failed: " + e.Message;
            }
        }

        private void Shot(string name)
        {
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, name + ".png"));
            }
            catch (Exception e)
            {
                Record("screenshot failed: " + e.Message);
            }
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch
            {
            }
        }
    }
}
