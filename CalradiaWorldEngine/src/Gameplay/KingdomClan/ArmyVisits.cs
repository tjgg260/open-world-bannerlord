using System;
using CalradiaWorldEngine.Gameplay.Menus;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Entering settlements while in an army (army_visits; parity phase 5, settlements_player R01, R28, R51). SettlementPresence refused every walk-in with an army.
    /// As native's map has it:
    /// <list type="bullet">
    /// <item><b>Leading the army:</b> the party walks in as any other (EnterSettlementAction brings the attached parties in, LeaveSettlementAction takes them out).</item>
    /// <item><b>A member:</b> the army's halt is the only way in. While the leader is in a settlement the attached party is in it too, under the state menu
    /// army_wait_at_settlement (unseen in the world, army_town_wait_hidden). Walking into that settlement runs that menu's own "Enter the Town" (a native encounter when
    /// there is none, and the town's menu, unseen as a visit's is); walking out runs the town's "Return to Army", not its Leave, which is not offered to a member.</item>
    /// <item><b>A member anywhere else:</b> the army goes on; the town stays a place to walk through. Told once, each place: the attached party cannot be in a settlement its
    /// leader isn't in (MobileParty moves an attached party by its leader), and native offers no such thing.</item>
    /// </list>
    /// </summary>
    internal static class ArmyVisits
    {
        public static bool Enabled => BattleSettings.ArmyVisits && KingdomLayer.On;

        /// <summary>The main party is a member of someone else's army.</summary>
        public static bool Member
        {
            get
            {
                MobileParty mp = MobileParty.MainParty;
                return mp?.Army != null && mp.Army.LeaderParty != mp;
            }
        }

        public static int Entered { get; private set; }
        public static int Returned { get; private set; }
        public static int Told { get; private set; }
        public static string LastRefusal { get; private set; } = "";

        private static Settlement _told;

        /// <summary>A member walking in: the settlement the army has halted in, when nothing else is going on. False when this is not that settlement.</summary>
        public static bool MayEnterAsMember(Settlement s)
        {
            MobileParty mp = MobileParty.MainParty;
            if (!Member || mp.MapEvent != null || mp.BesiegedSettlement != null) return false;
            MobileParty leader = mp.Army.LeaderParty;
            // (DefaultEncounterGameMenuModel.GetGenericStateMenu's own test: a village it stands beside counts.)
            bool halted = mp.AttachedTo != null && (mp.CurrentSettlement == s || leader.CurrentSettlement == s ||
                          (s.IsVillage && leader.LastVisitedSettlement == s && s.Position.DistanceSquared(leader.Position) < 1f));
            if (!halted)
            {
                LastRefusal = $"{s.Name}: the army is {(leader.CurrentSettlement != null ? "in " + leader.CurrentSettlement.Name : "on the march")}";
                if (_told != s)
                {
                    _told = s;
                    Told++;
                    InformationManager.DisplayMessage(new InformationMessage($"You march with {leader.LeaderHero?.Name}'s army: you can enter where the army halts."));
                }
                return false;
            }
            _told = null;
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            if (menu != "army_wait_at_settlement")
            {
                LastRefusal = $"{s.Name}: its army's menu is not up ({menu ?? "none"})";
                return false;
            }
            return Campaign.Current.ConversationManager?.IsConversationInProgress != true;
        }

        /// <summary>The army's menu's own "Enter the Town". True when the visit's menu is up.</summary>
        public static bool EnterAsMember(Settlement s)
        {
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (!NativeMenuOption.Run(menu, "enter_settlement", out string why))
            {
                LastRefusal = $"{s.Name}: {why}";
                Log.Info($"army visits: into {s.Name}: {why}");
                return false;
            }
            string now = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            bool inside = MobileParty.MainParty.CurrentSettlement == s && NativeMenuAction.VisitMenu(s) == now;
            if (inside) Entered++;
            else LastRefusal = $"{s.Name}: after Enter the menu is {now ?? "none"}, in {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "no settlement"}";
            Log.Info($"army visits: a member of {MobileParty.MainParty.Army?.Name} walks into {s.Name} -- {(inside ? "the town's menu, unseen" : LastRefusal)}");
            return inside;
        }

        /// <summary>SettlementPresence, a member's visit over: the army has marched on (native's LeaveSettlementAction finishes the main party's encounter and leaves the party in the
        /// settlement: on the map the next menu tick sorts it): an attached party can't be in a settlement its leader isn't in.</summary>
        public static void AfterTheArmyLeft()
        {
            if (!Enabled || !Member) return;
            MobileParty mp = MobileParty.MainParty;
            if (mp.CurrentSettlement == null || mp.AttachedTo == null || mp.AttachedTo.CurrentSettlement == mp.CurrentSettlement || PlayerEncounter.Current != null) return;
            Log.Info($"army visits: the army marched on from {mp.CurrentSettlement.Name} -- the party with it");
            TaleWorlds.CampaignSystem.Actions.LeaveSettlementAction.ApplyForParty(mp);
        }

        /// <summary>SettlementPresence, a member walking out: the town's own "Return to Army" (Leave isn't offered to a member), back under the army's menu. False when not one.</summary>
        public static bool ReturnToArmy(MenuContext menu)
        {
            if (!Enabled || !Member || menu?.GameMenu == null) return false;
            string option = menu.GameMenu.StringId + "_return_to_army";
            if (!NativeMenuOption.Run(menu, option, out string why))
            {
                Log.Info($"army visits: walking out: {why}");
                return false;
            }
            Returned++;
            Log.Info($"army visits: back with the army -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            return true;
        }
    }
}
