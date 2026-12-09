using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D159 (children shown as adults): the age a spawned child is given (ChildAges.cs).</summary>
    public class ChildAgesTests
    {
        [Theory]
        [InlineData(3, 10)]
        [InlineData(6, 13)]
        [InlineData(5, 14)]
        public void TheModelsRangeIsUsedAsNativeDraws(int min, int max)
        {
            for (int i = 0; i < 1000; i++)
            {
                int age = ChildAges.Pick(min, max, i / 1000.0);
                Assert.InRange(age, min, max - 1);   // (RandomInt(min, max): max excluded)
            }
            Assert.Equal(min, ChildAges.Pick(min, max, 0.0));
            Assert.Equal(max - 1, ChildAges.Pick(min, max, 0.999999));
        }

        [Theory]
        [InlineData(0, 0)]      // the model gave nothing
        [InlineData(10, 5)]     // an upside-down range
        [InlineData(18, 40)]    // a grown range
        [InlineData(-3, 8)]
        public void NothingUsableFallsBackToAChildsAges(int min, int max)
        {
            for (int i = 0; i < 100; i++)
                Assert.InRange(ChildAges.Pick(min, max, i / 100.0), ChildAges.FallbackMin, ChildAges.FallbackMax - 1);
        }

        [Fact]
        public void NeverGrown()
        {
            foreach (var (min, max) in new[] { (5, 30), (1, 2), (12, 14), (13, 99), (0, 0) })
                for (int i = 0; i <= 100; i++)
                    Assert.True(ChildAges.Pick(min, max, i / 100.0) < ChildAges.GrownAt);
        }

        [Fact]
        public void RollsOutsideTheUnitAreClamped()
        {
            Assert.Equal(6, ChildAges.Pick(6, 12, -0.5));
            Assert.Equal(11, ChildAges.Pick(6, 12, 1.0));
            Assert.Equal(11, ChildAges.Pick(6, 12, 7.0));
        }
    }
}
