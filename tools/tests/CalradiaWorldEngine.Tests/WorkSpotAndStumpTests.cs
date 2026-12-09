using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>vc12 run 20261130_071909's three failures, as rules: the native work spot's facing (woodchop's second go), the
    /// stump that streams with its cell (fell_tree's stump back), and the cell trees' trunk bodies (fell_tree's risk 6).</summary>
    public class WorkSpotAndStumpTests
    {
        // ---- the work spot: native starts its loop only for a user facing it ----

        [Fact]
        public void FacingMatchesNativesTest()
        {
            Assert.True(WorkSpotRules.FacingOk(1f, 0f, 1f, 0f));
            Assert.True(WorkSpotRules.FacingOk(2f, 0.1f, 1f, 0f));          // ~3 degrees, any length
            Assert.False(WorkSpotRules.FacingOk(1f, 0.2f, 1f, 0f));         // ~11 degrees: native waits for ever
            Assert.False(WorkSpotRules.FacingOk(-1f, 0f, 1f, 0f));          // run 4's second go: his back to the log
            Assert.False(WorkSpotRules.FacingOk(0f, 0f, 1f, 0f));           // no facing at all
        }

        [Fact]
        public void FacingIsHeldUntilTheLoopPlays()
        {
            Assert.True(WorkSpotRules.HoldFacing(false, 0f));
            Assert.True(WorkSpotRules.HoldFacing(false, 2.9f));
            Assert.False(WorkSpotRules.HoldFacing(true, 0.5f));             // the loop plays: he turns as the clip does
            Assert.False(WorkSpotRules.HoldFacing(false, WorkSpotRules.HoldFacingSeconds));   // not for ever
        }

        [Fact]
        public void RetakenOnceWhenTheLoopNeverComes()
        {
            Assert.False(WorkSpotRules.Retake(true, false, 1.0f, false));   // too soon
            Assert.True(WorkSpotRules.Retake(true, false, 1.5f, false));
            Assert.False(WorkSpotRules.Retake(true, false, 2.5f, true));    // once a go
            Assert.False(WorkSpotRules.Retake(true, true, 2.5f, false));    // looping
            Assert.False(WorkSpotRules.Retake(false, false, 2.5f, false));  // got up: that is "got up", not a retake
            // the retake comes before the 3 s loop check gives up on the go
            Assert.True(WorkSpotRules.RetakeAfterSeconds < 3f);
        }

        // ---- blows from the hand's downswings (vc13 run 20261130_223601: one blow a pass of an ~80 s clip) ----

        /// <summary>A chop's hand height at time t: up to 1.9 m, down to 0.9 m at the log, a swing every period s (cosine), plus a
        /// little jitter.</summary>
        private static float Hand(float t, float period, float jitter = 0f) =>
            1.4f + 0.5f * (float)System.Math.Cos(2 * System.Math.PI * t / period) + jitter * (float)System.Math.Sin(t * 97f);

        private static int Count(WoodChopRules.SwingTracker s, float seconds, float period, float dt = 1f / 30f, float jitter = 0f)
        {
            int n = 0;
            for (float t = 0f; t < seconds; t += dt) if (s.Step(Hand(t, period, jitter), t)) n++;
            return n;
        }

        [Fact]
        public void EachDownswingIsABlow()
        {
            var s = new WoodChopRules.SwingTracker();
            int n = Count(s, 60f, 2f);
            Assert.Equal(WoodChopRules.SwingTracker.From.Hand, s.Source);
            Assert.InRange(n, 29, 30);                      // 30 swings in 60 s (the first may start mid-swing)
            var j = new WoodChopRules.SwingTracker();
            Assert.InRange(Count(j, 60f, 2f, jitter: 0.02f), 29, 30);   // 2 cm of jitter is not a blow
            var slow = new WoodChopRules.SwingTracker();
            Assert.InRange(Count(slow, 60f, 2f, dt: 1f / 12f), 29, 30); // a slow frame rate still sees each swing
        }

        [Fact]
        public void TheBlowRateMatchesTheTestsBand()
        {
            // things_woodchop wants a blow every 0.6-6 s; at 1.2-3 s a swing that is what the hand gives
            foreach (float period in new[] { 1.2f, 2f, 3f })
            {
                var s = new WoodChopRules.SwingTracker();
                int n = Count(s, 120f, period);
                float per = 120f / n;
                Assert.InRange(per, period * 0.95f, period * 1.1f);
            }
        }

        [Fact]
        public void SmallMovesAreNotBlows()
        {
            var s = new WoodChopRules.SwingTracker();
            int n = 0;
            for (float t = 0f; t < 20f; t += 1f / 30f)
                if (s.Step(1.2f + 0.1f * (float)System.Math.Sin(t * 3f), t)) n++;   // breathing, a fidget: 20 cm
            Assert.Equal(0, n);
            Assert.Equal(WoodChopRules.SwingTracker.From.Clip, s.Source);         // a still hand: the clip's rule after 4 s
        }

        [Fact]
        public void ASlowStartThenSwingsTakesOverFromTheClip()
        {
            // vc15 run 20261202_090545 (fell_tree): native's 100 s clip opens slowly, the hand 0.29 m in its first 4 s, so the go went
            // to the clip's rule; then it swings (~6.5 s a blow in woodchop's go). The hand must take over: blows, not 1 in 120 s.
            var s = new WoodChopRules.SwingTracker();
            int n = 0;
            for (float t = 0f; t < 120f; t += 1f / 30f)
            {
                float z = t < 6f ? 1.2f + 0.145f * (float)System.Math.Sin(t * 1.3f)   // the lead-in: 0.29 m of movement
                                 : Hand(t - 6f, 6.5f);                              // then a swing every 6.5 s
                if (s.Step(z, t)) n++;
                if (t > 4.1f && t < 5.9f) Assert.Equal(WoodChopRules.SwingTracker.From.Clip, s.Source);
            }
            Assert.Equal(WoodChopRules.SwingTracker.From.Hand, s.Source);
            Assert.InRange(n, 16, 18);                     // (120 - 6) / 6.5 = 17.5 swings
            Assert.True(n >= FellingRules.BlowsToFell(18f), "vc15's 18 m pine falls inside fell_tree's 120 s");
        }

        [Fact]
        public void NoSkeletonFallsBackToTheClip()
        {
            var s = new WoodChopRules.SwingTracker();
            Assert.False(s.Step(float.NaN, 0f));
            Assert.Equal(WoodChopRules.SwingTracker.From.Deciding, s.Source);
            Assert.False(s.Step(float.NaN, WoodChopRules.SwingTracker.StillSeconds));
            Assert.Equal(WoodChopRules.SwingTracker.From.Clip, s.Source);
        }

        [Fact]
        public void NoFreeBlowOnTakingThePointAndNoneTooClose()
        {
            var s = new WoodChopRules.SwingTracker();
            Assert.False(s.Step(0.9f, 0f));    // taken with the hand already low: no blow until a real swing
            Assert.False(s.Step(1.0f, 0.1f));
            Assert.False(s.Step(1.9f, 0.5f));
            Assert.False(s.Step(0.9f, 0.8f));
            Assert.True(s.Step(1.0f, 0.9f));   // down a metre and back up: a blow
            Assert.False(s.Step(1.6f, 1.0f));
            Assert.False(s.Step(0.9f, 1.1f));
            Assert.False(s.Step(1.0f, 1.2f));  // a second bottom 0.3 s later: inside the 0.45 s gap, not a blow
            s.Reset();
            Assert.Equal(WoodChopRules.SwingTracker.From.Deciding, s.Source);
        }

        // ---- the stump streams with its cell ----

        private static FellingRules.StumpMove Step(bool has, bool cells, bool cellIn, bool regrown, bool hidden, float m) =>
            FellingRules.StumpStep(has, cells, cellIn, regrown, hidden, m);

        [Fact]
        public void StumpComesBackWithItsCellInView()
        {
            // run 4: back 40 m off, the cell in, the camera saying "seen": the stump comes back with its cell all the same
            Assert.Equal(FellingRules.StumpMove.Place, Step(false, true, true, false, false, 40f));
            Assert.Equal(FellingRules.StumpMove.Place, Step(false, true, true, false, false, 900f));   // cells come in far off
            Assert.Equal(FellingRules.StumpMove.Keep, Step(false, true, false, false, true, 40f));    // cell not in: no stump yet
            Assert.Equal(FellingRules.StumpMove.Keep, Step(false, true, true, true, true, 40f));      // regrown: the tree is back
        }

        [Fact]
        public void StumpGoesWithItsCellUnseen()
        {
            Assert.Equal(FellingRules.StumpMove.Keep, Step(true, true, true, false, true, 900f));     // cell in: stays
            Assert.Equal(FellingRules.StumpMove.Keep, Step(true, true, true, true, true, 40f));       // regrown, cell in: stays till it goes
            Assert.Equal(FellingRules.StumpMove.Remove, Step(true, true, false, false, true, 300f));
            Assert.Equal(FellingRules.StumpMove.Remove, Step(true, true, false, false, false, 1600f)); // far: gone even "seen"
            Assert.Equal(FellingRules.StumpMove.Keep, Step(true, true, false, false, false, 300f));   // in view: waits
        }

        [Fact]
        public void WithoutTheCellStreamerTheOldRule()
        {
            Assert.Equal(FellingRules.StumpMove.Place, Step(false, false, false, false, true, 200f));
            Assert.Equal(FellingRules.StumpMove.Keep, Step(false, false, false, false, false, 200f));
            Assert.Equal(FellingRules.StumpMove.Keep, Step(false, false, false, false, true, 400f));
            Assert.Equal(FellingRules.StumpMove.Remove, Step(true, false, false, false, true, 600f));
            Assert.Equal(FellingRules.StumpMove.Remove, Step(true, false, false, true, true, 100f));
            Assert.Equal(FellingRules.StumpMove.Keep, Step(true, false, false, false, true, 100f));
        }

        [Fact]
        public void StumpNeverFlickers()
        {
            // a stump placed by a step is kept by the very next step with the same inputs, in every case
            foreach (bool cells in new[] { false, true })
            foreach (bool cellIn in new[] { false, true })
            foreach (bool regrown in new[] { false, true })
            foreach (bool hidden in new[] { false, true })
            foreach (float m in new[] { 10f, 200f, 400f, 900f })
            {
                if (Step(false, cells, cellIn, regrown, hidden, m) != FellingRules.StumpMove.Place) continue;
                Assert.Equal(FellingRules.StumpMove.Keep, Step(true, cells, cellIn, regrown, hidden, m));
            }
        }

        // ---- trunk bodies for the managers' cell trees ----

        [Fact]
        public void TrunkBodyScaleSteps()
        {
            Assert.Equal(1.0f, TreeBodyRules.Scale(1.04f), 3);
            Assert.Equal(1.2f, TreeBodyRules.Scale(1.11f), 3);
            Assert.Equal(0.4f, TreeBodyRules.Scale(0.1f), 3);   // the floor
            Assert.Equal(1.6f, TreeBodyRules.Scale(1.58f), 3);
        }

        [Fact]
        public void CellsNearTheReachAreRead()
        {
            float reach = 80f * 1.15f;
            Assert.True(TreeBodyRules.RowNear(0f, reach));
            Assert.True(TreeBodyRules.RowNear(reach + 181f, reach));   // a 256 m cell's corner can still be within the reach
            Assert.False(TreeBodyRules.RowNear(reach + 183f, reach));
        }
    }
}
