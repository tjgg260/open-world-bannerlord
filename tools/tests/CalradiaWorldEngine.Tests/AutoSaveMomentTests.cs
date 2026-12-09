using CalradiaWorldEngine.Gameplay.Save;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D064: when a due autosave is made (autosave_wait_menus_s).</summary>
    public class AutoSaveMomentTests
    {
        [Fact]
        public void OffIsTodaysRule()
        {
            Assert.True(AutoSaveMoment.Now(waitMenu: true, returning: false, dueForS: 0, waitMenusS: 0f));
            Assert.True(AutoSaveMoment.Now(waitMenu: false, returning: true, dueForS: 0, waitMenusS: 0f));    // the walk-in to Sargot: saved at once
            Assert.False(AutoSaveMoment.Now(waitMenu: false, returning: false, dueForS: 9999, waitMenusS: 0f)); // walking: never
        }

        [Fact]
        public void OnWaitsForAWaitMenu()
        {
            Assert.False(AutoSaveMoment.Now(waitMenu: false, returning: true, dueForS: 5, waitMenusS: 600f));   // control back: no freeze
            Assert.True(AutoSaveMoment.Now(waitMenu: true, returning: false, dueForS: 5, waitMenusS: 600f));    // resting: saved
            Assert.False(AutoSaveMoment.Now(waitMenu: false, returning: false, dueForS: 5000, waitMenusS: 600f)); // walking: never, however long
        }

        [Fact]
        public void OnFallsBackToTheReturnAfterTheWait()
        {
            Assert.False(AutoSaveMoment.Now(waitMenu: false, returning: true, dueForS: 599.9, waitMenusS: 600f));
            Assert.True(AutoSaveMoment.Now(waitMenu: false, returning: true, dueForS: 600, waitMenusS: 600f));
        }

        // autosave_calm_late_s (D087): no menu ever comes in valley play.

        [Fact]
        public void CalmLateOffKeepsTodaysRule()
        {
            Assert.False(AutoSaveMoment.NowOrCalm(false, false, 5000, 600f, calm: true, fieldJustClosed: true, lateS: 0f));
            Assert.True(AutoSaveMoment.NowOrCalm(true, false, 5, 600f, calm: false, fieldJustClosed: false, lateS: 0f));
        }

        [Fact]
        public void CalmLateSavesWhenTheFieldIsBroughtIn()
        {
            Assert.True(AutoSaveMoment.NowOrCalm(false, false, 30, 600f, calm: true, fieldJustClosed: true, lateS: 900f));
            Assert.False(AutoSaveMoment.NowOrCalm(false, false, 30, 600f, calm: true, fieldJustClosed: false, lateS: 900f));
        }

        [Fact]
        public void CalmLateSavesAtAnyCalmFrameOnceLate()
        {
            Assert.False(AutoSaveMoment.NowOrCalm(false, false, 899.9, 600f, calm: true, fieldJustClosed: false, lateS: 900f));
            Assert.True(AutoSaveMoment.NowOrCalm(false, false, 900, 600f, calm: true, fieldJustClosed: false, lateS: 900f));
        }

        [Fact]
        public void CalmLateNeverSavesInAFightOrWithTheFieldOpen()
        {
            // (calm = false: a fight, an encounter, a menu, a talk, or the field of bodies open -- the audit's refused save)
            Assert.False(AutoSaveMoment.NowOrCalm(false, false, 5000, 600f, calm: false, fieldJustClosed: true, lateS: 900f));
            Assert.False(AutoSaveMoment.NowOrCalm(false, false, 5000, 600f, calm: false, fieldJustClosed: false, lateS: 900f));
        }

        [Fact]
        public void CalmLateKeepsTheMenuMoments()
        {
            Assert.True(AutoSaveMoment.NowOrCalm(true, false, 1, 600f, calm: false, fieldJustClosed: false, lateS: 900f));
            Assert.True(AutoSaveMoment.NowOrCalm(false, true, 600, 600f, calm: false, fieldJustClosed: false, lateS: 900f));
        }
    }
}
