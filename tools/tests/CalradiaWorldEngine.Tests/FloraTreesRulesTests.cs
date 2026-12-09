using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-137 Route A: the packed tree items (R3) and the flora_trees_probe layout (FloraTreesRules.cs).</summary>
    public class FloraTreesRulesTests
    {
        private static byte[] Item(float x, float y, float z, byte tag = 0)
        {
            var b = new byte[40];
            Buffer.BlockCopy(BitConverter.GetBytes(x), 0, b, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(y), 0, b, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(z), 0, b, 8, 4);
            b[32] = tag;
            return b;
        }

        private static HashSet<string> Rows(byte[] flat)
        {
            var s = new HashSet<string>();
            for (int o = 0; o < flat.Length; o += 40) s.Add(BitConverter.ToString(flat, o, 40));
            return s;
        }

        // ---- the packed store ----

        [Fact]
        public void A_managers_items_are_its_rows_items_back_to_back_byte_for_byte()
        {
            var st = new TreeItemStore<int, string>();
            var want = new List<byte[]>();
            for (int i = 0; i < 37; i++) { var it = Item(i, 2 * i, 100 + i, (byte)i); want.Add(it); st.Add(7, i % 3 == 0 ? "a" : "b", it); }
            Assert.Equal(37, st.Count(7));
            var flat = st.Flat(7);
            Assert.Equal(37 * 40, flat.Length);
            Assert.Equal(new HashSet<string>(want.Select(w => BitConverter.ToString(w))), Rows(flat));
            var segs = new List<(byte[], int)>();
            st.Segments(7, segs);
            Assert.Equal(2, segs.Count);
            Assert.Equal(37, segs.Sum(s => s.Item2));
        }

        [Fact]
        public void A_row_streamed_out_leaves_the_others_and_frees_its_bytes()
        {
            var st = new TreeItemStore<int, string>();
            for (int i = 0; i < 10; i++) st.Add(1, "a", Item(i, 0, 0));
            for (int i = 0; i < 5; i++) st.Add(1, "b", Item(0, i, 0));
            st.Trim(1, "a"); st.Trim(1, "b");
            Assert.Equal(15 * 40, st.Bytes);
            Assert.True(st.RemoveRow(1, "a"));
            Assert.False(st.RemoveRow(1, "a"));
            Assert.Equal(5, st.Count(1));
            Assert.Equal(5 * 40, st.Bytes);
            Assert.True(st.RemoveRow(1, "b"));
            Assert.Equal(0, st.Count(1));
            Assert.Equal(0, st.Bytes);
            Assert.Equal(0, st.Managers);
        }

        [Fact]
        public void A_felled_tree_comes_out_by_its_position_and_the_rest_stay()
        {
            var st = new TreeItemStore<int, string>();
            var items = Enumerable.Range(0, 6).Select(i => Item(10 + i, 20, 30, (byte)i)).ToList();
            foreach (var it in items) st.Add(3, "r", it);
            var gone = items[2];
            Assert.True(st.RemoveItem(3, "r", BitConverter.ToUInt64(gone, 0), BitConverter.ToUInt32(gone, 8)));
            Assert.False(st.RemoveItem(3, "r", BitConverter.ToUInt64(gone, 0), BitConverter.ToUInt32(gone, 8)));
            Assert.Equal(5, st.Count(3));
            var left = Rows(st.Flat(3));
            Assert.DoesNotContain(BitConverter.ToString(gone), left);
            foreach (var it in items.Where(i => i != gone)) Assert.Contains(BitConverter.ToString(it), left);
        }

        [Fact]
        public void Packed_holds_forty_bytes_a_tree_after_trim()
        {
            var st = new TreeItemStore<int, int>();
            for (int row = 0; row < 50; row++) for (int i = 0; i < 61; i++) st.Add(row % 4, row, Item(row, i, 0));
            for (int row = 0; row < 50; row++) st.Trim(row % 4, row);
            Assert.Equal(50 * 61 * 40, st.Bytes);
        }

        [Fact]
        public void An_item_must_be_forty_bytes()
        {
            var st = new TreeItemStore<int, int>();
            Assert.Throws<ArgumentException>(() => st.Add(0, 0, new byte[39]));
        }

        // ---- the probe layout ----

        [Fact]
        public void The_probe_puts_the_asked_count_inside_its_disc_the_same_each_time()
        {
            var a = TreeProbeLayout.Points(4383, 4426, 5000, 720000, 77);
            var b = TreeProbeLayout.Points(4383, 4426, 5000, 720000, 77);
            Assert.InRange(a.Count, 700000, 720000);   // (the grid's corners fall outside the disc: a few short at most)
            Assert.Equal(a.Take(1000), b.Take(1000));
            Assert.All(a.Take(20000), p => Assert.True(Math.Sqrt((p.X - 4383) * (p.X - 4383) + (p.Y - 4426) * (p.Y - 4426)) <= 5000.01));
        }

        [Fact]
        public void Every_manager_is_used_and_none_spans_two_blocks()
        {
            var pts = TreeProbeLayout.Points(4383, 4426, 5000, 200000, 5);
            int n = 4332;
            var m = TreeProbeLayout.Managers(pts, 512, n);
            Assert.Equal(n, m.Distinct().Count());
            Assert.All(m, i => Assert.InRange(i, 0, n - 1));
            var blockOf = new Dictionary<int, (int, int)>();
            for (int i = 0; i < pts.Count; i++)
            {
                var b = ((int)Math.Floor(pts[i].X / 512), (int)Math.Floor(pts[i].Y / 512));
                if (blockOf.TryGetValue(m[i], out var was)) Assert.Equal(was, b);
                else blockOf[m[i]] = b;
            }
            // the managers share their block's trees about evenly
            var per = m.GroupBy(i => i).Select(g => g.Count()).ToList();
            Assert.True(per.Max() < 6 * per.Average());
        }

        [Fact]
        public void Fewer_managers_than_blocks_share_blocks()
        {
            var pts = TreeProbeLayout.Points(0, 0, 5000, 50000, 1);
            var m = TreeProbeLayout.Managers(pts, 512, 13);
            Assert.Equal(13, m.Distinct().Count());
            Assert.All(TreeProbeLayout.Managers(pts, 512, 1), i => Assert.Equal(0, i));
        }
    }
}
