using System;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// A town house's money and lease rules (PropertiesBehavior's, moved here unchanged so tools/tests can check them without the
    /// game): the price from the town's prosperity, the rent as 6 % of it, a lease paid 30 days at a time up to 90 days ahead,
    /// the buy-out less the rent still paid for, and the rent day's warning and lapse.
    /// </summary>
    public static class HouseRules
    {
        public const int RentDays = 30, RentMaxDaysAhead = 90;

        /// <summary>The house's price: 1,500 denars and 0.6 a point of prosperity, in hundreds (round half to even, as Math.Round).</summary>
        public static int PriceFor(float prosperity) => (int)Math.Round((1500f + prosperity * 0.6f) / 100f) * 100;

        /// <summary>The rent for 30 days: 6 % of the price, in tens of denars, at least 100.</summary>
        public static int RentFor(int price) => Math.Max(100, (int)Math.Round(price * 0.06f / 10f) * 10);

        /// <summary>Whether another 30 days may be paid: the lease would then reach at most 90 days ahead.</summary>
        public static bool CanPayAhead(int paidUntil, int today) => paidUntil - today + RentDays <= RentMaxDaysAhead;

        /// <summary>The day a payment made today pays up to (a lapsed lease starts from today).</summary>
        public static int PaidUntilAfterPaying(int paidUntil, int today) => Math.Max(paidUntil, today) + RentDays;

        /// <summary>Buying the rented house: its price less the rent still paid for (whole denars, rounded down), never below 0.</summary>
        public static int BuyOutCost(int price, int rent, int paidUntil, int today)
        {
            int left = Math.Max(0, paidUntil - today);
            return Math.Max(0, price - (int)(rent * left / (float)RentDays));
        }

        public enum RentDay { Nothing, Warn, Lapse }

        /// <summary>The rent day: a warning three days before the end, the lease lapsing the day after its last.</summary>
        public static RentDay OnRentDay(int paidUntil, int today)
        {
            int left = paidUntil - today;
            return left < 0 ? RentDay.Lapse : left == 3 ? RentDay.Warn : RentDay.Nothing;
        }
    }
}
