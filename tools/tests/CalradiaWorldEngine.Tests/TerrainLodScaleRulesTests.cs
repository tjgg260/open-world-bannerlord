using System;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>15a (S5 12-01): the LOD pass / balance patch writes 2^(10 - level) exactly where the engine's 1 &lt;&lt; (10 - level)
    /// was right (levels 0-10) and the true value above it, where the engine's masked shift drew a level-12 node see-through.</summary>
    public class TerrainLodScaleRulesTests
    {
        [Fact]
        public void SameAsTheEngineUpToLevelTen()
        {
            for (int level = 0; level <= 10; level++)
                Assert.Equal((float)(1 << (10 - level)), TerrainLodScaleRules.Scale(level));
        }

        [Fact]
        public void RightAboveLevelTen()
        {
            Assert.Equal(0.5f, TerrainLodScaleRules.Scale(11));
            Assert.Equal(0.25f, TerrainLodScaleRules.Scale(12));
            Assert.Equal(0.125f, TerrainLodScaleRules.Scale(13));
            Assert.Equal(0.0625f, TerrainLodScaleRules.Scale(14));
        }

        [Fact]
        public void TheEnginesShiftWasWrongAboveTen()
        {
            // what the balance computed: movzx ecx, al of (10 - level), then shl edx, cl (x86 masks the count to 5 bits)
            int Engine(int level) => 1 << ((byte)(10 - level) & 31);
            Assert.Equal(1 << 30, Engine(12));
            Assert.Equal(int.MinValue, Engine(11));
            Assert.NotEqual(TerrainLodScaleRules.Scale(12), (float)Engine(12));
        }

        [Fact]
        public void PatchesKeepTheSiteLengths()
        {
            Assert.Equal(35, TerrainLodScaleRules.PassOriginal.Length);
            Assert.Equal(TerrainLodScaleRules.PassOriginal.Length, TerrainLodScaleRules.PassPatched.Length);
            Assert.Equal(32, TerrainLodScaleRules.BalanceOriginal.Length);
            Assert.Equal(TerrainLodScaleRules.BalanceOriginal.Length, TerrainLodScaleRules.BalancePatched.Length);
        }

        [Fact]
        public void PatchesBuildTheExponent()
        {
            // mov edx, 137 ... shl edx, 23 ... movd xmm0, edx -- and no cvtdq2ps left after it
            foreach (byte[] p in new[] { TerrainLodScaleRules.PassPatched, TerrainLodScaleRules.BalancePatched })
            {
                string hex = BitConverter.ToString(p);
                Assert.Contains("BA-89-00-00-00", hex);
                Assert.Contains("C1-E2-17", hex);
                Assert.Contains("66-0F-6E-C2", hex);
                Assert.DoesNotContain("0F-5B-C0", hex);
            }
            // the 0x388 store (1 << level) is kept in both
            Assert.Contains("F3-41-0F-11-82-88-03-00-00", BitConverter.ToString(TerrainLodScaleRules.PassPatched));
            Assert.Contains("F3-41-0F-11-80-88-03-00-00", BitConverter.ToString(TerrainLodScaleRules.BalancePatched));
        }

        [Fact]
        public void ProbeLoopCappedAtTheTablesTen()
        {
            for (int max = 0; max <= 10; max++) Assert.Equal(max, TerrainLodScaleRules.ProbeCount(max));   // as the engine up to 10
            Assert.Equal(10, TerrainLodScaleRules.ProbeCount(11));   // physics 11: read entry 10 (null) -- the crash
            Assert.Equal(10, TerrainLodScaleRules.ProbeCount(12));
            Assert.Equal(int.MinValue, TerrainLodScaleRules.ProbeCount(int.MinValue));   // an empty node map still skips
        }

        [Fact]
        public void ProbeStubAndJumpBytes()
        {
            long site = 0x7ff800001000, stub = 0x7ff7fff00000, skip = site + 0x30, loop = site + 0xf;
            byte[] s = TerrainLodScaleRules.ProbeStub(stub, skip, loop);
            Assert.Equal(34, s.Length);
            string hex = BitConverter.ToString(s);
            Assert.StartsWith("4D-63-F8-49-83-FF-0A-7E-06-41-BF-0A-00-00-00-4D-85-FF-0F-8E", hex);
            Assert.Equal(skip, stub + 24 + BitConverter.ToInt32(s, 20));        // jle skip: rel32 from the end of the jle
            Assert.Equal("BB-08-0C-00-00-E9", BitConverter.ToString(s, 24, 6)); // mov ebx, 0xc08 (as the site's last instruction); jmp
            Assert.Equal(loop, stub + 34 + BitConverter.ToInt32(s, 30));        // jmp loop
            byte[] j = TerrainLodScaleRules.ProbeJump(site, stub);
            Assert.Equal(TerrainLodScaleRules.ProbeOriginal.Length, j.Length);
            Assert.Equal(0xe9, j[0]);
            Assert.Equal(stub, site + 5 + BitConverter.ToInt32(j, 1));
            for (int i = 5; i < j.Length; i++) Assert.Equal(0x90, j[i]);
            // the original's mov ebx, 0xc08 is the stub's
            Assert.Equal("BB-08-0C-00-00", BitConverter.ToString(TerrainLodScaleRules.ProbeOriginal, 8, 5));
        }
    }
}
