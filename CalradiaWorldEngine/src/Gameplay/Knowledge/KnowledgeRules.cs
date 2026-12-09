using System;
using System.Collections.Generic;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// How long the world remembers (KnowledgeBehavior's expiry and trim, moved here unchanged so tools/tests can check them):
    /// a sighting a week, a death 120 days, realm news 90, regional 30, local talk 10; what the player knows at least 120 days;
    /// a party's men forget what they carry after 20 days. The store is capped (the journal on its own, its oldest heard first;
    /// then local talk, then the oldest), never dropping a fact a rider carries or one due to reach the player.
    /// </summary>
    public static class KnowledgeRules
    {
        public const double PlayerMinHours = 120 * 24, PartyForgetHours = 20 * 24;

        /// <summary>How long a fact is remembered, in campaign hours.</summary>
        public static double Lifetime(Fact f)
        {
            if (f.Kind == FactKind.Sighting) return 7 * 24;
            if (f.Kind == FactKind.Death) return 120 * 24;
            switch (f.Importance)
            {
                case Importance.Realm: return 90 * 24;
                case Importance.Regional: return 30 * 24;
                default: return 10 * 24;
            }
        }

        /// <summary>Whether the fact is forgotten by now.</summary>
        public static bool Expired(Fact f, double now) =>
            f.AgeHours(now) > (f.PlayerKnows ? Math.Max(Lifetime(f), PlayerMinHours) : Lifetime(f));

        /// <summary>The parties whose men heard the fact over 20 days ago forget it.</summary>
        public static void ForgetOldParties(Fact f, double now)
        {
            foreach (string pid in f.Parties.Where(kv => now - kv.Value > PartyForgetHours).Select(kv => kv.Key).ToList()) f.Parties.Remove(pid);
        }

        /// <summary>The store kept to <paramref name="maxFacts"/>, the journal to <paramref name="maxJournal"/>; <paramref name="pending"/>:
        /// the facts riders carry (never dropped, nor one due to reach the player).</summary>
        public static void Trim(List<Fact> facts, ICollection<int> pending, int maxFacts, int maxJournal)
        {
            if (facts.Count <= maxFacts) return;
            var drop = new HashSet<Fact>();
            var journal = facts.Where(f => f.PlayerKnows).ToList();
            if (journal.Count > maxJournal) foreach (Fact f in journal.OrderBy(f => f.PlayerHeard).Take(journal.Count - maxJournal)) drop.Add(f);
            int more = facts.Count - drop.Count - maxFacts;
            if (more > 0)
            {
                foreach (Fact f in facts.Where(f => !drop.Contains(f) && !pending.Contains(f.Id) && !(f.PlayerDue > 0 && !f.PlayerKnows))
                             .OrderBy(f => f.PlayerKnows ? 1 : 0).ThenBy(f => f.Importance).ThenBy(f => f.When).Take(more))
                    drop.Add(f);
            }
            facts.RemoveAll(drop.Contains);
        }
    }
}
