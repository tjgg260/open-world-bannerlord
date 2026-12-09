using System;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Weather;
using CalradiaWorldEngine.Gameplay.WorldMap;
using CalradiaWorldEngine.Gameplay.Wildlife;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Compass
{
    /// <summary>
    /// The HUD compass (R-95, tools/design/COMPASS.md; switch compass_hud): a parchment bearing strip at the top centre
    /// (GUI/Prefabs/CweCompass.xml, drawn by <see cref="CweCompassWidget"/>). It shows where the camera faces and where north is by the
    /// eight winds, with the sun or the moon where it stands. With compass_unsure the compass wavers under a hidden sky, at night and in forest
    /// (D12: Logic/CompassRules; it never moves the player), and a fix (a settlement, a read signpost) or a road steadies it.
    /// <list type="bullet">
    /// <item><b>Per frame:</b> the camera's heading (one Atan2) and the wander's easing and curve (two sines). Nothing is allocated; no strings.</item>
    /// <item><b>Once a second:</b> the sky (WorldClock, the weather grid, the fog), the forest under the player, the road, the fix, the speed.</item>
    /// <item><b>Hidden</b> where the status strip is: a conversation, a game menu (but the unseen visit), a fight, a pop-up, the open map, photo
    /// mode, captivity, any screen over the world. It takes no input.</item>
    /// </list>
    /// </summary>
    public sealed class CompassView : MissionView
    {
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private CompassVM _vm;
        private float _skyNext, _stillFor, _speedAt, _lastSaid = -999f;
        private Vec3 _lastPos;
        private bool _havePos;
        private CompassMotion _motion = CompassMotion.Still;
        private SkyReading _sky;
        private float _target, _hoursSinceFix = -1f;
        private bool _onRoad;
        private CompassGrade _saidGrade = CompassGrade.Crisp;
        private bool _tried;
        private float _startNext;

        public static CompassView Instance { get; private set; }

        /// <summary>What the tests read: the wander the sky asks for now, whether the player stands on a road, hours since the last fix.</summary>
        public float Target => _target;
        public bool OnRoad => _onRoad;
        public float HoursSinceFix => _hoursSinceFix;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
            CompassState.Reset();
            _tried = false;
            TryStart();
        }

        /// <summary>Builds the layer when compass_hud is on (at the mission's start, or later when a test turns it on in-process: the view is
        /// always made, and costs one static read a second while the switch is off). A failure is logged once and not retried.</summary>
        private void TryStart()
        {
            if (_vm != null || _tried || !BattleSettings.CompassHud) return;
            _tried = true;
            try
            {
                if (!CompassArt.Load()) return;
                _vm = new CompassVM();
                _layer = new GauntletLayer("CweCompass", 2);
                _movie = _layer.LoadMovie("CweCompass", _vm);
                MissionScreen.AddLayer(_layer);
                Log.Info($"compass: strip on (unsure {BattleSettings.CompassUnsure}, marks {BattleSettings.CompassMarks}, item {BattleSettings.CompassItem})");
            }
            catch (Exception e)
            {
                Log.Info($"compass: the strip failed to start: {e.GetType().Name}: {e.Message}");
                _layer = null;
                _vm = null;
            }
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
            CompassState.Reset();
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_vm == null)
            {
                if (!_tried && BattleSettings.CompassHud && (_startNext -= dt) <= 0f) { _startNext = 1f; TryStart(); }
                return;
            }
            try
            {
                bool show = Clear();
                if (show != _vm.IsShown) _vm.IsShown = show;
                CompassState.Visible = show;
                if (!show) return;
                Agent me = Mission.MainAgent;

                // Every frame: where the camera faces, and the wander.
                var cam = MissionScreen.CombatCamera;
                Vec3 look = cam != null ? -cam.Frame.rotation.u : me.LookDirection;
                CompassState.Heading = CompassRules.HeadingOf(look.x, look.y);
                CompassState.Amplitude = CompassRules.Approach(CompassState.Amplitude, _target, dt);
                CompassState.Grade = CompassRules.GradeOf(CompassState.Amplitude);
                CompassState.Error = BattleSettings.CompassUnsure ? CompassRules.Wander(CompassState.Amplitude, Mission.CurrentTime, (int)CampaignTime.Now.ToDays) : 0f;

                // Once a second: the rest.
                if ((_skyNext -= dt) <= 0f)
                {
                    _skyNext = 1f;
                    ReadWorld(me);
                }
            }
            catch (Exception e)
            {
                _vm.IsShown = false;
                CompassState.Visible = false;
                _skyNext = 5f;
                Log.Info($"compass: a read failed -- {e.GetType().Name}: {e.Message}");
            }
        }

        private void ReadWorld(Agent me)
        {
            // Speed over the last second (the rider's own position moves with the horse).
            Vec3 pos = me.Position;
            float speed = _havePos ? (pos - _lastPos).AsVec2.Length : 0f;
            _lastPos = pos;
            _havePos = true;
            _motion = speed < 0.3f ? CompassMotion.Still : speed < 6f ? CompassMotion.Walking : CompassMotion.Fast;
            _stillFor = _motion == CompassMotion.Still ? _stillFor + 1f : 0f;

            WorldClock.Sky s = WorldClock.Now();
            Vec2 map = MobileParty.MainParty != null ? MobileParty.MainParty.Position.ToVec2() : Vec2.Zero;
            MapWeatherModel.WeatherEvent ev = WeatherEffects.EventAt(map);
            _sky = new SkyReading
            {
                SunElevation = s.SunElevation,
                Dark = s.Dark,
                MoonElevation = s.MoonElevation,
                MoonIllumination = s.MoonIllumination,
                Storm = ev == MapWeatherModel.WeatherEvent.Storm || ev == MapWeatherModel.WeatherEvent.Blizzard,
                SkyOpen = WorldWeather.Current == WorldWeather.Kind.Clear && (ev == MapWeatherModel.WeatherEvent.Clear || ev == MapWeatherModel.WeatherEvent.LightRain),
                Fog = WeatherEffects.FogAtPlayer,
                UnderForest = WildlifeLogic.TerrainAt(pos.AsVec2) == TerrainType.Forest,
            };
            _onRoad = WorldPlaces.OnRoad(pos.AsVec2);
            _hoursSinceFix = TravelFamiliarityBehavior.Instance != null ? TravelFamiliarityBehavior.Instance.SinceFix.HoursSince : -1f;

            bool visibleSky = _sky.SkyOpen && _sky.Fog < 0.3f && !_sky.UnderForest;
            CompassState.SunBearing = s.SunBearing;
            CompassState.SunUp = visibleSky && s.SunElevation > 0f;
            CompassState.MoonBearing = (float)(Math.Atan2(s.Moon.x, s.Moon.y) * 180.0 / Math.PI);
            CompassState.MoonUp = visibleSky && s.MoonElevation > 0f && s.MoonIllumination > 0.05f;
            CompassState.HasNeedle = BattleSettings.CompassItem && CompassItem.Has;

            _target = BattleSettings.CompassUnsure ? CompassRules.Amplitude(_sky, CompassState.HasNeedle, _motion, _stillFor, _hoursSinceFix, _onRoad) : 0f;
            CompassState.LastSky = $"sky {(visibleSky ? "open" : "hidden")}, sun {s.SunElevation:F0} deg, fog {_sky.Fog:F2}, {(_sky.Dark ? "dark" : "light")}, motion {_motion}, road {_onRoad}, fix {_hoursSinceFix:F1} h, wander {_target:F0} deg";
            SaySky(CompassRules.GradeOf(_target));
        }

        /// <summary>A quiet line when the compass starts to waver, and when it steadies (at most once in five minutes).</summary>
        private void SaySky(CompassGrade now)
        {
            if (!BattleSettings.CompassUnsure || now == _saidGrade) return;
            float t = Mission.CurrentTime;
            if (t - _lastSaid < 300f) return;
            bool worse = now > _saidGrade;
            _saidGrade = now;
            _lastSaid = t;
            InformationManager.DisplayMessage(new InformationMessage(worse ? "The sky is hidden. Your sense of north wanders." : "The sky is clearer. Your sense of north steadies.",
                new Color(0.85f, 0.8f, 0.6f)));
        }

        /// <summary>Nothing else is on screen in the player's way (the status strip's rule).</summary>
        private bool Clear()
        {
            Mission m = Mission;
            if (m == null || m.MainAgent == null || !m.MainAgent.IsActive() || Campaign.Current == null || Hero.MainHero == null || Clan.PlayerClan == null) return false;
            if (m.IsInPhotoMode || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Barter) return false;
            if (!(Game.Current?.GameStateManager?.ActiveState is MissionState) || ScreenManager.TopScreen != MissionScreen) return false;
            if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || OpenWorldCampaignContext.InPlayerFight) return false;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) return false;
            if (Hero.MainHero.IsPrisoner || InformationManager.IsAnyInquiryActive()) return false;
            return WorldMapView.Current?.IsOpen != true;
        }
    }

    public sealed class CompassVM : ViewModel
    {
        private bool _isShown;

        [DataSourceProperty] public bool IsShown { get => _isShown; set { if (value != _isShown) { _isShown = value; OnPropertyChangedWithValue(value, "IsShown"); } } }
    }
}
