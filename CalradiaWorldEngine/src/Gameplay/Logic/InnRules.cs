using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-88 roadside inns (tools/design/ROADSIDE_INNS.md): the plain-number rules, with no game types so the xUnit project compiles them
    /// (tools/tests/CalradiaWorldEngine.Tests/InnRulesTests.cs). The game code (Wilderness/InnTelling, WildDialogue, InnTravellers) calls
    /// these and keeps only the reading of the world and the doing.
    /// <list type="bullet">
    /// <item><b>The meal</b> (alive_inn_meal): what it costs and what it gives.</item>
    /// <item><b>The telling</b> (alive_inn_told): whether a rider at p, looking along (lookX, lookY), is told of a site, and the words.</item>
    /// <item><b>Travellers</b> (alive_inn_travellers): whether a caravan or lord's party that passes an inn stops in its yard, for how long,
    /// and the deterministic roll that makes the same party at the same hour answer the same on every machine.</item>
    /// </list>
    /// </summary>
    public static class InnRules
    {
        // ---------------------------------------------------------------- the meal

        /// <summary>Morale a hot meal gives, and the march fatigue it takes off (a camp's rest takes 12.5 an hour: about two and a half hours of it).</summary>
        public const float MealMorale = 1f, MealRest = 30f;

        /// <summary>Denars for the party's meal: 4 and a denar for every 3 men (whole men, rounded down).</summary>
        public static int MealCost(int men) => 4 + Math.Max(0, men) / 3;

        // ---------------------------------------------------------------- the telling

        /// <summary>The site is looked for within <see cref="TellReach"/> m; nearer than <see cref="TellNearest"/> + its radius he is at it already;
        /// "ahead" is within 75 degrees of his look (cosine 0.26); a side is named once the turn (sine of the angle) passes <see cref="SideTurn"/>.</summary>
        public const float TellReach = 250f, TellNearest = 40f, LookCos = 0.26f, SideTurn = 0.35f;

        public enum Sight { Told, TooNear, OffLook, NoLook }

        public struct Telling
        {
            public Sight Result;
            /// <summary>Metres to the site's middle.</summary>
            public float Metres;
            /// <summary>"ahead", "off to your left" or "off to your right".</summary>
            public string Side;
            /// <summary>Metres rounded to 10, said as paces.</summary>
            public float Paces;
        }

        /// <summary>
        /// Is a rider at (px, py) looking along (lookX, lookY) told of a site at (sx, sy) with this radius? The checks run in the order the
        /// game code ran them: no look, too near (he is at it), off his look. A clear line to it is the caller's (a ray cast).
        /// </summary>
        public static Telling Tell(float px, float py, float lookX, float lookY, float sx, float sy, float radius)
        {
            var t = new Telling { Result = Sight.NoLook, Side = "ahead" };
            float ll = lookX * lookX + lookY * lookY;
            if (ll < 0.0001f) return t;
            float lk = (float)Math.Sqrt(ll);
            lookX /= lk; lookY /= lk;
            float tx = sx - px, ty = sy - py;
            float d = (float)Math.Sqrt(tx * tx + ty * ty);
            t.Metres = d;
            if (d < TellNearest + radius) { t.Result = Sight.TooNear; return t; }
            tx /= d; ty /= d;
            if (lookX * tx + lookY * ty < LookCos) { t.Result = Sight.OffLook; return t; }
            float turn = lookX * ty - lookY * tx;
            t.Side = turn > SideTurn ? "off to your left" : turn < -SideTurn ? "off to your right" : "ahead";
            t.Paces = (float)Math.Round(d / 10f) * 10f;
            t.Result = Sight.Told;
            return t;
        }

        /// <summary>The line the rider is told ("inn", "relay_post" or anything else, a trading post).</summary>
        public static string Words(string kind, string side, float paces, string owner)
        {
            return kind == "inn" ? $"An inn {side}, some {paces:F0} paces away: smoke over its roof. Food, drink and a bed, on the road to {owner}."
                 : kind == "relay_post" ? $"A relay post {side}, some {paces:F0} paces away. Fresh horses and water on the road to {owner}."
                 : $"A trading post {side}, some {paces:F0} paces away, with goods from {owner}'s market.";
        }

        // ---------------------------------------------------------------- travellers in the yard

        public enum Stay { No, Rest, Sleep }

        /// <summary>The most men a party that stops here may have (the yard is small), how many may be held at one inn at once, how many of
        /// them sleeping over, and how many in the whole world (the cost's bound).</summary>
        public const int TravellerMaxMen = 60, MaxAtInn = 3, MaxSleepingAtInn = 2, MaxInWorld = 6;

        /// <summary>By day (06:00 to 18:00) a passing party stops one time in four, for an hour; from 18:00 to 05:00 one in two sleeps over,
        /// until 06:00. Between 05:00 and 06:00 the yard is breaking camp: no one new stops.</summary>
        public const float DayFrom = 6f, DayTo = 18f, DawnWake = 5f, WakeAt = 6f, RestHours = 1f;
        public const int RestChance = 25, SleepChance = 50;

        /// <summary>
        /// Does a party that is passing within reach of an inn stop? <paramref name="roll"/> is 0 to 99 from <see cref="Roll"/>.
        /// Only caravans and lords' hosts, not hostile to the inn's owner, not in an army, between 1 and <see cref="TravellerMaxMen"/> men,
        /// while the inn and the world have room.
        /// </summary>
        public static Stay Traveller(bool caravanOrLord, int men, bool hostileToOwner, bool inArmy, float hour, int heldAtInn, int sleepingAtInn, int heldInWorld, int roll)
        {
            if (!caravanOrLord || hostileToOwner || inArmy || men < 1 || men > TravellerMaxMen) return Stay.No;
            if (heldAtInn >= MaxAtInn || heldInWorld >= MaxInWorld) return Stay.No;
            if (hour >= DayFrom && hour < DayTo) return roll < RestChance ? Stay.Rest : Stay.No;
            if (hour >= DayTo || hour < DawnWake) return sleepingAtInn < MaxSleepingAtInn && roll < SleepChance ? Stay.Sleep : Stay.No;
            return Stay.No;
        }

        /// <summary>How long a stay lasts, in hours: an hour's rest, or until 06:00.</summary>
        public static float StayHours(Stay stay, float hour)
        {
            if (stay == Stay.Rest) return RestHours;
            if (stay != Stay.Sleep) return 0f;
            float h = hour >= DayTo ? 24f - hour + WakeAt : WakeAt - hour;
            return Math.Max(0.5f, h);
        }

        /// <summary>A stable 0 to 99 for this party at this campaign hour: the same on every machine and every run (no random numbers), so a
        /// test can pin it. FNV-1a over the party's id, mixed with the hour count.</summary>
        public static int Roll(string partyId, int day, int hour)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (partyId != null) foreach (char c in partyId) { h ^= c; h *= 16777619u; }
                h ^= (uint)(Math.Max(0, day) * 24 + hour) * 2654435761u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                return (int)(h % 100u);
            }
        }
    }
}
