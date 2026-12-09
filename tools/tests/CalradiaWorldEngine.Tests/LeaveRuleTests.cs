using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.LeaveRule;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>siege_fades_safe: a rider our sieges send off never leaves his horse dropped under a fading rider (Native+0x6E6D4D).</summary>
    public class LeaveRuleTests
    {
        [Theory]
        // switch off: native's FadeOut(false, true) whatever the man (0.2 exactly)
        [InlineData(false, true, true, true, How.Native)]
        [InlineData(false, true, false, true, How.Native)]
        [InlineData(false, false, false, true, How.Native)]
        // on foot: nothing to drop, native's call
        [InlineData(true, false, true, true, How.Native)]
        [InlineData(true, false, false, false, How.Native)]
        // a rider nobody sees: rider and horse at once
        [InlineData(true, true, true, true, How.Together)]
        // a rider in view with no tick to send his horse later: at once too, never the rider alone
        [InlineData(true, true, false, false, How.Together)]
        // a rider in view with PartyPresence's tick: the slow fade, horse kept under him
        [InlineData(true, true, false, true, How.KeepHorse)]
        public void Chooses(bool on, bool liveMount, bool unseen, bool horseTick, How want) =>
            Assert.Equal(want, Choose(on, liveMount, unseen, horseTick));

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void A_switched_on_rider_never_goes_the_native_way(bool unseen, bool horseTick) =>
            Assert.NotEqual(How.Native, Choose(true, true, unseen, horseTick));
    }
}
