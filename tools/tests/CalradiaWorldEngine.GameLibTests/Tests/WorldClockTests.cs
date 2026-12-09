using System;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Library;
using Xunit;

namespace CalradiaWorldEngine.GameLibTests
{
    /// <summary>
    /// WorldClock (compiled unchanged, with the game's TaleWorlds.Library): the sun and moon over Calradia. The shared "dark"
    /// flag every routine reads, the day's length through the year, the light-curve hour the native atmosphere is driven by,
    /// the engine's sun fields, and the season tables.
    /// </summary>
    [Collection("BattleSettings")]   // WorldClock.Latitude reads the settings
    public class WorldClockTests
    {
        private const float Lat = 46f;   // sun_latitude's default
        private const float Spring = 0.5f, Summer = 1.5f, Autumn = 2.5f, Winter = 3.5f;   // equinoxes and solstices

        private static WorldClock.Sky At(float hour, float year, float moon = 0f) => WorldClock.At(hour, year, moon, Lat);

        [Fact]
        public void The_default_latitude_is_46()
        {
            Assert.Equal(Lat, WorldClock.Latitude);
        }

        /// <summary>The design's numbers (WorldClock's summary): a summer day 15.6 h, a winter one 8.4 h, 12 h at the equinoxes.</summary>
        [Theory]
        [InlineData(23.44f, 15.6f)]
        [InlineData(-23.44f, 8.4f)]
        [InlineData(0f, 12f)]
        public void Day_length_through_the_year(float declination, float dayHours)
        {
            Assert.Equal(dayHours, 2f * WorldClock.HalfDayHours(Lat, declination), 1);
        }

        [Fact]
        public void Midnight_sun_and_polar_night()
        {
            Assert.Equal(12f, WorldClock.HalfDayHours(80f, 23.44f), 3);   // the sun never sets: a half day of 12 h
            Assert.Equal(0f, WorldClock.HalfDayHours(80f, -23.44f), 3);   // it never rises
        }

        [Theory]
        [InlineData(Summer, 23.44f)]
        [InlineData(Winter, -23.44f)]
        [InlineData(Spring, 0f)]
        [InlineData(Autumn, 0f)]
        public void The_solstices_and_equinoxes(float year, float declination)
        {
            Assert.Equal(declination, At(12f, year).Declination, 2);
        }

        [Theory]
        [InlineData(Summer)]
        [InlineData(Winter)]
        [InlineData(Spring)]
        public void Noon_is_due_south_at_the_noon_height(float year)
        {
            WorldClock.Sky s = At(12f, year);
            Assert.Equal(180f, s.SunBearing, 2);
            Assert.True(Math.Abs(s.NoonElevation - s.SunElevation) < 1e-3f, $"noon {s.SunElevation:R} vs noon height {s.NoonElevation:R}");
            Assert.True(Math.Abs(90f - Math.Abs(Lat - s.Declination) - s.NoonElevation) < 1e-4f);
        }

        [Fact]
        public void The_summer_sun_rises_north_of_east_the_winter_sun_south()
        {
            float rise = 12f - WorldClock.HalfDayHours(Lat, 23.44f);
            WorldClock.Sky summer = At(rise, Summer);
            Assert.Equal(0f, summer.SunElevation, 1);
            Assert.True(summer.SunBearing < 90f, $"summer sunrise at bearing {summer.SunBearing}");
            float winterRise = 12f - WorldClock.HalfDayHours(Lat, -23.44f);
            WorldClock.Sky winter = At(winterRise, Winter);
            Assert.True(winter.SunBearing > 90f && winter.SunBearing < 180f, $"winter sunrise at bearing {winter.SunBearing}");
        }

        /// <summary>The shared dark flag is the sun below civil twilight (-6 degrees); darkness runs 0 by day to 1 below -12.</summary>
        [Fact]
        public void Dark_is_below_civil_twilight()
        {
            for (float hour = 0f; hour < 24f; hour += 0.05f)
                foreach (float year in new[] { Spring, Summer, Autumn, Winter })
                {
                    WorldClock.Sky s = At(hour, year);
                    Assert.Equal(s.SunElevation < -6f, s.Dark);
                    Assert.InRange(s.Darkness, 0f, 1f);
                    if (s.SunElevation >= -2f) Assert.Equal(0f, s.Darkness);
                    if (s.SunElevation <= -12f) Assert.Equal(1f, s.Darkness);
                }
            Assert.True(At(0f, Winter).Dark);
            Assert.False(At(12f, Winter).Dark);
            Assert.False(At(20f, Summer).Dark);   // a summer evening at 46 N: still light at 20:00 (-1.9 degrees)
            Assert.True(At(21f, Summer).Dark);    // and dark by 21:00 (-9.5)
        }

        [Fact]
        public void The_sun_is_a_unit_vector_and_elevation_matches_it()
        {
            for (float hour = 0f; hour < 24f; hour += 0.25f)
                for (float year = 0f; year < 4f; year += 0.1f)
                {
                    WorldClock.Sky s = At(hour, year);
                    // a tolerance, not Assert.Equal(a, b, digits): that rounds both to the digits first, so 12.344999 and
                    // 12.345001 "differ" (the 00:35 slot failed on exactly that; the clock was right to 1e-5 degrees)
                    Assert.True(Math.Abs(s.Sun.Length - 1f) < 1e-4f, $"hour {hour}, year {year}: |sun| = {s.Sun.Length:R}");
                    double el = Math.Asin(Math.Max(-1.0, Math.Min(1.0, s.Sun.z))) * 180.0 / Math.PI;
                    Assert.True(Math.Abs(el - s.SunElevation) < 1e-3, $"hour {hour}, year {year}: elevation {s.SunElevation:R} vs asin(z) {el:R}");
                    Assert.InRange(s.SunBearing, 0f, 360f);
                }
        }

        /// <summary>The light-curve hour: sunrise at 2, noon at 12, sunset at 22; the night's -18..0 degrees on 22..24 and 0..2;
        /// always in 0..24, and through a day it only ever moves forward (no jump back but at midnight).</summary>
        [Fact]
        public void The_light_curve_hour()
        {
            foreach (float year in new[] { Spring, Summer, Winter })
            {
                WorldClock.Sky noon = At(12f, year);
                Assert.Equal(12f, noon.LightHour, 2);
                float half = WorldClock.HalfDayHours(Lat, noon.Declination);
                Assert.Equal(2f, WorldClock.LightLevelHour(0f, 12f - half, Lat, noon.Declination), 2);
                Assert.Equal(22f, WorldClock.LightLevelHour(0f, 12f + half, Lat, noon.Declination), 2);
                float last = -1f;
                for (float hour = 0.01f; hour < 24f; hour += 0.01f)
                {
                    float h = At(hour, year).LightHour;
                    Assert.InRange(h, 0f, 24f);
                    if (last >= 0f && !(last > 23f && h < 1f)) Assert.True(h >= last - 1e-3f, $"year {year}, {hour:F2} h: light hour {h} after {last}");
                    last = h;
                }
            }
            Assert.Equal(0f, WorldClock.LightLevelHour(-18f, 1f, Lat, 0f), 3);    // deep night, morning side
            Assert.Equal(0f, WorldClock.LightLevelHour(-30f, 23f, Lat, 0f), 3);   // deep night, evening side: 24 wraps to 0
            Assert.Equal(1f, WorldClock.LightLevelHour(-9f, 4f, Lat, 0f), 3);
        }

        [Fact]
        public void The_moon_phase_and_light()
        {
            Assert.Equal(0f, At(0f, Spring, 0f).MoonIllumination, 4);     // new
            Assert.Equal(1f, At(0f, Spring, 0.5f).MoonIllumination, 4);   // full
            Assert.Equal(0.5f, At(0f, Spring, 0.25f).MoonIllumination, 3);
            Assert.Equal(0.25f, At(0f, Spring, 1.25f).MoonPhase, 4);      // wraps
            Assert.Equal(0.75f, At(0f, Spring, -0.25f).MoonPhase, 4);
        }

        [Theory]
        [InlineData(0.2f, 0)]
        [InlineData(1.99f, 1)]
        [InlineData(3.5f, 3)]
        [InlineData(4.5f, 0)]    // the year wraps
        [InlineData(-0.5f, 3)]
        public void The_managed_season(float year, int season)
        {
            Assert.Equal(season, At(12f, year).Season);
        }

        [Theory]
        [InlineData(0, 3)]    // spring -> native 3
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(3, 2)]
        [InlineData(4, 3)]
        [InlineData(-1, 2)]   // negative wraps
        public void Native_season_order(int managed, int native)
        {
            Assert.Equal(native, WorldClock.NativeSeason(managed));
        }

        [Theory]
        [InlineData(2.9f, 0f)]
        [InlineData(3.25f, 0.375f)]
        [InlineData(3.5f, 0.75f)]     // mid-winter's peak
        [InlineData(3.75f, 0.375f)]
        [InlineData(-0.5f, 0.75f)]    // wraps
        public void Winter_factor(float year, float want)
        {
            Assert.Equal(want, WorldClock.WinterFactor(year), 4);
        }

        [Theory]
        [InlineData(0.5f, 0f)]
        [InlineData(1.5f, 0.5f)]
        [InlineData(2.5f, 1f)]
        [InlineData(3.5f, 0.5f)]
        [InlineData(4.5f, 0f)]
        public void Dryness(float year, float want)
        {
            Assert.Equal(want, WorldClock.Dryness(year), 4);
        }

        /// <summary>"Exact for every direction": the engine's three sun fields and its own formula forward give the direction back,
        /// with the altitude in 0..90 and the rotation 90 or 270 (the curves' convention).</summary>
        [Fact]
        public void Engine_sun_fields_round_trip()
        {
            var rng = new Random(8);
            for (int i = 0; i < 20_000; i++)
            {
                var v = new Vec3((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1));
                if (v.Length < 0.05f) continue;
                v = v.NormalizedCopy();
                WorldClock.EngineSunFields(v, out float alt, out float ang, out float rot);
                Assert.InRange(alt, 0f, 90f);
                Assert.True(rot == 90f || rot == 270f);
                Vec3 back = WorldClock.FromEngineSunFields(alt, ang, rot);
                Assert.True((back - v).Length < 2e-3f, $"{v} -> ({alt}, {ang}, {rot}) -> {back}");
            }
        }

        [Fact]
        public void Quantise_steps_the_sun()
        {
            WorldClock.Sky s = At(10.3f, Summer);
            Assert.Equal(s.Sun, WorldClock.Quantise(s.Sun, 0f));   // step 0: as it is
            Vec3 q = WorldClock.Quantise(s.Sun, 2f);
            double el = Math.Asin(q.z) * 180.0 / Math.PI, br = Math.Atan2(q.x, q.y) * 180.0 / Math.PI;
            Assert.Equal(0.0, Math.IEEERemainder(el, 2.0), 2);
            Assert.Equal(0.0, Math.IEEERemainder(br, 2.0), 2);
            Assert.True(Math.Abs(el - s.SunElevation) <= 1.01, $"{el} vs {s.SunElevation}");
            Assert.Equal(1f, q.Length, 4);
        }
    }
}
