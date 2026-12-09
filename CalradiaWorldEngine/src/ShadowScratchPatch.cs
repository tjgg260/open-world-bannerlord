using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// D056: enlarges the point-light shadow pass's per-worker scratch block (512 KB in vanilla) so a shadowed light with a
    /// lot of geometry inside its radius no longer ends the game. Three imm32 sites (<see cref="ShadowScratchRules"/>):
    /// the block's allocation size and the two end checks, all set to the same size, each checked against its original
    /// bytes, all or nothing; same instruction lengths, no new code.
    ///
    /// battle_settings shadow_scratch_kb: 0 = off (vanilla 512 KB); 1024-16384 = the block size in KB; while it is 0, a
    /// shadow_scratch.txt in the module folder holding the KB turns it on (a test run's -RunFiles). Each worker owns one
    /// block, made the first time its owner draws a shadowed point light and kept, so the cost is the size times the
    /// engine's worker count (about 20 here: 4096 KB = ~80 MB of commit).
    /// Applied at module load, before any campaign or mission scene draws a point light's shadow. A block made at 512 KB
    /// before the patch (only the menu's scene could have one) would now be checked against the larger size: the menu's
    /// lights stay far below 512 KB, so it is never reached, but that is the patch's one risk.
    /// </summary>
    internal static class ShadowScratchPatch
    {
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, UIntPtr size, uint prot, out uint old);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr a, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        /// <summary>The block size in force (bytes), 0 while off.</summary>
        public static int Bytes { get; private set; }

        public static void Apply()
        {
            try
            {
                int kb = BattleSettings.ShadowScratchKb;
                string optIn = System.IO.Path.Combine(ModulePaths.Own, "shadow_scratch.txt");
                if (kb == 0 && System.IO.File.Exists(optIn)) int.TryParse(System.IO.File.ReadAllText(optIn).Trim(), out kb);
                if (kb == 0) { Log.Info("shadow scratch patch: off (shadow_scratch_kb=0): 512 KB a worker, as vanilla"); return; }
                int bytes = ShadowScratchRules.BytesFor(kb);
                if (bytes == 0) { Log.Info($"shadow scratch patch: shadow_scratch_kb={kb} not supported ({ShadowScratchRules.MinKb}-{ShadowScratchRules.MaxKb}, or 0 for off)"); return; }
                var canon = new List<int>();
                foreach (var s in ShadowScratchRules.Sites) canon.Add(s.Rva);
                if (!EngineMap.All(out string why, canon.ToArray())) { Log.Info("shadow scratch patch: not applied, " + why); return; }
                var writes = new List<(IntPtr At, byte[] Patched)>();
                foreach ((int rva, string hex, ShadowScratchRules.Kind _) in ShadowScratchRules.Sites)
                {
                    byte[] orig = ShadowScratchRules.Hex(hex);
                    IntPtr at = EngineMap.Must(rva);
                    var current = new byte[orig.Length];
                    Marshal.Copy(at, current, 0, current.Length);
                    for (int i = 0; i < orig.Length; i++)
                    {
                        if (current[i] != orig[i]) { Log.Info($"shadow scratch patch: site 0x{rva:x} differs (other build, or patched already), nothing written"); return; }
                    }
                    writes.Add((at, ShadowScratchRules.Patched(hex, bytes)));
                }
                foreach ((IntPtr at, byte[] patched) in writes)
                {
                    var size = (UIntPtr)(uint)patched.Length;
                    VirtualProtect(at, size, 0x40, out uint old);
                    Marshal.Copy(patched, 0, at, patched.Length);
                    VirtualProtect(at, size, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), at, size);
                }
                Bytes = bytes;
                Log.Info($"shadow scratch patch: point-light shadow scratch 512 KB -> {kb:N0} KB a worker ({writes.Count} sites; D056)");
            }
            catch (Exception e)
            {
                Log.Info($"shadow scratch patch: failed ({e.Message}); nothing written unless logged above");
            }
        }
    }
}
