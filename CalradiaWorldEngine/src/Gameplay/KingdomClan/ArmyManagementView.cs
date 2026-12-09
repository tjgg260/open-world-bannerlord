using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.ArmyManagement;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;
using TaleWorlds.TwoDimension;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// The native army management screen (create an army, call parties, boost cohesion, disband) over the world (audit row
    /// "Create / manage / disband an army"; behind <see cref="KingdomBuild"/>). On the map it is the map bar's "gather
    /// army" (v1.5.5: SandBox.GauntletUI's GauntletMapBarGlobalLayer.OpenArmyManagement hosts ArmyManagementVM and the
    /// "ArmyManagement" movie with the "ui_armymanagement" sprites); the world has no map bar, so the army key
    /// (battle_settings army_key, G) opens the same view model and movie on the mission screen, hosted the way the map
    /// bar hosts it (same hot-key categories and keys). Its Done applies the changes natively (influence, the army, the
    /// called parties). The map bar's OpenArmyManagement, if something calls it while the world runs, opens this
    /// instead. Unlike the map, campaign time keeps running (the world is real-time). Calling a single lord by talk is
    /// <see cref="KingdomCourt"/>'s line.
    /// </summary>
    public class ArmyManagementView : MissionView
    {
        public static ArmyManagementView Current { get; private set; }

        private ArmyManagementVM _vm;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private SpriteCategory _sprites;

        public bool IsOpen => _vm != null;
        public int Opened { get; private set; }
        public int Closed { get; private set; }

        public static void Apply(Harmony h)
        {
            // Private instance method of SandBox.GauntletUI (not referenced at build time): by name.
            MethodBase target = AccessTools.Method(AccessTools.TypeByName("SandBox.GauntletUI.Map.GauntletMapBarGlobalLayer"), "OpenArmyManagement");
            if (target == null)
            {
                GameplayHost.PatchFailures.Add("GauntletMapBarGlobalLayer.OpenArmyManagement not found");
                return;
            }
            try
            {
                h.Patch(target, prefix: new HarmonyMethod(typeof(ArmyManagementView), nameof(OpenArmyManagementPrefix)));
                GameplayHost.Patched.Add("GauntletMapBarGlobalLayer.OpenArmyManagement (prefix)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"GauntletMapBarGlobalLayer.OpenArmyManagement: {e.Message}");
            }
        }

        private static bool OpenArmyManagementPrefix()
        {
            if (!KingdomBuild.On || Current == null) return true;
            Current.Open();
            return false;
        }

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Current = this;
        }

        public override void OnMissionScreenFinalize()
        {
            Close();
            if (Current == this) Current = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (!KingdomBuild.On) return;
            if (_vm == null)
            {
                // (Not with Ctrl: Ctrl+G is the haul / go-ashore key of Naval/ShoreLaunch.)
                bool ctrl = TaleWorlds.InputSystem.Input.IsKeyDown(InputKey.LeftControl) || TaleWorlds.InputSystem.Input.IsKeyDown(InputKey.RightControl);
                if (!ctrl && MissionScreen.SceneLayer != null && WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Army, MissionScreen.SceneLayer.Input) && KingdomBuild.Quiet()) TryOpen();
                return;
            }
            // The map bar's keys (GauntletMapBarGlobalLayer.HandleArmyManagementInput).
            if (_layer.Input.IsHotKeyReleased("Exit")) _vm.ExecuteCancel();
            else if (_layer.Input.IsHotKeyReleased("Confirm")) _vm.ExecuteDone();
            else if (_layer.Input.IsHotKeyReleased("Reset")) _vm.ExecuteReset();
            else if (_layer.Input.IsHotKeyReleased("RemoveParty") && _vm.FocusedItem != null) _vm.FocusedItem.ExecuteAction();
        }

        /// <summary>The key: opens the screen if the player may manage an army now, else says why.</summary>
        public bool TryOpen()
        {
            MobileParty mine = MobileParty.MainParty;
            TextObject why = null;
            bool may = true;
            if (!(Hero.MainHero.MapFaction is Kingdom))
            {
                may = false;
                why = new TextObject("{=!}You need to be in a kingdom to raise an army.");
            }
            else if (mine.Army != null && mine.Army.LeaderParty != mine)
            {
                may = false;
                why = new TextObject("{=!}You are following another's banner.");
            }
            else if (mine.Army == null)
            {
                may = NativeCalls.CanPlayerCreateArmy(out why);
            }
            if (!may)
            {
                InformationManager.DisplayMessage(new InformationMessage(why?.ToString() ?? "You cannot raise an army now."));
                return false;
            }
            return Open();
        }

        public bool Open()
        {
            if (_vm != null) return true;
            try
            {
                // As GauntletMapBarGlobalLayer.OpenArmyManagement (v1.5.5), on the mission screen.
                _sprites = SpriteCategories.Load("ui_armymanagement");
                _vm = new ArmyManagementVM(Close);
                _layer = new GauntletLayer("MapBar_ArmyManagement", 300);
                _movie = _layer.LoadMovie("ArmyManagement", _vm);
                _layer.InputRestrictions.SetInputRestrictions();
                GameKeyContext panel = HotKeyManager.GetCategory("GenericPanelGameKeyCategory");
                GameKeyContext army = HotKeyManager.GetCategory("ArmyManagementHotkeyCategory");
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("Generic"));
                _layer.Input.RegisterHotKeyCategory(panel);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericCampaignPanelsGameKeyCategory"));
                _layer.Input.RegisterHotKeyCategory(army);
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
                MissionScreen.AddLayer(_layer);
                _vm.SetCancelInputKey(panel.GetHotKey("Exit"));
                _vm.SetDoneInputKey(panel.GetHotKey("Confirm"));
                _vm.SetResetInputKey(panel.GetHotKey("Reset"));
                _vm.SetRemoveInputKey(army.GetHotKey("RemoveParty"));
                Opened++;
                Log.Info($"kingdom: army management open over the world (army {(MobileParty.MainParty.Army != null ? "led" : "none yet")})");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: army management failed to open: {e.GetType().Name}: {(e.InnerException ?? e).Message}");
                Close();
                return false;
            }
        }

        /// <summary>The view model's close callback (after Done or Cancel), and the mission's end.</summary>
        public void Close()
        {
            if (_vm == null && _layer == null) return;
            try
            {
                if (_layer != null)
                {
                    _layer.IsFocusLayer = false;
                    _layer.InputRestrictions.ResetInputRestrictions();
                    ScreenManager.TryLoseFocus(_layer);
                    if (_movie != null) _layer.ReleaseMovie(_movie);
                    MissionScreen?.RemoveLayer(_layer);
                }
                _vm?.OnFinalize();
                SpriteCategories.Unload(_sprites);
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: closing army management: {e.GetType().Name}: {e.Message}");
            }
            _vm = null;
            _layer = null;
            _movie = null;
            _sprites = null;
            Closed++;
            Log.Info($"kingdom: army management closed (army: {MobileParty.MainParty.Army?.Parties.Count ?? 0} parties, cohesion {MobileParty.MainParty.Army?.Cohesion ?? 0f:F0})");
        }
    }

    /// <summary>Sprite categories a native screen needs that the world may not have loaded (UIResourceManager v1.5.5:
    /// GetSpriteCategory, SpriteCategory.IsLoaded / Load(ResourceContext, ResourceDepot) / Unload).</summary>
    internal static class SpriteCategories
    {
        /// <summary>Loads the category if it isn't; returns it when this call loaded it (for <see cref="Unload"/>).</summary>
        public static SpriteCategory Load(string name)
        {
            try
            {
                SpriteCategory cat = UIResourceManager.GetSpriteCategory(name);
                if (cat == null || cat.IsLoaded) return null;
                cat.Load(UIResourceManager.ResourceContext, UIResourceManager.ResourceDepot);
                return cat;
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: sprite category {name} not loaded: {e.Message}");
                return null;
            }
        }

        public static void Unload(SpriteCategory cat) => cat?.Unload();
    }
}
