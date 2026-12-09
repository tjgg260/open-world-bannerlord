using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D162 (lip_sync_guard): a clip with a silent tail ends at its words, while its sound still plays, so the speaker's lips
    /// are let go before native can lose the sound (AmbientTalkRules.ClipOver).</summary>
    public class LipSyncGuardTests
    {
        [Fact]
        public void ANewClipEndsAtItsWordsWhileTheSilenceStillPlays()
        {
            Assert.False(AmbientTalkRules.ClipOver(2.0f, 2.4f, true, 0.15f));
            Assert.True(AmbientTalkRules.ClipOver(2.4f, 2.4f, true, 0.15f));    // the words are done; the sound (its tail) is alive
            Assert.True(AmbientTalkRules.ClipOver(3.9f, 2.4f, true, 0.15f));    // a 1.5 s frame later: still inside the 3 s tail
        }

        [Fact]
        public void AStoppedSoundIsOverEvenBeforeItsWords()
        {
            Assert.True(AmbientTalkRules.ClipOver(1.0f, 2.4f, false, 0.15f));
            Assert.False(AmbientTalkRules.ClipOver(0.1f, 2.4f, false, 0.15f));  // just started: not yet heard as playing
        }

        [Fact]
        public void AnOldClipEndsWhenItsSoundStops()
        {
            Assert.False(AmbientTalkRules.ClipOver(5f, 0f, true, 0.15f));
            Assert.False(AmbientTalkRules.ClipOver(0.1f, 0f, false, 0.15f));
            Assert.True(AmbientTalkRules.ClipOver(0.2f, 0f, false, 0.15f));
            Assert.True(AmbientTalkRules.ClipOver(0.7f, 0f, false, 0.6f));
        }
    }
}
