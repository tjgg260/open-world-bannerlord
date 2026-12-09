using System.Linq;
using CalradiaWorldEngine.Gameplay.Menus;
using SandBox.View.Menu;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// The native town management overlay (projects, daily defaults, the governor, taxes) over the world (audit row
    /// "Governors, town projects"; not yet smoke-tested, behind <see cref="KingdomBuild"/>). Natively it is the town menu's
    /// "manage_production" option: MenuContext.OpenTownManagement() asks the menu's view context for a
    /// MenuTownManagementView. In the world the settlement's visit menu is there but unseen (SettlementPresence), so
    /// nothing hosts it. Asked for by the governor's line (<see cref="KingdomCourt"/>): OpenWorldMenuView shows the visit
    /// menu while <see cref="ShowsVisitMenu"/> is set, the overlay is opened on its context, and when the overlay closes
    /// the visit menu goes back to being unseen.
    /// </summary>
    internal static class TownManagement
    {
        private const string ViewName = "MenuTownManagementView";
        private const float WaitForMenuSeconds = 5f;

        /// <summary>OpenWorldMenuView shows the hidden visit menu while this is set.</summary>
        public static bool ShowsVisitMenu { get; private set; }

        public static int Opened { get; private set; }
        public static int Closed { get; private set; }
        public static string LastClose { get; private set; }

        private static Settlement _for;
        private static bool _overlayUp;
        private static float _waited;

        /// <summary>Opens the overlay for the settlement the player is in. False when they are not in it.</summary>
        public static bool Open(Settlement s)
        {
            if (ShowsVisitMenu || s?.Town == null || Settlement.CurrentSettlement != s) return false;
            ShowsVisitMenu = true;
            _for = s;
            _overlayUp = false;
            _waited = 0f;
            Log.Info($"kingdom: town management of {s.Name} asked for");
            return true;
        }

        /// <summary>KingdomWorld's tick.</summary>
        public static void Tick(float dt)
        {
            if (!ShowsVisitMenu) return;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            MenuViewContext view = OpenWorldMenuView.Instance?.MenuViewContext;
            if (Settlement.CurrentSettlement != _for || menu == null)
            {
                Done("the visit ended");
                return;
            }
            if (!_overlayUp)
            {
                // OpenWorldMenuView puts up the visit menu's view on its next tick.
                if (view == null || view.MenuContext != menu)
                {
                    if ((_waited += dt) > WaitForMenuSeconds) Done("no menu view came up");
                    return;
                }
                NativeCalls.OpenTownManagement(menu);
                _overlayUp = true;
                Opened++;
                Log.Info($"kingdom: town management of {_for.Name} open over the world");
                return;
            }
            if (view == null || !view.MenuViews.Any(v => v.GetType().Name == ViewName)) Done("closed");
        }

        private static void Done(string why)
        {
            ShowsVisitMenu = false;
            if (_overlayUp) Closed++;
            _overlayUp = false;
            LastClose = why;
            Log.Info($"kingdom: town management of {_for?.Name} over ({why}); the visit menu is unseen again");
            _for = null;
        }
    }
}
