using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125 (the valley RPG brief): the woods mask the wildlife planner reads, and when wolves are abroad.</summary>
    public class LandWoodsTests
    {
        // a 4 x 3 mask of 25 m cells: woods in the two middle columns of the first two rows
        private static readonly string[] Lines = { "# land_woods v1 cell=25 cols=4 rows=3", "0110", "0110", "0000" };

        [Fact]
        public void ARowIsAStripOfYAndAColumnOfX()
        {
            LandWoods w = LandWoods.Read(Lines);
            Assert.Empty(w.Problems);
            Assert.Equal(4, w.Closed);
            Assert.True(w.At(30f, 10f));          // column 1, row 0
            Assert.True(w.At(60f, 40f));          // column 2, row 1
            Assert.False(w.At(10f, 10f));         // column 0
            Assert.False(w.At(30f, 60f));         // row 2
            Assert.False(w.At(-1f, 10f));         // off the mask
            Assert.False(w.At(30f, 500f));
        }

        [Fact]
        public void TheShareAroundAPointCountsWholeCellsAndOffMaskIsNotWood()
        {
            LandWoods w = LandWoods.Read(Lines);
            Assert.Equal(1f, w.Fraction(50f, 25f, 20f), 3);       // cells 1-2, rows 0-1 are all wood
            Assert.Equal(0f, w.Fraction(12f, 62f, 10f), 3);
            Assert.Equal(4f / 36f, w.Fraction(50f, 25f, 60f), 3);  // a wider square takes in the open and the off-mask cells: 4 of 36
            Assert.Equal(0f, w.Fraction(5000f, 5000f, 100f), 3);
            Assert.Equal(0f, new LandWoods().Fraction(1f, 1f, 10f));
        }

        [Fact]
        public void AFileThatIsNotAMaskIsSaidAndHoldsNothing()
        {
            Assert.Contains(LandWoods.Read(new[] { "0110" }).Problems, p => p.Contains("no header"));
            Assert.Contains(LandWoods.Read(new[] { "# land_woods v1 cell=0 cols=4 rows=3" }).Problems, p => p.Contains("needs cell"));
            Assert.Contains(LandWoods.Read(new[] { "# land_woods v1 cell=25 cols=4 rows=3", "0110" }).Problems, p => p.Contains("1 rows of the header's 3"));
            LandWoods odd = LandWoods.Read(new[] { "# land_woods v1 cell=25 cols=4 rows=2", "01x0", "011" });
            Assert.Contains(odd.Problems, p => p.Contains("not 0 or 1"));
            Assert.Contains(odd.Problems, p => p.Contains("row 1 has 3 cells"));
            Assert.Contains(LandWoods.Read(new[] { "# land_woods v1 cell=25 cols=4 rows=1", "0110", "0110" }).Problems, p => p.Contains("more rows"));
        }

        // a 6 x 6 mask of 10 m cells: a stand of 3 x 3 at columns 3-5, rows 0-2, and a stray cell at column 0, row 5
        private static readonly string[] Stand = { "# land_woods v1 cell=10 cols=6 rows=6", "000111", "000111", "000111", "000000", "000000", "100000" };

        [Fact]
        public void TheNearestStandIsAStandAndNotAStrayCell()
        {
            LandWoods w = LandWoods.Read(Stand);
            Assert.Empty(w.Problems);
            Assert.True(w.Nearest(5f, 55f, 500f, out float x, out float y, out float d));
            Assert.True(x > 30f && y < 30f, $"{x},{y}");             // the stand, 55 m away in rows, not the stray cell at (5, 55)
            Assert.True(d > 30f);
            Assert.True(w.Nearest(45f, 15f, 5f, out x, out y, out d));   // inside it: its middle cell
            Assert.Equal(45f, x, 3);
            Assert.Equal(15f, y, 3);
            Assert.Equal(0f, d, 3);
            Assert.False(w.Nearest(5f, 55f, 20f, out _, out _, out _));  // out of reach
            Assert.False(new LandWoods().Nearest(1f, 1f, 100f, out _, out _, out _));
            Assert.True(w.Nearest(5f, 55f, 500f, out float sx, out float sy, out _, 0));
            Assert.Equal(5f, sx, 3);                                  // with no stand asked of it the stray cell is the nearest
            Assert.Equal(55f, sy, 3);
        }

        [Fact]
        public void WaterIsTheEdgeOfARibbonOrABodyOfWater()
        {
            var w = new LandWater();
            w.AddRibbon("0\t6\t0\t100.0\t200.0\t20.0\t0\t0\t0\t0");        // a 20 m wide cross-section at (100, 200)
            w.AddRibbon("# a comment");
            w.AddRibbon("bad row");
            w.AddPlane("1000\t1000\t60.0\t100\t80");                          // a pond 100 x 80 about (1000, 1000)
            w.AddPlane("x\ty");
            Assert.True(w.Count >= 7);
            Assert.True(w.Nearest(100f, 260f, 200f, out float x, out float y, out float d));
            Assert.Equal(100f, x, 3);
            Assert.Equal(200f, y, 3);
            Assert.Equal(50f, d, 3);                                   // 60 m to its middle less its half width of 10
            Assert.True(w.Nearest(1000f, 1000f, 10f, out _, out _, out d));
            Assert.Equal(0f, d, 3);                                    // in the pond
            Assert.False(w.Nearest(500f, 500f, 300f, out _, out _, out _));
            Assert.False(new LandWater().Nearest(0f, 0f, 1000f, out _, out _, out _));
        }

        [Fact]
        public void AWoodsOrWaterConditionIsAMetresDistanceKnownInPlay()
        {
            LandPlace p = LandPlaceTable.Read(new[] { "# id\tkind\tx\ty\tz\tfate\tbuilt", "c\tcottage\t1\t2\t3\tlived_in\t1" }).Get("c");
            PlaceCondition near = PlaceCondition.Parse("woods<=900;fate=lived_in;built>=1", out string error);
            Assert.Null(error);
            Assert.True(near.Holds(p, n => n == "woods" ? 400f : (float?)null));
            Assert.False(near.Holds(p, n => n == "woods" ? 1200f : (float?)null));
            Assert.False(near.Holds(p, n => (float?)null));            // no woods table: never true
            Assert.False(near.Holds(p));                                // asked of no moment at all
            Assert.True(PlaceCondition.Parse("water<=350", out _).Asks("water"));
        }

        [Fact]
        public void WolvesAreAbroadAtNightAndAtDuskOnlyAmongTreesWhenAsked()
        {
            Assert.True(WolfHours.MayRoll(22f, false, 0f));
            Assert.True(WolfHours.MayRoll(3f, false, 0f));
            Assert.False(WolfHours.MayRoll(19.5f, false, 1f));      // native: not before 21
            Assert.True(WolfHours.MayRoll(19.5f, true, 0.6f));      // dusk, switch on, the trees close in
            Assert.False(WolfHours.MayRoll(19.5f, true, 0.1f));     // dusk in the open
            Assert.False(WolfHours.MayRoll(12f, true, 1f));
            Assert.False(WolfHours.MayRoll(5.5f, true, 1f));
        }

        [Fact]
        public void APackThatIsOutStaysTillDawnAndDuskIsItsOwnWhenAsked()
        {
            Assert.True(WolfHours.Stays(23f, false));
            Assert.False(WolfHours.Stays(20f, false));
            Assert.True(WolfHours.Stays(20f, true));
            Assert.False(WolfHours.Stays(6f, true));
            Assert.False(WolfHours.Stays(12f, true));
        }
    }
}
