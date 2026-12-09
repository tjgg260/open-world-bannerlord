using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-156 4c (owner R-134), the road posts' work in talk, game-free (tests: RoadPostRulesTests). Switch road_post_talk.
    /// <list type="bullet">
    /// <item><b>The toll</b> (WildDialogue's toll guard already asks for coin; pay or refuse): a man of the owner's own realm
    /// rides in its service and passes free; anyone else may try to talk his way past once a day at that toll: his Charm
    /// against the guard, settled by the site and the day (asking again the same day changes nothing).</item>
    /// <item><b>The relay post</b>: fresh horses. The march (MarchPaces) costs a party its spare mounts as horses go lame,
    /// and leaves its horses blown after an all-out ride. The post's ostler sells remounts up to the riders the party has
    /// beyond its spare mounts (his pen holds <see cref="PenHorses"/>), and changes the blown horses for rested ones.</item>
    /// </list>
    /// </summary>
    public static class RoadPostRules
    {
        /// <summary>The ostler's pen: as many remounts as he can sell at once.</summary>
        public const int PenHorses = 6;
        /// <summary>Changing a party's blown horses for rested ones: this much a rider.</summary>
        public const int ChangePerRider = 2;
        /// <summary>The ostler sells at this share over the horse's own value (the road's price).</summary>
        public const float RoadMarkup = 1.2f;

        /// <summary>A man of the owner's realm (his clan's kingdom is the owner's) passes free, in its service.</summary>
        public static bool InService(string playerKingdomId, string ownerKingdomId) =>
            !string.IsNullOrEmpty(playerKingdomId) && playerKingdomId == ownerKingdomId;

        /// <summary>The chance to talk past the guard: Charm 0 gives 5 %, every 50 more adds 10 %, at most 60 %.</summary>
        public static float TalkChance(int charm) => Math.Max(0.05f, Math.Min(0.6f, 0.05f + Math.Max(0, charm) / 500f));

        /// <summary>The day's roll for this toll (0..1): the same all day at one toll, so asking again changes nothing.</summary>
        public static float DayRoll(string siteId, int day)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in siteId ?? "") { h ^= c; h *= 16777619; }
                h ^= (uint)day; h *= 16777619;
                h ^= h >> 15; h *= 2246822519; h ^= h >> 13;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>He talks his way past: the day's roll under his chance.</summary>
        public static bool TalksPast(int charm, string siteId, int day) => DayRoll(siteId, day) < TalkChance(charm);

        /// <summary>Remounts the ostler sells: the riders beyond the party's spare mounts, at most his pen.</summary>
        public static int Remounts(int riders, int spareMounts) => Math.Max(0, Math.Min(PenHorses, riders - Math.Max(0, spareMounts)));

        /// <summary>Their price: each at the horse's value times the road's markup (rounded up).</summary>
        public static int RemountPrice(int n, int horseValue) => n <= 0 ? 0 : (int)Math.Ceiling(n * Math.Max(1, horseValue) * RoadMarkup);

        /// <summary>The price of changing blown horses (0 when none are blown).</summary>
        public static int ChangePrice(int riders, bool blown) => blown ? Math.Max(1, riders) * ChangePerRider : 0;
    }
}
