using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// New assets without the editor (tools/design/NEW_ASSETS_PIPELINE.md): models made headless in Blender
    /// (tools/assets/blender_*.py) as RuntimeAssets/&lt;name&gt;.json -- triangles per native material, a collision hull --
    /// are built into meshes here at mission start (Mesh.CreateMesh + AddFaceCorner, as InteriorFloor does), textured
    /// with native materials by name, and given triangle-mesh collision (ReplacePhysicsBodyWithQuadPhysicsBody, then
    /// variable-rate physics: agents only collide with that). The world builder places them (--wilderness,
    /// --custom-assets; tools/world/wild_build.py): custom_assets_&lt;scene&gt;.tsv (asset, x, y, z, yaw degrees), and bakes
    /// fine navmesh round their footprints into the world navmesh, so agents path round them. (A runtime navmesh
    /// blocker, native MissionObject style, attached but did not change paths on the static world navmesh.)
    /// Extras, each an entity of its own removed with its placement: an asset's <c>moving</c> parts (another runtime
    /// asset hung on one of its anchors and turned about an axis: the windmill's sails; assets_moving_parts), and its
    /// effect anchors <c>fx_&lt;kind&gt;</c> (a native smoke or sound prefab: a chimney's smoke, a charcoal clamp's, the
    /// bees at the hives, a well; assets_effects).
    /// Where our pack (AssetPackages/pack0.tpac, the editor import of AssetSources/&lt;name&gt;/&lt;name&gt;.fbx) has the meta
    /// mesh &lt;name&gt;, that is placed instead of the JSON's meshes, and its body bo_&lt;name&gt; instead of the JSON's hull
    /// (assets_editor_meshes); the JSON still gives the footprint, the anchors, the moving parts and the effects.
    /// </summary>
    public class CustomAssets : MissionBehavior
    {
        private sealed class Asset
        {
            public string Name;
            public List<Mesh> Meshes = new List<Mesh>();
            public MetaMesh Meta;   // every LOD's meshes (MetaMesh.AddMesh(mesh, lod)): the engine picks the LOD
            public bool FromPack;   // Meta is the editor import's meta mesh (assets_editor_meshes)
            public PhysicsShape Body;   // the editor import's bo_<name>, used instead of the JSON's hull
            public int[] LodTriangles = new int[0];
            public Vec3[] CollisionVerts;
            public int[] CollisionIdx;
            public int Triangles;
            public List<Vec2> Footprint = new List<Vec2>();
            public List<Moving> Moves = new List<Moving>();
            public List<Effect> Effects = new List<Effect>();
        }

        private sealed class Moving
        {
            public string Asset;
            public MatrixFrame At;   // the anchor it hangs on, in the asset's frame
            public Vec3 Axis;        // the turn's axis, in the anchor's frame
            public float Rpm;
        }

        private sealed class Effect
        {
            public string Kind;
            public MatrixFrame At;
            public float Scale = 1f;   // an anchor's own "scale" (a footing stone is a native rock at a third of its size)
        }

        private sealed class Spinner
        {
            public GameEntity Entity;
            public MatrixFrame Base;
            public Vec3 Axis;        // global
            public float RadPerSec, Angle;
        }

        private sealed class Placement
        {
            public string Asset, Z;
            public float X, Y, Yaw;
            public GameEntity Entity;
            public List<GameEntity> Extras;
        }

        public const float SpawnRadius = 2500f, DespawnRadius = 3200f, SpinRadius = 800f;
        private const double BudgetMs = 4.0;

        private readonly Dictionary<string, Asset> _assets = new Dictionary<string, Asset>();
        private readonly List<GameEntity> _placed = new List<GameEntity>();
        private readonly List<Spinner> _spinning = new List<Spinner>();
        private readonly Random _rng = new Random();
        private int _extras;

        /// <summary>Native prefabs for an effect anchor fx_&lt;kind&gt;: the first that exists.</summary>
        private static readonly Dictionary<string, string[]> EffectPrefabs = new Dictionary<string, string[]>
        {
            ["smoke"] = new[] { "prt_smoke_flue_tall", "prt_smoke_flue_short", "prt_small_smoke" },
            ["smoulder"] = new[] { "prt_outdoor_smoke_medium", "prt_small_smoke" },
            ["bees"] = new[] { "detail_beehive_sound" },
            ["well"] = new[] { "detail_well_sound" },
            // R-127 asset 8: packing stones at an earth-fast post's foot (tools/assets/models/carpentry.py, Kit.footing)
            ["stone_a"] = new[] { "rock_new_green_c", "rock_new_c" },
            ["stone_b"] = new[] { "rock_new_green_b", "rock_new_b" },
            ["stone_c"] = new[] { "rock_new_green_a", "rock_new_a" },
        };
        private static readonly Dictionary<string, string> EffectPrefab = new Dictionary<string, string>();
        private List<Placement> _rows;
        private int _cursor, _spawned, _despawned, _physics, _checks;
        private double _buildMs, _worstMs;
        private float _logIn = 20f;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The placed entities in the scene now (tests).</summary>
        public IReadOnlyList<GameEntity> Placed => _placed;

        /// <summary>The entity this behaviour placed for a placement of <paramref name="asset"/> within <paramref name="tol"/> m of a point, or null (none, or not
        /// spawned yet). inn_rooms reads an inn's frame from it, so the room stands where the house does (its "auto" height included).</summary>
        internal GameEntity PlacedNear(string asset, Vec2 at, float tol)
        {
            if (_rows == null) return null;
            foreach (Placement p in _rows)
                if (p.Entity != null && p.Asset == asset && (new Vec2(p.X, p.Y) - at).Length <= tol) return p.Entity;
            return null;
        }

        /// <summary>The placements of the world's table (asset, x, y, yaw in degrees); read on the first call. inn_rooms finds the inns that have a room.</summary>
        internal IEnumerable<(string Asset, float X, float Y, float YawDeg)> Placements()
        {
            if (_rows == null && Mission.Scene != null) Read();
            if (_rows == null) yield break;
            foreach (Placement p in _rows) yield return (p.Asset, p.X, p.Y, p.Yaw * 180f / (float)Math.PI);
        }

        /// <summary>A runtime asset (RuntimeAssets/&lt;name&gt;.json) set at a frame, with its collision, outside the placement table: inn_rooms' linings and
        /// floors. The caller removes it.</summary>
        internal GameEntity SpawnAt(string name, MatrixFrame frame)
        {
            Asset a = Load(name);
            if (a == null || a.Meta == null) return null;
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            e.Name = a.Name;
            e.SetGlobalFrame(frame);
            e.AddMultiMesh(a.Meta.CreateCopy());
            if (a.Body != null)
            {
                e.AddPhysics(1f, Vec3.Zero, a.Body, Vec3.Zero, Vec3.Zero, PhysicsMaterial.GetFromIndex(0), true, 0);
                e.CreateVariableRatePhysics(true);
            }
            else if (a.CollisionIdx != null && a.CollisionIdx.Length > 0) AddCollision(e, a);
            // its footing stones (fx_stone_*), as children: they go when the caller removes it
            if (BattleSettings.AssetsEffects)
            {
                foreach (Effect fx in a.Effects)
                {
                    if (!fx.Kind.StartsWith("stone_")) continue;
                    string prefab = EffectPrefabs.TryGetValue(fx.Kind, out string[] names) ? names.FirstOrDefault(GameEntity.PrefabExists) : null;
                    GameEntity s = prefab != null ? GameEntity.Instantiate(Mission.Scene, prefab, EffectFrame(frame, fx)) : null;
                    if (s != null) e.AddChild(s, true);
                }
            }
            return e;
        }

        /// <summary>An effect's world frame at a placement: its anchor in the asset's frame, at the anchor's own scale.</summary>
        private static MatrixFrame EffectFrame(MatrixFrame frame, Effect fx)
        {
            MatrixFrame at = frame.TransformToParent(fx.At);
            if (fx.Scale != 1f) at.rotation.ApplyScaleLocal(fx.Scale);
            return at;
        }

        public override void OnMissionTick(float dt)
        {
            if (Mission.Scene == null) return;
            try
            {
                if (_rows == null) Read();
                Agent me = Mission.MainAgent;
                if (me == null || _rows.Count == 0) return;
                Stream(me.Position.AsVec2);
                if (_spinning.Count > 0) Spin(dt, me.Position.AsVec2);
                if ((_logIn -= dt) <= 0f)
                {
                    _logIn = 60f;
                    Log.Info($"custom assets: {_placed.Count} in the scene of {_rows.Count} placements ({_spawned} spawned, {_despawned} removed so far), " +
                             $"{_assets.Count} assets built in {_buildMs:F0} ms (worst {_worstMs:F0} ms), {_physics} with collision, " +
                             $"{_extras} moving parts and effects ({_spinning.Count} turning)");
                }
            }
            catch (Exception e)
            {
                Log.Info($"custom assets: failed: {e.GetType().Name}: {e.Message}");
                _rows = new List<Placement>();
            }
        }

        private void Read()
        {
            _rows = new List<Placement>();
            string tsv = Path.Combine(WorldData.Root, $"custom_assets_{Mission.SceneName}.tsv");
            if (!File.Exists(tsv)) return;
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(tsv))
            {
                string[] f = line.Split('	');
                if (f.Length < 5 || line.StartsWith("#")) continue;
                _rows.Add(new Placement { Asset = f[0], X = float.Parse(f[1], inv), Y = float.Parse(f[2], inv), Z = f[3], Yaw = float.Parse(f[4], inv) * (float)Math.PI / 180f });
            }
            Log.Info($"custom assets: {_rows.Count} placements in {Path.GetFileName(tsv)} ({_rows.Select(r => r.Asset).Distinct().Count()} assets); " +
                     $"spawned within {SpawnRadius:F0} m of the player, removed beyond {DespawnRadius:F0} m");
            if (BattleSettings.AssetsBuildAtLoad)
            {
                // assets_build_at_load: every asset (and its moving parts) built now, in the load, not the first time one comes
                // into reach in play (R1 run 20261107_173024: 174 and 356 ms frames; up to 517 ms an asset).
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var names = new HashSet<string>(_rows.Select(r => r.Asset));
                int built = 0;
                foreach (string name in names.ToList())
                {
                    Asset a = Load(name);
                    if (a == null) continue;
                    built++;
                    foreach (Moving m in a.Moves) if (names.Add(m.Asset) && Load(m.Asset) != null) built++;
                }
                Log.Info($"custom assets: {built} assets built at load in {clock.ElapsedMilliseconds} ms");
            }
        }

        /// <summary>Round-robin over the placements within a frame budget: spawn those that come within SpawnRadius,
        /// remove those beyond DespawnRadius. An asset's meshes are built the first time one of its placements spawns.</summary>
        private void Stream(Vec2 at)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < _rows.Count && clock.Elapsed.TotalMilliseconds < BudgetMs; n++)
            {
                Placement p = _rows[_cursor];
                _cursor = (_cursor + 1) % _rows.Count;
                float d = (new Vec2(p.X, p.Y) - at).Length;
                if (p.Entity == null && d < SpawnRadius)
                {
                    Spawn(p);
                    if (p.Entity != null && _checks < 8 && p.Entity.GetMetaMesh(0) != null && !p.Asset.Contains("fence"))
                    {
                        _checks++;
                        PathCheck(p.Entity);
                    }
                }
                else if (p.Entity != null && d > DespawnRadius)
                {
                    _placed.Remove(p.Entity);
                    p.Entity.Remove(0);
                    p.Entity = null;
                    if (p.Extras != null)
                    {
                        foreach (GameEntity x in p.Extras)
                        {
                            _spinning.RemoveAll(s => s.Entity == x);
                            x.Remove(0);
                        }
                        p.Extras = null;
                    }
                    _despawned++;
                }
            }
        }

        private void Spawn(Placement p)
        {
            var inv = CultureInfo.InvariantCulture;
            Asset a = Load(p.Asset);
            if (a == null) return;
            MatrixFrame frame = MatrixFrame.Identity;
            frame.rotation.RotateAboutUp(p.Yaw);
            // z "auto": the lowest terrain under the footprint (the model's base is sunk a metre below its origin).
            // "auto+<dz>": raised by dz (a keep on its motte).
            float z = p.Z.StartsWith("auto")
                ? (p.Z.Length > 5 ? float.Parse(p.Z.Substring(5), inv) : 0f) + a.Footprint.Select(q => Mission.Scene.GetTerrainHeight(new Vec2(p.X, p.Y) + frame.rotation.TransformToParent(new Vec3(q.x, q.y, 0f)).AsVec2, true))
                    .Concat(new[] { Mission.Scene.GetTerrainHeight(new Vec2(p.X, p.Y), true) }).Min()
                : float.Parse(p.Z, inv);
            frame.origin = new Vec3(p.X, p.Y, z);
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            e.Name = a.Name;
            e.SetGlobalFrame(frame);
            e.AddMultiMesh(a.Meta.CreateCopy());
            if (a.Body != null)
            {
                // as CellStreamer places native pieces: a static body from the shape, variable-rate for the agents
                e.AddPhysics(1f, Vec3.Zero, a.Body, Vec3.Zero, Vec3.Zero, PhysicsMaterial.GetFromIndex(0), true, 0);
                e.CreateVariableRatePhysics(true);
                _physics++;
            }
            else if (a.CollisionIdx != null && a.CollisionIdx.Length > 0 && AddCollision(e, a)) _physics++;
            p.Entity = e;
            _placed.Add(e);
            _spawned++;
            if ((a.Moves.Count > 0 && BattleSettings.AssetsMovingParts) || (a.Effects.Count > 0 && BattleSettings.AssetsEffects)) AddExtras(p, a, frame);
        }

        /// <summary>A placement's moving parts (each a runtime asset at its anchor, turned in Spin) and its effects (a native
        /// prefab at each fx_ anchor whose kind EffectPrefabs knows).</summary>
        private void AddExtras(Placement p, Asset a, MatrixFrame frame)
        {
            p.Extras = p.Extras ?? new List<GameEntity>();
            if (BattleSettings.AssetsMovingParts)
            {
                foreach (Moving m in a.Moves)
                {
                    Asset part = Load(m.Asset);
                    if (part?.Meta == null) continue;
                    MatrixFrame at = frame.TransformToParent(m.At);
                    GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
                    e.Name = part.Name;
                    e.SetGlobalFrame(at);
                    e.AddMultiMesh(part.Meta.CreateCopy());
                    p.Extras.Add(e);
                    _extras++;
                    _spinning.Add(new Spinner
                    {
                        Entity = e, Base = at, Axis = at.rotation.TransformToParent(m.Axis).NormalizedCopy(),
                        RadPerSec = m.Rpm * 2f * (float)Math.PI / 60f, Angle = (float)(_rng.NextDouble() * Math.PI),
                    });
                }
            }
            if (BattleSettings.AssetsEffects)
            {
                foreach (Effect fx in a.Effects)
                {
                    if (!EffectPrefab.TryGetValue(fx.Kind, out string prefab))
                        EffectPrefab[fx.Kind] = prefab = EffectPrefabs.TryGetValue(fx.Kind, out string[] names) ? names.FirstOrDefault(GameEntity.PrefabExists) : null;
                    if (prefab == null) continue;
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, EffectFrame(frame, fx));
                    if (e == null) continue;
                    p.Extras.Add(e);
                    _extras++;
                }
            }
        }

        /// <summary>The moving parts within SpinRadius of the player turn about their axis (a few entities: a frame set on
        /// each, nothing else).</summary>
        private void Spin(float dt, Vec2 at)
        {
            foreach (Spinner s in _spinning)
            {
                if ((s.Base.origin.AsVec2 - at).LengthSquared > SpinRadius * SpinRadius) continue;
                s.Angle = (s.Angle + s.RadPerSec * dt) % (2f * (float)Math.PI);
                MatrixFrame f = s.Base;
                f.rotation.RotateAboutAnArbitraryVector(s.Axis, s.Angle);
                s.Entity.SetGlobalFrame(f, false);
            }
        }

        /// <summary>Pathfinding round the asset: the path between two points 9 m either side of it, against the straight line.</summary>
        private void PathCheck(GameEntity p)
        {
            try
            {
                Vec3 c = p.GlobalPosition;
                // Collision: a ray straight down onto the platform (1.5 m off the centre: under the roof's slope).
                Vec3 top = new Vec3(c.x + 1.5f, c.y + 1.5f, c.z + 40f);
                bool hit = Mission.Scene.RayCastForClosestEntityOrTerrain(top, new Vec3(top.x, top.y, c.z - 20f), out float rd, 0.01f, BodyFlags.None);
                Log.Info($"custom assets: ray down onto {p.Name}: {(hit ? $"hit at z {top.z - rd:F1} ({top.z - rd - c.z:F1} m above its base; terrain {Mission.Scene.GetTerrainHeight(top.AsVec2, true):F1})" : "no hit")}");
                foreach (Vec2 d in new[] { new Vec2(1f, 0f), new Vec2(0f, 1f) })
                {
                    Vec2 a2 = c.AsVec2 - d * 9f, b2 = c.AsVec2 + d * 9f;
                    var wa = new WorldPosition(Mission.Scene, new Vec3(a2.x, a2.y, Mission.Scene.GetTerrainHeight(a2, true)));
                    var wb = new WorldPosition(Mission.Scene, new Vec3(b2.x, b2.y, Mission.Scene.GetTerrainHeight(b2, true)));
                    bool ok = Mission.Scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.4f, out float dist);
                    var face = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref face, new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c.AsVec2, true) + 0.5f), true);
                    Log.Info($"custom assets: path across {p.Name} along ({d.x:F0},{d.y:F0}): {(ok ? dist.ToString("F1") + " m" : "none")} for 18.0 m straight; " +
                             $"navmesh under its centre: {(face.IsValid() ? "face " + face.FaceIndex + " id " + face.FaceGroupIndex : "none")}");
                }
            }
            catch (Exception ex)
            {
                Log.Info($"custom assets: path check failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static bool AddCollision(GameEntity e, Asset a)
        {
            GCHandle vh = GCHandle.Alloc(a.CollisionVerts, GCHandleType.Pinned), ih = GCHandle.Alloc(a.CollisionIdx, GCHandleType.Pinned);
            try
            {
                e.ReplacePhysicsBodyWithQuadPhysicsBody((UIntPtr)(ulong)vh.AddrOfPinnedObject().ToInt64(), a.CollisionVerts.Length,
                    PhysicsMaterial.GetFromName("stone"), BodyFlags.None, (UIntPtr)(ulong)ih.AddrOfPinnedObject().ToInt64(), a.CollisionIdx.Length);
                // HasPhysicsBody() reads false for this body although rays hit it (14:29 test): make it variable-rate
                // regardless, agents only collide with variable-rate physics.
                e.CreateVariableRatePhysics(true);
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"custom assets: {a.Name} collision failed: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            finally
            {
                vh.Free();
                ih.Free();
            }
        }

        private static readonly Dictionary<string, Material> MaterialCache = new Dictionary<string, Material>();

        private static Mesh BuildPart(JObject part, out string used, out int triangles)
        {
            float[] v = part["v"].Select(t => (float)t).ToArray(), n = part["n"].Select(t => (float)t).ToArray(), uv = part["uv"].Select(t => (float)t).ToArray();
            int[] idx = part["i"].Select(t => (int)t).ToArray();
            Material mat = null;
            used = null;
            foreach (string mn in new[] { (string)part["material"] }.Concat(part["fallbacks"]?.Select(t => (string)t) ?? Enumerable.Empty<string>()))
            {
                if (!MaterialCache.TryGetValue(mn, out mat)) MaterialCache[mn] = mat = Material.GetFromResource(mn);
                if (mat != null) { used = mn; break; }
            }
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lk = mesh.LockEditDataWrite();
            var corners = new int[v.Length / 3];
            for (int k = 0; k < corners.Length; k++)
            {
                corners[k] = mesh.AddFaceCorner(new Vec3(v[3 * k], v[3 * k + 1], v[3 * k + 2]), new Vec3(n[3 * k], n[3 * k + 1], n[3 * k + 2]),
                    new Vec2(uv[2 * k], uv[2 * k + 1]), 0xFFFFFFFFu, lk);
            }
            for (int t = 0; t + 2 < idx.Length; t += 3) mesh.AddFace(corners[idx[t]], corners[idx[t + 1]], corners[idx[t + 2]], lk);
            mesh.SetMaterial(mat ?? Material.GetDefaultMaterial());
            mesh.ComputeTangents();
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lk);
            triangles = idx.Length / 3;
            return mesh;
        }

        private Asset Load(string name)
        {
            if (_assets.TryGetValue(name, out Asset cached)) return cached;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Asset a = null;
            string path = Path.Combine(ModulePaths.Own, "RuntimeAssets", name + ".json");
            if (!File.Exists(path))
            {
                Log.Info($"custom assets: {name}: no {path}");
            }
            else
            {
                JObject j = JObject.Parse(File.ReadAllText(path));
                a = new Asset { Name = (string)j["name"] ?? name };
                var mats = new List<string>();
                MetaMesh packed = BattleSettings.AssetsEditorMeshes ? MetaMesh.GetCopy(a.Name, false, true) : null;
                a.FromPack = packed != null;
                a.Meta = packed ?? MetaMesh.CreateMetaMesh(a.Name);
                if (a.FromPack) a.Body = PhysicsShape.GetFromResource("bo_" + a.Name, true);
                var lods = new List<JArray> { (JArray)j["parts"] };
                foreach (JObject l in j["lods"] ?? new JArray()) lods.Add((JArray)l["parts"]);
                a.LodTriangles = new int[lods.Count];
                for (int lod = 0; lod < lods.Count && !a.FromPack; lod++)
                {
                    foreach (JObject part in lods[lod])
                    {
                        Mesh mesh = BuildPart(part, out string used, out int tris);
                        a.Meta.AddMesh(mesh, (uint)lod);
                        a.LodTriangles[lod] += tris;
                        if (lod == 0)
                        {
                            a.Meshes.Add(mesh);
                            a.Triangles += tris;
                            mats.Add(used ?? $"DEFAULT (none of {(string)part["material"]} and fallbacks found)");
                        }
                    }
                }
                foreach (JArray q in j["footprint"] ?? new JArray()) a.Footprint.Add(new Vec2((float)q[0], (float)q[1]));
                var anchors = new Dictionary<string, MatrixFrame>();
                foreach (JObject an in j["anchors"] ?? new JArray())
                {
                    MatrixFrame f = MatrixFrame.Identity;
                    f.rotation.RotateAboutUp((float?)an["yaw"] ?? 0f);
                    f.origin = new Vec3((float)an["x"], (float)an["y"], (float)an["z"]);
                    string anchorName = (string)an["name"] ?? "";
                    anchors[anchorName] = f;
                    if (anchorName.StartsWith("fx_")) a.Effects.Add(new Effect { Kind = anchorName.Substring(3), At = f, Scale = (float?)an["scale"] ?? 1f });
                }
                foreach (JObject m in j["moving"] ?? new JArray())
                {
                    if (!anchors.TryGetValue((string)m["anchor"] ?? "", out MatrixFrame mf) || !(m["axis"] is JArray ax) || ax.Count < 3) continue;
                    a.Moves.Add(new Moving { Asset = (string)m["asset"], At = mf, Axis = new Vec3((float)ax[0], (float)ax[1], (float)ax[2]), Rpm = (float?)m["rpm"] ?? 8f });
                }
                if (j["collision"] is JObject c)
                {
                    float[] cv = c["v"].Select(t => (float)t).ToArray();
                    a.CollisionVerts = Enumerable.Range(0, cv.Length / 3).Select(k => new Vec3(cv[3 * k], cv[3 * k + 1], cv[3 * k + 2])).ToArray();
                    a.CollisionIdx = c["i"].Select(t => (int)t).ToArray();
                }
                if (a.FromPack)
                    Log.Info($"custom assets: {a.Name} from the editor import: meta mesh {a.Name}, body {(a.Body != null ? "bo_" + a.Name : $"none (the JSON's {(a.CollisionIdx?.Length ?? 0) / 3}-triangle hull)")}");
                else
                    Log.Info($"custom assets: {a.Name} built: {a.Triangles} triangles in {a.Meshes.Count} meshes (materials {string.Join(", ", mats)}), " +
                             $"LODs {string.Join("/", a.LodTriangles)} triangles, " +
                             $"collision {(a.CollisionIdx?.Length ?? 0) / 3} triangles");
            }
            _assets[name] = a;
            double ms = clock.Elapsed.TotalMilliseconds;
            _buildMs += ms;
            if (ms > _worstMs) _worstMs = ms;
            return a;
        }
    }
}
