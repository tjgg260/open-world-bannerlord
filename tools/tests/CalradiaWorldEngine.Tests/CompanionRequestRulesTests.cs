using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Camp;
using Xunit;
using R = CalradiaWorldEngine.Gameplay.Camp.CompanionRequestRules;
using T = CalradiaWorldEngine.Gameplay.Camp.CompanionRequestRules.Topic;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>companion_requests (R-151): who comes to talk at the fire, about what, and what the answers do.</summary>
    public class CompanionRequestRulesTests
    {
        private const double Never = 1e6;

        private static R.Companion C(int mercy = 0, int gen = 0, int honor = 0, int valor = 0, int calc = 0, int rel = 0,
            double asked = Never, double home = -1, double visited = Never) =>
            new R.Companion { Mercy = mercy, Generosity = gen, Honor = honor, Valor = valor, Calculating = calc, Relation = rel,
                DaysSinceAsked = asked, HomeRideDays = home, DaysSinceHomeVisit = visited };

        private static R.Party P(bool unpaid = false, float food = 5f, double deed = Never, double victory = Never) =>
            new R.Party { Unpaid = unpaid, FoodDays = food, DaysSinceRaidOrExecution = deed, DaysSinceVictory = victory };

        [Fact]
        public void Nothing_to_say_on_a_quiet_night()
        {
            Assert.Equal((-1, T.None), R.Pick(new List<R.Companion> { C(), C(mercy: 2) }, P()));
            Assert.Equal((-1, T.None), R.Pick(null, P(unpaid: true)));
            Assert.Equal((-1, T.None), R.Pick(new List<R.Companion>(), P(unpaid: true)));
        }

        [Fact]
        public void Pay_comes_first_and_the_grasping_one_speaks_for_it()
        {
            var cs = new List<R.Companion> { C(gen: 1), C(), C(calc: 1) };
            Assert.Equal((2, T.Pay), R.Pick(cs, P(unpaid: true, food: 0.5f)));
            Assert.Equal((0, T.Pay), R.Pick(new List<R.Companion> { C(gen: 1), C() }, P(unpaid: true)));   // nobody grasping: the nearest
        }

        [Fact]
        public void Food_then_conscience_then_home_then_thanks()
        {
            var merciful = C(mercy: 1);
            var homeNear = C(home: 0.6);
            var brave = C(valor: 1);
            var cs = new List<R.Companion> { brave, homeNear, merciful };
            Assert.Equal((0, T.Food), R.Pick(cs, P(food: 0.5f, deed: 1, victory: 1)));
            Assert.Equal((2, T.Deed), R.Pick(cs, P(deed: 1, victory: 1)));
            Assert.Equal((1, T.Home), R.Pick(cs, P(victory: 1)));
            Assert.Equal((0, T.Thanks), R.Pick(new List<R.Companion> { brave }, P(victory: 1)));
        }

        [Fact]
        public void A_deed_troubles_only_the_merciful_or_honourable_and_only_for_three_days()
        {
            Assert.True(R.Fits(T.Deed, C(honor: 1), P(deed: 3)));
            Assert.False(R.Fits(T.Deed, C(honor: 1), P(deed: 3.1)));
            Assert.False(R.Fits(T.Deed, C(valor: 2, mercy: -1), P(deed: 1)));
        }

        [Fact]
        public void Home_is_within_a_days_ride_and_not_seen_with_you_this_month()
        {
            Assert.True(R.Fits(T.Home, C(home: 1.0), P()));
            Assert.False(R.Fits(T.Home, C(home: 1.2), P()));
            Assert.False(R.Fits(T.Home, C(home: 0.3, visited: 10), P()));
            Assert.False(R.Fits(T.Home, C(), P()));   // birthplace unknown
        }

        [Fact]
        public void Thanks_from_the_brave_or_a_friend_after_a_victory()
        {
            Assert.True(R.Fits(T.Thanks, C(rel: 20), P(victory: 2)));
            Assert.False(R.Fits(T.Thanks, C(rel: 19), P(victory: 2)));
            Assert.False(R.Fits(T.Thanks, C(valor: 1), P(victory: 2.5)));
        }

        [Fact]
        public void A_companion_who_talked_lately_waits_five_days()
        {
            var cs = new List<R.Companion> { C(calc: 1, asked: 4.9), C(asked: 5) };
            Assert.Equal((1, T.Pay), R.Pick(cs, P(unpaid: true)));
            Assert.Equal((-1, T.None), R.Pick(new List<R.Companion> { C(asked: 1) }, P(unpaid: true)));
        }

        [Theory]
        [InlineData(T.Pay, R.PayNow, 0, 1)]
        [InlineData(T.Pay, R.PaySoon, 0, 0)]
        [InlineData(T.Food, R.FoodTighten, 1, -1)]
        [InlineData(T.Food, R.FoodTighten, 0, 0)]
        [InlineData(T.Food, R.FoodMarket, 1, 0)]
        [InlineData(T.Deed, R.DeedHadTo, 0, -1)]
        [InlineData(T.Deed, R.DeedYoureRight, 0, 1)]
        [InlineData(T.Thanks, 0, 0, 1)]
        [InlineData(T.Home, R.HomeYes, 0, 0)]
        [InlineData(T.Home, R.HomeNotNow, 0, 0)]
        public void Each_answer_gives_its_relation(T t, int answer, int generosity, int relation) =>
            Assert.Equal(relation, R.Relation(t, answer, C(gen: generosity)));

        [Fact]
        public void Promises_and_what_keeping_them_is_worth()
        {
            Assert.True(R.Promises(T.Pay, R.PaySoon));
            Assert.True(R.Promises(T.Food, R.FoodMarket));
            Assert.True(R.Promises(T.Home, R.HomeYes));
            Assert.False(R.Promises(T.Pay, R.PayNow));
            Assert.False(R.Promises(T.Home, R.HomeNotNow));
            Assert.False(R.Promises(T.Deed, R.DeedYoureRight));
            Assert.Equal(3, R.PromiseRelation(T.Home, true));
            Assert.Equal(-1, R.PromiseRelation(T.Home, false));
            Assert.Equal(-2, R.PromiseRelation(T.Pay, false));
            Assert.Equal(-1, R.PromiseRelation(T.Food, false));
            Assert.Equal(0, R.PromiseRelation(T.Pay, true));
        }
    }
}
