using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>S5 12-01 (Relay): water_dry_draw picks the sea's pack pixel shaders at run time by their input signature, not by a
    /// per-build checksum list. The data: the pixel creates logged by the probe of V1's two off arms on vc13 (11-30 23:50 and
    /// 12-01 02:01) -- two different sets of sea checksums, one signature -- and the checksums our compile recorded.</summary>
    public class WaterDryPackRulesTests
    {
        private const string Sea = "SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2,SV_IsFrontFace0";

        // (size, checksum, signature) of every create in either probe that carries COLOR1, plus a sample of the others
        private static readonly (int Size, string Sum, string Sig)[] Creates =
        {
            (1112, "88404b2636aba3f43d8a9bce3a049d0e", Sea),                                        // 11-30 run: the sea
            (34724, "6e2a904ea461267108b80b683d9f9976", Sea),
            (42516, "dbe0b82cd5b4a80a83e2597040114041", Sea),
            (6044, "6e0311cc0567ae1b67b36e7eee946f58", Sea),                                        // 12-01 run: the sea
            (44508, "9185809ab7687b2a98c1ecff57d1d091", Sea),
            (52912, "ae3a783991cfe99df3038267fbbc8fa8", Sea),
            (25608, "b31b92f2a575522f53fd4180d2ead865", "SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2"),   // the ribbons' water_surface.rs (R-133)
            (33436, "0ad3701e295be93627991cc27b2d0c62", "SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2"),
            (74056, "8bd201ca7bd4ee6ed2dc1769dd26e9ff", "SV_POSITION0,COLOR0,TEXCOORD2,TEXCOORD0,TEXCOORD1,TEXCOORD3,TEXCOORD6,TEXCOORD7"),
            (9212, "67d8fe1176928ecc2a96a5c95c75fbaf", "SV_POSITION0,COLOR0,TEXCOORD2,TEXCOORD0,TEXCOORD1,TEXCOORD3,TEXCOORD6,TEXCOORD7"),
            (1, "00000000000000000000000000000001", "SV_POSITION0,COLOR0,TEXCOORD2,TEXCOORD0,TEXCOORD1,SV_IsFrontFace0"),
            (1, "00000000000000000000000000000002", "SV_POSITION0,COLOR0,TEXCOORD2,TEXCOORD0,TEXCOORD1,TEXCOORD9,SV_ClipDistance0"),
            (1, "00000000000000000000000000000003", "SV_POSITION0,TEXCOORD0,TEXCOORD2,TEXCOORD3,SV_ClipDistance0"),
        };

        // our water's compiled bytecode, as ShaderCompileHook's list writes it (BitConverter: upper case, dashes)
        private static readonly string[] OursAsListed = { "B3-19-B4-F0-67-43-43-38-A5-DA-D3-A1-55-5A-2D-94", "9E-58-A2-29-CF-34-F1-F9-49-F4-03-D1-5B-40-4B-6D", "15-BF-7E-B4-08-50-E1-90-81-97-68-EE-16-6A-D7-B7" };

        [Fact]
        public void PicksExactlyTheSeaShadersOfBothBuilds()
        {
            string want = WaterDryPackRules.Wanted("1");
            var hit = Creates.Where(c => WaterDryPackRules.IsSeaPack(c.Sig, c.Sum, want, new HashSet<string>())).Select(c => c.Size).OrderBy(x => x).ToArray();
            Assert.Equal(new[] { 1112, 6044, 34724, 42516, 44508, 52912 }, hit);
        }

        [Fact]
        public void NeverTheRiverRibbonsShader()
        {
            Assert.False(WaterDryPackRules.IsSeaPack("SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2", "b31b92f2a575522f53fd4180d2ead865", Sea, null));
        }

        [Fact]
        public void NeverOursOrAnotherRunTimeCompile()
        {
            var ours = new HashSet<string>(OursAsListed.Select(WaterDryPackRules.Normal));
            foreach (string s in OursAsListed)
                Assert.False(WaterDryPackRules.IsSeaPack(Sea, WaterDryPackRules.Normal(s), Sea, ours));
            Assert.True(WaterDryPackRules.IsSeaPack(Sea, "6e0311cc0567ae1b67b36e7eee946f58", Sea, ours));
        }

        [Fact]
        public void NormalMatchesBothWritings()
        {
            Assert.Equal("b319b4f067434338a5dad3a1555a2d94", WaterDryPackRules.Normal("B3-19-B4-F0-67-43-43-38-A5-DA-D3-A1-55-5A-2D-94"));
            Assert.Equal("b319b4f067434338a5dad3a1555a2d94", WaterDryPackRules.Normal("b319b4f067434338a5dad3a1555a2d94"));
            Assert.Equal("", WaterDryPackRules.Normal(null));
        }

        [Fact]
        public void UnreadableOrOffNeverFails()
        {
            Assert.False(WaterDryPackRules.IsSeaPack("?", "6e0311cc0567ae1b67b36e7eee946f58", Sea, null));
            Assert.False(WaterDryPackRules.IsSeaPack(Sea, "", Sea, null));
            Assert.False(WaterDryPackRules.IsSeaPack(Sea, "6e0311cc", Sea, null));
            Assert.False(WaterDryPackRules.IsSeaPack(Sea, "6e0311cc0567ae1b67b36e7eee946f58", "", null));
            Assert.False(WaterDryPackRules.IsSeaPack(Sea + ",TEXCOORD0", "6e0311cc0567ae1b67b36e7eee946f58", Sea, null));
        }

        [Fact]
        public void TheSetting()
        {
            Assert.Equal(Sea, WaterDryPackRules.SeaSignature);
            Assert.Equal(Sea, WaterDryPackRules.Wanted("1"));
            Assert.Equal(Sea, WaterDryPackRules.Wanted("default"));
            Assert.Equal("", WaterDryPackRules.Wanted("0"));
            Assert.Equal("", WaterDryPackRules.Wanted(""));
            Assert.Equal("", WaterDryPackRules.Wanted(null));
            Assert.Equal("SV_POSITION0,COLOR0", WaterDryPackRules.Wanted("SV_POSITION0, COLOR0"));
        }
    }
}
