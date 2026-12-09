using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>KnowledgeRules (moved out of KnowledgeBehavior unchanged; Fact.cs compiled as it is): what the world remembers,
    /// for how long, and what the capped store drops first.</summary>
    public class KnowledgeRulesTests
    {
        private const double Now = 50_000;

        private static Fact F(int id, FactKind kind = FactKind.Other, Importance imp = Importance.Local, double ageDays = 0, bool knows = false) =>
            new Fact { Id = id, Kind = kind, Importance = imp, When = Now - ageDays * 24, PlayerKnows = knows, PlayerHeard = Now - ageDays * 24 };

        [Theory]
        [InlineData(FactKind.Sighting, Importance.Realm, 7)]     // a sighting is a week, whatever its weight
        [InlineData(FactKind.Death, Importance.Local, 120)]
        [InlineData(FactKind.War, Importance.Realm, 90)]
        [InlineData(FactKind.Raid, Importance.Regional, 30)]
        [InlineData(FactKind.Rumour, Importance.Local, 10)]
        public void Lifetimes(FactKind kind, Importance imp, int days)
        {
            Assert.Equal(days * 24.0, KnowledgeRules.Lifetime(F(1, kind, imp)));
        }

        [Theory]
        [InlineData(FactKind.Rumour, Importance.Local, 10.0, false, false)]   // on the day: kept (over, not at, the lifetime)
        [InlineData(FactKind.Rumour, Importance.Local, 10.01, false, true)]
        [InlineData(FactKind.Rumour, Importance.Local, 100, true, false)]     // the player knows it: 120 days at least
        [InlineData(FactKind.Rumour, Importance.Local, 120.01, true, true)]
        [InlineData(FactKind.Death, Importance.Local, 119, true, false)]
        [InlineData(FactKind.Sighting, Importance.Local, 8, false, true)]
        public void Expiry(FactKind kind, Importance imp, double ageDays, bool knows, bool expired)
        {
            Assert.Equal(expired, KnowledgeRules.Expired(F(1, kind, imp, ageDays, knows), Now));
        }

        [Fact]
        public void Parties_forget_after_20_days()
        {
            Fact f = F(1);
            f.Parties["a"] = Now - 20 * 24;        // exactly 20 days: kept
            f.Parties["b"] = Now - 20 * 24 - 0.1;
            f.Parties["c"] = Now;
            KnowledgeRules.ForgetOldParties(f, Now);
            Assert.Equal(new[] { "a", "c" }, f.Parties.Keys.OrderBy(k => k));
        }

        [Fact]
        public void Under_the_cap_nothing_goes()
        {
            var facts = Enumerable.Range(0, 10).Select(i => F(i)).ToList();
            KnowledgeRules.Trim(facts, new HashSet<int>(), 10, 5);
            Assert.Equal(10, facts.Count);   // the journal cap applies only once the store is over its own
        }

        [Fact]
        public void The_journal_goes_oldest_heard_first()
        {
            var facts = new List<Fact>();
            for (int i = 0; i < 8; i++) facts.Add(F(i, knows: true, ageDays: 8 - i));   // 0 is the oldest heard
            for (int i = 8; i < 12; i++) facts.Add(F(i));
            KnowledgeRules.Trim(facts, new HashSet<int>(), maxFacts: 10, maxJournal: 5);
            Assert.Equal(new[] { 3, 4, 5, 6, 7, 8, 9, 10, 11 }, facts.Select(f => f.Id));
        }

        [Fact]
        public void Then_local_talk_then_the_oldest()
        {
            var facts = new List<Fact>
            {
                F(0, imp: Importance.Realm, ageDays: 50),
                F(1, imp: Importance.Local, ageDays: 1),
                F(2, imp: Importance.Local, ageDays: 5),
                F(3, imp: Importance.Regional, ageDays: 9),
                F(4, imp: Importance.Local, ageDays: 3, knows: true),   // the player's: last of all
            };
            KnowledgeRules.Trim(facts, new HashSet<int>(), maxFacts: 2, maxJournal: 100);
            Assert.Equal(new[] { 0, 4 }, facts.Select(f => f.Id));
        }

        [Fact]
        public void Carried_and_due_facts_are_never_dropped()
        {
            var facts = new List<Fact> { F(0), F(1), F(2), F(3) };
            facts[1].PlayerDue = Now + 5;   // on its way to the player
            KnowledgeRules.Trim(facts, new HashSet<int> { 0 }, maxFacts: 1, maxJournal: 100);
            Assert.Equal(new[] { 0, 1 }, facts.Select(f => f.Id));   // over the cap: nothing else may go
        }

        /// <summary>A long campaign: facts added every hour, the expiry and the trim run as the behaviour runs them; the store stays
        /// within its caps and never loses a carried fact.</summary>
        [Fact]
        public void A_long_campaign_stays_within_the_caps()
        {
            var rng = new Random(2);
            var facts = new List<Fact>();
            var pending = new HashSet<int>();
            int id = 0;
            for (int hour = 0; hour < 24 * 200; hour++)
            {
                double now = hour;
                for (int k = rng.Next(0, 4); k > 0; k--)
                {
                    var f = new Fact { Id = id++, Kind = (FactKind)rng.Next(0, 19), Importance = (Importance)rng.Next(0, 3), When = now, PlayerKnows = rng.Next(4) == 0 };
                    if (f.PlayerKnows) f.PlayerHeard = now;
                    facts.Add(f);
                    if (!f.PlayerKnows && rng.Next(50) == 0) pending.Add(f.Id);   // (a rider carries news the player has not had)
                    KnowledgeRules.Trim(facts, pending, 800, 400);
                }
                if (hour % 24 == 0)
                {
                    facts.RemoveAll(f => KnowledgeRules.Expired(f, now));
                    KnowledgeRules.Trim(facts, pending, 800, 400);
                    pending.RemoveWhere(p => rng.Next(3) == 0 || !facts.Any(f => f.Id == p));   // riders arrive
                }
                Assert.True(facts.Count <= 800 + pending.Count, $"hour {hour}: {facts.Count} facts");
                Assert.True(facts.Count(f => f.PlayerKnows) <= 400 || facts.Count <= 800, $"hour {hour}: journal {facts.Count(f => f.PlayerKnows)}");
                Assert.All(pending, p => Assert.Contains(facts, f => f.Id == p));
            }
        }
    }
}
