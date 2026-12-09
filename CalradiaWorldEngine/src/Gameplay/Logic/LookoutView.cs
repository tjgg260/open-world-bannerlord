using System;
using System.Collections.Generic;
using System.Text;
using CalradiaWorldEngine.Gameplay.Sight;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (battle_settings alive_places_lookout_land, 0): what a rider at the top of a lookout makes out of the land's own places, and sketches on his
    /// map. Places.Look pencilled only the wilderness table's shrines, ruins and lookouts within 1.5 km. The valley holds 24 of those, so a summit had two
    /// or none round it, and they were known already. Batch 4 (vc10 run 20261127_155651): lk_2's two were the cross the same word had just found and
    /// lk_3, told of on the way to it, so the top answered "0 places sketched on your map". The land simulation's inns, alehouses, hamlets and mills
    /// stand round every summit: on vc10, offline, 3 to 12 are in clear sight within 1.5 km of each of its nine lookouts (8 from lk_2).
    /// A place is seen when the sight map's ray reaches its roof or sails (<see cref="SightRules.Ray"/>; trees thin it). The rider stands on the true
    /// summit, which the map's 50 m cells average down by 4-21 m, so the difference is added to his eye. The nearest place of each kind comes first,
    /// then the nearest others, at most <see cref="MaxMarks"/>. A place known already is not told again. No game types (LookoutViewTests).
    /// </summary>
    public static class LookoutView
    {
        public const float Reach = 1500f;
        public const float MinTransmission = 0.3f;
        public const int MaxMarks = 6;

        /// <summary>The land's places worth a mark, in the order a traveller wants them (cottages and farmsteads are the country itself; a cross
        /// is a shrine of Places already; a lonely stretch shows nothing).</summary>
        public static readonly string[] Kinds = { "inn", "hamlet", "mill", "windmill", "alehouse", "deserted_hamlet" };

        public static int Rank(string kind) => Array.IndexOf(Kinds, kind);

        public static bool OfNote(string kind) => Rank(kind) >= 0;

        /// <summary>How high over its ground a place shows from afar, in metres (a roof and its hearth smoke, a windmill's sails); 0 if not of note.</summary>
        public static float TopOf(string kind)
        {
            switch (kind)
            {
                case "inn":
                case "hamlet": return 8f;
                case "mill": return 7f;
                case "windmill": return 14f;
                case "alehouse": return 6f;
                case "deserted_hamlet": return 4f;
            }
            return 0f;
        }

        /// <summary>"an inn", "two hamlets".</summary>
        public static string Noun(string kind, int n)
        {
            string one, many;
            switch (kind)
            {
                case "inn": one = "an inn"; many = "inns"; break;
                case "hamlet": one = "a hamlet"; many = "hamlets"; break;
                case "mill": one = "a mill"; many = "mills"; break;
                case "windmill": one = "a windmill"; many = "windmills"; break;
                case "alehouse": one = "an alehouse"; many = "alehouses"; break;
                case "deserted_hamlet": one = "a deserted hamlet"; many = "deserted hamlets"; break;
                default: one = "a place"; many = "places"; break;
            }
            return n == 1 ? one : $"{LandWords.Count(n)} {many}";
        }

        /// <summary>The rider's eye over the sight map's ground: his own eye, and how far the true summit stands above the map's (never below it).</summary>
        public static float EyeAbove(float eye, float trueGround, float mapGround)
        {
            float lift = trueGround - mapGround;
            return eye + (lift > 0f && lift < 60f ? lift : 0f);   // (a wild difference is a bad read, not a summit)
        }

        /// <summary>Is the place's top in clear sight from (ex, ey)? With no sight map, everything within reach is.</summary>
        public static bool Sees(SightRaster map, float ex, float ey, float eyeAbove, LandPlace p)
            => map == null || SightRules.Ray(map, ex, ey, eyeAbove, p.X, p.Y, TopOf(p.Kind), MinTransmission, out _, out _);

        /// <summary>The places to sketch from (x, y). A place counts if it is of note, stands, lies within <see cref="Reach"/>, is not known, and is
        /// seen. The nearest of each kind comes first (in <see cref="Kinds"/> order), then the nearest others, at most <paramref name="max"/>. Each
        /// place is looked at once at most. The result is in Kinds order, nearest first within a kind, as it is told.</summary>
        public static List<LandPlace> Choose(IList<LandPlace> near, float x, float y, Func<string, bool> known, Func<LandPlace, bool> seen, int max = MaxMarks)
        {
            var c = new List<KeyValuePair<float, LandPlace>>();
            if (near != null)
                foreach (LandPlace p in near)
                {
                    if (p == null || !OfNote(p.Kind) || !LandPlaceTable.Stands(p)) continue;
                    float dx = p.X - x, dy = p.Y - y, d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d > Reach || known != null && known(p.Id)) continue;
                    c.Add(new KeyValuePair<float, LandPlace>(d, p));
                }
            c.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value.Id, b.Value.Id));
            var looked = new Dictionary<LandPlace, bool>();
            bool Seen(LandPlace p)
            {
                if (!looked.TryGetValue(p, out bool s)) looked[p] = s = seen == null || seen(p);
                return s;
            }
            var picked = new List<KeyValuePair<float, LandPlace>>();
            var taken = new HashSet<LandPlace>();
            foreach (string kind in Kinds)
            {
                if (picked.Count >= max) break;
                foreach (KeyValuePair<float, LandPlace> e in c)
                    if (e.Value.Kind == kind && Seen(e.Value)) { picked.Add(e); taken.Add(e.Value); break; }
            }
            foreach (KeyValuePair<float, LandPlace> e in c)
            {
                if (picked.Count >= max) break;
                if (!taken.Contains(e.Value) && Seen(e.Value)) { picked.Add(e); taken.Add(e.Value); }
            }
            picked.Sort((a, b) =>
            {
                int r = Rank(a.Value.Kind).CompareTo(Rank(b.Value.Kind));
                return r != 0 ? r : a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value.Id, b.Value.Id);
            });
            var list = new List<LandPlace>(picked.Count);
            foreach (KeyValuePair<float, LandPlace> e in picked) list.Add(e.Value);
            return list;
        }

        /// <summary>What he makes out, as told: "From up here you make out an inn to the east, two hamlets to the north and south-west and a mill to
        /// the north. You sketch them on your map." Null when there is nothing.</summary>
        public static string Sentence(IList<LandPlace> picked, float x, float y)
        {
            if (picked == null || picked.Count == 0) return null;
            var clauses = new List<string>();
            foreach (string kind in Kinds)
            {
                var ways = new List<string>();
                int n = 0;
                foreach (LandPlace p in picked)
                {
                    if (p.Kind != kind) continue;
                    n++;
                    string way = LandWords.Compass(p.X - x, p.Y - y);
                    if (!ways.Contains(way)) ways.Add(way);
                }
                if (n > 0) clauses.Add($"{Noun(kind, n)} to the {Join(ways)}");
            }
            return $"From up here you make out {Join(clauses)}. You sketch {(picked.Count == 1 ? "it" : "them")} on your map.";
        }

        /// <summary>"a", "a and b", "a, b and c".</summary>
        public static string Join(IList<string> parts)
        {
            if (parts.Count == 0) return "";
            if (parts.Count == 1) return parts[0];
            var b = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) b.Append(i == parts.Count - 1 ? " and " : ", ");
                b.Append(parts[i]);
            }
            return b.ToString();
        }
    }
}
