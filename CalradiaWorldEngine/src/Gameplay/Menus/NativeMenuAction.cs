using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// A physical action in the world standing in for a native menu button (VANILLA_COMPLETENESS 0.2.3): the option's own
    /// condition and consequence run, on the visit's (hidden) menu context, so every native check and side effect is
    /// native's. The option may belong to a menu the world never shows (the keep's dungeon: "Stage a prison break"); it
    /// runs from where the player is.
    /// <para>Native flows then walk back through the menus a town mission's player would click past (the keep, the
    /// dungeon, "town outside"): once one of those comes up, the visit's hidden menu is put back, so the world shows again
    /// instead of a menu the player never opened.</para>
    /// </summary>
    public static class NativeMenuAction
    {
        /// <summary>Menus native flows return to that stand for "back in the streets" during a visit.</summary>
        private static readonly HashSet<string> BackMenus = new HashSet<string>
        {
            "town_keep", "town_keep_dungeon", "castle_dungeon", "town_enemy_town_keep", "castle_enemy_keep", "town_outside", "castle_outside",
        };

        private static bool _watch;
        public static int Runs { get; private set; }
        public static int Tidied { get; private set; }
        public static string LastRun { get; private set; } = "";

        /// <summary>The visit menu of a settlement (the one SettlementPresence keeps hidden).</summary>
        public static string VisitMenu(Settlement s) => s == null ? null : s.IsTown ? "town" : s.IsCastle ? "castle" : s.IsVillage ? "village" : null;

        /// <summary>Whether menu `menuId`'s option `optionId` is shown and enabled now.</summary>
        public static bool Available(string menuId, string optionId)
        {
            GameMenuOption o = Find(menuId, optionId, out MenuContext ctx);
            if (o == null) return false;
            try
            {
                return o.GetConditionsHold(Game.Current, ctx) && o.IsEnabled;
            }
            catch (Exception e)
            {
                Log.Info($"menus: {menuId}.{optionId} condition threw {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>Whether menu `menuId`'s option `optionId` is offered now (its condition holds), and if it is whether it is enabled;
        /// its tooltip says why not.</summary>
        public static bool Offered(string menuId, string optionId, out bool enabled, out string tooltip)
        {
            enabled = false;
            tooltip = null;
            GameMenuOption o = Find(menuId, optionId, out MenuContext ctx);
            if (o == null) return false;
            try
            {
                if (!o.GetConditionsHold(Game.Current, ctx)) return false;
                enabled = o.IsEnabled;
                tooltip = o.Tooltip?.ToString();
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"menus: {menuId}.{optionId} condition threw {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>Runs menu `menuId`'s option `optionId` (its condition first, as clicking it would). False when it is
        /// not there or not enabled.</summary>
        public static bool Run(string menuId, string optionId)
        {
            GameMenuOption o = Find(menuId, optionId, out MenuContext ctx);
            if (o == null)
            {
                Log.Info($"menus: no option {optionId} in {menuId} (or no menu context)");
                return false;
            }
            try
            {
                if (!o.GetConditionsHold(Game.Current, ctx) || !o.IsEnabled)
                {
                    Log.Info($"menus: {menuId}.{optionId} is not available now");
                    return false;
                }
                Runs++;
                LastRun = $"{menuId}.{optionId}";
                _watch = true;
                o.RunConsequence(ctx);
                Log.Info($"menus: ran {menuId}.{optionId} from {ctx.GameMenu?.StringId}; menu now {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"menus: {menuId}.{optionId} failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return false;
            }
        }

        private static GameMenuOption Find(string menuId, string optionId, out MenuContext ctx)
        {
            ctx = Campaign.Current?.CurrentMenuContext;
            if (ctx == null) return null;
            GameMenu menu = Campaign.Current.GameMenuManager.GetGameMenu(menuId);
            return menu?.MenuOptions.FirstOrDefault(x => x.IdString == optionId);
        }

        /// <summary>Called every tick (QuestScenes): a native flow started here has walked back to a menu the world
        /// doesn't show -- the visit's hidden menu again.</summary>
        public static void Tick()
        {
            if (!_watch) return;
            Settlement s = Settlements.SettlementPresence.Instance?.Inside;
            string id = Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId;
            string visit = VisitMenu(s);
            if (s == null || id == null || visit == null)
            {
                _watch = id != null && s != null;
                return;
            }
            if (id == visit)
            {
                _watch = false;
                return;
            }
            if (!BackMenus.Contains(id) || Campaign.Current.ConversationManager.IsConversationInProgress) return;
            try
            {
                GameMenu.SwitchToMenu(visit);
                Tidied++;
                _watch = false;
                Log.Info($"menus: {id} after {LastRun} -- back to the visit ({visit})");
            }
            catch (Exception e)
            {
                Log.Info($"menus: back to {visit} failed: {e.GetType().Name}: {e.Message}");
                _watch = false;
            }
        }
    }
}
