using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The flora side of a season switch, without the engine's single long call (tools/design/FLORA_ENTITY_STREAMING.md).
    /// <see cref="Build"/> (season_path=3): what SetSeason (0x1C2830) does after the terrain, a stage a frame: the chunk drop (0x3E49A0),
    /// BuildFlora (0x3E8E00) one layer at a time, then the tree groups (0x3E8950). The new season's managers stay fenced from the grass
    /// gather (their +0x160, as in FloraStream.BuildRecord) until their layer is built, and every stage waits out a gather in flight.
    /// <see cref="TreeThin"/> (season_thin_fast): the tree groups' 10 s, the same thinning on a grid fine enough for this map.
    /// Static RE: TaleWorlds.Native.dll stamp 0x6ac88eb2; SeasonSwitch checks the stamp first.
    /// </summary>
    internal static class SeasonFlora
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DropFn(IntPtr flora);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LayerFn(IntPtr flora, IntPtr terrain, int layer, byte allSeasons);
        // (the flag is the fifth argument: 0x3E8950 reads it at [rsp+0x100], and its r9 is only spilled over)
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void GroupsFn(IntPtr flora, IntPtr terrain, int layers, IntPtr unused, byte flag);

        private const int DropRva = 0x3E49A0, LayerRva = 0x3E8E00, GroupsRva = 0x3E8950;
        private const int SceneFlora = 0x710, SceneTerrain = 0x994F0, SceneLayers = 0x99490, SceneGroupFlag = 0x2C4C, SceneFloraVersion = 0x2B9C;
        private const int FloraRenderTask = 0x2328, TaskDone = 0x18, ManagerDrawn = 0x160;
        private const int EntryLayer = 0x30;
        private const int FloraScene = 0x2168, SceneSeason = 0x342C;
        private const int ManagerTrees = 0xA8, ManagerRadii = 0xD0, TreeSize = 0x28, FloraGridSize = 0xA8;
        private const double GatherWaitMs = 8.0;

        private static IntPtr List(IntPtr flora, int season) => flora + (season + 0x10C) * 0x20;

        private static int Count(IntPtr vector) =>
            (int)((Marshal.ReadIntPtr(vector + 8).ToInt64() - Marshal.ReadIntPtr(vector).ToInt64()) / 8);

        /// <summary>What 0x3E8950 does with its flag on, off the main thread. Native (0x3EEC70, 0x3EEED0, 0x3EF0B0) files every tree of the
        /// season in a 16 x 16 grid over the map, then each tree still standing removes the others within its own radius (a 3D distance,
        /// the radius from the manager's +0xD0) among its cell and the 8 round it: two passes, even rows then odd, cell by cell, in filing
        /// order, on the parallel-for. Cells of 2 km and more make that nearly all pairs. Here: the same order and test, the neighbours looked
        /// up in a grid about the size of the largest radius. The positions are copied on the main thread, so the worker reads no engine
        /// memory; the survivors then replace the managers' lists on the main thread, and 0x3E8950 with its flag off only appends them to
        /// +0x80, as the native survivors are appended. The order differs from native's only where its parallel rows race.</summary>
        private sealed class TreeThin
        {
            private const int FineMax = 1024;
            private readonly List<IntPtr> _managers = new List<IntPtr>();
            private readonly int[] _counts;
            private readonly float[] _x, _y, _z, _r;
            private readonly bool[] _gone;
            private readonly Task<double> _work;
            private readonly double _copyMs;

            public bool Ready => _work.IsCompleted;

            public TreeThin(IntPtr list, IntPtr flora, int layers)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int count = Count(list);
                IntPtr at = Marshal.ReadIntPtr(list);
                long total = 0;
                for (int l = 0; l < layers; l++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr entry = Marshal.ReadIntPtr(at + i * 8);
                        if (entry == IntPtr.Zero || Marshal.ReadInt32(entry + EntryLayer) != l) continue;
                        IntPtr manager = Marshal.ReadIntPtr(entry);
                        if (manager == IntPtr.Zero) continue;
                        _managers.Add(manager);
                        total += Trees(manager);
                    }
                }
                _counts = new int[_managers.Count];
                _x = new float[total];
                _y = new float[total];
                _z = new float[total];
                _r = new float[total];
                _gone = new bool[total];
                Copy();
                float width = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(flora + FloraGridSize)), 0);
                float height = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(flora + FloraGridSize + 4)), 0);
                _copyMs = clock.Elapsed.TotalMilliseconds;
                float[] x = _x, y = _y, z = _z, r = _r;
                bool[] gone = _gone;
                _work = Task.Run(() =>
                {
                    var worker = System.Diagnostics.Stopwatch.StartNew();
                    Sweep(x, y, z, r, gone, width, height);
                    return worker.Elapsed.TotalMilliseconds;
                });
            }

            private static long Trees(IntPtr manager)
            {
                long a0 = Marshal.ReadIntPtr(manager + ManagerTrees).ToInt64(), a1 = Marshal.ReadIntPtr(manager + ManagerTrees + 8).ToInt64();
                long r0 = Marshal.ReadIntPtr(manager + ManagerRadii).ToInt64(), r1 = Marshal.ReadIntPtr(manager + ManagerRadii + 8).ToInt64();
                long n = (a1 - a0) / TreeSize;
                if (n < 0 || (r1 - r0) / 4 != n) throw new InvalidOperationException($"manager {manager.ToInt64():x}: {n} trees, {(r1 - r0) / 4} radii");
                return n;
            }

            private unsafe void Copy()
            {
                int at = 0;
                for (int m = 0; m < _managers.Count; m++)
                {
                    int n = (int)Trees(_managers[m]);
                    _counts[m] = n;
                    byte* tree = (byte*)Marshal.ReadIntPtr(_managers[m] + ManagerTrees);
                    float* radius = (float*)Marshal.ReadIntPtr(_managers[m] + ManagerRadii);
                    for (int i = 0; i < n; i++, at++, tree += TreeSize)
                    {
                        _x[at] = ((float*)tree)[0];
                        _y[at] = ((float*)tree)[1];
                        _z[at] = ((float*)tree)[2];
                        _r[at] = radius[i];
                    }
                }
            }

            private static void Sweep(float[] x, float[] y, float[] z, float[] r, bool[] gone, float width, float height)
            {
                int n = x.Length;
                float largest = 0f;
                for (int i = 0; i < n; i++) if (r[i] > largest) largest = r[i];
                if (n == 0 || largest <= 0f || width <= 0f || height <= 0f) return;
                // Native's order: rows 0, 2 .. 14, then 1, 3 .. 15 of its 16 x 16 cells, filing order within a cell.
                var firsts = new int[257];
                var keys = new int[n];
                for (int i = 0; i < n; i++)
                {
                    int row = Clamp((int)(x[i] / width * 16f), 16), col = Clamp((int)(y[i] / height * 16f), 16);
                    keys[i] = ((row & 1) * 8 + row / 2) * 16 + col;
                    firsts[keys[i] + 1]++;
                }
                for (int i = 0; i < 256; i++) firsts[i + 1] += firsts[i];
                var order = new int[n];
                for (int i = 0; i < n; i++) order[firsts[keys[i]]++] = i;
                // The look-up: cells no smaller than the largest radius, so that the 3 x 3 round a tree holds all it can reach.
                float size = Math.Max(largest, 8f);
                int nx = Math.Max(1, Math.Min(FineMax, (int)(width / size))), ny = Math.Max(1, Math.Min(FineMax, (int)(height / size)));
                var cells = new int[n];
                var starts = new int[nx * ny + 1];
                for (int i = 0; i < n; i++)
                {
                    cells[i] = Clamp((int)(x[i] / width * nx), nx) * ny + Clamp((int)(y[i] / height * ny), ny);
                    starts[cells[i] + 1]++;
                }
                for (int i = 0; i < nx * ny; i++) starts[i + 1] += starts[i];
                var fill = new int[nx * ny];
                var items = new int[n];
                for (int i = 0; i < n; i++)
                {
                    int c = cells[i];
                    items[starts[c] + fill[c]++] = i;
                }
                foreach (int i in order)
                {
                    if (gone[i] || r[i] <= 0f) continue;
                    float reach = r[i] * r[i];
                    int cx = cells[i] / ny, cy = cells[i] % ny;
                    for (int ax = Math.Max(0, cx - 1); ax <= Math.Min(nx - 1, cx + 1); ax++)
                    {
                        for (int ay = Math.Max(0, cy - 1); ay <= Math.Min(ny - 1, cy + 1); ay++)
                        {
                            int c = ax * ny + ay;
                            for (int k = starts[c]; k < starts[c + 1]; k++)
                            {
                                int j = items[k];
                                if (j == i || gone[j]) continue;
                                float dx = x[i] - x[j], dy = y[i] - y[j], dz = z[i] - z[j];
                                if (dy * dy + dx * dx + dz * dz < reach) gone[j] = true;
                            }
                        }
                    }
                }
            }

            private static int Clamp(int cell, int cells) => cell < 0 ? 0 : cell >= cells ? cells - 1 : cell;

            /// <summary>The survivors replace the managers' lists (trees and radii, keeping their order). Returns the line for the log.</summary>
            public unsafe string Apply()
            {
                double workMs = _work.GetAwaiter().GetResult();   // a worker's failure fails the switch
                int at = 0, kept = 0;
                for (int m = 0; m < _managers.Count; m++)
                {
                    int n = _counts[m];
                    if (Trees(_managers[m]) != n) throw new InvalidOperationException($"manager {_managers[m].ToInt64():x}: {n} trees became {Trees(_managers[m])} while thinning");
                    byte* trees = (byte*)Marshal.ReadIntPtr(_managers[m] + ManagerTrees);
                    float* radii = (float*)Marshal.ReadIntPtr(_managers[m] + ManagerRadii);
                    int write = 0;
                    for (int i = 0; i < n; i++, at++)
                    {
                        if (_gone[at]) continue;
                        if (write != i)
                        {
                            Buffer.MemoryCopy(trees + i * TreeSize, trees + write * TreeSize, TreeSize, TreeSize);
                            radii[write] = radii[i];
                        }
                        write++;
                    }
                    Marshal.WriteIntPtr(_managers[m] + ManagerTrees + 8, new IntPtr(trees + write * TreeSize));
                    Marshal.WriteIntPtr(_managers[m] + ManagerRadii + 8, new IntPtr(radii + write));
                    kept += write;
                }
                return $"{at} trees, {kept} kept, copied {_copyMs:F1} ms, worker {workMs:F1} ms";
            }
        }

        private static GroupsFn _loadGroups, _nativeGroups;

        /// <summary>The trees a season's managers hold now (their +0xA8 lists, which the thinning compacts): after a load, what its thinning
        /// kept, by native's call or ours (season_thin_fast=2), so the two can be compared.</summary>
        public static string TreeCensus(IntPtr flora, int season)
        {
            long trees = TreeCount(flora, season, out int holding, out _);
            return $"{trees} trees in {holding} managers";
        }

        /// <summary><see cref="TreeCensus"/>'s figures: the trees the season's managers hold, the managers holding any, and the
        /// season's registered records (entries in its list; 0 = the load did not file that season's flora, flora_all_seasons=0).</summary>
        public static long TreeCount(IntPtr flora, int season, out int holding, out int entries)
        {
            IntPtr list = List(flora, season);
            IntPtr e0 = Marshal.ReadIntPtr(list), e1 = Marshal.ReadIntPtr(list + 8);
            long trees = 0;
            holding = 0;
            entries = 0;
            for (IntPtr at = e0; at.ToInt64() < e1.ToInt64(); at += 8)
            {
                entries++;
                IntPtr entry = Marshal.ReadIntPtr(at);
                IntPtr manager = entry == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(entry);
                if (manager == IntPtr.Zero) continue;
                long n = (Marshal.ReadIntPtr(manager + ManagerTrees + 8).ToInt64() - Marshal.ReadIntPtr(manager + ManagerTrees).ToInt64()) / TreeSize;
                if (n <= 0) continue;
                trees += n;
                holding++;
            }
            return trees;
        }

        /// <summary>Tests (play:seasons, R-97): <see cref="TreeCount"/> for the scene's current native season (+0x342C, read through
        /// the flora system as FloraStream reads it). -1 when the scene has no flora system.</summary>
        public static long TreesNow(IntPtr scenePointer, out int season, out int holding, out int entries)
        {
            season = -1;
            holding = 0;
            entries = 0;
            IntPtr flora = scenePointer == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(scenePointer + SceneFlora);
            if (flora == IntPtr.Zero) return -1;
            season = Marshal.ReadInt32(Marshal.ReadIntPtr(flora + FloraScene) + SceneSeason);
            return TreeCount(flora, season, out holding, out entries);
        }

        /// <summary>season_thin_fast=2: what the load's call to the tree groups (0x1B65BE) goes to instead (FloraStream.PrepareFor).</summary>
        public static IntPtr LoadGroupsHook(IntPtr image)
        {
            _nativeGroups = Marshal.GetDelegateForFunctionPointer<GroupsFn>(EngineMap.Must(GroupsRva));
            _loadGroups = _loadGroups ?? LoadGroups;
            return Marshal.GetFunctionPointerForDelegate(_loadGroups);
        }

        /// <summary>A scene's load: the thinning as on a season switch, here blocking as the native call does, then the native call with
        /// its flag off. Should it fail before a list is changed, the native call does the thinning as usual.</summary>
        private static void LoadGroups(IntPtr flora, IntPtr terrain, int layers, IntPtr unused, byte flag)
        {
            try
            {
                if (flag != 0 && BattleSettings.SeasonThinLoad)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    int season = Marshal.ReadInt32(Marshal.ReadIntPtr(flora + FloraScene) + SceneSeason);
                    string line = new TreeThin(List(flora, season), flora, layers).Apply();
                    flag = 0;
                    Log.Info($"season flora: the load's tree groups thinned in {clock.Elapsed.TotalMilliseconds:F1} ms, season {season}: {line}");
                }
            }
            catch (Exception e)
            {
                Log.Info($"season flora: the load's thinning failed, the engine's call does it: {e.GetType().Name}: {e.Message}");
            }
            _nativeGroups(flora, terrain, layers, unused, flag);
            // far_tree_bodies_near: the managers' +0x80 arrays are whole here and freed later in the load (FarTreeBodies.cs)
            if (FarTreeGate.Armed)
            {
                try { FarTreeIndex.Capture(flora); }
                catch (Exception e) { Log.Info($"far tree bodies: FAULT -- the capture failed ({e.GetType().Name}: {e.Message}): no far trunk near the player has a body"); }
            }
        }

        /// <summary>The stepped build of the season the scene is switching to. Make it before the season field changes (it fences
        /// the new season's managers), then call <see cref="Next"/> once a frame until <see cref="Done"/>.</summary>
        public sealed class Build
        {
            private readonly IntPtr _scene, _flora, _terrain, _list;
            private readonly int _layers;
            private readonly LayerFn _layer;
            private readonly DropFn _drop;
            private readonly GroupsFn _groups;
            private int _stage = -1;
            private TreeThin _thin;

            public bool Done { get; private set; }

            public Build(IntPtr image, IntPtr scene, int season)
            {
                _scene = scene;
                _flora = Marshal.ReadIntPtr(scene + SceneFlora);
                _terrain = Marshal.ReadIntPtr(scene + SceneTerrain);
                if (_flora == IntPtr.Zero || _terrain == IntPtr.Zero)
                {
                    Done = true;
                    return;
                }
                _list = List(_flora, season);
                _layers = Count(scene + SceneLayers);
                _layer = Marshal.GetDelegateForFunctionPointer<LayerFn>(EngineMap.Must(LayerRva));
                _drop = Marshal.GetDelegateForFunctionPointer<DropFn>(EngineMap.Must(DropRva));
                _groups = Marshal.GetDelegateForFunctionPointer<GroupsFn>(EngineMap.Must(GroupsRva));
                Fence(int.MinValue);
            }

            /// <summary>One stage, or null when the grass gather is still running (nothing done; try next frame).</summary>
            public string Next()
            {
                if (Done) return null;
                Fence(int.MinValue);   // each record's chunk drop walks every manager, those of the layers already built too
                if (!GatherClear())
                {
                    Fence(_stage - 1);
                    return null;
                }
                string name;
                if (_stage < 0)
                {
                    name = "flora chunks dropped";
                    _drop(_flora);
                }
                else if (_stage < _layers)
                {
                    name = $"flora layer {_stage} ({RecordsOf(_stage)} records)";
                    _layer(_flora, _terrain, _stage, 0);
                }
                else
                {
                    name = "flora tree groups";
                    byte flag = Marshal.ReadByte(_scene + SceneGroupFlag);
                    if (flag != 0 && BattleSettings.SeasonThinFast)
                    {
                        _thin ??= new TreeThin(_list, _flora, _layers);
                        if (!_thin.Ready)
                        {
                            Fence(_stage - 1);
                            return null;
                        }
                        name += $" (thinned: {_thin.Apply()})";
                        flag = 0;
                    }
                    _groups(_flora, _terrain, _layers, IntPtr.Zero, flag);
                    // A manager's cells and chunks are made once, from what +0x80 holds then (0x3E6600 skips one whose +0x54 is set), and the
                    // frames between our stages have made them without the trees, whatever the fence says: only the gather reads +0x160.
                    // The chunk drop clears +0x54, so they're made again with the trees. Native has no frame in between.
                    _drop(_flora);
                    Marshal.WriteInt32(_scene + SceneFloraVersion, Marshal.ReadInt32(_scene + SceneFloraVersion) + 1);
                    Done = true;
                }
                Fence(Done ? int.MaxValue : _stage);
                _stage++;
                return name;
            }

            /// <summary>A failure: nothing stays hidden from the gather.</summary>
            public void Abandon()
            {
                Done = true;
                if (_flora != IntPtr.Zero) Fence(int.MaxValue);
            }

            private int RecordsOf(int layer)
            {
                int n = 0, count = Count(_list);
                IntPtr at = Marshal.ReadIntPtr(_list);
                for (int i = 0; i < count; i++)
                {
                    IntPtr entry = Marshal.ReadIntPtr(at + i * 8);
                    if (entry != IntPtr.Zero && Marshal.ReadInt32(entry + EntryLayer) == layer) n++;
                }
                return n;
            }

            /// <summary>The managers of the layers up to <paramref name="built"/> open to the gather, the others closed.</summary>
            private void Fence(int built)
            {
                int count = Count(_list);
                IntPtr at = Marshal.ReadIntPtr(_list);
                for (int i = 0; i < count; i++)
                {
                    IntPtr entry = Marshal.ReadIntPtr(at + i * 8);
                    if (entry == IntPtr.Zero) continue;
                    IntPtr manager = Marshal.ReadIntPtr(entry);
                    if (manager != IntPtr.Zero) Marshal.WriteByte(manager + ManagerDrawn, (byte)(Marshal.ReadInt32(entry + EntryLayer) <= built ? 1 : 0));
                }
                System.Threading.Thread.MemoryBarrier();
            }

            private bool GatherClear()
            {
                IntPtr task = Marshal.ReadIntPtr(_flora + FloraRenderTask);
                if (task == IntPtr.Zero) return true;
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (Marshal.ReadByte(task + TaskDone) == 0)
                {
                    if (wait.Elapsed.TotalMilliseconds >= GatherWaitMs) return false;
                    System.Threading.Thread.SpinWait(64);
                }
                return true;
            }
        }
    }
}
