using System;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-95, the HUD compass (tools/design/COMPASS.md): the strip's bearing maths, the wander table of section 6.1 row by row (D12: it wavers, it
    /// never moves the player), the caps, the easing and the wander curve. Logic/CompassRules.cs, no game types.
    /// </summary>
    public class CompassRulesTests
    {
        // ---------------------------------------------------------------- the strip

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(90f, 90f)]
        [InlineData(180f, 180f)]
        [InlineData(-180f, 180f)]
        [InlineData(190f, -170f)]
        [InlineData(-190f, 170f)]
        [InlineData(360f, 0f)]
        [InlineData(725f, 5f)]
        [InlineData(-725f, -5f)]
        public void AnAngleIsBroughtIntoMinusToPlusOneEighty(float angle, float expected) => Assert.Equal(expected, CompassRules.Wrap180(angle), 3);

        [Theory]
        [InlineData(10f, 0f, 10f)]
        [InlineData(0f, 10f, -10f)]
        [InlineData(350f, 10f, -20f)]    // across north: 350 is 20 degrees left of 10
        [InlineData(10f, 350f, 20f)]
        [InlineData(180f, 0f, 180f)]
        [InlineData(0f, 180f, 180f)]
        public void AMarkStandsWhereItsBearingLiesFromTheHeadingAcrossNorth(float bearing, float heading, float offset) => Assert.Equal(offset, CompassRules.OffsetOf(bearing, heading), 3);

        [Fact]
        public void TheWindowIsOneHundredTwentyDegrees()
        {
            Assert.True(CompassRules.InWindow(60f));
            Assert.True(CompassRules.InWindow(-60f));
            Assert.False(CompassRules.InWindow(60.5f));
            Assert.Equal(60f, CompassRules.XOf(60f, 120f), 3);       // 120 px wide: a pixel a degree-half... 60 degrees = 60 px
            Assert.Equal(-210f, CompassRules.XOf(-60f, 420f), 3);    // 420 px: 3.5 px a degree
            Assert.Equal(0f, CompassRules.XOf(0f, 420f), 3);
        }

        [Fact]
        public void TheEndsFadeOverTheLastTwelvePercent()
        {
            Assert.Equal(1f, CompassRules.EdgeFade(0f), 4);
            Assert.Equal(1f, CompassRules.EdgeFade(52.8f), 3);
            Assert.Equal(0.5f, CompassRules.EdgeFade(56.4f), 3);
            Assert.Equal(0f, CompassRules.EdgeFade(60f), 4);
            Assert.Equal(0f, CompassRules.EdgeFade(-75f), 4);
            Assert.Equal(CompassRules.EdgeFade(40f), CompassRules.EdgeFade(-40f), 5);
        }

        [Theory]
        [InlineData(0f, 1f, 0f)]          // facing north
        [InlineData(1f, 0f, 90f)]         // east
        [InlineData(0f, -1f, 180f)]       // south
        [InlineData(-1f, 0f, -90f)]       // west
        [InlineData(1f, 1f, 45f)]
        public void TheHeadingIsClockwiseFromNorthOnPlusY(float x, float y, float degrees) => Assert.Equal(degrees, CompassRules.HeadingOf(x, y), 3);

        [Theory]
        [InlineData(0, 3)]
        [InlineData(45, 3)]
        [InlineData(90, 3)]
        [InlineData(315, 3)]
        [InlineData(15, 2)]
        [InlineData(30, 2)]
        [InlineData(5, 1)]
        [InlineData(10, 1)]
        [InlineData(7, 0)]
        [InlineData(-45, 3)]      // negative bearings wrap
        [InlineData(405, 3)]
        public void TheWindsAreLongTicksEveryFifteenMediumEveryFiveShort(int bearing, int kind) => Assert.Equal(kind, CompassRules.TickKind(bearing));

        // ---------------------------------------------------------------- D12: the table

        private static SkyReading Sky(float sun = 40f, bool open = true, float fog = 0f, bool forest = false, bool storm = false, bool dark = false, float moonEl = -10f, float moonLit = 0f) =>
            new SkyReading { SunElevation = sun, SkyOpen = open, Fog = fog, UnderForest = forest, Storm = storm, Dark = dark, MoonElevation = moonEl, MoonIllumination = moonLit };

        [Fact]
        public void AnOpenSunnySkyIsTwoDegrees() => Assert.Equal(2f, CompassRules.SkyAmplitude(Sky()));

        [Fact]
        public void ALowSunIsFourDegrees()
        {
            Assert.Equal(4f, CompassRules.SkyAmplitude(Sky(sun: 5f)));
            Assert.Equal(4f, CompassRules.SkyAmplitude(Sky(sun: 1f)));
            Assert.Equal(4f, CompassRules.SkyAmplitude(Sky(sun: -3f)));   // twilight, not yet dark
            Assert.Equal(2f, CompassRules.SkyAmplitude(Sky(sun: 5.1f)));
        }

        [Fact]
        public void CloudRainFogOrForestByDayIsEighteen()
        {
            Assert.Equal(18f, CompassRules.SkyAmplitude(Sky(open: false)));
            Assert.Equal(18f, CompassRules.SkyAmplitude(Sky(fog: 0.3f)));
            Assert.Equal(2f, CompassRules.SkyAmplitude(Sky(fog: 0.29f)));
            Assert.Equal(18f, CompassRules.SkyAmplitude(Sky(forest: true)));
        }

        [Fact]
        public void AStormByDayIsThirty() => Assert.Equal(30f, CompassRules.SkyAmplitude(Sky(open: false, storm: true)));

        [Fact]
        public void AClearNightIsEightUnderAMoonAndFiveByThePoleStar()
        {
            Assert.Equal(8f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, moonEl: 30f, moonLit: 0.6f)));
            Assert.Equal(5f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, moonEl: 30f, moonLit: 0.29f)));   // a thin moon is no light
            Assert.Equal(5f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, moonEl: 9f, moonLit: 0.9f)));     // a full moon too low
            Assert.Equal(5f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true)));
        }

        [Fact]
        public void ANightInCloudFogForestOrStormIsThirty()
        {
            Assert.Equal(30f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, open: false, moonEl: 30f, moonLit: 1f)));
            Assert.Equal(30f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, fog: 0.5f)));
            Assert.Equal(30f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, forest: true)));
            Assert.Equal(30f, CompassRules.SkyAmplitude(Sky(sun: -30f, dark: true, storm: true)));
        }

        [Theory]
        [InlineData(CompassMotion.Still, 2f)]
        [InlineData(CompassMotion.Walking, 6f)]
        [InlineData(CompassMotion.Fast, 10f)]
        public void TheNeedleIsTwoStillSixWalkingTenAtSpeed(CompassMotion m, float degrees) => Assert.Equal(degrees, CompassRules.ItemAmplitude(m));

        [Theory]
        [InlineData("trading_post", "nord", true)]
        [InlineData("trading_post", "aserai", true)]
        [InlineData("trading_post", "sturgia", true)]
        [InlineData("trading_post", "empire", false)]
        [InlineData("trading_post", "vlandia", false)]
        [InlineData("trading_post", null, false)]
        [InlineData("inn", "nord", false)]
        [InlineData("relay_post", "aserai", false)]
        public void TheNeedleIsSoldOnlyAtTradingPostsOfTheSeafaringCultures(string siteKind, string culture, bool sold) => Assert.Equal(sold, CompassRules.SellsNeedle(siteKind, culture));

        [Fact]
        public void TheNeedleCostsNineHundredDenars() => Assert.Equal(900, CompassRules.NeedlePrice);

        // ---------------------------------------------------------------- the caps and the settling

        [Fact]
        public void TheNeedleSteadiesABadSkyButNeverWorsensAGoodOne()
        {
            SkyReading storm = Sky(sun: -30f, dark: true, open: false);                           // 30
            Assert.Equal(10f, CompassRules.Amplitude(storm, true, CompassMotion.Fast, 0f, -1f, false));
            Assert.Equal(2f, CompassRules.Amplitude(storm, true, CompassMotion.Still, 0f, -1f, false));
            Assert.Equal(2f, CompassRules.Amplitude(Sky(), true, CompassMotion.Fast, 0f, -1f, false));   // sunny: the sky's own 2 beats the needle's 10
            Assert.Equal(30f, CompassRules.Amplitude(storm, false, CompassMotion.Still, 0f, -1f, false));
        }

        [Fact]
        public void AFixHoldsItAtThreeDegreesForThirtyMinutes()
        {
            SkyReading bad = Sky(open: false);   // 18
            Assert.Equal(3f, CompassRules.Amplitude(bad, false, CompassMotion.Fast, 0f, 0f, false));
            Assert.Equal(3f, CompassRules.Amplitude(bad, false, CompassMotion.Fast, 0f, 0.49f, false));
            Assert.Equal(18f, CompassRules.Amplitude(bad, false, CompassMotion.Fast, 0f, 0.5f, false));
            Assert.Equal(18f, CompassRules.Amplitude(bad, false, CompassMotion.Fast, 0f, -1f, false));   // no fix yet
            Assert.Equal(2f, CompassRules.Amplitude(Sky(), false, CompassMotion.Fast, 0f, 0.1f, false)); // a fix never worsens a good sky
        }

        [Fact]
        public void ARoadCapsItAtEight()
        {
            Assert.Equal(8f, CompassRules.Amplitude(Sky(open: false), false, CompassMotion.Fast, 0f, -1f, true));
            Assert.Equal(2f, CompassRules.Amplitude(Sky(), false, CompassMotion.Fast, 0f, -1f, true));
        }

        [Fact]
        public void StandingStillThreeSecondsHalvesTheSkysWander()
        {
            Assert.Equal(18f, CompassRules.Amplitude(Sky(open: false), false, CompassMotion.Still, 2.9f, -1f, false));
            Assert.Equal(9f, CompassRules.Amplitude(Sky(open: false), false, CompassMotion.Still, 3f, -1f, false));
        }

        [Theory]
        [InlineData(2f, CompassGrade.Crisp)]
        [InlineData(8f, CompassGrade.Crisp)]
        [InlineData(8.5f, CompassGrade.Crisp)]
        [InlineData(9f, CompassGrade.Pale)]
        [InlineData(18f, CompassGrade.Pale)]
        [InlineData(20f, CompassGrade.Pale)]
        [InlineData(30f, CompassGrade.Dotted)]
        public void TheStripIsInkedByTheSizeOfTheWander(float amplitude, CompassGrade grade) => Assert.Equal(grade, CompassRules.GradeOf(amplitude));

        // ---------------------------------------------------------------- the wander curve

        [Fact]
        public void TheAmplitudeEasesTowardItsTargetAndNeverPastIt()
        {
            float a = 2f;
            for (int i = 0; i < 60; i++)
            {
                float next = CompassRules.Approach(a, 30f, 0.1f);
                Assert.InRange(next, a, 30f);
                a = next;
            }
            Assert.InRange(a, 25f, 30f);   // six seconds at tau 3: about 86 % of the way
            Assert.Equal(7f, CompassRules.Approach(7f, 30f, 0f));
            Assert.InRange(CompassRules.Approach(30f, 2f, 1f), 2f, 30f);
        }

        [Fact]
        public void TheWanderIsBoundedByTheAmplitudeAndStable()
        {
            for (int day = 0; day < 30; day++)
                for (float t = 0f; t < 120f; t += 0.37f)
                {
                    float e = CompassRules.Wander(12f, t, day);
                    Assert.InRange(e, -12f, 12f);
                    Assert.Equal(e, CompassRules.Wander(12f, t, day));
                }
            Assert.Equal(0f, CompassRules.Wander(0f, 5f, 3));
            Assert.Equal(0f, CompassRules.Wander(-3f, 5f, 3));
        }

        [Fact]
        public void TheWanderActuallyWandersBothWaysAndDiffersByDay()
        {
            float min = 0f, max = 0f;
            for (float t = 0f; t < 120f; t += 0.5f)
            {
                float e = CompassRules.Wander(10f, t, 7);
                min = Math.Min(min, e);
                max = Math.Max(max, e);
            }
            Assert.True(min < -4f && max > 4f, $"range {min:F1} to {max:F1}");
            Assert.NotEqual(CompassRules.Wander(10f, 3f, 7), CompassRules.Wander(10f, 3f, 8));
        }
    }
}
