using System;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The chunk size of render prep's per-view entity pass (performance lane, 2026-10-20). Render prep 0x1B8750 runs,
    /// for each view, a parallel_for (0x1D6570) over the view's entity list with body 0x1CECA0 (-> 0x1C97D0, the
    /// per-entity flag / visibility pass) and a largest chunk of 64 (0x1B8C13: mov r9d, 0x40). The main thread runs its
    /// own share and then busy-spins (0x1D6AD1) until every chunk taken by a worker is done; with workers waking late or
    /// descheduled on a busy machine, that straggler chunk was the biggest single spin site (~7% of the main thread).
    /// A smaller chunk shortens the straggler. In-place: the imm32 of that instruction only, after checking the image
    /// stamp and the instruction bytes. battle_settings render_prep_grain (0 = native 64); main thread only (the same
    /// thread runs render prep, so the instruction is never rewritten while it executes).
    /// </summary>
    internal static class ParallelGrainPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x1b8c13 };
        private const int Site = 0x1B8C13;              // 41 B9 <imm32>: mov r9d, imm32 (the grain argument)
        private const int NativeGrain = 0x40;

        public static int Current { get; private set; } = NativeGrain;

        /// <summary>Sets the grain (1-1024; 0 = native 64). Returns false (and changes nothing) if the bytes are not
        /// the expected instruction.</summary>
        public static bool Set(int grain)
        {
            try
            {
                if (grain <= 0) grain = NativeGrain;
                grain = Math.Max(1, Math.Min(1024, grain));
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return false;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) { Log.Info("render prep grain: wrong engine build, not patched"); return false; }
                IntPtr at = EngineMap.Must(Site);
                if (Marshal.ReadByte(at) != 0x41 || Marshal.ReadByte(at + 1) != 0xB9) { Log.Info("render prep grain: unexpected bytes, not patched"); return false; }
                int now = Marshal.ReadInt32(at + 2);
                if (now != Current) { Log.Info($"render prep grain: imm {now} is not ours ({Current}), not patched"); return false; }
                if (now == grain) return true;
                if (!VirtualProtect(at + 2, (UIntPtr)4, 0x40, out uint old)) return false;
                Marshal.WriteInt32(at + 2, grain);
                VirtualProtect(at + 2, (UIntPtr)4, old, out _);
                FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)6);
                Current = grain;
                Log.Info($"render prep grain: per-view entity pass chunk {grain} (native {NativeGrain})");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"render prep grain: failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }
    }
}
