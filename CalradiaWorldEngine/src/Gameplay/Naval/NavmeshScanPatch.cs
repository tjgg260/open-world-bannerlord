using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// GameEntity.AttachNavigationMeshFaces(id, ...) ties the navmesh faces with a face id to an entity (a ship's deck
    /// moves with the ship). Natively (TaleWorlds.Native.dll 0x4b1640 -> 0x40f490) it finds them by walking the scene's
    /// whole face array -- 3.5M faces on the War Sails world -- comparing ids: ~50-90 ms a call, and a ship attaches its
    /// deck and each boarding point (5-10 calls). A ship's faces are one block at the end of the array
    /// (<see cref="ShipNavmeshFaces"/> records it at import), so the walk can start at the block.
    ///
    /// Detour at 0x40f563 ("xor esi, esi; mov [rsp+0x28], rsi": the loop's byte offset and, set just before, its index
    /// [rsp+0x30] start at 0): a stub loads a start index from a slot we write before each call (0 = the whole array, the
    /// native behaviour) and starts both there. The slot is written only by the Harmony prefix on AttachNavigationMeshFaces
    /// for an id inside a recorded block, and cleared in its postfix. Checked against the engine build and the exact bytes.
    /// </summary>
    internal static class NavmeshScanPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, UIntPtr size, uint prot, out uint old);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr size, uint type, uint prot);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr a, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x40f563, 0x40f56a };
        private const int Site = 0x40f563, Resume = 0x40f56a;
        private static readonly byte[] Original = { 0x33, 0xf6, 0x48, 0x89, 0x74, 0x24, 0x28 };   // xor esi, esi (33 /r form)

        private static IntPtr _slot;
        public static bool Active { get; private set; }
        public static int HintedCalls, Calls;

        public static void Apply(Harmony h)
        {
            if (Active || h == null) return;
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) { Log.Info("navmesh scan patch: no TaleWorlds.Native.dll loaded"); return; }
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) { Log.Info("navmesh scan patch: other engine build"); return; }
                var cur = new byte[Original.Length];
                Marshal.Copy(EngineMap.Must(Site), cur, 0, cur.Length);
                bool ours = cur[0] == 0xe9;
                if (!ours && !Same(cur, Original)) { Log.Info("navmesh scan patch: unexpected bytes at the site"); return; }
                if (!ours)
                {
                    IntPtr block = AllocNear(image, 64);
                    if (block == IntPtr.Zero) { Log.Info("navmesh scan patch: no memory near the engine"); return; }
                    _slot = block + 48;
                    Marshal.WriteInt64(_slot, 0);
                    var code = new List<byte> { 0x48, 0x8b, 0x35 };                     // mov rsi, [rip+slot]
                    code.AddRange(BitConverter.GetBytes((int)(_slot.ToInt64() - (block.ToInt64() + 7))));
                    code.AddRange(new byte[] { 0x89, 0x74, 0x24, 0x30 });              // mov [rsp+0x30], esi
                    code.AddRange(new byte[] { 0x48, 0xc1, 0xe6, 0x03 });              // shl rsi, 3
                    code.AddRange(new byte[] { 0x48, 0x89, 0x74, 0x24, 0x28 });        // mov [rsp+0x28], rsi
                    code.Add(0xe9);                                                    // jmp Resume
                    code.AddRange(BitConverter.GetBytes((int)(EngineMap.Must(Resume).ToInt64() - (block.ToInt64() + code.Count + 4))));
                    Marshal.Copy(code.ToArray(), 0, block, code.Count);
                    FlushInstructionCache(GetCurrentProcess(), block, (UIntPtr)code.Count);
                    var jmp = new List<byte> { 0xe9 };
                    jmp.AddRange(BitConverter.GetBytes((int)(block.ToInt64() - (EngineMap.Must(Site + 5).ToInt64()))));
                    jmp.AddRange(new byte[] { 0x90, 0x90 });
                    IntPtr at = EngineMap.Must(Site);
                    VirtualProtect(at, (UIntPtr)jmp.Count, 0x40, out uint old);
                    Marshal.Copy(jmp.ToArray(), 0, at, jmp.Count);
                    VirtualProtect(at, (UIntPtr)jmp.Count, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)jmp.Count);
                }
                else
                {
                    Log.Info("navmesh scan patch: site already detoured (a second copy of the module?); hints off");
                    return;
                }
                var prefix = new HarmonyMethod(typeof(NavmeshScanPatch), nameof(AttachPrefix));
                var postfix = new HarmonyMethod(typeof(NavmeshScanPatch), nameof(AttachPostfix));
                h.Patch(AccessTools.Method(typeof(GameEntity), nameof(GameEntity.AttachNavigationMeshFaces)), prefix, postfix);
                h.Patch(AccessTools.Method(typeof(WeakGameEntity), nameof(WeakGameEntity.AttachNavigationMeshFaces)), prefix, postfix);
                Active = true;
                Log.Info("navmesh scan patch: AttachNavigationMeshFaces starts at a ship's face block (0x40f563 detoured)");
            }
            catch (Exception e)
            {
                Log.Info($"navmesh scan patch failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void AttachPrefix(int faceGroupId)
        {
            Calls++;
            long first = ShipNavmeshFaces.FirstFaceOf(faceGroupId);
            if (first <= 0) first = NavmeshImportPatch.FirstFaceOf(faceGroupId);   // any incrementally imported block (bridges, ...)
            if (first > 0)
            {
                Marshal.WriteInt64(_slot, first);
                HintedCalls++;
            }
        }

        private static void AttachPostfix() => Marshal.WriteInt64(_slot, 0);

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static IntPtr AllocNear(IntPtr image, int size)
        {
            long start = image.ToInt64() & ~0xFFFFL;
            for (long a = start - 0x10000; a > start - 0x7FF00000L && a > 0; a -= 0x10000)
            {
                IntPtr p = VirtualAlloc(new IntPtr(a), (UIntPtr)size, 0x3000, 0x40);
                if (p != IntPtr.Zero) return p;
            }
            return IntPtr.Zero;
        }
    }
}
