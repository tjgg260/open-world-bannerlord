using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-88 roadside inns (tools/design/ROADSIDE_INNS.md): the plain-number rules in Logic/InnRules.cs. The meal's price, the telling's
    /// geometry and words (the same numbers InnTelling used inline before the move: 75 degrees of his look, 40 m + the site's radius, a side
    /// named past a 0.35 turn, paces to 10), and the travellers' stop (who, when, for how long, how many, the stable roll).
    /// </summary>
    public class InnRulesTests
    {
        // ---------------------------------------------------------------- the meal

        [Theory]
        [InlineData(0, 4)]
        [InlineData(2, 4)]
        [InlineData(3, 5)]
        [InlineData(29, 13)]
        [InlineData(30, 14)]
        [InlineData(-5, 4)]
        public void AMealCostsFourAndADenarForEveryThreeMen(int men, int cost) => Assert.Equal(cost, InnRules.MealCost(men));

        [Fact]
        public void TheMealGivesOneMoraleAndThirtyPointsOfFatigue()
        {
            Assert.Equal(1f, InnRules.MealMorale);
            Assert.Equal(30f, InnRules.MealRest);
        }

        // ---------------------------------------------------------------- the telling

        /// <summary>A rider at the origin looking east (+x); the site at the given distance and angle left of the look (degrees, counter-clockwise).</summary>
        private static InnRules.Telling Site(float metres, float degLeft, float radius = 10f, float lookX = 1f, float lookY = 0f)
        {
            double a = degLeft * Math.PI / 180.0;
            return InnRules.Tell(0f, 0f, lookX, lookY, metres * (float)Math.Cos(a), metres * (float)Math.Sin(a), radius);
        }

        [Fact]
        public void ASiteStraightAheadIsToldAhead()
        {
            InnRules.Telling t = Site(100f, 0f);
            Assert.Equal(InnRules.Sight.Told, t.Result);
            Assert.Equal("ahead", t.Side);
            Assert.Equal(100f, t.Paces);
            Assert.InRange(t.Metres, 99.9f, 100.1f);
        }

        [Theory]
        [InlineData(74f, InnRules.Sight.Told)]      // cos 74 = 0.276, over the 0.26 line
        [InlineData(76f, InnRules.Sight.OffLook)]   // cos 76 = 0.242, under it
        [InlineData(-74f, InnRules.Sight.Told)]
        [InlineData(-76f, InnRules.Sight.OffLook)]
        [InlineData(180f, InnRules.Sight.OffLook)]  // behind him
        public void ASiteIsToldWithinSeventyFiveDegreesOfTheLook(float degrees, InnRules.Sight expected) => Assert.Equal(expected, Site(120f, degrees).Result);

        [Fact]
        public void ASiteNearerThanFortyMetresPlusItsRadiusIsAtHand()
        {
            Assert.Equal(InnRules.Sight.TooNear, Site(49f, 0f, 10f).Result);    // 40 + 10 = 50
            Assert.Equal(InnRules.Sight.Told, Site(51f, 0f, 10f).Result);
            Assert.Equal(InnRules.Sight.TooNear, Site(30f, 90f, 0f).Result);    // (nearer wins over off his look: he is at it already)
            Assert.Equal(InnRules.Sight.Told, Site(61f, 0f, 20f).Result);       // a wider site is "at hand" from farther: 40 + 20 = 60
            Assert.Equal(InnRules.Sight.TooNear, Site(59f, 0f, 20f).Result);
        }

        [Fact]
        public void ANoLookIsNeverToldAnything()
        {
            Assert.Equal(InnRules.Sight.NoLook, InnRules.Tell(0f, 0f, 0f, 0f, 100f, 0f, 10f).Result);
            Assert.Equal(InnRules.Sight.NoLook, InnRules.Tell(0f, 0f, 0.001f, 0f, 100f, 0f, 10f).Result);   // under the 0.0001 square: no look
        }

        [Fact]
        public void TheLookIsNormalisedWhateverItsLength()
        {
            foreach (float length in new[] { 5f, 0.5f, 0.02f })
            {
                InnRules.Telling t = Site(100f, 30f, 10f, length, 0f);
                Assert.Equal(InnRules.Sight.Told, t.Result);
                Assert.Equal("off to your left", t.Side);   // sin 30 = 0.5
            }
        }

        [Theory]
        [InlineData(0f, "ahead")]
        [InlineData(20f, "ahead")]                // sin 20 = 0.342, under the 0.35 turn
        [InlineData(21f, "off to your left")]     // sin 21 = 0.358
        [InlineData(60f, "off to your left")]
        [InlineData(-20f, "ahead")]
        [InlineData(-21f, "off to your right")]
        [InlineData(-60f, "off to your right")]
        public void ASideIsNamedOnceTheTurnPassesAThirdOfTheLook(float degLeft, string side) => Assert.Equal(side, Site(100f, degLeft).Side);

        [Fact]
        public void LeftIsLeftWhateverWayHeFaces()
        {
            // facing north (+y), a site to the west (-x) is on his left; facing south it is on his right.
            Assert.Equal("off to your left", InnRules.Tell(0f, 0f, 0f, 1f, -100f, 50f, 10f).Side);
            Assert.Equal("off to your right", InnRules.Tell(0f, 0f, 0f, -1f, -100f, -50f, 10f).Side);
        }

        [Theory]
        [InlineData(104f, 100f)]
        [InlineData(106f, 110f)]
        [InlineData(105f, 100f)]   // half rounds to even (Math.Round's default), as the game code always did
        [InlineData(115f, 120f)]
        [InlineData(249f, 250f)]
        public void PacesAreMetresRoundedToTen(float metres, float paces) => Assert.Equal(paces, Site(metres, 0f).Paces);

        [Fact]
        public void TheWordsNameTheKindTheSideThePacesAndTheOwner()
        {
            string inn = InnRules.Words("inn", "ahead", 100f, "Sargot");
            Assert.StartsWith("An inn ahead, some 100 paces away", inn);
            Assert.EndsWith("on the road to Sargot.", inn);
            Assert.StartsWith("A relay post off to your left, some 70 paces away.", InnRules.Words("relay_post", "off to your left", 70f, "Sargot"));
            Assert.Contains("goods from Sargot's market", InnRules.Words("trading_post", "off to your right", 120f, "Sargot"));
            Assert.StartsWith("A trading post", InnRules.Words("anything else", "ahead", 10f, "x"));
        }

        // ---------------------------------------------------------------- travellers

        private static InnRules.Stay Stops(float hour, int roll, bool caravanOrLord = true, int men = 20, bool hostile = false, bool army = false,
                                           int atInn = 0, int sleeping = 0, int world = 0) =>
            InnRules.Traveller(caravanOrLord, men, hostile, army, hour, atInn, sleeping, world, roll);

        [Fact]
        public void ByDayOnePartyInFourStopsForAnHour()
        {
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 0));
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 24));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 25));
            Assert.Equal(InnRules.Stay.Rest, Stops(6f, 10));
            Assert.Equal(InnRules.Stay.Rest, Stops(17.9f, 10));
            Assert.Equal(InnRules.Stay.No, Stops(18f, 99));
        }

        [Fact]
        public void AtNightOneInTwoSleepsOver()
        {
            Assert.Equal(InnRules.Stay.Sleep, Stops(20f, 0));
            Assert.Equal(InnRules.Stay.Sleep, Stops(20f, 49));
            Assert.Equal(InnRules.Stay.No, Stops(20f, 50));
            Assert.Equal(InnRules.Stay.Sleep, Stops(18f, 10));
            Assert.Equal(InnRules.Stay.Sleep, Stops(2f, 10));
            Assert.Equal(InnRules.Stay.Sleep, Stops(4.9f, 10));
        }

        [Fact]
        public void TheHourBeforeDawnTheYardIsBreakingCampAndNoOneNewStops()
        {
            Assert.Equal(InnRules.Stay.No, Stops(5f, 0));
            Assert.Equal(InnRules.Stay.No, Stops(5.9f, 0));
        }

        [Fact]
        public void OnlyCaravansAndLordsNotHostileNotInAnArmyAndNotTooBigStop()
        {
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, caravanOrLord: false));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, hostile: true));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, army: true));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, men: 0));
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 0, men: 1));
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 0, men: InnRules.TravellerMaxMen));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, men: InnRules.TravellerMaxMen + 1));
        }

        [Fact]
        public void TheYardAndTheWorldHaveRoomForSoMany()
        {
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 0, atInn: 2));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, atInn: 3));
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 0, world: 5));
            Assert.Equal(InnRules.Stay.No, Stops(12f, 0, world: 6));
            // two sleepers at most; a day's rest does not count them
            Assert.Equal(InnRules.Stay.Sleep, Stops(21f, 0, atInn: 1, sleeping: 1));
            Assert.Equal(InnRules.Stay.No, Stops(21f, 0, atInn: 2, sleeping: 2));
            Assert.Equal(InnRules.Stay.Rest, Stops(12f, 0, atInn: 2, sleeping: 2));
        }

        [Theory]
        [InlineData(InnRules.Stay.Rest, 12f, 1f)]
        [InlineData(InnRules.Stay.Sleep, 20f, 10f)]
        [InlineData(InnRules.Stay.Sleep, 23f, 7f)]
        [InlineData(InnRules.Stay.Sleep, 18f, 12f)]
        [InlineData(InnRules.Stay.Sleep, 0f, 6f)]
        [InlineData(InnRules.Stay.Sleep, 2f, 4f)]
        [InlineData(InnRules.Stay.No, 12f, 0f)]
        public void AStayLastsAnHourOrUntilSix(InnRules.Stay stay, float hour, float hours) => Assert.Equal(hours, InnRules.StayHours(stay, hour), 3);

        [Fact]
        public void ASleeperAtTheEdgeOfDawnStaysAtLeastHalfAnHour()
        {
            Assert.Equal(1.1f, InnRules.StayHours(InnRules.Stay.Sleep, 4.9f), 2);
            Assert.Equal(0.5f, InnRules.StayHours(InnRules.Stay.Sleep, 5.8f), 3);
        }

        [Fact]
        public void TheRollIsStableAndInRange()
        {
            int a = InnRules.Roll("party_caravan_17", 40, 13);
            Assert.Equal(a, InnRules.Roll("party_caravan_17", 40, 13));
            Assert.InRange(a, 0, 99);
            Assert.InRange(InnRules.Roll(null, 0, 0), 0, 99);
            Assert.InRange(InnRules.Roll("", -3, 5), 0, 99);
        }

        [Fact]
        public void TheRollChangesWithThePartyAndTheHour()
        {
            var byHour = new HashSet<int>();
            for (int h = 0; h < 24; h++) byHour.Add(InnRules.Roll("party_caravan_17", 40, h));
            Assert.True(byHour.Count >= 12, $"one party over 24 hours gave only {byHour.Count} different rolls");
            var byParty = new HashSet<int>();
            for (int i = 0; i < 50; i++) byParty.Add(InnRules.Roll("party_" + i, 40, 13));
            Assert.True(byParty.Count >= 25, $"50 parties at one hour gave only {byParty.Count} different rolls");
        }

        [Fact]
        public void TheRollIsEvenEnoughThatTheChancesMeanWhatTheySay()
        {
            int under25 = 0, under50 = 0, n = 0;
            for (int p = 0; p < 200; p++)
                for (int day = 0; day < 10; day++)
                    for (int hour = 0; hour < 24; hour += 3)
                    {
                        int r = InnRules.Roll("lord_party_" + p, day, hour);
                        n++;
                        if (r < InnRules.RestChance) under25++;
                        if (r < InnRules.SleepChance) under50++;
                    }
            Assert.InRange(under25 / (double)n, 0.22, 0.28);
            Assert.InRange(under50 / (double)n, 0.47, 0.53);
        }
    }
}
