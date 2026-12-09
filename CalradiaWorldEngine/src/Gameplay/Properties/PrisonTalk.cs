using System;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// Prison management from the dungeon guard (battle_settings prison_talk): native's menu options "Donate prisoners" and "Manage
    /// prisoners" (PlayerTownVisitCampaignBehavior's town_keep_dungeon and castle_dungeon menus, with its own conditions) as lines of
    /// the guard's talk, his state "prison_guard_talk" (GuardsCampaignBehavior):
    /// <list type="bullet">
    /// <item>"I have prisoners to leave in your keeping." in a town or castle of the player's realm that is not his own, with
    /// prisoners in his party: the guard takes them (native's donate screen opens when the talk ends), or says the dungeon is
    /// full (Party.PrisonerSizeLimit);</item>
    /// <item>"Show me the prisoners of my dungeon." in a town or castle of his own clan (his realm): native's manage prisoners
    /// screen.</item>
    /// </list>
    /// The conditions are native's; the screens are native's. The keep door's choices (vc6_realm) stay as they are.
    /// </summary>
    public class PrisonTalk : CampaignBehaviorBase
    {
        public static int Opened { get; private set; }
        public static string Last { get; private set; } = "";

        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore) { }

        private static bool Guard => BattleSettings.PrisonTalk && Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.IsFortification &&
                                      CharacterObject.OneToOneConversationCharacter?.Occupation == Occupation.PrisonGuard;

        private static bool CanDonate => Guard && Settlement.CurrentSettlement.OwnerClan != Clan.PlayerClan && Settlement.CurrentSettlement.MapFaction == Hero.MainHero.MapFaction &&
                                         MobileParty.MainParty != null && MobileParty.MainParty.PrisonRoster.TotalManCount > 0;

        private static bool Full => Settlement.CurrentSettlement?.Party != null && Settlement.CurrentSettlement.Party.PrisonerSizeLimit <= Settlement.CurrentSettlement.Party.NumberOfPrisoners;

        private static bool CanManage => Guard && Settlement.CurrentSettlement.OwnerClan == Clan.PlayerClan && Settlement.CurrentSettlement.MapFaction == Hero.MainHero.MapFaction;

        private static void AddDialogs(CampaignGameStarter s)
        {
            s.AddPlayerLine("cwe_prison_donate", "prison_guard_talk", "cwe_prison_donate_r", "{=!}I have prisoners to leave in your keeping.", () => CanDonate, null, 150);
            s.AddDialogLine("cwe_prison_donate_full", "cwe_prison_donate_r", "prison_guard_talk", "{=!}There is no room left in the dungeon, {?PLAYER.GENDER}my lady{?}my lord{\\?}: not a man more.", () => Full, null, 150);
            s.AddDialogLine("cwe_prison_donate_ok", "cwe_prison_donate_r", "close_window", "{=!}Hand them over, then. They will be held for the lord.", () => !Full,
                () => After(() => Open("donate", PartyScreenHelper.OpenScreenAsDonatePrisoners)), 150);
            s.AddPlayerLine("cwe_prison_manage", "prison_guard_talk", "cwe_prison_manage_r", "{=!}Show me the prisoners of my dungeon.", () => CanManage, null, 150);
            s.AddDialogLine("cwe_prison_manage_ok", "cwe_prison_manage_r", "close_window", "{=!}As you wish. The keys are yours.", null,
                () => After(() => Open("manage", PartyScreenHelper.OpenScreenAsManagePrisoners)), 150);
        }

        /// <summary>Runs when the conversation is over (a screen opened mid-talk sat under the conversation).</summary>
        private static void After(Action a) => Campaign.Current.ConversationManager.ConversationEndOneShot += a;

        private static void Open(string what, Action open)
        {
            try
            {
                open();
                Opened++;
                Last = $"{what} at {Settlement.CurrentSettlement?.Name}";
                Log.Info($"properties: the dungeon guard: {Last}");
            }
            catch (Exception e) { Log.Info($"properties: the dungeon guard's {what} screen failed: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
