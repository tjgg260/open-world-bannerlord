using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// field_work_vine_rows (S5, 2026-11-26; the D-row from shots run 20261126_194555, valley_vineyard_gang at noon): a vine
    /// furlong's gang worked on WorkSites.Layout's ring, 0.6 to 1 of the furlong's radius from its middle (25-42 m for 20_19,
    /// radius 42), facing in, while the plot's rows (land growth's vine plot 50: 20 pieces in about 10 x 10 m) stood at the middle,
    /// so the men knelt at the bush-cutting spots in open field about 20 m from the vines. On: the spots stand between the rows,
    /// beside the pieces that land growth laid (lg_flora_footprints_&lt;scene&gt;.tsv, its lg_vine_ rows), each facing the piece it
    /// works, spread round the plot; the rest spot just past the plot. A furlong with fewer than two pieces keeps the ring.
    /// No game types, so tests/CalradiaWorldEngine.Tests runs it.
    /// </summary>
    internal static class VineRowSpots
    {
        /// <summary>One piece of a vine row, scene metres: its middle, the unit vector its row runs along, its half length.</summary>
        internal struct Piece
        {
            public float X, Y, AlongX, AlongY, HalfLength;

            /// <summary>Land growth's plot number (lg_vine_&lt;plot&gt;_&lt;n&gt;), -1 when the name has none.</summary>
            public int Plot;
        }

        /// <summary>How far past a furlong's radius its plot may stand (rm89vc9's furlong 20_19: its row 13 m round (4520, 4744),
        /// its plot lg_vine_50 about 50 m north -- land growth refused the ring round the plot, 84 of 131 vine furlongs, and laid
        /// the row elsewhere in the furlong; the gang knelt on the ring in open grass, shots run 20261127_072142).</summary>
        public const float PlotReach = 70f;

        /// <summary>Where a worker stands and the way they face.</summary>
        internal struct Place
        {
            public float X, Y, FaceX, FaceY;
        }

        /// <summary>From a piece's middle to where its worker stands: half land growth's 2.25 m row spacing, between the rows.</summary>
        public const float Between = 1.1f;

        /// <summary>Pieces shorter than this are a row's stub ends (lg_vine_50_3: 0.09 m), not worked.</summary>
        public const float MinHalfLength = 0.5f;

        /// <summary>The rest spot stands this far past the plot's farthest piece.</summary>
        public const float RestPast = 6f;

        /// <summary>The lg_vine_ rows of a lg_flora_footprints table (<c>name x y half_length half_width yaw_deg ...</c>, world
        /// metres; yaw counter-clockwise from +x, the way half_length runs), in scene metres (minus the window's origin).</summary>
        public static List<Piece> Parse(IEnumerable<string> lines, float originX, float originY)
        {
            var inv = CultureInfo.InvariantCulture;
            var out_ = new List<Piece>();
            foreach (string line in lines)
            {
                if (line.Length == 0 || line[0] == '#' || !line.StartsWith("lg_vine_", StringComparison.Ordinal)) continue;
                string[] f = line.Split('\t');
                if (f.Length < 6) continue;
                if (!float.TryParse(f[1], NumberStyles.Float, inv, out float x) || !float.TryParse(f[2], NumberStyles.Float, inv, out float y) ||
                    !float.TryParse(f[3], NumberStyles.Float, inv, out float hl) || !float.TryParse(f[5], NumberStyles.Float, inv, out float yaw)) continue;
                if (hl < MinHalfLength) continue;
                float a = yaw * (float)Math.PI / 180f;
                string[] nm = f[0].Split('_');   // lg, vine, <plot>, <n>
                int plot = nm.Length >= 4 && int.TryParse(nm[2], NumberStyles.Integer, inv, out int pl) ? pl : -1;
                out_.Add(new Piece { X = x - originX, Y = y - originY, AlongX = (float)Math.Cos(a), AlongY = (float)Math.Sin(a), HalfLength = hl, Plot = plot });
            }
            return out_;
        }

        /// <summary>The pieces within <paramref name="radius"/> of a furlong's middle.</summary>
        public static List<Piece> Near(List<Piece> all, float x, float y, float radius)
        {
            var out_ = new List<Piece>();
            if (all == null) return out_;
            float r2 = radius * radius;
            foreach (Piece p in all)
            {
                float dx = p.X - x, dy = p.Y - y;
                if (dx * dx + dy * dy <= r2) out_.Add(p);
            }
            return out_;
        }

        /// <summary>The furlong's own plot: of the plots (pieces by Plot) whose middle is within <paramref name="reach"/> of the
        /// furlong's middle, the nearest that is not nearer another vine furlong (<paramref name="others"/>, x and y pairs); its
        /// pieces, empty when there is none. Pieces without a plot number count as a plot each.</summary>
        public static List<Piece> PlotOf(List<Piece> all, float x, float y, float reach, IList<float> others = null)
        {
            var best = new List<Piece>();
            if (all == null || all.Count == 0) return best;
            var groups = new Dictionary<int, List<Piece>>();
            int solo = -2;
            foreach (Piece p in all)
            {
                int k = p.Plot >= 0 ? p.Plot : solo--;
                if (!groups.TryGetValue(k, out List<Piece> g)) groups[k] = g = new List<Piece>();
                g.Add(p);
            }
            float bestD = reach * reach;
            int bestK = int.MaxValue;
            foreach (KeyValuePair<int, List<Piece>> kv in groups)
            {
                float cx = 0f, cy = 0f;
                foreach (Piece p in kv.Value) { cx += p.X; cy += p.Y; }
                cx /= kv.Value.Count;
                cy /= kv.Value.Count;
                float d = (cx - x) * (cx - x) + (cy - y) * (cy - y);
                if (d > bestD || (d == bestD && kv.Key > bestK)) continue;
                bool theirs = false;
                if (others != null)
                    for (int i = 0; i + 1 < others.Count && !theirs; i += 2)
                        theirs = (cx - others[i]) * (cx - others[i]) + (cy - others[i + 1]) * (cy - others[i + 1]) < d;
                if (theirs) continue;
                bestD = d;
                bestK = kv.Key;
                best = kv.Value;
            }
            return new List<Piece>(best);
        }

        /// <summary><paramref name="count"/> work places spread round the plot (the pieces in angle order about their centroid,
        /// every n/count-th), each beside its piece on the side of its row away from the plot's middle and facing it (a second
        /// worker on one piece the other side); and the rest place past the plot, away from the furlong's middle
        /// (<paramref name="siteX"/>, <paramref name="siteY"/>). Null with fewer than two pieces (the caller keeps its ring).</summary>
        public static List<Place> Lay(List<Piece> pieces, int count, float siteX, float siteY, out Place rest)
        {
            rest = default;
            if (pieces == null || pieces.Count < 2 || count <= 0) return null;
            float cx = 0f, cy = 0f;
            foreach (Piece p in pieces) { cx += p.X; cy += p.Y; }
            cx /= pieces.Count;
            cy /= pieces.Count;
            var order = new List<Piece>(pieces);
            order.Sort((a, b) => Math.Atan2(a.Y - cy, a.X - cx).CompareTo(Math.Atan2(b.Y - cy, b.X - cx)));
            var out_ = new List<Place>(count);
            var used = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                int k = (int)((long)i * order.Count / count);
                Piece p = order[k];
                // the side of its row away from the plot's middle (two workers in neighbouring rows never share a gap), the other
                // side for a second worker on the same piece
                float px = -p.AlongY, py = p.AlongX;
                float out_side = px * (p.X - cx) + py * (p.Y - cy);
                float side = out_side >= 0f ? 1f : -1f;
                used.TryGetValue(k, out int n);
                used[k] = n + 1;
                if ((n & 1) == 1) side = -side;
                float nx = px * side, ny = py * side;    // across the row
                out_.Add(new Place { X = p.X + nx * Between, Y = p.Y + ny * Between, FaceX = -nx, FaceY = -ny });
            }
            float ext = 0f;
            foreach (Piece p in pieces) ext = Math.Max(ext, (float)Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy)) + p.HalfLength);
            float ax = cx - siteX, ay = cy - siteY, al = (float)Math.Sqrt(ax * ax + ay * ay);
            if (al < 0.5f) { ax = 0f; ay = 1f; al = 1f; }
            ax /= al;
            ay /= al;
            rest = new Place { X = cx + ax * (ext + RestPast), Y = cy + ay * (ext + RestPast), FaceX = -ax, FaceY = -ay };
            return out_;
        }
    }
}
