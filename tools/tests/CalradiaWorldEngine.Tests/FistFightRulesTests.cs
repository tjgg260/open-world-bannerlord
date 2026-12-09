using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    public class FistFightRulesTests
    {
        [Fact]
        public void ABlowTakesItsDamageOffAndNeverBelowOne()
        {
            Assert.Equal(88f, FistFightRules.After(100f, 12), 3);
            Assert.Equal(1f, FistFightRules.After(5f, 40), 3);        // an immortal man is never taken to nothing
            Assert.Equal(0.5f, FistFightRules.After(0.5f, 9), 3);     // already under 1: keeps what he has
            Assert.Equal(100f, FistFightRules.After(100f, 0), 3);     // a blow that did nothing
            Assert.Equal(100f, FistFightRules.After(100f, -4), 3);
        }

        [Fact]
        public void AFighterIsOutAtAQuarter()
        {
            Assert.False(FistFightRules.IsOut(26f, 100f));
            Assert.True(FistFightRules.IsOut(25f, 100f));
            Assert.True(FistFightRules.IsOut(1f, 100f));
        }

        [Fact]
        public void AFightEndsInAFewBlowsNotNever()
        {
            // the player's 100 health, fists doing ~10: eight blows put a man out (run 20261124_213543: 58 swings and nobody hurt, before)
            Assert.Equal(8, FistFightRules.BlowsToPutOut(100f, 10));
            float h = 100f;
            int n = 0;
            while (!FistFightRules.IsOut(h, 100f) && n < 100) { h = FistFightRules.After(h, 10); n++; }
            Assert.Equal(8, n);
            Assert.Equal(int.MaxValue, FistFightRules.BlowsToPutOut(100f, 0));
        }
    }
}
