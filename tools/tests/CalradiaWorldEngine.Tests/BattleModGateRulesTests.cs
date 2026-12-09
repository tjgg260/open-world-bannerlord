using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.BattleModGateRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Mod compatibility, workstream 5 (battle_mod_gate): the list of battle mods' behaviours, how a name is matched, and
    /// when the gate is open.</summary>
    public class BattleModGateRulesTests
    {
        [Theory]
        [InlineData("RBMAI.AiBehaviorLogic", "RBMAI.*", true)]
        [InlineData("RBMAI.AiBehaviorLogic", "rbmai.*", true)]           // case is ignored
        [InlineData("RBMAI", "RBMAI.*", false)]                          // the prefix is "RBMAI." with its dot
        [InlineData("RBMCombat.RangedRework/StuckMissileLogic", "RBMCombat.*", true)]
        [InlineData("RBMCombat.RangedRework+StuckMissileLogic", "RBMCombat.RangedRework/StuckMissileLogic", true)]   // nested: "+" at run time, "/" in text
        [InlineData("SiegeArcherPoints", "SiegeArcherPoints", true)]
        [InlineData("SiegeArcherPoints2", "SiegeArcherPoints", false)]   // exact means exact
        [InlineData("Ns.MyBattleLogic", "*BattleLogic", true)]
        [InlineData("Ns.MyBattleLogic", "*Battle*", true)]
        [InlineData("Ns.Quiet", "*Battle*", false)]
        [InlineData("Anything", "*", false)]                             // a bare star would take every behaviour, ours too
        [InlineData("Anything", "", false)]
        [InlineData("", "Anything", false)]
        public void A_name_is_matched_as_written(string name, string pattern, bool yes) => Assert.Equal(yes, Matches(pattern, name));

        [Fact]
        public void The_text_is_split_at_commas_semicolons_and_spaces_and_none_is_nothing()
        {
            Assert.Equal(new[] { "A.*", "B", "C.D" }, Parse("A.*, B;C.D").Select(e => e.Pattern).ToArray());
            Assert.Empty(Parse("none"));
            Assert.Empty(Parse(""));
            Assert.Empty(Parse(null));
            Assert.Empty(Parse(" , ;"));
        }

        [Fact]
        public void An_entry_can_take_the_agent_events_too()
        {
            var l = Parse("Ns.A, Ns.B+events");
            Assert.False(l[0].Events);
            Assert.True(l[1].Events);
            Assert.Equal("Ns.B", l[1].Pattern);
            Assert.Equal(1, Policy(l, "Ns.A"));
            Assert.Equal(2, Policy(l, "Ns.B"));
            Assert.Equal(0, Policy(l, "Ns.C"));
        }

        [Fact]
        public void The_widest_policy_of_the_matching_entries_wins()
        {
            var l = Parse("Ns.*, Ns.B+events");
            Assert.Equal(2, Policy(l, "Ns.B"));
            Assert.Equal(1, Policy(l, "Ns.Other"));
        }

        [Fact]
        public void The_users_extra_entries_add_and_a_minus_drops_a_default()
        {
            var l = Effective("A.*,B.*,C.D", "E.F, -B.*, -Z.Z");
            Assert.Equal(new[] { "A.*", "C.D", "E.F" }, l.Select(e => e.Pattern).ToArray());   // -Z.Z is not a default: ignored
            Assert.Equal(new[] { "A.*", "B.*", "C.D" }, Effective("A.*,B.*,C.D", "none").Select(e => e.Pattern).ToArray());
            Assert.Equal(new[] { "A.*", "B.*", "C.D" }, Effective("A.*,B.*,C.D", null).Select(e => e.Pattern).ToArray());
        }

        [Fact]
        public void An_extra_entry_replaces_a_default_of_the_same_pattern_so_events_can_be_turned_on()
        {
            var l = Effective("A.*,B.*", "A.*+events");
            Assert.Equal(2, Policy(l, "A.X"));
            Assert.Equal(1, Policy(l, "B.X"));
            Assert.Equal(2, l.Count);
        }

        [Theory]
        [InlineData("TaleWorlds.MountAndBlade.MissionLogic")]
        [InlineData("SandBox.View.Map.MapScreen")]
        [InlineData("NavalDLC.Missions.NavalMissionLogic")]
        [InlineData("CalradiaWorldEngine.Gameplay.Battle.BattleSummary")]
        public void The_games_and_our_own_behaviours_are_never_gated(string name)
        {
            Assert.True(Protected(name));
            Assert.Equal(0, Policy(Parse("TaleWorlds.*, SandBox.*, NavalDLC.*, CalradiaWorldEngine.*, *Logic, *Summary"), name));
        }

        [Fact]
        public void The_gate_is_open_off_in_a_battle_and_for_a_while_after_one()
        {
            Assert.True(IsOpen(false, false, 100, -1, 4));    // off: everything runs
            Assert.True(IsOpen(true, true, 100, 100, 4));     // a battle is on
            Assert.True(IsOpen(true, false, 103, 100, 4));    // its end tick
            Assert.False(IsOpen(true, false, 105, 100, 4));   // closed after the linger
            Assert.False(IsOpen(true, false, 100, -1, 4));    // no battle yet
        }

        // ---- the shipped list

        [Fact]
        public void Every_default_entry_is_a_plain_name_or_one_star_at_an_end()
        {
            foreach (Entry e in Parse(DefaultTypes))
            {
                string core = e.Pattern.Trim('*');
                Assert.True(core.Length > 3, e.Pattern);
                Assert.DoesNotContain("*", core);      // no star in the middle: it would not match as it reads
                Assert.False(e.Events, e.Pattern);     // none ships with its agent hooks gated
                Assert.False(Protected(core), e.Pattern);
            }
        }

        [Fact]
        public void The_defaults_hold_no_entry_twice()
        {
            var names = Parse(DefaultTypes).Select(e => e.Pattern.ToLowerInvariant()).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
        }

        [Theory]
        // names read from the installed mods' DLLs, 12-06 (tools/design/BATTLE_MODS.md)
        [InlineData("RBM.RBMAIPatchLogic")]
        [InlineData("RBM.AgentStatusBar.UnitStatusMissionView")]
        [InlineData("SiegeArcherPoints")]
        [InlineData("RBMAI.AiBehaviorLogic")]
        [InlineData("RBMCombat.RangedRework/StuckMissileLogic")]
        [InlineData("RBMStance.StanceLogic")]
        [InlineData("RBMCampaign.RBMSpectatorDeploymentFinisher")]
        [InlineData("RTSCamera.Logic.RTSCameraLogic")]
        [InlineData("RTSCamera.View.FlyCameraMissionView")]
        [InlineData("RTSCamera.CommandSystem.Logic.CommandSystemLogic")]
        [InlineData("SiegeAIFix.AtkSiegeLogic")]
        [InlineData("BattleMiniMap.BattleMiniMapView")]
        [InlineData("Reinforcement_System.RS_Core")]
        [InlineData("DynamicReinforcements.Battle.BattleStateBehavior")]
        [InlineData("gfrontsSoldiersAcknowledgeOrders.BattleCallOuts")]
        [InlineData("AIInfBattleShout.AmbientChatterMissionBehavior")]
        [InlineData("Perfect_Fire_Arrows.PFA_Core")]
        [InlineData("BannerlordPlus.BattleValueMissionBehavior")]
        [InlineData("BetterBandits.BanditBattleTacticsBehavior")]
        public void The_installed_battle_mods_behaviours_are_gated(string name) => Assert.Equal(1, Policy(Parse(DefaultTypes), name));

        [Theory]
        // world-wide by design, or not battle logic: left running
        [InlineData("MissionSharedLibrary.View.OptionView")]
        [InlineData("MissionLibrary.Controller.MissionBehaviors.AddMissionBehaviourView")]
        [InlineData("BannerlordPlus.HealthDisplayMissionBehavior")]
        [InlineData("BannerlordPlus.SoldierEnnoblementMissionLogic")]
        [InlineData("ServeAsSoldier.Missions.SoldierMission")]
        [InlineData("Fourberie.FStealthMissionLogic")]
        [InlineData("AliveScenes.MissionTownExtraTroopsLogic")]
        [InlineData("Homesteads.HomesteadMissionView")]
        [InlineData("TournamentsXPanded.TXPTournamentMissionController")]
        [InlineData("MCM.SettingsProviderMissionBehavior")]
        [InlineData("BetterBandits.SettingsProviderMissionBehavior")]
        [InlineData("AIInfluence.Anything")]
        public void World_wide_behaviours_are_left_alone(string name) => Assert.Equal(0, Policy(Parse(DefaultTypes), name));
    }
}
