using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Fixes a leak in the engine's software occlusion culler (DepthBufferRasterizerScalarST): whenever its set of
    /// occluder models changes (the dirty byte at +0x80, set as entities with occluders come and go), 0x5245e0 calls
    /// 0x54caf0, which allocates the transformed-vertex arrays again (+0x90, +0x98, +0x1a8, +0x1b0 -- the last two
    /// 16 bytes per occluder vertex, ~3 MB each in the open world) and overwrites the pointers without freeing the old
    /// ones (the destructor 0x5521f0 frees exactly these four with 0x73b0c0). A streamed world changes its occluders
    /// almost every frame: ~3 MB lost per frame, 4 GB per lap of the test ride.
    /// The one call (0x52462c) is pointed at a stub that queues the four old pointers in a ring buffer and then jumps
    /// to 0x54caf0; <see cref="Tick"/> frees each queued block <see cref="DelayFrames"/> frames later, when no
    /// occlusion work of an earlier frame can still be reading it. Only for this exact DLL build and only over the
    /// original bytes; opt-out: "occlusion" in no_world_patches.txt.
    /// </summary>
    internal static class OcclusionLeakPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeFn(IntPtr p);

        private const int CallSite = 0x52462c;      // call 0x54caf0 (the rebuild) in 0x5245e0
        private const int Rebuild = 0x54caf0;
        private const int Free = 0x73b0c0;          // the engine allocator's free(ptr)
        private static readonly int[] Arrays = { 0x90, 0x98, 0x1a8, 0x1b0 };
        private const int Slots = 1 << 16;          // ring of queued pointers (power of two)
        private const int DelayFrames = 8;

        private static IntPtr _ring;                 // [u64 write count][Slots x u64 pointer]
        private static FreeFn _free;
        private static long _read;
        private static readonly Queue<long> History = new Queue<long>();
        public static long Freed { get; private set; }
        public static long FreedBlocks { get; private set; }

        /// <summary>Occluder-set rebuilds so far (each queues its four old arrays).</summary>
        public static long Rebuilds => _ring == IntPtr.Zero ? -1 : Marshal.ReadInt64(_ring) / 4;

        public static bool Applied { get; private set; }

        public static void Apply()
        {
            try
            {
                string skip = Path.Combine(ModulePaths.Own, "no_world_patches.txt");
                if (File.Exists(skip) && File.ReadAllText(skip).Contains("occlusion")) return;
                // Addresses are canon (0x6ac88eb2) and resolved for the running build through EngineMap.
                IntPtr image = EngineMap.Image;
                int callSite = EngineMap.Rva(CallSite), rebuild = EngineMap.Rva(Rebuild), free = EngineMap.Rva(Free);
                if (!EngineMap.Known || callSite < 0 || rebuild < 0 || free < 0) { Log.Info("occlusion leak patch: not applied, " + EngineMap.Why(CallSite)); return; }
                IntPtr site = image + callSite;
                if (Marshal.ReadByte(site) != 0xE8 || callSite + 5 + Marshal.ReadInt32(site + 1) != rebuild)
                {
                    Log.Info("occlusion leak patch: not applied, unexpected bytes at the call site");
                    return;
                }
                _ring = Marshal.AllocHGlobal(8 + 8 * Slots);
                Marshal.WriteInt64(_ring, 0);
                IntPtr stub = AllocNear(image, 256);
                if (stub == IntPtr.Zero)
                {
                    Log.Info("occlusion leak patch: no memory near the engine for the stub");
                    return;
                }
                var code = new List<byte>();
                code.Add(0x53);                                              // push rbx
                code.AddRange(new byte[] { 0x48, 0x89, 0xCB });              // mov rbx, rcx
                code.AddRange(new byte[] { 0x49, 0xBA });                    // mov r10, ring
                code.AddRange(BitConverter.GetBytes(_ring.ToInt64()));
                foreach (int off in Arrays)
                {
                    code.AddRange(new byte[] { 0x48, 0x8B, 0x83 });          // mov rax, [rbx + off]
                    code.AddRange(BitConverter.GetBytes(off));
                    code.AddRange(new byte[] { 0x48, 0x85, 0xC0 });          // test rax, rax
                    code.AddRange(new byte[] { 0x74, 0x15 });                // jz next (21 bytes)
                    code.AddRange(new byte[] { 0xBA, 1, 0, 0, 0 });          // mov edx, 1
                    code.AddRange(new byte[] { 0xF0, 0x49, 0x0F, 0xC1, 0x12 });   // lock xadd [r10], rdx
                    code.AddRange(new byte[] { 0x81, 0xE2 });                // and edx, Slots - 1
                    code.AddRange(BitConverter.GetBytes(Slots - 1));
                    code.AddRange(new byte[] { 0x49, 0x89, 0x44, 0xD2, 0x08 });   // mov [r10 + rdx*8 + 8], rax
                }
                code.AddRange(new byte[] { 0x48, 0x89, 0xD9 });              // mov rcx, rbx
                code.Add(0x5B);                                              // pop rbx
                code.AddRange(new byte[] { 0x48, 0xB8 });                    // mov rax, rebuild
                code.AddRange(BitConverter.GetBytes((image + rebuild).ToInt64()));
                code.AddRange(new byte[] { 0xFF, 0xE0 });                    // jmp rax
                Marshal.Copy(code.ToArray(), 0, stub, code.Count);
                FlushInstructionCache(GetCurrentProcess(), stub, (UIntPtr)code.Count);
                _free = Marshal.GetDelegateForFunctionPointer<FreeFn>(image + free);
                long rel = stub.ToInt64() - (site.ToInt64() + 5);
                VirtualProtect(site + 1, (UIntPtr)4, 0x40, out uint old);
                Marshal.WriteInt32(site + 1, (int)rel);
                VirtualProtect(site + 1, (UIntPtr)4, old, out _);
                FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)5);
                Applied = true;
                Log.Info("code patch: occlusion culler frees its old vertex arrays when it rebuilds");
            }
            catch (Exception e)
            {
                Log.Info($"occlusion leak patch failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Executable memory within a rel32 call of the engine image.</summary>
        internal static IntPtr AllocNear(IntPtr image, int size)
        {
            long start = (image.ToInt64() & ~0xFFFFL) - 0x10000;
            for (long a = start; a > image.ToInt64() - 0x70000000L; a -= 0x10000)
            {
                IntPtr p = VirtualAlloc(new IntPtr(a), (UIntPtr)size, 0x3000, 0x40);   // reserve+commit, RWX
                if (p != IntPtr.Zero) return p;
            }
            return IntPtr.Zero;
        }

        /// <summary>Every frame: frees the blocks queued at least DelayFrames frames ago.</summary>
        public static void Tick()
        {
            if (_ring == IntPtr.Zero) return;
            History.Enqueue(Marshal.ReadInt64(_ring));
            if (History.Count <= DelayFrames) return;
            long safe = History.Dequeue();
            if (safe - _read > Slots) _read = safe - Slots;              // overrun: those few stay leaked
            for (; _read < safe; _read++)
            {
                IntPtr p = Marshal.ReadIntPtr(_ring + 8 + 8 * (int)(_read & (Slots - 1)));
                if (p == IntPtr.Zero) continue;
                _free(p);
                FreedBlocks++;
            }
        }
    }
}
