namespace CalradiaWorldEngine.Gameplay.WorldStory.Sim
{
    /// <summary>
    /// A per-campaign salt for the draws that pick among true things (R-126, tools/design/QUESTS_FROM_THE_WORLD.md 1.2 and 4). The game passes
    /// the campaign's own saved id (native <c>Campaign.UniqueGameId</c>, set once when a new campaign is made and kept in the save), so a campaign
    /// gives the same answer through every save and load, and a new campaign usually a different one. Six fresh campaigns offered the same jobs
    /// (the muster at Lageta 6 of 6) because every "stable" draw hashed only place, event and hour.
    /// An empty salt changes nothing: <see cref="Key"/> returns the key itself, and <see cref="PickAmong"/> the first, so with the switch off
    /// every draw is exactly the old one. No TaleWorlds types (tools/tests).
    /// </summary>
    public static class WorldSalt
    {
        /// <summary>The text to hash: the key alone with no salt, else the salt and the key.</summary>
        public static string Key(string salt, string key) => string.IsNullOrEmpty(salt) ? key ?? "" : salt + "#" + (key ?? "");

        /// <summary>A number in [0, 1) from a text: FNV-1a with its bits mixed (the same mix as LandPresence.Unit).</summary>
        public static double Unit(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s ?? "") h = (h ^ c) * 16777619;
                h ^= h >> 16;
                h *= 2246822519u;
                h ^= h >> 13;
                h *= 3266489917u;
                h ^= h >> 16;
                return h / 4294967296.0;
            }
        }

        public static double Unit(string salt, string key) => Unit(Key(salt, key));

        /// <summary>
        /// One of <paramref name="count"/> candidates in today's order: with no salt the first (today's choice); with one, a salted draw that
        /// favours the front, candidate i weighing <paramref name="decay"/>^i, so the nearest town is still the likeliest but not the only one.
        /// </summary>
        public static int PickAmong(int count, string salt, string key, double decay = 0.6)
        {
            if (count <= 1 || string.IsNullOrEmpty(salt)) return 0;
            if (decay <= 0 || decay > 1) decay = 0.6;
            double total = 0, w = 1;
            for (int i = 0; i < count; i++)
            {
                total += w;
                w *= decay;
            }
            double u = Unit(salt, key) * total;
            w = 1;
            for (int i = 0; i < count; i++)
            {
                if (u < w) return i;
                u -= w;
                w *= decay;
            }
            return count - 1;
        }
    }
}
