using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-158 1b (compat_aii_talk_all, compat_aii_person_memory): one person across visits, and what they remember.</summary>
    public class AiiPersonTests
    {
        [Fact]
        public void The_same_slot_gives_the_same_person()
        {
            string a = AiiRules.StablePersonId("village_V1", "villager_empire", false, 1203.4f, 877.9f, 1);
            string b = AiiRules.StablePersonId("village_V1", "villager_empire", false, 1210.0f, 870.1f, 1);
            Assert.Equal(a, b);   // same 16 m cell
            Assert.Equal("village_V1:villager_empire:m:75,54", a);
            Assert.Equal(AiiRules.StableKey(a), AiiRules.StableKey(b));
        }

        [Fact]
        public void Another_cell_sex_home_or_ordinal_is_another_person()
        {
            string a = AiiRules.StablePersonId("village_V1", "villager_empire", false, 1203f, 877f, 1);
            Assert.NotEqual(a, AiiRules.StablePersonId("village_V1", "villager_empire", false, 1223f, 877f, 1));
            Assert.NotEqual(a, AiiRules.StablePersonId("village_V1", "villager_empire", true, 1203f, 877f, 1));
            Assert.NotEqual(a, AiiRules.StablePersonId("town_V1", "villager_empire", false, 1203f, 877f, 1));
            Assert.Equal(a + "#2", AiiRules.StablePersonId("village_V1", "villager_empire", false, 1203f, 877f, 2));
            Assert.StartsWith("wild:", AiiRules.StablePersonId(null, "carter", false, -5f, -5f, 1));
            Assert.Contains(":-1,-1", AiiRules.StablePersonId(null, "carter", false, -5f, -5f, 1));
        }

        [Fact]
        public void The_key_is_stable_and_never_negative()
        {
            Assert.Equal(AiiRules.StableKey("x"), AiiRules.StableKey("x"));
            Assert.NotEqual(AiiRules.StableKey("x"), AiiRules.StableKey("y"));
            Assert.True(AiiRules.StableKey("village_V1:villager_empire:m:75,54") >= 0);
            Assert.Equal(AiiRules.StableKey(""), AiiRules.StableKey(null));
        }

        [Fact]
        public void A_person_keeps_the_last_three_exchanges()
        {
            var people = new Dictionary<string, AiiRules.PersonEntry>();
            for (int i = 1; i <= 5; i++) AiiRules.Remember(people, "p", i, "q" + i, "a" + i + ". And more.");
            AiiRules.PersonEntry e = people["p"];
            Assert.Equal(3, e.Last.Count);
            Assert.Equal("q3", e.Last[0].Asked);
            Assert.Equal("a5.", e.Last[2].Answer);   // first sentence only
            Assert.Equal(5, e.Seen);
        }

        [Fact]
        public void An_empty_answer_or_id_is_not_kept()
        {
            var people = new Dictionary<string, AiiRules.PersonEntry>();
            AiiRules.Remember(people, "p", 1, "q", "  ");
            AiiRules.Remember(people, "", 1, "q", "a");
            Assert.Empty(people);
        }

        [Fact]
        public void Long_lines_are_cut_on_a_word()
        {
            string s = AiiRules.FirstSentence(new string('w', 10) + " " + new string('x', 300), 50);
            Assert.True(s.Length <= 50);
            Assert.EndsWith("…", s);
            Assert.Equal("Hi 'friend'.", AiiRules.FirstSentence("Hi \"friend\". Next", 200));
            Assert.Equal("", AiiRules.FirstSentence(null, 200));
        }

        [Fact]
        public void Too_many_people_forgets_the_longest_unseen()
        {
            var people = new Dictionary<string, AiiRules.PersonEntry>();
            for (int i = 0; i <= AiiRules.MemoryPeopleCap; i++) AiiRules.Remember(people, "p" + i, 100 + i, "q", "a");
            Assert.Equal(AiiRules.MemoryPeopleCap, people.Count);
            Assert.False(people.ContainsKey("p0"));
            Assert.True(people.ContainsKey("p1"));
        }

        [Fact]
        public void Sixty_days_unseen_is_forgotten()
        {
            var people = new Dictionary<string, AiiRules.PersonEntry>();
            AiiRules.Remember(people, "old", 10, "q", "a");
            AiiRules.Remember(people, "new", 50, "q", "a");
            Assert.Equal(1, AiiRules.Forget(people, 70));
            Assert.True(people.ContainsKey("new"));
        }

        [Fact]
        public void The_memory_line_says_when_and_what()
        {
            var people = new Dictionary<string, AiiRules.PersonEntry>();
            AiiRules.Remember(people, "p", 10.2, "Who are the bandits?", "Men from the hills. They took two sheep.");
            AiiRules.Remember(people, "p", 12.9, null, "Good day to you.");
            string line = AiiRules.MemoryLine(people["p"], 13.5);
            Assert.Equal("You have spoken with the player before: 3 days ago they asked \"Who are the bandits?\" and you said \"Men from the hills.\". today you said \"Good day to you.\".", line);
            Assert.True(line.Length <= AiiRules.MemoryCap);
            Assert.Equal("", AiiRules.MemoryLine(null, 1));
        }

        [Fact]
        public void The_memory_line_stays_under_its_cap()
        {
            var people = new Dictionary<string, AiiRules.PersonEntry>();
            for (int i = 0; i < 3; i++) AiiRules.Remember(people, "p", i, new string('q', 250), new string('a', 250));
            Assert.True(AiiRules.MemoryLine(people["p"], 3).Length <= AiiRules.MemoryCap);
        }
    }
}
