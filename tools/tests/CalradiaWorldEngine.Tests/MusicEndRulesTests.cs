using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>music_end_by_result (D100): a fight's end theme follows its result.</summary>
    public class MusicEndRulesTests
    {
        [Fact]
        public void A_won_fight_plays_victory_though_its_survivors_run()
        {
            // The audit's case: a cleared camp, its survivors fleeing within 150 m (the old rule: the defeat sting).
            Assert.True(MusicEndRules.Victory(lastEndAt: 100f, lastWon: true, now: 104f, playerStanding: true, enemiesStandingNear: 0));
            Assert.True(MusicEndRules.Victory(100f, true, 104f, true, 3));   // (the result decides, whatever stands near)
        }

        [Fact]
        public void A_fight_not_won_plays_no_fanfare_though_nobody_is_near()
        {
            // The audit's case: a raid ended with 12 bandits standing in their camp, past 150 m (the old rule: the fanfare).
            Assert.False(MusicEndRules.Victory(100f, false, 104f, true, 0));
        }

        [Fact]
        public void An_old_result_does_not_count()
        {
            Assert.True(MusicEndRules.Victory(100f, false, 100f + MusicEndRules.ResultSeconds + 1f, true, 0));
            Assert.False(MusicEndRules.Victory(100f, true, 100f + MusicEndRules.ResultSeconds + 1f, true, 2));
        }

        [Fact]
        public void A_result_from_a_later_time_does_not_count()
        {
            // (mission time restarted: a result stamped after now belongs to another mission)
            Assert.True(MusicEndRules.Victory(500f, false, 10f, true, 0));
        }

        [Fact]
        public void With_no_result_the_standing_enemies_decide()
        {
            Assert.True(MusicEndRules.Victory(-1f, false, 50f, true, 0));
            Assert.False(MusicEndRules.Victory(-1f, true, 50f, true, 1));
            Assert.False(MusicEndRules.Victory(-1f, true, 50f, false, 0));   // the player is down
        }
    }
}
