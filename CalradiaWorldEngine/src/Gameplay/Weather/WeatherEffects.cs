using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CalradiaWorldEngine.Gameplay.World;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Weather
{
    /// <summary>
    /// The shared "dark" (WISHLIST_WORLD section 10, decision D1). Decided by E1: battle_settings night_follows_sun (on
    /// by default) moves the campaign's own night to the real sun, so one definition serves the campaign rules and the
    /// mod's: dark = the sun below civil twilight (-6 degrees; WorldClock.Sky.Dark), by season and latitude.
    /// </summary>
    public static class Darkness
    {
        public static WorldClock.Sky Sky => AtmosphereDirector.Current != null ? AtmosphereDirector.Current.Sky : WorldClock.Now();

        /// <summary>Night for gameplay: the sun below -6 degrees.</summary>
        public static bool IsDark => Sky.Dark;

        /// <summary>0 day .. 1 full night (the sun below -12 degrees).</summary>
        public static float Depth => Sky.Darkness;
    }

    /// <summary>
    /// Weather that matters (WISHLIST_WORLD section 3; battle_settings weather_effects, off by default until play:weather
    /// passes). Built on DefaultMapWeatherModel's own weather grid (GetWeatherEventInPosition: Clear, LightRain = it
    /// rained in the last day, HeavyRain, Snowy, Blizzard, Storm), with the doc's recommended strengths (decision D5):
    /// <list type="bullet">
    /// <item><b>Mud</b>: light mud after LightRain or snow, deep mud in HeavyRain, Storm or Blizzard; it lingers after the
    /// rain (deep: a day, light: half a day; half as long in summer). Campaign speed -10% (light) / -20% (deep); on a
    /// road (WorldPlaces' road cells) half that; forest and steppe ground half again. A postfix on
    /// DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (every land party; War Sails' sea model is separate).</item>
    /// <item><b>Fog</b>: dawn fog in spring and autumn (sunrise -1 h .. +3 h), 40% of mornings per 10 km region, and
    /// coastal fog any season (20%); deterministic by day and region, so nothing to save. Spotting range x(1 - fog / 2)
    /// (a postfix on DefaultMapVisibilityModel.GetPartySpottingRange, which War Sails' model wraps), and in the world
    /// the fog density raised near the player (AtmosphereDirector, after the curves).</item>
    /// </list>
    /// Valley fog at dawn: ValleyFog (valley_fog). The crop calendar: World/CropCalendar.cs (crop_calendar).
    /// re-applying native battle stat effects on a live change waits for the weather to change live (WeatherDirector,
    /// battle_settings weather_live).
    /// </summary>
    public static class WeatherEffects
    {
        public static bool Enabled => BattleSettings.WeatherEffects;

        public const float LightMud = 0.10f, DeepMud = 0.20f;
        public const float RegionMetres = 10000f;

        /// <summary>Tests: the weather everywhere instead of the model's (null = the model).</summary>
        public static WeatherEvent? ForcedEvent;
        /// <summary>Tests: the fog density everywhere (-1 = by the rules).</summary>
        public static float ForcedFog = -1f;

        private sealed class Wet
        {
            public CampaignTime Deep = CampaignTime.Never, Light = CampaignTime.Never;
        }

        private static readonly ConditionalWeakTable<MobileParty, Wet> Memory = new ConditionalWeakTable<MobileParty, Wet>();

        public static WeatherEvent EventAt(Vec2 mapPos)
        {
            if (ForcedEvent.HasValue) return ForcedEvent.Value;
            try { return Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(mapPos); }
            catch (Exception) { return WeatherEvent.Clear; }
        }

        /// <summary>0 dry, 1 light mud, 2 deep mud under this party (remembering recent rain).</summary>
        public static int Mud(MobileParty p)
        {
            if (p == null || p.IsCurrentlyAtSea) return 0;
            WeatherEvent e = EventAt(p.Position.ToVec2());
            Wet w = Memory.GetOrCreateValue(p);
            CampaignTime now = CampaignTime.Now;
            if (e == WeatherEvent.HeavyRain || e == WeatherEvent.Storm || e == WeatherEvent.Blizzard) w.Deep = now;
            else if (e == WeatherEvent.LightRain || e == WeatherEvent.Snowy) w.Light = now;
            float dry = CampaignTime.Now.GetSeasonOfYear == CampaignTime.Seasons.Summer ? 0.5f : 1f;
            if (w.Deep != CampaignTime.Never && (now - w.Deep).ToHours < 24f * dry) return 2;
            if (w.Light != CampaignTime.Never && (now - w.Light).ToHours < 12f * dry) return 1;
            if (w.Deep != CampaignTime.Never && (now - w.Deep).ToHours < 36f * dry) return 1;   // deep mud drying
            return 0;
        }

        /// <summary>The speed factor the mud takes off this party (0..0.2); no text built (the speed postfix runs for every party).</summary>
        public static float MudPenalty(MobileParty p) => MudPenalty(p, false, out _);

        /// <summary>The same with the reason text.</summary>
        public static float MudPenalty(MobileParty p, out string why) => MudPenalty(p, true, out why);

        private static float MudPenalty(MobileParty p, bool explain, out string why)
        {
            why = null;
            int mud = Mud(p);
            if (mud == 0) return 0f;
            float f = mud == 2 ? DeepMud : LightMud;
            // On a road: the road network's tier raster where it is built (roads R6, the same roads the speed bonus uses; read
            // only, safe in the campaign's parallel party ticks), else the older polylines (WorldPlaces).
            Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
            Roads.RoadNetwork net = Roads.RoadNetwork.Published;   // (never loads: these run on the campaign's worker threads; RoadRouting.MainTick loads)
            bool road = net != null && net.HasRaster ? net.TierAt(at) > 0 : WorldPlaces.All.Count > 0 && WorldPlaces.OnRoad(at);
            if (road) f *= 0.5f;
            TerrainType t = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(p.CurrentNavigationFace);
            if (t == TerrainType.Forest || t == TerrainType.Steppe) f *= 0.5f;
            if (explain) why = $"{(mud == 2 ? "deep" : "light")} mud{(road ? " (road)" : "")}";
            return f;
        }

        /// <summary>A snowed-in pass (pass_snow): the share of speed lost on a road segment flagged "pass" while it snows (-40 %), or
        /// storms in a blizzard (-60 %); 0 anywhere else. Read only, safe in the campaign's parallel party ticks.</summary>
        public static float PassPenalty(Vec2 mapPos)
        {
            if (!BattleSettings.PassSnow || !Enabled) return 0f;
            Roads.RoadNetwork net = Roads.RoadNetwork.Published;   // (never loads: these run on the campaign's worker threads; RoadRouting.MainTick loads)
            if (net == null) return 0f;
            WeatherEvent e = EventAt(mapPos);
            if (e != WeatherEvent.Snowy && e != WeatherEvent.Blizzard) return 0f;
            return net.NearestRoad(LivingWorld.MapToScene(mapPos), 40f, out Roads.RoadNetwork.Segment seg, out _, out _) && seg.IsPass ? (e == WeatherEvent.Blizzard ? 0.6f : 0.4f) : 0f;
        }

        public static readonly TextObject PassText = new TextObject("{=cwe_pass_snow}Snowed-in pass");

        /// <summary>Fog density 0..1 at a map position now.</summary>
        public static float FogAt(Vec2 mapPos)
        {
            if (ForcedFog >= 0f) return ForcedFog;
            WorldClock.Sky sky = Darkness.Sky;
            CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
            float halfDay = WorldClock.HalfDayHours(WorldClock.Latitude, sky.Declination);
            float sunrise = 12f - halfDay;
            float h = sky.Hour;
            if (h < sunrise - 1f || h > sunrise + 3f) return 0f;
            Vec2 scene = LivingWorld.MapToScene(mapPos);
            int rx = (int)Math.Floor(scene.x / RegionMetres), ry = (int)Math.Floor(scene.y / RegionMetres);
            int day = (int)Math.Floor(CampaignTime.Now.ToDays);
            uint hash = (uint)(rx * 73856093) ^ (uint)(ry * 19349663) ^ (uint)(day * 83492791);
            float roll = (hash % 1000u) / 1000f;
            bool coast = false;
            try { coast = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(Campaign.Current.MapSceneWrapper.GetFaceIndex(new CampaignVec2(mapPos, true))) == TerrainType.Beach; }
            catch (Exception) { }
            bool foggy = ((season == CampaignTime.Seasons.Spring || season == CampaignTime.Seasons.Autumn) && roll < 0.4f) || (coast && roll < 0.2f);
            if (!foggy) return 0f;
            // In over the hour before sunrise, thickest at sunrise + 1 h, burnt off by sunrise + 3 h.
            float k = h < sunrise + 1f ? (h - (sunrise - 1f)) / 2f : 1f - (h - (sunrise + 1f)) / 2f;
            return MathF.Clamp(k, 0f, 1f) * (0.6f + 0.4f * ((hash >> 10) % 100u) / 100f);
        }

        /// <summary>The fog at the player (the world's density follows it).</summary>
        public static float FogAtPlayer => MobileParty.MainParty == null ? 0f : FogAt(MobileParty.MainParty.Position.ToVec2());

        /// <summary>AtmosphereDirector, after the curves: thicker fog near the player in a fog event (weather_effects), and the
        /// valley fog (valley_fog) where the player stands low at dawn -- the thicker of the two.</summary>
        public static void ApplyFog(Scene scene)
        {
            if (scene == null) return;
            float fog = Enabled ? FogAtPlayer : 0f;
            float valley = ValleyFog(scene);
            if (fog <= 0.01f && valley <= 0.01f) return;
            float light = 1f - 0.85f * Darkness.Depth;
            var colour = new Vec3(0.62f, 0.64f, 0.67f) * light;
            if (valley > fog) scene.SetFog(0.4f + 2.2f * valley, ref colour, 0.25f + 0.35f * valley);   // lying low: a steeper falloff
            else scene.SetFog(0.4f + 2.5f * fog, ref colour, 0.05f + 0.3f * fog);
        }

        /// <summary>Tests: the valley fog everywhere (-1 = by the rules).</summary>
        public static float ForcedValleyFog = -1f;
        public const float ValleyRegionMetres = 3000f;
        private static Vec2 _valleyAt = Vec2.Invalid;
        private static float _valley;
        private static DateTime _valleyNext;

        /// <summary>Valley fog (PLAN_LOOKS_FIDELITY_KCD2 4.7, battle_settings valley_fog): on calm mornings (sunrise -1 h ..
        /// +3 h; not in heavy rain, storm or blizzard) mist lies in the hollows and along the rivers -- by 3 km region and
        /// day, most mornings in autumn (70 %) and spring (60 %), fewer in winter (40 %) and summer (30 %) -- thickest where
        /// the player stands well below the ground round about (the ring 350 m out) or by a river reach (a water plane
        /// within 150 m). 0..1 at the player now.</summary>
        public static float ValleyFog(Scene scene)
        {
            if (ForcedValleyFog >= 0f) return ForcedValleyFog;
            if (!BattleSettings.ValleyFog || Campaign.Current == null) return 0f;
            Agent me = Mission.Current?.MainAgent;
            if (me == null || !me.IsActive()) return 0f;
            WorldClock.Sky sky = Darkness.Sky;
            float halfDay = WorldClock.HalfDayHours(WorldClock.Latitude, sky.Declination);
            float sunrise = 12f - halfDay, h = sky.Hour;
            if (h < sunrise - 1f || h > sunrise + 3f) return 0f;
            Vec2 p = me.Position.AsVec2;
            WeatherEvent e = EventAt(LivingWorld.SceneToMap(p));
            if (e == WeatherEvent.HeavyRain || e == WeatherEvent.Storm || e == WeatherEvent.Blizzard) return 0f;
            int rx = (int)Math.Floor(p.x / ValleyRegionMetres), ry = (int)Math.Floor(p.y / ValleyRegionMetres);
            int day = (int)Math.Floor(CampaignTime.Now.ToDays);
            uint hash = (uint)(rx * 92837111) ^ (uint)(ry * 689287499) ^ (uint)(day * 283923481);
            float roll = (hash % 1000u) / 1000f;
            float chance;
            switch (CampaignTime.Now.GetSeasonOfYear)
            {
                case CampaignTime.Seasons.Autumn: chance = 0.7f; break;
                case CampaignTime.Seasons.Spring: chance = 0.6f; break;
                case CampaignTime.Seasons.Winter: chance = 0.4f; break;
                default: chance = 0.3f; break;
            }
            if (roll >= chance) return 0f;
            float low = Valley(scene, p);
            if (low <= 0f) return 0f;
            float k = h < sunrise + 1f ? (h - (sunrise - 1f)) / 2f : 1f - (h - (sunrise + 1f)) / 2f;
            return MathF.Clamp(k, 0f, 1f) * low * (0.7f + 0.3f * ((hash >> 10) % 100u) / 100f);
        }

        /// <summary>How much the player stands in a valley (0..1): the ground's mean 350 m round about above the player's
        /// (4 m: none, 20 m: full), or a river reach within 150 m while not on a crest. Cached per 30 m and 2 s.</summary>
        private static float Valley(Scene scene, Vec2 p)
        {
            if (_valleyAt.IsValid && (p - _valleyAt).LengthSquared < 900f && DateTime.UtcNow < _valleyNext) return _valley;
            float h0 = scene.GetTerrainHeight(p, true), sum = 0f;
            for (int k = 0; k < 12; k++)
            {
                float a = k * (float)Math.PI / 6f;
                sum += scene.GetTerrainHeight(p + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * 350f, true);
            }
            float relief = sum / 12f - h0;
            float v = MathF.Clamp((relief - 4f) / 16f, 0f, 1f);
            bool river = false;
            for (int k = 0; k < 8 && !river; k++)
            {
                float a = k * (float)Math.PI / 4f;
                if (!float.IsNaN(Naval.WorldWater.PlaneAt(scene, p + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * 150f))) river = true;
            }
            if (river) v = Math.Max(v, 0.6f * MathF.Clamp((relief + 6f) / 10f, 0f, 1f));
            _valleyAt = p;
            _valley = v;
            _valleyNext = DateTime.UtcNow.AddSeconds(2);
            return v;
        }

        internal static readonly TextObject MudText = new TextObject("{=!}Mud");
        internal static readonly TextObject FogText = new TextObject("{=!}Fog");
    }
}
