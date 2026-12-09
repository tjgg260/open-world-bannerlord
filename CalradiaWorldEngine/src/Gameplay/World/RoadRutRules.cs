using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// road_ruts (road phase 2, S5 2026-11-26): the ruts table the builder writes (road_decals.rut_rows, road_ruts_&lt;world&gt;.tsv)
    /// and which pieces lie near the player. The road_part decal components the builder put in the packs register and draw
    /// nothing (decalab A/B along g45, run 20261126_224854: a Decal component samples the scene's decal atlas, which a built
    /// world's scene lacks); RoadRuts lays these pieces as deferred mesh decals instead (GroundPlates' route).
    /// Row: <c>kind x y yaw_deg half_length half_width texture u_scale v_scale u_offset v_offset [alpha [tint]]</c>, scene metres, yaw from +x
    /// counter-clockwise along the way. No game types, so tests/CalradiaWorldEngine.Tests runs it.
    /// </summary>
    internal static class RoadRutRules
    {
        internal sealed class Piece
        {
            public string Kind, Texture;
            public float X, Y, YawDeg, HalfLength, HalfWidth, Us = 1f, Vs = 1f, Uo, Vo, Alpha = 1f, Tint = 1f;
            public float Reach => (float)Math.Sqrt(HalfLength * HalfLength + HalfWidth * HalfWidth);
        }

        /// <summary>The table's pieces; unreadable rows counted in <paramref name="bad"/>.</summary>
        public static List<Piece> Parse(IEnumerable<string> lines, out int bad)
        {
            var inv = CultureInfo.InvariantCulture;
            var out_ = new List<Piece>();
            bad = 0;
            foreach (string line in lines)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                float[] v = new float[9];
                bool ok = f.Length >= 7;
                for (int i = 0; ok && i < 5; i++) ok = float.TryParse(f[1 + i], NumberStyles.Float, inv, out v[i]);
                for (int i = 0; ok && i < 4 && 7 + i < f.Length; i++) ok = float.TryParse(f[7 + i], NumberStyles.Float, inv, out v[5 + i]);
                if (!ok || v[3] <= 0f || v[4] <= 0f || f[6].Length == 0) { bad++; continue; }
                var p = new Piece { Kind = f[0], X = v[0], Y = v[1], YawDeg = v[2], HalfLength = v[3], HalfWidth = v[4], Texture = f[6] };
                if (f.Length >= 11) { p.Us = v[5]; p.Vs = v[6]; p.Uo = v[7]; p.Vo = v[8]; }
                if (f.Length >= 12 && float.TryParse(f[11], NumberStyles.Float, inv, out float al)) p.Alpha = Math.Max(0f, Math.Min(1f, al));
                if (f.Length >= 13 && float.TryParse(f[12], NumberStyles.Float, inv, out float ti)) p.Tint = Math.Max(0f, Math.Min(1f, ti));
                out_.Add(p);
            }
            return out_;
        }

        /// <summary>A coarse grid over the pieces (cell metres) for the near query.</summary>
        internal sealed class Grid
        {
            private readonly Dictionary<long, List<int>> _cells = new Dictionary<long, List<int>>();
            private readonly float _cell;
            public readonly List<Piece> Pieces;

            public Grid(List<Piece> pieces, float cell = 64f)
            {
                Pieces = pieces;
                _cell = cell;
                for (int i = 0; i < pieces.Count; i++)
                {
                    long k = Key((int)Math.Floor(pieces[i].X / cell), (int)Math.Floor(pieces[i].Y / cell));
                    if (!_cells.TryGetValue(k, out List<int> l)) _cells[k] = l = new List<int>();
                    l.Add(i);
                }
            }

            private static long Key(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

            /// <summary>The pieces whose middle lies within <paramref name="radius"/> of (x, y), nearest first, at most <paramref name="max"/>.</summary>
            public List<int> Near(float x, float y, float radius, int max)
            {
                var hits = new List<KeyValuePair<float, int>>();
                int r = (int)Math.Ceiling(radius / _cell);
                int cx = (int)Math.Floor(x / _cell), cy = (int)Math.Floor(y / _cell);
                float r2 = radius * radius;
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (!_cells.TryGetValue(Key(cx + dx, cy + dy), out List<int> l)) continue;
                        foreach (int i in l)
                        {
                            float ex = Pieces[i].X - x, ey = Pieces[i].Y - y, d2 = ex * ex + ey * ey;
                            if (d2 <= r2) hits.Add(new KeyValuePair<float, int>(d2, i));
                        }
                    }
                hits.Sort((a, b) => a.Key.CompareTo(b.Key));
                var out_ = new List<int>(Math.Min(max, hits.Count));
                for (int i = 0; i < hits.Count && i < max; i++) out_.Add(hits[i].Value);
                return out_;
            }
        }

        /// <summary>A piece's alpha at distance d from the player: 1 to fadeStart of the radius, then down to 0 at the radius.</summary>
        public static float Alpha(float d, float radius, float fadeStart = 0.75f)
        {
            if (d <= radius * fadeStart) return 1f;
            if (d >= radius) return 0f;
            return 1f - (d - radius * fadeStart) / (radius * (1f - fadeStart));
        }
    }
}
