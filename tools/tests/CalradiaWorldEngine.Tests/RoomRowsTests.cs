using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>interiors_extra_rows (INTERIORS_IN_BUILDINGS.md; D021): the rooms table's reader, the extra file that only fills gaps, and Sargot's tavern row against its door.</summary>
    public class RoomRowsTests
    {
        private const string Lord = "town_V1\tlordshall\t4428.915\t4390.474\t95.111\t3.53900\t1.00\teuropean_castle_keep_a_l2_interior";
        private const string Arena = "town_V1\tarena\t4466.869\t4319.264\t89.428\t2.05090\t1.00\t-\tring=-19.53,3.61,0.778,20.0";
        private const string OwnTavern = "town_V1\ttavern\t4336.282\t4377.680\t90.622\t4.56582\t1.00\tvlandia_tavern_interior_a";
        private const string ExtraTavern = "town_V1\ttavern\t4341.824\t4370.604\t87.837\t1.43406\t1.00\tvlandia_tavern_interior_a";

        private static Dictionary<string, RoomRow> Read(bool ring, bool onlyNew, Dictionary<string, RoomRow> into, params string[] lines)
        {
            into = into ?? new Dictionary<string, RoomRow>();
            RoomRows.Read(lines, ring, into, onlyNew, null);
            return into;
        }

        [Fact]
        public void ARowIsReadWithItsSceneAndItsRing()
        {
            var t = Read(true, false, null, "# a header", "", Lord, Arena);
            Assert.Equal(2, t.Count);
            RoomRow l = t["town_V1|lordshall"];
            Assert.Equal(4428.915f, l.X);
            Assert.Equal(95.111f, l.Z);
            Assert.Equal(3.539f, l.Yaw);
            Assert.Equal("european_castle_keep_a_l2_interior", l.Scene);
            Assert.False(l.HasRing);
            RoomRow a = t["town_V1|arena"];
            Assert.Null(a.Scene);   // "-": the loader's own choice
            Assert.True(a.HasRing);
            Assert.Equal(new[] { -19.53f, 3.61f, 0.778f, 20f }, new[] { a.RingCx, a.RingCy, a.RingRatio, a.RingRMax });
        }

        [Fact]
        public void AnArenaRowWithoutTheRingSwitchStaysAPocket()
        {
            var t = Read(false, false, null, Lord, Arena);
            Assert.Equal(new[] { "town_V1|lordshall" }, t.Keys.ToArray());
        }

        [Fact]
        public void AnUnreadableRowIsNamedAndSkippedNotFatal()
        {
            var into = new Dictionary<string, RoomRow>();
            var bad = new List<string>();
            RoomRows.Read(new[] { "town_V1\ttavern\tx\t2\t3\t4\t1\ts", Lord, "town_V1\tarena\t1\t2\t3\t4\t1\t-\tring=1,2", "short\tline" }, true, into, false, bad);
            Assert.Equal(new[] { "town_V1|lordshall" }, into.Keys.ToArray());
            Assert.Equal(2, bad.Count);   // the bad number, and the ring column with too few numbers; a line with fewer than seven columns is not a row
        }

        [Fact]
        public void TheExtraFileOnlyFillsAGapAndTheWorldsOwnRowAlwaysWins()
        {
            var own = Read(true, false, null, Lord, Arena);                       // vc3's table: no tavern
            int taken = RoomRows.Read(new[] { ExtraTavern, Lord.Replace("4428.915", "1.0") }, true, own, true, null);
            Assert.Equal(1, taken);                                                // the tavern only; a lordshall row of the extra file is ignored
            Assert.Equal(4341.824f, own["town_V1|tavern"].X);
            Assert.Equal(4428.915f, own["town_V1|lordshall"].X);

            var withOwnTavern = Read(true, false, null, Lord, OwnTavern);          // a world that kept its own tavern row
            Assert.Equal(0, RoomRows.Read(new[] { ExtraTavern }, true, withOwnTavern, true, null));
            Assert.Equal(4336.282f, withOwnTavern["town_V1|tavern"].X);
        }

        [Fact]
        public void SargotsTavernRowPutsTheRoomsExitOnTheDoorsAxisOneAndAHalfMetresInAtTheDoorsHeight()
        {
            // vc3's own native_interiors row for the tavern's door (x y z, and its forward in the plane) and the interior's navmesh exit marker
            // (vlandia_tavern_interior_a: local 0.089, -1.243, 0.076; interiors_rows.py's report)
            var door = (X: 4344.551f, Y: 4370.304f, Z: 87.913f);
            var fwd = (X: -0.989f, Y: 0.146f);   // into the house
            RoomRow row = Read(true, false, null, ExtraTavern)["town_V1|tavern"];
            var exit = RoomRows.ExitInWorld(row, 0.089f, -1.243f, 0.076f);
            Assert.Equal(door.Z, exit.Z, 2);                                       // the threshold the player walks in on
            Assert.Equal(door.X + 1.5f * fwd.X, exit.X, 1);                        // 1.5 m inside, on the door's axis
            Assert.Equal(door.Y + 1.5f * fwd.Y, exit.Y, 1);
            float along = (exit.X - door.X) * fwd.X + (exit.Y - door.Y) * fwd.Y, across = (exit.X - door.X) * -fwd.Y + (exit.Y - door.Y) * fwd.X;
            Assert.InRange(along, 1.4f, 1.6f);
            Assert.InRange(Math.Abs(across), 0f, 0.1f);
        }

        [Fact]
        public void TheValleysRowIsTheHywCandidateTranslatedByTheWindowFrame()
        {
            // hyw (map metres): the v3 fit's candidate; the window frame subtracts (11396, 16280) and changes nothing else
            RoomRow row = Read(true, false, null, ExtraTavern)["town_V1|tavern"];
            Assert.Equal(15737.824f, row.X + 11396f, 2);
            Assert.Equal(20650.604f, row.Y + 16280f, 2);
            Assert.Equal(87.837f, row.Z);
            Assert.Equal(1.43406f, row.Yaw);
            Assert.Equal(1f, row.Scale);
        }

        [Fact]
        public void TheShippedExtraFileCarriesExactlyThatRow()
        {
            string file = Path.Combine(AppContext.BaseDirectory, "interiors_in_buildings_extra_cwe_naval_rm89vc3.tsv");
            var rows = Read(true, false, null, File.ReadAllLines(file));
            Assert.Equal(new[] { "town_V1|tavern" }, rows.Keys.ToArray());
            RoomRow r = rows["town_V1|tavern"], want = Read(true, false, null, ExtraTavern)["town_V1|tavern"];
            Assert.Equal(new[] { want.X, want.Y, want.Z, want.Yaw, want.Scale }, new[] { r.X, r.Y, r.Z, r.Yaw, r.Scale });
            Assert.Equal("vlandia_tavern_interior_a", r.Scene);
        }
    }
}
