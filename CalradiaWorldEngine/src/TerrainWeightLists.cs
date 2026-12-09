using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// More weight slices than one texture array holds (tools/re/TERRAIN_PER_PLACE.md section 11). The generator's 0x4548b0 files
    /// each weight map in a list keyed (format, w, h, sublist), and writes sublist 0 at 0x4549e2, so all maps of a size share
    /// one array, which D3D11 stops at 2048 slices. The engine's own split (0x450800) makes further sublists, but only from
    /// 1024 px up, and those sizes are left to it. Below that the cave writes sublist = maps filed so far / slices a list.
    /// A layer's list and slice are read per layer in the shader (layer_weightmap_indices), so a node may span two lists.
    /// The filer's lookup was compiled with sublist 0 inlined (0x454a2e, 0x454a93 compare with a literal), so those two compare with r14d,
    /// free there, and the cave puts the sublist in it too; run without them the launch died creating an array (2026-11-01).
    /// The count restarts at the generator's call of 0x4548b0 (0x451039). Each list takes a register from t96 up, to t127.
    /// The shader header's text changes with the lists, so the engine drops a terrain cache compiled without them.
    /// Off unless terrain_weight_lists.txt (slices a list, a power of two up to 2048) is in the module folder. A world under
    /// that many slices gets the same single list. Below 2048 it is a test: the live world's lists divide with no new build.
    /// </summary>
    internal static class TerrainWeightLists
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x451039, 0x4548b0, 0x4549e2, 0x454a2e, 0x454a93 };
        private const int SublistSite = 0x4549e2, CallSite = 0x451039, Filer = 0x4548b0;
        private static readonly byte[] SublistBytes = { 0xC7, 0x44, 0x24, 0x3C, 0x00, 0x00, 0x00, 0x00 };   // mov dword [rsp+0x3c], 0
        private static readonly (int Site, byte[] Old, byte[] New)[] LookupCompares =
        {
            (0x454A2E, new byte[] { 0x83, 0x78, 0x2C, 0x00 }, new byte[] { 0x44, 0x39, 0x70, 0x2C }),   // cmp dword [rax+0x2c], 0 -> cmp [rax+0x2c], r14d
            (0x454A93, new byte[] { 0x83, 0x7B, 0x2C, 0x00 }, new byte[] { 0x44, 0x39, 0x73, 0x2C }),   // cmp dword [rbx+0x2c], 0 -> cmp [rbx+0x2c], r14d
        };

        public static void Apply()
        {
            try
            {
                string path = Path.Combine(ModulePaths.Own, "terrain_weight_lists.txt");
                if (!File.Exists(path) || !BattleSettings.EnginePatches) return;
                if (!int.TryParse(File.ReadAllText(path).Trim(), out int perList) || perList < 2 || perList > 2048 || (perList & (perList - 1)) != 0)
                {
                    Log.Info("terrain weight lists: terrain_weight_lists.txt must read a power of two up to 2048");
                    return;
                }
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites))
                {
                    Log.Info("terrain weight lists: not applied, another DLL build");
                    return;
                }
                for (int i = 0; i < SublistBytes.Length; i++)
                {
                    if (Marshal.ReadByte(EngineMap.Must(SublistSite) + i) != SublistBytes[i])
                    {
                        Log.Info($"terrain weight lists: not applied, unexpected bytes at 0x{SublistSite:x}");
                        return;
                    }
                }
                foreach (var (site, old, _) in LookupCompares)
                {
                    for (int i = 0; i < old.Length; i++)
                    {
                        if (Marshal.ReadByte(EngineMap.Must(site) + i) != old[i])
                        {
                            Log.Info($"terrain weight lists: not applied, unexpected bytes at 0x{site:x}");
                            return;
                        }
                    }
                }
                if (Marshal.ReadByte(EngineMap.Must(CallSite)) != 0xE8 || EngineMap.Rva(CallSite) + 5 + Marshal.ReadInt32(EngineMap.Must(CallSite + 1)) != EngineMap.Rva(Filer))
                {
                    Log.Info($"terrain weight lists: not applied, unexpected bytes at 0x{CallSite:x}");
                    return;
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 96);
                if (cave == IntPtr.Zero)
                {
                    Log.Info("terrain weight lists: no memory near the engine for the cave");
                    return;
                }
                int shift = 0;
                while ((1 << shift) < perList) shift++;
                const int counterAt = 40, resetAt = 48;
                var code = new List<byte>();
                code.Add(0x50);                                                          // push rax
                code.AddRange(new byte[] { 0x31, 0xC0 });                                // xor eax, eax
                code.AddRange(new byte[] { 0x41, 0x81, 0xF8, 0x00, 0x04, 0x00, 0x00 });  // cmp r8d, 1024 (w; from there the engine's split)
                code.AddRange(new byte[] { 0x7D, 0x0F });                                // jge store
                code.AddRange(new byte[] { 0x8B, 0x05 });                                // mov eax, [rip + to the count]
                code.AddRange(BitConverter.GetBytes(counterAt - (code.Count + 4)));
                code.AddRange(new byte[] { 0xFF, 0x05 });                                // inc dword [rip + to the count]
                code.AddRange(BitConverter.GetBytes(counterAt - (code.Count + 4)));
                code.AddRange(new byte[] { 0xC1, 0xE8, (byte)shift });                   // shr eax, shift
                code.AddRange(new byte[] { 0x41, 0x89, 0xC6 });                          // store: mov r14d, eax (the two lookup compares read it)
                code.AddRange(new byte[] { 0x89, 0x44, 0x24, 0x4C });                    // mov [rsp+0x4c], eax (0x3c + return address + rax)
                code.Add(0x58);                                                          // pop rax
                code.Add(0xC3);                                                          // ret
                while (code.Count < counterAt) code.Add(0xCC);
                code.AddRange(new byte[8]);                                              // the count
                code.AddRange(new byte[] { 0xC7, 0x05 });                                // reset: mov dword [rip + to the count], 0
                code.AddRange(BitConverter.GetBytes(counterAt - (code.Count + 8)));
                code.AddRange(new byte[4]);
                code.Add(0xE9);                                                          // jmp 0x4548b0
                code.AddRange(BitConverter.GetBytes((int)((EngineMap.Must(Filer)).ToInt64() - (cave.ToInt64() + code.Count + 4))));
                Marshal.Copy(code.ToArray(), 0, cave, code.Count);
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)code.Count);

                var sublist = new byte[SublistBytes.Length];
                sublist[0] = 0xE8;                                                       // call the cave, then 3 nops
                BitConverter.GetBytes((int)(cave.ToInt64() - (EngineMap.Must(SublistSite + 5)).ToInt64())).CopyTo(sublist, 1);
                sublist[5] = sublist[6] = sublist[7] = 0x90;
                var call = new byte[5];
                call[0] = 0xE8;
                BitConverter.GetBytes((int)((cave + resetAt).ToInt64() - (EngineMap.Must(CallSite + 5)).ToInt64())).CopyTo(call, 1);
                Write(EngineMap.Must(CallSite), call);       // first, so the count is reset before the first map it counts
                foreach (var (site, _, patched) in LookupCompares) Write(EngineMap.Must(site), patched);
                Write(EngineMap.Must(SublistSite), sublist);
                Log.Info($"code patch: terrain weight lists at {perList} slices a list");
            }
            catch (Exception e)
            {
                Log.Info($"terrain weight lists: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Write(IntPtr at, byte[] bytes)
        {
            VirtualProtect(at, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, at, bytes.Length);
            VirtualProtect(at, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)bytes.Length);
        }
    }
}
