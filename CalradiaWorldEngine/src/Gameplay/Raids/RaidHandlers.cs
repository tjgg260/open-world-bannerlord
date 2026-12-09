using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Settlements;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Raids
{
    /// <summary>
    /// A villager, in a village the player is walking around in (its visit menu "village" unseen), stands in for two of
    /// that menu's buttons (VC2):
    /// <list type="bullet">
    /// <item>with a weapon drawn, "Threaten the village": the native "hostile_action" option (VillageHostileActionCampaignBehavior:
    /// not your own faction's village, not already raided or forced, nothing in the way the menu itself checks), which
    /// opens "village_hostile_action" over the world -- raid, force supplies, force volunteers, forget it;</item>
    /// <item>unarmed, "Buy products" on a passer-by (Townsfolk): the native "trade" option's screen
    /// (InventoryScreenHelper.OpenScreenAsTrade on the village's own goods, as PlayerTownVisit's trade handler does).</item>
    /// </list>
    /// The village cast (SettlementPeople) keeps its "Talk" when the player is unarmed (PeopleTalkHandler).
    /// </summary>
    public class VillageHandler : IInteractionHandler
    {
        public string Id => "village";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = null;
            if (!Usable(player, target, out bool armed, out MenuContext menu)) return false;
            if (armed)
            {
                verb = new TextObject("{=!}Threaten the village");
                return NativeMenuOption.Available(menu, "hostile_action");
            }
            verb = new TextObject("{=VN4ctHIU}Buy products");
            return IsPasserBy((Agent)target) && NativeMenuOption.Available(menu, "trade");
        }

        public bool Interact(Agent player, IFocusable target)
        {
            if (!Usable(player, target, out bool armed, out MenuContext menu)) return false;
            if (armed)
            {
                bool ran = NativeMenuOption.Run(menu, "hostile_action", out string why);
                Log.Info($"raids: the player threatens {Settlement.CurrentSettlement?.Name} -- {(ran ? $"menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId}" : why)}");
                return ran;
            }
            if (!IsPasserBy((Agent)target) || !NativeMenuOption.Available(menu, "trade")) return false;
            Settlement s = Settlement.CurrentSettlement;
            InventoryScreenHelper.OpenScreenAsTrade(s.ItemRoster, s.Village);
            Log.Info($"raids: buying at {s.Name}'s market (the village's own goods)");
            return true;
        }

        private static bool Usable(Agent player, IFocusable target, out bool armed, out MenuContext menu)
        {
            armed = false;
            menu = null;
            if (!RaidPresence.Enabled || !(target is Agent agent) || agent == player || !agent.IsActive() || !agent.IsHuman || agent.IsEnemyOf(player)) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Deployment) return false;
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            Settlement s = SettlementPresence.Instance?.Inside;
            menu = Campaign.Current.CurrentMenuContext;
            if (s == null || !s.IsVillage || Settlement.CurrentSettlement != s || menu?.GameMenu?.StringId != "village") return false;
            if (agent.Character is CharacterObject c && c.IsHero) return false;   // heroes: Talk
            if (!IsPasserBy(agent) && People.SettlementPeople.Instance?.Of(agent) == null) return false;
            armed = player.GetPrimaryWieldedItemIndex() != EquipmentIndex.None;
            return true;
        }

        private static bool IsPasserBy(Agent a) => Mission.Current?.GetMissionBehavior<Townsfolk>()?.Owns(a) == true;
    }

    /// <summary>"Defend the village" on a raider looting a village near the player (<see cref="RaidPresence"/>): the
    /// native join of the raid on the village's side.</summary>
    public class DefendHandler : IInteractionHandler
    {
        public string Id => "defend";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}Defend the village");
            RaidPresence p = RaidPresence.Instance;
            if (!RaidPresence.Enabled || p == null || !(target is Agent a) || a == player) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Conversation || Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return false;
            return p.CanDefend(a, out _);
        }

        public bool Interact(Agent player, IFocusable target)
        {
            RaidPresence p = RaidPresence.Instance;
            return p != null && target is Agent a && p.Defend(a, out _);
        }
    }
}
