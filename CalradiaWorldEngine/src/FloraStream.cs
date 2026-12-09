using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Native-density grass only around the player (NATIVE_GROUND_DESIGN.md section 7). The engine prepares the flora
    /// of the whole terrain when a scene loads: one flora manager per layer mesh record, built by 0x3E6950 for the
    /// whole terrain. That build skips every 8x8-per-node cell farther than half the kind's view distance outside the
    /// scene's flora bounding rect (scene+0x33DC min, +0x33E4 max), except kinds flagged "tree" (0x400000 in
    /// kind+0x60: trees and shrubs), which always cover the whole terrain. So grass (view distance 150 m or less)
    /// only exists inside the rect plus 75 m. Two things made that useless away from the origin, patched while a
    /// streaming world is open (<see cref="PrepareFor"/> to <see cref="OnEndMission"/>):
    /// - the build first stretches the rect to take in the origin (0x3E707B: min = min(rect min, 0), max = max(rect
    ///   max, 0); native rects start at 0): a rect 40 km out covered 40 km of grass. Patched: the rect as given.
    /// - a skipped cell (outside the rect 0x3E8695, layer not painted on the node 0x3E8695, zero weight 0x3E8617) still
    ///   steps the placement random state (ebx 4x, edi 1x xorshift) once per candidate it would have had, so later
    ///   cells come out the same: every record walked every candidate of the whole 52 km map (4 s for a density 40
    ///   grass). Patched: the skips jump straight to the next cell, and each cell starts from its own state instead
    ///   (a cave at 0x3E7251: ebx, edi = hashes of r14d -- the engine's per-cell state, seeded from the record and
    ///   stepped once per cell on every path -- and the record's density term [rsp+0x48]).
    /// - tree kinds skip the rect test (0x3E7297). Patched: only those seeing 2000 m or more (the stock trees and
    ///   shrubs, 5000 m, placed over the whole map at the far budget) skip it; the builder's cwe_near_ clones (800 m,
    ///   ModuleData/flora_kinds.xml) follow the rect like grass, so trees and shrubs stream at native density too.
    /// The world scene is built with a tiny rect and native grass densities (build_native_scene --flora-stream).
    /// While the mission runs, this moves the rect to a square of <see cref="_radius"/> around the camera whenever the
    /// camera has moved <see cref="_step"/> from its centre, and rebuilds the grass layers there, a few records a frame,
    /// the way the engine's BuildFlora (0x3E8E00) does for the current season but only for the records whose kind is
    /// not a "tree" seeing 2000 m or more: build each record (0x3E6950: manager, record, terrain, layer, scene byte +0x409A0) and drop its render chunks.
    /// The engine drops those of every manager on the map after each record (0x3E49A0: under the mutex at +0x2110,
    /// 0x3E2280 on each manager and its +0x161 cleared), which re-chunks all the trees: 2-3 s a call on the whole map;
    /// this drops only the rebuilt managers' chunks the same way. The season's records are the entries at flora + (season + 0x10C) * 0x20 (manager, record; layer at
    /// +0x30); a record starts with its kind index into the kinds list (*0xD9E240 + 0xC8), kind flags at +0x60. The
    /// tree kinds (shrubs too) cover the whole terrain whatever the rect and keep what the load placed.
    /// The per-instance placement samples each node's full-resolution layer weight images (node+0x720[layer]) and its
    /// height image (node+0x828), which the engine frees once the scene has loaded (0x426900, which also drops
    /// +0x820, +0x888, +0x890). For a streaming world scene <see cref="PrepareFor"/> makes that function skip its node
    /// loop (0x426958: je -> jmp) for this load only, so they all stay (about 0.26 MB per painted layer per node at
    /// 513 px, plus the heights).
    /// Static RE: TaleWorlds.Native.dll stamp 0x6ac88eb2.
    /// Opt-out: "florastream" in no_world_patches.txt.
    /// </summary>
    internal sealed class FloraStream : MissionBehavior
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BuildRecordFn(IntPtr unused, IntPtr manager, IntPtr record, IntPtr terrain, int layer, byte flag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FloraFn(IntPtr flora);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MutexFn(IntPtr mutex);

        // v1.5.6 (Native 6aeb01c6) rebuilt the record build 0x3E6950 (-> 0x3E70C0) with another stack frame and register
        // allocation: the caves that read its locals have a variant per build (s1_port156_flora_terrain.md). EngineMap.IsCanon:
        // v1.5.5's layout; otherwise (a Known build) v1.5.6's.
        private static bool Canon => EngineMap.IsCanon;
        private const int KeepImagesSite = 0x426958;    // in 0x426900: "je done" when there are no nodes (0F 84 4A 01 00 00)
        private static readonly byte[] FreeAsUsual = { 0x0F, 0x84, 0x4A, 0x01, 0x00, 0x00 };
        private static readonly byte[] KeepAll = { 0xE9, 0x4B, 0x01, 0x00, 0x00, 0x90 };   // jmp done
        // flora_free_weights (12-07, the whole map's memory): the node loop of 0x426900 frees +0x888, +0x890, +0x820, the height image +0x828,
        // then the 16 layer weight images +0x720..+0x798. A jump over the first four (the loop's first free -> the weights' loop, 0xAE on)
        // with FreeAsUsual at KeepImagesSite frees the weight images only: on a world whose placement reads the terrain flora masks
        // (TerrainFloraMasks' caves) nothing samples them after the load, and the whole map holds about 2.8 GB of them.
        private const int WeightsOnlySite = 0x42697E;   // "mov rcx, [r14+0x888]" (49 8B 8E 88 08 00 00)
        private static readonly byte[] WeightsOnlyNative = { 0x49, 0x8B, 0x8E, 0x88, 0x08, 0x00, 0x00 };
        private static readonly byte[] WeightsOnly = { 0xE9, 0xA9, 0x00, 0x00, 0x00, 0x66, 0x90 };   // jmp +0xAE: "mov edi, 0x720"
        private static readonly byte[] WeightsLoopStart = { 0xBF, 0x20, 0x07, 0x00, 0x00 };          // what stands at the jump's end
        private static IntPtr _weightsSite;
        private const int RectSite = 0x3E707B;          // in 0x3E6950: the rect stretched to the origin (comiss/jbe/movaps x4)
        private static readonly byte[] RectStretched = { 0x41, 0x0F, 0x2F, 0xCA, 0x76, 0x06, 0x41, 0x0F, 0x28, 0xF2, 0xEB, 0x03, 0x0F, 0x28 };
        // movaps xmm6, xmm1; movaps xmm5, xmm3; movaps xmm4, xmm1; movaps xmm0, xmm3 (min x, min y, max-side min x, y);
        // jmp 0x3E70B7
        private static readonly byte[] RectAsGiven = { 0x0F, 0x28, 0xF1, 0x0F, 0x28, 0xEB, 0x0F, 0x28, 0xE1, 0x0F, 0x28, 0xC3, 0xEB, 0x2E };
        private const int BuildRecordRva = 0x3E6950, ResetManagerRva = 0x3E2280;
        private const int MutexLockSlot = 0xA27840, MutexUnlockSlot = 0xA27838;   // import slots (_Mtx_lock, _Mtx_unlock)
        private const int KindsGlobal = 0xD9E240;
        private const int FloraScene = 0x2168, FloraChunkMutex = 0x2110, ManagerChunked = 0x161, SceneSeason = 0x342C, SceneBuildFlag = 0x409A0;
        private const int TreeFlag = 0x400000;
        private const int SceneFloraSystem = 0x710;
        private const int SceneTerrain = 0x994F0;
        private const int SceneFloraRect = 0x33DC;      // min x, min y, max x, max y (floats)

        private static bool _patched;
        private static IntPtr _image;
        private static BuildRecordFn _buildRecord;
        private static FloraFn _resetManager;
        private static MutexFn _lock, _unlock;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private bool _on;
        private int[] _layers = Array.Empty<int>();
        private float _radius = 250f, _step = 100f;
        private float _treeRadius = 250f;   // the near trees' and shrubs' square (flora_tree_radius; 0 = the grass square's)
        private float _treeGrow;            // this square's growth for the tree records (flora_tree_budget may shrink it)
        // The builder's expected near trees (cwe_near_ clones at native density) per km2 of each terrain node, row-major:
        // native_flora_stream_<scene>.txt tree_km2 / tree_grid / tree_node / tree_origin. Empty: no budget check.
        private float[] _treeKm2 = Array.Empty<float>();
        private int _treeNx, _treeNy;
        private float _treeNode = 1f, _treeX0, _treeY0;
        private Vec2 _centre;
        private bool _placed;
        // The look-ahead (flora_lookahead): the camera's smoothed velocity, the square placed ahead of it.
        private Vec2 _lastAt = Vec2.Invalid, _vel = Vec2.Zero;
        private float _dt;
        private readonly List<(IntPtr Kind, int View)> _cappedViews = new List<(IntPtr, int)>();
        /// <summary>Seconds of travel the square is placed ahead of the camera, at most a step: in practice a full step.</summary>
        public const float LookaheadSeconds = 60f;   // (a full step at any travel above a walk: 10 s left a trot 141 m of lead)
        private bool _hidden;
        private static FloraStream _instance;
        private readonly List<(IntPtr Kind, int View)> _treeViews = new List<(IntPtr, int)>();
        private readonly Stopwatch _sw = new Stopwatch();
        private double _cycleMs, _cycleMax;
        private double _slowMs;              // the rebuild's slowest single record (records are unsplittable: it sets the worst frame)
        private int _slowLayer;
        private int _records;
        private int _cycleFrames;
        public static double MaxFrameMs { get; private set; }
        public static int Rebuilds { get; private set; }
        public static string Status { get; private set; } = "off";
        /// <summary>Gameplay/World/WorldLoadGate (load_hold): this world streams its grass, and the centre of the last square it finished building.</summary>
        public bool Streaming => _on;
        public Vec2 BuiltAround { get; private set; } = Vec2.Invalid;

        private static IntPtr _site, _rectSite;
        private static (IntPtr At, byte[] Native, byte[] Ours)[] _worldPatches = Array.Empty<(IntPtr, byte[], byte[])>();
        private const int CellStartSite = 0x3E7251, SkipWeightSite = 0x3E8617, SkipCellSite = 0x3E8695, TreeRectSite = 0x3E7297;
        private const int SkipWeightTarget = 0x3E856B, SkipCellTarget = 0x3E857E, TreeRectTest = 0x3E729D, TreeRectSkip = 0x3E7321;
        // The per-instance height sample (0x3E7A3C..0x3E7A63: r9d = 1 (bilinear), r8 = uv, rcx = node height image, call
        // 0x2CB370). The sampler reads an image as a texture, pixel = u * width - 0.5, but terrain heights are vertices,
        // pixel = u * (width - 1): grass stood up to half a vertex cell off its ground (6.4 m on our 12.7 m grid), floating
        // past cliff tops (playtest 3, snap_021). The cave rescales uv to the vertex convention first.
        private const int HeightSampleSite = 0x3E7A3C, HeightSampleBack = 0x3E7A63, ImageSampleRva = 0x2CB370;
        private static readonly byte[] HeightSampleNative = { 0xB8, 0x01, 0x00, 0x00, 0x00, 0x89, 0x44, 0x24, 0x20, 0x44, 0x8B, 0xC8, 0x4C, 0x8B, 0xC6,
            0x48, 0x8D, 0x95, 0xE8, 0x01, 0x00, 0x00, 0x48, 0x8B, 0x44, 0x24, 0x38, 0x48, 0x8B, 0x88, 0x28, 0x08, 0x00, 0x00, 0xE8, 0x0D, 0x39, 0xEE, 0xFF };
        // The cell test (0x3E729D..0x3E7317) measures only a cell's MIN corner to the flora rect and skips the cell when that exceeds
        // half the kind's view: right for native's whole-scene rect, wrong for our moving square. Cells are node / 8 = 407 m here and
        // grass views 150 m, so the cell under the camera was empty wherever its corner lay over 75 m outside the square, about 55 % of
        // positions (market, hall_door, main_street: bare ground over a good mask). flora_cell_overlap: the cave measures the cell's box.
        private const int CellTestSite = 0x3E730F, CellTestBack = 0x3E7317;
        private static byte[] CellTestNative => Canon
            ? new byte[] { 0x0F, 0x2F, 0xD7, 0xB8, 0x01, 0x00, 0x00, 0x00 }    // comiss xmm2, xmm7; mov eax, 1
            : new byte[] { 0x0F, 0x2F, 0xD6, 0xB8, 0x01, 0x00, 0x00, 0x00 };   // v1.5.6: comiss xmm2, xmm6; mov eax, 1
        private static (IntPtr At, byte[] Ours)? _cellTest;
        // 0x1B6303 in the scene's terrain set-up: each layer's records are filed per season, "jne next season" unless it is the scene's
        // current one (0x1B6300 cmp rax, rdx), so the load season's lists alone are ever filled. BuildFlora (0x3E8E00) still builds only the
        // current season. Nops for the world's load only.
        private const int AllSeasonsSite = 0x1B6303;
        // 0x1B65BE: the scene load's call to the tree groups (0x3E8950), whose thinning is about 10 s on this map (SeasonFlora.LoadGroups).
        private const int LoadGroupsSite = 0x1B65BE;
        private const int LoadGroupsTarget = 0x3E8950;
        private static byte[] _loadGroupsNative;   // the call as read (E8 rel32 to LoadGroupsTarget)
        private static byte[] _loadGroupsOurs;
        private static readonly byte[] AllSeasonsNative = { 0x0F, 0x85, 0x0D, 0x01, 0x00, 0x00 }, AllSeasonsOurs = { 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 };
        private static readonly byte[] TreeRectNative = { 0x0F, 0x85, 0x84, 0x00, 0x00, 0x00 };   // jne 0x3E7321 (tree: no rect test)
        private const float FarTreeView = 2000f;
        private static readonly byte[] CellStartNative = { 0xF3, 0x0F, 0x10, 0x6E, 0x20 };      // movss xmm5, [rsi+0x20]
        // test eax, eax; jle 0x3E856B: the whole jle, so its rel32 (the last 4 bytes) is checked by where it goes (v1.5.6: 46 FF FF FF)
        private static readonly byte[] SkipWeightNative = { 0x85, 0xC0, 0x0F, 0x8E, 0x4C, 0xFF, 0xFF, 0xFF };
        private static readonly byte[] SkipCellNative = { 0xF3, 0x0F, 0x59, 0xF6, 0xF3 };       // mulss xmm6, xmm6; ...
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);

        /// <summary>Checks the engine build and the bytes to patch; patches nothing yet (see <see cref="PrepareFor"/>).</summary>
        public static void Apply()
        {
            try
            {
                string skip = System.IO.Path.Combine(ModulePaths.Own, "no_world_patches.txt");
                if (File.Exists(skip) && File.ReadAllText(skip).Contains("florastream")) return;
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                string why = EngineMap.Status;
                if (!EngineMap.Known || !EngineMap.All(out why, KeepImagesSite, RectSite, BuildRecordRva, ResetManagerRva, MutexLockSlot, MutexUnlockSlot,
                        KindsGlobal, CellStartSite, SkipWeightSite, SkipCellSite, TreeRectSite, TreeRectTest, TreeRectSkip, HeightSampleSite, HeightSampleBack,
                        ImageSampleRva, CellTestSite, CellTestBack, SkipWeightTarget, SkipCellTarget, AllSeasonsSite, LoadGroupsSite, LoadGroupsTarget))
                {
                    Log.Info("flora stream: off, " + why);
                    return;
                }
                IntPtr site = EngineMap.At(KeepImagesSite);
                byte[] now = new byte[6];
                Marshal.Copy(site, now, 0, 6);
                if (!now.SequenceEqual(FreeAsUsual) && !now.SequenceEqual(KeepAll))
                {
                    Log.Info($"flora stream: unexpected bytes {BitConverter.ToString(now)} at {KeepImagesSite:x}; off");
                    return;
                }
                IntPtr rectSite = EngineMap.At(RectSite);
                byte[] rect = new byte[RectStretched.Length];
                Marshal.Copy(rectSite, rect, 0, rect.Length);
                if (!rect.SequenceEqual(RectStretched) && !rect.SequenceEqual(RectAsGiven))
                {
                    Log.Info($"flora stream: unexpected bytes {BitConverter.ToString(rect)} at {RectSite:x}; off");
                    return;
                }
                _rectSite = rectSite;
                // (rva, the bytes, the canon target of a rel32 in their last 4 bytes or 0): a rel32 differs per build, so it is
                // checked as where it goes. The bytes read are what goes back when a world doesn't stream.
                var sites = new[] { (CellStartSite, CellStartNative, 0), (SkipWeightSite, SkipWeightNative, SkipWeightTarget), (SkipCellSite, SkipCellNative, 0),
                                    (TreeRectSite, TreeRectNative, TreeRectSkip), (HeightSampleSite, HeightSampleNative, ImageSampleRva) };
                var native = new Dictionary<int, byte[]>();
                foreach (var (rva, expect, target) in sites)
                {
                    byte[] b = new byte[expect.Length];
                    Marshal.Copy(EngineMap.At(rva), b, 0, b.Length);
                    int fixedLen = target != 0 ? expect.Length - 4 : expect.Length;
                    bool ok = b.Take(fixedLen).SequenceEqual(expect.Take(fixedLen))
                        && (target == 0 || EngineMap.Rva(rva) + expect.Length + BitConverter.ToInt32(b, fixedLen) == EngineMap.Rva(target));
                    if (!ok)
                    {
                        Log.Info($"flora stream: unexpected bytes {BitConverter.ToString(b)} at {rva:x}; off");
                        return;
                    }
                    native[rva] = b;
                }
                IntPtr cave = CaveNear(image);
                if (cave == IntPtr.Zero)
                {
                    Log.Info("flora stream: no memory within 2 GB of the engine for the cell seed; off");
                    return;
                }
                byte[] code = CellSeedCave(cave, EngineMap.At(CellStartSite) + 5);
                Marshal.Copy(code, 0, cave, code.Length);
                IntPtr treeCave = cave + 0x100;
                byte[] tree = TreeRectCave(treeCave, EngineMap.At(TreeRectTest), EngineMap.At(TreeRectSkip));
                Marshal.Copy(tree, 0, treeCave, tree.Length);
                IntPtr heightCave = cave + 0x200;
                byte[] height = HeightSampleCave(heightCave, EngineMap.At(ImageSampleRva), EngineMap.At(HeightSampleBack));
                Marshal.Copy(height, 0, heightCave, height.Length);
                byte[] cellNow = new byte[CellTestNative.Length];
                Marshal.Copy(EngineMap.At(CellTestSite), cellNow, 0, cellNow.Length);
                if (cellNow.SequenceEqual(CellTestNative))
                {
                    IntPtr cellCave = cave + 0x300;
                    byte[] cell = CellTestCave(cellCave, EngineMap.At(CellTestBack));
                    Marshal.Copy(cell, 0, cellCave, cell.Length);
                    _cellTest = (EngineMap.At(CellTestSite), Jmp(EngineMap.At(CellTestSite), cellCave).Concat(new byte[] { 0x90, 0x90, 0x90 }).ToArray());
                }
                else Log.Info($"flora stream: unexpected bytes {BitConverter.ToString(cellNow)} at {CellTestSite:x}; the cell overlap patch is unavailable");
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)0x400);
                _worldPatches = new[]
                {
                    (rectSite, RectStretched, RectAsGiven),
                    (EngineMap.At(CellStartSite), native[CellStartSite], Jmp(EngineMap.At(CellStartSite), cave)),
                    (EngineMap.At(SkipWeightSite), native[SkipWeightSite], Jmp(EngineMap.At(SkipWeightSite), EngineMap.At(SkipWeightTarget))),
                    (EngineMap.At(SkipCellSite), native[SkipCellSite], Jmp(EngineMap.At(SkipCellSite), EngineMap.At(SkipCellTarget))),
                    (EngineMap.At(TreeRectSite), native[TreeRectSite], Jmp(EngineMap.At(TreeRectSite), treeCave).Concat(new byte[] { 0x90 }).ToArray()),
                };
                // "flora_height_fix" in no_world_patches.txt: the engine's own height sampling (A/B of the cave's cost).
                if (!(File.Exists(skip) && File.ReadAllText(skip).Contains("flora_height_fix")))
                    _worldPatches = _worldPatches.Concat(new[] { (EngineMap.At(HeightSampleSite), native[HeightSampleSite], Jmp(EngineMap.At(HeightSampleSite), heightCave)
                        .Concat(Enumerable.Repeat((byte)0x90, HeightSampleNative.Length - 5)).ToArray()) }).ToArray();
                else Log.Info("flora stream: height-sample fix off (no_world_patches.txt)");
                _buildRecord = Marshal.GetDelegateForFunctionPointer<BuildRecordFn>(EngineMap.At(BuildRecordRva));
                _resetManager = Marshal.GetDelegateForFunctionPointer<FloraFn>(EngineMap.At(ResetManagerRva));
                _lock = Marshal.GetDelegateForFunctionPointer<MutexFn>(Marshal.ReadIntPtr(EngineMap.At(MutexLockSlot)));
                _unlock = Marshal.GetDelegateForFunctionPointer<MutexFn>(Marshal.ReadIntPtr(EngineMap.At(MutexUnlockSlot)));
                _image = image;
                _site = site;
                _patched = true;
                // (flora_free_weights: its own check, so an engine build that moved the loop only loses this)
                if (EngineMap.All(out string whyWeights, WeightsOnlySite))
                {
                    IntPtr ws = EngineMap.At(WeightsOnlySite);
                    byte[] first = new byte[WeightsOnlyNative.Length], loop = new byte[WeightsLoopStart.Length];
                    Marshal.Copy(ws, first, 0, first.Length);
                    Marshal.Copy(ws + 0xAE, loop, 0, loop.Length);
                    if ((first.SequenceEqual(WeightsOnlyNative) || first.SequenceEqual(WeightsOnly)) && loop.SequenceEqual(WeightsLoopStart)) _weightsSite = ws;
                    else Log.Info($"flora stream: flora_free_weights unavailable, bytes {BitConverter.ToString(first)} / {BitConverter.ToString(loop)} at {WeightsOnlySite:x}");
                }
                else Log.Info("flora stream: flora_free_weights unavailable, " + whyWeights);
            }
            catch (Exception ex)
            {
                Log.Info($"flora stream setup failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Call right before the world scene loads: when it streams its grass (a native_flora_stream_*.txt),
        /// the engine keeps its nodes' weight and height images at the end of this load, else frees them as usual. <see cref="AfterStart"/> puts the original byte back once the scene has loaded.</summary>
        public static void PrepareFor(string scene)
        {
            if (!_patched) return;
            bool stream = File.Exists(System.IO.Path.Combine(WorldData.Root, $"native_flora_stream_{scene}.txt"));
            // flora_free_weights: placement reads the world's terrain flora masks, so the load's end may free the nodes' weight images (heights stay)
            bool weightsOnly = stream && BattleSettings.FloraFreeWeights && _weightsSite != IntPtr.Zero && TerrainFloraMasks.Armed;
            SetKeep(stream && !weightsOnly);
            Write(_weightsSite, weightsOnly ? WeightsOnly : WeightsOnlyNative);
            foreach (var (at, native, ours) in _worldPatches) Write(at, stream ? ours : native);   // until this mission ends
            if (stream) Log.Info(weightsOnly ? $"flora stream: {scene} streams its grass; its nodes' height images stay after loading, their layer weight images are freed (flora_free_weights: placement reads the terrain flora masks)"
                                             : $"flora stream: {scene} streams its grass; its terrain node images stay after loading");
            bool overlap = stream && BattleSettings.FloraCellOverlap && _cellTest != null;
            if (_cellTest != null) Write(_cellTest.Value.At, overlap ? _cellTest.Value.Ours : CellTestNative);
            byte[] seasons = new byte[AllSeasonsNative.Length];
            Marshal.Copy(EngineMap.At(AllSeasonsSite), seasons, 0, seasons.Length);
            if (!seasons.SequenceEqual(AllSeasonsNative) && !seasons.SequenceEqual(AllSeasonsOurs)) Log.Info($"flora stream: unexpected bytes {BitConverter.ToString(seasons)} at {AllSeasonsSite:x}; every season's records not registered");
            else
            {
                bool all = stream && BattleSettings.FloraAllSeasons;
                Write(EngineMap.At(AllSeasonsSite), all ? AllSeasonsOurs : AllSeasonsNative);
                if (all) Log.Info("flora stream: every season's flora records registered at this load (flora_all_seasons=1)");
            }
            // (far_tree_bodies_near copies the trees from the same call: SeasonFlora.LoadGroups thins only with season_thin_fast=2)
            ArmLoadThin(stream && (BattleSettings.SeasonThinLoad || BattleSettings.FarTreeBodiesNear));
            if (stream) Log.Info("flora stream: cell overlap patch " + (overlap ? "applied (flora_cell_overlap=1)" :
                _cellTest == null ? "unavailable" : "not applied (flora_cell_overlap=0: the engine's corner test)"));
        }

        [DllImport("kernel32")] private static extern bool IsBadReadPtr(IntPtr p, UIntPtr size);

        /// <summary>Diagnostics (flora_kinds_dump.txt in the module folder): each flora kind's flags (+0x60), +0x64 and
        /// any string a pointer in its first 0x60 bytes leads to.</summary>
        private static void DumpKinds()
        {
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            int n = (int)((Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8);
            var sb = new System.Text.StringBuilder($"flora kinds: {n}");
            for (int i = 0; i < n; i++)
            {
                if (i >= 5 && i < n - 10) continue;
                IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                string name = "";
                for (int o = 0; o < 0x60 && name.Length == 0; o += 8)
                {
                    IntPtr q = Marshal.ReadIntPtr(k + o);
                    if (q.ToInt64() < 0x10000 || IsBadReadPtr(q, (UIntPtr)8)) continue;
                    string t = Marshal.PtrToStringAnsi(q, 24);
                    int z = t.IndexOf((char)0);
                    if (z > 3) t = t.Substring(0, z);
                    if (t.Length > 3 && t.All(ch => ch >= 32 && ch < 127)) name = $"+0x{o:X}:{t}";
                }
                sb.Append(Environment.NewLine).Append($"  {i}: {name} flags 0x{Marshal.ReadInt32(k + 0x60):X} +0x64 {BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(k + 0x64)), 0):F1} +0x68 {BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(k + 0x68)), 0):F1}");
            }
            Log.Info(sb.ToString());
        }

        private static byte[] Jmp(IntPtr from, IntPtr to)
        {
            int rel = checked((int)(to.ToInt64() - (from.ToInt64() + 5)));
            return new byte[] { 0xE9 }.Concat(BitConverter.GetBytes(rel)).ToArray();
        }

        /// <summary>An executable page within rel32 reach below the engine image.</summary>
        /// <summary>season_thin_fast=2: the load's call goes through a jmp near the image to SeasonFlora.LoadGroups. An ordinary call site, so
        /// no registers to keep. Until this mission ends.</summary>
        /// <summary>The load's tree-groups call goes through SeasonFlora.LoadGroups for the scene about to load.</summary>
        public static bool LoadGroupsHooked { get; private set; }

        private static void ArmLoadThin(bool on)
        {
            LoadGroupsHooked = false;
            IntPtr site = EngineMap.At(LoadGroupsSite);
            byte[] now = new byte[5];
            Marshal.Copy(site, now, 0, now.Length);
            bool isNative = now[0] == 0xE8 && EngineMap.Rva(LoadGroupsSite) + 5 + BitConverter.ToInt32(now, 1) == EngineMap.Rva(LoadGroupsTarget);
            if (isNative && _loadGroupsNative == null) _loadGroupsNative = now;
            if (!isNative && (_loadGroupsOurs == null || !now.SequenceEqual(_loadGroupsOurs)))
            {
                Log.Info($"flora stream: unexpected bytes {BitConverter.ToString(now)} at {LoadGroupsSite:x}; the load's thinning stays the engine's");
                return;
            }
            if (on && _loadGroupsOurs == null)
            {
                IntPtr stub = CaveNear(_image);
                if (stub == IntPtr.Zero)
                {
                    Log.Info("flora stream: no memory near the image; the load's thinning stays the engine's");
                    return;
                }
                var code = new byte[14];
                code[0] = 0xFF;   // jmp [rip + 0]
                code[1] = 0x25;
                BitConverter.GetBytes(Gameplay.World.SeasonFlora.LoadGroupsHook(_image).ToInt64()).CopyTo(code, 6);
                Marshal.Copy(code, 0, stub, code.Length);
                _loadGroupsOurs = new byte[5];
                _loadGroupsOurs[0] = 0xE8;
                BitConverter.GetBytes((int)(stub.ToInt64() - (site.ToInt64() + 5))).CopyTo(_loadGroupsOurs, 1);
            }
            if (_loadGroupsNative == null) return;   // (never seen native: leave it)
            Write(site, on ? _loadGroupsOurs : _loadGroupsNative);
            LoadGroupsHooked = on && _loadGroupsOurs != null;
            if (on) Log.Info(BattleSettings.SeasonThinLoad ? "flora stream: the load's tree groups thinned in C# (season_thin_fast=2)" : "flora stream: the load's tree groups call goes through ours (far_tree_bodies_near)");
        }

        private static IntPtr CaveNear(IntPtr image)
        {
            for (long k = 1; k < 2000; k++)
            {
                long at = (image.ToInt64() - k * 0x100000) & ~0xFFFFL;
                IntPtr p = VirtualAlloc(new IntPtr(at), (UIntPtr)4096, 0x3000, 0x40);
                if (p != IntPtr.Zero) return p;
            }
            return IntPtr.Zero;
        }

        /// <summary>At each cell start (0x3E7251, after its own movss xmm5, [rsi+0x20]): ebx = fmix32(r14d ^
        /// density term * 0x27D4EB2D) | 1, edi = fmix32(that ^ 0x41C64E6D) | 1, then back to 0x3E7256.
        /// rax, rdx and the flags are dead there.</summary>
        private static byte[] CellSeedCave(IntPtr cave, IntPtr back)
        {
            byte[] fmix = { 0x89, 0xC2, 0xC1, 0xEA, 0x10, 0x31, 0xD0, 0x69, 0xC0, 0x6B, 0xCA, 0xEB, 0x85, 0x89, 0xC2, 0xC1, 0xEA, 0x0D,
                            0x31, 0xD0, 0x69, 0xC0, 0x35, 0xAE, 0xB2, 0xC2, 0x89, 0xC2, 0xC1, 0xEA, 0x10, 0x31, 0xD0 };
            var c = new List<byte>();
            c.AddRange(CellStartNative);                                       // movss xmm5, [rsi+0x20]
            c.AddRange(new byte[] { 0x44, 0x89, 0xF0 });                       // mov eax, r14d
            c.AddRange(new byte[] { 0x8B, 0x54, 0x24, (byte)(Canon ? 0x48 : 0x44) });   // mov edx, [rsp+0x48] (v1.5.6: [rsp+0x44], the density term)
            c.AddRange(new byte[] { 0x69, 0xD2, 0x2D, 0xEB, 0xD4, 0x27 });     // imul edx, edx, 0x27D4EB2D
            c.AddRange(new byte[] { 0x31, 0xD0 });                             // xor eax, edx
            c.AddRange(fmix);
            c.AddRange(new byte[] { 0x83, 0xC8, 0x01, 0x89, 0xC3 });           // or eax, 1; mov ebx, eax
            c.AddRange(new byte[] { 0x35, 0x6D, 0x4E, 0xC6, 0x41 });           // xor eax, 0x41C64E6D
            c.AddRange(fmix);
            c.AddRange(new byte[] { 0x83, 0xC8, 0x01, 0x89, 0xC7 });           // or eax, 1; mov edi, eax
            c.AddRange(Jmp(cave + c.Count, back));
            return c.ToArray();
        }

        /// <summary>At 0x3E730F: xmm2 = the distance from the cell's BOX to the flora rect, compared with xmm7 (half the view) as before,
        /// eax = 1, back to the cmova at 0x3E7317. Here xmm15, xmm12 = the cell's min corner; xmm5 * xmm8 its width; [rbp+0x50] * xmm6 - xmm12
        /// its height; [rsp+0x38] the rect's max, [rbp+0x10] its min; xmm10 = 0. xmm0, xmm2, xmm3, xmm4 are dead (recomputed from 0x3E7328 on).</summary>
        private static byte[] CellTestCave(IntPtr cave, IntPtr back) => Canon ? CellTestCave155(cave, back) : CellTestCave156(cave, back);

        /// <summary>v1.5.6 (0x3E7A8F, back to 0x3E7A97): the same test on v1.5.6's homes. The rect's max is [rbp+0x18] / [rbp+0x1C]
        /// and its min [rsp+0x38] / [rsp+0x3C] (0x3E7A1D / 0x3E7A21 store r12 / r15 there). The cell's width is xmm5 * xmm7, its
        /// height xmm9 * xmm8 - xmm12 (0x3E7AB7 multiplies the same two after the test). Half the view is xmm6, xmm10 = 0.
        /// xmm0, xmm2, xmm3 and xmm4 are dead after the back point (each next written before any read).</summary>
        private static byte[] CellTestCave156(IntPtr cave, IntPtr back)
        {
            var c = new List<byte>();
            c.AddRange(new byte[] { 0x41, 0x0F, 0x28, 0xE7 });                 // movaps xmm4, xmm15
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0x65, 0x18 });           // subss xmm4, [rbp+0x18]    x0 - max x
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x10, 0x44, 0x24, 0x38 });     // movss xmm0, [rsp+0x38]    min x
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5C, 0xC7 });           // subss xmm0, xmm15
            c.AddRange(new byte[] { 0x0F, 0x28, 0xD5 });                       // movaps xmm2, xmm5
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xD7 });                 // mulss xmm2, xmm7          the cell's width
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0xC2 });                 // subss xmm0, xmm2          min x - (x0 + width)
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5F, 0xE0 });                 // maxss xmm4, xmm0
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5F, 0xE2 });           // maxss xmm4, xmm10         dx >= 0
            c.AddRange(new byte[] { 0x41, 0x0F, 0x28, 0xDC });                 // movaps xmm3, xmm12
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0x5D, 0x1C });           // subss xmm3, [rbp+0x1C]    y0 - max y
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x10, 0x44, 0x24, 0x3C });     // movss xmm0, [rsp+0x3C]    min y
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5C, 0xC4 });           // subss xmm0, xmm12
            c.AddRange(new byte[] { 0x41, 0x0F, 0x28, 0xD1 });                 // movaps xmm2, xmm9
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x59, 0xD0 });           // mulss xmm2, xmm8
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5C, 0xD4 });           // subss xmm2, xmm12         the cell's height
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0xC2 });                 // subss xmm0, xmm2          min y - (y0 + height)
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5F, 0xD8 });                 // maxss xmm3, xmm0
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5F, 0xDA });           // maxss xmm3, xmm10         dy >= 0
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xDB });                 // mulss xmm3, xmm3
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xE4 });                 // mulss xmm4, xmm4
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x58, 0xDC });                 // addss xmm3, xmm4
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x51, 0xD3 });                 // sqrtss xmm2, xmm3
            c.AddRange(CellTestNative);                                        // comiss xmm2, xmm6; mov eax, 1
            c.AddRange(Jmp(cave + c.Count, back));
            return c.ToArray();
        }

        private static byte[] CellTestCave155(IntPtr cave, IntPtr back)
        {
            var c = new List<byte>();
            c.AddRange(new byte[] { 0x41, 0x0F, 0x28, 0xE7 });                 // movaps xmm4, xmm15
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0x64, 0x24, 0x38 });     // subss xmm4, [rsp+0x38]    x0 - max x
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x10, 0x45, 0x10 });           // movss xmm0, [rbp+0x10]
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5C, 0xC7 });           // subss xmm0, xmm15
            c.AddRange(new byte[] { 0x0F, 0x28, 0xD5 });                       // movaps xmm2, xmm5
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x59, 0xD0 });           // mulss xmm2, xmm8          the cell's width
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0xC2 });                 // subss xmm0, xmm2          min x - (x0 + width)
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5F, 0xE0 });                 // maxss xmm4, xmm0
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5F, 0xE2 });           // maxss xmm4, xmm10         dx >= 0
            c.AddRange(new byte[] { 0x41, 0x0F, 0x28, 0xDC });                 // movaps xmm3, xmm12
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0x5C, 0x24, 0x3C });     // subss xmm3, [rsp+0x3C]    y0 - max y
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x10, 0x45, 0x14 });           // movss xmm0, [rbp+0x14]
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5C, 0xC4 });           // subss xmm0, xmm12
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x10, 0x55, 0x50 });           // movss xmm2, [rbp+0x50]
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xD6 });                 // mulss xmm2, xmm6
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5C, 0xD4 });           // subss xmm2, xmm12         the cell's height
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0xC2 });                 // subss xmm0, xmm2          min y - (y0 + height)
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5F, 0xD8 });                 // maxss xmm3, xmm0
            c.AddRange(new byte[] { 0xF3, 0x41, 0x0F, 0x5F, 0xDA });           // maxss xmm3, xmm10         dy >= 0
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xDB });                 // mulss xmm3, xmm3
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xE4 });                 // mulss xmm4, xmm4
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x58, 0xDC });                 // addss xmm3, xmm4
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x51, 0xD3 });                 // sqrtss xmm2, xmm3
            c.AddRange(CellTestNative);                                        // comiss xmm2, xmm7; mov eax, 1
            c.AddRange(Jmp(cave + c.Count, back));
            return c.ToArray();
        }

        /// <summary>At 0x3E7297 (rdx = kind, r11d = its tree flag): the rect test (0x3E729D) unless a tree kind sees
        /// FarTreeView or more (0x3E7321, as before).</summary>
        private static byte[] TreeRectCave(IntPtr cave, IntPtr rectTest, IntPtr noTest)
        {
            var c = new List<byte>();
            void Jcc(byte op, IntPtr to)   // 0F op rel32
            {
                c.Add(0x0F);
                c.Add(op);
                c.AddRange(BitConverter.GetBytes(checked((int)(to.ToInt64() - (cave.ToInt64() + c.Count + 4)))));
            }
            c.AddRange(new byte[] { 0x45, 0x85, 0xDB });                       // test r11d, r11d
            Jcc(0x84, rectTest);                                               // jz: not a tree
            c.AddRange(new byte[] { 0x81, 0x7A, 0x64 });                       // cmp dword [rdx+0x64], FarTreeView (view distance)
            c.AddRange(BitConverter.GetBytes(BitConverter.ToInt32(BitConverter.GetBytes(FarTreeView), 0)));
            Jcc(0x82, rectTest);                                               // jb (positive floats order as integers)
            c.AddRange(Jmp(cave + c.Count, noTest));
            return c.ToArray();
        }

        /// <summary>At 0x3E7A3C (rsi = the instance's uv in the node, packed): the height image sample with uv rescaled from
        /// the vertex convention to the sampler's texel one, u' = (u * (w - 1) + 0.5) / w (likewise v with the height), then
        /// back to 0x3E7A63 with the sample in rax as before. Only volatile registers (the call clobbers them anyway).</summary>
        private static byte[] HeightSampleCave(IntPtr cave, IntPtr sampler, IntPtr back)
        {
            var c = new List<byte>();
            const int one = 0xF0, half = 0xF4;        // constants at cave + 0xF0 / 0xF4
            void Rip(byte[] op, int target)          // op [rip + disp32] with the disp to cave + target
            {
                c.AddRange(op);
                c.AddRange(BitConverter.GetBytes(target - (c.Count + 4)));
            }
            c.AddRange(new byte[] { 0x48, 0x8B, 0x44, 0x24, 0x38 });                    // mov rax, [rsp+0x38]
            c.AddRange(new byte[] { 0x48, 0x8B, 0x88, 0x28, 0x08, 0x00, 0x00 });        // mov rcx, [rax+0x828] (the image)
            c.AddRange(new byte[] { 0x66, 0x0F, 0x6E, 0xC6 });                          // movd xmm0, esi (u)
            c.AddRange(new byte[] { 0x48, 0x89, 0xF0, 0x48, 0xC1, 0xE8, 0x20 });        // mov rax, rsi; shr rax, 32
            c.AddRange(new byte[] { 0x66, 0x0F, 0x6E, 0xD8 });                          // movd xmm3, eax (v)
            c.AddRange(new byte[] { 0x0F, 0xB7, 0x41, 0x5C, 0xF3, 0x0F, 0x2A, 0xC8 });  // movzx eax, word [rcx+0x5c]; cvtsi2ss xmm1, eax (w)
            c.AddRange(new byte[] { 0x0F, 0xB7, 0x41, 0x5E, 0xF3, 0x0F, 0x2A, 0xE0 });  // movzx eax, word [rcx+0x5e]; cvtsi2ss xmm4, eax (h)
            c.AddRange(new byte[] { 0x0F, 0x28, 0xD1 });                                // movaps xmm2, xmm1
            Rip(new byte[] { 0xF3, 0x0F, 0x5C, 0x15 }, one);                            // subss xmm2, [one]
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xC2 });                          // mulss xmm0, xmm2
            Rip(new byte[] { 0xF3, 0x0F, 0x58, 0x05 }, half);                           // addss xmm0, [half]
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5E, 0xC1 });                          // divss xmm0, xmm1
            c.AddRange(new byte[] { 0x0F, 0x28, 0xEC });                                // movaps xmm5, xmm4
            Rip(new byte[] { 0xF3, 0x0F, 0x5C, 0x2D }, one);                            // subss xmm5, [one]
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0xDD });                          // mulss xmm3, xmm5
            Rip(new byte[] { 0xF3, 0x0F, 0x58, 0x1D }, half);                           // addss xmm3, [half]
            c.AddRange(new byte[] { 0xF3, 0x0F, 0x5E, 0xDC });                          // divss xmm3, xmm4
            c.AddRange(new byte[] { 0x66, 0x0F, 0x7E, 0xC0, 0x66, 0x0F, 0x7E, 0xDA });  // movd eax, xmm0; movd edx, xmm3
            c.AddRange(new byte[] { 0x48, 0xC1, 0xE2, 0x20, 0x48, 0x09, 0xD0 });        // shl rdx, 32; or rax, rdx
            c.AddRange(new byte[] { 0x49, 0x89, 0xC0 });                                // mov r8, rax (the uv, packed)
            c.AddRange(new byte[] { 0x48, 0x8D, 0x95, 0xE8, 0x01, 0x00, 0x00 });        // lea rdx, [rbp+0x1e8]
            c.AddRange(new byte[] { 0xB8, 0x01, 0x00, 0x00, 0x00, 0x89, 0x44, 0x24, 0x20, 0x44, 0x8B, 0xC8 });   // eax = 1; [rsp+0x20] = 1; r9d = 1
            c.Add(0x48); c.Add(0xB8); c.AddRange(BitConverter.GetBytes(sampler.ToInt64()));   // mov rax, sampler
            c.AddRange(new byte[] { 0xFF, 0xD0 });                                      // call rax
            c.AddRange(Jmp(cave + c.Count, back));
            if (c.Count > one) throw new InvalidOperationException("height sample cave overruns its constants");
            while (c.Count < one) c.Add(0xCC);
            c.AddRange(BitConverter.GetBytes(1f));
            c.AddRange(BitConverter.GetBytes(0.5f));
            return c.ToArray();
        }

        private static void SetKeep(bool keep) => Write(_site, keep ? KeepAll : FreeAsUsual);

        private static void Write(IntPtr at, byte[] code)
        {
            if (at == IntPtr.Zero) return;
            byte[] now = new byte[code.Length];
            Marshal.Copy(at, now, 0, now.Length);
            if (now.SequenceEqual(code)) return;
            VirtualProtect(at, (UIntPtr)code.Length, 0x40, out uint old);
            Marshal.Copy(code, 0, at, code.Length);
            VirtualProtect(at, (UIntPtr)code.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)code.Length);
        }

        protected override void OnEndMission()
        {
            FarTreeGate.Disarm("the mission ended");
            if (_hidden) SetHidden(false);
            if (_changedViews.Count > 0) SetKindView(null, null);   // the kinds are the engine's, shared with every scene
            foreach (var (k, view) in _cappedViews) Marshal.WriteInt32(k + 0x64, view);
            _cappedViews.Clear();
            if (_instance == this) _instance = null;
            foreach (var (at, native, _) in _worldPatches) Write(at, native);   // other scenes: the engine's build as usual
            if (_cellTest != null) Write(_cellTest.Value.At, CellTestNative);
            base.OnEndMission();
        }

        public override void AfterStart()
        {
            SetKeep(false);   // the world scene has loaded: other scenes free their weight images as usual
            Write(_weightsSite, WeightsOnlyNative);
            if (_image != IntPtr.Zero)
            {
                Write(EngineMap.At(AllSeasonsSite), AllSeasonsNative);
                ArmLoadThin(false);
            }
            if (File.Exists(System.IO.Path.Combine(ModulePaths.Own, "flora_kinds_dump.txt"))) DumpKinds();
            Gameplay.World.FloraCostTest.Run(Mission.Scene);   // flora_cost_test=N: N placed trees through the flora system (test)
            try
            {
                // What the load's tree thinning kept (native's, or ours with season_thin_fast=2): the figure to compare the two by.
                IntPtr sp = Mission.Scene == null ? IntPtr.Zero : TerrainLod.ScenePointer(Mission.Scene);
                IntPtr fl = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
                if (fl != IntPtr.Zero && File.Exists(System.IO.Path.Combine(WorldData.Root, $"native_flora_stream_{Mission.SceneName}.txt")))
                {
                    int season = Marshal.ReadInt32(sp + SceneSeason);
                    Log.Info($"flora stream: after the load's thinning ({(BattleSettings.SeasonThinLoad ? "ours, season_thin_fast=2" : "native")}), season {season}: {Gameplay.World.SeasonFlora.TreeCensus(fl, season)}");
                }
            }
            catch (Exception ex)
            {
                Log.Info($"flora stream: tree census failed: {ex.GetType().Name}: {ex.Message}");
            }
            if (!_patched || _buildRecord == null) return;
            string scene = Mission.SceneName;
            string cfg = System.IO.Path.Combine(WorldData.Root, $"native_flora_stream_{scene}.txt");
            if (!File.Exists(cfg)) return;
            try
            {
                foreach (string line in File.ReadAllLines(cfg))
                {
                    string[] kv = line.Split('=');
                    if (kv.Length != 2) continue;
                    string v = kv[1].Trim();
                    switch (kv[0].Trim())
                    {
                        case "layers": _layers = v.Split(',').Where(s => s.Length > 0).Select(int.Parse).ToArray(); break;
                        case "radius": _radius = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "step": _step = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "tree_km2": _treeKm2 = v.Split(',').Where(t => t.Length > 0).Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); break;
                        case "tree_grid": { var g = v.Split(','); _treeNx = int.Parse(g[0]); _treeNy = int.Parse(g[1]); break; }
                        case "tree_node": _treeNode = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "tree_origin": { var g = v.Split(','); _treeX0 = float.Parse(g[0], System.Globalization.CultureInfo.InvariantCulture); _treeY0 = float.Parse(g[1], System.Globalization.CultureInfo.InvariantCulture); break; }
                    }
                }
                // battle_settings flora_radius (metres, 0 = the scene's): the grass square's half-size. The streamed grass is
                // the whole flora cost on the GPU-bound spots (Epicrotea's gate and port: ~5 ms of 17; 150 m instead of 300
                // took ~4.3 ms off at the gate, 2026-10-20) and its rebuilds' frames scale with the square's area.
                if (BattleSettings.FloraRadius > 0f) _radius = BattleSettings.FloraRadius;
                _treeRadius = Math.Max(_radius, BattleSettings.FloraTreeRadius > 0f ? BattleSettings.FloraTreeRadius : _radius);
                _on = _layers.Length > 0;
                Status = _on ? $"on: layers {string.Join(",", _layers)}, radius {_radius:F0} m, step {_step:F0} m" : "off (no layers)";
                Log.Info("flora stream " + Status);
                // battle_settings far_trees_view_m (0 = native's 5,000 m): the whole map's stock trees and shrubs seen only
                // that far (the engine's kind view, +0x64; put back at mission end, so native scenes keep theirs).
                if (BattleSettings.FarTreesViewM > 0f)
                    Log.Info($"flora stream: far trees seen to {BattleSettings.FarTreesViewM:F0} m ({SetKindView("far trees", BattleSettings.FarTreesViewM)} kinds)");
                // flora_edge_fade: kinds that live only inside the square but are seen farther than it reaches -- the cwe_near_
                // tree clones (800 m), and grass-layer kinds seen to 5 km (rock_new_green, dry_leafs_mix_a) -- were cut off at
                // its edge, a step that moved with each re-centring. Seen only to the square's guaranteed reach, they fade
                // with distance (the clones are fading_out) instead.
                // grass_far_band_m: the builder's cwe_far_ grass clones are the grass kinds seen to that distance (their
                // view_distance, set by --grass-far-band); their records build over the square grown to it, and the edge fade
                // caps them there rather than at the grass square.
                if (BattleSettings.GrassFarBandM > _radius)
                {
                    _farGrow = BattleSettings.GrassFarBandM - _radius;
                    Log.Info($"flora stream: grass far band to {BattleSettings.GrassFarBandM:F0} m: {FindFarKinds(BattleSettings.GrassFarBandM)} cwe_far_ kinds, their records over a square {_farGrow:F0} m larger");
                }
                if (BattleSettings.FloraEdgeFade) Log.Info($"flora stream: {CapViews(Math.Max(100f, _radius - 20f), Math.Max(100f, _treeRadius - 20f))} streamed kinds seen only to {Math.Max(100f, _radius - 20f):F0} m, near trees to {Math.Max(100f, _treeRadius - 20f):F0} m (no edge)");
                if (BattleSettings.FloraEdgeGuard)
                    Log.Info($"flora stream: flora_edge_guard: re-centred at {GuardStep():F0} m of offset (grass fades to {GrassView:F0} m, its cells built {GrassView / 2f:F0} m past the square, pad {BattleSettings.FloraEdgeGuardPadM:F0} m)");
            }
            catch (Exception ex)
            {
                Log.Info($"flora stream: {cfg} unreadable ({ex.Message})");
            }
        }

        public override void OnMissionTick(float dt)
        {
            _instance = this;
            _dt = dt;
            if (!_on) return;
            long perfStart = Perf.Start();
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                _on = false;   // optional: off for the session (WorldHealth's failure policy)
                Gameplay.World.WorldHealth.Fail(nameof(FloraStream), e);
            }
            finally
            {
                Perf.Add(nameof(FloraStream), perfStart);
            }
        }

        private void Tick()
        {
            Scene scene = Mission.Scene;
            if (scene == null) return;
            Vec2 at = Gameplay.World.FrameGovernor.Anchor;   // the one anchor: the camera (the player's until it has one)
            if (!at.IsValid)
            {
                // (The governor off: its own camera-or-player position, as before it.)
                at = scene.LastFinalRenderCameraPosition.AsVec2;
                if (Mission.MainAgent != null && at.x == 0f && at.y == 0f) at = Mission.MainAgent.Position.AsVec2;
            }
            if (at.x == 0f && at.y == 0f) return;
            IntPtr sp = TerrainLod.ScenePointer(scene);
            if (sp == IntPtr.Zero) return;
            IntPtr flora = Marshal.ReadIntPtr(sp + SceneFloraSystem);
            IntPtr terrain = Marshal.ReadIntPtr(sp + SceneTerrain);
            if (flora == IntPtr.Zero || terrain == IntPtr.Zero)
            {
                _on = false;
                Log.Info("flora stream: no flora system or terrain; off");
                return;
            }
            if (!_paletteFiled && FloraPalettes.Armed)
            {
                // Flora palettes: their entries filed under a streamed layer the grass gather draws (its +0x152), before the first plan.
                int carrier = _layers.FirstOrDefault(l => l >= 0 && l < 16 && Marshal.ReadIntPtr(terrain + TerrainLayers + l * 8) != IntPtr.Zero
                                                          && Marshal.ReadByte(Marshal.ReadIntPtr(terrain + TerrainLayers + l * 8) + LayerShown) != 0);
                if (!FloraPalettes.Append(sp, flora, carrier, out _)) return;   // the grass gather is running: next frame
                _paletteFiled = true;
            }
            // Where the square should stand: the camera, or (flora_lookahead) ahead of it by up to a step along its travel,
            // so the edge ahead never comes nearer than the square's half-size -- the grass (seen to 150 m) was popping in
            // 80-150 m ahead when the square (200 m) was re-centred only every 120 m of travel (build 46 playtest).
            Vec2 want = at;
            // flora_edge_guard (D072): step and lead short enough that the built grass reaches past its fade from anywhere the
            // camera can stand in the square, and (below) a re-centre too when the camera itself strays that far, as on a turn.
            float guard = BattleSettings.FloraEdgeGuard ? GuardStep() : 0f;
            float step = guard > 0f ? Math.Min(_step, guard) : _step;
            float stepNow = step;
            if (BattleSettings.FloraLookahead)
            {
                if (_lastAt.IsValid && _dt > 1e-4f && _dt < 0.5f)
                {
                    Vec2 v = (at - _lastAt) * (1f / _dt);
                    if (v.Length < 60f) _vel = _vel * 0.9f + v * 0.1f;   // (a teleport is not travel)
                }
                _lastAt = at;
                float speed = _vel.Length;
                if (speed > 1f) want = at + _vel.Normalized() * Math.Min(step, speed * LookaheadSeconds);
                else if (_placed && (at - _centre).Length > step * 0.5f) stepNow = step * 0.5f;   // stopped: back round the camera
            }
            bool strayed = guard > 0f && _placed && FloraEdgeRules.Strayed(at.x - _centre.x, at.y - _centre.y, guard);
            // A jump (a teleport, the autotest's spots, a fast-travel) out of the square being built: that rebuild is for a
            // place the camera left -- dropped, and the square re-planned round the camera now (flora_jump_replan). It ran to
            // its end first, so after a jump of a few km the grass and near trees came a whole rebuild late (the Sargot pairs
            // of build 47: hill_view's dense meadow and conifers not drawn after 10 s).
            if (BattleSettings.FloraJumpReplan && _jobs.Count > 0 && !_hidden && _placed && (at - _centre).Length > _radius)
            {
                _jobs.Clear();
                _placed = false;
                Log.Info($"flora stream: the camera left the square being built (({_centre.x:F0},{_centre.y:F0}) -> ({at.x:F0},{at.y:F0})): re-planned there");
            }
            if (_popOn)
            {
                _popFrame++;   // (grasspop_shots: frames counted from here, every tick that reaches it)
                if (_jobs.Count == 0 && !_hidden && PopWait(at)) return;   // a shot pending: no plan this frame
            }
            if (_jobs.Count == 0 && !_hidden && (!_placed || (want - _centre).Length > stepNow || strayed))
            {
                if (_popOn && _placed && _popState == 0 && _popLeft > 0)
                {
                    // grasspop_shots: the "before" shot of this re-centre, 2 frames before the plan (no new record drawn in it)
                    _popNo++;
                    _popLeft--;
                    PopShot("a", at);
                    _popFrameA = _popFrame;
                    _popState = 1;
                    _popWait = 2;
                    return;
                }
                if (_popState == 1) _popState = 2;   // the plan below: the rebuild the pair brackets
                at = want;
                _centre = at;
                _placed = true;
                float[] rect = { at.x - _radius, at.y - _radius, at.x + _radius, at.y + _radius };
                Marshal.Copy(rect, 0, sp + SceneFloraRect, 4);
                _treeGrow = TreeGrow(at);
                foreach (int layer in _layers) Plan(flora, layer);
                _cycleMs = 0;
                _cycleMax = 0;
                _slowMs = 0;
                _cycleFrames = 0;
                _records = 0;
            }
            if (_jobs.Count == 0) return;
            // The frame governor's flora grant: a record (unsplittable) starts only when the grant covers its usual cost (or
            // after a few refused frames), and more follow while they fit, so a rebuild spreads over frames.
            _sw.Restart();
            // flora_record_estimate_by_layer: the governor is asked with the next record's own cost (by its flora manager, one per
            // kind, stable across re-centres), not one mean of all records. Each rebuild has one record of 5-20 ms (690 rebuilds
            // in the 11-11/12 runs: 667 in 5-20 ms, the layer varies by world) against ~1-2 ms for the rest, so with the mean it
            // started unforced and shared a frame with a settlement piece's forced start (relay audit 11-12 item 3).
            // With its own estimate it waits for a forced start, which has the frame to itself.
            bool byLayer = BattleSettings.FloraRecordEstimateByLayer;
            if (!Gameplay.World.FrameGovernor.MayStart(Gameplay.World.FrameGovernor.Slice.Flora, byLayer ? Estimate(_jobs.Peek().Manager) : _recordMs)) return;
            double grant = Gameplay.World.FrameGovernor.Grant(Gameplay.World.FrameGovernor.Slice.Flora);
            while (_jobs.Count > 0)
            {
                // Not built while the engine's grass gather is still running: the record stays queued for next frame.
                double r0 = _sw.Elapsed.TotalMilliseconds;
                var job = _jobs.Peek();
                if (!BuildRecord(flora, terrain, job)) break;
                _jobs.Dequeue();
                _records++;
                double one = _sw.Elapsed.TotalMilliseconds - r0;
                if (one > _slowMs) { _slowMs = one; _slowLayer = job.Layer; }
                _recordMs = _recordMs * 0.8 + one * 0.2;
                _recordCost[job.Manager] = _recordCost.TryGetValue(job.Manager, out double was) ? Math.Max(one, was * 0.75) : one;
                double next = !byLayer ? _recordMs : _jobs.Count > 0 ? Estimate(_jobs.Peek().Manager) : 0.0;
                if (_sw.Elapsed.TotalMilliseconds + next > grant) break;
            }
            double ms = _sw.Elapsed.TotalMilliseconds;
            Gameplay.World.FrameGovernor.Spent(Gameplay.World.FrameGovernor.Slice.Flora, ms);
            if (_jobs.Count > 0) Gameplay.World.FrameGovernor.Want(Gameplay.World.FrameGovernor.Slice.Flora, FrameBudgetMs);
            _cycleMs += ms;
            _cycleMax = Math.Max(_cycleMax, ms);
            _cycleFrames++;
            MaxFrameMs = Math.Max(MaxFrameMs, ms);
            if (_jobs.Count == 0)
            {
                if (_popState == 2)
                {
                    // grasspop_shots: the rebuild is done; "after" 2 frames on, then a control the same gap later
                    _popState = 3;
                    _popWait = 2;
                }
                Rebuilds++;
                BuiltAround = _centre;
                if (Rebuilds <= 5 || Rebuilds % 20 == 0 || _cycleMax > 50)
                    Log.Info($"flora stream: grass rebuilt around ({_centre.x:F0},{_centre.y:F0}) in {_cycleMs:F1} ms over {_cycleFrames} frames, {_records} records (most in a frame {_cycleMax:F1} ms, the slowest record {_slowMs:F1} ms in layer {_slowLayer}; rebuild {Rebuilds})");
            }
        }

        // "grasspop_shots[:N]" (autotest only; off unless named): the grass pop-in at the square's edge, seen. At each of
        // the next N re-centres: shot a 2 frames before the plan, shot b 2 frames after the rebuild's last record, shot c
        // the same frame gap after b with no rebuild between (the control for the camera's own movement). The next plan
        // waits for c. screens/grasspop_NNN_{a,b,c}.png; one log line per shot with the camera and the square's centre.
        private readonly bool _popOn = AutoTest.Arguments.Any(a => a == "grasspop_shots" || a.StartsWith("grasspop_shots:"));
        private int _popLeft = PopCount();
        private int _popState;   // 0 idle, 1 a taken (the plan waits 2 frames), 2 rebuilding, 3 b pending, 4 c pending
        private int _popWait, _popGap, _popNo, _popFrame, _popFrameA;

        private static int PopCount()
        {
            string a = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("grasspop_shots:"));
            return a != null && int.TryParse(a.Substring("grasspop_shots:".Length), out int n) ? Math.Max(1, n) : 12;
        }

        /// <summary>grasspop_shots' waits (only while no rebuild is queued); true = hold this frame (no plan).</summary>
        private bool PopWait(Vec2 at)
        {
            if (_popState == 1) { if (_popWait-- > 0) return true; return false; }
            if (_popState == 3)
            {
                if (_popWait-- > 0) return true;
                _popGap = _popFrame - _popFrameA;   // a -> b in frames: the control c comes as far after b
                PopShot("b", at);
                _popState = 4;
                _popWait = _popGap - 1;
                return true;
            }
            if (_popState == 4)
            {
                if (_popWait-- > 0) return true;
                PopShot("c", at);
                _popState = 0;
                return true;
            }
            return false;
        }

        private void PopShot(string tag, Vec2 at)
        {
            string name = $"grasspop_{_popNo:D3}_{tag}";
            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(WorldData.Root, "screens", name + ".png"));
            Vec3 cam = Mission.Scene.LastFinalRenderCameraPosition;
            Log.Info($"flora stream: grasspop {name} at frame {_popFrame}, camera ({cam.x:F1},{cam.y:F1},{cam.z:F1}), anchor ({at.x:F1},{at.y:F1}), "
                     + $"square centre ({_centre.x:F1},{_centre.y:F1}), records last rebuild {_records}, gap {_popGap} frames, far band {_farGrow:F0} m");
        }

        /// <summary>Tests only (frame-budget A/Bs): all flora hidden, or put back. Hiding empties every streamed record
        /// (grass and the cwe_near_ trees and shrubs: rebuilt over an off-map rect, as a season change empties the old
        /// season) and turns the whole-map trees' and shrubs' view distance (kind +0x64) down to 1 m, keeping the old
        /// values (those records cannot be rebuilt: their load-time tree groups would be lost). Showing puts the view
        /// distances back and re-plans the streamed records around the camera. The records are rebuilt over the next
        /// frames (6 ms a frame); <see cref="Pending"/> is 0 when done. Returns false when the stream is off.</summary>
        public static bool SetHidden(bool hidden)
        {
            FloraStream f = _instance;
            if (f == null || !f._on || f._hidden == hidden) return f != null && f._on;
            IntPtr sp = TerrainLod.ScenePointer(f.Mission.Scene);
            IntPtr flora = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
            if (flora == IntPtr.Zero) return false;
            f._hidden = hidden;
            f._jobs.Clear();
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            long kindCount = (Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8;
            if (hidden)
            {
                int season = Marshal.ReadInt32(Marshal.ReadIntPtr(flora + FloraScene) + SceneSeason);
                foreach (int layer in f._layers) f.Plan(flora, layer, season, true);
                f._treeViews.Clear();
                for (int i = 0; i < kindCount; i++)
                {
                    IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                    int view = Marshal.ReadInt32(k + 0x64);
                    if ((Marshal.ReadInt32(k + 0x60) & TreeFlag) == 0 || BitConverter.ToSingle(BitConverter.GetBytes(view), 0) < FarTreeView) continue;
                    f._treeViews.Add((k, view));
                    Marshal.WriteInt32(k + 0x64, BitConverter.ToInt32(BitConverter.GetBytes(1f), 0));
                }
            }
            else
            {
                foreach (var (k, view) in f._treeViews) Marshal.WriteInt32(k + 0x64, view);
                f._treeViews.Clear();
                f._placed = false;   // the next tick re-plans every streamed layer around the camera
            }
            Log.Info($"flora stream: flora {(hidden ? "hidden" : "shown")} ({f._jobs.Count} records queued, {f._treeViews.Count} whole-map tree kinds' view distance at 1 m)");
            return true;
        }

        /// <summary>Tests (frame-budget A/Bs): the streamed records of one sort emptied ("grass" or "near trees", rebuilt
        /// over an off-map rect, as SetHidden does for all), or (null) every streamed record re-planned around the camera.
        /// Rebuilt over the next frames; <see cref="Pending"/> is 0 when done.</summary>
        public static bool EmptyStreamed(string which)
        {
            FloraStream f = _instance;
            if (f == null || !f._on || f._hidden) return false;
            IntPtr sp = TerrainLod.ScenePointer(f.Mission.Scene);
            IntPtr flora = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
            if (flora == IntPtr.Zero) return false;
            f._jobs.Clear();
            if (which == null) { f._placed = false; return true; }
            int season = Marshal.ReadInt32(Marshal.ReadIntPtr(flora + FloraScene) + SceneSeason);
            foreach (int layer in f._layers) f.Plan(flora, layer, season, true, which == "near trees");
            return true;
        }

        private static float _radiusKept = -1f;

        /// <summary>Tests: the streamed flora square's half-size set to <paramref name="metres"/> (null: back to the
        /// scene's), re-planned around the camera at once.</summary>
        public static bool SetRadius(float? metres)
        {
            FloraStream f = _instance;
            if (f == null || !f._on || f._hidden) return false;
            if (_radiusKept < 0f) _radiusKept = f._radius;
            f._radius = metres ?? _radiusKept;
            f._jobs.Clear();
            f._placed = false;
            return true;
        }

        private static readonly List<(IntPtr Kind, int View)> _changedViews = new List<(IntPtr, int)>();

        /// <summary>Tests (frame-budget A/Bs): the flora kinds picked by <paramref name="which"/> ("far trees": tree kinds
        /// seeing 2000 m or more, the stock whole-map trees and shrubs; "near trees": tree kinds seeing less, the streamed
        /// cwe_near_ clones; "grass": the kinds without the tree flag) seen only to <paramref name="metres"/> (1 = off);
        /// null puts every changed view distance back. Returns the kinds changed.</summary>
        public static int SetKindView(string which, float? metres)
        {
            if (_image == IntPtr.Zero) return 0;
            if (metres == null)
            {
                foreach (var (k, view) in _changedViews) Marshal.WriteInt32(k + 0x64, view);
                int n = _changedViews.Count;
                _changedViews.Clear();
                return n;
            }
            if (_changedViews.Count > 0) SetKindView(null, null);
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            if (kinds == IntPtr.Zero) return 0;
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            long kindCount = (Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8;
            for (int i = 0; i < kindCount; i++)
            {
                IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                int view = Marshal.ReadInt32(k + 0x64);
                bool tree = (Marshal.ReadInt32(k + 0x60) & TreeFlag) != 0;
                bool far = BitConverter.ToSingle(BitConverter.GetBytes(view), 0) >= FarTreeView;
                bool pick = which == "far trees" ? tree && far : which == "near trees" ? tree && !far : which == "grass" && !tree;
                if (!pick) continue;
                _changedViews.Add((k, view));
                Marshal.WriteInt32(k + 0x64, BitConverter.ToInt32(BitConverter.GetBytes(metres.Value), 0));
            }
            return _changedViews.Count;
        }

        /// <summary>The square's kinds seen farther than <paramref name="metres"/> -- tree kinds under the far-tree view (the
        /// streamed cwe_near_ clones) and kinds without the tree flag (grass layers: all streamed) -- seen only that far.
        /// Kept to be put back at mission end. Returns the kinds changed.</summary>
        /// <summary>The near trees' square growth round <paramref name="at"/>: flora_tree_radius minus the grass square's, shrunk
        /// in 20 m steps until the trees the builder expects in it (tree_km2 over the nodes it covers) fit flora_tree_budget.
        /// In dense woods a grown square placed several times the instances of the grass square, and a 400 m one crashed the
        /// game at mid_woods (build 51, 93 % woods round it); in open country it keeps its full size.</summary>
        private float TreeGrow(Vec2 at)
        {
            float grow = Math.Max(0f, _treeRadius - _radius);
            int budget = BattleSettings.FloraTreeBudget;
            if (grow <= 0f || budget <= 0 || _treeKm2.Length != _treeNx * _treeNy || _treeKm2.Length == 0) return grow;
            float full = grow;
            while (grow > 0f && ExpectedTrees(at, _radius + grow) > budget) grow -= 20f;
            grow = Math.Max(0f, grow);
            if (grow < full)
                Log.Info($"flora stream: near-tree square {_radius + grow:F0} m (not {_treeRadius:F0}): {ExpectedTrees(at, _treeRadius):F0} trees expected at full size, budget {budget}");
            return grow;
        }

        /// <summary>The near trees the builder expects in the square of half-size r round at (tree_km2 x the overlap area).</summary>
        private double ExpectedTrees(Vec2 at, float r)
        {
            double n = 0;
            int i0 = Math.Max(0, (int)Math.Floor((at.y - r - _treeY0) / _treeNode)), i1 = Math.Min(_treeNy - 1, (int)Math.Floor((at.y + r - _treeY0) / _treeNode));
            int j0 = Math.Max(0, (int)Math.Floor((at.x - r - _treeX0) / _treeNode)), j1 = Math.Min(_treeNx - 1, (int)Math.Floor((at.x + r - _treeX0) / _treeNode));
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                {
                    double ox = Math.Min(at.x + r, _treeX0 + (j + 1) * _treeNode) - Math.Max(at.x - r, _treeX0 + j * _treeNode);
                    double oy = Math.Min(at.y + r, _treeY0 + (i + 1) * _treeNode) - Math.Max(at.y - r, _treeY0 + i * _treeNode);
                    if (ox > 0 && oy > 0) n += _treeKm2[i * _treeNx + j] * ox * oy / 1e6;
                }
            return n;
        }

        /// <summary>The grass far band's kinds (grass_far_band_m): grass kinds (not tree-flagged) whose view is that distance.</summary>
        private readonly HashSet<IntPtr> _farKinds = new HashSet<IntPtr>();
        private float _farGrow;             // the grass square's growth for the far band's records (0 = no band)

        private int FindFarKinds(float metres)
        {
            _farKinds.Clear();
            if (_image == IntPtr.Zero) return 0;
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            if (kinds == IntPtr.Zero) return 0;
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            long kindCount = (Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8;
            for (int i = 0; i < kindCount; i++)
            {
                IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                if ((Marshal.ReadInt32(k + 0x60) & TreeFlag) != 0) continue;
                float v = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(k + 0x64)), 0);
                if (Math.Abs(v - metres) <= 0.5f) _farKinds.Add(k);
            }
            if (_farKinds.Count == 0) _farGrow = 0f;   // a world built without --grass-far-band: nothing to grow
            return _farKinds.Count;
        }

        /// <summary>How far the streamed grass is seen: its kinds' fade end (flora_edge_fade caps them at the square less 20 m;
        /// without it, native grass views are 150 m).</summary>
        private float GrassView => BattleSettings.FloraEdgeFade ? Math.Max(100f, _radius - 20f) : 150f;

        private float GuardStep() => FloraEdgeRules.GuardStep(_radius, GrassView, BattleSettings.FloraEdgeGuardPadM);

        private int CapViews(float metres, float treeMetres)
        {
            if (_image == IntPtr.Zero) return 0;
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            if (kinds == IntPtr.Zero) return 0;
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            long kindCount = (Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8;
            int cap = BitConverter.ToInt32(BitConverter.GetBytes(metres), 0), treeCap = BitConverter.ToInt32(BitConverter.GetBytes(treeMetres), 0);
            var already = new HashSet<IntPtr>(_changedViews.Select(c => c.Kind));   // far trees set by far_trees_view_m: theirs
            for (int i = 0; i < kindCount; i++)
            {
                IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                if (already.Contains(k)) continue;
                int view = Marshal.ReadInt32(k + 0x64);
                float v = BitConverter.ToSingle(BitConverter.GetBytes(view), 0);
                bool tree = (Marshal.ReadInt32(k + 0x60) & TreeFlag) != 0;
                bool far = _farGrow > 0f && _farKinds.Contains(k);
                float reach = tree ? treeMetres : far ? Math.Max(100f, _radius + _farGrow - 20f) : metres;
                if (v <= reach || (tree && v >= FarTreeView)) continue;   // within reach already, or a whole-map tree
                _cappedViews.Add((k, view));
                Marshal.WriteInt32(k + 0x64, tree ? treeCap : far ? BitConverter.ToInt32(BitConverter.GetBytes(reach), 0) : cap);
            }
            return _cappedViews.Count;
        }

        /// <summary>Flora palettes: their records' managers that hold instances, and how far past the square a slot's node may lie and still be built.</summary>
        private readonly HashSet<IntPtr> _paletteBuilt = new HashSet<IntPtr>();
        private const float PaletteMargin = 50f;
        private bool _paletteFiled;
        private const int TerrainLayers = 0x80, LayerShown = 0x152;

        private const double FrameBudgetMs = 6.0;
        /// <summary>A grass record's usual build time (ms, a running mean): the governor's estimate for the next one.</summary>
        private double _recordMs = 1.0;
        /// <summary>Each flora manager's (kind's) record cost, ms: the last build, or 3/4 of the remembered one if that was
        /// higher (a heavy record stays known as heavy), for flora_record_estimate_by_layer. Unknown: the running mean.</summary>
        private readonly System.Collections.Generic.Dictionary<IntPtr, double> _recordCost = new System.Collections.Generic.Dictionary<IntPtr, double>();
        private double Estimate(IntPtr manager) => _recordCost.TryGetValue(manager, out double ms) ? ms : _recordMs;
        private readonly Queue<(int Layer, IntPtr Manager, IntPtr Record, bool Empty, float Grow)> _jobs = new Queue<(int, IntPtr, IntPtr, bool, float)>();

        /// <summary>Records still queued (a season re-plan is done when this is 0).</summary>
        public int Pending => _jobs.Count;
        public bool On => _on;

        /// <summary>A season change (Gameplay/World/SeasonSwitch): every streamed layer re-planned for the scene's current
        /// season (+0x342C) around the current centre, a few records a frame.</summary>
        public int ReplanAll()
        {
            Replans++;
            LastReplanQueued = 0;
            LastReplanTrees = 0;
            if (!_on) return 0;
            IntPtr sp = TerrainLod.ScenePointer(Mission.Scene);
            IntPtr flora = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
            if (flora == IntPtr.Zero) return 0;
            int before = _jobs.Count;
            _plannedTrees = 0;
            foreach (int layer in _layers) Plan(flora, layer);
            LastReplanTrees = _plannedTrees;
            return LastReplanQueued = _jobs.Count - before;
        }

        /// <summary>Tests (play:seasons, R-97): <see cref="ReplanAll"/> calls this session, and the last one's records queued (all
        /// kinds, then the near tree and shrub kinds among them). 0 after a season switch = the new season has no records to build
        /// (flora_all_seasons=0: the load registers its own season's only).</summary>
        public static int Replans { get; private set; }
        public static int LastReplanQueued { get; private set; }
        public static int LastReplanTrees { get; private set; }
        private int _plannedTrees;

        /// <summary>A season change: the old season's streamed records rebuilt over an off-map rect, so their instances
        /// go (the engine keeps every season's managers; only the current one is drawn, but the old one's grass stays in
        /// memory, ~0.4 GB at native density).</summary>
        public int EmptySeason(int nativeSeason)
        {
            if (!_on) return 0;
            IntPtr sp = TerrainLod.ScenePointer(Mission.Scene);
            IntPtr flora = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
            if (flora == IntPtr.Zero) return 0;
            int before = _jobs.Count;
            foreach (int layer in _layers) Plan(flora, layer, nativeSeason, true);
            return _jobs.Count - before;
        }

        /// <summary>Queues one layer's records for the current season, but the whole-map trees and shrubs.</summary>
        private void Plan(IntPtr flora, int layer) => Plan(flora, layer, -1, false);

        private void Plan(IntPtr flora, int layer, int seasonOverride, bool empty) => Plan(flora, layer, seasonOverride, empty, null);

        /// <param name="tree">null: every streamed kind; true: only the tree kinds (the cwe_near_ clones); false: only grass.</param>
        private void Plan(IntPtr flora, int layer, int seasonOverride, bool empty, bool? tree)
        {
            IntPtr scene = Marshal.ReadIntPtr(flora + FloraScene);
            int season = seasonOverride >= 0 ? seasonOverride : Marshal.ReadInt32(scene + SceneSeason);
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            long kindCount = (Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8;
            IntPtr list = flora + (season + 0x10C) * 0x20;
            IntPtr e0 = Marshal.ReadIntPtr(list), e1 = Marshal.ReadIntPtr(list + 8);
            // BuildFlora first drops the layer's tree groups (0x3EF310 on +0x88). Those are copies of the tree instances
            // made once at load (0x3E8950 -> 0x3EEC70, then a proximity pass); record builds never add to them. Dropping
            // them here would lose the whole-map trees' entries for good, so they stay as the load made them.
            for (IntPtr at = e0; at.ToInt64() < e1.ToInt64(); at += 8)
            {
                IntPtr entry = Marshal.ReadIntPtr(at);
                if (entry == IntPtr.Zero || Marshal.ReadInt32(entry + 0x30) != layer) continue;
                IntPtr manager = Marshal.ReadIntPtr(entry), record = Marshal.ReadIntPtr(entry + 8);
                if (manager == IntPtr.Zero || record == IntPtr.Zero) continue;
                if (FloraPalettes.SlotOf(record, out int slot))
                {
                    // A flora palette slot (grass only): built with layer 16 + slot (the mask caves' palette table) where the slot has a
                    // mask near the square; emptied once when it no longer has, or when its season goes.
                    if (tree == true) continue;
                    bool near = !empty && FloraPalettes.Near(slot, _centre.x, _centre.y, _radius + PaletteMargin);
                    if (near)
                    {
                        _paletteBuilt.Add(manager);
                        _jobs.Enqueue((16 + slot, manager, record, false, 0f));
                    }
                    else if (_paletteBuilt.Remove(manager)) _jobs.Enqueue((16 + slot, manager, record, true, 0f));
                    continue;
                }
                int kind = Marshal.ReadInt32(record);
                if (kind == -1) continue;
                if (kind < 0) kind = 0;
                if (kind >= kindCount) kind = (int)kindCount - 1;
                IntPtr k = Marshal.ReadIntPtr(kb + kind * 8);
                // The whole-map trees and shrubs keep what the load placed; their cwe_near_ clones (short view) stream.
                if ((Marshal.ReadInt32(k + 0x60) & TreeFlag) != 0 && BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(k + 0x64)), 0) >= FarTreeView) continue;
                bool isTree = (Marshal.ReadInt32(k + 0x60) & TreeFlag) != 0;
                if (tree.HasValue && isTree != tree.Value) continue;
                if (isTree) _plannedTrees++;   // (a count for tests only)
                // flora_tree_radius: the near trees' and shrubs' records are built over a square that much larger.
                // grass_far_band_m: the far band's grass clones over the square grown to the band's edge.
                _jobs.Enqueue((layer, manager, record, empty, isTree ? _treeGrow : (_farGrow > 0f && _farKinds.Contains(k)) ? _farGrow : 0f));
            }
        }


        // The flora render task (flora+0x2328, vtable 0xB18690; slot 13 = 0x523590) gathers each manager's instances
        // into per-mesh draw buckets on a worker thread (job 0x3F0E00 -> 0x3E52C0), without a lock: it walks the
        // manager's cells (+0x158, their mesh maps at +0xF8) and its chunks (hash map +0x128..+0x138, built lazily by
        // 0x3E1E30). A record build (0x3E6950) and the chunk drop (0x3E2280) free and remake those. Rebuilt while a
        // gather ran -- the grass stream's moving rect, a teleport, a season switch -- the gather walked freed nodes,
        // kept pushing 32-byte records into one bucket vector (grown by 0x3F00C0) and the engine stopped on the 2 GB
        // doubling (out-of-memory stop at Native+0x7161F4; the 4x fast-horse ride, 2026-10-19). So a manager is fenced
        // first: its byte +0x160 (set to 1 at construction, 0x3E1FE6; the gather skips a manager while it is 0,
        // 0x3E535E) cleared, then any gather already in flight waited out -- the task's byte +0x18 is 0 from its
        // submission (slot 16, 0x2C830) to its completion (slot 15, 0x2C7A0) -- and only then rebuilt.
        private const int FloraRenderTask = 0x2328, TaskDone = 0x18, ManagerDrawn = 0x160;
        private const double GatherWaitMs = 8.0;
        /// <summary>Records whose build found the grass gather running (and waited), and those put off to the next
        /// frame because it was still running after <see cref="GatherWaitMs"/>.</summary>
        public static int GatherWaits { get; private set; }
        public static int GatherDeferred { get; private set; }
        public static double GatherWaitMaxMs { get; private set; }

        /// <summary>One record rebuilt within the flora rect, then its manager's render chunks dropped -- false (nothing
        /// done) when the engine's grass gather was still running.</summary>
        private static bool BuildRecord(IntPtr flora, IntPtr terrain, (int Layer, IntPtr Manager, IntPtr Record, bool Empty, float Grow) job)
        {
            IntPtr task = Marshal.ReadIntPtr(flora + FloraRenderTask);
            byte drawn = Marshal.ReadByte(job.Manager + ManagerDrawn);
            Marshal.WriteByte(job.Manager + ManagerDrawn, 0);
            System.Threading.Thread.MemoryBarrier();
            if (task != IntPtr.Zero && Marshal.ReadByte(task + TaskDone) == 0)
            {
                GatherWaits++;
                var wait = Stopwatch.StartNew();
                while (Marshal.ReadByte(task + TaskDone) == 0 && wait.Elapsed.TotalMilliseconds < GatherWaitMs) System.Threading.Thread.SpinWait(64);
                GatherWaitMaxMs = Math.Max(GatherWaitMaxMs, wait.Elapsed.TotalMilliseconds);
                if (Marshal.ReadByte(task + TaskDone) == 0)
                {
                    GatherDeferred++;
                    Marshal.WriteByte(job.Manager + ManagerDrawn, drawn);
                    return false;
                }
            }
            try
            {
                Build(flora, terrain, job);
            }
            finally
            {
                System.Threading.Thread.MemoryBarrier();
                Marshal.WriteByte(job.Manager + ManagerDrawn, drawn);
            }
            return true;
        }

        [DllImport("kernel32")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);

        private static bool Read(IntPtr at, byte[] into, int n) =>
            at.ToInt64() > 0x10000 && ReadProcessMemory(GetCurrentProcess(), at, into, (IntPtr)n, out IntPtr got) && got.ToInt64() == n;

        private static long Ptr(byte[] b, int o) => BitConverter.ToInt64(b, o);

        /// <summary>The pairs' flora census ("floracensus", AutoTestPair): the records the grass gather holds in any scene, the native
        /// half's too (no stream needed), as BucketReport reads them. The total, and the largest groups of 8 consecutive vectors (a
        /// view's 8 LODs: 512 = 2 frames x 32 views x 8): the main view's instances drawn from this camera, to set native's on-screen
        /// flora against ours at the same eye (build 62's retest: ours looked far denser where the layers' own figures say sparser).
        /// With the eye (scene space): the largest group's records by LOD and by ground distance from it, a record's first three
        /// floats being its position (the gather 0x3E6090 measures each record's distance to the camera from them). A native
        /// scene's terrain ends about a kilometre out and ours runs to the horizon, so the near bands are what compares.</summary>
        public static string Census(Scene scene, Vec3? eye = null, float yawDeg = 0f, float halfViewDeg = 0f)
        {
            IntPtr sp = scene == null ? IntPtr.Zero : TerrainLod.ScenePointer(scene);
            IntPtr flora = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
            if (flora == IntPtr.Zero) return "no flora system";
            IntPtr task = Marshal.ReadIntPtr(flora + FloraRenderTask);
            var head = new byte[0x20];
            if (task == IntPtr.Zero || !Read(task + 0xD0, head, 0x18)) return "render task unreadable";
            long b0 = Ptr(head, 0), b1 = Ptr(head, 8);
            int buckets = (int)Math.Max(0, Math.Min(100000, (b1 - b0) / 8));
            var groups = new long[0x200 / 8];
            var vectors = new List<(int V, long At, long N, long Mesh, int Bucket)>();
            long total = 0;
            int holders = 0;
            var list = new byte[buckets * 8];
            var arr = new byte[0x200 * 0x20];
            if (buckets > 0 && Read(new IntPtr(b0), list, list.Length))
            {
                for (int i = 0; i < buckets; i++)
                {
                    long bucket = Ptr(list, i * 8);
                    if (!Read(new IntPtr(bucket + 0x10), head, 0x10)) continue;
                    long p0 = Ptr(head, 0), p1 = Ptr(head, 8);
                    int pairs = (int)Math.Max(0, Math.Min(4096, (p1 - p0) / 16));
                    var pl = new byte[pairs * 16];
                    if (pairs == 0 || !Read(new IntPtr(p0), pl, pl.Length)) continue;
                    for (int k = 0; k < pairs; k++)
                    {
                        long holder = Ptr(pl, k * 16 + 8), mesh = Ptr(pl, k * 16);
                        if (!Read(new IntPtr(holder + 0x18), head, 8) || !Read(new IntPtr(Ptr(head, 0) + 0x10), arr, arr.Length)) continue;
                        holders++;
                        for (int v = 0; v < 0x200; v++)
                        {
                            long vb = Ptr(arr, v * 0x20), ve = Ptr(arr, v * 0x20 + 8), vc = Ptr(arr, v * 0x20 + 0x10);
                            if (vb == 0 || ve < vb || vc < ve) continue;
                            long n = (ve - vb) / 32;
                            total += n;
                            groups[v / 8] += n;
                            if (n > 0) vectors.Add((v, vb, n, mesh, i));
                        }
                    }
                }
            }
            var top = Enumerable.Range(0, groups.Length).OrderByDescending(g => groups[g]).Take(4).Where(g => groups[g] > 0).ToList();
            string text = $"{buckets} buckets, {holders} mesh holders, {total} records held; largest view groups " + string.Join(", ", top.Select(g => $"#{g} {groups[g]}"));
            if (eye == null || top.Count == 0) return text;
            int main = top[0];
            float[] edges = { 25f, 50f, 100f, 200f, 400f };
            var lod = new long[8];
            var band = new long[edges.Length + 1];
            var rec = new byte[0x20 * 4096];
            float ex = eye.Value.x, ey = eye.Value.y;
            var near = new Dictionary<long, long>();   // per bucket key: its records within 50 m
            var nearIn = new Dictionary<long, SortedDictionary<int, long>>();   // and by bucket (one per season entry)
            var distinct = new HashSet<(long, int, int, int)>();   // (key, position to the cm): records filed twice share one
            // The view wedge (S1's names census: our near records 0.7-1.4 x what our layers place in the whole 50 m disc, native's
            // 0.45-0.48, where a 91 deg view is a quarter of it: records are gathered by chunk, ours 200-400 m, so a near count takes
            // in what stands behind the camera too). In the wedge: within the horizontal half-angle of the camera's compass yaw.
            double yr = yawDeg * Math.PI / 180.0;
            float fx = (float)Math.Sin(yr), fy = (float)Math.Cos(yr), cosHalf = (float)Math.Cos(halfViewDeg * Math.PI / 180.0);
            bool wedge = halfViewDeg > 0f;
            var inView = new long[edges.Length + 1];
            var nearView = new Dictionary<long, long>();
            foreach (var (v, at, n, mesh, bi) in vectors)
            {
                if (v / 8 != main) continue;
                lod[v % 8] += n;
                for (long done = 0; done < n; )
                {
                    int take = (int)Math.Min(4096, n - done);
                    if (!Read(new IntPtr(at + done * 32), rec, take * 32)) break;
                    for (int q = 0; q < take; q++)
                    {
                        float dx = BitConverter.ToSingle(rec, q * 32) - ex, dy = BitConverter.ToSingle(rec, q * 32 + 4) - ey;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        int b = 0;
                        while (b < edges.Length && d > edges[b]) b++;
                        band[b]++;
                        if (wedge && d > 0f && (dx * fx + dy * fy) / d >= cosHalf)
                        {
                            inView[b]++;
                            if (b < 2) nearView[mesh] = (nearView.TryGetValue(mesh, out long cv) ? cv : 0) + 1;
                        }
                        if (b < 2)
                        {
                            near[mesh] = (near.TryGetValue(mesh, out long c) ? c : 0) + 1;
                            if (!nearIn.TryGetValue(mesh, out var per)) nearIn[mesh] = per = new SortedDictionary<int, long>();
                            per[bi] = (per.TryGetValue(bi, out long cb) ? cb : 0) + 1;
                            distinct.Add((mesh, (int)Math.Round(dx * 100f), (int)Math.Round(dy * 100f),
                                          (int)Math.Round(BitConverter.ToSingle(rec, q * 32 + 8) * 100f)));
                        }
                    }
                    done += take;
                }
            }
            return text + $"; group #{main} by LOD " + string.Join("/", lod) + "; by ground distance from the eye " +
                   string.Join(", ", Enumerable.Range(0, band.Length).Select(b => (b < edges.Length ? $"<{edges[b]:F0} m " : $">{edges[edges.Length - 1]:F0} m ") + band[b])) +
                   $"; within 50 m {band[0] + band[1]} records at {distinct.Count} distinct (kind, position)" +
                   (wedge ? $"; in the view (yaw {yawDeg:F1}, half-angle {halfViewDeg:F1}) <25 m {inView[0]}, <50 m {inView[1]}, <100 m {inView[2]}, <200 m {inView[3]}; " +
                            "in the view within 50 m by kind " + string.Join(", ", nearView.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{KindName(kv.Key)} {kv.Value}")) : "") +
                   "; within 50 m by kind " + string.Join(", ", near.OrderByDescending(kv => kv.Value).Take(12).Select(kv =>
                       $"{KindName(kv.Key)} {kv.Value} (buckets " + string.Join(" ", nearIn[kv.Key].Select(q => $"{q.Key}:{q.Value}")) + ")"));
        }

        // The census's kinds: a bucket's key is named only when its vtable is an engine mesh's (a resource mesh's, read once) or a
        // meta mesh's (rglMeta_mesh, vtable +0xB01348 by its RTTI: S1's dry census, every key), so a wrong guess about what the key
        // is prints its address and the vtable's offset in the engine instead of calling into it. The wrappers are kept: a finalized
        // one would release the engine's reference.
        private const long MetaMeshVtable = 0xB01348;
        private static readonly ConstructorInfo MeshCtor = typeof(Mesh).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(UIntPtr) }, null);
        private static readonly ConstructorInfo MetaMeshCtor = typeof(MetaMesh).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(UIntPtr) }, null);
        private static readonly List<MetaMesh> _kindHeldMeta = new List<MetaMesh>();
        private static readonly Dictionary<long, string> _kindNames = new Dictionary<long, string>();
        private static readonly List<Mesh> _kindHeld = new List<Mesh>();
        private static long _meshVtable;

        private static string KindName(long mesh)
        {
            if (_kindNames.TryGetValue(mesh, out string name)) return name;
            var b = new byte[8];
            if (_meshVtable == 0)
            {
                Mesh known = Mesh.GetFromResource("editor_plane_high");
                if (known != null && Read((IntPtr)(long)(ulong)known.Pointer, b, 8)) _meshVtable = Ptr(b, 0);
            }
            long image = GetModuleHandle("TaleWorlds.Native.dll").ToInt64();
            if (!Read(new IntPtr(mesh), b, 8)) name = $"?{mesh:x}";
            else if (MetaMeshCtor != null && Ptr(b, 0) - image == MetaMeshVtable)
            {
                var mm = (MetaMesh)MetaMeshCtor.Invoke(new object[] { (UIntPtr)(ulong)mesh });
                _kindHeldMeta.Add(mm);
                name = mm.GetName();
            }
            else if (MeshCtor == null || _meshVtable == 0 || Ptr(b, 0) != _meshVtable)
                name = $"?{mesh:x} (vtable +{Ptr(b, 0) - image:x})";
            else
            {
                var m = (Mesh)MeshCtor.Invoke(new object[] { (UIntPtr)(ulong)mesh });
                _kindHeld.Add(m);
                name = m.Name;
            }
            _kindNames[mesh] = name;
            return name;
        }

        /// <summary>The grass gather's draw buckets now (tests: the out-of-memory watch): records held over all of them,
        /// the biggest one vector, and their capacity in MB. Each bucket (render task +0xD0, one per season entry) lists
        /// (mesh, holder) pairs at +0x10; a holder's +0x18 is 512 vectors of 32-byte records (2 frames x 32 views x 8 LODs,
        /// begin/end/capacity at +0x10/+0x18/+0x20 of each 0x20). Read through ReadProcessMemory: a bad pointer fails
        /// instead of faulting.</summary>
        public static string BucketReport()
        {
            FloraStream f = _instance;
            if (f == null || !f._on) return "flora stream off";
            IntPtr sp = TerrainLod.ScenePointer(f.Mission.Scene);
            IntPtr flora = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneFloraSystem);
            if (flora == IntPtr.Zero) return "no flora system";
            IntPtr task = Marshal.ReadIntPtr(flora + FloraRenderTask);
            var head = new byte[0x20];
            if (!Read(task + 0xD0, head, 0x18)) return "render task unreadable";
            long b0 = Ptr(head, 0), b1 = Ptr(head, 8);
            int buckets = (int)Math.Max(0, Math.Min(100000, (b1 - b0) / 8));
            long records = 0, biggest = 0, capacity = 0;
            int holders = 0;
            var list = new byte[buckets * 8];
            var arr = new byte[0x200 * 0x20];
            if (buckets > 0 && Read(new IntPtr(b0), list, list.Length))
            {
                for (int i = 0; i < buckets; i++)
                {
                    long bucket = Ptr(list, i * 8);
                    if (!Read(new IntPtr(bucket + 0x10), head, 0x10)) continue;
                    long p0 = Ptr(head, 0), p1 = Ptr(head, 8);
                    int pairs = (int)Math.Max(0, Math.Min(4096, (p1 - p0) / 16));
                    var pl = new byte[pairs * 16];
                    if (pairs == 0 || !Read(new IntPtr(p0), pl, pl.Length)) continue;
                    for (int k = 0; k < pairs; k++)
                    {
                        long holder = Ptr(pl, k * 16 + 8);
                        if (!Read(new IntPtr(holder + 0x18), head, 8) || !Read(new IntPtr(Ptr(head, 0) + 0x10), arr, arr.Length)) continue;
                        holders++;
                        for (int v = 0; v < 0x200; v++)
                        {
                            long vb = Ptr(arr, v * 0x20), ve = Ptr(arr, v * 0x20 + 8), vc = Ptr(arr, v * 0x20 + 0x10);
                            if (vb == 0 || ve < vb || vc < ve) continue;
                            long n = (ve - vb) / 32;
                            records += n;
                            biggest = Math.Max(biggest, n);
                            capacity += vc - vb;
                        }
                    }
                }
            }
            return $"{buckets} buckets, {holders} mesh holders, {records} records held (biggest vector {biggest}), capacity {capacity >> 20} MB; " +
                   $"gather waits {GatherWaits} (longest {GatherWaitMaxMs:F1} ms), deferred {GatherDeferred}; rebuilds {Rebuilds}";
        }

        private static void Build(IntPtr flora, IntPtr terrain, (int Layer, IntPtr Manager, IntPtr Record, bool Empty, float Grow) job)
        {
            IntPtr scene = Marshal.ReadIntPtr(flora + FloraScene);
            float[] rect = null;
            if (!job.Empty && job.Grow > 0f)
            {
                // A near tree / shrub record (flora_tree_radius): built over the square grown by Grow, then the square put back.
                rect = new float[4];
                Marshal.Copy(scene + SceneFloraRect, rect, 0, 4);
                Marshal.Copy(new[] { rect[0] - job.Grow, rect[1] - job.Grow, rect[2] + job.Grow, rect[3] + job.Grow }, 0, scene + SceneFloraRect, 4);
            }
            if (job.Empty)
            {
                // An off-map 1 m rect: every cell is skipped (the skip patches make that cheap), the record ends empty.
                rect = new float[4];
                Marshal.Copy(scene + SceneFloraRect, rect, 0, 4);
                Marshal.Copy(new[] { -1.0e7f, -1.0e7f, -1.0e7f + 1f, -1.0e7f + 1f }, 0, scene + SceneFloraRect, 4);
            }
            try
            {
                _buildRecord(IntPtr.Zero, job.Manager, job.Record, terrain, job.Layer, Marshal.ReadByte(scene + SceneBuildFlag));
            }
            finally
            {
                if (rect != null) Marshal.Copy(rect, 0, scene + SceneFloraRect, 4);
            }
            IntPtr mutex = flora + FloraChunkMutex;
            _lock(mutex);
            try
            {
                _resetManager(job.Manager);
                Marshal.WriteByte(job.Manager + ManagerChunked, 0);
            }
            finally
            {
                _unlock(mutex);
            }
        }
    }
}
