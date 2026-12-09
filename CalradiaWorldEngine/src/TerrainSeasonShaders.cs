using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// A live season switch drew the wrong ground (blue in spring and winter on build 57; tools/re/TERRAIN_PER_PLACE.md section 13).
    /// Each terrain node caches its compiled shaders in two maps (subobject+0x590 and +0x5c0) read at every draw by 0x322dd0, keyed
    /// (rsi, material, flags) and not by the shader key, so the season in the key is read only on a miss. SetSeason rebuilds the
    /// shader text and the texture arrays (0x450ec0), and a node already drawn keeps sampling its old slices in the new arrays.
    /// The cave at 0x323554 puts the node's season into the map key's flags, in bits 21 and 23, which the masks at 0x323445 and
    /// 0x32344a always clear; after that point r15d is used only as the map key. Each season then has its own entries, so nothing
    /// is freed during a draw and going back to a season reuses its shaders. The first draw of a node in a season compiles as
    /// usual, unless the terrain cache already has that season.
    /// Off unless terrain_season_shaders.txt is in the module folder or battle_settings has terrain_season_shaders=1 (R-97).
    /// </summary>
    internal static class TerrainSeasonShaders
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x323554 };
        private const int Site = 0x323554;
        private static readonly byte[] SiteBytes = { 0x48, 0x89, 0x74, 0x24, 0x58 };   // mov [rsp+0x58], rsi

        private static readonly byte[] Cave =
        {
            0x48, 0x89, 0x74, 0x24, 0x60,                     // mov [rsp+0x60], rsi (0x58 + the return address)
            0x41, 0x8B, 0x85, 0x40, 0x06, 0x00, 0x00,         // mov eax, [r13+0x640] (the node's shader key: season at bits 17 and 18)
            0xA9, 0x00, 0x00, 0x02, 0x00,                     // test eax, 0x20000
            0x74, 0x07,                                       // jz +7
            0x41, 0x81, 0xCF, 0x00, 0x00, 0x20, 0x00,         // or r15d, 0x200000
            0xA9, 0x00, 0x00, 0x04, 0x00,                     // test eax, 0x40000
            0x74, 0x07,                                       // jz +7
            0x41, 0x81, 0xCF, 0x00, 0x00, 0x80, 0x00,         // or r15d, 0x800000
            0xC3                                              // ret
        };

        /// <summary>True once the cave is written and the site points at it (a second <see cref="Apply"/> then does nothing).</summary>
        internal static bool Applied { get; private set; }

        public static void Apply()
        {
            try
            {
                if (Applied) return;
                bool wanted = File.Exists(Path.Combine(ModulePaths.Own, "terrain_season_shaders.txt")) || BattleSettings.TerrainSeasonShadersSetting;
                if (!wanted || !BattleSettings.EnginePatches) return;
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites))
                {
                    Log.Info("terrain season shaders: not applied, another DLL build");
                    return;
                }
                for (int i = 0; i < SiteBytes.Length; i++)
                {
                    if (Marshal.ReadByte(EngineMap.Must(Site) + i) != SiteBytes[i])
                    {
                        Log.Info($"terrain season shaders: not applied, unexpected bytes at 0x{Site:x}");
                        return;
                    }
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 64);
                if (cave == IntPtr.Zero)
                {
                    Log.Info("terrain season shaders: no memory near the engine for the cave");
                    return;
                }
                Marshal.Copy(Cave, 0, cave, Cave.Length);
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)Cave.Length);

                var call = new byte[SiteBytes.Length];
                call[0] = 0xE8;
                BitConverter.GetBytes((int)(cave.ToInt64() - (EngineMap.Must(Site + 5)).ToInt64())).CopyTo(call, 1);
                VirtualProtect(EngineMap.Must(Site), (UIntPtr)call.Length, 0x40, out uint old);
                Marshal.Copy(call, 0, EngineMap.Must(Site), call.Length);
                VirtualProtect(EngineMap.Must(Site), (UIntPtr)call.Length, old, out _);
                FlushInstructionCache(GetCurrentProcess(), EngineMap.Must(Site), (UIntPtr)call.Length);
                Applied = true;
                Log.Info("code patch: terrain season shaders, node shader maps keyed per season");
            }
            catch (Exception e)
            {
                Log.Info($"terrain season shaders: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
