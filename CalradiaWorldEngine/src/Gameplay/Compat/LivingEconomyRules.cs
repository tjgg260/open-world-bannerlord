using System;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_living_economy's rules (LivingEconomyBridge and its hooks), game-free (xUnit LivingEconomyRulesTests). Bannerlord Living
    /// Economy (ISKL, Nexus 10796, module BetterEconomy) keeps, per town, the goods it is short of (TopDeficits: actual stock, target
    /// stock, severity = deficit / target, 0 for stocked, 1 for none), per settlement its people, per caravan a specialty, and its
    /// economic events. These rules turn those numbers into what a player sees (tools/design/COMPAT_LIVING_ECONOMY.md): how bare a stall
    /// is, whether a queue forms at the baker's and how long, how busy a square is, what a caravan's animals carry.
    /// Everything here is a cause read from the mod's numbers, not a quota.
    /// </summary>
    public static class LivingEconomyRules
    {
        /// <summary>A food deficit this severe (a third of its target missing) starts the dearth queue; it ends once it falls below the lower.</summary>
        public const float DearthStart = 0.35f, DearthEnd = 0.25f;
        /// <summary>The baker's stock is gone: the queue's front is turned away.</summary>
        public const float OutOfStock = 0.9f;
        /// <summary>The dawn queue's length (BreadQueue.Length) and the dearth queue's longest line.</summary>
        public const int QueueBase = 5, QueueMax = 10;
        /// <summary>The crowd scale of a settlement against the middle one, and of its events, never beyond these.</summary>
        public const float CrowdMin = 0.6f, CrowdMax = 1.4f, CrowdEventMax = 1.5f;
        /// <summary>Hours between which the dearth queue stands (the market's day: half past seven to half past five).</summary>
        public const float DearthOpenHour = 7.5f, DearthCloseHour = 17.5f;

        /// <summary>Living Economy's CaravanSpecialty, by its numbers.</summary>
        public const int General = 0, Grain = 1, Livestock = 2, Luxury = 3, RawMaterials = 4;
        /// <summary>Living Economy's EconomicEventType, by its numbers.</summary>
        public const int EvNone = 0, EvTradeFair = 1, EvBadHarvest = 2, EvDrought = 3, EvCattlePlague = 4, EvMiningBoom = 5, EvCaravanSeason = 6;

        /// <summary>Stock over target, 0..3 (1 = at target; a town with no target for it has none to miss).</summary>
        public static float StockRatio(int actual, int target)
        {
            if (target <= 0) return 1f;
            return Math.Max(0f, Math.Min(3f, actual / (float)target));
        }

        /// <summary>The same number from LE's own severity (deficit over target): 1 - severity.</summary>
        public static float RatioFromSeverity(float severity) => Math.Max(0f, Math.Min(1f, 1f - severity));

        /// <summary>Whether the food dearth is on: it starts at DearthStart and holds until it falls below DearthEnd (no flicker).</summary>
        public static bool Dearth(float severity, bool alreadyOn) => severity >= (alreadyOn ? DearthEnd : DearthStart);

        /// <summary>People in the bread queue: the dawn queue's five, up to QueueMax as the dearth deepens (severity DearthStart..1).</summary>
        public static int QueueLength(float severity, bool dearth)
        {
            if (!dearth) return QueueBase;
            float t = Math.Max(0f, Math.Min(1f, (severity - DearthStart) / (1f - DearthStart)));
            return QueueBase + (int)Math.Round(t * (QueueMax - QueueBase));
        }

        /// <summary>Seconds until the baker serves the next in line: the dawn queue's twelve plus up to ten (jitter 0..1), slower as the loaves run short.</summary>
        public static float ServiceGap(float severity, bool dearth, float jitter01)
        {
            float jitter = Math.Max(0f, Math.Min(1f, jitter01));
            if (!dearth) return 12f + jitter * 10f;
            return 12f + Math.Max(0f, Math.Min(1f, severity)) * 30f + jitter * 10f;
        }

        /// <summary>The hour the queue closes: half past seven at dawn, half past five of a dearth day.</summary>
        public static float CloseHour(bool dearth) => dearth ? DearthCloseHour : 7.5f;

        /// <summary>Whether the baker has nothing left to serve (the front of the line is turned away).</summary>
        public static bool BakerOut(float severity) => severity >= OutOfStock;

        /// <summary>A settlement's crowd against the middle one's: the square root of the ratio of its people to the median settlement's
        /// (a town twice as populous is not twice as crowded to the eye), 0.6..1.4; 1 when either is not known.</summary>
        public static float CrowdScale(float people, float median)
        {
            if (people <= 0f || median <= 0f) return 1f;
            return Math.Max(CrowdMin, Math.Min(CrowdMax, (float)Math.Sqrt(people / median)));
        }

        /// <summary>What an event does to a town's square: a trade fair and a caravan season fill it, a mining boom a little.</summary>
        public static float EventCrowd(int eventType)
        {
            switch (eventType)
            {
                case EvTradeFair: return 1.25f;
                case EvCaravanSeason: return 1.1f;
                case EvMiningBoom: return 1.1f;
                default: return 1f;
            }
        }

        /// <summary>The population scale times the event's, 0.6..1.5.</summary>
        public static float Crowd(float people, float median, int eventType) =>
            Math.Max(CrowdMin, Math.Min(CrowdEventMax, CrowdScale(people, median) * EventCrowd(eventType)));

        /// <summary>The native load a caravan's animals carry, by its specialty: the three mule harnesses (Pack, Baskets, Bags) and the camel's
        /// two saddles are the native game's only distinct loads. Grain rides in bags, raw materials in the pack, luxuries in baskets; a camel
        /// carries grain and raw materials in its heavy load. A general or livestock caravan keeps the old mix by slot.
        /// Returns the item id, or null for "as before".</summary>
        public static string LoadId(int specialty, bool camel, int slot)
        {
            if (camel)
            {
                switch (specialty)
                {
                    case Grain:
                    case RawMaterials: return "camel_saddle_a";
                    case Luxury: return "camel_saddle_b";
                    default: return null;
                }
            }
            switch (specialty)
            {
                case Grain: return "mule_load_c";
                case RawMaterials: return "mule_load_a";
                case Luxury: return "mule_load_b";
                default: return null;
            }
        }
    }
}
