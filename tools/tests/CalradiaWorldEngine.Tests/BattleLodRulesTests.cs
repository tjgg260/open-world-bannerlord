using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.BattleLodRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>battle_lod (vc14): who is made coarse or full, and how few live render records are rebuilt a frame
    /// (tools/re/BATTLE_LOD_RE.md: the 10-25 crash was a burst of rebuilds of live records).</summary>
    public class BattleLodRulesTests
    {
        private const float Far2 = 160f * 160f, Near2 = 90f * 90f;

        [Theory]
        [InlineData(Untouched, 200f, true, Change.ToCoarse)]
        [InlineData(Restored, 200f, true, Change.ToCoarse)]
        [InlineData(Coarse, 200f, true, Change.None)]          // already coarse
        [InlineData(Untouched, 120f, true, Change.None)]       // between near and far: left as it is
        [InlineData(Coarse, 120f, true, Change.None)]          // hysteresis: stays coarse until within near
        [InlineData(Coarse, 80f, true, Change.ToFull)]
        [InlineData(Coarse, 300f, false, Change.ToFull)]       // the mission is no longer big: everyone back
        [InlineData(Untouched, 300f, false, Change.None)]      // not big: never made coarse
        [InlineData(Untouched, 50f, true, Change.None)]        // never forced to full unless made coarse here
        [InlineData(Restored, 50f, true, Change.None)]
        public void Decide_by_distance_and_state(byte state, float dist, bool big, Change want) =>
            Assert.Equal(want, Decide(state, dist * dist, Far2, Near2, big));

        [Theory]
        [InlineData(160f, 90f, 90f)]
        [InlineData(100f, 95f, 90f)]     // near kept 10 m inside far
        [InlineData(40f, 90f, 30f)]
        [InlineData(25f, 90f, 20f)]      // never under 20 m
        public void Near_keeps_hysteresis(float far, float near, float want) => Assert.Equal(want, Near(far, near));

        [Fact]
        public void At_most_two_changes_a_frame()
        {
            Assert.True(MayChange(0, true, true));
            Assert.True(MayChange(MaxSetsPerFrame - 1, true, true));
            Assert.False(MayChange(MaxSetsPerFrame, true, true));
            Assert.True(MaxSetsPerFrame <= 2);
        }

        [Fact]
        public void Never_on_an_unsettled_agent_or_one_without_a_skeleton()
        {
            Assert.False(MayChange(0, false, true));
            Assert.False(MayChange(0, true, false));
        }

        [Fact]
        public void A_whole_field_turns_coarse_in_seconds_not_one_frame()
        {
            // 2000 men all past far, all settled: changes per frame never pass the budget, and all are done within ~17 s at 60 fps.
            var state = new byte[2000];
            int frames = 0, cursor = 0, done = 0;
            while (done < 2000 && frames < 100000)
            {
                int sets = 0;
                for (int k = 0; k < VisitsPerFrame && sets < MaxSetsPerFrame; k++)
                {
                    if (cursor >= state.Length) cursor = 0;
                    int i = cursor++;
                    if (Decide(state[i], 300f * 300f, Far2, Near2, true) != Change.ToCoarse) continue;
                    Assert.True(MayChange(sets, true, true));
                    sets++;
                    state[i] = Coarse;
                    done++;
                }
                Assert.True(sets <= MaxSetsPerFrame);
                frames++;
            }
            Assert.Equal(2000, done);
            Assert.InRange(frames, 2000 / MaxSetsPerFrame, 60 * 17);
        }
    }
}
