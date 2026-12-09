using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    public class XmlPoolRulesTests
    {
        private const long MB = 1L << 20;

        [Fact]
        public void ShippedWorldKeeps512() => Assert.Equal(512, XmlPoolRules.PoolMbFor(0, (long)(8.9 * MB)));

        [Fact]
        public void NoSceneKeeps512() => Assert.Equal(512, XmlPoolRules.PoolMbFor(0, 0));

        [Fact]
        public void WholeMapSceneGetsFourTimes() => Assert.Equal(1754, XmlPoolRules.PoolMbFor(0, 459_800_000));

        [Fact]
        public void HugeSceneCapsBelowTwoGigabytes()
        {
            int mb = XmlPoolRules.PoolMbFor(0, 2000 * MB);
            Assert.Equal(1792, mb);
            Assert.True(((long)mb << 20) < int.MaxValue);   // the patched imm32 stays a positive int
        }

        [Theory]
        [InlineData(1024, 1024)]
        [InlineData(5000, 1792)]
        [InlineData(8, 32)]
        public void SetValueIsClamped(int set, int want) => Assert.Equal(want, XmlPoolRules.PoolMbFor(set, 0));

        [Fact]
        public void ArenaUntouchedForShippedWorld() => Assert.Equal(4, XmlPoolRules.ArenaMbFor(0, (long)(8.9 * MB)));

        [Fact]
        public void ArenaRaisedForWholeMap() => Assert.Equal(1024, XmlPoolRules.ArenaMbFor(0, 459_800_000));

        // The streamed whole map (cwe_naval_w1 after stream_settlements, 12,151,000 bytes): run 20261207_134603 overflowed the
        // engine's 4 MB arena at Native+0xE0688 with the old 64 MB step.
        [Fact]
        public void ArenaRaisedForStreamedWholeMap() => Assert.Equal(48, XmlPoolRules.ArenaMbFor(0, 12_151_000));

        [Fact]
        public void ListPoolRaisedForStreamedWholeMap() => Assert.Equal(16, XmlPoolRules.ListPoolMbFor(0, 12_151_000));

        [Fact]
        public void ArenaGrowsWithTheScene() => Assert.Equal(400, XmlPoolRules.ArenaMbFor(0, 100L * MB));

        [Fact]
        public void ListPoolUntouchedForShippedWorld() => Assert.Equal(4, XmlPoolRules.ListPoolMbFor(0, (long)(8.9 * MB)));

        [Fact]
        public void ListPoolRaisedForWholeMap() => Assert.Equal(256, XmlPoolRules.ListPoolMbFor(0, 459_800_000));

        [Theory]
        [InlineData(1, 4)]
        [InlineData(256, 256)]
        [InlineData(9999, 1792)]
        public void ArenaSetValueIsClamped(int set, int want) => Assert.Equal(want, XmlPoolRules.ArenaMbFor(set, 0));
    }
}
