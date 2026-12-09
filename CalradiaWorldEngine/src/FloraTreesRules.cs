using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// R-137 Route A, the rules under FloraTrees that need no engine (offline tests: tools/tests, FloraTreesRulesTests).
    /// - <see cref="TreeItemStore{TManager,TRow}"/>: R3, the packed tree items. One byte[] a (manager, cell row) holding its
    ///   40-byte engine instances back to back, where today each instance is its own byte[] in a List (40 B + a 24 B object
    ///   header + an 8 B slot: 72 B a tree). Packed: 40 B a tree plus one array a (manager, row).
    /// - <see cref="TreeProbeLayout"/>: the flora_trees_probe test's trees (a jittered grid in a disc) and their managers
    ///   (square blocks, each block's trees shared over its managers), the frame probe for managers keyed by area (R2).
    /// tools/design/TREE_FELLING_ROUTE_A.md.
    /// </summary>
    internal sealed class TreeItemStore<TManager, TRow>
    {
        public const int ItemBytes = 40;

        private sealed class Pack
        {
            public byte[] Bytes;
            public int Count;
        }

        private readonly Dictionary<TManager, Dictionary<TRow, Pack>> _byManager = new Dictionary<TManager, Dictionary<TRow, Pack>>();
        private readonly Dictionary<TManager, int> _count = new Dictionary<TManager, int>();
        private long _bytes;

        /// <summary>The bytes held in the packs (their arrays' lengths, slack included).</summary>
        public long Bytes => _bytes;

        public int Managers => _byManager.Count;

        /// <summary>One 40-byte instance onto (manager, row)'s pack; the pack doubles as it grows (<see cref="Trim"/> after a
        /// cell's adds gives the slack back).</summary>
        public void Add(TManager m, TRow row, byte[] item, int offset = 0)
        {
            if (item == null || item.Length - offset < ItemBytes) throw new ArgumentException("an item is 40 bytes");
            if (!_byManager.TryGetValue(m, out var rows)) _byManager[m] = rows = new Dictionary<TRow, Pack>();
            if (!rows.TryGetValue(row, out Pack p)) rows[row] = p = new Pack { Bytes = new byte[ItemBytes * 4] };
            if ((p.Count + 1) * ItemBytes > p.Bytes.Length)
            {
                var grown = new byte[p.Bytes.Length * 2];
                Buffer.BlockCopy(p.Bytes, 0, grown, 0, p.Count * ItemBytes);
                _bytes += grown.Length - p.Bytes.Length;
                p.Bytes = grown;
            }
            else if (p.Count == 0) _bytes += p.Bytes.Length;
            Buffer.BlockCopy(item, offset, p.Bytes, p.Count * ItemBytes, ItemBytes);
            p.Count++;
            _count[m] = Count(m) + 1;
        }

        /// <summary>(manager, row)'s pack cut to its items (after a cell's trees are all in).</summary>
        public void Trim(TManager m, TRow row)
        {
            if (!_byManager.TryGetValue(m, out var rows) || !rows.TryGetValue(row, out Pack p)) return;
            int want = p.Count * ItemBytes;
            if (p.Bytes.Length == want) return;
            var cut = new byte[want];
            Buffer.BlockCopy(p.Bytes, 0, cut, 0, want);
            _bytes -= p.Bytes.Length - want;
            p.Bytes = cut;
        }

        /// <summary>A cell row's items out of a manager (its stream-out); false: it had none there.</summary>
        public bool RemoveRow(TManager m, TRow row)
        {
            if (!_byManager.TryGetValue(m, out var rows) || !rows.TryGetValue(row, out Pack p)) return false;
            rows.Remove(row);
            _bytes -= p.Bytes.Length;
            _count[m] = Count(m) - p.Count;
            if (rows.Count == 0) { _byManager.Remove(m); _count.Remove(m); }
            return true;
        }

        /// <summary>One item out (a felled tree), found by its first 12 bytes (x, y as 8, z as 4): the last item moves into its
        /// place (a manager's order does not matter to the engine). False: not there.</summary>
        public bool RemoveItem(TManager m, TRow row, ulong xy, uint z)
        {
            if (!_byManager.TryGetValue(m, out var rows) || !rows.TryGetValue(row, out Pack p)) return false;
            for (int i = 0; i < p.Count; i++)
            {
                int o = i * ItemBytes;
                if (BitConverter.ToUInt64(p.Bytes, o) != xy || BitConverter.ToUInt32(p.Bytes, o + 8) != z) continue;
                int last = (p.Count - 1) * ItemBytes;
                if (o != last) Buffer.BlockCopy(p.Bytes, last, p.Bytes, o, ItemBytes);
                p.Count--;
                _count[m] = Count(m) - 1;
                return true;
            }
            return false;
        }

        /// <summary>A manager's items over all its rows.</summary>
        public int Count(TManager m) => _count.TryGetValue(m, out int n) ? n : 0;

        /// <summary>A manager's items as segments (array, item count) in no fixed order: what its +0x80 is rewritten from.</summary>
        public void Segments(TManager m, List<(byte[] Bytes, int Count)> into)
        {
            into.Clear();
            if (!_byManager.TryGetValue(m, out var rows)) return;
            foreach (Pack p in rows.Values) if (p.Count > 0) into.Add((p.Bytes, p.Count));
        }

        /// <summary>A manager's items copied back to back (tests and small managers).</summary>
        public byte[] Flat(TManager m)
        {
            var outBytes = new byte[Count(m) * ItemBytes];
            int at = 0;
            if (_byManager.TryGetValue(m, out var rows))
                foreach (Pack p in rows.Values) { Buffer.BlockCopy(p.Bytes, 0, outBytes, at, p.Count * ItemBytes); at += p.Count * ItemBytes; }
            return outBytes;
        }

        public void Clear()
        {
            _byManager.Clear();
            _count.Clear();
            _bytes = 0;
        }
    }

    /// <summary>The flora_trees_probe test's layout (pure: offline tests).</summary>
    internal static class TreeProbeLayout
    {
        /// <summary>About <paramref name="count"/> points on a jittered square grid inside the disc (centre, radius), seeded:
        /// the same call gives the same points. Spacing sqrt(pi r^2 / count); each point moved up to 0.3 spacing.</summary>
        public static List<(float X, float Y)> Points(float cx, float cy, float radius, int count, int seed)
        {
            var pts = new List<(float, float)>(Math.Max(0, count));
            if (count <= 0 || radius <= 0f) return pts;
            double step = Math.Sqrt(Math.PI * radius * radius / count);
            int side = (int)Math.Ceiling(2 * radius / step);
            var rnd = new Random(seed);
            double r2 = (double)radius * radius;
            for (int i = 0; i <= side && pts.Count < count; i++)
                for (int j = 0; j <= side && pts.Count < count; j++)
                {
                    double x = -radius + (i + 0.5) * step + (rnd.NextDouble() - 0.5) * 0.6 * step;
                    double y = -radius + (j + 0.5) * step + (rnd.NextDouble() - 0.5) * 0.6 * step;
                    if (x * x + y * y > r2) continue;
                    pts.Add(((float)(cx + x), (float)(cy + y)));
                }
            return pts;
        }

        /// <summary>A manager (0..managers-1) for each point: the points' blocks (side <paramref name="block"/> m, on the map's
        /// own grid), each block given managers in proportion to its points (at least one, at most its points), and a block's
        /// points dealt over its own managers in turn, as kinds share a block in a real wood. No manager spans two blocks unless
        /// there are fewer managers than blocks (then block b shares manager b mod managers).</summary>
        public static int[] Managers(List<(float X, float Y)> pts, float block, int managers)
        {
            var outIdx = new int[pts.Count];
            if (managers <= 0 || pts.Count == 0) return outIdx;
            var blockOf = new Dictionary<(int, int), int>();
            var bi = new int[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                var key = ((int)Math.Floor(pts[i].X / block), (int)Math.Floor(pts[i].Y / block));
                if (!blockOf.TryGetValue(key, out int b)) blockOf[key] = b = blockOf.Count;
                bi[i] = b;
            }
            int blocks = blockOf.Count;
            if (managers < blocks)
            {
                for (int i = 0; i < pts.Count; i++) outIdx[i] = bi[i] % managers;
                return outIdx;
            }
            // managers per block in proportion to its points (largest remainder), at least 1, at most its points: every manager
            // gets points when there are at least as many points as managers
            var have = new int[blocks];
            foreach (int b in bi) have[b]++;
            int total = Math.Min(managers, pts.Count);
            var share = new int[blocks];
            var rest = new List<(double Frac, int B)>(blocks);
            int dealt = 0;
            for (int b = 0; b < blocks; b++)
            {
                double want = (double)total * have[b] / pts.Count;
                share[b] = Math.Max(1, Math.Min(have[b], (int)Math.Floor(want)));
                dealt += share[b];
                rest.Add((want - Math.Floor(want), b));
            }
            rest.Sort((p, q) => q.Frac.CompareTo(p.Frac));
            for (int k = 0; dealt < total && k < 4 * blocks; k++)
            {
                int b = rest[k % blocks].B;
                if (share[b] < have[b]) { share[b]++; dealt++; }
            }
            for (int k = blocks - 1; dealt > total && k >= 0; k--)
            {
                int b = rest[k].B;
                if (share[b] > 1) { share[b]--; dealt--; }
            }
            var first = new int[blocks];
            for (int b = 1; b < blocks; b++) first[b] = first[b - 1] + share[b - 1];
            var seq = new int[blocks];
            for (int i = 0; i < pts.Count; i++)
            {
                int b = bi[i];
                outIdx[i] = Math.Min(managers - 1, first[b] + seq[b]++ % share[b]);
            }
            return outIdx;
        }
    }

    /// <summary>flora_bodies_trees (R-137 R4a): the rules for our flora managers' cell trees taking trunk bodies. Pure.</summary>
    internal static class TreeBodyRules
    {
        /// <summary>Half a 256 m cell's diagonal: a cell whose centre is this much past the body reach may still hold a tree in it.</summary>
        public const float CellHalfDiagonal = 182f;

        /// <summary>A trunk body's scale: the tree's horizontal scale in steps of 0.2, at least 0.4 (as the cells' own trunks:
        /// the engine's shape preload keys its cache by scale, so few steps keep few cooked bodies).</summary>
        public static float Scale(float horizontal) => Math.Max(0.4f, (float)Math.Round(horizontal * 5f) / 5f);

        /// <summary>Whether a cell centred this far off can hold a tree within the body reach (then its trunks are read).</summary>
        public static bool RowNear(float centreMetres, float reachMetres) => centreMetres <= reachMetres + CellHalfDiagonal;
    }
}
