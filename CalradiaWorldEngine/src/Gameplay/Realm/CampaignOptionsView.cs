using System;
using System.Collections.Generic;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Realm
{
    /// <summary>
    /// Campaign difficulty options in the Esc menu (campaign_options_menu; parity phase 5, campaign L21, P1): native's MapCampaignOptionsView is a view of the map screen, under the world
    /// (a layer there would be invisible). Its view model (CampaignOptionsVM: troops' damage, recruitment, the map speed, stealth, combat AI, persuasion, clan members' death, battle
    /// death, the life and death cycle) and movie go on the mission screen, the world paused as the Esc menu pauses it, campaign time held, the same way the panel closes (Done, Esc).
    /// <para>The world's own rule that the player can't die in a fight is not one of them, and this doesn't
    /// change it.</para>
    /// </summary>
    public class CampaignOptionsView : MissionView
    {
        public static CampaignOptionsView Instance { get; private set; }
        public static bool Enabled => BattleSettings.CampaignOptionsMenu;

        /// <summary>The panel is up: campaign time holds (OpenWorldCampaignContext).</summary>
        public static bool IsUp => Instance?._vm != null;
        public static int Opened { get; private set; }
        public static int Closed { get; private set; }

        private static readonly MethodInfo ToggleMenu = AccessTools.Method(AccessTools.TypeByName("TaleWorlds.MountAndBlade.GauntletUI.Mission.MissionGauntletEscapeMenuBase"), "OnEscapeMenuToggled");

        private CampaignOptionsVM _vm;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;

        internal CampaignOptionsVM ViewModel => _vm;

        public static void Apply(Harmony h)
        {
            const string name = "MissionGauntletSingleplayerEscapeMenu.GetEscapeMenuItems";
            try
            {
                MethodBase target = AccessTools.Method(AccessTools.TypeByName("TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu"), "GetEscapeMenuItems");
                if (target == null) throw new MissingMethodException(name);
                h.Patch(target, postfix: new HarmonyMethod(typeof(CampaignOptionsView), nameof(ItemsPostfix)));
                GameplayHost.Patched.Add($"{name} (postfix, campaign options)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"campaign options: patch failed: {e.Message}");
            }
        }

        /// <summary>Before Photo Mode and Exit to Main Menu, the menu's last two items (SaveMenu's Save, Save As and Load stand before it).</summary>
        private static void ItemsPostfix(object __instance, ref List<EscapeMenuItemVM> __result)
        {
            try
            {
                if (!Enabled || __result == null || Instance == null || OpenWorldCampaignContext.Current == null || Mission.Current != OpenWorldCampaignContext.Current.Mission) return;
                __result.Insert(Math.Max(0, __result.Count - 2), new EscapeMenuItemVM(new TextObject("{=PXT6aA4J}Campaign Options"), _ =>
                {
                    ToggleMenu?.Invoke(__instance, new object[] { false });
                    Instance.Open();
                }, null, () => new Tuple<bool, TextObject>(false, null)));
            }
            catch (Exception e)
            {
                Log.Info("campaign options: the Esc menu's item could not be added: " + e.Message);
            }
        }

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
        }

        public override void OnMissionScreenFinalize()
        {
            Close();
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        /// <summary>Native's panel over the world (GauntletMapCampaignOptionsView.CreateLayout, on the mission screen).</summary>
        public void Open()
        {
            if (_vm != null) return;
            try
            {
                _vm = new CampaignOptionsVM(Close);
                _layer = new GauntletLayer("MapCampaignOptions", 4401) { IsFocusLayer = true };
                _movie = _layer.LoadMovie("CampaignOptions", _vm);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                MissionScreen.AddLayer(_layer);
                ScreenManager.TrySetFocus(_layer);
                MBCommon.PauseGameEngine();   // (as the Esc menu pauses the world: MissionGauntletEscapeMenuBase.OnEscapeMenuToggled)
                Game.Current.GameStateManager.RegisterActiveStateDisableRequest(this);
                Opened++;
                Log.Info("campaign options: native's panel over the world");
            }
            catch (Exception e)
            {
                Log.Info($"campaign options: opening failed: {e.GetType().Name}: {e.Message}", onScreen: true);
                _vm = null;
                _layer = null;
                _movie = null;
            }
        }

        private void Close()
        {
            if (_vm == null) return;
            CampaignOptionsVM vm = _vm;
            _vm = null;
            MBCommon.UnPauseGameEngine();
            Game.Current?.GameStateManager?.UnregisterActiveStateDisableRequest(this);
            try
            {
                if (_layer != null)
                {
                    _layer.InputRestrictions.ResetInputRestrictions();
                    if (_movie != null) _layer.ReleaseMovie(_movie);
                    MissionScreen?.RemoveLayer(_layer);
                    ScreenManager.TryLoseFocus(_layer);
                }
                vm.OnFinalize();
            }
            catch (Exception e)
            {
                Log.Info($"campaign options: closing: {e.GetType().Name}: {e.Message}");
            }
            _layer = null;
            _movie = null;
            Closed++;
            Log.Info("campaign options: closed");
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_vm != null && _layer != null && _layer.Input.IsHotKeyReleased("Exit")) _vm.ExecuteDone();
        }
    }
}
