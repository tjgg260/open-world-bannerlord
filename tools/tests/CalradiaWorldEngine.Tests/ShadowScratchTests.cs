using System;
using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D056: the point-light shadow scratch patch's rules (ShadowScratchRules).</summary>
    public class ShadowScratchTests
    {
        [Fact]
        public void Every_site_holds_vanilla_512_KB_and_keeps_its_opcode_and_length()
        {
            foreach (var s in ShadowScratchRules.Sites)
            {
                byte[] orig = ShadowScratchRules.Hex(s.Bytes);
                Assert.Equal(0x80000, BitConverter.ToInt32(orig, orig.Length - 4));
                byte[] p = ShadowScratchRules.Patched(s.Bytes, 4096 << 10);
                Assert.Equal(orig.Length, p.Length);
                Assert.Equal(orig[0], p[0]);
                Assert.Equal(4096 << 10, BitConverter.ToInt32(p, p.Length - 4));
            }
        }

        [Fact]
        public void The_allocation_and_both_end_checks_are_patched_together()
        {
            // A block made at one size and checked against another overruns the heap (or wastes the block): one size for all.
            Assert.Single(ShadowScratchRules.Sites, s => s.Kind == ShadowScratchRules.Kind.AllocSize);
            Assert.Equal(2, Array.FindAll(ShadowScratchRules.Sites, s => s.Kind == ShadowScratchRules.Kind.LimitCompare).Length);
            Assert.Equal(3, ShadowScratchRules.Sites.Length);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(512, 0)]          // vanilla: nothing to do
        [InlineData(1000, 0)]         // below the floor
        [InlineData(1024, 1 << 20)]
        [InlineData(4096, 4 << 20)]
        [InlineData(16384, 16 << 20)]
        [InlineData(16385, 0)]        // above the ceiling
        [InlineData(-4096, 0)]
        public void Sizes_outside_the_range_leave_the_patch_off(int kb, int bytes)
        {
            Assert.Equal(bytes, ShadowScratchRules.BytesFor(kb));
        }

        [Fact]
        public void A_site_not_holding_0x80000_is_refused()
        {
            Assert.Throws<ArgumentException>(() => ShadowScratchRules.Patched("3d00004000", 4 << 20));
            Assert.Throws<ArgumentException>(() => ShadowScratchRules.Patched("3d0000", 4 << 20));
        }
    }
}
