using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>Our vine bays lose the native shine (vine_leaf_matte, D063, R-127; tools/design/VALLEY_VINES.md).
    ///
    /// Native vineyard_a draws each bay's LOD0 trunk mesh and its whole LOD1-4 mesh with use_specular_from_diffuse
    /// (Shaders/Sources/standart.rsh compute_specularity: specular = gloss = the texel's brightness), so from a few
    /// metres out the leaves shine like wet plastic, and the sheen pops in where LOD0's matte wind leaves give way.
    ///
    /// Once per game a copy of the material is made with that flag removed. Only our cwe_vineyard_* bays have their
    /// vineyard_a sub-meshes (every LOD) set to the copy, found two ways:
    /// - baked (the valley worlds: rm89vc*): the builder writes every land-growth piece, the bays among them, as a flat
    ///   child of one scene entity, cwe_lg_farms. From the first mission tick its children are walked a frame's budget
    ///   (VineLookRules.BakedBudgetMs) at a time; nothing per frame once the walk ends.
    /// - copied: as each world piece is copied in (NativeSettlementLoader, after LightSwitcher.Scan).
    /// The native material and native villages' own vineyards keep their look: the relay, 2026-11-25, "settlements keep
    /// their native look".
    ///
    /// The dusty-green tint is data, not code: cwe_vines.xml's per-sub-mesh factor (tools/assets/natural/vines.py).
    /// Log: "vine look:" lines. The first bay's sub-meshes (LOD mask, material, factor), the baked pass's count and cost
    /// (frames, worst frame), the copied pieces' counts as they grow, and once a check that a fresh native vineyard_a1
    /// still draws the native material. Memory: one material.</summary>
    public class VineLook : MissionLogic
    {
        private static Material _matte;
        private static bool _tried;
        private static ulong _nativeFlags;
        private static bool _active;
        private static int _bays, _meshes, _pieces;
        private static double _ms, _worstMs;
        private static bool _bayLogged, _nativeChecked;
        private static List<GameEntity> _scratch = new List<GameEntity>();
        private const int BakedNotStarted = -1, BakedDone = -2;
        private static GameEntity _baked;
        private static int _bakedAt = BakedNotStarted, _bakedCount, _bakedBays, _bakedFrames;
        private static double _bakedMs, _bakedWorst;

        public override void OnBehaviorInitialize()
        {
            _active = BattleSettings.VineLeafMatte;
            _bays = _meshes = _pieces = 0;
            _ms = _worstMs = 0;
            _bayLogged = _nativeChecked = false;
            _scratch.Clear();
            _baked = null;
            _bakedAt = BakedNotStarted;
            _bakedCount = _bakedBays = _bakedFrames = 0;
            _bakedMs = _bakedWorst = 0;
            if (_active) Matte();
        }

        /// <summary>The matte copy, made once per game (at the first mission that has the switch on).</summary>
        private static Material Matte()
        {
            if (_tried) return _matte;
            _tried = true;
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Material src = Material.GetFromResource(VineLookRules.ShinyMaterial);
                if (src == null)
                {
                    Log.Info("vine look: no native material " + VineLookRules.ShinyMaterial + ", vines left as they are");
                    return null;
                }
                _nativeFlags = src.GetShaderFlags();
                Material copy = src.CreateCopy();
                copy.RemoveMaterialShaderFlag(VineLookRules.ShineFlag);
                _matte = copy;
                Log.Info($"vine look: matte copy of {src.Name} made in {w.Elapsed.TotalMilliseconds:F1} ms; shader flags " +
                         $"{_nativeFlags:X} -> {copy.GetShaderFlags():X} (native after: {src.GetShaderFlags():X})");
            }
            catch (Exception e)
            {
                _matte = null;
                Log.Info($"vine look: matte copy failed, vines left as they are: {e.GetType().Name}: {e.Message}");
            }
            return _matte;
        }

        /// <summary>The baked pass (the valley worlds bake their bays into the scene under cwe_lg_farms, so no piece copy
        /// ever sees them): from the first mission tick, cwe_lg_farms' children a frame's budget at a time, then once the
        /// native check. Nothing per frame after it ends.</summary>
        public override void OnMissionTick(float dt)
        {
            if (_bakedAt == BakedDone || !_active || _matte == null) return;
            long t0 = Perf.Start();   // (a Stopwatch timestamp)
            try
            {
                if (_bakedAt == BakedNotStarted)
                {
                    _baked = Mission?.Scene?.FindEntityWithName(VineLookRules.BakedRoot);
                    double findMs = Ms(t0);
                    if (_baked == null)
                    {
                        _bakedAt = BakedDone;
                        Log.Info($"vine look: no {VineLookRules.BakedRoot} in this scene (found nothing in {findMs:F1} ms): no baked bays");
                        return;
                    }
                    _bakedCount = _baked.ChildCount;
                    _bakedAt = 0;
                    Log.Info($"vine look: baked pass over {VineLookRules.BakedRoot}'s {_bakedCount} pieces (found in {findMs:F1} ms), " +
                             $"{VineLookRules.BakedBudgetMs:F1} ms a frame");
                }
                int taken = 0;
                while (_bakedAt < _bakedCount && VineLookRules.BakedMayTakeMore(taken, Ms(t0)))
                {
                    if (ApplyBay(_baked.GetChild(_bakedAt++))) _bakedBays++;
                    taken++;
                }
                double ms = Ms(t0);
                _bakedMs += ms;
                _bakedFrames++;
                if (ms > _bakedWorst) _bakedWorst = ms;
                if (_bakedAt < _bakedCount) return;
                _bakedAt = BakedDone;
                Log.Info($"vine look: baked bays: {_bakedBays} of {_bakedCount} pieces ours, {_meshes} meshes matte in all; " +
                         $"{_bakedMs:F1} ms over {_bakedFrames} frames, {_bakedWorst:F2} ms the worst frame");
                if (_bakedBays > 0 && !_nativeChecked) NativeCheck();
            }
            catch (Exception ex)
            {
                _bakedAt = BakedDone;
                Log.Info($"vine look: baked pass failed after {_bakedBays} bays, the rest left as they are: {ex.GetType().Name}: {ex.Message}");
            }
            finally { Perf.Add(nameof(VineLook), t0); }
        }

        private static double Ms(long since)
        {
            return (System.Diagnostics.Stopwatch.GetTimestamp() - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>One entity: if it is one of our bays, its vineyard_a sub-meshes (every LOD) get the matte copy; the
        /// first bay of the game logs its sub-meshes before and after.</summary>
        private static bool ApplyBay(GameEntity e)
        {
            if (e == null || !VineLookRules.IsOurBay(e.GetPrefabName())) return false;
            string before = _bayLogged ? null : Describe(e);
            for (int c = 0; c < e.MultiMeshComponentCount; c++)
            {
                MetaMesh mm = e.GetMetaMesh(c);
                if (mm == null) continue;
                for (int i = 0; i < mm.MeshCount; i++)
                {
                    Mesh m = mm.GetMeshAtIndex(i);
                    Material had = m?.GetMaterial();
                    if (had == null || !VineLookRules.WantsMatte(had.Name)) continue;
                    m.SetMaterial(_matte);
                    _meshes++;
                }
            }
            if (before != null)
            {
                _bayLogged = true;
                Log.Info($"vine look: first bay {e.GetPrefabName()} '{e.Name}' before: {before}");
                Log.Info($"vine look: first bay after: {Describe(e)}");
            }
            return true;
        }

        /// <summary>NativeSettlementLoader, after a piece's copy: our bays in it get the matte copy.</summary>
        public static void Apply(GameEntity root)
        {
            if (!_active || root == null || _matte == null) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int bays = 0;
            try
            {
                _scratch.Clear();
                root.GetChildrenRecursive(ref _scratch);
                _scratch.Add(root);
                for (int k = 0; k < _scratch.Count; k++)
                {
                    if (ApplyBay(_scratch[k])) bays++;
                }
            }
            catch (Exception ex)
            {
                _active = false;
                Log.Info($"vine look: failed, no more vines changed: {ex.GetType().Name}: {ex.Message}");
            }
            finally { _scratch.Clear(); }
            if (bays == 0) return;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _pieces++;
            _ms += ms;
            if (ms > _worstMs) _worstMs = ms;
            int was = _bays;
            _bays += bays;
            for (int n = was + 1; n <= _bays; n++)
            {
                if (!VineLookRules.LogAt(n)) continue;
                Log.Info($"vine look: {_bays} bays in {_pieces} pieces, {_meshes} meshes matte; walk {_ms / _pieces:F2} ms mean, {_worstMs:F2} ms worst per piece");
                break;
            }
            if (!_nativeChecked) NativeCheck();
        }

        /// <summary>Once: is the native look untouched? The resource material's flags, and a fresh copy of native
        /// vineyard_a1 (what a native village's vineyard gets): how many of its meshes draw vineyard_a, how many our copy.</summary>
        private static void NativeCheck()
        {
            _nativeChecked = true;
            try
            {
                Material src = Material.GetFromResource(VineLookRules.ShinyMaterial);
                MetaMesh fresh = MetaMesh.GetCopy("vineyard_a1", false, true);
                int native = 0, ours = 0, all = 0;
                if (fresh != null)
                {
                    for (int i = 0; i < fresh.MeshCount; i++)
                    {
                        Material m = fresh.GetMeshAtIndex(i)?.GetMaterial();
                        if (m == null) continue;
                        all++;
                        if (m.Pointer == _matte.Pointer) ours++;
                        else if (VineLookRules.WantsMatte(m.Name)) native++;
                    }
                }
                bool flags = src != null && src.GetShaderFlags() == _nativeFlags;
                Log.Info($"vine look: native check: vineyard_a flags {(flags ? "unchanged" : "CHANGED")}; a fresh native vineyard_a1 " +
                         $"draws vineyard_a on {native} of {all} meshes, our matte copy on {ours} ({(ours == 0 && flags ? "native untouched" : "NATIVE TOUCHED")})");
            }
            catch (Exception e)
            {
                Log.Info($"vine look: native check failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>"name lod-mask material factor" for each sub-mesh of the entity's meta meshes.</summary>
        private static string Describe(GameEntity e)
        {
            var sb = new StringBuilder();
            for (int c = 0; c < e.MultiMeshComponentCount; c++)
            {
                MetaMesh mm = e.GetMetaMesh(c);
                if (mm == null) continue;
                for (int i = 0; i < mm.MeshCount; i++)
                {
                    Mesh m = mm.GetMeshAtIndex(i);
                    if (m == null) continue;
                    Material mat = m.GetMaterial();
                    string which = mat == null ? "none" : _matte != null && mat.Pointer == _matte.Pointer ? "MATTE" : mat.Name;
                    sb.Append($"{m.Name} lod{mm.GetLodMaskForMeshAtIndex(i):X} {which} {m.Color:X8}; ");
                }
            }
            return sb.ToString();
        }
    }
}
