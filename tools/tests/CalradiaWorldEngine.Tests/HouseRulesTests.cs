using System;
using CalradiaWorldEngine.Gameplay.Properties;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>HouseRules: a town house's price, rent and lease (moved out of PropertiesBehavior unchanged). The "as before"
    /// tests run the old inline expressions beside the helpers over a wide range, answer for answer.</summary>
    public class HouseRulesTests
    {
        [Fact]
        public void Price_and_rent_answer_as_before_for_every_prosperity()
        {
            for (int i = 0; i <= 200_000; i++)
            {
                float prosperity = i * 0.1f;
                int oldPrice = (int)Math.Round((1500f + prosperity * 0.6f) / 100f) * 100;
                Assert.Equal(oldPrice, HouseRules.PriceFor(prosperity));
                int oldRent = Math.Max(100, (int)Math.Round(oldPrice * 0.06f / 10f) * 10);
                Assert.Equal(oldRent, HouseRules.RentFor(oldPrice));
            }
        }

        [Theory]
        [InlineData(0f, 1500)]
        [InlineData(5000f, 4500)]
        [InlineData(83f, 1500)]      // 1549.8 -> 15.498 -> 15
        [InlineData(84f, 1600)]      // 1550.4 -> 16
        [InlineData(250f, 1600)]     // 1650 -> 16.5 -> 16: halves round to even
        [InlineData(416.67f, 1800)]  // 1750.002 -> 18
        public void The_price_in_hundreds(float prosperity, int want)
        {
            Assert.Equal(want, HouseRules.PriceFor(prosperity));
        }

        [Theory]
        [InlineData(0, 100)]       // never under 100
        [InlineData(1500, 100)]    // 90 -> 100
        [InlineData(1800, 110)]    // 108 -> 11 tens
        [InlineData(4500, 270)]
        [InlineData(2500, 150)]    // 150 exactly
        [InlineData(1750, 100)]    // 105 -> 10.5 -> 10 tens: even
        public void The_rent_in_tens(int price, int want)
        {
            Assert.Equal(want, HouseRules.RentFor(price));
        }

        [Theory]
        [InlineData(130, 100, true)]    // 30 ahead now: 60 after paying
        [InlineData(160, 100, true)]    // 60 ahead: 90 after, the limit
        [InlineData(161, 100, false)]   // 91 after
        [InlineData(90, 100, true)]     // lapsed (paid to a day gone): starts again from today
        public void At_most_90_days_ahead(int until, int today, bool can)
        {
            Assert.Equal(can, HouseRules.CanPayAhead(until, today));
        }

        [Theory]
        [InlineData(130, 100, 160)]
        [InlineData(90, 100, 130)]   // a lapsed lease pays from today, not from its old end
        [InlineData(100, 100, 130)]
        public void A_payment_adds_30_days(int until, int today, int want)
        {
            Assert.Equal(want, HouseRules.PaidUntilAfterPaying(until, today));
        }

        [Theory]
        [InlineData(2000, 120, 100, 100, 2000)]   // nothing left
        [InlineData(2000, 120, 130, 100, 1880)]   // 30 days left: the whole rent back
        [InlineData(2000, 120, 101, 100, 1996)]   // 1 day: 4 denars
        [InlineData(2000, 110, 101, 100, 1997)]   // 3.67 -> 3 (rounded down in the player's disfavour)
        [InlineData(2000, 120, 50, 100, 2000)]    // a lapsed lease: nothing off
        [InlineData(100, 500, 190, 100, 0)]       // never below 0
        public void The_buy_out(int price, int rent, int until, int today, int want)
        {
            Assert.Equal(want, HouseRules.BuyOutCost(price, rent, until, today));
            int left = Math.Max(0, until - today);
            Assert.Equal(Math.Max(0, price - (int)(rent * left / (float)HouseRules.RentDays)), want);   // as before
        }

        [Theory]
        [InlineData(103, 100, HouseRules.RentDay.Warn)]
        [InlineData(104, 100, HouseRules.RentDay.Nothing)]
        [InlineData(100, 100, HouseRules.RentDay.Nothing)]   // the last paid day
        [InlineData(99, 100, HouseRules.RentDay.Lapse)]
        public void The_rent_day(int until, int today, HouseRules.RentDay want)
        {
            Assert.Equal(want, HouseRules.OnRentDay(until, today));
        }
    }
}
