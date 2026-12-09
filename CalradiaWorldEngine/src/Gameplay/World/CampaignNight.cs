using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Gameplay night follows the real sun (the user's decision, WISHLIST_WORLD D1): dark = the sun below civil
    /// twilight (-6 degrees) by WorldClock, instead of Native's fixed 22:00-02:00. battle_settings night_follows_sun=1.
    ///
    /// Native's night comes from one place: the static ints CampaignTime.SunRise / SunSet (2 and 22, copied from
    /// DefaultCampaignTimeModel at campaign start). CampaignTime.IsDayTime is floor(hour) in [SunRise, SunSet);
    /// IsNightTime and Campaign.IsNight are its negation. Their readers (all of them are covered):
    ///   campaign  party speed (DefaultPartySpeedCalculatingModel), spotting (DefaultMapVisibilityModel,
    ///             NavalDLCMapVisibilityModel), tracks (DefaultMapTrackModel), bandit spawning (BanditSpawnCampaignBehavior),
    ///             MobileParty AI, LocationComplex (shops shut), encounter menus, the poachers issue,
    ///             DefaultPartyImpairmentModel; the hideout window reads SunSet/SunRise directly (DefaultHideoutModel);
    ///             the map weather model's light curve reads them too
    ///   missions  SandboxAgentStatCalculateModel (night stats), MissionAgentHandler / TownCenter / Village controllers
    ///             (who is out, torches), townsfolk and villagers, tavern staff, workshops
    /// So: (1) the two statics are moved every few seconds to today's civil dawn and dusk, rounded to the hour -- that
    /// alone moves every reader, inlined or not; (2) prefixes on CampaignTime.IsDayTime / IsNightTime and Campaign.IsNight
    /// give the exact minute where they are not inlined (cached per game minute: party speed asks per party per tick).
    /// Scene.IsDayTime is not built on those: it is floor(scene time of day) in [2, 22), hard-coded, read by
    /// AgentStatCalculateModel (mounts at night), CustomBattleAgentStatCalculateModel and AlarmedBehaviorGroup (stealth).
    /// In campaign missions (3) its prefix answers the campaign's dark flag; in the open world NightLight's prefix
    /// already answers the director's. Not covered (visual, not gameplay): LightCycle's own 06:00/20:00 torch rule.
    /// </summary>
    internal static class CampaignNight
    {
        private static bool _applied;
        private static float _timer;
        private static long _cachedMinute = long.MinValue;
        private static bool _cachedDay;
        public static int SunRise { get; private set; } = 2;
        public static int SunSet { get; private set; } = 22;
        public static float DawnHour { get; private set; }
        public static float DuskHour { get; private set; }

        public static bool On => BattleSettings.NightFollowsSun;

        /// <summary>GameplayHost.OnApplicationTick: patches once, then moves the statics every 5 s.</summary>
        public static void Tick(float dt)
        {
            if (Campaign.Current == null) return;
            if (NightBandits.Counting) NightBandits.Apply();
            if (!On) return;
            if (!_applied) Apply();
            if ((_timer -= dt) > 0f) return;
            _timer = 5f;
            Update(CampaignTime.Now);
        }

        private static void Apply()
        {
            _applied = true;
            if (GameplayHost.Harmony == null) return;
            try
            {
                var h = GameplayHost.Harmony;
                h.Patch(AccessTools.PropertyGetter(typeof(CampaignTime), nameof(CampaignTime.IsDayTime)), prefix: new HarmonyMethod(typeof(CampaignNight), nameof(DayPrefix)));
                h.Patch(AccessTools.PropertyGetter(typeof(CampaignTime), nameof(CampaignTime.IsNightTime)), prefix: new HarmonyMethod(typeof(CampaignNight), nameof(NightPrefix)));
                h.Patch(AccessTools.PropertyGetter(typeof(Campaign), nameof(Campaign.IsNight)), prefix: new HarmonyMethod(typeof(CampaignNight), nameof(CampaignNightPrefix)));
                h.Patch(AccessTools.PropertyGetter(typeof(Scene), nameof(Scene.IsDayTime)), prefix: new HarmonyMethod(typeof(CampaignNight), nameof(SceneDayPrefix)));
                GameplayHost.Patched.Add("CampaignTime.IsDayTime/IsNightTime, Campaign.IsNight, Scene.IsDayTime (prefixes, night follows the sun)");
                if (BattleSettings.NightBanditRescale) NightBandits.Apply();
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("night follows the sun: " + e.Message);
                Log.Info("night follows the sun: patching failed: " + e.Message);
            }
        }

        /// <summary>Today's civil dawn and dusk (sun at -6 degrees) into CampaignTime.SunRise / SunSet.</summary>
        private static void Update(CampaignTime now)
        {
            float year = WorldClock.ForcedYearProgress >= 0f ? WorldClock.ForcedYearProgress : (float)(now.ToSeasons % 4.0);
            float lat = WorldClock.Latitude * WorldClock.Deg;
            float dec = WorldClock.At(12f, year, 0f, WorldClock.Latitude).Declination * WorldClock.Deg;
            float c = (MathF.Sin(-6f * WorldClock.Deg) - MathF.Sin(lat) * MathF.Sin(dec)) / (MathF.Cos(lat) * MathF.Cos(dec));
            float h0 = MathF.Acos(MathF.Clamp(c, -1f, 1f)) / WorldClock.Deg / 15f;   // hours from noon
            DawnHour = Logic.SunClockRules.ClockHour(12f - h0, year, BattleSettings.SunClockOffset);   // (on the campaign clock: sun_clock_offset, D163)
            DuskHour = Logic.SunClockRules.ClockHour(12f + h0, year, BattleSettings.SunClockOffset);
            int rise = (int)MathF.Round(DawnHour), set = (int)MathF.Round(DuskHour);
            if (rise != SunRise || set != SunSet || CampaignTime.SunRise != rise || CampaignTime.SunSet != set)
            {
                SunRise = rise;
                SunSet = set;
                CampaignTime.SunRise = rise;
                CampaignTime.SunSet = set;
                Log.Info($"night follows the sun: day {rise:00}:00-{set:00}:00 (civil dawn {DawnHour:F2}, dusk {DuskHour:F2}; year {year:F2})");
            }
        }

        /// <summary>Day (sun above -6 degrees) at a campaign time; once per game minute.</summary>
        public static bool IsDay(CampaignTime t)
        {
            long minute = (long)(t.ToHours * 60.0);
            if (minute == _cachedMinute) return _cachedDay;
            float hour = (float)(t.ToHours % 24.0);
            float year = WorldClock.ForcedYearProgress >= 0f ? WorldClock.ForcedYearProgress : (float)(t.ToSeasons % 4.0);
            bool day = !WorldClock.At(Logic.SunClockRules.SolarHour(hour, year, BattleSettings.SunClockOffset), year, 0f, WorldClock.Latitude).Dark;
            _cachedMinute = minute;
            _cachedDay = day;
            return day;
        }

        // Harmony runs every prefix even after one has skipped the original; __runOriginal false = an earlier prefix
        // already answered, keep its result.
        private static bool DayPrefix(CampaignTime __instance, ref bool __result, bool __runOriginal)
        {
            if (!On || !__runOriginal) return __runOriginal;
            __result = IsDay(__instance);
            return false;
        }

        private static bool NightPrefix(CampaignTime __instance, ref bool __result, bool __runOriginal)
        {
            if (!On || !__runOriginal) return __runOriginal;
            __result = !IsDay(__instance);
            return false;
        }

        private static bool CampaignNightPrefix(ref bool __result, bool __runOriginal)
        {
            if (!On || !__runOriginal) return __runOriginal;
            __result = !IsDay(CampaignTime.Now);
            return false;
        }

        /// <summary>Campaign missions: the scene's day is the campaign's (the open world's director answers first when it
        /// runs: NightLight's prefix, registered earlier, returns before this one is reached).</summary>
        private static bool SceneDayPrefix(ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal) return false;   // the open world's director (NightLight) answered
            if (!On || Campaign.Current == null || TaleWorlds.MountAndBlade.Mission.Current == null) return true;
            __result = IsDay(CampaignTime.Now);
            return false;
        }
    }
}
