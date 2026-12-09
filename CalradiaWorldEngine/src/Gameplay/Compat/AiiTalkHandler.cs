using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-158 1b (compat_aii_talk_all): "Talk" on any friendly person of ours that no other handler takes (field workers, farm
    /// families, travellers, carters, camp men, roadside people) opens AI Influence's own talk with them through its official
    /// Scene.ApproachPlayer. Heroes and the settlement cast keep their own talk (native dialogue, which AI Influence already
    /// takes over). Without AI Influence or with the switch off it offers nothing, and those people's own lines play as before.
    /// It asks every other handler first, so the order it was registered in doesn't matter.
    /// </summary>
    public class AiiTalkHandler : IInteractionHandler
    {
        public string Id => "aii_talk";
        public static int Opened;

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            if (AiiFacts.Bridge == null || !BattleSettings.CompatAiiTalkAll) return false;
            if (!(target is Agent agent) || agent == player || !agent.IsHuman || !agent.IsActive() || agent.IsEnemyOf(player)) return false;
            if (!(agent.Character is CharacterObject co) || co.IsHero) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Duel || m.Mode == MissionMode.Deployment) return false;
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            foreach (IInteractionHandler h in InteractionHub.Registered)
                if (h != this && h.CanInteract(player, target, out _)) return false;   // another talk or use comes first
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            if (!(target is Agent agent) || AiiFacts.Bridge == null) return false;
            AiiFacts.Missed();   // (the snapshot is rebuilt for him on the next tick, before AI Influence's first request)
            bool ok = AiiFacts.Bridge.Approach(AiiRules.ResidentPrefix + agent.Index, "The player walks up to you and wants a word.");
            if (ok) Opened++;
            Log.Info($"aii talk: {(ok ? "opened" : "refused")} with {agent.Name} ({AiiFacts.PersonIdOf(agent) ?? "no stable id"})");
            return ok;
        }
    }
}
