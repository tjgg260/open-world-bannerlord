using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Quests;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:openerguard (battle_opener_running_fight; HOTFIX row 47): a field fight fought in place, then native's battle opener
        /// for its own map event called -- CampaignMission.OpenBattleMission(record), what the encounter menu's "Attack!" calls. With
        /// the guard (on from the profile) it is swallowed: no second mission, the world runs on. Run 20261116_161537 died there
        /// without it (DeploymentMissionController.SetupTeams). The word forces the call; it proves the guard holds, not that play
        /// reaches it. Not in "all".
        /// </summary>
        private IEnumerable<float> OpenerGuardTest()
        {
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the opener guard", 200f, OpenerGuardSteps())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                FieldPlayerBack();
                GoHome();
            }
        }

        private IEnumerable<float> OpenerGuardSteps()
        {
            Check(BattleSettings.BattleOpenerRunningFight, "battle_opener_running_fight on (the profile's value)");
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            if (battles == null) { Fail("  FAIL no battles in the mission"); yield break; }
            foreach (float w in FieldParty(20)) yield return w;
            MobileParty enemy = FieldBand(20);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(60f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            yield return 3f;
            MapEvent ev = MobileParty.MainParty.MapEvent;
            bool fought = battles.FightsForPlayer(ev);
            Check(fought, $"the player's event is fought in place ({ev?.EventType.ToString() ?? "no event"})");
            if (!fought || !BattleSettings.BattleOpenerRunningFight) yield break;   // (the call would be let through: native's mission over the world)
            Settlement town = Settlement.Find("town_V1") ?? Settlement.All.FirstOrDefault(x => x.IsTown);
            string scene = town.LocationComplex.GetScene("center", town.Town.GetWallLevel());   // a real scene (a made-up one crashes a let-through load)
            int swallowed0 = QuestScenes.OpenersSwallowed;
            IMission m = null;
            try { m = CampaignMission.OpenBattleMission(new MissionInitializerRecord(scene)); }
            catch (Exception e) { Record($"  (the opener threw {e.GetType().Name}: {e.Message})"); }
            yield return 2f;
            Check(QuestScenes.OpenersSwallowed == swallowed0 + 1 && ReferenceEquals(m, _world),
                  $"OpenBattleMission(record) for the event fought here is swallowed: {QuestScenes.OpenersSwallowed - swallowed0} swallowed, the world's mission returned {ReferenceEquals(m, _world)}");
            Check(Game.Current.GameStateManager.ActiveState is MissionState && Mission.Current == _world, "no second mission: the world is still the mission");
            foreach (float w in FieldFinish()) yield return w;
            Check(_world.MainAgent != null && Mission.Current == _world, "the world runs on");
        }
    }
}
