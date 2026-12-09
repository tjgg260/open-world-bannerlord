using System;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// prt_vis_per_frame (default 0 = native's 64): how many probes' visibility the engine renders a frame after a probe grid
    /// loads (baked_gi's Sargot grid: 2,408 probes).
    /// - The probe visibility render (canon 0x517D20, build 6aeb01c6 0x5183F0; tools/re/PRT_BAKED_GI.md) takes its probes from
    ///   the queue at [obj+0x18..+0x20] (16-byte entries), at most 64 a call: canon 0x5180F3 `mov r13d, 0x40`, then
    ///   `cmp eax, r13d; cmovl r13d, eax`. For each one it renders the depth around the probe.
    /// - Why it matters (11-10/11): the two GPU device removals (TDR, nvlddmkm 153) came in the first world frames of the first
    ///   two loads after the vanilla shader pack's restore, with the main thread inside those frames for ~11 s (our last line
    ///   22:18:13.5, the device lost 22:18:25). Without the pack the same frames found most depth-pass shaders missing
    ///   ("Missing shader from sack: ..._shadowmap" at the first render) and drew little; the visibility then took 1.5 s.
    ///   With the pack each of those frames renders full geometry around 64 probes. A smaller cap spreads it over more frames.
    ///   A lead, not proven: the proof is a watched load with the pack and this switch.
    /// - Applied in the open world only (the director's start, before the grid loads; the queue is empty then), put back to
    ///   64 at the director's scene end, so native missions keep native pacing. The bytes are checked first; a mismatch
    ///   leaves native's cap and logs why.
    /// </summary>
    internal static class PrtVisPacing
    {
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private const int Site = 0x5180F3;   // canon: mov r13d, 0x40 (41 BD 40 00 00 00), then cmp eax, r13d (41 3B C5)
        private static readonly byte[] NativeBytes = { 0x41, 0xBD, 0x40, 0x00, 0x00, 0x00, 0x41, 0x3B, 0xC5 };
        private const int NativeCap = 0x40;
        private static IntPtr _at;
        public static int Cap { get; private set; } = NativeCap;
        public static string Status { get; private set; } = "off (native 64 a frame)";

        public static void Apply()
        {
            int want = BattleSettings.PrtVisPerFrame;
            if (want <= 0 || want >= NativeCap) return;
            try
            {
                if (!EngineMap.All(out string why, Site)) { Status = "not applied: " + why; Log.Info("prt visibility pacing: " + Status); return; }
                IntPtr at = EngineMap.Must(Site);
                int cur = Marshal.ReadInt32(at + 2);
                if (cur != NativeCap && cur != Cap) { Status = $"not applied: the cap reads {cur}"; Log.Info("prt visibility pacing: " + Status); return; }
                for (int i = 0; i < NativeBytes.Length; i++)
                {
                    if (i >= 2 && i < 6) continue;   // the immediate itself (64, or ours if a mission end was missed)
                    if (Marshal.ReadByte(at + i) != NativeBytes[i]) { Status = "not applied: " + EngineMap.Why(Site); Log.Info("prt visibility pacing: " + Status); return; }
                }
                WriteCap(at, want);
                _at = at;
                Cap = want;
                Status = $"{want} probes a frame (native 64)";
                Log.Info($"prt visibility pacing: {Status}, at 0x{at.ToInt64():x}");
            }
            catch (Exception e)
            {
                Status = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info("prt visibility pacing: " + Status);
            }
        }

        /// <summary>The director's scene end: native's 64 again, for every mission after ours.</summary>
        public static void Restore()
        {
            if (_at == IntPtr.Zero || Cap == NativeCap) return;
            try
            {
                WriteCap(_at, NativeCap);
                Cap = NativeCap;
                Status = "restored to native 64";
            }
            catch (Exception e) { Log.Info($"prt visibility pacing: restore failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static void WriteCap(IntPtr at, int cap)
        {
            VirtualProtect(at + 2, (UIntPtr)4, 0x40, out uint old);
            Marshal.WriteInt32(at + 2, cap);
            VirtualProtect(at + 2, (UIntPtr)4, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at + 2, (UIntPtr)4);
        }
    }
}
