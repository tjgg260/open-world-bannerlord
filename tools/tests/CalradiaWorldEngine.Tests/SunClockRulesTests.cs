using System;
using System.IO;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D163 (vc15 playeye 20261202_120621: at 19:00 on Summer 1 the sun stood 2.2 degrees up, the countryside near dark):
    /// sun_clock_offset reads the campaign clock as civil time (Logic/SunClockRules). Ships 1 (pair 20261202_120621 / 190404); 0 is the old sun-time clock.</summary>
    public class SunClockRulesTests
    {
        private const double Deg = Math.PI / 180.0;

        /// <summary>WorldClock.At's sun height (degrees) at a sun hour, a point of the year and 46 N: the same formula, here.</summary>
        private static double Elevation(float solarHour, float year, double lat = 46.0)
        {
            double dec = 23.44 * Math.Sin(2.0 * Math.PI * (year - 0.5) / 4.0) * Deg, phi = lat * Deg, h = 15.0 * (solarHour - 12.0) * Deg;
            return Math.Asin(Math.Sin(phi) * Math.Sin(dec) + Math.Cos(phi) * Math.Cos(dec) * Math.Cos(h)) / Deg;
        }

        [Theory]
        [InlineData(1.5f, 1.33f)]    // midsummer: summer time
        [InlineData(3.5f, 0.33f)]    // midwinter
        [InlineData(0.5f, 0.83f)]    // the equinoxes
        [InlineData(2.5f, 0.83f)]
        [InlineData(float.NaN, 0.83f)]
        public void The_clock_runs_ahead_of_the_sun_by_the_season(float year, float offset) => Assert.Equal(offset, SunClockRules.Offset(year), 2);

        [Fact]
        public void The_offset_never_jumps()
        {
            float prev = SunClockRules.Offset(0f);
            for (int i = 1; i <= 4000; i++)
            {
                float o = SunClockRules.Offset(i / 1000f);
                Assert.True(Math.Abs(o - prev) < 0.002f);
                prev = o;
            }
        }

        [Fact]
        public void Off_the_clock_is_sun_time()
        {
            Assert.Equal(19f, SunClockRules.SolarHour(19f, 1.02f, false));
            Assert.Equal(19f, SunClockRules.ClockHour(19f, 1.02f, false));
        }

        [Fact]
        public void On_summer_1s_seven_pm_is_golden_hour_not_sunset()
        {
            // Off: 2.3 degrees, the sun setting (the defect). On: 12-16 degrees, golden hour, with sunset after 20:00 on the clock.
            Assert.InRange(Elevation(SunClockRules.SolarHour(19f, 1.02f, false), 1.02f), 1.5, 3.0);
            Assert.InRange(Elevation(SunClockRules.SolarHour(19f, 1.02f, true), 1.02f), 12.0, 16.0);
            Assert.InRange(Elevation(SunClockRules.SolarHour(20.3f, 1.02f, true), 1.02f), 0.0, 2.0);
            // Midwinter's 17:00 is dusk either way (the clock moves only 20 minutes in winter).
            Assert.True(Elevation(SunClockRules.SolarHour(17f, 3.5f, true), 3.5f) < 0.0);
        }

        [Theory]
        [InlineData(0.5f, 1.02f)]
        [InlineData(23.9f, 3.5f)]
        [InlineData(12f, 1.5f)]
        public void Sun_hour_and_clock_hour_are_inverse_and_wrap(float clock, float year)
        {
            float s = SunClockRules.SolarHour(clock, year, true);
            Assert.InRange(s, 0f, 24f);
            float back = SunClockRules.ClockHour(s, year, true) % 24f;
            Assert.Equal(clock, back < 0f ? back + 24f : back, 3);
        }

        [Fact]
        public void The_code_default_follows_the_profile_and_every_clock_to_sun_step_asks_the_rule()
        {
            string src = FindSrc();
            string clock = File.ReadAllText(Path.Combine(src, "Gameplay", "World", "WorldClock.cs"));
            Assert.Contains("float hour = Logic.SunClockRules.SolarHour(CampaignTicker.Hour, year, BattleSettings.SunClockOffset);", clock);
            string night = File.ReadAllText(Path.Combine(src, "Gameplay", "World", "CampaignNight.cs"));
            Assert.Contains("DawnHour = Logic.SunClockRules.ClockHour(12f - h0, year, BattleSettings.SunClockOffset);", night);
            Assert.Contains("DuskHour = Logic.SunClockRules.ClockHour(12f + h0, year, BattleSettings.SunClockOffset);", night);
            Assert.Contains("WorldClock.At(Logic.SunClockRules.SolarHour(hour, year, BattleSettings.SunClockOffset), year, 0f, WorldClock.Latitude).Dark", night);
            // Whichever way it ships (the profile's 0 or 1), the code's own default says the same.
            string profile = File.ReadAllText(Path.Combine(src, "..", "battle_settings.shipping.txt"));
            Match shipped = Regex.Match(profile, @"^sun_clock_offset=([01])\r?$", RegexOptions.Multiline);
            Assert.True(shipped.Success, "sun_clock_offset=0 or 1 in the shipping profile");
            string settings = File.ReadAllText(Path.Combine(src, "BattleSettings.cs"));
            Assert.Contains($"Int(\"sun_clock_offset\", {shipped.Groups[1].Value}) != 0", settings);
        }

        private static string FindSrc()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                if (File.Exists(Path.Combine(src, "BattleSettings.cs"))) return src;
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src");
        }
    }
}
