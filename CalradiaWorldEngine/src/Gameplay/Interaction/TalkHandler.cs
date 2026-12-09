using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interaction
{
    /// <summary>"Talk" to a hero (a lord, notable, companion, wanderer) standing in the world: the native dialogue.</summary>
    public class TalkHandler : IInteractionHandler
    {
        public string Id => "talk";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            if (!(target is Agent agent) || agent == player || !agent.IsHuman || !agent.IsActive() || agent.IsEnemyOf(player))
            {
                return false;
            }
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Duel || m.Mode == MissionMode.Deployment)
            {
                return false;
            }
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                return false;
            }
            if (!(agent.Character is CharacterObject c) || !c.IsHero || c.HeroObject == null || !c.HeroObject.IsAlive)
            {
                return false;
            }
            // party_hail_lords: a lord leading his party in the field is met as native meets a party -- the encounter and its
            // meeting talk, with the field's options (Party/PartyHail) -- not a plain talk with no encounter behind it.
            if (BattleSettings.PartyHailLords && Party.PartyHail.Meetable(agent) is TaleWorlds.CampaignSystem.Party.MobileParty led && led.LeaderHero == c.HeroObject)
            {
                return false;
            }
            // A notable's dialogue reads the settlement it is in (Settlement.CurrentSettlement: an artisan's
            // introduction names the town); that context comes with settlement entry (Phase 1).
            return !c.HeroObject.IsNotable || TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement != null;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            return target is Agent agent && OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(agent);
        }
    }
}
