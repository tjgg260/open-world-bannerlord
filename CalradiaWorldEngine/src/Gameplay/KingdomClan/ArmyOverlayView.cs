using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.GameMenu.Overlay;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// The map's army overlay over the world (battle_settings army_overlay; VANILLA_COMPLETENESS "ArmyOverlayView"; needs phase4_build). On the map,
    /// SandBox.GauntletUI's GauntletMapOverlayView hosts an <c>ArmyMenuOverlayVM</c> and the "ArmyOverlay" movie in a layer of its own while the player is
    /// in an army: the cohesion bar and its warning, the army's food, its men, the member parties (a context menu on each), and the button that opens
    /// army management. The world has no map screen, so this hosts the same view model and movie on the mission screen, the way
    /// <see cref="NoticeView"/> hosts the notice panel, driven as the native view drives it (<c>OnFrameTick</c> each frame, <c>HourlyTick</c> each campaign hour,
    /// <c>Refresh</c> when the army changes): it appears when the player joins or leads an army, goes when he leaves it, is hidden while a conversation, menu or
    /// pop-up has the screen, and takes the cursor on a key (army_overlay_key, a semicolon: the apostrophe is RaidPresence.WaitKey) to click the manage button or a member; the manage button opens
    /// <see cref="ArmyManagementView"/> (the army key's screen). Before this, an army's cohesion was only in words (ArmyStatus).
    /// </summary>
    public class ArmyOverlayView : MissionView
    {
        public static ArmyOverlayView Current { get; private set; }

        private ArmyMenuOverlayVM _vm;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private bool _cursor, _hidden;
        private InputKey _key;
        private int _hour = -1;
        private float _refreshAt;

        public int Built { get; private set; }
        public string FailedWhy { get; private set; }
        public bool Showing => _vm != null && !_hidden;
        public int Cohesion => _vm?.Cohesion ?? -1;
        public int Members => _vm?.PartyList.Count ?? 0;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Current = this;
            _key = KingdomBuild.Key(BattleSettings.ArmyOverlayKey, InputKey.SemiColon);
        }

        public override void OnMissionScreenFinalize()
        {
            Destroy();
            if (Current == this) Current = null;
            base.OnMissionScreenFinalize();
        }

        /// <summary>The army the overlay shows (as the view model picks it): the main party's, else the one of the party he follows.</summary>
        private static Army ArmyNow()
        {
            MobileParty mine = MobileParty.MainParty;
            return mine?.Army ?? mine?.TargetParty?.Army;
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (!BattleSettings.ArmyOverlay || !KingdomBuild.On || Campaign.Current == null) { if (_vm != null) Destroy(); return; }
            try
            {
                Army army = ArmyNow();
                if (army == null) { if (_vm != null) Destroy(); return; }
                if (_vm == null) Create();
                if (_vm == null) return;
                // As GauntletMapOverlayView: the frame tick each frame, the hourly tick each campaign hour; refreshed now and then (members join and leave).
                _vm.IsInfoBarExtended = false;
                _vm.OnFrameTick(dt);
                int hour = (int)CampaignTime.Now.ToHours;
                if (hour != _hour) { _hour = hour; _vm.HourlyTick(); }
                if ((_refreshAt -= dt) <= 0f) { _refreshAt = 4f; _vm.Refresh(); }
                bool quiet = KingdomBuild.Quiet();
                Hide(!quiet && !_cursor);
                if (!quiet && _cursor && InformationManager.IsAnyInquiryActive()) SetCursor(false);
                bool pressed = MissionScreen.SceneLayer?.Input.IsKeyPressed(_key) == true || (_cursor && _layer.Input.IsKeyPressed(_key));
                if (pressed && (quiet || _cursor)) SetCursor(!_cursor);
                else if (_cursor && _layer.Input.IsHotKeyReleased("Exit")) SetCursor(false);
            }
            catch (Exception e)
            {
                FailedWhy = $"{e.GetType().Name}: {(e.InnerException ?? e).Message}";
                Log.Info($"kingdom: army overlay tick failed: {FailedWhy}");
                Destroy();
            }
        }

        private void Create()
        {
            try
            {
                _vm = new ArmyMenuOverlayVM();
                _vm.SetExitInputKey(HotKeyManager.GetCategory("GenericPanelGameKeyCategory").GetHotKey("Exit"));
                _vm.OpenArmyManagement = OpenManagement;
                _layer = new GauntletLayer("MapArmyOverlay", 201);
                _movie = _layer.LoadMovie("ArmyOverlay", _vm);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.InputRestrictions.SetInputRestrictions(false, InputUsageMask.Invalid);
                MissionScreen.AddLayer(_layer);
                _vm.Refresh();
                _hidden = false;
                _hour = (int)CampaignTime.Now.ToHours;
                _refreshAt = 4f;
                Built++;
                Log.Info($"kingdom: army overlay up (cohesion {_vm.Cohesion}, {_vm.PartyList.Count} members); key {_key} for the cursor");
            }
            catch (Exception e)
            {
                FailedWhy = $"{e.GetType().Name}: {(e.InnerException ?? e).Message}";
                Log.Info($"kingdom: army overlay not built -- {FailedWhy}");
                Destroy();
            }
        }

        private void OpenManagement()
        {
            SetCursor(false);
            if (ArmyManagementView.Current != null) ArmyManagementView.Current.TryOpen();
        }

        private void Destroy()
        {
            SetCursor(false);
            if (_layer != null)
            {
                try
                {
                    if (_movie != null) _layer.ReleaseMovie(_movie);
                    MissionScreen?.RemoveLayer(_layer);
                }
                catch (Exception e)
                {
                    Log.Info($"kingdom: army overlay removal: {e.GetType().Name}: {e.Message}");
                }
            }
            try { _vm?.OnFinalize(); } catch (Exception) { }
            _vm = null;
            _layer = null;
            _movie = null;
            _hidden = false;
        }

        private void Hide(bool hide)
        {
            if (hide == _hidden || _layer == null) return;
            _hidden = hide;
            _layer.UIContext.ContextAlpha = hide ? 0f : 1f;
        }

        private void SetCursor(bool on)
        {
            if (_layer == null || on == _cursor) return;
            _cursor = on;
            if (on)
            {
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.Mouse);
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
            }
            else
            {
                _layer.IsFocusLayer = false;
                _layer.InputRestrictions.SetInputRestrictions(false, InputUsageMask.Invalid);
                ScreenManager.TryLoseFocus(_layer);
            }
        }
    }
}
