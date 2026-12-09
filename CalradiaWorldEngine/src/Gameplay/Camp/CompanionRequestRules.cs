using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// companion_requests (R-151, tools/design/CAMP_EVENING.md): which companion gets up from the fire to talk tonight, about
    /// what, and what the answers and kept or broken promises do to the relation. Game-free (CompanionRequestRulesTests).
    /// </summary>
    public static class CompanionRequestRules
    {
        public enum Topic { None, Pay, Food, Deed, Home, Thanks }

        public const double MinDaysBetween = 5, PromiseDays = 3, HomeRideDays = 1, HomeVisitDays = 30, DeedDays = 3, VictoryDays = 2;
        public const int PayNow = 1, PaySoon = 2, FoodMarket = 1, FoodTighten = 2, DeedHadTo = 1, DeedYoureRight = 2, HomeYes = 1, HomeNotNow = 2;
        public const int PayGold = 100;

        public struct Companion
        {
            public int Mercy, Generosity, Honor, Valor, Calculating;   // native traits, -2..2
            public int Relation;
            public double DaysSinceAsked;        // since this companion last came to talk (large: never)
            public double HomeRideDays;          // to his birthplace (negative: none known)
            public double DaysSinceHomeVisit;    // since the party last entered it with him (large: never)
        }

        public struct Party
        {
            public bool Unpaid;
            public float FoodDays;
            public double DaysSinceRaidOrExecution;   // large: none
            public double DaysSinceVictory;           // large: none
        }

        /// <summary>Topics in the order they come up: the party's troubles first, then conscience, home, thanks.</summary>
        private static readonly Topic[] Order = { Topic.Pay, Topic.Food, Topic.Deed, Topic.Home, Topic.Thanks };

        public static bool Fits(Topic t, in Companion c, in Party p)
        {
            switch (t)
            {
                case Topic.Pay: return p.Unpaid;
                case Topic.Food: return p.FoodDays < 1f;
                case Topic.Deed: return p.DaysSinceRaidOrExecution <= DeedDays && (c.Mercy > 0 || c.Honor > 0);
                case Topic.Home: return c.HomeRideDays >= 0 && c.HomeRideDays <= HomeRideDays && c.DaysSinceHomeVisit >= HomeVisitDays;
                case Topic.Thanks: return p.DaysSinceVictory <= VictoryDays && (c.Valor > 0 || c.Relation >= 20);
                default: return false;
            }
        }

        /// <summary>The first topic that fits someone; for pay, a grasping or calculating companion before the rest. Companions
        /// are given nearest first; one who came to talk within <see cref="MinDaysBetween"/> days waits.</summary>
        public static (int Who, Topic Topic) Pick(IReadOnlyList<Companion> cs, in Party p)
        {
            if (cs == null) return (-1, Topic.None);
            foreach (Topic t in Order)
            {
                int any = -1;
                for (int i = 0; i < cs.Count; i++)
                {
                    Companion c = cs[i];
                    if (c.DaysSinceAsked < MinDaysBetween || !Fits(t, c, p)) continue;
                    if (t != Topic.Pay || c.Generosity < 0 || c.Calculating > 0) return (i, t);
                    if (any < 0) any = i;
                }
                if (any >= 0) return (any, t);
            }
            return (-1, Topic.None);
        }

        /// <summary>The relation an answer gives at once (a promise's comes when it is kept or broken).</summary>
        public static int Relation(Topic t, int answer, in Companion c)
        {
            switch (t)
            {
                case Topic.Pay: return answer == PayNow ? 1 : 0;
                case Topic.Food: return answer == FoodTighten && c.Generosity > 0 ? -1 : 0;
                case Topic.Deed: return answer == DeedHadTo ? -1 : answer == DeedYoureRight ? 1 : 0;
                case Topic.Thanks: return 1;
                default: return 0;
            }
        }

        /// <summary>Whether the answer is a promise (kept or broken within <see cref="PromiseDays"/>).</summary>
        public static bool Promises(Topic t, int answer) =>
            (t == Topic.Pay && answer == PaySoon) || (t == Topic.Food && answer == FoodMarket) || (t == Topic.Home && answer == HomeYes);

        /// <summary>The relation a promise gives when it is kept or broken.</summary>
        public static int PromiseRelation(Topic t, bool kept)
        {
            switch (t)
            {
                case Topic.Home: return kept ? 3 : -1;
                case Topic.Pay: return kept ? 0 : -2;
                case Topic.Food: return kept ? 0 : -1;
                default: return 0;
            }
        }
    }
}
