using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>"Talk" to a settlement's non-hero cast (tavern keeper, barmaid, merchants, smiths, guards, townsfolk,
    /// mercenaries): their native dialogue, as in a town mission. Heroes go through TalkHandler (registered first).</summary>
    public class PeopleTalkHandler : IInteractionHandler
    {
        public string Id => "people";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            if (!(target is Agent agent) || agent == player || !agent.IsActive() || agent.IsEnemyOf(player)) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Deployment) return false;
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            if (Interiors.DoorGuards.Instance?.LocationOf(agent) != null) return true;   // a barred door's guard (DoorGuardTalk)
            SettlementPeople.Person person = SettlementPeople.Instance?.Of(agent);
            if (person == null) return false;
            // The tavern's game host: its dialogue drives MissionBoardGameLogic, which native adds to tavern missions only
            // (talking would throw). Tavern board games are a later item (Phase 4).
            // (With the tavern's board games on, the host on his chair is the game's: his talk leads into it.)
            if (person.Character.Character == TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement?.Culture?.TavernGamehost &&
                Alive.TavernLife.Instance?.GameHost != agent) return false;
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            return target is Agent agent && OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(agent);
        }
    }
}
