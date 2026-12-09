using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>rumour_pins_once (D088): the patrons' told places are the pins on the map.</summary>
    public class PinRulesTests
    {
        private static readonly List<(float X, float Y)> Pins = new List<(float X, float Y)> { (100f, 100f), (5000f, 2000f) };

        [Fact]
        public void A_pin_on_the_spot_counts()
        {
            Assert.True(PinRules.IsPinned(Pins, 100f, 100f));
            Assert.True(PinRules.IsPinned(Pins, 120f, 110f));   // 22 m off: the same spot
            Assert.False(PinRules.IsPinned(Pins, 130f, 100f));  // 30 m off: another spot
        }

        [Fact]
        public void No_pins_no_spot()
        {
            Assert.False(PinRules.IsPinned(new List<(float X, float Y)>(), 100f, 100f));
            Assert.False(PinRules.IsPinned(null, 100f, 100f));
        }

        [Fact]
        public void Told_is_the_pinned_places_and_only_them()
        {
            var places = new List<(string Id, float X, float Y)> { ("shrine_1", 100f, 105f), ("ruin_2", 800f, 800f), ("cairn_3", 5010f, 1990f) };
            var told = new HashSet<string> { "ruin_2", "from_another_save" };
            PinRules.ToldFromPins(places, Pins, told);
            Assert.Equal(new HashSet<string> { "shrine_1", "cairn_3" }, told);
        }

        [Fact]
        public void A_relaunch_with_the_same_pins_tells_the_same_places_as_told()
        {
            // The session memory is gone after a relaunch; the saved pins give the same answer.
            var places = new List<(string Id, float X, float Y)> { ("shrine_1", 100f, 100f), ("ruin_2", 800f, 800f) };
            var first = new HashSet<string>();
            PinRules.ToldFromPins(places, Pins, first);
            var again = new HashSet<string>();
            PinRules.ToldFromPins(places, Pins, again);
            Assert.Equal(first, again);
            Assert.Single(again);
        }

        [Fact]
        public void No_places_clears_the_told()
        {
            var told = new HashSet<string> { "x" };
            PinRules.ToldFromPins(null, Pins, told);
            Assert.Empty(told);
        }
    }
}
