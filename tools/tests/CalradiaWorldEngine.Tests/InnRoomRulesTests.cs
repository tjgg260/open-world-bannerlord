using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using Xunit.Abstractions;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>inn_rooms (R-88): the room table's rules, and the gates of ROADSIDE_INNS.md run over the shipped ModuleData/cwe_inn_rooms.tsv.</summary>
    public class InnRoomRulesTests
    {
        private readonly ITestOutputHelper _out;
        public InnRoomRulesTests(ITestOutputHelper output) { _out = output; }

        private static string[] Shipped() => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "cwe_inn_rooms.tsv"));

        private static InnRoomRules.Room Square(params string[] extra)
        {
            var lines = new List<string>
            {
                "house\tm\t0\t0\t10\t8\t4.0\tlining\tfloor",
                "door\tm\t5\t1\t0\t5\t-1.5\t180\t0",
                // sizes as the old half sizes were: a table 2 x 0.9, barrels 0.7 across, a tall cupboard, a candle, the wall torch
                "size\tbd_table_b\t-1.0\t1.0\t-0.45\t0.45\t0\t0.8\ttest",
                "size\tbd_barrel_a\t-0.35\t0.35\t-0.35\t0.35\t0\t1.0\ttest",
                "size\tbd_barrel_b\t-0.35\t0.35\t-0.35\t0.35\t0\t1.0\ttest",
                "size\tbd_cupboard_a\t-0.6\t0.6\t-0.3\t0.3\t0\t2.6\ttest",
                "size\ttorch_candle_a_fire\t-0.05\t0.05\t-0.05\t0.05\t0\t0.3\ttest",
                "size\ttorch_wall_a\t-0.07\t0.07\t-0.48\t0.01\t-0.29\t0.51\ttest",
            };
            lines.AddRange(extra);
            var bad = new List<string>();
            var rooms = InnRoomRules.Read(lines, bad);
            Assert.Empty(bad);
            return rooms["m"];
        }

        [Fact]
        public void ShippedTableReadsAndPassesEveryGate()
        {
            var bad = new List<string>();
            var rooms = InnRoomRules.Read(Shipped(), bad);
            Assert.Empty(bad);
            Assert.Contains("cwe_inn_vlandia", rooms.Keys);
            Assert.Contains("cwe_alehouse_vlandia", rooms.Keys);
            var faults = new List<string>();
            foreach (InnRoomRules.Room r in rooms.Values)
            {
                List<InnRoomRules.Box> cells = InnRoomRules.NavCells(r);
                _out.WriteLine($"{r.Model}: {r.Props.Count} props, {r.Spots.Count} spots, {cells.Count} navmesh cells ({cells.Count * InnRoomRules.NavCell * InnRoomRules.NavCell:F1} m2), " +
                               $"islands {string.Join("/", InnRoomRules.Islands(cells))}");
                // cells cut off from the largest island (to place the furniture again)
                var main = Reach(cells, cells.IndexOf(cells.OrderBy(c => Math.Abs(c.X0 - r.InX) + Math.Abs(c.Y0 - r.InY)).First()));
                for (int k = 0; k < cells.Count; k++) if (!main.Contains(k)) _out.WriteLine($"   cut off: {cells[k]}");
                faults.AddRange(InnRoomRules.Faults(r));
            }
            foreach (string f in faults) _out.WriteLine(f);
            Assert.Empty(faults);
        }

        private static HashSet<int> Reach(List<InnRoomRules.Box> cells, int from)
        {
            var seen = new HashSet<int> { from };
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                InnRoomRules.Box c = cells[stack.Pop()];
                for (int k = 0; k < cells.Count; k++)
                {
                    if (seen.Contains(k)) continue;
                    InnRoomRules.Box d = cells[k];
                    bool side = (Math.Abs(d.X0 - c.X1) < 1e-3 || Math.Abs(d.X1 - c.X0) < 1e-3) && Math.Abs(d.Y0 - c.Y0) < 1e-3
                             || (Math.Abs(d.Y0 - c.Y1) < 1e-3 || Math.Abs(d.Y1 - c.Y0) < 1e-3) && Math.Abs(d.X0 - c.X0) < 1e-3;
                    if (side) { seen.Add(k); stack.Push(k); }
                }
            }
            return seen;
        }

        [Fact]
        public void ShippedRoomsHaveTheirCastAndGames()
        {
            var rooms = InnRoomRules.Read(Shipped(), null);
            InnRoomRules.Room inn = rooms["cwe_inn_vlandia"];
            Assert.Contains(inn.Spots, s => s.Role == "keeper");
            Assert.Contains(inn.Spots, s => s.Role == "maid");
            Assert.Contains(inn.Spots, s => s.Role == "musician");
            Assert.Contains(inn.Spots, s => s.Role == "brawl");
            Assert.True(inn.Spots.Count(s => s.Role == "drinker") >= 3);
            Assert.True(inn.Props.Count(p => p.Prefab == "bd_chair_c") >= 8);
            Assert.Single(inn.Props, p => p.Tag == "board");
            Assert.Single(inn.Props, p => p.Tag == "gambler_npc");
            Assert.Single(inn.Props, p => p.Tag == "gambler_player");
            Assert.Single(inn.Props, p => p.Tag == "hearth");
            InnRoomRules.Room ale = rooms["cwe_alehouse_vlandia"];
            Assert.Contains(ale.Spots, s => s.Role == "keeper");
            Assert.DoesNotContain(ale.Spots, s => s.Role == "brawl");   // its fight goes out to the yard
            // the relay's scope (25 Nov): every coaching inn, and of the alehouses only lp_alehouse_4
            Assert.True(inn.For("lp_inn_6") && inn.For("lp_inn_4"));
            Assert.True(ale.For("lp_alehouse_4"));
            Assert.False(ale.For("lp_alehouse_5"));
            // the arm-wrestling seats face each other across the board table, 2 m apart
            var npc = inn.Props.Single(p => p.Tag == "gambler_npc");
            var me = inn.Props.Single(p => p.Tag == "gambler_player");
            Assert.InRange(Math.Sqrt((npc.X - me.X) * (npc.X - me.X) + (npc.Y - me.Y) * (npc.Y - me.Y)), 1.6, 2.4);
        }

        [Fact]
        public void ShippedRoomsOpenUnderTheEstimatedGround()
        {
            // relief_rm89vc6.txt (tools/design/inn_rooms): the ground's highest rise inside each house on the build's 12.7 m grid (an estimate)
            var rooms = InnRoomRules.Read(Shipped(), null);
            InnRoomRules.Room inn = rooms["cwe_inn_vlandia"], ale = rooms["cwe_alehouse_vlandia"];
            foreach (float rise in new[] { 0.61f, 0.84f, 0.88f })   // lp_inn_3, lp_inn_6 (Wayhyll), lp_inn_9
                Assert.True(InnRoomRules.Opens(inn, InnRoomRules.RiseFor(inn, new[] { rise })), $"the coaching inn with {rise} m of ground rise");
            // lp_inn_4: 1.68 m of ground rise under a 3.40 m ceiling leaves 1.67 m: it stays shut (named in the log) until its ground is lowered
            Assert.False(InnRoomRules.Opens(inn, InnRoomRules.RiseFor(inn, new[] { 1.68f })));
            Assert.True(InnRoomRules.Opens(ale, InnRoomRules.RiseFor(ale, new[] { 0.39f })), "lp_alehouse_4");
            // the floor stands over the house's own slab (0.30) and plinth (0.50) even on flat ground
            Assert.Equal(0.35f, InnRoomRules.RiseFor(inn, new[] { 0.0f }), 3);
            Assert.Equal(0.55f, InnRoomRules.RiseFor(ale, new[] { 0.1f }), 3);
        }

        [Fact]
        public void DrinkersComeInFromTheEvening()
        {
            Assert.True(InnRoomRules.DrinkersIn(19.5f, false));    // vc8's summer dusk, not yet dark
            Assert.True(InnRoomRules.DrinkersIn(2f, false));
            Assert.True(InnRoomRules.DrinkersIn(10f, true));      // a dark day
            Assert.False(InnRoomRules.DrinkersIn(11f, false));    // by day they are in the yard
            Assert.False(InnRoomRules.DrinkersIn(16.9f, false));
        }

        [Fact]
        public void FloorStandsOverTheHighestGround()
        {
            Assert.Equal(0.05f, InnRoomRules.FloorRise(new float[0]), 3);
            Assert.Equal(1.25f, InnRoomRules.FloorRise(new[] { 0.3f, 1.2f, float.NaN, -0.5f }), 3);
            Assert.Equal(0.05f, InnRoomRules.FloorRise(new[] { -0.4f }), 3);   // never below the base
        }

        [Fact]
        public void ARoomTooLowStaysShut()
        {
            InnRoomRules.Room r = Square();
            Assert.True(InnRoomRules.Opens(r, 1.7f));    // 2.3 m under the beams
            Assert.False(InnRoomRules.Opens(r, 1.71f));
            Assert.Equal(2.0f, InnRoomRules.Clear(r, 2.0f), 3);
        }

        [Fact]
        public void GroundSamplesCoverTheBoxCornerToCorner()
        {
            InnRoomRules.Room r = Square();
            var pts = InnRoomRules.GroundSamples(r, 0.5f);
            Assert.Equal(21 * 17, pts.Count);
            Assert.Contains((0f, 0f), pts);
            Assert.Contains((10f, 8f), pts);
        }

        [Fact]
        public void NavCellsLeaveFurnitureAndWallsClear()
        {
            InnRoomRules.Room empty = Square();
            List<InnRoomRules.Box> all = InnRoomRules.NavCells(empty);
            Assert.Equal(new List<int> { all.Count }, InnRoomRules.Islands(all));
            Assert.All(all, c => Assert.True(c.X0 >= 0.3f - 1e-3f && c.Y0 >= 0.3f - 1e-3f && c.X1 <= 9.7f + 1e-3f && c.Y1 <= 7.7f + 1e-3f));
            InnRoomRules.Room table = Square("prop\tm\tbd_table_b\t5\t4\t0\t0");
            List<InnRoomRules.Box> some = InnRoomRules.NavCells(table);
            Assert.True(some.Count < all.Count);
            var top = new InnRoomRules.Box(4f, 3.55f, 6f, 4.45f);
            Assert.All(some, c => Assert.False(c.Overlaps(top, InnRoomRules.NavMargin - 1e-3f)));
            // a candle on a table stands on no floor
            InnRoomRules.Room candle = Square("prop\tm\ttorch_candle_a_fire\t5\t4\t0.8\t0");
            Assert.Equal(all.Count, InnRoomRules.NavCells(candle).Count);
        }

        [Fact]
        public void AWallAcrossTheRoomMakesTwoIslands()
        {
            InnRoomRules.Room r = Square("block\tm\t4.8\t0\t5.2\t8\tpartition");
            var islands = InnRoomRules.Islands(InnRoomRules.NavCells(r));
            Assert.Equal(2, islands.Count);
            Assert.Contains(InnRoomRules.Faults(r), f => f.Contains("islands"));
        }

        [Fact]
        public void TurnedPropsTakeTheirTurnedFootprint()
        {
            var size = new InnRoomRules.Size { X0 = -1.2f, X1 = 1.2f, Y0 = -0.45f, Y1 = 0.45f, Z0 = 0f, Z1 = 0.8f };
            var p = new InnRoomRules.Prop { X = 0, Y = 0, Size = size, Yaw = 90 };
            InnRoomRules.Box f = p.Footprint;
            Assert.Equal(-0.45f, f.X0, 2);
            Assert.Equal(1.2f, f.Y1, 2);
            p.Yaw = 45;
            Assert.Equal((1.2f + 0.45f) * (float)Math.Sqrt(0.5), p.Footprint.X1, 2);
            // the wall torch hangs towards its local -y: at yaw 90 (a west wall) it reaches +x, not into the wall
            var torch = new InnRoomRules.Prop { X = -7.39f, Y = 6.6f, Z = 1.7f, Yaw = 90, Size = new InnRoomRules.Size { X0 = -0.07f, X1 = 0.07f, Y0 = -0.48f, Y1 = 0.01f, Z0 = -0.29f, Z1 = 0.51f } };
            Assert.Equal(-7.40f, torch.Footprint.X0, 2);
            Assert.Equal(-6.91f, torch.Footprint.X1, 2);
            Assert.True(torch.OffFloor);
            Assert.Equal(2.21f, torch.Top, 2);
            // a scaled door: its bounds scale with it
            var door = new InnRoomRules.Prop { Size = new InnRoomRules.Size { X0 = -1.46f, X1 = -0.01f, Y0 = -0.16f, Y1 = 0.12f, Z0 = 0.04f, Z1 = 3.09f }, Scale = 0.74f };
            Assert.Equal(2.29f, door.Top, 2);
            Assert.Equal(-1.08f, door.Footprint.X0, 2);
        }

        [Fact]
        public void FaultsNameEachBrokenRule()
        {
            Assert.Empty(InnRoomRules.Faults(Square("spot\tm\tkeeper\t2\t4\t0")));
            // a prop through the wall
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\tbd_barrel_a\t9.8\t4\t0\t0")), f => f.Contains("outside the walls"));
            // a prop with no size row, and one through the floor
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\tbd_unknown\t5\t4\t0\t0")), f => f.Contains("no size row"));
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\ttorch_wall_a\t5\t4\t0.1\t0")), f => f.Contains("through the floor"));
            // a prop too tall for the lowest room that opens
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\tbd_cupboard_a\t5\t4\t0\t0")), f => f.Contains("headroom"));
            // two props in each other
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\tbd_barrel_a\t5\t4\t0\t0", "prop\tm\tbd_barrel_b\t5.3\t4\t0\t0")),
                f => f.Contains("overlap"));
            // a spot against furniture
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\tbd_barrel_a\t5\t4\t0\t0", "spot\tm\tdrinker\t5.5\t4\t0")), f => f.Contains("from furniture"));
            // the door spots
            InnRoomRules.Room r = Square();
            r.InY = 0.4f;
            Assert.Contains(InnRoomRules.Faults(r), f => f.Contains("inside door spot"));
            r = Square();
            r.OutY = -0.5f;
            Assert.Contains(InnRoomRules.Faults(r), f => f.Contains("outside door spot"));
            // a brawl floor with a table in it
            Assert.Contains(InnRoomRules.Faults(Square("prop\tm\tbd_table_b\t5\t4\t0\t0", "spot\tm\tbrawl\t5\t2\t0")), f => f.Contains("brawl floor"));
        }

        [Fact]
        public void BadRowsAreNamedNotThrown()
        {
            var bad = new List<string>();
            var rooms = InnRoomRules.Read(new[] { "prop\tx\tbd_table_b\t1\t1\t0\t0", "house\ty\t0\t0\tten\t8\t4\tl\tf", "house\tz\t0\t0", "what\tz" }, bad);
            Assert.Equal(4, bad.Count);
            Assert.Empty(rooms);
        }
    }
}
