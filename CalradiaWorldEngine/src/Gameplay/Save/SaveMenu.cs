using System;
using System.Collections.Generic;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Patches;
using HarmonyLib;
using SandBox.View;
using SandBox.ViewModelCollection.SaveLoad;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;
using TaleWorlds.SaveSystem.Load;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Save
{
    /// <summary>
    /// Save, Save As and Load in the open world's Esc menu (switch manual_save), as the campaign map's menu has them: the
    /// native single-player mission menu has Return, Options, Photo Mode and Exit only, so the README's "Esc: save, load"
    /// was never true. Three items are added to <c>MissionGauntletSingleplayerEscapeMenu.GetEscapeMenuItems</c> while the
    /// open world is up:
    /// <list type="bullet">
    /// <item><b>Save</b>: a quicksave over the campaign's active slot (<see cref="SaveService.ManualQuickSave"/>). If that slot
    /// holds a save the open world did not make (a campaign loaded from one made on the campaign map), the player is asked
    /// first: Replace, or Save As.</item>
    /// <item><b>Save As</b> and <b>Load</b>: the native save/load screen pushed over the world, as the map's menu does. Its
    /// own rules stand: a typed name that exists is refused, a chosen existing save asks "Overwrite".</item>
    /// </list>
    /// A load from the native screen would clean the game states away under a running mission (the map never has one), so
    /// the screen's start of the game (<c>SavedGameVM.StartGame</c>) is taken over while the world is up: the world ends the
    /// way "Exit to Main Menu" ends it (MBGameManager.EndGame), and at the main menu the loaded game is started -- the path
    /// play:saveload walks. The world reopens where the save was made (OpenWorldSaveBehavior.TryReopen).
    /// </summary>
    internal static class SaveMenu
    {
        private static readonly MethodInfo ToggleMenu = AccessTools.Method(AccessTools.TypeByName("TaleWorlds.MountAndBlade.GauntletUI.Mission.MissionGauntletEscapeMenuBase"), "OnEscapeMenuToggled");

        public static int Loads { get; private set; }

        public static void Apply(Harmony h)
        {
            if (!BattleSettings.ManualSave) return;
            if (ToggleMenu == null) Log.Info("save menu: MissionGauntletEscapeMenuBase.OnEscapeMenuToggled not found -- the items leave the menu open behind their screen");
            Patch(h, "MissionGauntletSingleplayerEscapeMenu.GetEscapeMenuItems",
                  AccessTools.Method(AccessTools.TypeByName("TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu"), "GetEscapeMenuItems"),
                  postfix: nameof(ItemsPostfix));
            Patch(h, "SavedGameVM.StartGame", AccessTools.Method(typeof(SavedGameVM), "StartGame"), prefix: nameof(StartGamePrefix));
        }

        private static void Patch(Harmony h, string name, MethodBase target, string prefix = null, string postfix = null)
        {
            try
            {
                if (target == null) throw new MissingMethodException(name);
                h.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(SaveMenu), prefix),
                                postfix: postfix == null ? null : new HarmonyMethod(typeof(SaveMenu), postfix));
                GameplayHost.Patched.Add($"{name} ({(prefix != null ? "prefix" : "postfix")}, manual save)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"save menu: patch of {name} failed: {e.Message}");
            }
        }

        // ---- The Esc menu ----

        /// <summary>Before Photo Mode and Exit to Main Menu, the menu's last two items.</summary>
        private static void ItemsPostfix(object __instance, ref List<EscapeMenuItemVM> __result)
        {
            try
            {
                if (__result == null || OpenWorldCampaignContext.Current == null || Mission.Current != OpenWorldCampaignContext.Current.Mission) return;
                bool ironman = CampaignOptions.IsIronmanMode;
                __result.InsertRange(Math.Max(0, __result.Count - 2), new[]
                {
                    new EscapeMenuItemVM(new TextObject("{=bV75iwKa}Save"), _ => Close(__instance, SaveClicked), null, () => SaveDisabled(false)),
                    new EscapeMenuItemVM(new TextObject("{=e0KdfaNe}Save As"), _ => Close(__instance, () => Open(true)), null, () => SaveDisabled(ironman)),
                    new EscapeMenuItemVM(new TextObject("{=9NuttOBC}Load"), _ => Close(__instance, () => Open(false)), null, () => LoadDisabled(ironman)),
                });
            }
            catch (Exception e)
            {
                Log.Info("save menu: the Esc menu's items could not be added: " + e.Message);
            }
        }

        private static void Close(object menu, Action then)
        {
            ToggleMenu?.Invoke(menu, new object[] { false });
            then();
        }

        /// <summary>(disabled, why) as the map's menu words them: the ironman hint, or what stops a save now.</summary>
        private static Tuple<bool, TextObject> SaveDisabled(bool ironman)
        {
            if (ironman) return new Tuple<bool, TextObject>(true, GameTexts.FindText("str_pause_menu_disabled_hint", "IronmanMode"));
            string no = SaveService.Blocker();
            return no == null ? new Tuple<bool, TextObject>(false, null) : new Tuple<bool, TextObject>(true, new TextObject("{=!}Cannot save now: " + no + "."));
        }

        private static Tuple<bool, TextObject> LoadDisabled(bool ironman)
        {
            if (ironman) return new Tuple<bool, TextObject>(true, GameTexts.FindText("str_pause_menu_disabled_hint", "IronmanMode"));
            if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return new Tuple<bool, TextObject>(true, GameTexts.FindText("str_pause_menu_disabled_hint", "OngoingConversation"));
            if (SaveService.IsSaving) return new Tuple<bool, TextObject>(true, new TextObject("{=!}A save is being made."));
            return new Tuple<bool, TextObject>(false, null);
        }

        private static void SaveClicked()
        {
            string foreign = SaveService.ForeignSlot();
            if (foreign == null)
            {
                SaveService.ManualQuickSave();
                return;
            }
            // The slot was made on the campaign map (or by another game): the world's save would replace it. The player chooses.
            InformationManager.ShowInquiry(new InquiryData("Save", $"\"{foreign}\" was saved on the campaign map. Saving here replaces it with this game, where you stand.",
                true, true, "Replace", "Save As",
                () => { if (SaveService.ManualQuickSave()) SaveService.SlotIsOurs = true; },
                () => Open(true)), true);
        }

        internal static void Open(bool saving)
        {
            Log.Info($"save menu: the {(saving ? "Save As" : "Load")} screen opened over the world");
            ScreenBase screen = SandBoxViewCreator.CreateSaveLoadScreen(saving);
            ScreenManager.PushScreen(screen);
            Hold(screen);
        }

        // ---- save_screen_pause: the world held while the save/load screen is over it ----

        private static readonly object Holder = new object();
        private static ScreenBase _held;

        /// <summary>True while the world is held under the save/load screen.</summary>
        public static bool Holding => _held != null;
        public static int Holds { get; private set; }

        /// <summary>As the Esc menu holds the world (MissionGauntletEscapeMenuBase.OnEscapeMenuToggled) and as
        /// CampaignOptionsView does: the engine paused and the active state's tick disabled. The native screen queues a Save As and
        /// pops itself in the same click (SaveLoadVM.OnSaveAsDone: SaveHandler.SaveAs, then ExecuteDone), so the save itself runs
        /// after the release, on the world's next ticks (OpenWorldCampaignContext ticks SaveHandler.SaveTick).</summary>
        private static void Hold(ScreenBase screen)
        {
            if (!BattleSettings.SaveScreenPause || _held != null || screen == null || OpenWorldCampaignContext.Current == null) return;
            try
            {
                MBCommon.PauseGameEngine();
                Game.Current?.GameStateManager?.RegisterActiveStateDisableRequest(Holder);
                _held = screen;
                Holds++;
                Log.Info("save menu: the world is held while the save/load screen is open (save_screen_pause=1)");
            }
            catch (Exception e)
            {
                Log.Info("save menu: holding the world failed: " + e.Message);
                _held = screen;
                Release("the hold failed");
            }
        }

        private static void Release(string why)
        {
            if (_held == null) return;
            _held = null;
            try { MBCommon.UnPauseGameEngine(); } catch (Exception) { }
            try { Game.Current?.GameStateManager?.UnregisterActiveStateDisableRequest(Holder); } catch (Exception) { }
            Log.Info($"save menu: the world released ({why})");
        }

        // ---- A load from inside the world ----

        private static LoadResult _pending;
        private static float _waited;

        /// <summary>SavedGameVM.StartGame (the native screen's "go ahead and load"): the campaign map's own flow when the
        /// world is not up, else the world's.</summary>
        private static bool StartGamePrefix(LoadResult loadResult)
        {
            if (OpenWorldCampaignContext.Current == null) return true;
            if (_pending != null) return false;   // (a second click while the first is under way)
            try
            {
                _pending = loadResult;
                _waited = 0f;
                Release("a load starts");
                if (ScreenManager.TopScreen?.GetType().Name == "GauntletSaveLoadScreen") ScreenManager.PopScreen();
                GameplayPatches.AllowEndOpenWorld = true;
                Log.Info($"save menu: loading {MBSaveLoad.ActiveSaveSlotName} from the open world -- the game ends, then the load starts at the main menu");
                MBGameManager.EndGame();
            }
            catch (Exception e)
            {
                _pending = null;
                GameplayPatches.AllowEndOpenWorld = false;
                Log.Info("save menu: the load from the open world failed to start: " + e, onScreen: true);
            }
            return false;
        }

        /// <summary>GameplayHost.OnApplicationTick: the main menu is up after the world ended -- start the loaded game.</summary>
        public static void Tick(float dt)
        {
            if (_held != null && ScreenManager.TopScreen != _held) Release("the screen closed");
            if (_pending == null) return;
            if (Game.Current == null && GameStateManager.Current?.ActiveState is InitialState)
            {
                LoadResult load = _pending;
                _pending = null;
                GameplayPatches.AllowEndOpenWorld = false;
                Loads++;
                Log.Info($"save menu: back at the main menu after {_waited:F1} s -- starting the load of {MBSaveLoad.ActiveSaveSlotName}");
                MBSaveLoad.OnStartGame(load);
                MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(load));
            }
            else if ((_waited += dt) > 120f)
            {
                _pending = null;
                GameplayPatches.AllowEndOpenWorld = false;
                Log.Info("save menu: the main menu never came up after 120 s -- the load is dropped", onScreen: true);
            }
        }
    }
}
