namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 11): whether the person an event is about is at a place just now. An event names the share of the time
    /// somebody is there, from its cause: people who won't walk a lonely stretch alone wait until company comes by, so whatever the traffic, the share of
    /// the time someone waits is about the share of lone walkers who are afraid (arrivals a day, times the wait until the next passer, a day over the
    /// arrivals); after a real robbery near it more are. One draw a place, an event and a three-hour watch, by a stable hash: the same on every machine,
    /// the same when the player rides off and back, and not a roll. No game types: the xUnit project compiles it (LandMeetTests).
    /// </summary>
    public static class LandPresence
    {
        public const double WatchHours = 3.0;

        public static bool Here(string place, string ev, double hours, float share)
        {
            if (share >= 1f) return true;
            if (share <= 0f) return false;
            return Unit(place + "|" + ev + "|" + (long)System.Math.Floor(hours / WatchHours)) < share;
        }

        /// <summary>A number in [0, 1) from a text: FNV-1a with its bits mixed.</summary>
        public static float Unit(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s) h = (h ^ c) * 16777619;
                h ^= h >> 16;
                h *= 2246822519u;
                h ^= h >> 13;
                h *= 3266489917u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }
    }
}
