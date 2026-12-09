using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// Lords greet the famous by name (WISHLIST_SOCIETY_WAR 3e; battle_settings greet_names). Native has one opening for a lord who has not met
    /// the player (start_lord_unmet: he greets, and the player must say who they are before the lord introduces himself) and the
    /// recognition model (Recognition) says who is known on sight. A lord of a realm not at war with the player's, who has not met
    /// them, when the player's clan has <see cref="Renown"/> or more, greets them by name and goes straight to his own
    /// introduction (native's lord_introduction), leaving out the player's. An unknown player is still asked who they are.
    /// </summary>
    internal static class GreetNames
    {
        public const float Renown = 150f;

        internal static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_greet_known", "start", "lord_introduction", "{=!}{CWE_GREET_KNOWN}", Condition, null, 120);
        }

        private static bool Condition()
        {
            try
            {
                if (!BattleSettings.GreetNames || Campaign.Current == null) return false;
                Hero lord = Hero.OneToOneConversationHero;
                if (lord == null || !lord.IsLord || lord.HasMet || lord.IsPrisoner || lord == Hero.MainHero) return false;
                if (Campaign.Current.CurrentConversationContext != ConversationContext.Default || lord.Clan == Clan.PlayerClan || lord.PartyBelongedTo == MobileParty.MainParty) return false;
                if (Clan.PlayerClan == null || Clan.PlayerClan.Renown < Renown) return false;
                if (lord.MapFaction == null || lord.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) || Helpers.HeroHelper.WillLordAttack()) return false;
                if (Hero.MainHero.IsPrisoner || Campaign.Current.IsMainHeroDisguised) return false;
                string who = Hero.MainHero.Name.ToString();
                string line = Clan.PlayerClan.Renown >= 400f
                    ? $"{who}. Your name goes before you on every road, and your banner with it. I have been wanting to meet you."
                    : $"You will be {who}: I know your colours, and I have heard your name. Well met.";
                MBTextManager.SetTextVariable("CWE_GREET_KNOWN", new TextObject("{=!}" + line));
                Campaign.Current.ConversationManager.CurrentConversationIsFirst = true;   // what ConversationUseMeetingDialogs, pre-empted here, does
                lord.SetHasMet();
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
