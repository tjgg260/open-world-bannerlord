using System;
using System.IO;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>sky_own_shader_cache: the key and file rules of our module-folder sky bytecode (SkyShaderCacheRules).</summary>
    public class SkyShaderCacheRulesTests
    {
        private static readonly byte[] Src = System.Text.Encoding.ASCII.GetBytes("float4 main_ps() : SV_Target { return 1; }");

        [Fact]
        public void ThePrefixFollowsTheSourceAndBothBuilds()
        {
            string p = SkyShaderCacheRules.Prefix(Src, 0x11111111, 0x22222222);
            Assert.Equal(p, SkyShaderCacheRules.Prefix((byte[])Src.Clone(), 0x11111111, 0x22222222));
            var edited = (byte[])Src.Clone(); edited[edited.Length - 3] = (byte)'0';
            Assert.NotEqual(p, SkyShaderCacheRules.Prefix(edited, 0x11111111, 0x22222222));
            Assert.NotEqual(p, SkyShaderCacheRules.Prefix(Src, 0x11111112, 0x22222222));   // a game update
            Assert.NotEqual(p, SkyShaderCacheRules.Prefix(Src, 0x11111111, 0x22222223));   // another d3dcompiler
            Assert.Equal(24, p.Length);
        }

        [Fact]
        public void EachPermutationHasItsOwnFile()
        {
            string a = SkyShaderCacheRules.Perm("USE_DEPTH_BUFFER_FLIPPING=1;USE_CUBEMAP=1;", "main_ps", "ps_5_0", 0x800, 0);
            Assert.Equal(a, SkyShaderCacheRules.Perm("USE_DEPTH_BUFFER_FLIPPING=1;USE_CUBEMAP=1;", "main_ps", "ps_5_0", 0x800, 0));
            Assert.NotEqual(a, SkyShaderCacheRules.Perm("USE_CUBEMAP=1;", "main_ps", "ps_5_0", 0x800, 0));
            Assert.NotEqual(a, SkyShaderCacheRules.Perm("USE_DEPTH_BUFFER_FLIPPING=1;USE_CUBEMAP=1;", "main_ps", "ps_5_0", 0x801, 0));
            Assert.NotEqual(a, SkyShaderCacheRules.Perm("USE_DEPTH_BUFFER_FLIPPING=1;USE_CUBEMAP=1;", "main_vs", "vs_5_0", 0x800, 0));
        }

        [Fact]
        public void OnlyOurFilesUnderAnotherPrefixAreStale()
        {
            string p = SkyShaderCacheRules.Prefix(Src, 1, 2), q = SkyShaderCacheRules.Prefix(Src, 1, 3);
            string mine = SkyShaderCacheRules.FileName(p, "abc"), old = SkyShaderCacheRules.FileName(q, "abc");
            Assert.False(SkyShaderCacheRules.Stale(mine, p));
            Assert.True(SkyShaderCacheRules.Stale(old, p));
            Assert.False(SkyShaderCacheRules.Stale("12p.sacx", p));             // never anything not named like ours
            Assert.False(SkyShaderCacheRules.Stale("cwe_sky.rs", p));
            Assert.False(SkyShaderCacheRules.Stale(mine + ".tmp", p));
        }

        [Fact]
        public void OnlyWholeDxbcIsTaken()
        {
            var b = new byte[64];
            b[0] = (byte)'D'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'C';
            BitConverter.GetBytes(64u).CopyTo(b, 24);
            Assert.True(SkyShaderCacheRules.ValidDxbc(b));
            Assert.False(SkyShaderCacheRules.ValidDxbc(CutShort(b, 48)));   // cut short
            b[0] = (byte)'X';
            Assert.False(SkyShaderCacheRules.ValidDxbc(b));
            Assert.False(SkyShaderCacheRules.ValidDxbc(null));
        }

        [Fact]
        public void TheTwinIsTheEnginesSecondPass()
        {
            // the two lists the engine passed in 20261127_071234 (07:05:31.922 and 07:05:38.004), in FullDefines form
            const string main = "USE_DIRECTX11=1;RGL_USE_VIRTUAL_TEXTURING=1;SHADER_MODEL_5=1;PIXEL_SHADER=1;USE_DEPTH_BUFFER_FLIPPING=1;" +
                                "SYSTEM_MEDIUM_QUALITY_SHADERS=1;USE_360_PANAROMA=1;USE_CUBEMAP=1;VERTEX_DECLARATION=VDECL_REGULAR;";
            const string probe = "USE_DIRECTX11=1;RGL_USE_VIRTUAL_TEXTURING=1;SHADER_MODEL_5=1;PIXEL_SHADER=1;" +
                                 "SYSTEM_MEDIUM_QUALITY_SHADERS=1;USE_360_PANAROMA=1;USE_CUBEMAP=1;VERTEX_DECLARATION=VDECL_REGULAR;";
            Assert.Equal(probe, SkyShaderCacheRules.Twin(main, "USE_DEPTH_BUFFER_FLIPPING"));
            Assert.Equal(SkyShaderCacheRules.Perm(probe, "main_ps", "ps_5_0", 0x800, 0),
                         SkyShaderCacheRules.Perm(SkyShaderCacheRules.Twin(main, "USE_DEPTH_BUFFER_FLIPPING"), "main_ps", "ps_5_0", 0x800, 0));
            Assert.Null(SkyShaderCacheRules.Twin(probe, "USE_DEPTH_BUFFER_FLIPPING"));   // the probe's pass has no twin to make
            Assert.Null(SkyShaderCacheRules.Twin(null, "USE_DEPTH_BUFFER_FLIPPING"));
        }

        private static byte[] CutShort(byte[] b, int n) { var c = new byte[n]; Array.Copy(b, c, n); return c; }
    }

    /// <summary>sky_own_noise_file: the shipped cwe_cloud_noise.dds holds exactly the bytes CloudNoise.Atlas() makes. To write
    /// it after a change to CloudNoise: set CWE_WRITE_CLOUD_NOISE=1 and run this test once.</summary>
    public class CloudNoiseFileTests
    {
        private static string ShippedPath()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string mod = Path.Combine(d.FullName, "CalradiaWorldEngine");
                if (File.Exists(Path.Combine(mod, "src", "BattleSettings.cs"))) return Path.Combine(mod, "RuntimeAssets", "sky", CloudNoise.FileName);
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void TheShippedFileIsTheAtlasByteForByte()
        {
            byte[] made = CloudNoise.Atlas(out _);
            string path = ShippedPath();
            if (Environment.GetEnvironmentVariable("CWE_WRITE_CLOUD_NOISE") == "1")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, CloudNoise.Dds(made));
            }
            Assert.True(File.Exists(path), path + " missing (CWE_WRITE_CLOUD_NOISE=1 writes it)");
            Assert.True(CloudNoise.FromDds(File.ReadAllBytes(path), out byte[] shipped));
            Assert.Equal(made.Length, shipped.Length);
            for (int i = 0; i < made.Length; i++)
                if (made[i] != shipped[i]) Assert.Fail($"byte {i} differs: made {made[i]}, shipped {shipped[i]}");
        }

        [Fact]
        public void OnlyOurLayoutIsRead()
        {
            var atlas = new byte[CloudNoise.Size * CloudNoise.Size * 4];
            atlas[5] = 7;
            byte[] f = CloudNoise.Dds(atlas);
            Assert.True(CloudNoise.FromDds(f, out byte[] back));
            Assert.Equal(7, back[5]);
            Assert.Equal(0x20534444u, BitConverter.ToUInt32(f, 0));                 // "DDS "
            Assert.Equal((uint)CloudNoise.Size, BitConverter.ToUInt32(f, 12));
            f[12] ^= 1;
            Assert.False(CloudNoise.FromDds(f, out _));                             // another size in the header
            Assert.False(CloudNoise.FromDds(new byte[100], out _));
            Assert.False(CloudNoise.FromDds(null, out _));
        }
    }
}
