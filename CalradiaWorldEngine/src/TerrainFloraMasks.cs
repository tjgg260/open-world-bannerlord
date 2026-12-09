using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The flora's masks apart from the textures' weights, so all 16 of a node's slots can draw a texture (tools/re/TERRAIN_PER_PLACE.md section 15).
    /// Flora placement (0x3E6950, on the load's workers and for the near tier) reads a layer's weights in only two places: the coarse image at
    /// node+0x7a0 (0x3E74D7, and 0x3E87DD on the virtual path: none skips the node for that layer, else a point sample against the threshold) and the
    /// fine one at node+0x720 (0x3E77BA: bilinear, clamped). The GPU upload reads node+0x720 on its own (0x4548B0, 0x455650), so it keeps the
    /// texture's weights. The caves give placement our images instead for our world's nodes: records the engine's sampler 0x2CB370 reads as any
    /// other, format 12 at +0x54, width and height at +0x5C and +0x5E, the bytes at +0, so the filter stays the engine's.
    /// terrain_flora_masks_world.bin (native_ground.write_flora_side) is read once when TerrainPalettes meets our world. The caves read only the
    /// block they keep and the unmanaged table; a node of any other terrain goes the engine's way.
    /// Off unless terrain_flora_masks*.bin is in the module folder.
    /// </summary>
    internal static class TerrainFloraMasks
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private const int CoarseSite = 0x3E74D3, CoarseSiteVirtual = 0x3E87D9, FineSite = 0x3E77B6;
        private const int ImageSize = 0x70;
        private static readonly byte[] CoarseBytes = { 0x48, 0x63, 0x45, 0xB0, 0x4C, 0x8B, 0x94, 0xC6, 0xA0, 0x07, 0x00, 0x00 };   // movsxd rax, [rbp-0x50]; mov r10, [rsi+rax*8+0x7a0]
        private static readonly byte[] FineBytes = { 0x48, 0x63, 0x45, 0xB0, 0x49, 0x8B, 0x8C, 0xC2, 0x20, 0x07, 0x00, 0x00 };     // movsxd rax, [rbp-0x50]; mov rcx, [r10+rax*8+0x720]

        // The caves' block: coarse at +0, fine at +160, the flora palettes' gather skip at +320 (armed by FloraPalettes), data at +448:
        // terrain +0, table +8, nodes a row +16, palette table +24, palette slots +32, our palette records' first and end address +40, +48.
        // Code and data share the block, so the rip-relative displacements below are fixed (assembled by S5's scratchpad fp/caves.py).
        // A layer of 16 or more is a flora palette slot (FloraPalettes: FloraStream builds those records with 16 + slot): the palette table's
        // images for our terrain's nodes, none anywhere else -- never a read past the node's 16 layer images.
        internal const int FineCave = 160, SkipCave = 320, DataTerrain = 448, DataTable = 456, DataRow = 464, DataTable2 = 472, DataSlots = 480,
            DataRecordsLo = 488, DataRecordsHi = 496, BlockSize = 512;

        // rsi = the node; ends with its coarse image in r10. rax is free at both sites, the rest stays.
        private static readonly byte[] Coarse =
        {
            0x48, 0x63, 0x45, 0xB0,                             // movsxd rax, [rbp-0x50] (the layer, or 16 + a palette slot)
            0x83, 0xF8, 0x10,                                   // cmp eax, 16
            0x73, 0x38,                                         // jae slot
            0x4C, 0x8B, 0x94, 0xC6, 0xA0, 0x07, 0x00, 0x00,     // mov r10, [rsi+rax*8+0x7a0]
            0x51,                                               // push rcx
            0x48, 0x8B, 0x4E, 0x10,                             // mov rcx, [rsi+0x10] (its terrain)
            0x48, 0x3B, 0x0D, 0xA3, 0x01, 0x00, 0x00,           // cmp rcx, [terrain]
            0x75, 0x20,                                         // jne done
            0x8B, 0x4E, 0x18,                                   // mov ecx, [rsi+0x18] (x)
            0x0F, 0xAF, 0x0D, 0xA7, 0x01, 0x00, 0x00,           // imul ecx, [nodes a row]
            0x03, 0x4E, 0x1C,                                   // add ecx, [rsi+0x1c] (y)
            0xC1, 0xE1, 0x04,                                   // shl ecx, 4
            0x01, 0xC1,                                         // add ecx, eax
            0xD1, 0xE1,                                         // shl ecx, 1
            0x48, 0x8B, 0x05, 0x8E, 0x01, 0x00, 0x00,           // mov rax, [table]
            0x4C, 0x8B, 0x54, 0xC8, 0x08,                       // mov r10, [rax+rcx*8+8]
            0x59,                                               // done: pop rcx
            0xC3,                                               // ret
            0x45, 0x31, 0xD2,                                   // slot: xor r10d, r10d (none)
            0x51,                                               // push rcx
            0x48, 0x8B, 0x4E, 0x10,                             // mov rcx, [rsi+0x10]
            0x48, 0x3B, 0x0D, 0x70, 0x01, 0x00, 0x00,           // cmp rcx, [terrain]
            0x75, 0x34,                                         // jne slot_done
            0x83, 0xE8, 0x10,                                   // sub eax, 16
            0x3B, 0x05, 0x85, 0x01, 0x00, 0x00,                 // cmp eax, [palette slots]
            0x73, 0x29,                                         // jae slot_done
            0x8B, 0x4E, 0x18,                                   // mov ecx, [rsi+0x18]
            0x0F, 0xAF, 0x0D, 0x69, 0x01, 0x00, 0x00,           // imul ecx, [nodes a row]
            0x03, 0x4E, 0x1C,                                   // add ecx, [rsi+0x1c]
            0x0F, 0xAF, 0x0D, 0x6F, 0x01, 0x00, 0x00,           // imul ecx, [palette slots]
            0x01, 0xC1,                                         // add ecx, eax
            0xD1, 0xE1,                                         // shl ecx, 1
            0x48, 0x8B, 0x05, 0x5C, 0x01, 0x00, 0x00,           // mov rax, [palette table]
            0x48, 0x85, 0xC0,                                   // test rax, rax
            0x74, 0x05,                                         // je slot_done
            0x4C, 0x8B, 0x54, 0xC8, 0x08,                       // mov r10, [rax+rcx*8+8]
            0x59,                                               // slot_done: pop rcx
            0xC3,                                               // ret
        };

        // r10 = the node; ends with its fine image in rcx. rdx, r8 and r9 hold the sampler's arguments; rax, r10 and r11 are free before its call.
        // (Reached only when the coarse image was not none, so a slot's fine image is there whenever this runs for one.)
        private static readonly byte[] Fine =
        {
            0x48, 0x63, 0x45, 0xB0,                             // movsxd rax, [rbp-0x50]
            0x83, 0xF8, 0x10,                                   // cmp eax, 16
            0x73, 0x3A,                                         // jae slot
            0x49, 0x8B, 0x8C, 0xC2, 0x20, 0x07, 0x00, 0x00,     // mov rcx, [r10+rax*8+0x720]
            0x4D, 0x8B, 0x5A, 0x10,                             // mov r11, [r10+0x10]
            0x4C, 0x3B, 0x1D, 0x04, 0x01, 0x00, 0x00,           // cmp r11, [terrain]
            0x75, 0x24,                                         // jne done
            0x45, 0x8B, 0x5A, 0x18,                             // mov r11d, [r10+0x18]
            0x44, 0x0F, 0xAF, 0x1D, 0x06, 0x01, 0x00, 0x00,     // imul r11d, [nodes a row]
            0x45, 0x03, 0x5A, 0x1C,                             // add r11d, [r10+0x1c]
            0x41, 0xC1, 0xE3, 0x05,                             // shl r11d, 5
            0x01, 0xC0,                                         // add eax, eax
            0x41, 0x01, 0xC3,                                   // add r11d, eax
            0x48, 0x8B, 0x05, 0xEA, 0x00, 0x00, 0x00,           // mov rax, [table]
            0x4A, 0x8B, 0x0C, 0xD8,                             // mov rcx, [rax+r11*8]
            0xC3,                                               // done: ret
            0x31, 0xC9,                                         // slot: xor ecx, ecx
            0x4D, 0x8B, 0x5A, 0x10,                             // mov r11, [r10+0x10]
            0x4C, 0x3B, 0x1D, 0xD0, 0x00, 0x00, 0x00,           // cmp r11, [terrain]
            0x75, 0x39,                                         // jne slot_done
            0x83, 0xE8, 0x10,                                   // sub eax, 16
            0x3B, 0x05, 0xE5, 0x00, 0x00, 0x00,                 // cmp eax, [palette slots]
            0x73, 0x2E,                                         // jae slot_done
            0x45, 0x8B, 0x5A, 0x18,                             // mov r11d, [r10+0x18]
            0x44, 0x0F, 0xAF, 0x1D, 0xC7, 0x00, 0x00, 0x00,     // imul r11d, [nodes a row]
            0x45, 0x03, 0x5A, 0x1C,                             // add r11d, [r10+0x1c]
            0x44, 0x0F, 0xAF, 0x1D, 0xCB, 0x00, 0x00, 0x00,     // imul r11d, [palette slots]
            0x41, 0x01, 0xC3,                                   // add r11d, eax
            0x45, 0x01, 0xDB,                                   // add r11d, r11d
            0x48, 0x8B, 0x05, 0xB6, 0x00, 0x00, 0x00,           // mov rax, [palette table]
            0x48, 0x85, 0xC0,                                   // test rax, rax
            0x74, 0x04,                                         // je slot_done
            0x4A, 0x8B, 0x0C, 0xD8,                             // mov rcx, [rax+r11*8]
            0xC3,                                               // slot_done: ret
        };

        // In 0x3E87F0 (a layer's season entries, for BuildFlora, the tree groups and the job): our palette records' entries match no layer, so
        // the engine never builds them with their carrier layer's mask nor groups them. Ends with ZF as the original cmp gave it, cleared for ours.
        internal static readonly byte[] Skip =
        {
            0x49, 0x8B, 0x04, 0x14,                             // mov rax, [r12+rdx] (the entry)
            0x4D, 0x8D, 0x34, 0x14,                             // lea r14, [r12+rdx]
            0x44, 0x39, 0x40, 0x30,                             // cmp [rax+0x30], r8d (its layer)
            0x75, 0x19,                                         // jne done
            0x48, 0x8B, 0x40, 0x08,                             // mov rax, [rax+8] (its record)
            0x48, 0x3B, 0x05, 0x8F, 0x00, 0x00, 0x00,           // cmp rax, [records lo]
            0x72, 0x0D,                                         // jb same
            0x48, 0x3B, 0x05, 0x8E, 0x00, 0x00, 0x00,           // cmp rax, [records hi]
            0x73, 0x04,                                         // jae same
            0x48, 0x85, 0xE4,                                   // test rsp, rsp (ZF 0: skipped)
            0xC3,                                               // done: ret
            0x39, 0xC0,                                         // same: cmp eax, eax (ZF 1: the layer's)
            0xC3,                                               // ret
        };

        private static string _path, _palettePath;
        private static IntPtr _block;
        private static bool _failed, _paletteFailed;
        /// <summary>The caves are in and the loaded world has a masks file that has not failed: flora placement reads our images, not the nodes' own.</summary>
        internal static bool Armed => _path != null && !_failed;

        /// <summary>The block (none until armed): FloraPalettes points the gather skip at <see cref="SkipCave"/> and writes our records' range.</summary>
        internal static IntPtr Block => _path == null ? IntPtr.Zero : _block;
        /// <summary>Flora palette slots (0 = none) and, per (x * nodes a row + y) * slots + slot, whether that node has the slot's mask.</summary>
        internal static int PaletteSlots { get; private set; }
        internal static int PaletteRow { get; private set; }
        internal static bool[] PalettePresent { get; private set; }

        public static void Apply()
        {
            try
            {
                // The loaded world's own masks (WorldFiles: the first file of a module with several worlds was another world's).
                string path = WorldFiles.Pick("terrain_flora_masks", ".bin", out string picked);
                if (path == null || !BattleSettings.EnginePatches) return;
                Log.Info($"terrain flora masks: {Path.GetFileName(path)} -- {picked}");
                IntPtr image = EngineMap.Image;
                if (image == IntPtr.Zero) return;
                // (v1.5.6 moved the three sites with their function, 0x3E6950 -> 0x3E70C0; the caves read only [rbp-0x50], which kept its
                // home, the node in rsi / r10 and their own block: one cave for both builds)
                string why = EngineMap.Status;
                if (!EngineMap.Known || !EngineMap.All(out why, CoarseSite, CoarseSiteVirtual, FineSite))
                {
                    Log.Info("terrain flora masks: not applied, " + why);
                    return;
                }
                if (!Same(EngineMap.At(CoarseSite), CoarseBytes) || !Same(EngineMap.At(CoarseSiteVirtual), CoarseBytes) || !Same(EngineMap.At(FineSite), FineBytes))
                {
                    Log.Info("terrain flora masks: not applied, unexpected bytes at the sites");
                    return;
                }
                _block = OcclusionLeakPatch.AllocNear(image, BlockSize);
                if (_block == IntPtr.Zero)
                {
                    Log.Info("terrain flora masks: no memory near the engine for the caves");
                    return;
                }
                var code = new byte[DataTerrain];
                Coarse.CopyTo(code, 0);
                Fine.CopyTo(code, FineCave);
                Skip.CopyTo(code, SkipCave);
                Marshal.Copy(code, 0, _block, code.Length);
                for (int i = DataTerrain; i < BlockSize; i++) Marshal.WriteByte(_block + i, 0);   // terrain 0 until our world's: every node goes the engine's way
                FlushInstructionCache(GetCurrentProcess(), _block, (UIntPtr)code.Length);
                _path = path;
                if (BattleSettings.FloraPalettes)
                {
                    _palettePath = WorldFiles.Pick("terrain_flora_palette", ".bin", out string pickedPalette);
                    if (_palettePath != null) Log.Info($"terrain flora palette: {Path.GetFileName(_palettePath)} -- {pickedPalette}");
                }
                Call(EngineMap.At(CoarseSite), _block);
                Call(EngineMap.At(CoarseSiteVirtual), _block);
                Call(EngineMap.At(FineSite), _block + FineCave);
                Log.Info($"code patch: terrain flora masks armed, {Path.GetFileName(path)}");
            }
            catch (Exception e)
            {
                Log.Info($"terrain flora masks failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>TerrainPalettes met our world, before flora placement: read the masks once, and the caves take this terrain. Called on a load worker,
        /// and again at each season's rebuild, when near flora may be planting: the terrain is only ever replaced, never cleared.</summary>
        public static void OnWorld(IntPtr terrain, int nodesX, int nodesY)
        {
            if (_path == null || _failed) return;
            try
            {
                if (Marshal.ReadIntPtr(_block + DataTable) == IntPtr.Zero && !Load(nodesX, nodesY)) return;
                if (_palettePath != null && !_paletteFailed && Marshal.ReadIntPtr(_block + DataTable2) == IntPtr.Zero) LoadPalette(nodesX, nodesY);
                Marshal.WriteInt64(_block + DataTerrain, terrain.ToInt64());
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Info($"terrain flora masks failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool Load(int nodesX, int nodesY)
        {
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            IntPtr file = ReadAll(_path, out long size);
            if (Marshal.ReadInt32(file) != 0x4D465743 || Marshal.ReadInt32(file + 4) != 1 || Marshal.ReadInt32(file + 8) != nodesX || Marshal.ReadInt32(file + 12) != nodesY)
            {
                _failed = true;
                Release(file);
                Log.Info($"terrain flora masks: not used, {Path.GetFileName(_path)} isn't for a {nodesX} x {nodesY} world");
                return false;
            }
            IntPtr table = Table(file, 16, nodesX * nodesY * 16, null, out int masks);
            Marshal.WriteInt32(_block + DataRow, nodesY);
            Marshal.WriteIntPtr(_block + DataTable, table);
            Log.Info($"terrain flora masks: {masks} masks, {size / 1048576} MB, {(Mapped.ContainsKey(file) ? "mapped from the file (no private copy; flora_masks_mapped)" : "read")} in {t0.ElapsedMilliseconds} ms");
            return true;
        }

        /// <summary>terrain_flora_palette_world.bin (flora_palettes.write_masks): 'CWFP', version 1, nodes x, nodes y, slots, then the same
        /// (size, offset) entries per node and slot. Its table is the block's second, read by the caves for a layer of 16 or more.</summary>
        private static void LoadPalette(int nodesX, int nodesY)
        {
            try
            {
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                IntPtr file = ReadAll(_palettePath, out long size);
                int slots = Marshal.ReadInt32(file + 16);
                if (Marshal.ReadInt32(file) != 0x50465743 || Marshal.ReadInt32(file + 4) != 1 || Marshal.ReadInt32(file + 8) != nodesX || Marshal.ReadInt32(file + 12) != nodesY
                    || slots <= 0 || slots > 4096)
                {
                    _paletteFailed = true;
                    Release(file);
                    Log.Info($"flora palettes: not used, {Path.GetFileName(_palettePath)} isn't for a {nodesX} x {nodesY} world");
                    return;
                }
                var present = new bool[nodesX * nodesY * slots];
                IntPtr table = Table(file, 20, present.Length, present, out int masks);
                PaletteRow = nodesY;
                PalettePresent = present;
                PaletteSlots = slots;
                Marshal.WriteInt32(_block + DataSlots, slots);
                Marshal.WriteIntPtr(_block + DataTable2, table);
                Log.Info($"flora palettes: {masks} masks of {slots} slots, {size / 1048576} MB, {(Mapped.ContainsKey(file) ? "mapped" : "read")} in {t0.ElapsedMilliseconds} ms");
            }
            catch (Exception e)
            {
                _paletteFailed = true;
                Log.Info($"flora palettes: masks failed: {e.GetType().Name}: {e.Message}");
            }
        }

        // flora_masks_mapped: the files mapped read-only instead of copied into private memory (MappedFile). Kept for the process's life:
        // the caves' image records point into them.
        private static readonly System.Collections.Generic.Dictionary<IntPtr, MappedFile> Mapped = new System.Collections.Generic.Dictionary<IntPtr, MappedFile>();

        private static void Release(IntPtr file)
        {
            if (Mapped.TryGetValue(file, out MappedFile m)) { Mapped.Remove(file); m.Dispose(); }
            else Marshal.FreeHGlobal(file);
        }

        private static IntPtr ReadAll(string path, out long size)
        {
            if (BattleSettings.FloraMasksMapped)
            {
                var m = new MappedFile(path);
                size = m.Size;
                Mapped[m.Base] = m;
                return m.Base;
            }
            size = new FileInfo(path).Length;
            IntPtr file = Marshal.AllocHGlobal(new IntPtr(size));
            using (var fh = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var chunk = new byte[1 << 24];
                long at = 0;
                int n;
                while ((n = fh.Read(chunk, 0, chunk.Length)) > 0)
                {
                    Marshal.Copy(chunk, 0, new IntPtr(file.ToInt64() + at), n);
                    at += n;
                }
            }
            return file;
        }

        /// <summary>The caves' table for a mask file's entries (u32 size, u64 offset each, from byte `header` on): per entry the fine and the
        /// coarse image record, or none for size 0. present (optional) gets which entries have a mask.</summary>
        private static IntPtr Table(IntPtr file, int header, int entries, bool[] present, out int masks)
        {
            masks = 0;
            for (int i = 0; i < entries; i++)
            {
                if (Marshal.ReadInt32(file + header + i * 12) != 0) masks++;
            }
            IntPtr table = Zeroed(entries * 16);
            IntPtr images = Zeroed(masks * 2 * ImageSize);
            int used = 0;
            for (int i = 0; i < entries; i++)
            {
                int res = Marshal.ReadInt32(file + header + i * 12);
                if (res == 0) continue;
                long offset = Marshal.ReadInt64(file + header + i * 12 + 4);
                IntPtr coarse = images + used++ * ImageSize;
                IntPtr fine = images + used++ * ImageSize;
                Image(coarse, new IntPtr(file.ToInt64() + offset), 8);
                Image(fine, new IntPtr(file.ToInt64() + offset + 64), res);
                Marshal.WriteIntPtr(table + i * 16, fine);
                Marshal.WriteIntPtr(table + i * 16 + 8, coarse);
                if (present != null) present[i] = true;
            }
            return table;
        }

        /// <summary>A record as the setter 0x4193A0 makes them: format 12, one mip, the bytes at +0.</summary>
        private static void Image(IntPtr at, IntPtr bytes, int size)
        {
            Marshal.WriteIntPtr(at, bytes);
            Marshal.WriteByte(at + 0x12, 3);
            Marshal.WriteInt32(at + 0x54, 12);
            Marshal.WriteInt16(at + 0x5C, (short)size);
            Marshal.WriteInt16(at + 0x5E, (short)size);
            Marshal.WriteInt16(at + 0x60, 1);
            Marshal.WriteInt32(at + 0x62, 0x1020001);
        }


        private static void Call(IntPtr site, IntPtr target)
        {
            var bytes = new byte[12];
            bytes[0] = 0xE8;
            BitConverter.GetBytes((int)(target.ToInt64() - (site + 5).ToInt64())).CopyTo(bytes, 1);
            new byte[] { 0x0F, 0x1F, 0x80, 0x00, 0x00, 0x00, 0x00 }.CopyTo(bytes, 5);   // a 7 byte nop
            VirtualProtect(site, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, site, bytes.Length);
            VirtualProtect(site, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)bytes.Length);
        }

        private static bool Same(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            }
            return true;
        }

        private static IntPtr Zeroed(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i++) Marshal.WriteByte(p + i, 0);
            return p;
        }
    }
}
