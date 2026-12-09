using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Tests;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.Map;
using TaleWorlds.CampaignSystem.ViewModelCollection.Map.MapNotificationTypes;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// The map's notification panel over the world (audit blocker 2; not yet smoke-tested, behind <see cref="KingdomBuild"/>).
    /// On the map, SandBox.GauntletUI's GauntletMapNotificationView hosts TaleWorlds.CampaignSystem.ViewModelCollection.Map's
    /// MapNotificationVM(INavigationHandler, Action&lt;CampaignVec2&gt;) on a "MapNotification" layer with the "MapNotificationUI"
    /// movie, its own hot-key category (MapNotificationHotKeyCategory, RemoveNotification) and OnFrameTick; the
    /// view model subscribes to MBInformationManager's map notices itself and builds the native item for each (a vote, a
    /// mercenary or vassal offer, a marriage offer, an army call, a peace offer, a death, a birth...), and clicking an
    /// item runs its native action (ExecuteAction: the offer's pop-up, the kingdom screen on a vote, ...).
    /// Here the same view model and movie sit on the mission screen:
    /// <list type="bullet">
    /// <item>built as the map's (verified against v1.5.5): the map screen's NavigationHandler, a camera callback that does
    /// nothing in the world, and the item types the map's own panel registered (StoryMode adds some) copied over;</item>
    /// <item>display-only while the player walks (the cursor stays with the world); the notices key (battle_settings
    /// notices_key, U) gives the panel the cursor to click a notice, and again (or Esc) gives it back;</item>
    /// <item>hidden (alpha 0) in a conversation, a menu, a battle or a pop-up;</item>
    /// <item>new items are announced to <see cref="Couriers"/>, which may bring the offer in person.</item>
    /// </list>
    /// Notices that came before the panel existed (a load) stay in the map's own panel, unseen.
    /// </summary>
    public class NoticeView : MissionView
    {
        public static NoticeView Current { get; private set; }

        /// <summary>The panel shows notices now: KingdomLayer's pop-ups (fixes 3-4) give way to it.</summary>
        public static bool Showing => Current?._vm != null && KingdomBuild.On;

        /// <summary>A new notice item (the native item view model) arrived.</summary>
        public static event Action<object> Arrived;

        private ViewModel _vm;
        private IList _items;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;

        private readonly HashSet<object> _known = new HashSet<object>();
        private bool _cursor, _hidden;

        public int Received { get; private set; }
        public int Executed { get; private set; }
        public string FailedWhy { get; private set; }

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Current = this;
            try
            {
                Create();
            }
            catch (Exception e)
            {
                FailedWhy = $"{e.GetType().Name}: {(e.InnerException ?? e).Message}";
                Log.Info($"kingdom: notice panel not built -- {FailedWhy}");
                Destroy();
            }
        }

        public override void OnMissionScreenFinalize()
        {
            Destroy();
            if (Current == this) Current = null;
            base.OnMissionScreenFinalize();
        }

        // ---------------------------------------------------------------- building it

        private void Create()
        {
            INavigationHandler nav = SandBox.View.Map.MapScreen.Instance?.NavigationHandler;
            var vm = new MapNotificationVM(nav, _ => { });
            _vm = vm;
            _items = vm.NotificationItems;
            CopyRegistrations(vm);
            vm.SetRemoveInputKey(HotKeyManager.GetCategory("MapNotificationHotKeyCategory").GetHotKey("RemoveNotification"));
            _layer = new GauntletLayer("MapNotification", 100);
            _movie = _layer.LoadMovie("MapNotificationUI", _vm);
            _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("MapNotificationHotKeyCategory"));
            _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
            _layer.InputRestrictions.SetInputRestrictions(false, InputUsageMask.Invalid);
            MissionScreen.AddLayer(_layer);
            Log.Info($"kingdom: notice panel up (navigation {(nav != null ? nav.GetType().Name : "NONE: the map screen is not up")}); key {WorldMap.CweMapKeys.Describe(WorldMap.CweMapKeys.Notices)}");
        }

        /// <summary>Item types registered on the map's own panel (MapNotificationView.RegisterMapNotificationType: StoryMode,
        /// other mods) beyond the VM's built-in ones (PopulateTypeDictionary).</summary>
        private static void CopyRegistrations(MapNotificationVM ours)
        {
            try
            {
                object view = SandBox.View.Map.MapScreen.Instance?.MapNotificationView;
                object theirs = view == null ? null : AccessTools.Field(view.GetType(), "_dataSource")?.GetValue(view);
                if (!(AccessTools.Field(typeof(MapNotificationVM), "_itemConstructors")?.GetValue(theirs) is IDictionary types)) return;
                foreach (DictionaryEntry e in types) ours.RegisterMapNotificationType((Type)e.Key, (Type)e.Value);
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: notice types not copied from the map's panel: {e.Message}");
            }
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
                    Log.Info($"kingdom: notice panel removal: {e.GetType().Name}: {e.Message}");
                }
            }
            try { _vm?.OnFinalize(); } catch (Exception) { }
            _vm = null;
            _items = null;
            _layer = null;
            _movie = null;
            _known.Clear();
        }

        // ---------------------------------------------------------------- each frame

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_vm == null || !KingdomBuild.On) return;
            try
            {
                ((MapNotificationVM)_vm).OnFrameTick(dt);
                Announce();
                bool quiet = KingdomBuild.Quiet();
                Hide(!quiet && !_cursor);
                if (!quiet && _cursor && TaleWorlds.Library.InformationManager.IsAnyInquiryActive()) SetCursor(false);   // the notice's pop-up takes over
                bool pressed = (MissionScreen.SceneLayer != null && WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Notices, MissionScreen.SceneLayer.Input)) || (_cursor && WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Notices, _layer.Input));
                if (pressed && Naval.NavalFlags.FleetKeyAtSea()) pressed = false;   // at sea the key opens the fleet screen (Naval/NavalAtSea)
                if (pressed && (quiet || _cursor)) SetCursor(!_cursor);
                else if (_cursor && _layer.Input.IsHotKeyReleased("Exit")) SetCursor(false);
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: notice panel tick failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private void Announce()
        {
            if (_items == null) return;
            foreach (object item in _items)
            {
                if (item == null || !_known.Add(item)) continue;
                Received++;
                Log.Info($"kingdom: notice {item.GetType().Name} \"{Title(item)}\"");
                Arrived?.Invoke(item);
            }
            if (_known.Count > _items.Count) _known.RemoveWhere(i => !_items.Contains(i));
        }

        private void Hide(bool hide)
        {
            if (hide == _hidden || _layer == null) return;
            _hidden = hide;
            _layer.UIContext.ContextAlpha = hide ? 0f : 1f;   // UIContext.ContextAlpha (verified)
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

        // ---------------------------------------------------------------- items (couriers, tests)

        /// <summary>The notice items on the panel now (native MapNotificationItemBaseVM objects).</summary>
        public IEnumerable<object> Items => _items?.Cast<object>().ToList() ?? new List<object>();

        /// <summary>What clicking the notice does (MapNotificationItemBaseVM.ExecuteAction).</summary>
        public bool Execute(object item)
        {
            if (!(item is MapNotificationItemBaseVM notice)) return false;
            notice.ExecuteAction();
            Executed++;
            Log.Info($"kingdom: notice \"{Title(item)}\" opened");
            return true;
        }

        /// <summary>The native data behind an item (an InformationData subclass: MercenaryOfferMapNotification, ...).</summary>
        public static object DataOf(object item) => (item as MapNotificationItemBaseVM)?.Data;

        public static string Title(object item)
        {
            if (item == null) return "";
            var n = item as MapNotificationItemBaseVM;
            string t = n == null ? null : !string.IsNullOrEmpty(n.TitleText) ? n.TitleText : n.DescriptionText;
            return string.IsNullOrEmpty(t) ? item.GetType().Name : t;
        }
    }
}
