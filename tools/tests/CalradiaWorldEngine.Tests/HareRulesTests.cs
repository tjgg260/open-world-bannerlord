using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>wildlife_hares' on path (vc14 item 15e): deer and boar take a hare's roll whenever no hare can be shown.</summary>
    public class HareRulesTests
    {
        [Fact]
        public void Hares_off_the_stand_ins_take_the_roll_as_before()
        {
            Assert.True(HareRules.StandInTakesRoll(openGame: true, haresOn: false, hareItemReady: false));
            Assert.True(HareRules.StandInTakesRoll(openGame: true, haresOn: false, hareItemReady: true));
        }

        [Fact]
        public void Hares_on_with_no_hare_in_the_game_the_plains_keep_their_deer_and_boar()
        {
            // The trap this fixes: on, with no cwe_hare (its clips are not in), the roll spawned nothing.
            Assert.True(HareRules.StandInTakesRoll(openGame: true, haresOn: true, hareItemReady: false));
        }

        [Fact]
        public void Hares_on_with_the_hare_ready_the_hare_keeps_its_roll()
        {
            Assert.False(HareRules.StandInTakesRoll(openGame: true, haresOn: true, hareItemReady: true));
        }

        [Fact]
        public void Without_the_open_game_no_stand_in()
        {
            Assert.False(HareRules.StandInTakesRoll(openGame: false, haresOn: false, hareItemReady: false));
            Assert.False(HareRules.StandInTakesRoll(openGame: false, haresOn: true, hareItemReady: false));
        }
    }
}
