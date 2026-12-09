using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (LIVING_LAND.md sections 2.3 and 8): the land simulation's other files, read by column name with an unknown cell unknown: where a person
    /// stands at a place (land_anchors), the sentence a cause is said in (land_causes), and the run's trips (land_trips). No game types: the xUnit
    /// project compiles it (LandTablesTests).
    /// </summary>
    internal static class LandRows
    {
        /// <summary>Each row as its cells by column name; the first '#' line with tabs is the header.</summary>
        public static IEnumerable<Func<string, string>> Read(IEnumerable<string> lines, List<string> problems)
        {
            Dictionary<string, int> col = null;
            foreach (string raw in lines)
            {
                string line = raw == null ? "" : raw.TrimEnd('\r', '\n');
                if (line.Length == 0) continue;
                if (line[0] == '#')
                {
                    if (col == null && line.IndexOf('\t') > 0)
                    {
                        col = new Dictionary<string, int>(StringComparer.Ordinal);
                        string[] names = line.TrimStart('#', ' ').Split('\t');
                        for (int i = 0; i < names.Length; i++) col[names[i].Trim().ToLowerInvariant()] = i;
                    }
                    continue;
                }
                if (col == null) { problems.Add("no header row"); yield break; }
                string[] f = line.Split('\t');
                Dictionary<string, int> c = col;
                yield return name => c.TryGetValue(name, out int at) && at < f.Length ? f[at].Trim() : "";
            }
            if (col == null && problems.Count == 0) problems.Add("no header row");
        }

        public static bool Number(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    /// <summary>One spot where a person stands or sits at a place: role (approach, work_1.., sit_1.., the kits' own), scene metres, facing.</summary>
    public sealed class LandAnchor
    {
        public string Place = "", Role = "";
        public float X, Y, Z, Facing;

        /// <summary>The first of a place's anchors that has one of these roles, the roles in order; null if none.</summary>
        public static LandAnchor Pick(List<LandAnchor> anchors, params string[] roles)
        {
            if (anchors == null) return null;
            foreach (string role in roles)
                foreach (LandAnchor a in anchors)
                    if (a.Role == role) return a;
            return null;
        }

        /// <summary>All of a file, by place.</summary>
        public static Dictionary<string, List<LandAnchor>> Read(IEnumerable<string> lines, List<string> problems)
        {
            var by = new Dictionary<string, List<LandAnchor>>(StringComparer.Ordinal);
            foreach (Func<string, string> r in LandRows.Read(lines, problems))
            {
                var a = new LandAnchor { Place = r("point_id"), Role = r("role").ToLowerInvariant() };
                if (a.Place.Length == 0 || a.Role.Length == 0 || !LandRows.Number(r("x"), out a.X) || !LandRows.Number(r("y"), out a.Y) || !LandRows.Number(r("z"), out a.Z))
                {
                    problems.Add($"anchor '{a.Place}' '{a.Role}' is not readable");
                    continue;
                }
                LandRows.Number(r("facing"), out a.Facing);
                if (!by.TryGetValue(a.Place, out List<LandAnchor> list)) by[a.Place] = list = new List<LandAnchor>();
                list.Add(a);
            }
            return by;
        }
    }

    /// <summary>What a cause is said in: a code and a sentence with tokens ({FOUNDER} {YEAR} {OWNER} {LINK:market}).</summary>
    public sealed class LandCauses
    {
        private readonly Dictionary<string, string> _sentence = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public int Count => _sentence.Count;

        public static LandCauses Read(IEnumerable<string> lines, List<string> problems)
        {
            var c = new LandCauses();
            foreach (Func<string, string> r in LandRows.Read(lines, problems))
            {
                string code = r("code"), sentence = r("sentence");
                if (code.Length == 0 || sentence.Length == 0) { problems.Add($"cause '{code}' has no sentence"); continue; }
                if (c._sentence.ContainsKey(code)) { problems.Add($"cause '{code}' twice"); continue; }
                c._sentence[code] = sentence;
            }
            return c;
        }

        public bool Has(string code) => code != null && _sentence.ContainsKey(code);

        /// <summary>The sentence with its tokens filled from <paramref name="token"/>, or null when the code isn't known or a token of it isn't: a line with a
        /// hole in it is never said.</summary>
        public string Say(string code, Func<string, string> token)
        {
            if (code == null || !_sentence.TryGetValue(code, out string s)) return null;
            var o = new StringBuilder();
            for (int i = 0; i < s.Length;)
            {
                int open = s.IndexOf('{', i);
                if (open < 0) { o.Append(s, i, s.Length - i); break; }
                o.Append(s, i, open - i);
                int close = s.IndexOf('}', open);
                if (close < 0) return null;
                string v = token(s.Substring(open + 1, close - open - 1));
                if (string.IsNullOrEmpty(v)) return null;
                o.Append(v);
                i = close + 1;
            }
            return o.ToString();
        }
    }

    /// <summary>One kind of going between two places, as the run states it: so many a day, in these seasons and hours, with these goods.</summary>
    public sealed class LandTrip
    {
        public string From = "", To = "", Kind = "", Src = "", Goods = "";
        public float PerDay, HourFrom, HourTo = 24f;
        public int People = 1, Beasts;
        public readonly List<string> Paths = new List<string>();
        private readonly HashSet<string> _seasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Only a run trip is ours to show: a campaign row is a real party (PartyPresence shows it), and a row that doesn't say is not spawned either.</summary>
        public bool Ours => Src == "run";

        public bool InSeason(string season) => _seasons.Count == 0 || _seasons.Contains(season ?? "");

        public string Key => From + ">" + To + ">" + Kind;

        /// <summary>The hours of one day's departures, the same on every machine: the whole part of PerDay, and the rest by a stable draw for the day.</summary>
        public List<float> Departures(int day)
        {
            var o = new List<float>();
            if (PerDay <= 0f || HourTo <= HourFrom) return o;
            int n = (int)Math.Floor(PerDay);
            if (Unit(day, 9001) < PerDay - n) n++;
            float span = HourTo - HourFrom;
            for (int k = 0; k < n; k++) o.Add(HourFrom + (k + Unit(day, k)) / n * span);
            return o;
        }

        /// <summary>A number in [0, 1) from the trip, the day and a salt: a stable hash, not a roll.</summary>
        private float Unit(int day, int salt)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in Key) h = (h ^ ch) * 16777619;
                h = (h ^ (uint)day) * 16777619;
                h = (h ^ (uint)salt) * 16777619;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        public static List<LandTrip> Read(IEnumerable<string> lines, List<string> problems)
        {
            var o = new List<LandTrip>();
            foreach (Func<string, string> r in LandRows.Read(lines, problems))
            {
                var t = new LandTrip { From = r("from"), To = r("to"), Kind = r("kind").ToLowerInvariant(), Src = r("src").ToLowerInvariant(), Goods = r("goods") };
                if (t.From.Length == 0 || t.To.Length == 0 || !LandRows.Number(r("per_day"), out t.PerDay)) { problems.Add($"trip '{t.From}' to '{t.To}' is not readable"); continue; }
                LandRows.Number(r("hour_from"), out t.HourFrom);
                if (LandRows.Number(r("hour_to"), out float to)) t.HourTo = to;
                if (LandRows.Number(r("people"), out float people) && people >= 1f) t.People = (int)people;
                if (LandRows.Number(r("beasts"), out float beasts) && beasts >= 0f) t.Beasts = (int)beasts;
                foreach (string s in r("season").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) t._seasons.Add(s.Trim());
                foreach (string s in r("path_ids").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) t.Paths.Add(s.Trim());
                o.Add(t);
            }
            return o;
        }
    }
}
