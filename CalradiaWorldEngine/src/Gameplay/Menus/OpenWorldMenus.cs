using System;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using SandBox.View.Menu;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.MountAndBlade;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// Native game menus over the open world. Campaign.CurrentMenuContext keeps working while the mission sits on the
    /// map state (it reads the state below), so menus open, switch and close natively; only their view is missing --
    /// the map screen draws them, and it is not on screen. The postfixes on MapState.EnterMenuMode / ExitMenuMode
    /// (Patches/GameplayPatches) report here, exactly what they tell the map screen, and <see cref="OpenWorldMenuView"/>
    /// creates and destroys a MenuViewContext (NavalMenuViewContext with War Sails) on the mission screen to match,
    /// as MapScreen.UpdateMenuView does.
    /// </summary>
    public static class OpenWorldMenus
    {
        /// <summary>The menu the map state has entered (null once it exits), as MapScreen's _latestMenuContext.</summary>
        public static MenuContext Latest { get; private set; }

        public static int Entered { get; private set; }
        public static int Exited { get; private set; }

        internal static void OnEnterMenuMode(MenuContext context)
        {
            Latest = context;
            Entered++;
            Log.Info($"menus: entered {context?.GameMenu?.StringId ?? "(closed during its init)"}");
        }

        private static bool _screenUp;

        /// <summary>GameplayHost.OnApplicationTick: the world back from a screen pushed over it (loot, prisoners, trade)
        /// refreshes the menu, as MapState.OnActivate does on the map -- the menu's init carries the encounter on
        /// (PlayerEncounter.Update). Without it the encounter after the lord's hall stayed at LootInventory, the
        /// encounter menu offering only "Leave" (run 081438).</summary>
        public static void AppTick()
        {
            if (OpenWorldCampaignContext.Current == null) return;
            bool screen = !(TaleWorlds.Core.Game.Current?.GameStateManager?.ActiveState is MissionState);
            if (screen == _screenUp) return;
            _screenUp = screen;
            if (screen || Campaign.Current == null || Campaign.Current.ConversationManager.IsConversationFlowActive) return;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu == null) return;
            try
            {
                menu.Refresh();
                Log.Info($"menus: back from a screen over the world -- {menu.GameMenu?.StringId ?? "?"} refreshed, " +
                         $"now {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"} (encounter {PlayerEncounter.Current?.EncounterState.ToString() ?? "closed"})");
            }
            catch (Exception e)
            {
                Log.Info($"menus: refreshing after a screen failed: {e.GetType().Name}: {e.Message}");
            }
        }

        internal static void OnExitMenuMode()
        {
            Latest = null;
            Exited++;
            Log.Info("menus: exited");
        }

        private static Type _navalContext;
        private static bool _navalLooked;

        /// <summary>MenuViewContext, or War Sails' NavalMenuViewContext when the DLC is loaded (its naval troop
        /// selection). Looked up by name: the DLC may not be loaded.</summary>
        internal static MenuViewContext CreateContext(ScreenBase screen, MenuContext menu)
        {
            if (!_navalLooked)
            {
                _navalLooked = true;
                _navalContext = Type.GetType("NavalDLC.View.GameMenus.NavalMenuViewContext, NavalDLC.View", false);
            }
            if (_navalContext != null)
            {
                try
                {
                    return (MenuViewContext)Activator.CreateInstance(_navalContext, screen, menu);
                }
                catch (Exception e)
                {
                    Log.Info("menus: NavalMenuViewContext failed, using MenuViewContext: " + (e.InnerException ?? e).Message);
                }
            }
            return new MenuViewContext(screen, menu);
        }
    }

    /// <summary>Hosts the menu view context on the open world's mission screen and ticks it.</summary>
    public class OpenWorldMenuView : MissionView
    {
        public static OpenWorldMenuView Instance { get; private set; }

        public MenuViewContext MenuViewContext { get; private set; }
        public int Created { get; private set; }
        public int Destroyed { get; private set; }
        private bool _conversationShown;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
            MenuTiming.Apply();   // (battle_open_parts only: in the mission screen's start, never at the main menu -- see RemovalTiming)
        }

        // battle_open_parts (diagnostic, G3 11-12): a menu's showing timed by step (the context, OnInitialize, OnActivate, then its
        // first frame tick), with MenuTiming's sums inside, in one log line after that first tick.
        private string _enterParts;
        private long _enterAt;

        public override void OnMissionScreenFinalize()
        {
            SettlementMenuKey.Close("the world ended");
            Exit();
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenActivate()
        {
            base.OnMissionScreenActivate();
            // Back from a screen pushed over the world (inventory from a menu, ...).
            MenuViewContext?.OnResume();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (Campaign.Current == null || OpenWorldCampaignContext.Current == null)
            {
                return;
            }
            // The menu that should be up: the map state's (the map screen's rule), not while the world fights a
            // player battle in place of the encounter menu.
            MenuContext want = Campaign.Current.CurrentMenuContext;
            SettlementMenuKey.Tick();   // (the key that shows the unseen visit menu)
            if (OpenWorldCampaignContext.InPlayerFight || (Settlements.SettlementPresence.IsHiddenVisitMenu(want) && !KingdomClan.TownManagement.ShowsVisitMenu && !SettlementMenuKey.Shows)) want = null;   // (shown for town management, Phase 4, and for the settlement-menu key)
            // battle_end_menu_next_frame: in the tick between the fight's end and its result, no menu -- the encounter's menu is the
            // result's, a tick later (else the fight's opening menu, still current, showed for that one frame: run 20261112_102911).
            if (OpenWorldBattles.ResultApplyDeferred) want = null;
            if (want == null && MenuViewContext != null)
            {
                Exit();
            }
            else if (MenuViewContext == null && (_layerCheck -= dt) <= 0f)
            {
                // No menu up: no menu layer either (whatever closed it), or its cursor and input lock stay on the world.
                _layerCheck = 1f;
                RemoveMenuLayers();
            }
            else if (want != null && (MenuViewContext == null || MenuViewContext.MenuContext != want))
            {
                Enter(want);
            }
            if (MenuViewContext == null)
            {
                return;
            }
            bool talking = Campaign.Current.ConversationManager?.IsConversationInProgress == true;
            if (talking != _conversationShown)
            {
                _conversationShown = talking;
                if (talking) MenuViewContext.OnMapConversationActivated();
                else MenuViewContext.OnMapConversationDeactivated();
            }
            if (_enterParts != null)
            {
                long t0 = Stopwatch.GetTimestamp();
                try { MenuViewContext.OnFrameTick(dt); }
                finally
                {
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    double all = (Stopwatch.GetTimestamp() - _enterAt) * 1000.0 / Stopwatch.Frequency;
                    MenuTiming.On = false;
                    Log.Info($"menu open parts: {_enterParts}, its first frame tick {ms:F1} ms (show to first tick's end {all:F1} ms, the frame between included){MenuTiming.Take()}");
                    _enterParts = null;
                }
            }
            else MenuViewContext.OnFrameTick(dt);
            // The leave key takes the menu's leave option, as on the map.
            if (!talking && MissionScreen.SceneLayer != null && MissionScreen.SceneLayer.Input.IsGameKeyPressed(4) && SettlementMenuKey.Shows)
            {
                SettlementMenuKey.Close("the leave key");   // (not the visit menu's own Leave: that ends the visit natively)
            }
            else if (!talking && MissionScreen.SceneLayer != null && MissionScreen.SceneLayer.Input.IsGameKeyPressed(4) && MenuViewContext?.MenuContext != null)
            {
                MenuContext menu = MenuViewContext.MenuContext;
                int leave = menu.GameMenu?.GetLeaveMenuOptionIndex(TaleWorlds.Core.Game.Current, menu) ?? -1;
                if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(menu, leave);
            }
        }

        private void Enter(MenuContext menu)
        {
            bool parts = BattleSettings.BattleOpenParts;
            long t0 = parts ? Stopwatch.GetTimestamp() : 0L;
            if (parts) { MenuTiming.Take(); MenuTiming.On = true; }
            bool created = MenuViewContext == null;
            if (MenuViewContext == null)
            {
                MenuViewContext = OpenWorldMenus.CreateContext(MissionScreen, menu);
                Created++;
            }
            else
            {
                MenuViewContext.UpdateMenuContext(menu);
            }
            long t1 = parts ? Stopwatch.GetTimestamp() : 0L;
            MenuViewContext.OnInitialize();
            long t2 = parts ? Stopwatch.GetTimestamp() : 0L;
            MenuViewContext.OnActivate();
            long t3 = parts ? Stopwatch.GetTimestamp() : 0L;
            _conversationShown = false;
            Log.Info($"menus: showing {menu.GameMenu?.StringId} over the world ({MenuViewContext.GetType().Name}, {MenuViewContext.MenuViews.Count} views; tick {OpenWorldBattles.TickNo})");
            if (parts)
            {
                double f = 1000.0 / Stopwatch.Frequency;
                _enterAt = t0;
                _enterParts = $"{menu.GameMenu?.StringId} ({MenuViewContext.MenuViews.Count} views: {string.Join(", ", MenuViewContext.MenuViews.Select(v => v.GetType().Name))}): " +
                              $"{(created ? "the context made" : "the context's menu changed")} {(t1 - t0) * f:F1} ms, OnInitialize {(t2 - t1) * f:F1}, OnActivate {(t3 - t2) * f:F1}";
            }
        }

        private void Exit()
        {
            if (MenuViewContext == null)
            {
                return;
            }
            if (_enterParts != null) { MenuTiming.On = false; MenuTiming.Take(); _enterParts = null; }   // (closed before its first tick)
            MenuContext menu = MenuViewContext.MenuContext;
            MenuViewContext.OnGameStateDeactivate();
            MenuViewContext.OnDeactivate();
            MenuViewContext.OnFinalize();
            // The menu may live on unseen (hidden during a fight or a settlement visit): its next switch must not call
            // the finalized view (a NullReferenceException in MenuViewContext.OnMenuCreate).
            if (menu != null && menu.Handler == MenuViewContext) menu.Handler = null;
            MenuViewContext = null;
            Destroyed++;
            RemoveMenuLayers();
            Log.Info("menus: menu view closed, back to the world");
        }

        private float _layerCheck;

        /// <summary>The menu views' shared Gauntlet layer ("MapMenuView", made by GauntletMenuBaseView /
        /// GauntletMenuBackground) is never removed by them -- on the map the map screen keeps it for the next menu. Left
        /// on the mission screen it kept its input restrictions (the cursor shown, mouse, keyboard and gamepad input
        /// taken): after an encounter menu the player could not attack, and a controller drove a cursor about the sky
        /// (playtest 2026-10-16). Gone with the menu, and the world's scene layer has the focus again.</summary>
        private void RemoveMenuLayers()
        {
            if (MissionScreen == null) return;
            int removed = 0;
            for (GauntletLayer layer = MissionScreen.FindLayer<GauntletLayer>("MapMenuView"); layer != null && removed < 8;
                 layer = MissionScreen.FindLayer<GauntletLayer>("MapMenuView"))
            {
                layer.InputRestrictions.ResetInputRestrictions();
                ScreenManager.TryLoseFocus(layer);
                MissionScreen.RemoveLayer(layer);
                removed++;
            }
            if (removed == 0) return;
            if (MissionScreen.SceneLayer != null) ScreenManager.TrySetFocus(MissionScreen.SceneLayer);
            Log.Info($"menus: {removed} menu layer(s) taken off the world's screen (its cursor and input lock with it)");
        }
    }
}
