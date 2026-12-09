using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BinaryWriter = System.IO.BinaryWriter;
using Path = System.IO.Path;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Phase 0 stream proof: builds terrain cells (render mesh + triangle collision) in a ring around the
    /// player at runtime and unloads cells left behind. F10 toggles streaming in any mission.
    /// </summary>
    public class CellStreamer : MissionBehavior
    {
        private float CellSize = 128f;
        private int Res = 32;                       // quads per cell side -> 4 m quads
        private const int LoadRadius = 2;           // 5x5 cells live = 640 m view of streamed ground
        private const int UnloadRadius = LoadRadius + 1;
        private const float FlattenRadius = 60f;    // keep ground at player height around the start point

        private sealed class Cell
        {
            public GameEntity Entity;
            public bool HasCollision;
            public int NavGroupId = -1;
            public int NavRingGroupId = -1;
            public float[] Heights;     // (Res+1)^2 scene-space ground heights, row-major
            public GameEntity NavEntity;  // carries the connected navmesh faces in world mode
            public NavPool.Tile PoolTile;
            public List<GameEntity> Props;
        }

        private readonly Dictionary<long, Cell> _cells = new Dictionary<long, Cell>();
        private bool _active;
        private Vec2 _origin;
        private float _baseZ;
        private float _originNoise;
        private WorldData _world;                   // built Calradia cells, or null for procedural ground
        private Vec2 _worldOffset;                  // scene position = world position + offset
        private float _worldZOffset;
        private Material _material;
        private PhysicsMaterial _physicsMaterial;
        private float _statusTimer;
        private double _lastBuildMs;
        private int _built, _unloaded, _collisionFailures, _stitches, _propsSpawned, _propsLive, _propFailures;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        // Read by AutoTestMission.
        public bool IsActive => _active;
        public int CellCount => _cells.Count;
        public int Built => _built;
        public int Unloaded => _unloaded;
        public int CollisionFailures => _collisionFailures;
        public int Stitches => _stitches;
        public int PropsSpawned => _propsSpawned;
        public int PropsLive => _propsLive;
        public int PropFailures => _propFailures;
        public double LastBuildMs => _lastBuildMs;
        public string LastPhases { get; private set; } = "";
        public void StartStreaming(float liftZ = 0f) { if (!_active) Start(liftZ); }

        /// <summary>World-space point (metres) to put under the player when streaming starts; null = map centre.</summary>
        public Vec2? StartWorldPoint { get; set; }

        /// <summary>Scene position of a world-space point (valid after streaming has started).</summary>
        public Vec2 WorldToScene(Vec2 world) => world + _worldOffset;

        public sealed class SettlementInfo
        {
            public string Id, Name, Kind, Scene, NavPrefab;
            public Vec2 World, Gate;
            public float Radius, RotationDeg;
            public GameEntity NavEntity;
            public int NavGroupId = -1;
            public int NavRingGroupId = -1;
            public string[] NavTiles = new string[0];
            public int NavTilesLoaded;
            public List<GameEntity> NavTileEntities = new List<GameEntity>();
            public List<int> NavTileGroups = new List<int>();
        }

        private List<SettlementInfo> _settlements = new List<SettlementInfo>();
        public IReadOnlyList<SettlementInfo> Settlements => _settlements;

        public static List<SettlementInfo> LoadSettlements()
        {
            var list = new List<SettlementInfo>();
            string path = Path.Combine(WorldData.Root, "settlements.tsv");
            if (!File.Exists(path))
            {
                return list;
            }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string[] lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                string[] f = lines[i].Split('\t');
                if (f.Length < 9) continue;
                list.Add(new SettlementInfo
                {
                    Id = f[0], Name = f[1], Kind = f[2], Scene = f[3],
                    World = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)),
                    Radius = float.Parse(f[6], inv), RotationDeg = float.Parse(f[7], inv), NavPrefab = f[8],
                    Gate = f.Length > 11 ? new Vec2(float.Parse(f[10], inv), float.Parse(f[11], inv)) : new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)),
                    NavTiles = f.Length > 12 && f[12].Length > 0 ? f[12].Split(';') : new string[0]
                });
            }
            return list;
        }

        /// <summary>
        /// Imports a split navmesh prefab (group 1 = interior, group 2 = outer ring) and attaches it to a new entity at
        /// <paramref name="frame"/>: the interior unconnected (no edge search), only the ring connected. Connecting a
        /// whole 75k-face town navmesh froze the game for minutes; the ring is a few hundred faces.
        /// </summary>
        private GameEntity AttachSplitNavMesh(string prefab, int idStart, MatrixFrame frame, out double ms)
        {
            var sw = Stopwatch.StartNew();
            if (_navTimingLogs < 3) Log.Info($"navmesh {prefab}: importing");
            Mission.Scene.ImportNavigationMeshPrefab(prefab, idStart);
            double importMs = sw.Elapsed.TotalMilliseconds;
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            e.SetFrame(ref frame);
            e.AttachNavigationMeshFaces(idStart + 1, isConnected: false);
            double interiorMs = sw.Elapsed.TotalMilliseconds - importMs;
            if (Mission.Scene.IsAnyFaceWithId(idStart + 2))
            {
                e.AttachNavigationMeshFaces(idStart + 2, isConnected: true);
            }
            ms = sw.Elapsed.TotalMilliseconds;
            if (_navTimingLogs++ < 6 || ms > 200)
            {
                Log.Info($"navmesh {prefab}: import {importMs:F1}ms, interior attach {interiorMs:F1}ms, ring attach {ms - importMs - interiorMs:F1}ms");
            }
            return e;
        }

        private int _navTimingLogs;
        private NavPool _navPool;

        /// <summary>Recycle a fixed set of navmesh tiles instead of importing one per cell (keeps navmesh cost flat).</summary>
        public bool UseNavPool { get; set; }
        public string NavPoolStats => _navPool == null ? "off" : $"created={_navPool.Created} reused={_navPool.Reused} lastAcquire={_navPool.LastAcquireMs:F1}ms";

        /// <summary>Per-quad walkability: the builder's mask (cells/w_cx_cy.bin: water/settlement) and a slope limit.</summary>
        private bool[] WalkableQuads(int cx, int cy, Vec3[] local)
        {
            var walk = new bool[Res * Res];
            string path = Path.Combine(WorldData.Root, "cells", $"w_{cx}_{cy}.bin");
            byte[] mask = File.Exists(path) ? File.ReadAllBytes(path) : null;
            int n = Res + 1;
            float maxRise = (float)Math.Tan(40.0 * Math.PI / 180.0) * (CellSize / Res) * 1.42f;
            for (int j = 0; j < Res; j++)
            {
                for (int i = 0; i < Res; i++)
                {
                    float h0 = local[j * n + i].z, h1 = local[j * n + i + 1].z, h2 = local[(j + 1) * n + i + 1].z, h3 = local[(j + 1) * n + i].z;
                    float rise = Math.Max(Math.Max(h0, h1), Math.Max(h2, h3)) - Math.Min(Math.Min(h0, h1), Math.Min(h2, h3));
                    walk[j * Res + i] = rise <= maxRise && (mask == null || mask[j * Res + i] != 0);
                }
            }
            return walk;
        }
        private double _lastNavMs;
        public double LastNavMs => _lastNavMs;

        /// <summary>Loads a settlement's authored navmesh once the player is within 500 m of its footprint (one per call).</summary>
        private void LoadNearbySettlementNavMeshes(Vec2 playerWorld)
        {
            foreach (SettlementInfo s in _settlements)
            {
                if (s.NavTilesLoaded >= s.NavTiles.Length || (s.World - playerWorld).Length > s.Radius + 500f)
                {
                    continue;
                }
                // One tile per frame: each is a few thousand faces at most.
                string prefab = s.NavPrefab + "_" + s.NavTiles[s.NavTilesLoaded];
                int idStart = Mission.GetNextDynamicNavMeshIdStart();
                MatrixFrame frame = MatrixFrame.Identity;
                frame.origin = new Vec3(s.World.x + _worldOffset.x, s.World.y + _worldOffset.y, _worldZOffset);
                GameEntity e = AttachSplitNavMesh(prefab, idStart, frame, out double ms);
                s.NavTileEntities.Add(e);
                if (Mission.Scene.IsAnyFaceWithId(idStart + 1)) s.NavTileGroups.Add(idStart + 1);
                if (Mission.Scene.IsAnyFaceWithId(idStart + 2)) s.NavTileGroups.Add(idStart + 2);
                s.NavTilesLoaded++;
                if (s.NavTilesLoaded == s.NavTiles.Length)
                {
                    s.NavEntity = e;
                    s.NavGroupId = s.NavTileGroups.Count > 0 ? s.NavTileGroups[0] : -1;
                    Log.Info($"settlement {s.Id} navmesh complete: {s.NavTiles.Length} tiles, navFaces now {Mission.Scene.GetNavMeshFaceCount()}");
                }
                return;
            }
        }

        /// <summary>
        /// Experiment A: drop every navmesh face in the scene (including faces left behind by unloaded cells) and
        /// re-import only the live cells. Returns a report line.
        /// </summary>
        public string RebaseNavMesh()
        {
            var sw = Stopwatch.StartNew();
            int before = Mission.Scene.GetNavMeshFaceCount();
            Mission.Scene.ClearNavMesh();
            double clearMs = sw.Elapsed.TotalMilliseconds;
            int afterClear = Mission.Scene.GetNavMeshFaceCount();
            int reimported = 0;
            foreach (KeyValuePair<long, Cell> kv in _cells)
            {
                Cell c = kv.Value;
                if (c.NavEntity == null)
                {
                    continue;
                }
                int cx = (int)(kv.Key >> 32), cy = (int)(kv.Key & 0xFFFFFFFF);
                MatrixFrame frame = c.NavEntity.GetFrame();
                c.NavEntity.Remove(0);
                int idStart = Mission.GetNextDynamicNavMeshIdStart();
                c.NavEntity = AttachSplitNavMesh(WorldData.NavTileName(cx, cy), idStart, frame, out _);
                c.NavGroupId = Mission.Scene.IsAnyFaceWithId(idStart + 1) ? idStart + 1 : -1;
                c.NavRingGroupId = idStart + 2;
                reimported++;
            }
            return $"rebase: faces {before} -> {afterClear} after clear ({clearMs:F0}ms) -> {Mission.Scene.GetNavMeshFaceCount()} after re-importing {reimported} live cells, total {sw.Elapsed.TotalMilliseconds:F0}ms";
        }

        /// <summary>Experiment B: move a live cell's attached navmesh entity elsewhere and update it; reports face count and whether it is found at the new spot.</summary>
        public string RecycleProbe(Vec2 targetScenePos)
        {
            foreach (Cell c in _cells.Values)
            {
                if (c.NavEntity == null || c.NavGroupId < 0)
                {
                    continue;
                }
                int before = Mission.Scene.GetNavMeshFaceCount();
                MatrixFrame f = c.NavEntity.GetFrame();
                Vec3 oldCentre = f.origin + new Vec3(CellSize / 2, CellSize / 2, 0f);
                f.origin = new Vec3(targetScenePos.x - CellSize / 2, targetScenePos.y - CellSize / 2, f.origin.z);
                var sw = Stopwatch.StartNew();
                c.NavEntity.SetFrame(ref f);
                c.NavEntity.UpdateAttachedNavigationMeshFaces();
                double ms = sw.Elapsed.TotalMilliseconds;
                Mission.Scene.GetNavigationMeshForPosition(new Vec3(targetScenePos.x, targetScenePos.y, f.origin.z + 300f), out int gNew, 1000f, false);
                Mission.Scene.GetNavigationMeshForPosition(oldCentre + new Vec3(0f, 0f, 300f), out int gOld, 1000f, false);
                return $"recycle: moved group {c.NavGroupId} in {ms:F1}ms, faces {before}->{Mission.Scene.GetNavMeshFaceCount()}, groupAtNewSpot={gNew} groupAtOldSpot={gOld}";
            }
            return "recycle: no live cell with navmesh";
        }

        /// <summary>True if a navmesh face group belongs to the live cell at this position (interior or ring).</summary>
        public bool CellOwnsGroup(Vec2 scenePos, int group)
        {
            int cx = (int)Math.Floor((scenePos.x - _worldOffset.x) / CellSize), cy = (int)Math.Floor((scenePos.y - _worldOffset.y) / CellSize);
            return group >= 0 && _cells.TryGetValue(Key(cx, cy), out Cell c) && (group == c.NavGroupId || group == c.NavRingGroupId);
        }
        public bool HasCell(Vec2 scenePos) => _cells.ContainsKey(Key((int)Math.Floor((scenePos.x - _worldOffset.x) / CellSize), (int)Math.Floor((scenePos.y - _worldOffset.y) / CellSize)));
        public void StopStreaming() => Stop();

        /// <summary>Ground height this streamer builds at a scene position (bilinear over the cell grid in world mode).</summary>
        public float ExpectedGroundZ(Vec2 scenePos)
        {
            if (_world == null)
            {
                return WorldHeight(scenePos.x, scenePos.y);
            }
            int cx = (int)Math.Floor((scenePos.x - _worldOffset.x) / CellSize), cy = (int)Math.Floor((scenePos.y - _worldOffset.y) / CellSize);
            float[] h;
            if (_cells.TryGetValue(Key(cx, cy), out Cell c))
            {
                h = c.Heights;
            }
            else
            {
                float[] raw = _world.ReadHeights(cx, cy);
                if (raw == null) return float.NaN;
                h = new float[raw.Length];
                for (int i = 0; i < raw.Length; i++) h[i] = raw[i] + _worldZOffset;
            }
            float q = CellSize / Res;
            float fx = (scenePos.x - _worldOffset.x - cx * CellSize) / q, fy = (scenePos.y - _worldOffset.y - cy * CellSize) / q;
            int ix = Math.Min((int)fx, Res - 1), iy = Math.Min((int)fy, Res - 1);
            float tx = fx - ix, ty = fy - iy;
            int n = Res + 1;
            float a = h[iy * n + ix], b = h[iy * n + ix + 1], c2 = h[(iy + 1) * n + ix], d = h[(iy + 1) * n + ix + 1];
            return (a + (b - a) * tx) * (1f - ty) + (c2 + (d - c2) * tx) * ty;
        }

        /// <summary>World-space cell boundary x nearest to a scene position (for seam tests).</summary>
        public float NearestCellEdgeX(float sceneX) => (float)Math.Round((sceneX - _worldOffset.x) / CellSize) * CellSize + _worldOffset.x;

        /// <summary>Navmesh face group of the live cell under a scene position, or -1.</summary>
        public int CellGroupAt(Vec2 scenePos)
        {
            int cx = (int)Math.Floor((scenePos.x - _worldOffset.x) / CellSize), cy = (int)Math.Floor((scenePos.y - _worldOffset.y) / CellSize);
            return _cells.TryGetValue(Key(cx, cy), out Cell c) ? c.NavGroupId : -1;
        }

        public override void OnMissionTick(float dt)
        {
            // Engine-test keys, never in the campaign's open world (cwe_*): there F10 is the siege toggle and starting
            // here laid 5x5 test terrain cells (collision, navmesh written to disk) over the real world; F11 imported a
            // 1024-face test navmesh tile at the player on every press.
            bool keys = !Gameplay.GameplayHost.IsOpenWorld(Mission);
            if (keys && Input.IsKeyPressed(InputKey.F10))
            {
                if (_active) Stop(); else Start();
            }
            if (keys && Input.IsKeyPressed(InputKey.F11))
            {
                NavMeshImportProbe();
            }
            if (!_active || Mission.MainAgent == null)
            {
                return;
            }

            Vec3 p = Mission.MainAgent.Position;
            if (_world != null && _settlements.Count > 0)
            {
                LoadNearbySettlementNavMeshes(p.AsVec2 - _worldOffset);
            }
            int pcx = (int)Math.Floor((p.x - _worldOffset.x) / CellSize), pcy = (int)Math.Floor((p.y - _worldOffset.y) / CellSize);

            // Build at most one cell per frame, nearest first, to avoid hitches.
            long best = 0;
            int bestDist = int.MaxValue;
            for (int dx = -LoadRadius; dx <= LoadRadius; dx++)
            {
                for (int dy = -LoadRadius; dy <= LoadRadius; dy++)
                {
                    long key = Key(pcx + dx, pcy + dy);
                    int d = dx * dx + dy * dy;
                    if (d < bestDist && !_cells.ContainsKey(key) && (_world == null || _world.Contains(pcx + dx, pcy + dy)))
                    {
                        bestDist = d;
                        best = key;
                    }
                }
            }
            if (bestDist != int.MaxValue)
            {
                BuildCell((int)(best >> 32), (int)(best & 0xFFFFFFFF));
            }

            List<long> drop = null;
            foreach (KeyValuePair<long, Cell> kv in _cells)
            {
                int cx = (int)(kv.Key >> 32), cy = (int)(kv.Key & 0xFFFFFFFF);
                if (Math.Abs(cx - pcx) > UnloadRadius || Math.Abs(cy - pcy) > UnloadRadius)
                {
                    (drop ??= new List<long>()).Add(kv.Key);
                }
            }
            if (drop != null)
            {
                foreach (long key in drop)
                {
                    RemoveCell(key);
                }
            }

            _statusTimer -= dt;
            if (_statusTimer <= 0f)
            {
                _statusTimer = 3f;
                Log.Info($"cells={_cells.Count} built={_built} unloaded={_unloaded} lastBuild={_lastBuildMs:F1}ms " +
                         $"collisionFail={_collisionFailures} pos=({p.x:F0},{p.y:F0},{p.z:F1}) distFromStart={(p.AsVec2 - _origin).Length:F0}m",
                    onScreen: true);
            }
        }

        protected override void OnEndMission()
        {
            Stop();
            base.OnEndMission();
        }

        private void Start(float liftZ = 0f)
        {
            Agent agent = Mission.MainAgent;
            if (agent == null)
            {
                Log.Info("F10: no main agent", onScreen: true);
                return;
            }
            _origin = agent.Position.AsVec2;
            _baseZ = agent.Position.z - 0.15f + liftZ;
            _originNoise = Noise.Height(_origin.x, _origin.y);
            _world = WorldData.TryLoad();
            _worldOffset = Vec2.Zero;
            _worldZOffset = 0f;
            if (_world != null)
            {
                CellSize = _world.CellSize;
                Res = _world.Res;
                // Start in the middle of Calradia unless a start point was requested: place that world point under the player.
                Vec2 startWorld = StartWorldPoint ?? new Vec2((_world.CellsX / 2 + 0.5f) * CellSize, (_world.CellsY / 2 + 0.5f) * CellSize);
                int scx = (int)(startWorld.x / CellSize), scy = (int)(startWorld.y / CellSize);
                float[] h = _world.ReadHeights(scx, scy);
                _worldOffset = _origin - startWorld;
                float q0 = CellSize / Res;
                int ix = Math.Min(Res, (int)Math.Round((startWorld.x - scx * CellSize) / q0)), iy = Math.Min(Res, (int)Math.Round((startWorld.y - scy * CellSize) / q0));
                _worldZOffset = _baseZ - (h != null ? h[iy * (Res + 1) + ix] : 0f);
                _settlements = LoadSettlements();
                Log.Info($"world mode: {_world.CellsX}x{_world.CellsY} cells of {CellSize}m (x{_world.Scale}), start cell {scx},{scy}", onScreen: true);
            }
            _material = ResolveGroundMaterial();
            _physicsMaterial = PhysicsMaterial.GetFromIndex(0);
            try
            {
                Mission.Boundaries.Clear();
            }
            catch (Exception e)
            {
                Log.Info("Boundaries.Clear failed: " + e.Message);
            }
            Mission.Scene.GetSceneLimits(out Vec3 min, out Vec3 max);
            Vec3 physMinMax = Vec3.Zero;
            Mission.Scene.GetPhysicsMinMax(ref physMinMax);
            Log.Info($"START origin=({_origin.x:F1},{_origin.y:F1}) baseZ={_baseZ:F1} sceneLimits=({min.x:F0},{min.y:F0})-({max.x:F0},{max.y:F0}) " +
                     $"physicsMinMax={physMinMax} material={(_material != null)} physMat={_physicsMaterial.Name}", onScreen: true);
            _active = true;
        }

        private void Stop()
        {
            foreach (long key in new List<long>(_cells.Keys))
            {
                RemoveCell(key);
            }
            if (_active)
            {
                Log.Info("STOP", onScreen: true);
            }
            _active = false;
        }

        /// <summary>
        /// A textured ground material for streamed terrain. Tries the game's ground materials (names mined from the
        /// asset packages); failing that, copies the default material and binds a ground texture as its diffuse map.
        /// </summary>
        private static Material ResolveGroundMaterial()
        {
            string[] materials = { "ground_grass_a", "ground_grass_b", "ground_forest", "ground_earth", "ground_soil_a", "ground_grass_stone_b" };
            foreach (string name in materials)
            {
                Material m = Material.GetFromResource(name);
                if (m != null)
                {
                    Log.Info("ground material: " + name);
                    return m;
                }
            }
            string[] textures = { "ground_grass_a_d", "ground_grass_b_d", "ground_forest_d", "ground_earth_d", "ground_soil_a_d", "mud_a_d", "ground_roads_a_d" };
            foreach (string name in textures)
            {
                Texture t = Texture.CheckAndGetFromResource(name);
                if (t != null)
                {
                    Material m = Material.GetDefaultMaterial().CreateCopy();
                    m.SetTexture(Material.MBTextureType.DiffuseMap, t);
                    Log.Info("ground material: default + texture " + name);
                    return m;
                }
            }
            Log.Info("ground material: none found, using default");
            return Material.GetDefaultMaterial();
        }

        private static long Key(int cx, int cy) => ((long)cx << 32) | (uint)cy;

        private float WorldHeight(float x, float y)
        {
            float h = Noise.Height(x, y) - _originNoise;
            float d = (new Vec2(x, y) - _origin).Length;
            float t = MathF.Clamp((d - FlattenRadius) / (FlattenRadius * 2f), 0f, 1f);
            return _baseZ + h * t * t * (3f - 2f * t);
        }

        private void BuildCell(int cx, int cy)
        {
            var sw = Stopwatch.StartNew();
            float ox = cx * CellSize + _worldOffset.x, oy = cy * CellSize + _worldOffset.y, q = CellSize / Res;
            int n = Res + 1;
            var local = new Vec3[n * n];
            float[] fileHeights = _world?.ReadHeights(cx, cy);
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    float z = fileHeights != null ? fileHeights[j * n + i] + _worldZOffset : WorldHeight(ox + i * q, oy + j * q);
                    local[j * n + i] = new Vec3(i * q, j * q, z);
                }
            }

            var indices = new int[Res * Res * 6];
            int k = 0;
            for (int j = 0; j < Res; j++)
            {
                for (int i = 0; i < Res; i++)
                {
                    int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                    indices[k++] = a; indices[k++] = b; indices[k++] = d;
                    indices[k++] = a; indices[k++] = d; indices[k++] = c;
                }
            }

            double tStart = sw.Elapsed.TotalMilliseconds;
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lockHandle = mesh.LockEditDataWrite();
            var corners = new int[n * n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    int idx = j * n + i;
                    float hl = local[j * n + Math.Max(i - 1, 0)].z, hr = local[j * n + Math.Min(i + 1, Res)].z;
                    float hd = local[Math.Max(j - 1, 0) * n + i].z, hu = local[Math.Min(j + 1, Res) * n + i].z;
                    Vec3 normal = new Vec3(hl - hr, hd - hu, 2f * q).NormalizedCopy();
                    float slope = 1f - normal.z;
                    uint color = slope > 0.25f ? 0xFF7A6E5Au : 0xFF4E7A35u; // rock vs grass tint
                    Vec2 uv = new Vec2((ox + local[idx].x) / 8f, (oy + local[idx].y) / 8f);
                    corners[idx] = mesh.AddFaceCorner(local[idx], normal, uv, color, lockHandle);
                }
            }
            for (int t = 0; t < indices.Length; t += 3)
            {
                mesh.AddFace(corners[indices[t]], corners[indices[t + 1]], corners[indices[t + 2]], lockHandle);
            }
            if (_material != null)
            {
                mesh.SetMaterial(_material);
            }
            mesh.ComputeTangents();
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lockHandle);

            double tMesh = sw.Elapsed.TotalMilliseconds;
            GameEntity entity = GameEntity.CreateEmpty(Mission.Scene, false);
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = new Vec3(ox, oy, 0f);
            entity.SetFrame(ref frame);
            entity.AddMesh(mesh);

            var heights = new float[local.Length];
            for (int i = 0; i < local.Length; i++) heights[i] = local[i].z;
            var cell = new Cell { Entity = entity, Heights = heights };
            GCHandle vh = GCHandle.Alloc(local, GCHandleType.Pinned);
            GCHandle ih = GCHandle.Alloc(indices, GCHandleType.Pinned);
            try
            {
                entity.ReplacePhysicsBodyWithQuadPhysicsBody(
                    (UIntPtr)(ulong)vh.AddrOfPinnedObject().ToInt64(), local.Length, _physicsMaterial,
                    BodyFlags.None, (UIntPtr)(ulong)ih.AddrOfPinnedObject().ToInt64(), indices.Length);
                cell.HasCollision = entity.HasPhysicsBody();
                if (!cell.HasCollision)
                {
                    _collisionFailures++;
                }
            }
            catch (Exception e)
            {
                _collisionFailures++;
                Log.Info($"collision build failed for cell {cx},{cy}: {e.Message}");
            }
            finally
            {
                vh.Free();
                ih.Free();
            }

            // Pre-built tiles store heights relative to the world base, so lift them like the render heights.
            MatrixFrame navFrame = frame;
            if (_world != null)
            {
                navFrame.origin.z += _worldZOffset;
            }
            double tCollision = sw.Elapsed.TotalMilliseconds;
            BuildCellNavMesh(cell, cx, cy, local, navFrame);
            double tNav = sw.Elapsed.TotalMilliseconds;
            if (_world != null)
            {
                SpawnProps(cell, cx, cy);
            }

            _cells[Key(cx, cy)] = cell;
            _built++;
            _lastBuildMs = sw.Elapsed.TotalMilliseconds;
            LastPhases = $"grid={tStart:F0} mesh={tMesh - tStart:F0} entity+collision={tCollision - tMesh:F0} nav={tNav - tCollision:F0} props={_lastBuildMs - tNav:F0}";
            if (_built <= 3)
            {
                Log.Info($"built cell {cx},{cy} in {_lastBuildMs:F1}ms verts={local.Length} tris={indices.Length / 3} collision={cell.HasCollision}");
            }
        }

        /// <summary>Generates this cell's NMG9 tile from the same height grid and imports it at the cell frame.</summary>
        private void BuildCellNavMesh(Cell cell, int cx, int cy, Vec3[] local, MatrixFrame frame)
        {
            Scene scene = Mission.Scene;
            try
            {
                int groupId;
                string name;
                if (_world != null)
                {
                    // Pre-built by tools/world/build_world.py with prefab-local group 1. Import it the way siege towers
                    // do: shift ids to a fresh dynamic range, then attach the faces to an entity at the cell frame as
                    // *connected*, which joins them to the navmesh around them.
                    name = WorldData.NavTileName(cx, cy);
                    if (!File.Exists(Path.Combine(WorldData.Root, "NavMeshPrefabs", name + ".bin")))
                    {
                        return; // open sea: no walkable ground in this cell
                    }
                    if (UseNavPool)
                    {
                        _navPool ??= new NavPool(Mission, Res, CellSize);
                        var navSw = Stopwatch.StartNew();
                        cell.PoolTile = _navPool.Acquire(frame, local, WalkableQuads(cx, cy, local));
                        _lastNavMs = navSw.Elapsed.TotalMilliseconds;
                        cell.NavEntity = null;
                        cell.NavGroupId = cell.PoolTile.Group;
                        cell.NavRingGroupId = cell.PoolTile.RingGroup;
                        return;
                    }
                    int idStart = Mission.GetNextDynamicNavMeshIdStart();
                    groupId = idStart + 1;
                    int beforeAttach = scene.GetNavMeshFaceCount();
                    MatrixFrame nf = frame;
                    cell.NavEntity = AttachSplitNavMesh(name, idStart, nf, out double ms);
                    _lastNavMs = ms;
                    if (scene.IsAnyFaceWithId(groupId))
                    {
                        cell.NavGroupId = groupId;
                        cell.NavRingGroupId = idStart + 2;
                    }
                    if (_built < 3 || cell.NavGroupId < 0)
                    {
                        Log.Info($"navmesh cell {cx},{cy} attached group={groupId}+ring faces {beforeAttach}->{scene.GetNavMeshFaceCount()} present={cell.NavGroupId >= 0} {ms:F1}ms");
                    }
                    return;
                }
                else
                {
                    groupId = Mission.GetNextDynamicNavMeshIdStart();
                    name = $"cwe_cell_{groupId}";
                    Directory.CreateDirectory(NavMeshWriter.PrefabDirectory);
                    File.WriteAllBytes(Path.Combine(NavMeshWriter.PrefabDirectory, name + ".bin"), NavMeshWriter.FromGrid(local, Res, groupId));
                }
                int before = scene.GetNavMeshFaceCount();
                scene.ImportNavigationMeshPrefabWithFrame(name, frame);
                int after = scene.GetNavMeshFaceCount();
                if (scene.IsAnyFaceWithId(groupId))
                {
                    cell.NavGroupId = groupId;
                    // Stitch to live neighbours along the shared edge, the way siege rams join bridge and ground.
                    foreach ((int nx, int ny) in new[] { (cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1) })
                    {
                        if (_cells.TryGetValue(Key(nx, ny), out Cell neighbour) && neighbour.NavGroupId >= 0)
                        {
                            scene.MergeFacesWithId(groupId, neighbour.NavGroupId, 0);
                            _stitches++;
                        }
                    }
                }
                if (_built < 3 || cell.NavGroupId < 0)
                {
                    Log.Info($"navmesh cell {cx},{cy} group={groupId} faces {before}->{after} present={cell.NavGroupId >= 0}");
                }
            }
            catch (Exception e)
            {
                Log.Info($"navmesh build failed for cell {cx},{cy}: {e.Message}");
            }
        }

        /// <summary>F11: import the pre-generated tools/navmesh tile at the player and report whether the engine took it.</summary>
        private void NavMeshImportProbe()
        {
            Agent agent = Mission.MainAgent;
            if (agent == null)
            {
                return;
            }
            Scene scene = Mission.Scene;
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = agent.Position + new Vec3(-64f, -64f, 0.3f);
            int before = scene.GetNavMeshFaceCount();
            try
            {
                scene.ImportNavigationMeshPrefabWithFrame("cwe_test_flat", frame);
            }
            catch (Exception e)
            {
                Log.Info("F11 import threw: " + e.Message, onScreen: true);
                return;
            }
            int after = scene.GetNavMeshFaceCount();
            Log.Info($"F11 import cwe_test_flat: faces {before}->{after} (+{after - before}, expected +1024) group2Present={scene.IsAnyFaceWithId(2)}", onScreen: true);
        }

        /// <summary>Spawns the battle-scene props build_stitched_world.py assigned to this cell (cells/p_cx_cy.tsv).</summary>
        private void SpawnProps(Cell cell, int cx, int cy)
        {
            string path = Path.Combine(WorldData.Root, "cells", $"p_{cx}_{cy}.tsv");
            if (!File.Exists(path))
            {
                return;
            }
            cell.Props = new List<GameEntity>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(path))
            {
                // kind, name, x, y, z, s(3), f(3), u(3), body
                string[] f = line.Split('\t');
                if (f.Length < 14)
                {
                    continue;
                }
                float F(int i) => float.Parse(f[i], inv);
                var rotation = new Mat3(new Vec3(F(5), F(6), F(7)), new Vec3(F(8), F(9), F(10)), new Vec3(F(11), F(12), F(13)));
                var frame = new MatrixFrame(rotation, new Vec3(F(2) + _worldOffset.x, F(3) + _worldOffset.y, F(4) + _worldZOffset));
                try
                {
                    GameEntity prop = f[0] == "mesh"
                        ? CreateMeshEntity(f[1], f.Length > 14 ? f[14] : "", frame)
                        : GameEntity.Instantiate(Mission.Scene, f[1], frame, false);
                    if (prop != null)
                    {
                        prop.CreateVariableRatePhysics(true);   // agents collide only with variable-rate bodies (NativeSettlementLoader.LoadPiece)
                        cell.Props.Add(prop);
                        _propsSpawned++;
                        _propsLive++;
                    }
                    else
                    {
                        _propFailures++;
                    }
                }
                catch (Exception e)
                {
                    if (_propFailures++ < 5)
                    {
                        Log.Info($"prop {f[1]} failed: {e.Message}");
                    }
                }
            }
        }

        /// <summary>A non-prefab scene entity (town walls, houses): its meta meshes by name plus its static collision body.</summary>
        private GameEntity CreateMeshEntity(string meshes, string body, MatrixFrame frame)
        {
            GameEntity entity = GameEntity.CreateEmpty(Mission.Scene, false);
            int added = 0;
            foreach (string name in meshes.Split(';'))
            {
                MetaMesh mm = MetaMesh.GetCopy(name, false, true);
                if (mm != null)
                {
                    entity.AddMultiMesh(mm);
                    added++;
                }
            }
            entity.SetFrame(ref frame);
            if (!string.IsNullOrEmpty(body))
            {
                PhysicsShape shape = PhysicsShape.GetFromResource(body, true);
                if (shape != null)
                {
                    entity.AddPhysics(1f, Vec3.Zero, shape, Vec3.Zero, Vec3.Zero, PhysicsMaterial.GetFromIndex(0), true, 0);
                    _meshBodies++;
                }
            }
            if (added == 0)
            {
                entity.Remove(0);
                return null;
            }
            return entity;
        }

        private int _meshBodies;
        public int MeshBodies => _meshBodies;

        private void RemoveCell(long key)
        {
            if (_cells.TryGetValue(key, out Cell cell))
            {
                try
                {
                    if (cell.NavGroupId >= 0)
                    {
                        int cx = (int)(key >> 32), cy = (int)(key & 0xFFFFFFFF);
                        foreach ((int nx, int ny) in new[] { (cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1) })
                        {
                            if (_cells.TryGetValue(Key(nx, ny), out Cell neighbour) && neighbour.NavGroupId >= 0)
                            {
                                Mission.Scene.SeparateFacesWithId(cell.NavGroupId, neighbour.NavGroupId);
                            }
                        }
                        Mission.Scene.SetAbilityOfFacesWithId(cell.NavGroupId, false);
                    }
                    if (cell.Props != null)
                    {
                        foreach (GameEntity prop in cell.Props)
                        {
                            prop.Remove(0);
                        }
                        _propsLive -= cell.Props.Count;
                    }
                    if (cell.PoolTile != null)
                    {
                        _navPool.Release(cell.PoolTile);
                        cell.PoolTile = null;
                        cell.NavGroupId = -1;
                    }
                    if (cell.NavEntity != null)
                    {
                        cell.NavEntity.DetachAllAttachedNavigationMeshFaces();
                        cell.NavEntity.Remove(0);
                    }
                    cell.Entity.Remove(0);
                }
                catch (Exception e)
                {
                    Log.Info("remove failed: " + e.Message);
                }
                _cells.Remove(key);
                _unloaded++;
            }
        }
    }
}
