using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>fight_stall_men_clock (vc8 run 20261126_205141: a raid ran 300 s with nobody fallen while camp men struck the immortal player 122
    /// times): KeepFightGoing's close-in reads blows between the fight's men only; its end still reads the blows on the player.</summary>
    public class StallRuleTests
    {
        private const float Stall = 40f;

        [Fact]
        public void BlowsOnThePlayerHeldTheCloseInOffBeforeTheSwitch()
        {
            // vc8: no blow between the men for 300 s, the last blow on the player 2 s ago.
            Assert.Equal(StallRule.Step.None, StallRule.Next(false, 300f, 0f, 298f, false, Stall));
        }

        [Fact]
        public void WithTheSwitchTheMenAreWalkedInWhileThePlayerIsStruck()
        {
            Assert.Equal(StallRule.Step.CloseIn, StallRule.Next(true, 300f, 0f, 298f, false, Stall));
            Assert.Equal(StallRule.Step.CloseIn, StallRule.Next(true, 40f, 0f, 39f, false, Stall));   // at the stall time itself
            Assert.Equal(StallRule.Step.None, StallRule.Next(true, 39.9f, 0f, 39f, false, Stall));    // not before
            Assert.True(StallRule.HeldOffByBlowsOnPlayer(300f, 0f, 298f, Stall));
        }

        [Fact]
        public void NoEndWhileThePlayerIsUnderAttackEitherWay()
        {
            // Closed in, the men still not at blows, the player struck a moment ago: the fight is not "fled".
            Assert.Equal(StallRule.Step.None, StallRule.Next(true, 400f, 300f, 399f, true, Stall));
            Assert.Equal(StallRule.Step.None, StallRule.Next(false, 400f, 300f, 399f, true, Stall));
        }

        [Fact]
        public void AllQuietAfterTheCloseInEndsIt()
        {
            Assert.Equal(StallRule.Step.End, StallRule.Next(true, 400f, 350f, 350f, true, Stall));
            Assert.Equal(StallRule.Step.End, StallRule.Next(false, 400f, 350f, 350f, true, Stall));
            Assert.Equal(StallRule.Step.None, StallRule.Next(true, 389f, 350f, 350f, true, Stall));
        }

        [Fact]
        public void WithNoBlowOnThePlayerOnAndOffGiveTheSameAnswers()
        {
            // The switch changes nothing unless the player was struck later than the men struck each other.
            foreach (bool closed in new[] { false, true })
                for (float now = 0f; now <= 200f; now += 2.5f)
                    for (float last = 0f; last <= now; last += 5f)
                    {
                        Assert.Equal(StallRule.Next(false, now, last, last, closed, Stall), StallRule.Next(true, now, last, last, closed, Stall));
                        Assert.False(StallRule.HeldOffByBlowsOnPlayer(now, last, last, Stall));
                    }
        }

        [Fact]
        public void TheSwitchShipsOffUntilItsRunsProveIt() => Assert.Contains("Int(\"fight_stall_men_clock\", 1)", StubShapeTests.Source("BattleSettings.cs"));
    }
}
