using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-146, word of a host (switch siege_alarm_news), game-free (tests: SiegeNewsRulesTests). A town or castle learns of a
    /// hostile host only when word reaches it: its own walls' sight (SiegeAlarmRules), or someone who saw the host and came
    /// ahead of it -- a rider of its realm's parties, or refugees and field hands from its villages on foot. Word is not
    /// instant: it travels at the bearer's pace from where the host was seen, so a host that marches faster than the news
    /// is at the walls first. The news is a Sighting fact in the Knowledge layer (Gameplay/Knowledge), heard at the town when
    /// the bearer gets there.
    /// </summary>
    public static class SiegeNewsRules
    {
        /// <summary>The bearer's pace across country (km/h): a rider sent from a party; refugees and field hands on foot.</summary>
        public const float RiderKmh = 14f, FootKmh = 5f;
        /// <summary>The bearer sets off this long after seeing the host (hours): a rider is sent at once; people on foot
        /// gather their children first.</summary>
        public const float RiderStartHours = 0.1f, FootStartHours = 0.3f;
        /// <summary>Witnesses bring word to a town or castle of their realm within this (metres from the witness).</summary>
        public const float NewsReach = 15000f;
        /// <summary>Word older than this is no longer acted on (the host may be anywhere by now); a town keeps a host it has
        /// word of in mind while the host is within <see cref="MindReach"/> of it.</summary>
        public const float FreshHours = 8f, MindReach = 12000f;
        /// <summary>One piece of news per host and town at most this often (hours).</summary>
        public const float AgainHours = 4f;

        /// <summary>Who brings the word. A beacon (R-156, BeaconChain) has no pace here: the chain gives the hour its fire
        /// reaches the owner (the sum of its hop delays), so its travel time is 0 from that hour.</summary>
        public enum Bearer { Rider, Foot, Beacon }

        /// <summary>How long the word takes to reach the town (hours) from a witness this far from it.</summary>
        public static float TravelHours(float witnessToTown, Bearer by)
        {
            if (by == Bearer.Beacon) return 0f;
            float d = Math.Max(0f, witnessToTown) / 1000f;
            return by == Bearer.Rider ? RiderStartHours + d / RiderKmh : FootStartHours + d / FootKmh;
        }

        /// <summary>The campaign hour the word is heard at the town.</summary>
        public static double HeardAt(double seenAt, float witnessToTown, Bearer by) => seenAt + TravelHours(witnessToTown, by);

        /// <summary>Whether a witness sends word: it is of the town's realm, sees the host, and the town is within reach.</summary>
        public static bool SendsWord(bool sameRealm, bool seesHost, float witnessToTown) =>
            sameRealm && seesHost && witnessToTown >= 0f && witnessToTown <= NewsReach;

        /// <summary>Whether the town acts on the word now: it has arrived, it is fresh, and the host is still near enough.</summary>
        public static bool Knows(double now, double heardAt, double seenAt, float hostToTown) =>
            heardAt <= now && now - seenAt <= FreshHours && hostToTown >= 0f && hostToTown <= MindReach;

        /// <summary>Whether a host this far out, marching at this pace, reaches the walls' sight before the word reaches the
        /// town (the walls then see it first).</summary>
        public static bool HostFirst(float hostToTown, float hostKmh, float witnessToTown, Bearer by, float wallSight)
        {
            if (hostKmh <= 0f) return false;
            float hostHours = Math.Max(0f, hostToTown - wallSight) / 1000f / hostKmh;
            return hostHours < TravelHours(witnessToTown, by);
        }

        /// <summary>The faster of two bearers' arrivals (several witnesses: the first word counts).</summary>
        public static double First(double a, double b) => a <= b ? a : b;
    }
}
