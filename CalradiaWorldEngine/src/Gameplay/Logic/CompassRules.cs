using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>How the strip is inked: crisp, pale (a hazy sky), dotted (a hidden one).</summary>
    public enum CompassGrade { Crisp, Pale, Dotted }

    /// <summary>How fast the player is going (the needle's jitter; the wander of the sky grade is the same either way).</summary>
    public enum CompassMotion { Still, Walking, Fast }

    /// <summary>What the player can steer by, read from the game once a second by Compass/CompassView (no game types here).</summary>
    public struct SkyReading
    {
        /// <summary>The sun's height in degrees (negative below the horizon).</summary>
        public float SunElevation;
        /// <summary>The weather there is clear (no rain, snow, storm, overcast): the sun or the stars can be seen.</summary>
        public bool SkyOpen;
        /// <summary>The fog at the player, 0 to 1 (WeatherEffects.FogAtPlayer).</summary>
        public float Fog;
        /// <summary>The player stands in forest (the canopy hides the sky).</summary>
        public bool UnderForest;
        /// <summary>A storm or a blizzard.</summary>
        public bool Storm;
        /// <summary>The sun is below civil twilight (WorldClock.Dark).</summary>
        public bool Dark;
        public float MoonElevation, MoonIllumination;
    }

    /// <summary>
    /// R-95, the HUD compass (tools/design/COMPASS.md): the plain-number rules, with no game types so the xUnit project compiles them
    /// (tools/tests/CalradiaWorldEngine.Tests/CompassRulesTests.cs). The bearing maths for the strip, how far the compass may be wrong under a
    /// given sky (D12: it wavers, it never moves the player), the caps a fix and a road give, and a wander curve that is a pure function of
    /// the time and the day (no random numbers: the same minute is the same error on every machine).
    /// </summary>
    public static class CompassRules
    {
        // ---------------------------------------------------------------- the strip

        /// <summary>The strip shows this many degrees (half each side of where the camera faces).</summary>
        public const float WindowDeg = 120f;

        /// <summary>Marks fade over the last 12 % of each end.</summary>
        public const float FadeFraction = 0.12f;

        /// <summary>An angle in degrees brought into -180 to 180.</summary>
        public static float Wrap180(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            else if (a <= -180f) a += 360f;
            return a;
        }

        /// <summary>Degrees to the right of the centre at which a mark of this bearing stands, the camera facing <paramref name="heading"/>.</summary>
        public static float OffsetOf(float bearing, float heading) => Wrap180(bearing - heading);

        public static bool InWindow(float offsetDeg) => Math.Abs(offsetDeg) <= WindowDeg * 0.5f;

        /// <summary>1 in the middle, fading to 0 at the ends of the window.</summary>
        public static float EdgeFade(float offsetDeg)
        {
            float half = WindowDeg * 0.5f;
            float a = Math.Abs(offsetDeg);
            if (a >= half) return 0f;
            float start = half * (1f - FadeFraction);
            return a <= start ? 1f : (half - a) / (half - start);
        }

        /// <summary>Pixels from the strip's centre to a mark at this offset, the strip <paramref name="width"/> pixels wide for <see cref="WindowDeg"/>.</summary>
        public static float XOf(float offsetDeg, float width) => offsetDeg * (width / WindowDeg);

        /// <summary>The camera's heading in degrees clockwise from north (+y) from its forward vector (x east, y north).</summary>
        public static float HeadingOf(float forwardX, float forwardY) => (float)(Math.Atan2(forwardX, forwardY) * 180.0 / Math.PI);

        /// <summary>The mark size of a tick at this bearing: 3 the eight winds (45 degrees), 2 every 15, 1 every 5, 0 none.</summary>
        public static int TickKind(int bearing)
        {
            int b = ((bearing % 360) + 360) % 360;
            if (b % 45 == 0) return 3;
            if (b % 15 == 0) return 2;
            return b % 5 == 0 ? 1 : 0;
        }

        // ---------------------------------------------------------------- D12: how far it can be wrong

        public const float FixCapDegrees = 3f, FixCapHours = 0.5f, RoadCapDegrees = 8f, SettleSeconds = 3f, SettledFactor = 0.5f;

        /// <summary>The most the sky lets the compass be wrong, in degrees: 2 in an open sunny sky, 4 at a low sun, 8 under a moon, 5 by the pole star, 18 under cloud,
        /// rain, fog (0.3 or more) or deep forest by day, 30 in a storm or at night in cloud, fog or forest.</summary>
        public static float SkyAmplitude(SkyReading s)
        {
            bool hidden = !s.SkyOpen || s.Fog >= 0.3f || s.UnderForest;
            if (!s.Dark)
            {
                if (s.Storm) return 30f;
                if (hidden) return 18f;
                return s.SunElevation > 5f ? 2f : 4f;
            }
            if (hidden || s.Storm) return 30f;
            return s.MoonIllumination >= 0.3f && s.MoonElevation > 10f ? 8f : 5f;
        }

        /// <summary>The needle in a bowl costs this many denars and is sold only at trading posts of the seafaring cultures (COMPASS.md 4).</summary>
        public const int NeedlePrice = 900;

        public static bool SellsNeedle(string siteKind, string ownerCultureId) =>
            siteKind == "trading_post" && (ownerCultureId == "nord" || ownerCultureId == "aserai" || ownerCultureId == "sturgia");

        /// <summary>The needle's own wander: 2 degrees still, 6 walking, 10 cantering or galloping, in any weather and at night.</summary>
        public static float ItemAmplitude(CompassMotion m) => m == CompassMotion.Still ? 2f : m == CompassMotion.Walking ? 6f : 10f;

        /// <summary>
        /// The amplitude of the wander now: the smaller of the sky's, the needle's (when carried), the cap 30 game minutes after a fix (a settlement, a read
        /// signpost: <paramref name="hoursSinceFix"/> negative = none yet) and the cap on a road. Standing still for <see cref="SettleSeconds"/> halves
        /// the sky's wander (the needle's own table already has its still value).
        /// </summary>
        public static float Amplitude(SkyReading sky, bool hasItem, CompassMotion motion, float stillSeconds, float hoursSinceFix, bool onRoad)
        {
            float a = SkyAmplitude(sky);
            if (stillSeconds >= SettleSeconds) a *= SettledFactor;
            if (hasItem) a = Math.Min(a, ItemAmplitude(motion));
            if (hoursSinceFix >= 0f && hoursSinceFix < FixCapHours) a = Math.Min(a, FixCapDegrees);
            if (onRoad) a = Math.Min(a, RoadCapDegrees);
            return a;
        }

        /// <summary>How the strip is inked for a wander of this size.</summary>
        public static CompassGrade GradeOf(float amplitudeDegrees) => amplitudeDegrees <= 8.5f ? CompassGrade.Crisp : amplitudeDegrees <= 20f ? CompassGrade.Pale : CompassGrade.Dotted;

        /// <summary>The amplitude eases toward its target over about <paramref name="tau"/> seconds, so a cloud does not snap the compass.</summary>
        public static float Approach(float current, float target, float dt, float tau = 3f)
        {
            if (dt <= 0f) return current;
            float k = 1f - (float)Math.Exp(-dt / tau);
            return current + (target - current) * k;
        }

        /// <summary>
        /// The error in degrees at time <paramref name="tSeconds"/> on campaign day <paramref name="day"/>: amplitude x (0.6 sin(2 pi t / 11 + p1) + 0.4 sin(2 pi t / 4.7 + p2)),
        /// with the phases from the day. Never beyond the amplitude; the same inputs give the same error.
        /// </summary>
        public static float Wander(float amplitude, float tSeconds, int day)
        {
            if (amplitude <= 0f) return 0f;
            double p1 = ((day * 0.6180339887) % 1.0) * 2.0 * Math.PI;
            double p2 = ((day * 0.4142135623) % 1.0) * 2.0 * Math.PI;
            double w = 0.6 * Math.Sin(2.0 * Math.PI * tSeconds / 11.0 + p1) + 0.4 * Math.Sin(2.0 * Math.PI * tSeconds / 4.7 + p2);
            return amplitude * (float)w;
        }
    }
}
