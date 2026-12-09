using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Far grass density, settable. The terrain's flora density-by-distance table (built by 0x3E3EB0 when a scene's
    /// flora is set up) has its band boundaries as q*a + b with constant pairs in .rdata (q = 1 only at foliage_quality 4):
    /// L5 (35, 65) = 100 m, L6 (56, 104) = 160 m, L7 (112, 208) = 320 m, beyond which grass is at its sparsest. Dense grass
    /// at foliage_quality 4 made a coastal view take 59 ms of GPU time (14 ms at quality 1). The six loads of those pairs
    /// are pointed at a block of ours holding the same values, so nothing changes unless battle_settings.txt sets
    /// grass_far_distance (metres, e.g. 160): then the L7 boundary moves there and L5/L6 shrink with it, while the near
    /// bands (to 35 m) stay exactly the engine's. Takes effect for scenes whose flora is built afterwards (all of ours).
    /// tools/re/battle_deadlock_notes.md, "Flora cost".
    /// </summary>
    internal static class FloraPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x3e3eba, 0x3e3ec6, 0x3e3f69, 0x3e3f71, 0x3e3f79, 0x3e3f81 };
        // (site of the 8-byte rip-relative load, index of its float in our block)
        private static readonly (int Site, int Slot)[] Loads =
        {
            (0x3E3EBA, 0), (0x3E3EC6, 1),   // L5 slope, offset
            (0x3E3F71, 2), (0x3E3F81, 3),   // L6
            (0x3E3F69, 4), (0x3E3F79, 5),   // L7
        };

        public static bool Applied { get; private set; }

        public static void Apply()
        {
            try
            {
                int far = BattleSettings.GrassFarDistance;
                if (far <= 0) return;   // native table, no patch
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) return;
                foreach ((int site, int _) in Loads)
                {
                    if (Marshal.ReadByte(EngineMap.Must(site)) != 0xF3 || Marshal.ReadByte(EngineMap.Must(site + 1)) != 0x0F)
                    {
                        Log.Info($"flora patch: unexpected bytes at {site:x}; not applied");
                        return;
                    }
                }
                IntPtr block = OcclusionLeakPatch.AllocNear(image, 64);
                if (block == IntPtr.Zero) return;
                // The boundaries as q*a + b: put each in b with a = 0 so it holds at every quality, never beyond native.
                float f = Math.Max(40f, far);
                float l7 = Math.Min(320f, f), l6 = Math.Min(160f, f * 0.5f), l5 = Math.Min(100f, f * 0.31f);
                float[] values = { 0f, Math.Max(36f, l5), 0f, Math.Max(l5 + 1f, l6), 0f, Math.Max(l6 + 1f, l7) };
                Marshal.Copy(values, 0, block, values.Length);
                foreach ((int site, int slot) in Loads)
                {
                    IntPtr dispAt = EngineMap.Must(site + 4);
                    long disp = block.ToInt64() + slot * 4 - (EngineMap.Must(site + 8).ToInt64());
                    VirtualProtect(dispAt, (UIntPtr)4, 0x40, out uint old);
                    Marshal.WriteInt32(dispAt, (int)disp);
                    VirtualProtect(dispAt, (UIntPtr)4, old, out _);
                }
                Applied = true;
                Log.Info($"flora patch: far grass bands end at {values[1]:F0} / {values[3]:F0} / {values[5]:F0} m (native 100 / 160 / 320 m at foliage quality 4)");
            }
            catch (Exception ex)
            {
                Log.Info($"flora patch failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
