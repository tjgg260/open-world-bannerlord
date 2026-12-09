using System.IO;
using System.Text;
using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>WaterShaderCache: the water's cached run-time pixel shaders told by content (S5 16-11, chain4b's no-match).</summary>
    public class WaterShaderCacheTests
    {
        private static byte[] Dxbc(string body)
        {
            var b = new byte[32 + body.Length + 8];
            Encoding.ASCII.GetBytes("DXBC").CopyTo(b, 0);
            Encoding.ASCII.GetBytes(body).CopyTo(b, 32);
            return b;
        }

        [Fact]
        public void A_water_pixel_shader_names_its_simulation_constants() =>
            Assert.True(WaterShaderCache.IsWaterPixelShader(Dxbc("RDEF..foamArray.WaterSimulationParams_t.water_simulation_params")));

        [Fact]
        public void Other_shaders_are_not_water_even_naming_the_water_view() =>
            Assert.False(WaterShaderCache.IsWaterPixelShader(Dxbc("RDEF..water_view_proj.sky_color_0.sky_color_1")));

        // Real bytecode (S5 11-30, audit/water/cache_proof.py: the game's d3dcompiler_47, main_ps ps_5_0, VDECL_REGULAR):
        // our V1 copy of water_surface_macro.rs, and native water.rs -- the source R-133's river shader is generated from.
        private static byte[] Compiled(string name) =>
            File.ReadAllBytes(Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "Fixtures", name));

        [Fact]
        public void Our_compiled_dry_draw_sea_is_water() =>
            Assert.True(WaterShaderCache.IsWaterPixelShader(Compiled("water_sea_ps_dry_draw.bin")));

        [Fact]
        public void The_river_water_pixel_shader_is_not_ours_to_forget() =>
            Assert.False(WaterShaderCache.IsWaterPixelShader(Compiled("water_river_native_ps.bin")));

        [Fact]
        public void Not_DXBC_or_too_short_is_not_water()
        {
            Assert.False(WaterShaderCache.IsWaterPixelShader(Encoding.ASCII.GetBytes("XXXX" + new string('.', 28) + WaterShaderCache.Marker)));
            Assert.False(WaterShaderCache.IsWaterPixelShader(new byte[] { (byte)'D', (byte)'X', (byte)'B', (byte)'C' }));
            Assert.False(WaterShaderCache.IsWaterPixelShader(null));
        }

        [Fact]
        public void The_marker_inside_the_header_does_not_count()
        {
            byte[] b = Dxbc("nothing here");
            Encoding.ASCII.GetBytes("Wat").CopyTo(b, 4);
            Assert.False(WaterShaderCache.IsWaterPixelShader(b));
        }

        [Fact]
        public void Only_pixel_shader_files_are_read()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cwe_wsc_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                byte[] water = Dxbc("WaterSimulationParams_t");
                File.WriteAllBytes(Path.Combine(dir, "38509p.sacx"), water);
                File.WriteAllBytes(Path.Combine(dir, "1031v.sacx"), water);
                Assert.True(WaterShaderCache.IsWaterPixelShaderFile(Path.Combine(dir, "38509p.sacx")));
                Assert.False(WaterShaderCache.IsWaterPixelShaderFile(Path.Combine(dir, "1031v.sacx")));
                Assert.False(WaterShaderCache.IsWaterPixelShaderFile(Path.Combine(dir, "absent9p.sacx")));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
