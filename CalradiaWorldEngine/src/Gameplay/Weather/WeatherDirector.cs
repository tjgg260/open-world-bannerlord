using System;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Weather
{
    /// <summary>
    /// Live weather at the player (WISHLIST_WORLD 3, "F4"; battle_settings weather_live, off by default: it rides the
    /// E1 weather-object rebuild that spike S5 still has to confirm in game). Every few seconds the campaign's weather
    /// at the main party (DefaultMapWeatherModel, wrapped by War Sails' storms) picks the kind and target density:
    /// HeavyRain rain 0.6, Storm rain 0.9, Snowy snow 0.5, Blizzard snow 0.9, Clear and LightRain (wet ground, no rain
    /// falling) none. The density fades toward its target at <see cref="FadePerSecond"/> through WorldWeather.Set: the
    /// density alone needs no rebuild; a change of kind lets the weather bit through once (AtmosphereDirector), so rain
    /// starts with no environment-map hitch. Snow outside native winter comes as clear (WorldWeather, until S5).
    /// </summary>
    public class WeatherDirector : MissionLogic
    {
        public static bool Enabled => BattleSettings.WeatherLive;
        public static WeatherDirector Instance => Mission.Current?.GetMissionBehavior<WeatherDirector>();

        public const float FadePerSecond = 1f / 60f, Interval = 2f;

        public WorldWeather.Kind TargetKind { get; private set; } = WorldWeather.Kind.Clear;
        public float TargetDensity { get; private set; }
        public float Density { get; private set; }
        public WeatherEvent Event { get; private set; }
        public int Changes { get; private set; }
        public int Rebuilds { get; private set; }

        private WorldWeather.Kind _kind = WorldWeather.Kind.Clear;
        private float _timer;
        private bool _synced;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null || Interiors.InteriorLighting.Active) return;
            // (With culture atmospheres on, they drive WorldWeather themselves from the same campaign weather: one driver only.)
            if (World.CultureAtmospheres.Ready && BattleSettings.AtmosphereWeather) return;
            if (!_synced)
            {
                // The scene opened with the campaign's weather applied by native; read it once the first frames' pre-warm is over.
                if (AtmosphereDirector.Current != null && AtmosphereDirector.Current.Prewarming) return;
                WorldWeather.SyncFromScene(Mission.Scene);
                _kind = WorldWeather.Current;
                Density = WorldWeather.Density;
                _synced = true;
                Log.Info($"weather: the scene starts with {_kind} {Density:F2}");
            }
            if ((_timer -= dt) > 0f) return;
            float step = Interval - _timer;
            _timer = Interval;
            try
            {
                WeatherEvent e = WeatherEffects.EventAt(MobileParty.MainParty.Position.ToVec2());
                if (e != Event)
                {
                    Event = e;
                    Changes++;
                    Log.Info($"weather: {e} at the player ({CampaignTime.Now})");
                }
                (WorldWeather.Kind kind, float density) = Target(e);
                if (kind == WorldWeather.Kind.Snow && !WorldWeather.WinterScene(Mission.Scene)) { kind = WorldWeather.Kind.Clear; density = 0f; }   // S5: no snow outside native winter
                else if (kind == WorldWeather.Kind.Rain && WorldWeather.WinterScene(Mission.Scene)) kind = WorldWeather.Kind.Snow;   // the engine snows for rain in winter: target what Set will make
                TargetKind = kind;
                TargetDensity = density;
                // A change of kind fades the old one out first (rain to snow passes through clear), then the new one in.
                float fade = FadePerSecond * step;
                WorldWeather.Kind nextKind;
                float next;
                if (_kind != WorldWeather.Kind.Clear && kind != _kind)
                {
                    next = Math.Max(0f, Density - fade);
                    nextKind = next <= 0.001f ? WorldWeather.Kind.Clear : _kind;
                }
                else
                {
                    nextKind = kind;
                    next = kind == WorldWeather.Kind.Clear ? 0f : Density + Math.Sign(density - Density) * Math.Min(Math.Abs(density - Density), fade);
                }
                if (nextKind != _kind || Math.Abs(next - Density) > 0.004f)
                {
                    if (WorldWeather.Set(Mission.Scene, nextKind, Math.Max(next, 0f))) Rebuilds++;
                    _kind = WorldWeather.Current;
                    Density = WorldWeather.Density;
                }
            }
            catch (Exception ex)
            {
                Log.Info($"weather: tick failed: {ex.GetType().Name}: {ex.Message}");
                _timer = 30f;
            }
        }

        public static (WorldWeather.Kind, float) Target(WeatherEvent e)
        {
            switch (e)
            {
                case WeatherEvent.HeavyRain: return (WorldWeather.Kind.Rain, 0.6f);
                case WeatherEvent.Storm: return (WorldWeather.Kind.Rain, 0.9f);
                case WeatherEvent.Snowy: return (WorldWeather.Kind.Snow, 0.5f);
                case WeatherEvent.Blizzard: return (WorldWeather.Kind.Snow, 0.9f);
                default: return (WorldWeather.Kind.Clear, 0f);
            }
        }
    }
}
