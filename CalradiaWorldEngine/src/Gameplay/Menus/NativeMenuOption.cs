using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// A physical action that stands in for a native menu button (VANILLA_COMPLETENESS 0.2.3): the option of the current
    /// menu with this id, its own condition checked first (enabled, tooltip), then its consequence run as clicking it
    /// does (MenuContext.InvokeConsequence). Used by interaction prompts in a settlement whose visit menu is unseen.
    /// </summary>
    public static class NativeMenuOption
    {
        /// <summary>The index of the option with this id in the menu, or -1.</summary>
        public static int IndexOf(MenuContext menu, string optionId)
        {
            if (menu?.GameMenu == null) return -1;
            GameMenuManager gm = Campaign.Current.GameMenuManager;
            int n = gm.GetVirtualMenuOptionAmount(menu);
            for (int i = 0; i < n; i++)
            {
                if (gm.GetVirtualGameMenuOption(menu, i)?.IdString == optionId) return i;
            }
            return -1;
        }

        /// <summary>Whether the option is there, its condition holds and it is enabled; why not otherwise (its tooltip).</summary>
        public static bool Available(MenuContext menu, string optionId, out string why)
        {
            why = null;
            int i = IndexOf(menu, optionId);
            if (i < 0)
            {
                why = $"no {optionId} in {menu?.GameMenu?.StringId ?? "no menu"}";
                return false;
            }
            GameMenuManager gm = Campaign.Current.GameMenuManager;
            if (!gm.GetMenuOptionConditionsHold(menu, i))
            {
                why = $"{optionId}: its condition does not hold";
                return false;
            }
            GameMenuOption o = gm.GetVirtualGameMenuOption(menu, i);
            if (!o.IsEnabled)
            {
                why = o.Tooltip?.ToString() ?? $"{optionId} is disabled";
                return false;
            }
            return true;
        }

        public static bool Available(MenuContext menu, string optionId) => Available(menu, optionId, out _);

        /// <summary>Runs the option as clicking it would; false (and why) when it is not available.</summary>
        public static bool Run(MenuContext menu, string optionId, out string why)
        {
            if (!Available(menu, optionId, out why))
            {
                Log.Info($"menus: {optionId} not run -- {why}");
                return false;
            }
            try
            {
                menu.InvokeConsequence(IndexOf(menu, optionId));
                Log.Info($"menus: ran {menu.GameMenu?.StringId}/{optionId} -- now {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "no menu"}");
                return true;
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.Message}";
                Log.Info($"menus: {optionId} failed: {e}");
                return false;
            }
        }
    }
}
