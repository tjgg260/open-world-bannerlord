using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// flora_cells_trees_native=1 (with a world built --flora-trees-native): the flora cells' trees as native flora instances,
    /// drawn by the engine's flora renderer with its dithered LOD fades, where as plain meta-mesh components they blinked past
    /// ~50 m (build 65; s1_flora_renderer_scope.md). Each cell's "t" blob holds its tree-flagged instances (REC: kind as an index
    /// into the region's "#kinds" line, the variation, position, rotation, scale). Cells within the far cells' reach have their
    /// trees in; past it plus a margin they go. Static RE, TaleWorlds.Native.dll stamp 0x6ac88eb2 (2026-11-04):
    /// - a placed kind's instances live in its flora manager, one per season and kind: the season's list at flora + (season +
    ///   0x10C) * 0x20 holds entries (manager, record, ..., layer at +0x30; -1 = placed, not a layer); manager +0x50 its kind,
    ///   +0x80 / +0x88 / +0x90 a vector of 40-byte instances, +0x98 its allocation flag, +0x161 "chunked".
    /// - an instance as 0x3E9D60's refill writes it (0x3EA8AA..0x3EAB21): position x, y, z; the creation stamp (the global at
    ///   0xD0CA7C, which object init copies to +0x194); the rotation as a quaternion (0x7275F0 on the scaled rotation, normalized)
    ///   in four half floats (0x6F6D0), lanes 0..3; the scale, the length of the rotation's first row (native keeps one scale);
    ///   1.0f; the variation byte (0 unless below the season object's variation count: its vector at +0x28 with the scene's flag
    ///   +0x409A0, else +0x08); 7 bytes unused. The vector grows by the engine's allocator 0x715FE0 (heap *0xDA9DF0, the
    ///   manager's +0x98 flag), the old block freed by 0x73B0C0.
    /// - after a manager's instances change, 0x3E2280 on it (as the refill does, 0x3EAB96) and +0x161 cleared, under the chunk
    ///   mutex (flora+0x2110), make the engine re-chunk it, as FloraStream does after its record builds.
    /// So the trees go straight into their kind's manager and come out by compacting it; no engine objects are made. Not the
    /// object route (0x44A930 init, 0x3EB530 file, 0x3E9D60 update): 0x3E9D60 rebuilds every dirty manager from the staged
    /// objects alone, also empties each placed manager whose +0x54 is 0, and then releases the staged objects (refcount 0 from
    /// the ctor: freed), which crashed the Mini load in 0xA6010 (2026-11-04 06:54) and would drop the map's other placed flora.
    /// - OUR OWN managers only, one per (season, kind), never a native one: a native placed manager (the scene's flora.bin) holds
    ///   its instances only in its chunks (the load's compaction 0x1B9560 freed its +0x80), so a write into it and its re-chunk
    ///   erased that kind's hand-placed flora map-wide (2026-11-04). Made as FloraPalettes makes its entries: entry 0x3E32F0 (layer
    ///   -1, no name), manager 0x3E1EC0, +0x50 the kind, pushed (0x45270) on the season's list; only for kinds with a season object
    ///   in that season (the set-up job 0x3E6600 dereferences it). 0x3E9D60 is never called (it fills the FIRST manager of a kind).
    /// - every change writes a manager's whole +0x80 from the items kept here, so an engine compaction (0x1B9770's regenerate) or
    ///   its update emptying ours (it empties the LAST manager of a kind) is undone at our next write; a manager found compacted
    ///   (+0x161 set) is rewritten.
    /// - the render gather walks the season lists and managers without a lock: a manager is fenced (+0x160 = 0) and the gather
    ///   task waited out (flora+0x2328 +0x18, at most 8 ms) before a teardown or a push, as FloraStream does; else next tick.
    /// A season change takes them all out and back in the new season's managers.
    /// </summary>
    public partial class NativeSettlementLoader
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreeAllocFn(IntPtr heap, long size, byte flag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TreeFreeFn(IntPtr block);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreeQuatFn(IntPtr quat, IntPtr rotation);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ushort TreeHalfFn(float value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TreeManagerFn(IntPtr manager);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TreeMutexFn(IntPtr mutex);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreeObjAllocFn(IntPtr heap, long size, int align, byte flag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreeCtorFn(IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TreeInitFn(IntPtr obj, int kind, int variation, IntPtr frame, IntPtr unused, IntPtr seasonObj, int season, byte flag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TreeFileFn(IntPtr flora, IntPtr refToObj);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TreeVirtualFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreeEntryFn(IntPtr entry, int layer, IntPtr name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreeManagerCtorFn(IntPtr manager, IntPtr flora);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TreePushFn(IntPtr vector, IntPtr value);
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        private const int TreeAllocRva = 0x715FE0, TreeFreeRva = 0x73B0C0, TreeHeapGlobal = 0xDA9DF0, TreeQuatRva = 0x7275F0, TreeHalfRva = 0x6F6D0,
            TreeResetRva = 0x3E2280, TreeCreatedGlobal = 0xD0CA7C, TreeKindsGlobal = 0xD9E240, TreeMutexLock = 0xA27840, TreeMutexUnlock = 0xA27838;
        // The code the RE rests on, checked before anything runs.
        // Target != 0: the last 4 bytes are a rel32 / RIP displacement to that canon address (it differs per build, so it is
        // compared as the address it decodes to, through EngineMap).
        private static readonly (int At, byte[] Bytes, int Target)[] TreeCodeChecks =
        {
            (0x3EA9A1, new byte[] { 0x41, 0x8B, 0x87, 0x94, 0x01, 0x00, 0x00 }, 0),   // mov eax, [r15+0x194]: the creation stamp
            (0x3EAA26, new byte[] { 0x48, 0x8B, 0xB3, 0x88, 0x00, 0x00, 0x00, 0x48, 0x3B, 0xB3, 0x90, 0x00, 0x00, 0x00 }, 0),   // end +0x88 vs cap +0x90
            (0x3EAA36, new byte[] { 0x48, 0x8D, 0x46, 0x28 }, 0),                          // lea rax, [rsi+0x28]: 40-byte instances
            (0x3EAA41, new byte[] { 0x0F, 0x11, 0x36, 0x0F, 0x11, 0x7E, 0x10 }, 0),        // movups [rsi], xmm6; movups [rsi+0x10], xmm7
            (0x3EAB96, new byte[] { 0xE8, 0xE5, 0x76, 0xFF, 0xFF }, 0x3E2280),                    // call 0x3E2280 on the refilled manager
            (0x44A971, new byte[] { 0x8B, 0x05, 0x05, 0x21, 0x8C, 0x00 }, 0xD0CA7C),              // mov eax, [0xD0CA7C]: init's stamp
            // native's flora.bin reader, whose sequence the manager making follows
            (0x43233A, new byte[] { 0xE8, 0xF1, 0x85, 0x01, 0x00 }, 0x44A930),                    // call 0x44A930 (init)
            (0x432362, new byte[] { 0xE8, 0xC9, 0x91, 0xFB, 0xFF }, 0x3EB530),                    // call 0x3EB530 (file)
            (0x432406, new byte[] { 0x89, 0x97, 0x70, 0x21, 0x00, 0x00 }, 0),              // mov [rdi+0x2170], edx (season)
            (0x43240F, new byte[] { 0xE8, 0x4C, 0x79, 0xFB, 0xFF }, 0x3E9D60),                    // call 0x3E9D60 (update)
            (0x432417, new byte[] { 0xE8, 0x04, 0x41, 0xFB, 0xFF }, 0x3E6520),                    // call 0x3E6520 (set-up)
            (0x3EA7DB, new byte[] { 0x89, 0x70, 0x50 }, 0),                                // the new manager's kind at +0x50
            (0x3E6691, new byte[] { 0x41, 0x83, 0x7E, 0x54, 0x00 }, 0),                    // set-up only where +0x54 is 0
        };
        private const int TreeObjAllocRva = 0x715D90, TreeCtorRva = 0x44A790, TreeInitRva = 0x44A930, TreeFileRva = 0x3EB530, TreeUpdateRva = 0x3E9D60,
            TreeSetupRva = 0x3E6520, FloraSeasonCopy = 0x2170, ManagerSetUp = 0x54;
        private const int TreeEntryRva = 0x3E32F0, TreeManagerCtorRva = 0x3E1EC0, TreePushRva = 0x45270, EntrySize = 0x38, ManagerSize = 0x170;
        private const int FloraRenderTaskOffset = 0x2328, RenderTaskDone = 0x18, ManagerDrawnFence = 0x160;
        private const int SceneFloraOffset = 0x710, SceneSeasonOffset = 0x342C, SceneFlagOffset = 0x409A0, FloraMutex = 0x2110,
            ManagerKind = 0x50, ManagerItems = 0x80, ManagerAllocFlag = 0x98, ManagerChunkedFlag = 0x161, ItemBytes = 40;
        private const int RecBytes = 36;

        private IntPtr _treeImage;
        private TreeAllocFn _treeAlloc;
        private TreeFreeFn _treeFree;
        private TreeQuatFn _treeQuat;
        private TreeHalfFn _treeHalf;
        private TreeManagerFn _treeReset;
        private TreeMutexFn _treeLock, _treeUnlock;
        private TreeObjAllocFn _treeObjAlloc;
        private TreeCtorFn _treeCtor;
        private TreeInitFn _treeInit;
        private TreeFileFn _treeFile;
        private TreeManagerFn _treeUpdate, _treeSetup;
        private TreeEntryFn _treeEntry;
        private TreeManagerCtorFn _treeManagerCtor;
        private TreePushFn _treePush;
        private IntPtr _treeNoName;   // 16 zero bytes: the entry's name object with no string (0x3E32F0 then files the engine's empty name)
        private readonly Dictionary<(int Season, int Kind), IntPtr> _ownManager = new Dictionary<(int, int), IntPtr>();
        private readonly HashSet<(int Season, int Kind)> _ownTried = new HashSet<(int, int)>();
        // per manager, per cell row, its 40-byte items: what +0x80 is rewritten from
        private readonly Dictionary<IntPtr, Dictionary<FloraCellRow, List<byte[]>>> _treeItems = new Dictionary<IntPtr, Dictionary<FloraCellRow, List<byte[]>>>();
        private readonly HashSet<IntPtr> _treeDirty = new HashSet<IntPtr>();
        private long _treeDeferred, _treeRewrites;
        private readonly HashSet<int> _treeMadeFor = new HashSet<int>();   // kinds already given managers (or tried)
        private int _treeMade;
        private Dictionary<string, int> _treeKind;
        private readonly Dictionary<int, IntPtr> _treeManager = new Dictionary<int, IntPtr>();   // this season's placed managers by kind
        private int _treeManagerSeason = -1;
        private readonly HashSet<int> _treeNoManager = new HashSet<int>();
        private readonly HashSet<FloraCellRow> _treeRows = new HashSet<FloraCellRow>();
        private readonly List<(FloraCellRow Row, List<(int Kind, int Var, MatrixFrame Frame)> Recs)> _treeReady = new List<(FloraCellRow, List<(int, int, MatrixFrame)>)>();
        private readonly HashSet<FloraCellRow> _treeLoading = new HashSet<FloraCellRow>();
        private bool _treeOn, _treeFailed, _treeRecheck = true;
        private int _treeSeason = -1;
        private long _treeIn, _treeOut, _treeUpdates, _treeSkipped;
        private double _treeUpdateMs, _treeWorstMs;
        private DateTime _treeLogAt;
        private int _treeReadFaults, _treeReadFaultsLogged;
        private string _treeReadFault;
        private IntPtr _treeScratch;   // 64 bytes, 16-byte aligned: the quaternion out, the rotation in at +16

        /// <summary>The engine's side, once a world with native trees has started; false: off (logged once).</summary>
        private bool FloraTreesReady()
        {
            if (_treeOn) return true;
            if (_treeFailed || !BattleSettings.FloraCellsTreesNative) return false;
            try
            {
                _treeImage = EngineMap.Image;
                if (!EngineMap.Known) throw new InvalidOperationException(EngineMap.Status);
                if (!EngineMap.All(out string why, TreeAllocRva, TreeFreeRva, TreeHeapGlobal, TreeQuatRva, TreeHalfRva, TreeResetRva, TreeCreatedGlobal,
                                   TreeKindsGlobal, TreeMutexLock, TreeMutexUnlock, TreeObjAllocRva, TreeCtorRva, TreeInitRva, TreeFileRva, TreeUpdateRva, TreeSetupRva,
                                   TreeEntryRva, TreeManagerCtorRva, TreePushRva))
                    throw new InvalidOperationException(why);
                foreach ((int at, byte[] bytes, int target) in TreeCodeChecks)
                {
                    IntPtr p = EngineMap.At(at);
                    if (p == IntPtr.Zero) throw new InvalidOperationException(EngineMap.Why(at));
                    int fixedLen = target != 0 ? bytes.Length - 4 : bytes.Length;
                    for (int i = 0; i < fixedLen; i++)
                        if (Marshal.ReadByte(p + i) != bytes[i]) throw new InvalidOperationException($"the flora code at 0x{at:X} isn't as read");
                    if (target != 0 && EngineMap.Rva(at) + bytes.Length + Marshal.ReadInt32(p + fixedLen) != EngineMap.Rva(target))
                        throw new InvalidOperationException($"the flora code at 0x{at:X} doesn't reach 0x{target:X}");
                }
                _treeAlloc = Marshal.GetDelegateForFunctionPointer<TreeAllocFn>(EngineMap.At(TreeAllocRva));
                _treeFree = Marshal.GetDelegateForFunctionPointer<TreeFreeFn>(EngineMap.At(TreeFreeRva));
                _treeQuat = Marshal.GetDelegateForFunctionPointer<TreeQuatFn>(EngineMap.At(TreeQuatRva));
                _treeHalf = Marshal.GetDelegateForFunctionPointer<TreeHalfFn>(EngineMap.At(TreeHalfRva));
                _treeReset = Marshal.GetDelegateForFunctionPointer<TreeManagerFn>(EngineMap.At(TreeResetRva));
                _treeLock = Marshal.GetDelegateForFunctionPointer<TreeMutexFn>(Marshal.ReadIntPtr(EngineMap.At(TreeMutexLock)));
                _treeUnlock = Marshal.GetDelegateForFunctionPointer<TreeMutexFn>(Marshal.ReadIntPtr(EngineMap.At(TreeMutexUnlock)));
                _treeObjAlloc = Marshal.GetDelegateForFunctionPointer<TreeObjAllocFn>(EngineMap.At(TreeObjAllocRva));
                _treeCtor = Marshal.GetDelegateForFunctionPointer<TreeCtorFn>(EngineMap.At(TreeCtorRva));
                _treeInit = Marshal.GetDelegateForFunctionPointer<TreeInitFn>(EngineMap.At(TreeInitRva));
                _treeFile = Marshal.GetDelegateForFunctionPointer<TreeFileFn>(EngineMap.At(TreeFileRva));
                _treeUpdate = Marshal.GetDelegateForFunctionPointer<TreeManagerFn>(EngineMap.At(TreeUpdateRva));
                _treeSetup = Marshal.GetDelegateForFunctionPointer<TreeManagerFn>(EngineMap.At(TreeSetupRva));
                _treeEntry = Marshal.GetDelegateForFunctionPointer<TreeEntryFn>(EngineMap.At(TreeEntryRva));
                _treeManagerCtor = Marshal.GetDelegateForFunctionPointer<TreeManagerCtorFn>(EngineMap.At(TreeManagerCtorRva));
                _treePush = Marshal.GetDelegateForFunctionPointer<TreePushFn>(EngineMap.At(TreePushRva));
                _treeNoName = Marshal.AllocHGlobal(16);
                Marshal.WriteInt64(_treeNoName, 0);
                Marshal.WriteInt64(_treeNoName + 8, 0);
                _treeKind = new Dictionary<string, int>(StringComparer.Ordinal);
                IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(TreeKindsGlobal));
                IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
                long n = (Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8;
                for (int i = 0; i < n; i++)
                {
                    IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                    int len = Marshal.ReadInt32(k + 0x18);
                    IntPtr name = Marshal.ReadIntPtr(k + 0x10);
                    if (len > 0 && name != IntPtr.Zero)
                    {
                        string kn = Marshal.PtrToStringAnsi(name, len);
                        _treeKind[kn] = i;
                        _treeKindName[i] = kn;   // (R-137 tree_felling: a felled tree's key names its kind)
                    }
                }
                long a = Marshal.AllocHGlobal(64 + 16).ToInt64();
                _treeScratch = new IntPtr((a + 15) & ~15L);   // (one per process, never freed)
                _treeOn = true;
                Log.Info($"flora trees: the cells' trees into our own placed flora managers (flora_cells_trees_native), {_treeKind.Count} flora kinds known");
                return true;
            }
            catch (Exception e)
            {
                _treeFailed = true;
                Log.Info($"flora trees: off ({e.GetType().Name}: {e.Message}); the cells' trees are missing on a --flora-trees-native world");
                return false;
            }
        }

        private IntPtr TreeFlora(out IntPtr scene)
        {
            scene = TerrainLod.ScenePointer(Mission.Scene);
            return scene == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(scene + SceneFloraOffset);
        }

        /// <summary>This season's managers by kind: ours only (native placed managers are never written).</summary>
        private void TreeManagers(IntPtr flora, int season)
        {
            _treeManager.Clear();
            _treeNoManager.Clear();
            _treeManagerSeason = season;
            foreach (var kv in _ownManager) if (kv.Key.Season == season) _treeManager[kv.Key.Kind] = kv.Value;
            int bare = 0;
            foreach (IntPtr m in _treeManager.Values) if (Marshal.ReadInt32(m + ManagerSetUp) == 0) bare++;
            if (bare > 0 && GatherIdle(flora)) _treeSetup(flora);   // (managers made in another season)
            IntPtr list = flora + (season + 0x10C) * 0x20;
            long entries = (Marshal.ReadIntPtr(list + 8).ToInt64() - Marshal.ReadIntPtr(list).ToInt64()) / 8;
            Log.Info($"flora trees: season {season}: {_treeManager.Count} of our managers, the season's list {entries} entries");
        }

        /// <summary>The season's native placed managers (layer -1, not ours): their count, instances (+0x168 once compacted, else
        /// +0x80's) and how many are set up and still compacted, the check that they are never written.</summary>
        private string TreeNativePlaced(IntPtr flora, int season)
        {
            var ours = new HashSet<IntPtr>(_ownManager.Values);
            IntPtr list = flora + (season + 0x10C) * 0x20;
            int n = 0, setUp = 0, compacted = 0;
            long items = 0;
            for (IntPtr at = Marshal.ReadIntPtr(list); at.ToInt64() < Marshal.ReadIntPtr(list + 8).ToInt64(); at += 8)
            {
                IntPtr entry = Marshal.ReadIntPtr(at);
                if (entry == IntPtr.Zero || Marshal.ReadInt32(entry + 0x30) != -1) continue;
                IntPtr m = Marshal.ReadIntPtr(entry);
                if (m == IntPtr.Zero || ours.Contains(m)) continue;
                n++;
                if (Marshal.ReadInt32(m + ManagerSetUp) != 0) setUp++;
                bool c = Marshal.ReadByte(m + ManagerChunkedFlag) != 0;
                if (c) compacted++;
                items += c ? Marshal.ReadInt64(m + 0x168) : (Marshal.ReadIntPtr(m + ManagerItems + 8).ToInt64() - Marshal.ReadIntPtr(m + ManagerItems).ToInt64()) / ItemBytes;
            }
            return $"native placed managers {n} ({items} instances, {setUp} set up, {compacted} compacted)";
        }

        /// <summary>True when the engine's flora gather isn't running (its task's done byte), waited for at most 8 ms.</summary>
        private bool GatherIdle(IntPtr flora)
        {
            IntPtr task = Marshal.ReadIntPtr(flora + FloraRenderTaskOffset);
            if (task == IntPtr.Zero || Marshal.ReadByte(task + RenderTaskDone) != 0) return true;
            var wait = Stopwatch.StartNew();
            while (Marshal.ReadByte(task + RenderTaskDone) == 0 && wait.Elapsed.TotalMilliseconds < 8.0) System.Threading.Thread.SpinWait(64);
            return Marshal.ReadByte(task + RenderTaskDone) != 0;
        }

        /// <summary>Our placed managers for these kinds in this season (see the class notes); false: the gather was running, try
        /// next tick.</summary>
        private bool TreeMakeOwn(IntPtr flora, IntPtr scene, int season, List<int> kinds)
        {
            if (!GatherIdle(flora)) return false;
            IntPtr heap = Marshal.ReadIntPtr(EngineMap.At(TreeHeapGlobal));
            IntPtr kl = Marshal.ReadIntPtr(EngineMap.At(TreeKindsGlobal)), kb = Marshal.ReadIntPtr(kl + 0xC8);
            byte flag = Marshal.ReadByte(scene + SceneFlagOffset);
            int vb = flag != 0 ? 0x28 : 0x08;
            IntPtr list = flora + (season + 0x10C) * 0x20;
            IntPtr cell = Marshal.AllocHGlobal(8);
            var w = Stopwatch.StartNew();
            int made = 0;
            IntPtr mutex = flora + FloraMutex;
            _treeLock(mutex);
            try
            {
                foreach (int kind in kinds)
                {
                    _ownTried.Add((season, kind));
                    IntPtr kp = Marshal.ReadIntPtr(kb + kind * 8);
                    IntPtr so = kp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(kp + 0x70 + season * 8);
                    if (so == IntPtr.Zero || Marshal.ReadIntPtr(so + vb + 8) == Marshal.ReadIntPtr(so + vb)) continue;   // (no meshes this season)
                    IntPtr entry = _treeEntry(_treeObjAlloc(heap, EntrySize, 8, 3), -1, _treeNoName);
                    IntPtr manager = _treeManagerCtor(_treeObjAlloc(heap, ManagerSize, 8, 3), flora);
                    if (entry == IntPtr.Zero || manager == IntPtr.Zero) throw new OutOfMemoryException("a flora entry or manager");
                    Marshal.WriteInt32(manager + ManagerKind, kind);
                    Marshal.WriteIntPtr(entry, manager);
                    Marshal.WriteIntPtr(entry + 8, IntPtr.Zero);
                    Marshal.WriteIntPtr(cell, entry);
                    _treePush(list, cell);
                    _ownManager[(season, kind)] = manager;
                    made++;
                }
            }
            finally
            {
                _treeUnlock(mutex);
                Marshal.FreeHGlobal(cell);
            }
            _treeMade += made;
            long entries = (Marshal.ReadIntPtr(list + 8).ToInt64() - Marshal.ReadIntPtr(list).ToInt64()) / 8;
            Log.Info($"flora trees: our managers made for {made} of {kinds.Count} kinds in season {season} in {w.Elapsed.TotalMilliseconds:F1} ms; the season's list {entries} entries");
            return true;
        }

        /// <summary>Rewrites each dirty manager's +0x80 from its items, then tears it down for the engine's per-frame set-up to
        /// re-chunk; fenced from the render gather (+0x160 = 0, its task waited out). False: the gather was running, next tick.</summary>
        private bool TreeRewrite(IntPtr flora)
        {
            if (_treeDirty.Count == 0) return true;
            foreach (IntPtr m in _treeDirty) Marshal.WriteByte(m + ManagerDrawnFence, 0);
            System.Threading.Thread.MemoryBarrier();
            if (!GatherIdle(flora))
            {
                foreach (IntPtr m in _treeDirty) Marshal.WriteByte(m + ManagerDrawnFence, 1);
                _treeDeferred++;
                return false;
            }
            IntPtr mutex = flora + FloraMutex;
            _treeLock(mutex);
            try
            {
                foreach (IntPtr m in _treeDirty)
                {
                    var all = new List<byte[]>();
                    if (_treeItems.TryGetValue(m, out var rows)) foreach (var items in rows.Values) all.AddRange(items);
                    WriteItems(m, all);
                    _treeReset(m);
                    Marshal.WriteByte(m + ManagerChunkedFlag, 0);
                    _treeRewrites++;
                }
            }
            finally
            {
                foreach (IntPtr m in _treeDirty) Marshal.WriteByte(m + ManagerDrawnFence, 1);
                _treeUnlock(mutex);
            }
            _treeDirty.Clear();
            return true;
        }

        /// <summary>Per tick from FloraRegionsTick: cells in reach get their trees, cells out of reach lose them.</summary>
        private void FloraTreesTick(Vec2 player, bool recheck)
        {
            if (!FloraTreesReady()) return;
            IntPtr flora = TreeFlora(out IntPtr scene);
            if (flora == IntPtr.Zero) return;
            int season = Marshal.ReadInt32(scene + SceneSeasonOffset);
            var gone = new List<FloraCellRow>();
            if (season != _treeSeason)
            {
                if (_treeSeason >= 0) Log.Info($"flora trees: season {_treeSeason} -> {season}: {_treeRows.Count} cells' trees come back in the new season");
                gone.AddRange(_treeRows);   // (their entries name the old season's managers)
                _treeRows.Clear();
                lock (_treeReady) _treeReady.Clear();
                _treeSeason = season;
                recheck = true;
            }
            TreeProbeTick(flora, scene, season, player);   // (flora_trees_probe: a test, off at 0; FloraTreesProbe.cs)
            float reach = TreesOut() + 8f, leave = reach + FloraLeaveMargin;
            if (recheck)
            {
                foreach (FloraCellRow row in _treeRows)
                    if ((row.Centre - player).Length > leave) gone.Add(row);
                foreach (FloraCellRow row in gone) _treeRows.Remove(row);
                foreach (FloraRegionFile region in _floraRegions.Values)
                {
                    if (region.Cells == null || region.TreeKinds == null) continue;
                    foreach (FloraCellRow row in region.Cells)
                    {
                        if (row.Trees.Length == 0 || _treeRows.Contains(row) || _treeLoading.Contains(row)) continue;
                        if ((row.Centre - player).LengthSquared > reach * reach) continue;
                        _treeLoading.Add(row);
                        FloraCellRow r = row;
                        System.Threading.Tasks.Task.Run(() => ReadTrees(r)).ContinueWith(t =>
                        {
                            lock (_treeReady)
                            {
                                if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) _treeReady.Add((r, t.Result));
                                else { _treeReadFaults++; _treeReadFault = $"{r.Id} in {r.Region.Path}: {t.Exception?.GetBaseException().Message}"; }   // (stays loading: not retried)
                            }
                        });
                    }
                }
            }
            var w = Stopwatch.StartNew();
            var adds = new List<(FloraCellRow Row, List<(int Kind, int Var, MatrixFrame Frame)> Recs)>();
            lock (_treeReady)
            {
                while (_treeReady.Count > 0 && w.Elapsed.TotalMilliseconds < BattleSettings.FloraTreesBudgetMs)
                {
                    var item = _treeReady[_treeReady.Count - 1];
                    _treeReady.RemoveAt(_treeReady.Count - 1);
                    _treeLoading.Remove(item.Row);
                    if (_treeRows.Contains(item.Row) || (item.Row.Centre - player).Length > leave) continue;
                    adds.Add(item);
                }
                if (_treeReadFaults != _treeReadFaultsLogged)
                {
                    Log.Info($"flora trees: {_treeReadFaults} cells' trees unreadable so far, the last {_treeReadFault}");
                    _treeReadFaultsLogged = _treeReadFaults;
                }
            }
            // ours compacted by the engine (a flora regenerate) or left dirty by a deferred rewrite: rewritten when the gather is idle
            foreach (IntPtr m in _treeManager.Values) if (Marshal.ReadByte(m + ManagerChunkedFlag) != 0) _treeDirty.Add(m);
            if (gone.Count == 0 && adds.Count == 0)
            {
                if (_treeDirty.Count > 0) { try { TreeRewrite(flora); } catch (Exception e) { _treeOn = false; _treeFailed = true; Log.Info($"flora trees: stopped ({e.GetType().Name}: {e.Message})"); } }
                return;
            }
            try
            {
                if (_treeManagerSeason != season) TreeManagers(flora, season);
                var missing = new List<int>();
                foreach (var add in adds)
                    foreach (var rec in add.Recs)
                        if (!_ownManager.ContainsKey((season, rec.Kind)) && !_ownTried.Contains((season, rec.Kind)) && !missing.Contains(rec.Kind)) missing.Add(rec.Kind);
                if (missing.Count > 0)
                {
                    if (!TreeMakeOwn(flora, scene, season, missing))
                    {
                        // the gather was running: these cells' trees wait a tick (the managers are made first)
                        lock (_treeReady) foreach (var add in adds) { _treeReady.Add(add); _treeLoading.Add(add.Row); }
                        adds.Clear();
                        _treeDeferred++;
                    }
                    else TreeManagers(flora, season);
                }
                // The rows out and in, per manager; each touched manager is rewritten whole from the items kept here.
                foreach (FloraCellRow row in gone)
                {
                    if (row.TreeEntries == null) continue;
                    foreach ((IntPtr m, ulong xy, uint z) in row.TreeEntries)
                        if (_treeItems.TryGetValue(m, out var rows) && rows.Remove(row)) _treeDirty.Add(m);
                    _treeOut += row.TreeEntries.Count;
                    row.TreeEntries = null;
                    row.TreeRecs = null;
                    row.TreeBodySpots = null;   // (flora_bodies_trees: its live bodies go at the next body refresh)
                }
                byte flag = Marshal.ReadByte(scene + SceneFlagOffset);
                int created = Marshal.ReadInt32(EngineMap.At(TreeCreatedGlobal));
                IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(TreeKindsGlobal)), kb = Marshal.ReadIntPtr(kinds + 0xC8);
                int vb = flag != 0 ? 0x28 : 0x08;
                Gameplay.Alive.FelledSet felled = Felled;   // (R-137: one read of the swapped set)
                bool felling = BattleSettings.TreeFelling && felled.Count > 0;
                foreach ((FloraCellRow row, var recs) in adds)
                {
                    row.TreeEntries = new List<(IntPtr, ulong, uint)>(recs.Count);
                    row.TreeRecs = BattleSettings.TreeFelling ? new List<(int, int, MatrixFrame)>(recs.Count) : null;
                    foreach ((int kind, int var, MatrixFrame f) in recs)
                    {
                        // R-137: a cell read before its tree was felled still carries it: left out here too.
                        if (felling && _treeKindName.TryGetValue(kind, out string kn) && felled.Contains(row.Id, kn, f.origin.x, f.origin.y)) { _treeFelledSkipped++; continue; }
                        if (!_treeManager.TryGetValue(kind, out IntPtr m)) { _treeNoManager.Add(kind); _treeSkipped++; continue; }
                        IntPtr seasonObj = Marshal.ReadIntPtr(Marshal.ReadIntPtr(kb + kind * 8) + 0x70 + season * 8);
                        long count = seasonObj == IntPtr.Zero ? 0 : (Marshal.ReadIntPtr(seasonObj + vb + 8).ToInt64() - Marshal.ReadIntPtr(seasonObj + vb).ToInt64()) / 8;
                        byte[] item = TreeItem(f, created, var >= 0 && var < count ? (byte)var : (byte)0);
                        if (!_treeItems.TryGetValue(m, out var rows)) _treeItems[m] = rows = new Dictionary<FloraCellRow, List<byte[]>>();
                        if (!rows.TryGetValue(row, out var list)) rows[row] = list = new List<byte[]>();
                        list.Add(item);
                        _treeDirty.Add(m);
                        row.TreeEntries.Add((m, BitConverter.ToUInt64(item, 0), BitConverter.ToUInt32(item, 8)));
                        row.TreeRecs?.Add((kind, var, f));
                    }
                    _treeRows.Add(row);
                    _treeIn += row.TreeEntries.Count;
                }
                var u = Stopwatch.StartNew();
                if (_treeDirty.Count > 0 && TreeRewrite(flora))
                {
                    double ms = u.Elapsed.TotalMilliseconds;
                    _treeUpdates++;
                    _treeUpdateMs += ms;
                    _treeWorstMs = Math.Max(_treeWorstMs, ms);
                }
            }
            catch (Exception e)
            {
                _treeOn = false;
                _treeFailed = true;
                Log.Info($"flora trees: stopped ({e.GetType().Name}: {e.Message})");
            }
            if (DateTime.UtcNow >= _treeLogAt)
            {
                _treeLogAt = DateTime.UtcNow.AddSeconds(30);
                Log.Info($"flora trees: {_treeRows.Count} cells' trees in, {_treeIn} instances put in and {_treeOut} taken out so far, {_treeManager.Count} of our managers this season, " +
                         $"{_treeSkipped} instances of {_treeNoManager.Count} kinds without one; {_treeUpdates} updates ({_treeRewrites} manager rewrites), mean {_treeUpdateMs / Math.Max(1, _treeUpdates):F2} ms, " +
                         $"worst {_treeWorstMs:F2} ms; {_treeDeferred} deferred a tick (the gather running); {TreeNativePlaced(flora, season)}");
            }
        }

        /// <summary>One 40-byte instance as the refill writes it (see the class notes).</summary>
        private byte[] TreeItem(MatrixFrame f, int created, byte variation)
        {
            var item = new byte[ItemBytes];
            Buffer.BlockCopy(BitConverter.GetBytes(f.origin.x), 0, item, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(f.origin.y), 0, item, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(f.origin.z), 0, item, 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(created), 0, item, 12, 4);
            var rot = new float[12];
            rot[0] = f.rotation.s.x; rot[1] = f.rotation.s.y; rot[2] = f.rotation.s.z;
            rot[4] = f.rotation.f.x; rot[5] = f.rotation.f.y; rot[6] = f.rotation.f.z;
            rot[8] = f.rotation.u.x; rot[9] = f.rotation.u.y; rot[10] = f.rotation.u.z;
            Marshal.Copy(rot, 0, _treeScratch + 16, 12);
            _treeQuat(_treeScratch, _treeScratch + 16);
            var q = new float[4];
            Marshal.Copy(_treeScratch, q, 0, 4);
            double len = Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            for (int i = 0; i < 4; i++)
            {
                float v = len > 1e-12 ? (float)(q[i] / len) : (i == 3 ? 1f : 0f);
                Buffer.BlockCopy(BitConverter.GetBytes(_treeHalf(v)), 0, item, 16 + i * 2, 2);
            }
            float scale = (float)Math.Sqrt(f.rotation.s.x * f.rotation.s.x + f.rotation.s.y * f.rotation.s.y + f.rotation.s.z * f.rotation.s.z);
            Buffer.BlockCopy(BitConverter.GetBytes(scale), 0, item, 24, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(1f), 0, item, 28, 4);
            item[32] = variation;
            return item;
        }

        /// <summary>A manager's +0x80 set to these items: the vector reallocated with the engine's allocator (its heap and the
        /// manager's flag, as the refill grows it) when it is too small or was freed (a compaction leaves it empty).</summary>
        private void WriteItems(IntPtr m, List<byte[]> items)
        {
            IntPtr begin = Marshal.ReadIntPtr(m + ManagerItems), cap = Marshal.ReadIntPtr(m + ManagerItems + 16);
            long capItems = begin == IntPtr.Zero ? 0 : (cap.ToInt64() - begin.ToInt64()) / ItemBytes;
            if (items.Count > capItems || begin == IntPtr.Zero)
            {
                long grown = Math.Max(16, Math.Max(items.Count, capItems * 2));
                IntPtr fresh = _treeAlloc(Marshal.ReadIntPtr(EngineMap.At(TreeHeapGlobal)), grown * ItemBytes, Marshal.ReadByte(m + ManagerAllocFlag));
                if (fresh == IntPtr.Zero) throw new OutOfMemoryException("the flora manager's instances");
                if (begin != IntPtr.Zero) _treeFree(begin);
                begin = fresh;
                Marshal.WriteIntPtr(m + ManagerItems, begin);
                Marshal.WriteIntPtr(m + ManagerItems + 16, begin + (int)(grown * ItemBytes));
            }
            IntPtr at = begin;
            foreach (byte[] item in items) { Marshal.Copy(item, 0, at, ItemBytes); at += ItemBytes; }
            Marshal.WriteIntPtr(m + ManagerItems + 8, at);
        }

        /// <summary>A cell's "t" blob as (engine kind, variation, frame) records; kinds the engine doesn't know are left out.</summary>
        private List<(int, int, MatrixFrame)> ReadTrees(FloraCellRow row)
        {
            var outList = new List<(int, int, MatrixFrame)>();
            byte[] packed = new byte[row.Trees.Length];
            using (var fs = new FileStream(row.Region.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fs.Seek(row.Region.DataStart + row.Trees.Offset, SeekOrigin.Begin);
                int at = 0;
                while (at < packed.Length) { int r = fs.Read(packed, at, packed.Length - at); if (r <= 0) throw new EndOfStreamException(row.Region.Path); at += r; }
            }
            byte[] raw;
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress)) ds.CopyTo(ms);
                raw = ms.ToArray();
            }
            string[] names = row.Region.TreeKinds;
            // R-137 tree_felling: the felled trees are left out of the cell as it is read (on this worker: the set is an immutable
            // snapshot the main thread swaps, never edits; FelledSet).
            Gameplay.Alive.FelledSet felled = BattleSettings.TreeFelling ? Felled : Gameplay.Alive.FelledSet.Empty;
            for (int o = 0; o + RecBytes <= raw.Length; o += RecBytes)
            {
                int k = BitConverter.ToUInt16(raw, o), v = BitConverter.ToUInt16(raw, o + 2);
                if (k >= names.Length || !_treeKind.TryGetValue(names[k], out int kind)) continue;
                float px = BitConverter.ToSingle(raw, o + 4), py = BitConverter.ToSingle(raw, o + 8), pz = BitConverter.ToSingle(raw, o + 12);
                if (felled.Count > 0 && felled.Contains(row.Id, names[k], px, py)) continue;
                float rx = BitConverter.ToSingle(raw, o + 16), ry = BitConverter.ToSingle(raw, o + 20), yaw = BitConverter.ToSingle(raw, o + 24);
                float sc = BitConverter.ToSingle(raw, o + 28), sz = BitConverter.ToSingle(raw, o + 32);
                // The frame a cell's meta_mesh_component got from its rotation / scale attributes (flora_cells._comp: radians, then scale).
                MatrixFrame f = MatrixFrame.Identity;
                var e = new Vec3(rx, ry, yaw);
                f.rotation.ApplyEulerAngles(e);
                var s = new Vec3(sc, sc, sz);
                f.rotation.ApplyScaleLocal(s);
                f.origin = new Vec3(px, py, pz);
                outList.Add((kind, v, f));
            }
            return outList;
        }
    }
}
