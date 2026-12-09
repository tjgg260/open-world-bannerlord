using System;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>The kinds of local traveller on a road (R-121 week 5, P3: tools/design/SARGOT_PEOPLE.md).</summary>
    public enum LocalKind { Carter, Pedlar, Basket, Pilgrims, Messenger }

    /// <summary>
    /// The pure rules of road life (P3, P4; switches road_life and road_life_market, not built yet): how many groups of local travellers a stretch of road holds by rank, distance to the town, hour and market day; which kind
    /// and how many people a seeded roll makes; the caps. No game types, so tests/CalradiaWorldEngine.Tests runs it. A group is a seeded function of (edge, segment, day, hour), so a reload shows the same road. The numbers
    /// are the design's proposals (SARGOT_PEOPLE.md sections 3 and 4), to be tuned by the dawn, noon and dusk ride pair and bounded by the frame pair; the caps are the budget's (32 agents on the road, 12 more on a market
    /// morning).
    /// </summary>
    public static class RoadLifeRules
    {
        /// <summary>The day phases by the number RoutineClock.DayPhase has: Night, Dawn, Morning, Afternoon, Evening.</summary>
        public const int Night = 0, Dawn = 1, Morning = 2, Afternoon = 3, Evening = 4;

        /// <summary>Road ranks (R-122's final wear, ROADS_LOOK.md): footpath, track, lane, road.</summary>
        public const int Footpath = 0, Track = 1, Lane = 2, Road = 3;

        /// <summary>At most this many groups and agents on the roads round the player at once, and this many more on a market morning.</summary>
        public const int MaxGroups = 8, MaxAgents = 32, MarketExtraAgents = 12, MaxGroupSize = 4;

        /// <summary>The zones round a town (metres): the gate zone, the near ring and the slice's edge.</summary>
        public const float GateZone = 400f, NearZone = 1500f, FarZone = 3000f;

        /// <summary>Beyond this distance from the market town a market day adds nothing to a road.</summary>
        public const float MarketReach = 1500f;

        /// <summary>The density by distance to the nearest town (SARGOT_PEOPLE.md P3): full in the gate zone, 0.6 to 1.5 km, 0.35 to 3 km, 0.2 beyond.</summary>
        public static float Density(float metresFromTown)
        {
            if (metresFromTown < 0f) metresFromTown = 0f;
            return metresFromTown <= GateZone ? 1f : metresFromTown <= NearZone ? 0.6f : metresFromTown <= FarZone ? 0.35f : 0.2f;
        }

        /// <summary>Groups a kilometre of road holds at full density, by rank: a footpath 0.7, a track 1, a lane 2, a road 3. An unknown rank counts as a footpath.</summary>
        public static float GroupsPerKm(int rank) => rank == Road ? 3f : rank == Lane ? 2f : rank == Track ? 1f : 0.7f;

        /// <summary>The share of the day's traffic by phase: a few at night (the messenger and a lantern), half at dawn, the most in the morning, the afternoon's full, the evening's half.</summary>
        public static float HourFactor(int phase)
        {
            switch (phase)
            {
                case Dawn: return 0.6f;
                case Morning: return 1.2f;
                case Afternoon: return 1.0f;
                case Evening: return 0.5f;
                default: return 0.05f;
            }
        }

        /// <summary>On a market day the roads within <see cref="MarketReach"/> of the market town carry three times the traffic in the morning (inbound) and half as much again in the afternoon (outbound); at other hours and farther out, nothing is added.</summary>
        public static float MarketFactor(bool marketDay, int phase, float metresFromMarketTown)
        {
            if (!marketDay || metresFromMarketTown > MarketReach) return 1f;
            return phase == Morning ? 3f : phase == Afternoon ? 1.5f : 1f;
        }

        /// <summary>The groups wanted on <paramref name="roadMetres"/> of road of this rank, <paramref name="metresFromTown"/> from the town, by phase and market day: the expected number, rounded to the nearest whole, at most <see cref="MaxGroups"/>.</summary>
        public static int GroupsWanted(float roadMetres, int rank, float metresFromTown, int phase, bool marketDay)
        {
            float expected = ExpectedGroups(roadMetres, rank, metresFromTown, phase, marketDay);
            return Math.Max(0, Math.Min(MaxGroups, (int)Math.Round(expected, MidpointRounding.AwayFromZero)));
        }

        /// <summary><see cref="GroupsWanted"/> before the rounding: what a caller sums over many short stretches (road_traffic), so that
        /// six stretches each wanting a third of a group make two groups rather than none.</summary>
        public static float ExpectedGroups(float roadMetres, int rank, float metresFromTown, int phase, bool marketDay)
        {
            if (roadMetres <= 0f) return 0f;
            return roadMetres / 1000f * GroupsPerKm(rank) * Density(metresFromTown) * HourFactor(phase) * MarketFactor(marketDay, phase, metresFromTown);
        }

        /// <summary>A seed from the road edge, the segment along it, the campaign day and the hour (FNV-1a): the same road at the same time makes the same group.</summary>
        public static uint Seed(int edge, int segment, int day, int hour)
        {
            uint h = 2166136261u;
            h = Mix(h, edge);
            h = Mix(h, segment);
            h = Mix(h, day);
            return Mix(h, hour);
        }

        private static uint Mix(uint h, int v)
        {
            unchecked
            {
                for (int b = 0; b < 4; b++) { h ^= (uint)((v >> (8 * b)) & 0xFF); h *= 16777619u; }
                return h;
            }
        }

        /// <summary>The kind of group a seed makes in this phase: by night only the messenger; by day carters, pedlars, women with baskets and pilgrims, the messenger rarely (1 in 12). Weights: carter 3, pedlar 2, basket 3, pilgrims 2, messenger 1 of 11.</summary>
        public static LocalKind KindFor(uint seed, int phase)
        {
            if (phase == Night) return LocalKind.Messenger;
            int roll = (int)((seed >> 8) % 11u);
            return roll < 3 ? LocalKind.Carter : roll < 5 ? LocalKind.Pedlar : roll < 8 ? LocalKind.Basket : roll < 10 ? LocalKind.Pilgrims : LocalKind.Messenger;
        }

        /// <summary>The people in a group: a carter with his wife (2), a pedlar (1), baskets (2 or 3), pilgrims (2 to 4), a messenger (1).</summary>
        public static int SizeFor(uint seed, LocalKind kind)
        {
            switch (kind)
            {
                case LocalKind.Carter: return 2;
                case LocalKind.Pedlar: return 1;
                case LocalKind.Basket: return 2 + (int)((seed >> 16) % 2u);
                case LocalKind.Pilgrims: return 2 + (int)((seed >> 16) % 3u);
                default: return 1;
            }
        }

        /// <summary>The agents the road may hold at once: 32, and 12 more on a market morning.</summary>
        public static int AgentCap(bool marketDay, int phase) => MaxAgents + (marketDay && phase == Morning ? MarketExtraAgents : 0);
    }
}
