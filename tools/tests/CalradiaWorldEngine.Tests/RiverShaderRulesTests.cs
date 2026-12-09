using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-133 step 5: which run-time compile our river shader claims, and that a baked vertex is never taken for a
    /// native (white) one -- the shader keeps native's path on white.</summary>
    public class RiverShaderRulesTests
    {
        private static Dictionary<string, string> D(params string[] kv)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        [Fact]
        public void ClaimsWaterSurfaceRsWithTheFlowMapOnly()
        {
            // the ribbons' real compile: water_surface.rs, wat_canal_clear_2's flags + use_flowmap (0x22ec), as the engine names them
            var ribbon = new Dictionary<string, string>();
            foreach (string f in RiverShaderRules.FlagNames(RiverShaderRules.RibbonFlags)) ribbon[f.ToUpperInvariant()] = "1";
            Assert.True(RiverShaderRules.Claims("../../Shaders/Sources/water_surface.rs", ribbon, "USE_FLOWMAP"));
            Assert.True(RiverShaderRules.Claims(@"C:\game\Shaders\Sources\WATER_SURFACE.RS", D("USE_FLOWMAP", "1"), "use_flowmap"));
            // a plain canal (0x2ec, no use_flowmap) keeps native's
            var canal = new Dictionary<string, string>();
            foreach (string f in RiverShaderRules.FlagNames(RiverShaderRules.RibbonFlags & ~0x2000UL)) canal[f.ToUpperInvariant()] = "1";
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/water_surface.rs", canal, "USE_FLOWMAP"));
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/water_surface.rs", D("USE_FLOWMAP", "0"), "USE_FLOWMAP"));
            // the sea's file is S5's dry draw's (agreed 2026-11-30), and water.rs was the first design's miss
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/water_surface_macro.rs", ribbon, "USE_FLOWMAP"));
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/water.rs", ribbon, "USE_FLOWMAP"));
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/skybox.rs", D("USE_FLOWMAP", "1"), "USE_FLOWMAP"));
            Assert.False(RiverShaderRules.Claims(null, D("USE_FLOWMAP", "1"), "USE_FLOWMAP"));
            Assert.False(RiverShaderRules.Claims("water_surface.rs", D("USE_FLOWMAP", "1"), "USE_FLOWMAP, USE_CAUSTICS"));
            Assert.True(RiverShaderRules.Claims("water_surface.rs", D("USE_FLOWMAP", "1", "USE_CAUSTICS", "1"), "USE_FLOWMAP, USE_CAUSTICS"));
        }

        [Fact]
        public void TheRibbonMaterialIsWaterSurfaceWithItsFlags()
        {
            // vc13 run 20261130_234355: "cwe_ribbon_2 from wat_canal_clear_2 (shader water_surface): shader flags 0x2ec -> 0x22ec"
            Assert.Equal("water_surface", RiverShaderRules.RibbonShader);
            Assert.Equal("water_surface.rs", RiverShaderRules.EntryFile);
            Assert.Equal(new[] { "dynamic_water_reflections", "use_caustics", "displacement", "do_not_use_alpha", "use_foam", "use_depth", "use_flowmap" },
                         RiverShaderRules.FlagNames(RiverShaderRules.RibbonFlags).ToArray());
            Assert.Equal("use_flowmap", RiverShaderRules.WaterSurfaceFlags[13]);   // the bit the run saw added: 0x2000
        }

        // a minimal DXBC container: header, one ISGN chunk with these semantics (index 0 each)
        private static byte[] Dxbc(params string[] semantics)
        {
            var names = new System.Collections.Generic.List<byte>();
            int n = semantics.Length, entries = 8 + 24 * n;
            var offs = new int[n];
            for (int i = 0; i < n; i++) { offs[i] = entries + names.Count; names.AddRange(System.Text.Encoding.ASCII.GetBytes(semantics[i])); names.Add(0); }
            int body = entries + names.Count, chunk = 36;
            var b = new byte[chunk + 8 + body];
            System.Text.Encoding.ASCII.GetBytes("DXBC").CopyTo(b, 0);
            System.BitConverter.GetBytes(b.Length).CopyTo(b, 24);
            System.BitConverter.GetBytes(1).CopyTo(b, 28);
            System.BitConverter.GetBytes(chunk).CopyTo(b, 32);
            System.Text.Encoding.ASCII.GetBytes("ISGN").CopyTo(b, chunk);
            System.BitConverter.GetBytes(body).CopyTo(b, chunk + 4);
            System.BitConverter.GetBytes(n).CopyTo(b, chunk + 8);
            System.BitConverter.GetBytes(8).CopyTo(b, chunk + 12);
            for (int i = 0; i < n; i++) System.BitConverter.GetBytes(offs[i]).CopyTo(b, chunk + 8 + 8 + 24 * i);
            names.ToArray().CopyTo(b, chunk + 8 + entries);
            return b;
        }

        [Fact]
        public void TheCacheRuleTakesWaterSurfaceRsAndNeverTheSeasFiles()
        {
            // vc14 proof run 20261201_015925: 38500p.sacx (native water_surface.rs from 11-23) was served from the cache
            Assert.Equal("SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2",
                         RiverShaderRules.InputSignature(DxbcIdx(("SV_POSITION", 0), ("SV_ClipDistance", 0), ("COLOR", 1), ("COLOR", 2))));
            Assert.True(RiverShaderRules.IsRiverCacheFile(DxbcIdx(("SV_POSITION", 0), ("SV_ClipDistance", 0), ("COLOR", 1), ("COLOR", 2))));
            Assert.False(RiverShaderRules.IsRiverCacheFile(DxbcIdx(("SV_POSITION", 0), ("SV_ClipDistance", 0), ("COLOR", 1), ("COLOR", 2), ("SV_IsFrontFace", 0))));   // the sea's (S5's)
            Assert.False(RiverShaderRules.IsRiverCacheFile(DxbcIdx(("SV_POSITION", 0), ("COLOR", 0), ("TEXCOORD", 2))));
            Assert.False(RiverShaderRules.IsRiverCacheFile(new byte[] { 1, 2, 3 }));
            Assert.False(RiverShaderRules.IsRiverCacheFile(null));
        }

        private static byte[] DxbcIdx(params (string name, int index)[] sem)
        {
            byte[] b = Dxbc(System.Array.ConvertAll(sem, s => s.name));
            for (int i = 0; i < sem.Length; i++) System.BitConverter.GetBytes(sem[i].index).CopyTo(b, 36 + 8 + 8 + 24 * i + 4);
            return b;
        }

        [Fact]
        public void TheDefaultClaimTakesEveryWaterSurfaceCompileAndNeverTheSeas()
        {
            // vc14 proof run 20261201_003055: the only water_surface.rs compiles came with USE_FLOWMAP=0 (the engine names every
            // flag, on or off); the default takes them all -- ours keeps native's look where the flow texture has no water
            string req = BattleSettings.WaterRiverShaderDefines;
            Assert.Equal("", req);
            var seen = D("USE_FLOWMAP", "0", "USE_DEPTH", "1", "DISPLACEMENT", "1", "VERTEX_DECLARATION", "VDECL_BUMP");
            Assert.True(RiverShaderRules.Claims("../../Shaders/Sources/water_surface.rs", seen, req));
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/water_surface_macro.rs", seen, req));   // S5's
            Assert.False(RiverShaderRules.Claims("../../Shaders/Sources/water.rs", seen, req));
        }

        [Fact]
        public void WhiteIsNativeAndNoBakedColourIsWhite()
        {
            Assert.False(RiverShaderRules.IsBaked(0xFFFFFFFFu));
            Assert.False(RiverShaderRules.IsBaked(0xFFFFFFFEu));   // (one step of 255 is under the bar: interpolation noise on white)
            Assert.True(RiverShaderRules.IsBaked(0xFFFFFFFDu));
            // every colour the ribbons give our shader: a unit flow direction keeps r and g from both being 255
            for (int a = 0; a < 360; a += 3)
            {
                double r = a * System.Math.PI / 180.0;
                byte rr = (byte)System.Math.Round(255 * (0.5 + 0.5 * System.Math.Cos(r)));
                byte gg = (byte)System.Math.Round(255 * (0.5 - 0.5 * System.Math.Sin(r)));
                uint c = 0xFF000000u | ((uint)rr << 16) | ((uint)gg << 8) | 0xFFu;   // full foam, full strength: the closest to white
                Assert.True(RiverShaderRules.IsBaked(c), $"angle {a}");
            }
            for (float v = 0f; v < 5f; v += 0.25f) Assert.True(RiverShaderRules.IsBaked(WaterFlowBake.Neutral(v)));
        }

        [Fact]
        public void PackListIsTheDefaultAndParsesAsPixelSums()
        {
            // vc13 run 2 drew native's shader with this list empty; ShaderCreateFail.ParseSums' format: "size:32 hex" per pixel sum.
            Assert.Equal(RiverShaderRules.PackSums, BattleSettings.WaterRiverShaderPack);
            string[] parts = RiverShaderRules.PackSums.Split(';');
            Assert.Single(parts);   // water_surface.rs: one bytecode for both declarations, flipped or not
            foreach (string p in parts)
            {
                string[] f = p.Split(':');
                Assert.Equal(2, f.Length);
                Assert.True(long.Parse(f[0]) > 0);
                Assert.Matches("^[0-9a-f]{32}$", f[1]);
            }
            Assert.Equal("SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2", RiverShaderRules.PackSignature);
            Assert.DoesNotContain("SV_IsFrontFace", RiverShaderRules.PackSignature);   // (the sea's has it: S5's list never takes ours)
        }
    }
}
