using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_serveassoldier (R-112): the rules of living beside the Serve as Soldier mod.</summary>
    public class ServeAsSoldierRulesTests
    {
        [Fact]
        public void SaS_wait_menu_is_unseen_only_while_the_army_moves_and_Enlist_stands_down()
        {
            Assert.True(ServeAsSoldierRules.HidesMenu("party_wait", true, true, false));
            Assert.False(ServeAsSoldierRules.HidesMenu("party_wait", true, true, true));    // halted or camped: the service menu opens
            Assert.False(ServeAsSoldierRules.HidesMenu("party_wait", false, true, false));  // SaS not loaded: native's own, left alone
            Assert.False(ServeAsSoldierRules.HidesMenu("party_wait", true, false, false));  // not attached to an army
        }

        [Fact]
        public void An_army_is_halted_after_ten_still_seconds_or_when_camped()
        {
            Assert.False(ServeAsSoldierRules.Halted(0f, false));
            Assert.False(ServeAsSoldierRules.Halted(9.9f, false));
            Assert.True(ServeAsSoldierRules.Halted(10f, false));
            Assert.True(ServeAsSoldierRules.Halted(0f, true));
        }

        [Theory]
        [InlineData("sas_bait_run")]
        [InlineData("sas_sortie")]
        [InlineData("battle_wait")]
        [InlineData("bandit_ambush")]
        [InlineData("illegal_poachers")]
        [InlineData("gang_war")]
        [InlineData("robbery_aftermath")]
        [InlineData("abandoned_orphan")]
        [InlineData("abandoned_orphan_2")]
        [InlineData("sas_service_record")]
        [InlineData("party_wait_talk_to_other_members")]
        [InlineData("army_wait")]
        [InlineData("encounter")]
        public void Menus_the_player_must_answer_stay_shown(string id) => Assert.False(ServeAsSoldierRules.HidesMenu(id, true, true, false));

        [Fact]
        public void The_army_fight_adapter_runs_for_our_soldier_and_for_any_member_while_SaS_stands_us_down()
        {
            Assert.True(ServeAsSoldierRules.FightAdapterRuns(true, false));
            Assert.True(ServeAsSoldierRules.FightAdapterRuns(false, true));
            Assert.False(ServeAsSoldierRules.FightAdapterRuns(false, false));
        }
    }
}
