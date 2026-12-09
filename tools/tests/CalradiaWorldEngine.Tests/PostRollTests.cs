using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>hideout_posts_roll (every raid in vc7 and vc8: "0 melee men hold the passes"): the posts are handed out from the men taken into the
    /// fight, not from the camp's list that the taking emptied.</summary>
    public class PostRollTests
    {
        /// <summary>The raid's order: the camp's list, the battle takes its men (the list emptied), then the posts 3 s on.</summary>
        private static List<string> RaidOrder(bool rollOn)
        {
            var roll = new PostRoll<string>();
            var camp = new List<string> { "archer1", "spear1", "spear2" };
            foreach (string man in camp) roll.Took(man);   // HideoutPresence.TakeMen
            camp.Clear();
            return roll.Men(rollOn, camp);                  // HideoutDefence.PostMen
        }

        [Fact]
        public void TheTakingEmptiedTheListBeforeThePostsWithoutTheRoll()
        {
            Assert.Empty(RaidOrder(false));   // vc8: "0 melee men hold the passes and 0 archers the raised spots"
        }

        [Fact]
        public void WithTheRollThePostsFindEveryManTaken()
        {
            Assert.Equal(new[] { "archer1", "spear1", "spear2" }, RaidOrder(true));
        }

        [Fact]
        public void PostsBeforeTheTakingStillFindTheCamp()
        {
            var roll = new PostRoll<string>();
            var camp = new List<string> { "a", "b" };
            Assert.Equal(new[] { "a", "b" }, roll.Men(false, camp));
            Assert.Equal(new[] { "a", "b" }, roll.Men(true, camp));
        }

        [Fact]
        public void EachManOnceWhetherInTheCampOrTaken()
        {
            var roll = new PostRoll<string>();
            roll.Took("a");
            roll.Took("a");
            roll.Took("b");
            Assert.Equal(2, roll.Count);
            Assert.Equal(new[] { "b", "c", "a" }, roll.Men(true, new[] { "b", "c" }));   // the camp's own first, then the taken not already in it
        }

        [Fact]
        public void TheRaidsEndClearsTheRoll()
        {
            var roll = new PostRoll<string>();
            roll.Took("a");
            roll.Clear();
            Assert.Equal(0, roll.Count);
            Assert.Empty(roll.Men(true, null));
        }

        [Fact]
        public void TheSwitchShipsOnSinceItsPairPassed() => Assert.Contains("Int(\"hideout_posts_roll\", 1)", StubShapeTests.Source("BattleSettings.cs"));   // (vc9 20261127_074415 on / 080808 off)
    }
}
