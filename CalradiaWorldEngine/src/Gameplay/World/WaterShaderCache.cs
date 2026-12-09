using System;
using System.IO;
using System.Text;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The water's cached run-time pixel shaders, told by content (WaterDryDraw's ShaderCompileHook entry, AlsoForget). S5, 16-11:
    /// V1's second pair (chain4b, run 03:59) drew no dry hollows -- the create hook saw 1,514 pixel shaders and none of the pack's
    /// three water sums, and no water compile came. The pair before it (chain157) had taken our compiled water out of the engine's
    /// run-time cache at its V1_on world's close; its V1_off world then compiled the NATIVE water from source into new cache files
    /// (38508p / 38509p / 38511p, 15-11 05:48), which the next V1_on world loaded: no pack create to fail, no compile to redirect.
    /// The checksum list only knows our bytecode, so those stayed. A cached pixel shader whose resources name the water surface's
    /// simulation constants is one of the water's; with V1 on it goes too, and the engine compiles the source -- ours.
    /// <para>No switch of its own: it runs only where the water hook registers (water_dry_draw on). Pure: xUnit
    /// WaterShaderCacheTests.</para>
    /// </summary>
    internal static class WaterShaderCache
    {
        /// <summary>The water surface's constant buffer type, in the RDEF block of every water_surface_macro pixel shader.</summary>
        internal const string Marker = "WaterSimulationParams_t";

        internal static bool IsWaterPixelShaderFile(string path)
        {
            if (path == null || !path.EndsWith("p.sacx", StringComparison.OrdinalIgnoreCase)) return false;
            try { return IsWaterPixelShader(File.ReadAllBytes(path)); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>DXBC bytecode naming <see cref="Marker"/>.</summary>
        internal static bool IsWaterPixelShader(byte[] b)
        {
            if (b == null || b.Length < 32 || b[0] != 'D' || b[1] != 'X' || b[2] != 'B' || b[3] != 'C') return false;
            byte[] m = Encoding.ASCII.GetBytes(Marker);
            for (int i = 32; i + m.Length <= b.Length; i++)
            {
                int k = 0;
                while (k < m.Length && b[i + k] == m[k]) k++;
                if (k == m.Length) return true;
            }
            return false;
        }
    }
}
