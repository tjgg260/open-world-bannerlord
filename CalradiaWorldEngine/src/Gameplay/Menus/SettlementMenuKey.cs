using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// The settlement-menu key (settlement_menu_key; Delete, or hold LT and D-pad up on the pad): shows the visit menu the world
    /// keeps unseen -- "town", "castle", "village", or a bandit camp's "hideout_place" -- over the world, as a fallback for
    /// every native button that has no place in the world to walk to (a quest's "Hand over the revenue", "Collect revenue",
    /// "Talk to the garrison commander", "Approach to the meeting point"; the rest of the hub is there too). The menu is native's,
    /// its own conditions and consequences; OpenWorldMenuView puts its view up while <see cref="Shows"/>, the same path town
    /// management uses (KingdomClan/TownManagement). The campaign's clock stops while it is up, as for any shown menu.
    /// <para>The key again, the leave key, a different menu coming up (a button chosen that switches it), a conversation's end
    /// in another place, the visit ending or a fight put it away; the visit menu then goes back to being unseen. Native's
    /// "Leave" button on a town or castle menu would end the visit natively while the player stands inside (the presence
    /// takes him in again within a second); the leave key is taken here instead.</para>
    /// </summary>
    public static class SettlementMenuKey
    {
        public static bool Enabled => BattleSettings.SettlementMenuKey;

        /// <summary>OpenWorldMenuView shows the hidden visit menu while this is set; the campaign's clock is held.</summary>
        public static bool Shows { get; private set; }

        public static int Opened { get; private set; }
        public static int Closed { get; private set; }
        public static string LastRefusal { get; private set; }
        public static string LastClose { get; private set; }

        private static string _menuId;
        private static Settlement _at;

        /// <summary>OpenWorldMenuView, each frame.</summary>
        public static void Tick()
        {
            if (Shows)
            {
                string why = CloseReason();
                if (why != null) Close(why);
            }
            if (!Enabled || !CweMapKeys.Pressed(CweMapKeys.SettlementMenu)) return;
            if (Shows)
            {
                Close("the key");
                return;
            }
            string no = Open();
            if (no != null) InformationManager.DisplayMessage(new InformationMessage(no));
        }

        /// <summary>Shows the visit menu of the settlement (or camp) the player is in; null when it is up, else why not.</summary>
        public static string Open()
        {
            LastRefusal = Refusal();
            if (LastRefusal != null)
            {
                Log.Info($"menus: the settlement menu not shown -- {LastRefusal}");
                return LastRefusal;
            }
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Shows = true;
            _menuId = menu.GameMenu.StringId;
            _at = Settlement.CurrentSettlement;
            Opened++;
            Log.Info($"menus: the settlement menu ({_menuId}) shown over {_at?.Name}");
            return null;
        }

        private static string Refusal()
        {
            Campaign c = Campaign.Current;
            if (c == null || OpenWorldCampaignContext.Current == null) return "Not in the open world.";
            if (c.ConversationManager.IsConversationInProgress) return "Not while talking.";
            if (OpenWorldCampaignContext.InPlayerFight || TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.MapEvent != null) return "Not in the middle of a fight.";
            if (PlayerCaptivity.IsCaptive) return "A prisoner has no menu to open.";
            if (KingdomClan.TownManagement.ShowsVisitMenu || InformationManager.IsAnyInquiryActive()) return "Not now.";
            MenuContext menu = c.CurrentMenuContext;
            string id = menu?.GameMenu?.StringId;
            Settlement s = Settlement.CurrentSettlement;
            if (id == null || s == null) return "There is no settlement menu to open here.";
            bool visit = Settlements.SettlementPresence.Instance?.Inside == s && id == NativeMenuAction.VisitMenu(s);
            bool camp = s.IsHideout && Hideouts.HideoutPresence.IsHiddenMenu(menu);
            if (!visit && !camp) return "There is no settlement menu to open here.";
            return null;
        }

        private static string CloseReason()
        {
            Campaign c = Campaign.Current;
            if (c == null || OpenWorldCampaignContext.Current == null) return "the world ended";
            if (c.CurrentMenuContext?.GameMenu?.StringId != _menuId) return "the menu changed";
            if (Settlement.CurrentSettlement != _at) return "the visit ended";
            if (OpenWorldCampaignContext.InPlayerFight) return "a fight";
            if (PlayerCaptivity.IsCaptive) return "taken prisoner";
            return null;
        }

        /// <summary>Puts the menu away (its view comes down on OpenWorldMenuView's next tick; the visit menu is unseen again).</summary>
        public static void Close(string why)
        {
            if (!Shows) return;
            Shows = false;
            Closed++;
            LastClose = why;
            Log.Info($"menus: the settlement menu ({_menuId}) put away ({why}); the visit menu is unseen again");
        }
    }
}
