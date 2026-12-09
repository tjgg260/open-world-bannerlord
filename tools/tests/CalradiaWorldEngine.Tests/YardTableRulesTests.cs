using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>alive_tavern_yard: where the drinkers' table may stand before a shut door (run 20261124_163320: no ground for it at Sargot's).</summary>
    public class YardTableRulesTests
    {
        // Sargot's tavern door in the valley build and its outward direction (native_interiors_cwe_naval_rm89vc3.tsv; the door faces west into the house)
        private const float DoorX = 4344.551f, DoorY = 4370.304f, OutX = 0.989f, OutY = -0.146f;

        [Fact]
        public void TheCandidatesAreTheSameListEveryTimeBestFirstAndClearOfTheBoardTable()
        {
            var a = YardTableRules.Candidates();
            var b = YardTableRules.Candidates();
            Assert.Equal(a.Select(c => (c[0], c[1])).ToList(), b.Select(c => (c[0], c[1])).ToList());
            Assert.True(a.Count >= 40);
            foreach (float[] c in a)
            {
                float df = c[0] - YardTableRules.BoardF, ds = c[1] - YardTableRules.BoardS;
                Assert.True(Math.Sqrt(df * df + ds * ds) >= YardTableRules.Clearance, $"candidate ({c[0]}, {c[1]}) is on the board table");
            }
            float Cost(float[] c) => Math.Abs(c[0] - 7f) + 0.6f * Math.Abs(c[1]);
            for (int i = 1; i < a.Count; i++) Assert.True(Cost(a[i - 1]) <= Cost(a[i]) + 1e-4f);
            Assert.True(a[0][0] >= 6f && a[0][0] <= 9f && Math.Abs(a[0][1]) >= 2f);   // about 7 m out, off the door's axis
        }

        [Fact]
        public void WithGroundEverywhereTheBestCandidateIsTaken()
        {
            Assert.True(YardTableRules.Pick(DoorX, DoorY, OutX, OutY, (x, y) => true, out float x1, out float y1, out int tested, out int mid));
            var best = YardTableRules.Candidates()[0];
            var want = YardTableRules.At(DoorX, DoorY, OutX / 0.99999f, OutY / 0.99999f, best[0], best[1]);
            Assert.Equal(want.X, x1, 1);
            Assert.Equal(want.Y, y1, 1);
            Assert.Equal(1, tested);
            Assert.Equal(1, mid);
        }

        [Fact]
        public void AFootprintNeedsGroundAtItsMiddleItsTwoChairsAndTheStandingPlace()
        {
            // ground only at one small pocket, 3 m x 3 m, 9 m out and 4.5 m to the right: the table fits only if the pocket holds all four points
            var (px, py) = YardTableRules.At(DoorX, DoorY, OutX, OutY, 9f, -4.5f);
            bool Pocket(float x, float y) => Math.Abs(x - px) < 1.6f && Math.Abs(y - py) < 1.6f;
            bool found = YardTableRules.Pick(DoorX, DoorY, OutX, OutY, Pocket, out float tx, out float ty, out int tested, out int mid);
            Assert.True(found);
            Assert.True(Pocket(tx, ty));
            foreach ((float fx, float fy) in YardTableRules.Footprint(tx, ty, OutX, OutY)) Assert.True(Pocket(fx, fy));
            // a pocket too small for the chairs and the standing place is not ground for a table, though its middle is
            bool Tiny(float x, float y) => Math.Abs(x - px) < 0.4f && Math.Abs(y - py) < 0.4f;
            Assert.False(YardTableRules.Pick(DoorX, DoorY, OutX, OutY, Tiny, out _, out _, out int tested2, out int mid2));
            Assert.Equal(YardTableRules.Candidates().Count, tested2);
            Assert.True(mid2 >= 1);   // its middle had ground at the candidate on the pocket, and the log says so
        }

        [Fact]
        public void NoGroundAtAllIsNoTable()
        {
            Assert.False(YardTableRules.Pick(DoorX, DoorY, OutX, OutY, (x, y) => false, out _, out _, out int tested, out int mid));
            Assert.Equal(YardTableRules.Candidates().Count, tested);
            Assert.Equal(0, mid);
        }

        [Fact]
        public void TheFramePutsOutwardAndLeftWhereTheGameHasThem()
        {
            // outward east, left = north (TaleWorlds' LeftVec of (1,0) is (0,1)): f out is +x, s left is +y
            var p = YardTableRules.At(100f, 200f, 1f, 0f, 6f, 5f);
            Assert.Equal(106f, p.X, 3);
            Assert.Equal(205f, p.Y, 3);
            // the chairs lie on the side axis (to its left and right), the standing place out from the table
            var fp = YardTableRules.Footprint(0f, 0f, 1f, 0f);
            Assert.Contains(fp, q => Math.Abs(q.X) < 1e-4f && Math.Abs(q.Y - YardTableRules.ChairSide) < 1e-4f);
            Assert.Contains(fp, q => Math.Abs(q.X) < 1e-4f && Math.Abs(q.Y + YardTableRules.ChairSide) < 1e-4f);
            Assert.Contains(fp, q => Math.Abs(q.X - YardTableRules.StandOut) < 1e-4f && Math.Abs(q.Y) < 1e-4f);
        }

        [Fact]
        public void AFloorIsWhatLiesAtTheDoorsLevelNotAboveItNorFarBelow()
        {
            const float door = 87.913f;
            Assert.True(YardTableRules.IsFloor(door, door - 0.6f));    // a terrace's boards a little under the step (run 20261124_201538: platforms ~0.7 m under)
            Assert.True(YardTableRules.IsFloor(door, door));
            Assert.True(YardTableRules.IsFloor(door, door + 0.2f));
            Assert.False(YardTableRules.IsFloor(door, door + 0.6f));    // a table top or a barrel
            Assert.False(YardTableRules.IsFloor(door, door + 2.4f));    // a roof (the ray starts 2.0 m up)
            Assert.False(YardTableRules.IsFloor(door, door - 9.1f));    // the terrain far under a raised town (Sargot's centre terrain is ~9 m under the door)
            Assert.False(YardTableRules.IsFloor(door, float.NaN));      // the ray met nothing
            Assert.False(YardTableRules.IsFloor(float.NaN, door));
        }

        [Fact]
        public void ATerraceOverFarTerrainTakesATableThatTerrainAloneNeverWould()
        {
            // a raised terrace: boards 0.6 m under the door's level over a rectangle east of the door, a barrel (0.9 m high) at (6, 1.5) in the door's frame, and the
            // terrain 9 m under everywhere (what the first two tries of the yard read, run 20261124_201538: "navmesh 1 of 43, terrain 0 of 43")
            const float doorZ = 87.913f;
            bool Terrace(float x, float y) => x - DoorX > 2f && x - DoorX < 16f && Math.Abs(y - DoorY) < 12f;
            bool Barrel(float x, float y) => Math.Abs(x - (DoorX + 6f)) < 0.8f && Math.Abs(y - (DoorY + 1.5f)) < 0.8f;
            float Hit(float x, float y) => Barrel(x, y) ? doorZ + 0.9f : Terrace(x, y) ? doorZ - 0.6f : doorZ - 9f;
            Assert.False(YardTableRules.Pick(DoorX, DoorY, 1f, 0f, (x, y) => YardTableRules.IsFloor(doorZ, doorZ - 9f), out _, out _, out int tTerrain, out int mTerrain));
            Assert.Equal(YardTableRules.Candidates().Count, tTerrain);
            Assert.Equal(0, mTerrain);
            Assert.True(YardTableRules.Pick(DoorX, DoorY, 1f, 0f, (x, y) => YardTableRules.IsFloor(doorZ, Hit(x, y)), out float tx, out float ty, out _, out _));
            foreach ((float fx, float fy) in YardTableRules.Footprint(tx, ty, 1f, 0f))
            {
                Assert.True(Terrace(fx, fy));    // the whole table on the boards
                Assert.False(Barrel(fx, fy));    // and none of its places on the barrel
            }
        }

        [Fact]
        public void AnUnnormalisedOrEmptyOutwardIsHandled()
        {
            Assert.True(YardTableRules.Pick(0f, 0f, 3f, 0f, (x, y) => true, out float x1, out _, out _, out _));   // 3 along +x is still +x
            Assert.True(x1 > 0f);
            Assert.True(YardTableRules.Pick(0f, 0f, 0f, 0f, (x, y) => true, out _, out float y2, out _, out _));    // none: out is +y
            Assert.True(y2 > 0f);
        }
    }
}
