using System;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// camp_life_fire (R-151, tools/design/CAMP_EVENING.md): when the evening at camp is, which event plays at the fire
    /// tonight, its morale, and the fish at dawn. Game-free (CampEveningRulesTests).
    /// </summary>
    public static class CampEveningRules
    {
        /// <summary>Tonight's event. Incident is a native incident held for the evening (camp_incidents): never picked by weight, it
        /// takes the picked event's place.</summary>
        public enum Event { None, Song, Story, Quarrel, Deserter, Surgeon, Incident }

        /// <summary>Answers to tonight's dialogue (0: none given, the event left to itself).</summary>
        public const int QuarrelSplitRations = 1, QuarrelExtraWatch = 2, DeserterLetGo = 1, DeserterFlog = 2, DeserterSecondChance = 3;

        public const float EveningFrom = 17f, EveningTo = 3f;
        public const int MinMen = 3, DeserterMinMen = 8, FlogBanNights = 3;
        public const float CampRadius = 60f, WaterRadius = 300f;

        /// <summary>The party's state at nightfall.</summary>
        public struct Night
        {
            public float Morale;          // 0-100
            public float FoodDays;        // days the food lasts
            public bool Unpaid;           // wages owed
            public float WoundedShare;    // wounded / all
            public int Men;               // healthy, not counting the player
            public bool WonLately;        // a victory within 2 days
            public Event Last;            // last night's event
            public bool DeserterBanned;   // a flogging within FlogBanNights
        }

        /// <summary>17:00 to 03:00: [T] makes the evening camp instead of going straight to sleep.</summary>
        public static bool IsEvening(float hour) => hour >= EveningFrom || hour < EveningTo;

        public static int Weight(Event e, in Night n)
        {
            if (n.Men < MinMen) return 0;
            if (e != Event.Story && e == n.Last) return 0;
            switch (e)
            {
                case Event.Song: return (n.Morale >= 55f ? 2 : 0) + (n.WonLately ? 1 : 0);
                case Event.Story: return 1;
                case Event.Quarrel:
                    int causes = (n.Morale < 45f ? 1 : 0) + (n.FoodDays < 1.5f ? 1 : 0) + (n.Unpaid ? 1 : 0);
                    return causes == 0 ? 0 : 1 + causes;
                case Event.Deserter: return n.Morale < 30f && n.Men >= DeserterMinMen && !n.DeserterBanned ? 3 : 0;
                case Event.Surgeon: return n.WoundedShare >= 0.25f ? 2 : 0;
                default: return 0;
            }
        }

        private static readonly Event[] All = { Event.Song, Event.Story, Event.Quarrel, Event.Deserter, Event.Surgeon };

        /// <summary>Tonight's event: by weight, the same for the same seed (the day and the party).</summary>
        public static Event Pick(in Night n, int seed)
        {
            int total = 0;
            for (int i = 0; i < All.Length; i++) total += Weight(All[i], n);
            if (total == 0) return Event.None;
            int r = (int)(Mix(seed) % (uint)total);
            for (int i = 0; i < All.Length; i++)
            {
                int w = Weight(All[i], n);
                if (r < w) return All[i];
                r -= w;
            }
            return Event.None;
        }

        /// <summary>The morale the night leaves (answer: the dialogue's, 0 if none was given).</summary>
        public static int Morale(Event e, int answer)
        {
            switch (e)
            {
                case Event.Song: return 3;
                case Event.Story: return 1;
                case Event.Quarrel: return answer == QuarrelSplitRations ? 1 : answer == QuarrelExtraWatch ? -1 : -2;
                case Event.Deserter: return answer == DeserterFlog ? -2 : answer == DeserterLetGo || answer == DeserterSecondChance ? 1 : 0;
                default: return 0;
            }
        }

        /// <summary>Fish brought in at dawn: under a day of food and water near, one per 10 men, at least one.</summary>
        public static int FishAtDawn(float foodDays, bool nearWater, int men) =>
            foodDays < 1f && nearWater && men > 0 ? Math.Max(1, men / 10) : 0;

        private static uint Mix(int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return h;
            }
        }
    }
}
