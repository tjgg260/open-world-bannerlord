using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// "What news?" always has something true and local (R-94; the audit of 12-01, THI-6: every "What news?" in the user's session answered
    /// "Nothing worth the telling" while the world had news; tools/design/NEWS_ASK.md "Fed"; news_feed). Pure, for the offline tests
    /// (LocalNewsTests). When the store holds nothing new for the speaker, the speaker tells of their own place's life now, read from the
    /// game's state by LocalNews (each item true):
    /// - a notable who wants help (native's issue): first, because it leads somewhere (a job, and whom to ask);
    /// - bandits seen near the place;
    /// - bread short in the town (food stocks low and falling);
    /// - the harvest: what the village grows and where it goes.
    /// An item already told (its words already a fact the place holds) is not told again; nothing left: the old "nothing" line.
    /// </summary>
    public static class LocalNewsRules
    {
        public enum LocalKind { Job = 0, Bandits = 1, Bread = 2, Harvest = 3 }

        public struct Item
        {
            public LocalKind Kind;
            public string Text;
            public override string ToString() => Kind + ": " + Text;
        }

        /// <summary>The item to tell: the first kind in order (job, bandits, bread, harvest) whose words have not been told; among one kind, the
        /// first given. -1: nothing left.</summary>
        public static int Choose(IList<Item> items, ICollection<string> told)
        {
            int best = -1;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.IsNullOrEmpty(items[i].Text) || (told != null && told.Contains(items[i].Text))) continue;
                if (best < 0 || items[i].Kind < items[best].Kind) best = i;
            }
            return best;
        }

        public static string JobText(string notable, bool female, string place, string want) =>
            $"{notable} at {place} is looking for someone to help: {Lower(want)}. Ask {(female ? "her" : "him")} yourself.";

        public static string BanditsText(string band, string place, string toward) =>
            toward != null && toward != place
                ? $"{Who(band)} were seen near {place}, on the road to {toward}. Go armed."
                : $"{Who(band)} were seen near {place}. Go armed.";

        public static string BreadText(string town) => $"Bread's dear in {town}. The granary's low and nothing's coming in.";

        public static string HarvestText(string village, string crop, string town) =>
            town != null ? $"{village}'s {Lower(crop)} is going to market at {town}. They'll want carts." : $"{village} is bringing in its {Lower(crop)}.";

        /// <summary>Food low and falling: under a fifth of the town's store and losing, or under a tenth at all.</summary>
        public static bool BreadShort(float stocks, float limit, float change) => limit > 0f && (stocks < limit * 0.1f || (stocks < limit * 0.2f && change < 0f));

        /// <summary>"Some Looters", or a band's own name as it is ("The Red Hand").</summary>
        private static string Who(string band) => band.StartsWith("The ") ? band : band.StartsWith("the ") ? "T" + band.Substring(1) : "Some " + band;

        private static string Lower(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
    }
}
