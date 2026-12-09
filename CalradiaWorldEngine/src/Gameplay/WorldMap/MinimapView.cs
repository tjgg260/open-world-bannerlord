using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;
using UITexture = TaleWorlds.TwoDimension.Texture;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>One thing drawn on the disc, in sheet UV.</summary>
    public struct MiniMark
    {
        public Vec2 UV;
        public string Cell;
        public float SizePx, Alpha, VisualDeg;
        public Color Color;
        public bool PinToRim;
    }

    /// <summary>What the disc's widget reads each frame (a static, as the world map's canvas reads WorldMapState). MinimapView writes it.</summary>
    public static class MinimapState
    {
        public static WorldMapSheet Sheet;
        public static UITexture SheetTexture, Atlas;
        public static bool Visible;
        /// <summary>The player's spot on the sheet: the disc's centre.</summary>
        public static Vec2 CentreUV;
        /// <summary>The sheet's UV across the disc's radius (minimap_radius_m on the ground at the player).</summary>
        public static float UVPerRadius = 0.02f;
        /// <summary>How far the sheet is turned (visual degrees, clockwise) and the engine's sign for it (map_arrow_sign).</summary>
        public static float TurnDeg;
        public static int Sign = 1;
        public static float ArrowDeg;
        public static readonly List<MiniMark> Marks = new List<MiniMark>();

        public static (Vec2 Min, Vec2 Max) CellUV(string cell)
        {
            WorldMapSheet s = Sheet;
            int g = s?.AtlasGrid ?? 8;
            string[] cells = s?.AtlasCells ?? new string[0];
            int k = Array.IndexOf(cells, cell);
            if (k < 0) k = Array.IndexOf(cells, "dot");
            if (k < 0) k = 0;
            float w = 1f / g, e = 0.5f / (g * 128f);
            return (new Vec2((k % g) * w + e, (k / g) * w + e), new Vec2((k % g + 1) * w - e, (k / g + 1) * w - e));
        }

        public static void Reset()
        {
            Sheet = null;
            SheetTexture = Atlas = null;
            Visible = false;
            Marks.Clear();
        }
    }

    /// <summary>
    /// R-162, the minimap (switch minimap; tools/design/MOD_MAP_UI.md): a round parchment disc in the bottom-left, drawn from the baked
    /// precise sheet and its atlas (GUI/MapTextures, render_map.py --style precise --bake; the traveller sheet if there is no precise one).
    /// It shows the land about the player (minimap_radius_m), turned so the way the player faces is up (minimap_rotate), the player's arrow
    /// in the middle, the towns, castles and villages about, spotted bandit camps, a north mark on the rim, and with mod_map_ui everything
    /// a quest or another author's mod tracks (<see cref="TrackedMarks"/>): a wax pin, a party's banner, an army's; a tracked thing beyond the
    /// disc sits on its rim, on its bearing. The nearest tracked thing is named under the disc ("Weekly Quests' bandits, 2.4 km north-east").
    /// <list type="bullet">
    /// <item><b>Per frame:</b> the widget draws; nothing is read here but the heading (one Atan2).</item>
    /// <item><b>Four times a second:</b> the marks (the settlements in WorldPlaces near the player, a distance check each); twice a second
    /// the trackers (three game lists, no patch).</item>
    /// <item><b>Hidden</b> where the compass strip is (a conversation, a menu but the unseen visit, a fight, a pop-up, photo mode, captivity,
    /// any screen over the world), while the world map is open, and indoors. The minimap key (minimap_key, the numpad's *) hides and shows it.
    /// It takes no input.</item>
    /// </list>
    /// </summary>
    public sealed class MinimapView : MissionView
    {
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private MinimapVM _vm;
        private bool _tried, _hiddenByPlayer;
        private float _startNext, _marksNext, _trackNext;
        private string _lastWhy = "";
        private int _errors, _lastTracked = -1;

        /// <summary>The disc's size and its height above the screen's bottom edge (UI pixels at 1x): above native's health bar and our stamina bar.</summary>
        public const float DiscPx = 200f, BottomPx = 200f;

        public static MinimapView Instance { get; private set; }

        /// <summary>Tests: whether the disc is drawn now, and why not.</summary>
        public bool Shown => MinimapState.Visible;
        public string HiddenWhy => _lastWhy;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
            MinimapState.Reset();
            _tried = false;
            TryStart();
        }

        private void TryStart()
        {
            if (_vm != null || _tried || !BattleSettings.Minimap) return;
            _tried = true;
            try
            {
                if (!LoadSheet()) return;
                _vm = new MinimapVM { Size = DiscPx, BottomMargin = BottomPx };
                _layer = new GauntletLayer("CweMinimap", 2);
                _movie = _layer.LoadMovie("CweMinimap", _vm);
                MissionScreen.AddLayer(_layer);
                Log.Info($"minimap: on ({DiscPx:F0} px, {BattleSettings.MinimapRadiusM:F0} m, turns {BattleSettings.MinimapRotate}, trackers {TrackedMarks.On}; sheet {MinimapState.Sheet.Style} {MinimapState.Sheet.Stamp})");
            }
            catch (Exception e)
            {
                Log.Info($"minimap: failed to start: {e.GetType().Name}: {e.Message}");
                _layer = null;
                _vm = null;
            }
        }

        /// <summary>The precise sheet (the traveller one if no precise bake), from the world's own bake folder; textures shared with the
        /// world map's cache (WorldMapTextures: one load each).</summary>
        private static bool LoadSheet()
        {
            string folder = WorldMapSheet.FolderFor(WorldData.Root);
            WorldMapSheet s = WorldMapSheet.Load(folder, "precise") ?? WorldMapSheet.Load(folder, "traveller");
            if (s == null)
            {
                Log.Info($"minimap: no baked sheet in {folder} (tools/world/map_prototype/render_map.py --style precise --bake)");
                return false;
            }
            MinimapState.Sheet = s;
            MinimapState.SheetTexture = WorldMapTextures.Get(folder, s.TextureFile);
            MinimapState.Atlas = WorldMapTextures.Get(folder, s.AtlasFile);
            if (MinimapState.SheetTexture == null || MinimapState.Atlas == null)
            {
                Log.Info($"minimap: the sheet's textures did not load ({WorldMapTextures.LastError})");
                return false;
            }
            return true;
        }

        public override void OnMissionScreenFinalize()
        {
            try
            {
                if (_layer != null)
                {
                    if (_movie != null) _layer.ReleaseMovie(_movie);
                    MissionScreen.RemoveLayer(_layer);
                }
                _vm?.OnFinalize();
            }
            catch (Exception) { }
            _layer = null;
            _vm = null;
            MinimapState.Reset();
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_vm == null)
            {
                if (!_tried && BattleSettings.Minimap && (_startNext -= dt) <= 0f) { _startNext = 1f; TryStart(); }
                return;
            }
            try
            {
                InputContext scene = MissionScreen.SceneLayer?.Input;
                if (scene != null && CweMapKeys.Pressed(CweMapKeys.Minimap, scene) && ClearOfOthers())
                {
                    _hiddenByPlayer = !_hiddenByPlayer;
                    Log.Info("minimap: " + (_hiddenByPlayer ? "hidden" : "shown") + " by the player");
                }
                string why = MinimapRules.HiddenWhy(Scene());
                _lastWhy = why ?? "";
                bool show = why == null;
                if (show != _vm.IsShown) _vm.IsShown = show;
                MinimapState.Visible = show;
                if (!show) return;

                // Every frame: the heading, the turn and the player's spot.
                Agent me = Mission.MainAgent;
                Vec2 at = WorldMapView.PlayerWorldPosition();
                Vec3 look = MissionScreen.CombatCamera != null ? -MissionScreen.CombatCamera.Frame.rotation.u : me.LookDirection;
                float heading = MinimapRules.HeadingOf(look.x, look.y);
                bool rotate = BattleSettings.MinimapRotate;
                WorldMapSheet s = MinimapState.Sheet;
                MinimapState.CentreUV = s.WorldToUV(at);
                MinimapState.TurnDeg = MinimapRules.MapTurnDeg(heading, rotate);
                Vec3 body = me.HasMount ? me.MountAgent.LookDirection : me.LookDirection;   // the arrow shows where the player (or the horse) goes
                MinimapState.ArrowDeg = MinimapRules.ArrowDeg(MinimapRules.HeadingOf(body.x, body.y), MinimapState.TurnDeg);
                MinimapState.Sign = BattleSettings.MapArrowSign;

                if ((_trackNext -= dt) <= 0f)
                {
                    _trackNext = 0.5f;
                    if (TrackedMarks.On)
                    {
                        int n = TrackedMarks.Read(at.x, at.y).Count;
                        if (n != _lastTracked) { _lastTracked = n; Log.Info("mod map ui: " + TrackedMarks.Describe()); }   // (the checklist's line)
                    }
                }
                if ((_marksNext -= dt) <= 0f)
                {
                    _marksNext = 0.25f;
                    MinimapState.UVPerRadius = s.MetresToUV(at, BattleSettings.MinimapRadiusM);
                    RebuildMarks(s, at);
                }
            }
            catch (Exception e)
            {
                _vm.IsShown = false;
                MinimapState.Visible = false;
                _marksNext = 5f;
                if (_errors++ < 3) Log.Info($"minimap: a read failed -- {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The minimap key only toggles while nothing else wants the keys (no conversation, menu or pop-up).</summary>
        private bool ClearOfOthers() =>
            Campaign.Current?.ConversationManager?.IsConversationInProgress != true && !InformationManager.IsAnyInquiryActive() && ScreenManager.TopScreen == MissionScreen;

        private MinimapScene Scene()
        {
            Mission m = Mission;
            Campaign c = Campaign.Current;
            MenuContext menu = c?.CurrentMenuContext;
            return new MinimapScene
            {
                SwitchOn = BattleSettings.Minimap,
                HiddenByPlayer = _hiddenByPlayer,
                HasSheet = MinimapState.Sheet != null && MinimapState.SheetTexture != null && MinimapState.Atlas != null,
                HasPlayer = m?.MainAgent != null && m.MainAgent.IsActive() && c != null && Hero.MainHero != null && OpenWorldCampaignContext.Current != null,
                Conversation = m?.Mode == MissionMode.Conversation || m?.Mode == MissionMode.Barter || c?.ConversationManager?.IsConversationInProgress == true,
                Battle = m?.Mode == MissionMode.Battle || m?.Mode == MissionMode.Deployment || OpenWorldCampaignContext.InPlayerFight,
                Menu = menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu),
                Prisoner = Hero.MainHero?.IsPrisoner == true,
                Inquiry = InformationManager.IsAnyInquiryActive(),
                OtherScreen = !(Game.Current?.GameStateManager?.ActiveState is MissionState) || ScreenManager.TopScreen != MissionScreen,
                WorldMapOpen = WorldMapView.Current?.IsOpen == true,
                PhotoMode = m?.IsInPhotoMode == true,
                Indoors = Interiors.Interiors.IsInside,
            };
        }

        private static readonly Color Ink = new Color(0.16f, 0.11f, 0.07f);
        private static readonly Color WaxRed = new Color(0.62f, 0.08f, 0.06f);
        private static readonly Color Gold = new Color(0.85f, 0.65f, 0.15f);
        private static readonly Color Grey = new Color(0.15f, 0.12f, 0.1f);

        private void RebuildMarks(WorldMapSheet s, Vec2 at)
        {
            List<MiniMark> marks = MinimapState.Marks;
            marks.Clear();
            float radius = BattleSettings.MinimapRadiusM;
            // Settlements about.
            foreach (Place p in WorldPlaces.All)
            {
                float d = (p.Centre - at).Length;
                Settlement st = p.Settlement;
                if (!MinimapRules.DrawsPlace(p.Kind, d, radius, st.IsVisible, st.Hideout?.IsInfested == true)) continue;
                var (cell, size) = MinimapRules.PlaceIcon(p.Kind);
                marks.Add(new MiniMark { UV = s.WorldToUV(p.Centre), Cell = cell, SizePx = size, Alpha = 1f, Color = p.Kind == "hideout" ? Grey : Owner(st) });
                bool raided = st.IsVillage && st.Village?.VillageState == Village.VillageStates.BeingRaided;
                if (st.IsUnderSiege || raided)
                    marks.Add(new MiniMark { UV = s.WorldToUV(p.Centre), Cell = "flame", SizePx = 11f, Alpha = 1f, Color = WaxRed });
            }
            // What quests and mods track (mod_map_ui): pinned to the rim when beyond the disc.
            string caption = null;
            if (TrackedMarks.On)
            {
                IReadOnlyList<TrackedThing> tracked = TrackedMarks.Current;
                for (int i = 0; i < tracked.Count; i++)
                {
                    TrackedThing t = tracked[i];
                    var w = new Vec2(t.X, t.Y);
                    marks.Add(new MiniMark
                    {
                        UV = s.WorldToUV(w), Cell = MinimapRules.TrackIcon(t.Kind), SizePx = t.Kind == TrackKind.Army ? 18f : 16f, Alpha = 1f,
                        Color = t.IsGiver ? Gold : WaxRed, PinToRim = true,
                    });
                    if (i == 0) caption = MinimapRules.Caption(t.Label, t.X - at.x, t.Y - at.y);
                }
            }
            _vm.Caption = caption ?? "";
            _vm.HasCaption = caption != null;
        }

        private static Color Owner(Settlement st)
        {
            uint c = st.OwnerClan?.Kingdom?.Color ?? st.OwnerClan?.Color ?? 0xFF808080u;
            Color k = Color.FromUint(c);
            return new Color(k.Red * 0.75f + Ink.Red * 0.25f, k.Green * 0.75f + Ink.Green * 0.25f, k.Blue * 0.75f + Ink.Blue * 0.25f);
        }
    }

    public sealed class MinimapVM : ViewModel
    {
        private bool _isShown, _hasCaption;
        private string _caption = "";
        private float _size = 200f, _bottomMargin = 200f;

        [DataSourceProperty] public bool IsShown { get => _isShown; set { if (value != _isShown) { _isShown = value; OnPropertyChangedWithValue(value, "IsShown"); } } }
        [DataSourceProperty] public bool HasCaption { get => _hasCaption; set { if (value != _hasCaption) { _hasCaption = value; OnPropertyChangedWithValue(value, "HasCaption"); } } }
        [DataSourceProperty] public string Caption { get => _caption; set { if (value != _caption) { _caption = value; OnPropertyChangedWithValue(value, "Caption"); } } }
        [DataSourceProperty] public float Size { get => _size; set { if (Math.Abs(value - _size) > 0.01f) { _size = value; OnPropertyChangedWithValue(value, "Size"); } } }
        [DataSourceProperty] public float BottomMargin { get => _bottomMargin; set { if (Math.Abs(value - _bottomMargin) > 0.01f) { _bottomMargin = value; OnPropertyChangedWithValue(value, "BottomMargin"); } } }
    }
}
