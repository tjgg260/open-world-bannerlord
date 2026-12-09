using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Per-node grass lists (tools/world/flora_palettes.py; static RE: s5_flora_palettes_re.md in the shared notes). A world built with
    /// --flora-palettes grows each native battle scene's own grass layers where its tiles lie: every such layer is a "slot", its &lt;mesh&gt;
    /// entries per season our records (0x48 bytes, the material parser's layout), filed as extra season-list entries under a real carrier
    /// layer FloraStream streams. FloraStream builds them with layer 16 + slot (0x3E6950's 5th argument), which the mask caves
    /// (TerrainFloraMasks) send to the palette table: per node, the slots its tiles carry.
    /// - Entries and managers come from the engine heap (teardown frees them with 0x73B0C0); the records are ours and never freed (the
    ///   engine never frees a record through an entry, 0x3E3740..0x3E37A3).
    /// - The gather skip at 0x3E8850 (a layer's entries for BuildFlora, the tree groups and the job, 0x3E87F0) leaves our entries out, so
    ///   the engine never builds them with the carrier's mask, never groups them, never pays a chunk drop per record for them.
    /// - Appended on the main thread once the world has loaded, while the grass gather (flora+0x2328, byte +0x18) isn't running: a
    ///   push_back can reallocate the season vector the gather walks. Pushed with 0x45270 directly, so the 256-a-season check isn't met.
    /// Non-tree kinds only: tree instances are grouped and thinned only by the load's tree pass, which never sees these.
    /// Off unless flora_palettes=1 and the side masks and terrain_flora_palette*.txt / .bin are in the module folder.
    /// </summary>
    internal static class FloraPalettes
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr AllocFn(IntPtr heap, long size, long align, byte tag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr EntryFn(IntPtr entry, int layer, IntPtr name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ManagerFn(IntPtr manager, IntPtr flora);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr PushFn(IntPtr vector, IntPtr value);

        private const int AllocRva = 0x715D90, HeapGlobal = 0xDA9DF0, EntryRva = 0x3E32F0, ManagerRva = 0x3E1EC0, PushRva = 0x45270;
        private const int KindsGlobal = 0xD9E240, TreeFlag = 0x400000;
        private const int RecordSize = 0x48, EntrySize = 0x38, ManagerSize = 0x170;
        private const int SceneLayerHolders = 0x99490, FloraLists = 0x2180, FloraRenderTask = 0x2328, TaskDone = 0x18, ManagerKind = 0x50;
        private const int SkipSite = 0x3E8850;
        // mov rax, [r12+rdx]; lea r14, [r12+rdx]; cmp [rax+0x30], r8d -- then jne 0x3E890C, which the cave's ZF feeds
        private static readonly byte[] SkipNative = { 0x49, 0x8B, 0x04, 0x14, 0x4D, 0x8D, 0x34, 0x14, 0x44, 0x39, 0x40, 0x30 };
        private static readonly byte[] SkipJne = { 0x0F, 0x85, 0xAA, 0x00, 0x00, 0x00 };

        private static IntPtr _image, _records;
        private static int _count;
        private static string[] _kinds;         // per record, its flora kind's name
        private static int[] _slot, _season;    // per record
        private static string[] _slotNames;
        private static float _nodeSize = 1f, _originX, _originY;
        private static AllocFn _alloc;
        private static EntryFn _entry;
        private static ManagerFn _manager;
        private static PushFn _push;
        private static IntPtr _appendedTo;      // the flora system our entries went into (one per world load)

        public static bool Armed { get; private set; }

        /// <summary>At module load, after TerrainFloraMasks.Apply (its block holds the skip cave and our records' range).</summary>
        public static void Apply()
        {
            try
            {
                if (!BattleSettings.FloraPalettes || !BattleSettings.EnginePatches) return;
                string path = WorldFiles.Pick("terrain_flora_palette", ".txt", out string picked);   // the loaded world's (WorldFiles)
                if (path == null) return;
                Log.Info($"flora palettes: {Path.GetFileName(path)} -- {picked}");
                IntPtr block = TerrainFloraMasks.Block;
                if (block == IntPtr.Zero)
                {
                    Log.Info("flora palettes: not armed, they need the flora side masks (terrain_flora_masks*.bin)");
                    return;
                }
                IntPtr image = EngineMap.Image;
                string why = EngineMap.Status;
                if (!EngineMap.Known || !EngineMap.All(out why, SkipSite, AllocRva, EntryRva, ManagerRva, PushRva, HeapGlobal, KindsGlobal))
                {
                    Log.Info("flora palettes: not armed, " + why);
                    return;
                }
                IntPtr skip = EngineMap.At(SkipSite);
                // (the jne's rel32 is the same in both builds: 0x3E8850 sits in an identical-bodied function)
                if (!Same(skip, SkipNative) || !Same(skip + SkipNative.Length, SkipJne))
                {
                    Log.Info("flora palettes: not armed, unexpected bytes at the gather skip site");
                    return;
                }
                if (!Read(path)) return;
                _records = Marshal.AllocHGlobal(_count * RecordSize);
                for (int i = 0; i < _count * RecordSize; i++) Marshal.WriteByte(_records + i, 0);
                Fill(path);
                Marshal.WriteInt64(block + TerrainFloraMasks.DataRecordsLo, _records.ToInt64());
                Marshal.WriteInt64(block + TerrainFloraMasks.DataRecordsHi, _records.ToInt64() + (long)_count * RecordSize);
                _alloc = Marshal.GetDelegateForFunctionPointer<AllocFn>(EngineMap.At(AllocRva));
                _entry = Marshal.GetDelegateForFunctionPointer<EntryFn>(EngineMap.At(EntryRva));
                _manager = Marshal.GetDelegateForFunctionPointer<ManagerFn>(EngineMap.At(ManagerRva));
                _push = Marshal.GetDelegateForFunctionPointer<PushFn>(EngineMap.At(PushRva));
                _image = image;
                var call = new byte[SkipNative.Length];
                call[0] = 0xE8;
                BitConverter.GetBytes(checked((int)((block + TerrainFloraMasks.SkipCave).ToInt64() - (skip + 5).ToInt64()))).CopyTo(call, 1);
                new byte[] { 0x0F, 0x1F, 0x80, 0x00, 0x00, 0x00, 0x00 }.CopyTo(call, 5);   // a 7 byte nop
                VirtualProtect(skip, (UIntPtr)call.Length, 0x40, out uint old);
                Marshal.Copy(call, 0, skip, call.Length);
                VirtualProtect(skip, (UIntPtr)call.Length, old, out _);
                FlushInstructionCache(GetCurrentProcess(), skip, (UIntPtr)call.Length);
                Armed = true;
                Log.Info($"code patch: flora palettes armed, {_slotNames.Length} slots, {_count} records ({string.Join(", ", Enumerable.Range(0, 4).Select(s => $"season {s}: {_season.Count(v => v == s)}"))}), {Path.GetFileName(path)}");
            }
            catch (Exception e)
            {
                Log.Info($"flora palettes failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The records file: 'node size x0 y0', 'slot i scene layer', 'rec slot season kind density seed colony_r colony_t woff
        /// size_min size_max albedo' (vectors as x,y,z).</summary>
        private static bool Read(string path)
        {
            var slots = new List<string>();
            var kinds = new List<string>();
            var slot = new List<int>();
            var season = new List<int>();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split(' ');
                if (p[0] == "node" && p.Length >= 4)
                {
                    _nodeSize = F(p[1]);
                    _originX = F(p[2]);
                    _originY = F(p[3]);
                }
                else if (p[0] == "slot" && p.Length >= 3) slots.Add($"{p[2]}:{(p.Length > 3 ? p[3] : "")}");
                else if (p[0] == "rec" && p.Length >= 12)
                {
                    slot.Add(int.Parse(p[1], CultureInfo.InvariantCulture));
                    season.Add(int.Parse(p[2], CultureInfo.InvariantCulture));
                    kinds.Add(p[3]);
                }
            }
            if (kinds.Count == 0 || slots.Count == 0 || _nodeSize <= 1f)
            {
                Log.Info($"flora palettes: not armed, {Path.GetFileName(path)} holds no records or no node size");
                return false;
            }
            _slotNames = slots.ToArray();
            _kinds = kinds.ToArray();
            _slot = slot.ToArray();
            _season = season.ToArray();
            _count = _kinds.Length;
            return true;
        }

        /// <summary>The records as 0x3EE670 fills them (s5_flora_palettes_re.md section 1): kind +0 (set at the append), density +4 (clamped
        /// to [0, 2000] as the parser does), seed +8, colony radius +0xC, colony threshold +0x10, weight offset +0x14, size_min +0x18,
        /// size_max +0x28, albedo +0x38 (vec4s, w 1).</summary>
        private static void Fill(string path)
        {
            int i = 0;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split(' ');
                if (p[0] != "rec" || p.Length < 12) continue;
                IntPtr r = _records + i * RecordSize;
                Marshal.WriteInt32(r, -1);
                W(r + 0x04, Math.Max(0f, Math.Min(2000f, F(p[4]))));
                Marshal.WriteInt32(r + 0x08, (int)F(p[5]));
                W(r + 0x0C, F(p[6]));
                W(r + 0x10, F(p[7]));
                W(r + 0x14, F(p[8]));
                Vec(r + 0x18, p[9]);
                Vec(r + 0x28, p[10]);
                Vec(r + 0x38, p[11]);
                i++;
            }
        }

        /// <summary>A world mission's flora system, from FloraStream's tick before its first plan: our entries filed under the carrier
        /// layer, every season, once. False while the grass gather is running (try again next frame) or when nothing can be filed.</summary>
        public static bool Append(IntPtr scene, IntPtr flora, int carrier, out int filed)
        {
            filed = 0;
            if (!Armed || flora == IntPtr.Zero) return true;
            if (_appendedTo == flora) return true;
            IntPtr task = Marshal.ReadIntPtr(flora + FloraRenderTask);
            if (task != IntPtr.Zero && Marshal.ReadByte(task + TaskDone) == 0) return false;
            IntPtr holders = Marshal.ReadIntPtr(scene + SceneLayerHolders);
            IntPtr holder = holders == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(holders + carrier * 8);
            if (holder == IntPtr.Zero)
            {
                _appendedTo = flora;
                Log.Info($"flora palettes: no layer holder {carrier} to carry them; none filed");
                return true;
            }
            var index = KindIndex(out var tree);
            IntPtr heap = Marshal.ReadIntPtr(EngineMap.At(HeapGlobal));
            IntPtr cell = Marshal.AllocHGlobal(8);
            int missing = 0, trees = 0;
            try
            {
                for (int i = 0; i < _count; i++)
                {
                    if (!index.TryGetValue(_kinds[i], out int kind) || kind <= 0)
                    {
                        missing++;
                        continue;
                    }
                    if (tree.Contains(kind))
                    {
                        trees++;
                        continue;
                    }
                    IntPtr r = _records + i * RecordSize;
                    Marshal.WriteInt32(r, kind);
                    IntPtr entry = _entry(_alloc(heap, EntrySize, 8, 3), carrier, holder + 0x28);
                    IntPtr manager = _manager(_alloc(heap, ManagerSize, 8, 3), flora);
                    Marshal.WriteInt32(manager + ManagerKind, kind);
                    Marshal.WriteIntPtr(entry, manager);
                    Marshal.WriteIntPtr(entry + 8, r);
                    Marshal.WriteIntPtr(cell, entry);
                    _push(flora + FloraLists + _season[i] * 0x20, cell);
                    filed++;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(cell);
            }
            _appendedTo = flora;
            string sizes = string.Join(", ", Enumerable.Range(0, 4).Select(s =>
            {
                IntPtr list = flora + FloraLists + s * 0x20;
                return $"{(Marshal.ReadIntPtr(list + 8).ToInt64() - Marshal.ReadIntPtr(list).ToInt64()) / 8}";
            }));
            Log.Info($"flora palettes: {filed} entries filed under layer {carrier} ({missing} records' kinds unknown, {trees} tree kinds left out); season lists now {sizes}");
            return true;
        }

        /// <summary>The flora kinds by name (kind +0x10 name, +0x18 its length; the engine's lookup 0xB2AD0 compares the same) and the
        /// tree-flagged ones (+0x60 &amp; 0x400000).</summary>
        private static Dictionary<string, int> KindIndex(out HashSet<int> tree)
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            tree = new HashSet<int>();
            IntPtr kinds = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            IntPtr kb = Marshal.ReadIntPtr(kinds + 0xC8);
            int n = (int)((Marshal.ReadIntPtr(kinds + 0xD0).ToInt64() - kb.ToInt64()) / 8);
            for (int k = 0; k < n; k++)
            {
                IntPtr kind = Marshal.ReadIntPtr(kb + k * 8);
                if (kind == IntPtr.Zero) continue;
                IntPtr name = Marshal.ReadIntPtr(kind + 0x10);
                int len = Marshal.ReadInt32(kind + 0x18);
                if (name == IntPtr.Zero || len <= 0 || len > 256) continue;
                string s = Marshal.PtrToStringAnsi(name, len);
                if (!map.ContainsKey(s)) map[s] = k;
                if ((Marshal.ReadInt32(kind + 0x60) & TreeFlag) != 0) tree.Add(k);
            }
            return map;
        }

        /// <summary>One of our records, and its slot.</summary>
        public static bool SlotOf(IntPtr record, out int slot)
        {
            slot = -1;
            if (!Armed) return false;
            long d = record.ToInt64() - _records.ToInt64();
            if (d < 0 || d >= (long)_count * RecordSize) return false;
            slot = _slot[(int)(d / RecordSize)];
            return true;
        }

        /// <summary>Whether a slot has a mask on any node within r of (x, y).</summary>
        public static bool Near(int slot, float x, float y, float r)
        {
            bool[] present = TerrainFloraMasks.PalettePresent;
            int slots = TerrainFloraMasks.PaletteSlots, row = TerrainFloraMasks.PaletteRow;
            if (present == null || slot < 0 || slot >= slots) return false;
            int nx = present.Length / slots / Math.Max(1, row);
            int x0 = Math.Max(0, (int)Math.Floor((x - r - _originX) / _nodeSize)), x1 = Math.Min(nx - 1, (int)Math.Floor((x + r - _originX) / _nodeSize));
            int y0 = Math.Max(0, (int)Math.Floor((y - r - _originY) / _nodeSize)), y1 = Math.Min(row - 1, (int)Math.Floor((y + r - _originY) / _nodeSize));
            for (int i = x0; i <= x1; i++)
                for (int j = y0; j <= y1; j++)
                    if (present[(i * row + j) * slots + slot]) return true;
            return false;
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        private static void W(IntPtr at, float v) => Marshal.WriteInt32(at, BitConverter.ToInt32(BitConverter.GetBytes(v), 0));

        private static void Vec(IntPtr at, string xyz)
        {
            string[] p = xyz.Split(',');
            for (int k = 0; k < 3; k++) W(at + k * 4, k < p.Length ? F(p[k]) : 1f);
            W(at + 12, 1f);
        }

        private static bool Same(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            }
            return true;
        }
    }
}
