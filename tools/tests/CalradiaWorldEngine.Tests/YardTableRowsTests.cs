using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    public class YardTableRowsTests
    {
        private static readonly string[] File =
        {
            "# yard tables (planned from the navmesh) -- settlement location door_x door_y table_x table_y note",
            "",
            "town_V1\ttavern\t4344.551\t4370.304\t4350.2\t4364.8\tplanned",
            "town_V2\ttavern\t100.0\t200.0\t105.5\t203.25",
        };

        [Fact]
        public void RowsReadWithTheirDoorAndTable()
        {
            var bad = new List<string>();
            var rows = YardTableRows.Read(File, bad);
            Assert.Empty(bad);
            Assert.Equal(2, rows.Count);
            Assert.Equal("town_V1", rows[0].Settlement);
            Assert.Equal(4350.2f, rows[0].TableX, 3);
            Assert.Equal(203.25f, rows[1].TableY, 3);
        }

        [Fact]
        public void ARowIsMatchedByItsDoorNotItsName()
        {
            var rows = YardTableRows.Read(File, null);
            Assert.True(YardTableRows.TryFind(rows, 4344.551f, 4370.304f, out float x, out float y));
            Assert.Equal(4350.2f, x, 3);
            Assert.Equal(4364.8f, y, 3);
            Assert.True(YardTableRows.TryFind(rows, 4344.9f, 4370.5f, out _, out _));    // a few tenths off still the same door
            Assert.False(YardTableRows.TryFind(rows, 4346.5f, 4370.3f, out _, out _));   // a door that moved 2 m takes no stale row
            Assert.False(YardTableRows.TryFind(rows, 0f, 0f, out _, out _));
        }

        [Fact]
        public void BadLinesAreSaidAndSkipped()
        {
            var bad = new List<string>();
            var rows = YardTableRows.Read(new[] { "town_V1\ttavern\t1\t2", "town_V1\ttavern\ta\t2\t3\t4", "town_V1\ttavern\t1\t2\t3\t4" }, bad);
            Assert.Single(rows);
            Assert.Equal(2, bad.Count);
            Assert.False(YardTableRows.TryFind(null, 1f, 2f, out _, out _));
        }

        [Fact]
        public void TheShippedValleyRowMatchesTheCatalogDoor()
        {
            // the vc5 catalog's town_V1 tavern door (native_interiors_cwe_naval_rm89vc3/vc5.tsv): the planned row (when the planner has written one) keys on it
            string path = System.IO.Path.Combine(System.AppContext.BaseDirectory, "yard_tables_cwe_naval_rm89vc5.tsv");
            if (!System.IO.File.Exists(path)) return;   // (no row planned yet)
            var bad = new List<string>();
            var rows = YardTableRows.Read(System.IO.File.ReadAllLines(path), bad);
            Assert.Empty(bad);
            Assert.True(YardTableRows.TryFind(rows, 4344.551f, 4370.304f, out _, out _));
        }
    }
}
