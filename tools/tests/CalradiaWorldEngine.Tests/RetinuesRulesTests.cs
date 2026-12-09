using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_retinues: what Retinues is told about our mission (RetinuesRules).</summary>
    public class RetinuesRulesTests
    {
        [Fact]
        public void Retinues_is_told_only_when_the_truth_changes()
        {
            Assert.Equal(RetinuesRules.Pin.Keep, RetinuesRules.Next(false, false));
            Assert.Equal(RetinuesRules.Pin.Keep, RetinuesRules.Next(true, true));
            Assert.Equal(RetinuesRules.Pin.Combat, RetinuesRules.Next(true, false));   // a fight begins
            Assert.Equal(RetinuesRules.Pin.Peace, RetinuesRules.Next(false, true));    // and ends
        }

        [Fact]
        public void The_first_look_pins_the_state_it_finds()
        {
            Assert.Equal(RetinuesRules.Pin.Peace, RetinuesRules.Next(false, null));   // on the road: no combat, pinned so it cannot be recomputed from arena names
            Assert.Equal(RetinuesRules.Pin.Combat, RetinuesRules.Next(true, null));   // a fight already running at the load
        }
    }
}
