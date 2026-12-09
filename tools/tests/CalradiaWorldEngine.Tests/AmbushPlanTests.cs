using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// ambush_parties (R-59, LOOT_AND_AMBUSH.md section 2): which site a band takes against which quarry, and the spring test.
    /// AmbushPlan.Choose is the site choice (reach, lead, corridor, strength edge, time in cover); PassedWithin is the spring.
    /// Ported from the 11-14 console checks (tools/unittests/RuleTests/Program.cs at 9d16660c), same expectations.
    /// </summary>
    public class AmbushPlanTests
    {
        private static AmbushPlan.Quarry Q(float x, float y, float tx, float ty, float mph = 3000f, float strength = 10f) =>
            new AmbushPlan.Quarry { At = new Pt(x, y), To = new Pt(tx, ty), Mph = mph, Strength = strength };

        // A caravan walks east from 0,0 to 6000,0 at 3 km an hour. A bank 2,000 m along it, 20 m off the road.
        private static readonly List<AmbushPlan.Quarry> Caravan = new List<AmbushPlan.Quarry> { Q(0, 0, 6000, 0) };
        private static readonly List<Pt> Site2000 = new List<Pt> { new Pt(2000, 0) };
        private static readonly List<Pt> Cover2000 = new List<Pt> { new Pt(2000, 15) };
        private static readonly Pt Band = new Pt(2000, 1500);

        private static AmbushPlan.Choice? Choose(float mph, float strength, List<Pt> site, List<Pt> cover) =>
            AmbushPlan.Choose(Band, mph, strength, Caravan, site, cover);

        [Fact]
        public void AStrongBandNearTheWayTakesTheSiteAheadOfTheCaravan()
        {
            AmbushPlan.Choice? c = Choose(6000f, 30f, Site2000, Cover2000);
            Assert.True(c.HasValue);
            Assert.Equal(0, c.Value.Quarry);
            Assert.Equal(0, c.Value.Site);
            Assert.InRange(Math.Abs(c.Value.Hours - 1485f / 6000f), 0f, 1e-3f);   // its walk to cover
        }

        [Fact]
        public void TheBandMustOutmatchTheQuarryByTenPercent()
        {
            Assert.False(Choose(6000f, 10f, Site2000, Cover2000).HasValue);    // 10 against 10 x 1.1
            Assert.True(Choose(6000f, 11.5f, Site2000, Cover2000).HasValue);   // 15% stronger
        }

        [Fact]
        public void AQuarryOrSiteBeyondFourKilometresIsOutOfReach()
        {
            Assert.False(AmbushPlan.Choose(new Pt(2000, 5000), 6000f, 30f, Caravan, Site2000, Cover2000).HasValue);
        }

        [Fact]
        public void TheSiteMustLieAheadOfTheCaravanNotTooCloseNorAtTheGate()
        {
            Assert.False(Choose(6000f, 30f, new List<Pt> { new Pt(300, 0) }, new List<Pt> { new Pt(300, 15) }).HasValue);       // 300 m ahead: under the 400 m minimum lead
            Assert.False(Choose(6000f, 30f, new List<Pt> { new Pt(-500, 0) }, new List<Pt> { new Pt(-500, 15) }).HasValue);     // behind the caravan
            Assert.False(Choose(6000f, 30f, new List<Pt> { new Pt(5800, 0) }, new List<Pt> { new Pt(5800, 15) }).HasValue);     // the last 300 m, at the destination's gate
        }

        [Fact]
        public void TheSiteMustBeInsideTheTwoHundredFiftyMetreCorridor()
        {
            Assert.False(Choose(6000f, 30f, new List<Pt> { new Pt(2000, 400) }, new List<Pt> { new Pt(2000, 415) }).HasValue);
            Assert.True(Choose(6000f, 30f, new List<Pt> { new Pt(2000, 240) }, new List<Pt> { new Pt(2000, 255) }).HasValue);
        }

        [Fact]
        public void ABandThatCannotBeInCoverBeforeTheCaravanArrivesTakesNone()
        {
            // 1,485 m at 100 m an hour is 15 hours; the caravan is at the site in 0.67.
            Assert.False(Choose(100f, 30f, Site2000, Cover2000).HasValue);
        }

        [Fact]
        public void OfTwoSitesTheBandTakesTheOneItReachesFirst()
        {
            var two = new List<Pt> { new Pt(3000, 0), new Pt(1500, 0) };
            var twoCover = new List<Pt> { new Pt(3000, 15), new Pt(1500, 15) };
            AmbushPlan.Choice? c = AmbushPlan.Choose(new Pt(1500, 600), 6000f, 30f, Caravan, two, twoCover);
            Assert.True(c.HasValue);
            Assert.Equal(1, c.Value.Site);
        }

        [Fact]
        public void AStoppedQuarryNeverDividesByZero()
        {
            var stopped = new List<AmbushPlan.Quarry> { Q(0, 0, 6000, 0, 0f) };
            Assert.True(AmbushPlan.Choose(Band, 6000f, 30f, stopped, Site2000, Cover2000).HasValue);   // read as 0.5 an hour
        }

        [Fact]
        public void ABandMakesCoverOnlyIfItHasTheTimeBeforeARiderOnAWindingRoad()
        {
            // O6 run 20261116_155849: a band 365 m from cover at 1.61 m/s (227 s, plus 25) and a rider 1,927 m off in a straight line at 8 m/s (241 s; 277 s with the road's winding).
            Assert.True(AmbushPlan.CanMakeCover(365f, 1.61f, 1927f, 8f));
            Assert.False(AmbushPlan.CanMakeCover(365f, 1.61f, 1700f, 8f));    // 244 s: 8 s short
            Assert.False(AmbushPlan.CanMakeCover(365f, 0f, 1927f, 8f));       // a band that does not move never makes it
            Assert.False(AmbushPlan.CanMakeCover(365f, 1.61f, 1927f, 0f));
            Assert.False(AmbushPlan.CanMakeCover(0f, 1.6f, 100f, 8f));        // already in cover, but 25 s of cover need a rider more than 25 s away (14 s here)
            Assert.True(AmbushPlan.CanMakeCover(0f, 1.6f, 400f, 8f));         // 25 s < 400 x 1.15 / 8 = 57 s
        }

        [Fact]
        public void ALongStepCannotSkipTheSite()
        {
            Assert.True(AmbushPlan.PassedWithin(new Pt(1900, 0), new Pt(2100, 0), new Pt(2000, 15)) < AmbushPlan.SpringMetres);   // a 200 m step 15 m off the site springs it
            Assert.True(AmbushPlan.PassedWithin(new Pt(1000, 0), new Pt(1500, 0), new Pt(2000, 15)) > 400f);                       // a step that stops 500 m short does not
            Assert.True(AmbushPlan.PassedWithin(new Pt(2000, 100), new Pt(2000, 100), new Pt(2000, 15)) > 80f);                     // a quarry standing still is measured from where it stands
            Assert.True(AmbushPlan.PassedWithin(new Pt(0, 0), new Pt(100, 0), new Pt(5000, 0)) > 4000f);                            // a step does not extend past its ends
        }
    }
}
