using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The R-125 crash (run 20261124_163320): which riderless mounts leave, and that native never fades one inside its parallel tick at 1.</summary>
    public class LooseMountRuleTests
    {
        [Theory]
        // running, retreating, canWander, wandering, player's, scout's, hidden -> leaves
        [InlineData(false, false, true, true, false, false, true, true)]      // a loose horse wandering behind the camera
        [InlineData(false, false, true, true, false, false, false, false)]    // the same in view: it stays (no horse vanishing in view)
        [InlineData(false, false, false, true, false, false, true, false)]    // our animals: CanWander cleared at their spawn, so never by wandering
        [InlineData(true, false, false, false, false, false, true, true)]     // a hurt beast running off, out of sight
        [InlineData(false, true, false, false, false, false, true, true)]     // retreating
        [InlineData(true, false, true, true, true, false, true, false)]       // the player's own horse waits
        [InlineData(true, false, true, true, false, true, true, false)]       // a fallen scout's horse comes home
        [InlineData(false, false, true, false, false, false, true, false)]    // a wanderer standing still
        public void ARiderlessMountLeavesByNativesTestAndOurs(bool running, bool retreating, bool canWander, bool wandering, bool players, bool scouts, bool hidden, bool leaves)
        {
            Assert.Equal(leaves, LooseMountRule.MayLeave(running, retreating, canWander, wandering, players, scouts, hidden));
        }

        [Fact]
        public void AtOneNativeIsNeverToldYesSoNothingLeavesInsideTheParallelTick()
        {
            Assert.False(LooseMountRule.NativeMay(true, true));
            Assert.False(LooseMountRule.NativeMay(true, false));
            Assert.True(LooseMountRule.NativeMay(false, true));     // 0: as before
            Assert.False(LooseMountRule.NativeMay(false, false));
        }

        [Fact]
        public void TheReachIsNativesFormula()
        {
            // CommonAIComponent: _fadeOutTimer.Duration * Velocity.AsVec2.LengthSquared + 2f * Monster.BodyCapsuleRadius
            Assert.Equal(0.5f * 16f + 2f * 0.4f, LooseMountRule.ReachSquared(0.5f, 16f, 0.4f), 4);
            Assert.Equal(0.8f, LooseMountRule.ReachSquared(0.5f, 0f, 0.4f), 4);      // standing still: the capsule alone
        }

        [Fact]
        public void ItLeavesAtItsRetreatPointOrOutsideTheBoundariesOrNearOne()
        {
            float reach = 9f;
            Assert.True(LooseMountRule.AtEdge(true, 4f, 4f, true, 1000f, reach));      // at its retreat point
            Assert.False(LooseMountRule.AtEdge(true, 4f, 100f, true, 1000f, reach));   // over it in the plane, far below on the ground
            Assert.False(LooseMountRule.AtEdge(false, 0f, 0f, true, 1000f, reach));    // no retreat point, well inside
            Assert.True(LooseMountRule.AtEdge(false, 0f, 0f, false, 1000f, reach));    // outside the boundaries (the open world's case)
            Assert.True(LooseMountRule.AtEdge(false, 0f, 0f, true, 4f, reach));        // near the closest boundary
        }

        /// <summary>
        /// Why the fade must not happen inside the parallel tick: native's AgentTickMT walks AllAgents by index, in slices, while an agent that leaves
        /// is taken out of the same list (Mission.OnAgentDeleted: _allAgents.Remove). A model of that walk, removal in the middle of a slice: an agent
        /// is skipped and the one that left was already handed to a slice that ticks it after it is gone. With the removal after the walk, every agent
        /// is ticked once and none after it left.
        /// </summary>
        [Fact]
        public void RemovingInsideTheIndexWalkTicksAGoneAgentOrSkipsOneAndRemovingAfterItDoesNeither()
        {
            (int ticked, int skipped, int afterGone) Walk(bool removeInside)
            {
                var all = new List<string> { "a", "b", "c", "d", "e", "f" };
                var gone = new HashSet<string>();
                var seen = new HashSet<string>();
                int count = all.Count, afterGoneTicks = 0;
                // two slices, [0,3) and [3,6), the second one's first read taken before the first slice's removal
                string heldBySecond = all[3];                      // "d", read by the second slice
                for (int i = 0; i < 3; i++)
                {
                    string x = all[i];
                    seen.Add(x);
                    if (removeInside && x == "b") { all.Remove("d"); gone.Add("d"); }   // b's tick fades d, which goes at once
                }
                for (int i = 3; i < count; i++)
                {
                    string x = i == 3 ? heldBySecond : i < all.Count ? all[i] : null;
                    if (x == null) continue;
                    if (gone.Contains(x)) afterGoneTicks++;
                    seen.Add(x);
                }
                if (!removeInside) { all.Remove("d"); gone.Add("d"); }   // the main tick fades it after the walk
                int skippedCount = 0;
                foreach (string x in new[] { "a", "b", "c", "d", "e", "f" }) if (!seen.Contains(x)) skippedCount++;
                return (seen.Count, skippedCount, afterGoneTicks);
            }
            var inside = Walk(true);
            Assert.Equal(1, inside.afterGone);     // d ticked after it left: the crash
            Assert.Equal(1, inside.skipped);       // and e skipped this frame
            var after = Walk(false);
            Assert.Equal(0, after.afterGone);
            Assert.Equal(0, after.skipped);
            Assert.Equal(6, after.ticked);
        }
    }
}
