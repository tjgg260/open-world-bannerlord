using System;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// 15a (S5 12-01): terrain nodes finer than level 10 drew see-through (terrain_ring_town_level=12, vc13). The terrain's LOD
    /// pass (canon 0x426e20) and its neighbour balance (canon 0x4279e0) write a node's draw scale whenever its draw level
    /// changes: +0x388 = (float)(1 &lt;&lt; level) and +0x3A0 = (float)(1 &lt;&lt; (10 - level)) * [[node+0x10]+0x28]. Above level 10 the
    /// shift count is negative; x86 masks it (the balance through movzx ecx, al: 10 - 12 -> 0xFE -> 30), so the scale reads
    /// 2^30 or -2^31 and the node draws nothing -- the water below shows. TerrainLod.LodScale (managed, at the swap) writes the
    /// right values once with the cached level matching, but the balance runs every frame: the first step to 11 as the camera
    /// comes from farther away, and back to 12, writes the masked shift again. That is why 12 stayed see-through after LodScale.
    /// This patch rewrites only the "1 &lt;&lt; (10 - level)" at both sites (canon 0x426f98 in the pass, 0x427bed in the balance) as
    /// the float 2^(10 - level) built from its exponent bits, (137 - level) &lt;&lt; 23: the same value, exactly, for every level up
    /// to 10, and right above it. Same registers left as the engine's code needs them (checked: rcx / rdx are rewritten before any
    /// read after both sites; no branch lands inside either range). Opt-in: terrain_lod_fine_scale=1 (default 0). Exact bytes
    /// checked at both sites, all or nothing.
    /// </summary>
    internal static class TerrainLodScalePatch
    {
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, UIntPtr size, uint prot, out uint old);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr a, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr size, uint type, uint prot);

        private const int PassSite = 0x426f98, BalanceSite = 0x427bed;
        // The probe pass's per-level mesh loop (TerrainLodScaleRules.ProbeOriginal): the site, its skip and its loop top (canon).
        private const int ProbeSite = 0x1b0201, ProbeSkip = 0x1b0231, ProbeLoop = 0x1b0210;

        public static bool Applied { get; private set; }

        public static void Apply()
        {
            try
            {
                if (!BattleSettings.TerrainLodFineScale) return;
                if (!EngineMap.Known) { Log.Info("terrain lod fine scale: not applied, engine build not known"); return; }
                if (!EngineMap.All(out string why, PassSite, PassSite + TerrainLodScaleRules.PassOriginal.Length - 1, BalanceSite, BalanceSite + TerrainLodScaleRules.BalanceOriginal.Length - 1,
                                   ProbeSite, ProbeSite + TerrainLodScaleRules.ProbeOriginal.Length - 1, ProbeSkip, ProbeLoop))
                {
                    Log.Info("terrain lod fine scale: not applied, " + why);
                    return;
                }
                var sites = new[] { (PassSite, TerrainLodScaleRules.PassOriginal, TerrainLodScaleRules.PassPatched), (BalanceSite, TerrainLodScaleRules.BalanceOriginal, TerrainLodScaleRules.BalancePatched) };
                foreach (var (rva, orig, patched) in sites)
                {
                    var cur = new byte[orig.Length];
                    Marshal.Copy(EngineMap.Must(rva), cur, 0, cur.Length);
                    if (!Same(cur, orig) && !Same(cur, patched)) { Log.Info($"terrain lod fine scale: not applied, unexpected bytes at canon {rva:x}"); return; }
                }
                IntPtr probeAt = EngineMap.Must(ProbeSite);
                var probeCur = new byte[TerrainLodScaleRules.ProbeOriginal.Length];
                Marshal.Copy(probeAt, probeCur, 0, probeCur.Length);
                bool probeDone = probeCur[0] == 0xe9;
                if (!probeDone && !Same(probeCur, TerrainLodScaleRules.ProbeOriginal)) { Log.Info($"terrain lod fine scale: not applied, unexpected bytes at canon {ProbeSite:x}"); return; }
                byte[] probeJump = null;
                if (!probeDone)
                {
                    IntPtr stub = AllocNear(EngineMap.Image, 64);
                    if (stub == IntPtr.Zero) { Log.Info("terrain lod fine scale: not applied, no memory near the engine for the probe stub"); return; }
                    byte[] code = TerrainLodScaleRules.ProbeStub(stub.ToInt64(), EngineMap.Must(ProbeSkip).ToInt64(), EngineMap.Must(ProbeLoop).ToInt64());
                    Marshal.Copy(code, 0, stub, code.Length);
                    FlushInstructionCache(GetCurrentProcess(), stub, (UIntPtr)code.Length);
                    probeJump = TerrainLodScaleRules.ProbeJump(probeAt.ToInt64(), stub.ToInt64());
                }
                foreach (var (rva, _, patched) in sites)
                    Write(EngineMap.Must(rva), patched);
                if (probeJump != null) Write(probeAt, probeJump);
                Applied = true;
                Log.Info("terrain lod fine scale: on -- the LOD pass and balance write 2^(10 - level) as a float (right above level 10; " +
                         $"the same up to 10): 2 sites, canon {PassSite:x} and {BalanceSite:x}; the environment probe's per-level mesh loop " +
                         $"capped at {TerrainLodScaleRules.ProbeCap} (canon {ProbeSite:x}; a node above 10 read past its table: the 15a crash at 0x60C92)");
            }
            catch (Exception e)
            {
                Log.Info($"terrain lod fine scale: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Write(IntPtr at, byte[] bytes)
        {
            VirtualProtect(at, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, at, bytes.Length);
            VirtualProtect(at, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)bytes.Length);
        }

        /// <summary>An executable block within rel32 reach of the engine image (below it, 64 KB steps; as NodeCapPatch).</summary>
        private static IntPtr AllocNear(IntPtr image, int size)
        {
            long start = image.ToInt64() & ~0xFFFFL;
            for (long a = start - 0x10000; a > start - 0x7FF00000L && a > 0; a -= 0x10000)
            {
                IntPtr p = VirtualAlloc(new IntPtr(a), (UIntPtr)size, 0x3000, 0x40);   // MEM_COMMIT|MEM_RESERVE, RWX
                if (p != IntPtr.Zero) return p;
            }
            return IntPtr.Zero;
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
