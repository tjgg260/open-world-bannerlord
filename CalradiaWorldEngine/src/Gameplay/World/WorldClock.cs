using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The sky's clock: where the sun and the moon stand over Calradia, from the campaign time. Pure maths, no engine
    /// calls (tools/re/DAYNIGHT_SEASONS.md section 2).
    /// - World north is +Y, east +X, up +Z (the map is not rotated: LivingWorld.MapToScene); cwe_naval_full's north
    ///   angle is 0, so the engine's sun bearing is a compass bearing from +Y.
    /// - The year is the campaign's 4 seasons of 21 days, read as meteorological seasons: the equinoxes fall in
    ///   mid-spring and mid-autumn, the solstices in mid-summer and mid-winter (where native snow and dryness peak).
    /// - Latitude 46 N by default (battle_settings sun_latitude): the noon sun is always due south; it rises north of
    ///   east in summer and south of east in winter; a summer day is 15.6 h, a winter one 8.4 h.
    /// - The moon has a 28-day phase cycle (3 a year), transits 360/28 degrees later each day, and rides high in winter
    ///   when full.
    /// </summary>
    public static class WorldClock
    {
        public const float DaysPerSeason = 21f, PhaseDays = 28f, Obliquity = 23.44f;

        /// <summary>A snapshot of the sky at one instant.</summary>
        public struct Sky
        {
            public float Hour;              // 0..24, the sun's hour (12 = local noon): the campaign hour (or a forced test hour), less sun_clock_offset's
            public float YearProgress;      // 0..4: 0 = start of spring, 1 summer, 2 autumn, 3 winter
            public int Season;              // managed: 0 spring, 1 summer, 2 autumn, 3 winter
            public float Declination;       // degrees
            public Vec3 Sun;                // unit vector toward the sun (E, N, U)
            public float SunElevation, SunBearing;   // degrees; bearing clockwise from north (+Y)
            public float NoonElevation;     // the sun's height at noon today (NaN: a forced sun, no day of ours)
            public Vec3 Moon;
            public float MoonElevation, MoonPhase, MoonIllumination;   // phase 0 new .. 0.5 full; illumination 0..1
            public float LightHour;         // the campaign_map curve hour our sun stands at (LightLevelHour)
            public float Darkness;          // 0 = day .. 1 = full night (sun below -12 degrees)
            public bool Dark;               // the shared gameplay "dark" flag: sun below civil twilight (-6 degrees)
        }

        public static float Latitude => BattleSettings.SunLatitude;

        /// <summary>The sky now (campaign clock, or the test's forced hour / forced year progress).</summary>
        public static Sky Now()
        {
            double hours = CampaignTime.Now.ToHours;
            float year = ForcedYearProgress >= 0f ? ForcedYearProgress : (float)(CampaignTime.Now.ToSeasons % 4.0);
            float hour = Logic.SunClockRules.SolarHour(CampaignTicker.Hour, year, BattleSettings.SunClockOffset);   // (sun_clock_offset, D163: the clock is civil time)
            double days = hours / 24.0;
            Sky s = At(hour, year, (float)(days % PhaseDays) / PhaseDays + ForcedMoonPhaseShift, Latitude);
            if (ForcedSun.HasValue) Force(ref s, ForcedSun.Value);
            else
            {
                float cap = BattleSettings.AtmoSunHeightCapDeg;
                if (cap > 0f) Cap(ref s, cap);
            }
            return s;
        }

        /// <summary>
        /// atmo_sun_height_cap_deg = A (0 = off): the sun's height above the horizon softened to A tanh(e / A), on the clock's
        /// bearing (LOOK_DEFECTS L1a, the flat noon). Native's town missions light by TOD_photo presets whose sun stands lower
        /// than ours: 42.8 deg at 13:00 against our 58 (Sargot, Summer 1, 46 N), 34.1 at 9:00 against 42.5, 11.7 at 18:00 against
        /// 11.8. With A = 55 that day reads 43.1, 35.7 and 11.7; midsummer noon 67 -> 46, winter noon 20.6 -> 19.7. The map is
        /// the identity near the horizon, so sunrise, sunset, twilight, night, Darkness, the dark flag and the light-curve hour
        /// (by time, not height, above the horizon) stay the clock's, and the sun's path stays smooth and monotone (native's
        /// presets by hour are not: 17h 10 deg, 18h 12). Below the horizon nothing changes (tanh is odd: applied there it would
        /// lift a -18 deg sun to -17.4 and move the own sky's night blend, the stars, Darkness and the dark flag by minutes).
        /// NoonElevation is softened the same way, so CultureAtmospheres.HourForSun's elevation / noon stays 1 at noon (the hybrid
        /// lane, 11-13: an uncompressed noon would read 0.74 and pick the preset's late morning).
        /// </summary>
        private static void Cap(ref Sky s, float a)
        {
            if (s.NoonElevation > 0f) s.NoonElevation = a * (float)Math.Tanh(s.NoonElevation / a);
            if (s.SunElevation <= 0f) return;
            float e = a * (float)Math.Tanh(s.SunElevation / a);
            if (Math.Abs(e - s.SunElevation) < 1e-3f) return;
            float b = s.SunBearing * Deg, c = MathF.Cos(e * Deg);
            s.Sun = new Vec3(MathF.Sin(b) * c, MathF.Cos(b) * c, MathF.Sin(e * Deg));
            s.SunElevation = e;
        }

        /// <summary>Tests (the pair harness): the sun toward this world direction instead of the clock's, so a world shot
        /// is lit as native's shot of the same spot was; the hour still picks the side of noon and the light-curve hour.
        /// Null = the clock's sun.</summary>
        public static Vec3? ForcedSun;

        private static void Force(ref Sky s, Vec3 sun)
        {
            sun = sun.NormalizedCopy();
            s.Sun = sun;
            s.SunElevation = MathF.Asin(MathF.Clamp(sun.z, -1f, 1f)) / Deg;
            s.SunBearing = Mod(MathF.Atan2(sun.x, sun.y) / Deg, 360f);
            s.NoonElevation = float.NaN;
            s.LightHour = LightLevelHour(s.SunElevation, s.Hour, Latitude, s.Declination);
            s.Darkness = SmoothStep(-2f, -12f, s.SunElevation);
            s.Dark = s.SunElevation < -6f;
        }

        /// <summary>Tests: a fixed point of the year (0..4) instead of the campaign's (-1 = follow the campaign).</summary>
        public static float ForcedYearProgress = -1f;
        /// <summary>Tests: added to the moon phase (0..1).</summary>
        public static float ForcedMoonPhaseShift;

        /// <summary>The sky for an hour, a point of the year (0..4), a moon phase (0..1) and a latitude.</summary>
        public static Sky At(float hour, float yearProgress, float moonPhase, float latitude)
        {
            var s = new Sky { Hour = hour, YearProgress = Mod(yearProgress, 4f) };
            s.Season = (int)s.YearProgress % 4;
            float phi = latitude * Deg;
            // Equinox at mid-spring (0.5) and mid-autumn (2.5), summer solstice at 1.5, winter solstice at 3.5.
            float lambda = 2f * MathF.PI * (s.YearProgress - 0.5f) / 4f;
            s.Declination = Obliquity * MathF.Sin(lambda);
            float h = 15f * (hour - 12f) * Deg;
            s.Sun = Direction(phi, s.Declination * Deg, h);
            s.SunElevation = MathF.Asin(MathF.Clamp(s.Sun.z, -1f, 1f)) / Deg;
            s.SunBearing = Mod(MathF.Atan2(s.Sun.x, s.Sun.y) / Deg, 360f);
            s.NoonElevation = 90f - Math.Abs(latitude - s.Declination);
            // The moon: it transits later as the phase grows (full at midnight), its declination is the sun's
            // ecliptic point a phase ahead.
            s.MoonPhase = Mod(moonPhase, 1f);
            float hm = h - s.MoonPhase * 2f * MathF.PI;
            float dm = Obliquity * MathF.Sin(lambda + s.MoonPhase * 2f * MathF.PI) * Deg;
            s.Moon = Direction(phi, dm, hm);
            s.MoonElevation = MathF.Asin(MathF.Clamp(s.Moon.z, -1f, 1f)) / Deg;
            s.MoonIllumination = (1f - MathF.Cos(s.MoonPhase * 2f * MathF.PI)) * 0.5f;
            s.LightHour = LightLevelHour(s.SunElevation, hour, latitude, s.Declination);
            s.Darkness = SmoothStep(-2f, -12f, s.SunElevation);
            s.Dark = s.SunElevation < -6f;
            return s;
        }

        /// <summary>Unit vector toward a body at declination dec and hour angle ha, seen from latitude phi (radians):
        /// (east, north, up).</summary>
        public static Vec3 Direction(float phi, float dec, float ha)
        {
            float u = MathF.Sin(phi) * MathF.Sin(dec) + MathF.Cos(phi) * MathF.Cos(dec) * MathF.Cos(ha);
            float e = -MathF.Cos(dec) * MathF.Sin(ha);
            float n = MathF.Cos(phi) * MathF.Sin(dec) - MathF.Sin(phi) * MathF.Cos(dec) * MathF.Cos(ha);
            return new Vec3(e, n, u);
        }

        /// <summary>
        /// The hour of Native's campaign_map curves our sun stands at (DAYNIGHT_SEASONS 2.5). Those curves are an equinox
        /// sun at 55 N: altitude 0 at 02:00 along its arc, 90 at 12:00 and 0 at 22:00, so their day is the 2..22 h band
        /// and twilight and night (-18..0 degrees) are the 22..24 h (evening) and 0..2 h (morning) bands.
        /// - By day: the share of the half-day gone since sunrise (or left until sunset), linear onto 2..12 (12..22). The
        ///   curves change at an even pace through the day, sunrise and sunset stay on the real sun (dawn at 04:13 in
        ///   summer, 07:46 in winter), noon is the curves' noon.
        /// - Twilight and night: by the sun's depth, -18..0 degrees onto the bands.
        /// (Until 2026-10-16 the day matched the curves' sun elevation, asin(sin e / cos 55): that inverse is near
        /// vertical at the curves' 35-degree top, so a summer afternoon sat at noon and then ran 4x too fast -- 13.9 to
        /// 16.2 curve hours in 0.6 real ones, the "unnatural" sky of the first free play.)
        /// </summary>
        public static float LightLevelHour(float elevation, float hour, float latitude, float declination)
        {
            bool morning = Mod(hour, 24f) < 12f;
            if (elevation >= 0f)
            {
                float halfDay = HalfDayHours(latitude, declination);
                if (halfDay <= 0.01f) return 12f;
                float h = Mod(hour, 24f);
                float f = MathF.Clamp(morning ? (h - (12f - halfDay)) / halfDay : (12f + halfDay - h) / halfDay, 0f, 1f);
                return morning ? 2f + 10f * f : 22f - 10f * f;
            }
            float t = MathF.Clamp(-elevation / 18f, 0f, 1f);
            return morning ? 2f - 2f * t : Mod(22f + 2f * t, 24f);
        }

        /// <summary>Hours from sunrise to noon (the sunrise hour angle / 15): 12 under a midnight sun, 0 in a polar night.</summary>
        public static float HalfDayHours(float latitude, float declination)
        {
            float c = -MathF.Tan(latitude * Deg) * MathF.Tan(declination * Deg);
            return MathF.Acos(MathF.Clamp(c, -1f, 1f)) / Deg / 15f;
        }

        /// <summary>
        /// The engine's sun fields for a direction toward the body (DAYNIGHT_SEASONS 2.3): the inverse of 0x14C000 with
        /// north 0, s = (sin alt sin ang cos rot + cos alt sin rot, -sin alt sin ang sin rot + cos alt cos rot, sin alt cos ang).
        /// rot is 90 or 270 (the curves' convention) so alt stays within 0..90; ang beyond +-90 puts the body below the
        /// horizon. Exact for every direction.
        /// </summary>
        public static void EngineSunFields(Vec3 s, out float altitude, out float angle, out float rotation)
        {
            if (s.x >= 0f)
            {
                rotation = 90f;
                altitude = MathF.Acos(MathF.Clamp(s.x, -1f, 1f)) / Deg;
                angle = MathF.Atan2(-s.y, s.z) / Deg;
            }
            else
            {
                rotation = 270f;
                altitude = MathF.Acos(MathF.Clamp(-s.x, -1f, 1f)) / Deg;
                angle = MathF.Atan2(s.y, s.z) / Deg;
            }
        }

        /// <summary>The engine formula forward (0x14C000), for tests: the vector toward the sun from the three fields.</summary>
        public static Vec3 FromEngineSunFields(float altitude, float angle, float rotation, float north = 0f)
        {
            float a = altitude * Deg, g = angle * Deg, t = (rotation + north) * Deg;
            return new Vec3(MathF.Sin(a) * MathF.Sin(g) * MathF.Cos(t) + MathF.Cos(a) * MathF.Sin(t),
                -MathF.Sin(a) * MathF.Sin(g) * MathF.Sin(t) + MathF.Cos(a) * MathF.Cos(t),
                MathF.Sin(a) * MathF.Cos(g));
        }

        /// <summary>A direction rounded to a grid of step degrees in elevation and bearing (shadow steadiness,
        /// DAYNIGHT_SEASONS 2.4): between steps the shadow cascades stay still.</summary>
        public static Vec3 Quantise(Vec3 s, float stepDegrees)
        {
            if (stepDegrees <= 0f) return s;
            float el = MathF.Asin(MathF.Clamp(s.z, -1f, 1f)) / Deg, br = MathF.Atan2(s.x, s.y) / Deg;
            el = MathF.Round(el / stepDegrees) * stepDegrees;
            br = MathF.Round(br / stepDegrees) * stepDegrees;
            float ce = MathF.Cos(el * Deg);
            return new Vec3(ce * MathF.Sin(br * Deg), ce * MathF.Cos(br * Deg), MathF.Sin(el * Deg));
        }

        /// <summary>Native's winter factor (snow cover): peaks at 0.75 in mid-winter (SplitLerp 0 -> 0.75 -> 0 over
        /// winter), 0 otherwise.</summary>
        public static float WinterFactor(float yearProgress)
        {
            float y = Mod(yearProgress, 4f);
            if (y < 3f) return 0f;
            float t = y - 3f;
            return 0.75f * (t < 0.5f ? t * 2f : (1f - t) * 2f);
        }

        /// <summary>Native's dryness: rises through summer to 1, stays 1 in autumn, falls through winter, 0 in spring.</summary>
        public static float Dryness(float yearProgress)
        {
            float y = Mod(yearProgress, 4f);
            if (y < 1f) return 0f;
            if (y < 2f) return y - 1f;
            if (y < 3f) return 1f;
            return 4f - y;
        }

        /// <summary>Native season index (+0x342C order: 0 summer, 1 autumn, 2 winter, 3 spring) for a managed season
        /// (0 spring, 1 summer, 2 autumn, 3 winter): the engine's table 0xB2E810 = {3, 0, 1, 2} (SeasonNumbers, unit-tested offline).</summary>
        public static int NativeSeason(int managed) => SeasonNumbers.NativeSeason(managed);

        public const float Deg = MathF.PI / 180f;

        private static float Mod(float a, float m) => ((a % m) + m) % m;

        private static float SmoothStep(float from, float to, float x)
        {
            float t = MathF.Clamp((x - from) / (to - from), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
