using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>battle_stall_watch (vc8 run 20261126_205141: a raid ran 300 s with nobody fallen and the log said nothing): when a stalled count is said.</summary>
    public class StallClockTests
    {
        private static int Said(StallClock c, float from, float to, float step, int value, bool live)
        {
            int n = 0;
            for (float t = from; t <= to + 1e-3f; t += step) if (c.Tick(t, value, live)) n++;
            return n;
        }

        [Fact]
        public void ACountThatDoesNotMoveIsSaidAtThirtySecondsAndEveryThirtyAfter()
        {
            var c = new StallClock();
            Assert.False(c.Tick(0f, 5, true));   // (the first look only starts the clock)
            Assert.Equal(0, Said(c, 0.5f, 29.5f, 0.5f, 5, true));
            Assert.True(c.Tick(30f, 5, true));
            Assert.Equal(0, Said(c, 30.5f, 59.5f, 0.5f, 5, true));
            Assert.True(c.Tick(60f, 5, true));
            Assert.Equal(60f, c.For(60f), 3);
        }

        [Fact]
        public void AChangeStartsItAgain()
        {
            var c = new StallClock();
            c.Tick(0f, 5, true);
            Assert.Equal(0, Said(c, 0.5f, 25f, 0.5f, 5, true));
            Assert.False(c.Tick(25.5f, 6, true));   // (someone fell)
            Assert.Equal(0, Said(c, 26f, 55f, 0.5f, 6, true));
            Assert.True(c.Tick(55.5f, 6, true));
        }

        [Fact]
        public void ATimeItCouldNotMoveIsNoStall()
        {
            var c = new StallClock();
            // (a reserve with no room to stand anyone, or a fight with one side empty: never said)
            Assert.Equal(0, Said(c, 0f, 300f, 0.5f, 5, false));
            Assert.Equal(0f, c.For(300f));
            // ...and once it could, the clock starts from then.
            c.Tick(300f, 5, true);
            Assert.Equal(0, Said(c, 300.5f, 329.5f, 0.5f, 5, true));
            Assert.True(c.Tick(330f, 5, true));
        }

        [Fact]
        public void AStreakIsSaidAtMostTenTimes()
        {
            var c = new StallClock();
            c.Tick(0f, 1, true);
            Assert.Equal(StallClock.MaxSaid, Said(c, 0.5f, 3600f, 0.5f, 1, true));
        }
    }
}
