using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>quiet_gc: when one compacting GC may run (QuietGcRules; no engine here).</summary>
    public class QuietGcRulesTests
    {
        private const int Gap = QuietGcRules.MinGapMs;
        private const long Grow = QuietGcRules.MinGrowthMb;

        [Fact]
        public void NeverWhenNotQuiet()
        {
            var r = new QuietGcRules();
            Assert.False(r.Due(false, 0, 800));
            Assert.False(r.Due(false, 1000, 800 + Grow * 3));
        }

        [Fact]
        public void OnlyAfterTheHeapGrewFromWhereTheGameFoundIt()
        {
            var r = new QuietGcRules();
            Assert.False(r.Due(true, 0, 800));                       // the first look is the baseline
            Assert.False(r.Due(true, 1000, 800 + Grow - 1));
            Assert.True(r.Due(true, 2000, 800 + Grow));
        }

        [Fact]
        public void AtMostOncePerGapAndGrowthCountsFromTheLastGc()
        {
            var r = new QuietGcRules();
            r.Due(true, 0, 800);
            Assert.True(r.Due(true, 1000, 1000));
            r.Done(1000, 850);
            Assert.False(r.Due(true, 1000 + Gap - 1, 2000));         // too soon, however much it grew
            Assert.False(r.Due(true, 1000 + Gap, 850 + Grow - 1));   // late enough, not grown enough since the last GC
            Assert.True(r.Due(true, 1000 + Gap, 850 + Grow));
            Assert.Equal(1, r.Runs);
        }

        [Fact]
        public void TheGapSurvivesTheTickCountWrapping()
        {
            var r = new QuietGcRules();
            r.Due(true, int.MaxValue - 10, 800);
            r.Done(int.MaxValue - 10, 800);
            Assert.False(r.Due(true, unchecked(int.MaxValue - 10 + Gap - 1), 2000));
            Assert.True(r.Due(true, unchecked(int.MaxValue - 10 + Gap), 2000));
        }

        [Fact]
        public void AFadeCountsOnlyInItsBlack()
        {
            Assert.False(QuietGcRules.InFadeBlack(0));
            Assert.False(QuietGcRules.InFadeBlack(149));
            Assert.True(QuietGcRules.InFadeBlack(150));
            Assert.True(QuietGcRules.InFadeBlack(400));
            Assert.False(QuietGcRules.InFadeBlack(401));
        }

        [Fact]
        public void ARestCountsButAWalkedInVisitMenuDoesNot()
        {
            Assert.True(QuietGcRules.IsRestMenu("cwe_camp", false, false));
            Assert.True(QuietGcRules.IsRestMenu("village_wait_menus", true, false));
            Assert.True(QuietGcRules.IsRestMenu("hideout_wait", true, false));
            // run 20261208_181254: "village" (walked in, unseen) fired five GCs among the villagers
            Assert.False(QuietGcRules.IsRestMenu("village", false, true));
            Assert.False(QuietGcRules.IsRestMenu("village", false, false));
            Assert.False(QuietGcRules.IsRestMenu("raid_wait", true, true));
            Assert.False(QuietGcRules.IsRestMenu(null, true, false));
        }
    }
}
