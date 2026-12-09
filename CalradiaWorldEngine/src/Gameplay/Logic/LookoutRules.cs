using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// The land's lookouts (R-125, alive_places_land_lookouts; vc6 run 20261125_005648: play:things_places found "no standing lookout" because the
    /// valley's places table holds shrines and mills and no tower or cairn). A lookout is a summit a road passes: tools/design/things_to_do/
    /// lookouts_table.py reads them from the world's own heights (the highest ground within 300 m, 30 m over the lowest within 700 m, a road within
    /// 150 m, the country opening out to 1.4 km and more) and writes land_lookouts_&lt;scene&gt;.tsv. Nothing is placed by hand. This is the game-free
    /// part: the table's reading, and the heap of native stones that stands on each top while the player is near (the way Wayside's props do).
    /// </summary>
    public static class LookoutRules
    {
        /// <summary>A cairn is put up within this of the player and taken down beyond the second (Wayside's own distances).</summary>
        public const float ShowMetres = 320f, KeepMetres = 380f;

        /// <summary>A lookout's own radius (the table says 6): found within this and 15 m, as the builder's towers are.</summary>
        public const float MaxRadius = 60f;

        public sealed class Row
        {
            public string Id;
            public float X, Y, Z, Radius, SightMean, SightMin, RoadMetres, Rise;
            /// <summary>v2 tables: where on the road past it a rider is first told of it (the farthest road point that sees its top, and how far out),
            /// and where that road passes nearest. NaN in a v1 table.</summary>
            public float ToldX = float.NaN, ToldY = float.NaN, ToldMetres = float.NaN, PassX = float.NaN, PassY = float.NaN;
            public bool HasRoad => !float.IsNaN(ToldX) && !float.IsNaN(PassX);
        }

        /// <summary>The rows of a land_lookouts table, scene metres: v1's nine columns, or v2's fourteen (the told and pass points, lookouts_table.py
        /// since vc9 run 20261127_074415). A row with a missing or odd field, or a second of the same id, is counted in <paramref name="problems"/> and
        /// left out; comment lines are skipped.</summary>
        public static List<Row> Parse(IEnumerable<string> lines, out int problems)
        {
            var rows = new List<Row>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            problems = 0;
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#') continue;
                string[] f = line.Split('\t');
                var r = new Row { Id = f.Length > 0 ? f[0].Trim() : "" };
                if (f.Length < 9 || r.Id.Length == 0 || !ids.Add(r.Id)
                    || !Num(f[1], out r.X) || !Num(f[2], out r.Y) || !Num(f[3], out r.Z) || !Num(f[4], out r.Radius)
                    || !Num(f[5], out r.SightMean) || !Num(f[6], out r.SightMin) || !Num(f[7], out r.RoadMetres) || !Num(f[8], out r.Rise)
                    || r.Radius <= 0f || r.Radius > MaxRadius || r.X < 0f || r.Y < 0f
                    || (f.Length >= 14 && !(Num(f[9], out r.ToldX) && Num(f[10], out r.ToldY) && Num(f[11], out r.ToldMetres) && Num(f[12], out r.PassX) && Num(f[13], out r.PassY))))
                {
                    problems++;
                    continue;
                }
                rows.Add(r);
            }
            return rows;
        }

        /// <summary>A straight ride past a v2 lookout along its road's chord: <paramref name="before"/> m out beyond the told point, the told point, the
        /// road's nearest point, and <paramref name="after"/> m on past it (the test word's line when the road itself cannot be walked). Empty for a v1 row.</summary>
        public static List<(float X, float Y)> ChordRide(Row r, float before = 150f, float after = 120f)
        {
            var line = new List<(float X, float Y)>();
            if (r == null || !r.HasRoad) return line;
            float ux = r.ToldX - r.PassX, uy = r.ToldY - r.PassY, n = (float)Math.Sqrt(ux * ux + uy * uy);
            if (n < 1f) return line;
            ux /= n; uy /= n;
            line.Add((r.ToldX + ux * before, r.ToldY + uy * before));
            line.Add((r.ToldX, r.ToldY));
            line.Add((r.PassX, r.PassY));
            line.Add((r.PassX - ux * after, r.PassY - uy * after));
            return line;
        }

        private static bool Num(string s, out float v) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>The native heap of stones a culture piles on its summits (the countryside builder's viewpoint cairns, tools/world/countryside.py CAIRN);
        /// an unknown or empty culture gets the Vlandian one.</summary>
        public static string CairnPrefab(string culture)
        {
            switch (culture)
            {
                case "battania": return "stone_pile_green_a";
                case "sturgia": return "stone_pile_green_b";
                case "nord": return "nord_rock_pile_03";
                case "empire": return "stone_pile_b";
                case "aserai": return "stone_pile_desert_a";
                case "khuzait": return "stone_pile_c";
                default: return "stone_pile_a";
            }
        }

        /// <summary>One stone heap of a cairn: its offset from the top in metres, its yaw in radians and its size.</summary>
        public struct Piece
        {
            public float Dx, Dy, Yaw, Scale;
        }

        /// <summary>The cairn of a lookout, by its id so it is the same every time: a big heap on the top and three lesser round it, 1.2-2.0 m out.</summary>
        public static Piece[] Cairn(string id)
        {
            uint h = 2166136261u;
            foreach (char c in id ?? "") h = (h ^ c) * 16777619u;
            float Unit(int k) { uint x = h + (uint)k * 2654435761u; x ^= x >> 15; x *= 2246822519u; x ^= x >> 13; return (x & 0xFFFFFF) / (float)0x1000000; }
            var pieces = new Piece[4];
            pieces[0] = new Piece { Dx = 0f, Dy = 0f, Yaw = Unit(0) * 6.2832f, Scale = 1.15f + 0.2f * Unit(1) };
            float a0 = Unit(2) * 6.2832f;
            for (int i = 1; i < 4; i++)
            {
                float a = a0 + i * 2.0944f + (Unit(10 + i) - 0.5f) * 0.6f, d = 1.2f + 0.8f * Unit(20 + i);
                pieces[i] = new Piece { Dx = (float)Math.Cos(a) * d, Dy = (float)Math.Sin(a) * d, Yaw = Unit(30 + i) * 6.2832f, Scale = 0.55f + 0.25f * Unit(40 + i) };
            }
            return pieces;
        }

        /// <summary>Whether a cairn stands (is put up) while the player is at this distance, and is taken down: the two distances keep it from flickering at the edge.</summary>
        public static bool Show(float metres, bool shown) => shown ? metres <= KeepMetres : metres <= ShowMetres;
    }
}
