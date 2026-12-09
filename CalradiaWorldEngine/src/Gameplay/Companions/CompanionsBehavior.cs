using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>The campaign side of the companions' talk: the deeds they remark on, the campfire's conversation and its
    /// camp-menu option. Nothing saved (added after CampMenuBehavior: its option goes on the camp menu).</summary>
    public class CompanionsBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            Deeds.Clear();
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.OnPlayerBattleEndEvent.AddNonSerializedListener(this, Deeds.OnPlayerBattleEnd);
            CampaignEvents.RaidCompletedEvent.AddNonSerializedListener(this, Deeds.OnRaidCompleted);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, Deeds.OnHeroKilled);
            CampaignEvents.OnQuestCompletedEvent.AddNonSerializedListener(this, Deeds.OnQuestCompleted);
        }

        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            Campfire.AddDialogs(starter);
            Camp.CampEvening.AddDialogs(starter);   // R-151: the quarrel, the deserter, a companion who comes over (conditions hold them to the evening)
            starter.AddGameMenuOption(Pacing.CampRest.CampMenu, "cwe_camp_fire", "{=!}Sit by the fire with your companions",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Conversation;
                    return BattleSettings.Campfire && Campfire.Companions().Count > 0;
                },
                args => Campfire.FromCampMenu(), false, 1);
        }
    }
}
