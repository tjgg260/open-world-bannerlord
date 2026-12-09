using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>far_shells_drop_own_frame: when FarShells drops the scratch scene instead of reading a chunk.</summary>
    public class FarShellRulesTests
    {
        [Fact]
        public void OffNeverDropsOnItsOwnFrame()
        {
            Assert.False(FarShellRules.DropFirst(on: false, haveScratch: true, inScratch: 40, fullAt: 20));   // today: inline, inside the read
        }

        [Fact]
        public void OnDropsAFullScratchFirst()
        {
            Assert.True(FarShellRules.DropFirst(on: true, haveScratch: true, inScratch: 20, fullAt: 20));    // five shell chunks at weight 4
            Assert.False(FarShellRules.DropFirst(on: true, haveScratch: true, inScratch: 16, fullAt: 20));   // room for one more: read
            Assert.False(FarShellRules.DropFirst(on: true, haveScratch: false, inScratch: 0, fullAt: 20));   // no scratch scene yet
        }
    }
}
