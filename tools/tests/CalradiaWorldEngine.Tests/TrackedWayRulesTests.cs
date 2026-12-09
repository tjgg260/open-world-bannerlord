using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-163 B2, people tell the way (Logic/TrackedWayRules; tools/design/MOD_MAP_UI.md): the answer to "I'm looking for... on an
    /// errand" for a place, a man, a party and an army; who knows, a liar's turn, a stranger's guess, and the words for when it passed.</summary>
    public class TrackedWayRulesTests
    {
        [Theory]
        [InlineData(0f, 1f, 0)]
        [InlineData(1f, 0f, 2)]
        [InlineData(0f, -1f, 4)]
        [InlineData(-1f, 0f, 6)]
        [InlineData(-1f, 1f, 7)]
        public void Octants_from_north_clockwise(float dx, float dy, int oct) => Assert.Equal(oct, TrackedWayRules.Octant(dx, dy));

        [Fact]
        public void A_place_well_known_is_told_true()
        {
            var (line, known) = TrackedWayRules.Answer(TrackKind.Settlement, "Sargot", 0f, 5000f, 5f, "a few hours' march", 1f, 0.5, false, false, 0);
            Assert.True(known);
            Assert.Equal("Sargot lies north of here, a few hours' march.", line);
        }

        [Fact]
        public void A_liar_turns_it_round()
        {
            var (line, _) = TrackedWayRules.Answer(TrackKind.Settlement, "Sargot", 0f, 5000f, 5f, "a few hours' march", 1f, 0.5, true, false, 0);
            Assert.StartsWith("Sargot lies south of here", line);
        }

        [Fact]
        public void A_poor_memory_is_one_wind_off_and_hedged()
        {
            var (line, known) = TrackedWayRules.Answer(TrackKind.Marker, "The old mill", 5000f, 0f, 5f, "a few hours' march", 0.4f, 0.9, false, false, 0);
            Assert.True(known);
            Assert.True(line.StartsWith("The old mill lies north-east of here") || line.StartsWith("The old mill lies south-east of here"), line);
            Assert.EndsWith("Or so I'm told.", line);
        }

        [Fact]
        public void A_stranger_to_the_place_only_waves_that_way_unless_paid()
        {
            var (line, known) = TrackedWayRules.Answer(TrackKind.Settlement, "Ortysia", -9000f, 0f, 9f, "half a day's march", 0.1f, 0.05, false, false, 0);
            Assert.False(known);
            Assert.Contains("west", line);
            var (paidLine, paidKnown) = TrackedWayRules.Answer(TrackKind.Settlement, "Ortysia", -9000f, 0f, 9f, "half a day's march", 1f, 0.05, false, true, 0);
            Assert.True(paidKnown);
            Assert.Equal("Ortysia lies west of here, half a day's march.", paidLine);
        }

        [Fact]
        public void A_man_far_beyond_word_is_not_known_here()
        {
            var (line, known) = TrackedWayRules.Answer(TrackKind.Hero, "Lord Ismund", 0f, 30000f, 30f, "a day's march", 1f, 0.1, false, false, 0);
            Assert.False(known);
            Assert.Contains("Lord Ismund", line);
            Assert.DoesNotContain("north", line);
        }

        [Fact]
        public void A_party_within_word_rode_off_that_way()
        {
            var (line, known) = TrackedWayRules.Answer(TrackKind.Party, "Bandits of the hills", 6000f, 0f, 6f, "a few hours' march", 1f, 0.1, false, false, 0);
            Assert.True(known);
            Assert.Equal("Bandits of the hills? Rode off to the east a few hours ago.", line);
        }

        [Fact]
        public void An_army_marched_and_is_heard_of_further()
        {
            Assert.True(TrackedWayRules.HeardOfKm(TrackKind.Army) > TrackedWayRules.HeardOfKm(TrackKind.Party));
            var (line, known) = TrackedWayRules.Answer(TrackKind.Army, "The king's host", 0f, -30000f, 30f, "a day's march", 1f, 0.1, false, false, 0);
            Assert.True(known);
            Assert.Contains("Marched off to the south", line);
        }

        [Fact]
        public void A_man_close_by_is_hereabouts()
        {
            var (line, known) = TrackedWayRules.Answer(TrackKind.Hero, "Arwen", 100f, 100f, 0.14f, "just over the next rise", 1f, 0.1, false, false, 1);
            Assert.True(known);
            Assert.Equal("Arwen is hereabouts still.", line);
        }

        [Fact]
        public void Places_are_always_known_of_and_moving_things_only_within_word()
        {
            Assert.False(TrackedWayRules.Moves(TrackKind.Settlement));
            Assert.False(TrackedWayRules.Moves(TrackKind.Marker));
            Assert.True(TrackedWayRules.Moves(TrackKind.Hero));
            Assert.Equal(float.MaxValue, TrackedWayRules.HeardOfKm(TrackKind.Settlement));
        }

        [Theory]
        [InlineData(2f, "not an hour since")]
        [InlineData(10f, "a few hours ago")]
        [InlineData(30f, "earlier today")]
        [InlineData(80f, "yesterday")]
        [InlineData(200f, "some days ago")]
        public void When_it_passed(float km, string ago) => Assert.Equal(ago, TrackedWayRules.Ago(km));

        [Fact]
        public void A_thing_with_no_name_is_that()
        {
            var (line, _) = TrackedWayRules.Answer(TrackKind.Other, null, 0f, 100f, 0.1f, "just over the next rise", 1f, 0.1, false, false, 0);
            Assert.StartsWith("That lies north of here", line);
        }
    }
}
