using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// sun_clock_offset (0, D163, S2 12-02): the campaign clock read as a town's civil time, not sun time. WorldClock ran on sun
    /// time at 46 N, so on Summer 1 the sun set at 19:14 and 19:00 was sunset itself (vc15 playeye 20261202_120621: "sun elev 2.2"
    /// at 19 h, the countryside near dark; native's own sun sweeps 2:00-22:00, 27 degrees up at 19:00). A real town at 46 N keeps
    /// Central European time: sun time + 0.3 h in winter, + 1.3 h under summer time. Here the offset runs smoothly between the two
    /// with the season (0.83 + 0.5 sin, the declination's phase), so there is no one-hour jump at a summer-time change: Summer 1's
    /// sunset 20:26 and 19:00 at 14 degrees, midsummer's 21:07, the equinox 18:50, midwinter 16:33. Everything that meets the sun
    /// takes the sun hour from here (WorldClock.Now, CampaignNight's day window and IsDay), so the gameplay night moves with the light.
    /// No game types (SunClockRulesTests).
    /// </summary>
    public static class SunClockRules
    {
        public const float Mean = 0.83f, Swing = 0.5f;

        /// <summary>Hours the clock runs ahead of the sun at this point of the year (0..4; 1.5 midsummer, 3.5 midwinter).</summary>
        public static float Offset(float yearProgress)
        {
            if (float.IsNaN(yearProgress) || float.IsInfinity(yearProgress)) return Mean;
            return Mean + Swing * (float)Math.Sin(2.0 * Math.PI * (yearProgress - 0.5) / 4.0);
        }

        /// <summary>The sun's hour (12 = local noon) for a clock hour; on = sun_clock_offset. 0..24.</summary>
        public static float SolarHour(float clockHour, float yearProgress, bool on)
        {
            float h = on ? clockHour - Offset(yearProgress) : clockHour;
            h %= 24f;
            return h < 0f ? h + 24f : h;
        }

        /// <summary>The clock hour for a sun hour (the inverse): dawn and dusk on the campaign clock. Not wrapped.</summary>
        public static float ClockHour(float solarHour, float yearProgress, bool on) => on ? solarHour + Offset(yearProgress) : solarHour;
    }
}
