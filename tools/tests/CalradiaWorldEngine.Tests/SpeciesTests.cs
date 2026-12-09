using System.Linq;
using CalradiaWorldEngine.Gameplay.Wildlife;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Species (compiled unchanged): the animals' table and the look-up an id falls back through.</summary>
    public class SpeciesTests
    {
        private static readonly string[] Ids = { "hare", "deer", "boar", "wolf", "sheep", "cow", "hog", "goose", "chicken", "camel", "horse" };

        [Fact]
        public void Every_species_is_known_by_its_own_id()
        {
            foreach (string id in Ids)
            {
                Assert.True(Species.Known(id), id);
                Assert.Equal(id, Species.Of(id).Id);
            }
        }

        [Theory]
        [InlineData("sumpter_horse", "horse")]   // a native horse item: the herd's habits
        [InlineData("steppe_pony", "horse")]
        [InlineData("goat", "sheep")]            // an unknown beast borrows the sheep's
        [InlineData(null, "sheep")]
        [InlineData("", "sheep")]
        public void Unknown_ids_fall_back(string id, string want)
        {
            Assert.Equal(want, Species.Of(id).Id);
            if (id == null || id.Length == 0 || id == "goat") Assert.False(Species.Known(id));
        }

        /// <summary>The table's own sense: groups the right way round, a run faster than a walk, the flight distance past what
        /// they notice, only the fighters and the predators bite, and game is never domestic.</summary>
        [Fact]
        public void The_table_is_consistent()
        {
            foreach (Species s in Ids.Select(Species.Of))
            {
                Assert.True(s.MinGroup >= 1 && s.MinGroup <= s.MaxGroup, $"{s.Id}: group {s.MinGroup}-{s.MaxGroup}");
                Assert.True(s.Run > s.Walk && s.Walk > 0f, $"{s.Id}: walk {s.Walk}, run {s.Run}");
                Assert.True(s.Safe > s.Sight && s.Safe > s.Hearing, $"{s.Id}: flees to {s.Safe} m, sees {s.Sight}, hears {s.Hearing}");
                Assert.True(s.Bite == 0 || s.Fights || s.Predator, $"{s.Id}: bites {s.Bite} without fighting");
                Assert.False(s.Game && s.Domestic, s.Id);
                Assert.True(s.Meat >= 0 && s.Hides >= 0 && s.SkillXp > 0, s.Id);
                Assert.False(string.IsNullOrEmpty(s.Name), s.Id);
            }
        }
    }
}
