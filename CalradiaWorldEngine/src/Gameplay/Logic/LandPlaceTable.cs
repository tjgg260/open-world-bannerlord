using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md sections 2 and 8): the land simulation's places, as S5 writes them (land_places_&lt;scene&gt;.tsv, final 2026-11-22, scene
    /// metres, one row a place that stands or is natural ground: id kind x y z facing use_x use_y radius built owner owner2 founder culture
    /// cause_code founded changed fate died households harvest stock flow makes grudge links roles road ref, read by name). Read by column name, so a new column doesn't break it and a missing one reads as unknown: a place is then
    /// only silent about what it doesn't know. No game types: the xUnit project compiles it (LandPlaceTableTests).
    /// </summary>
    public sealed class LandPlace
    {
        /// <summary>Cause: the run's short code (an event's condition); CauseText: its sentence, for people to say. A row may have either.</summary>
        public string Id = "", Kind = "", Cause = "", CauseText = "", Founder = "", Fate = "", Owner = "", Owner2 = "", Culture = "", Ref = "", Grudge = "", Died = "", Makes = "";
        public float X, Y, Z, Facing;   // Facing: degrees, 0 = +x; only when HasFacing
        public bool HasFacing;
        /// <summary>Where a player stands to use it, and its reach; NaN when the file has none.</summary>
        public float UseX = float.NaN, UseY = float.NaN, Radius = float.NaN;
        /// <summary>Pieces placed; -1: unknown.</summary>
        public int Built = -1;
        /// <summary>-1: unknown.</summary>
        public float RoadMetres = -1f;
        /// <summary>The run's years: when it began, and when its state last changed; MinValue when unknown.</summary>
        public int Founded = int.MinValue, Changed = int.MinValue;
        /// <summary>NaN: unknown (an empty cell is not a zero).</summary>
        public float Households = float.NaN, Harvest = float.NaN, Stock = float.NaN, Flow = float.NaN;
        /// <summary>What its people would know, in the file's order: role (market, mill, shrine, kin, lord, pair, deserted_of) to the place's or settlement's id.</summary>
        public readonly List<KeyValuePair<string, string>> Links = new List<KeyValuePair<string, string>>();
        /// <summary>Who stands there and from when to when, in hours.</summary>
        public readonly List<(string Role, float From, float To)> Roles = new List<(string, float, float)>();

        /// <summary>A number of the row by its name, or null: what an event's condition can ask for.</summary>
        public float? Number(string name)
        {
            float v;
            switch (name)
            {
                case "households": v = Households; break;
                case "harvest": v = Harvest; break;
                case "stock": v = Stock; break;
                case "flow": v = Flow; break;
                case "road": v = RoadMetres < 0f ? float.NaN : RoadMetres; break;
                case "built": v = Built < 0 ? float.NaN : Built; break;
                case "founded": v = Founded == int.MinValue ? float.NaN : Founded; break;
                case "changed": v = Changed == int.MinValue ? float.NaN : Changed; break;
                default: return null;
            }
            return float.IsNaN(v) ? (float?)null : v;
        }

        /// <summary>A word of the row by its name, or null when the row has none (unknown).</summary>
        public string Word(string name)
        {
            string s;
            switch (name)
            {
                case "kind": s = Kind; break;
                case "cause": s = Cause; break;
                case "fate": s = Fate; break;
                case "owner": s = Owner; break;
                case "owner2": s = Owner2; break;
                case "culture": s = Culture; break;
                case "grudge": s = Grudge; break;
                case "died": s = Died; break;
                case "makes": s = Makes; break;
                case "founder": s = Founder; break;
                default: return null;
            }
            return s.Length > 0 ? s : null;
        }

        public string Link(string role)
        {
            foreach (KeyValuePair<string, string> l in Links) if (l.Key == role) return l.Value;
            return null;
        }
    }

    /// <summary>The whole table and the reader. Problems are kept as text, one a row at most: the table is used with what could be read.</summary>
    public sealed class LandPlaceTable
    {
        public readonly List<LandPlace> Places = new List<LandPlace>();
        public readonly List<string> Problems = new List<string>();
        /// <summary>The run's last year, from a comment line "# run_year=240"; MinValue when the file doesn't say, and then no place has an age.</summary>
        public int RunYear = int.MinValue;
        private readonly Dictionary<string, LandPlace> _byId = new Dictionary<string, LandPlace>(StringComparer.Ordinal);
        private readonly Dictionary<long, List<LandPlace>> _grid = new Dictionary<long, List<LandPlace>>();
        public const float Cell = 512f;

        private static readonly string[] Needed = { "id", "kind", "x", "y", "z" };

        public LandPlace Get(string id) => id != null && _byId.TryGetValue(id, out LandPlace p) ? p : null;

        /// <summary>Years between a place's beginning and the run's end; null when either isn't known.</summary>
        public int? Age(LandPlace p) => p == null || p.Founded == int.MinValue || RunYear == int.MinValue ? (int?)null : RunYear - p.Founded;

        /// <summary>Is there anything to find there? A lonely stretch is natural ground; anything else must have been built.</summary>
        public static bool Stands(LandPlace p) => p.Kind == "lurk" || p.Built >= 1;

        /// <summary>The nearest place of one of some kinds that stands, within reach, not the one asked from; null if none.</summary>
        public LandPlace Nearest(float x, float y, float reach, ICollection<string> kinds, string except = null)
        {
            LandPlace best = null;
            float bd = reach * reach;
            foreach (LandPlace p in Places)
            {
                float dx = p.X - x, dy = p.Y - y, d = dx * dx + dy * dy;
                if (d > bd || p.Id == except || !kinds.Contains(p.Kind) || !Stands(p)) continue;
                bd = d;
                best = p;
            }
            return best;
        }

        /// <summary>The places within <paramref name="reach"/> m of a point, from the grid's cells (no order); the list is reused by the caller.</summary>
        public void Near(float x, float y, float reach, List<LandPlace> into)
        {
            into.Clear();
            int r = (int)Math.Ceiling(reach / Cell);
            int cx = (int)Math.Floor(x / Cell), cy = (int)Math.Floor(y / Cell);
            float reach2 = reach * reach;
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (!_grid.TryGetValue(KeyOf(cx + dx, cy + dy), out List<LandPlace> cell)) continue;
                    foreach (LandPlace p in cell)
                    {
                        float ddx = p.X - x, ddy = p.Y - y;
                        if (ddx * ddx + ddy * ddy <= reach2) into.Add(p);
                    }
                }
            }
        }

        private static long KeyOf(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

        /// <summary>Read a table's lines. The first line that starts with '#' and has tabs is the header; without one the table has no columns we know.</summary>
        public static LandPlaceTable Read(IEnumerable<string> lines)
        {
            var t = new LandPlaceTable();
            Dictionary<string, int> col = null;
            int number = 0;
            foreach (string raw in lines)
            {
                number++;
                string line = raw == null ? "" : raw.TrimEnd('\r', '\n');
                if (line.Length == 0) continue;
                if (line[0] == '#')
                {
                    int ry = line.IndexOf("run_year=", StringComparison.Ordinal);
                    if (ry >= 0)
                    {
                        string y = line.Substring(ry + 9);
                        int end = 0;
                        while (end < y.Length && (char.IsDigit(y[end]) || (end == 0 && y[end] == '-'))) end++;
                        if (int.TryParse(y.Substring(0, end), NumberStyles.Integer, CultureInfo.InvariantCulture, out int year)) t.RunYear = year;
                        else t.Problems.Add($"run_year '{y}' is not a year");
                        continue;
                    }
                    if (col == null && line.IndexOf('\t') > 0)
                    {
                        col = new Dictionary<string, int>(StringComparer.Ordinal);
                        string[] names = line.TrimStart('#', ' ').Split('\t');
                        for (int i = 0; i < names.Length; i++) col[names[i].Trim().ToLowerInvariant()] = i;
                    }
                    continue;
                }
                if (col == null) { t.Problems.Add("no header row (# id<tab>kind<tab>...)"); return t; }
                t.Row(line.Split('\t'), col, number);
            }
            if (col == null && t.Places.Count == 0 && t.Problems.Count == 0) t.Problems.Add("no header row (# id<tab>kind<tab>...)");
            return t;
        }

        private void Row(string[] f, Dictionary<string, int> col, int number)
        {
            foreach (string n in Needed)
            {
                if (!col.TryGetValue(n, out int at) || at >= f.Length || f[at].Trim().Length == 0)
                {
                    Problems.Add($"row {number}: no {n}");
                    return;
                }
            }
            string S(string name) => col.TryGetValue(name, out int at) && at < f.Length ? f[at].Trim() : "";
            bool Num(string name, out float v) => float.TryParse(S(name), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            var p = new LandPlace { Id = S("id"), Kind = S("kind").ToLowerInvariant(), Cause = S("cause_code").ToLowerInvariant(), CauseText = S("cause"), Founder = S("founder"),
                                    Fate = S("fate").ToLowerInvariant(), Owner = S("owner"), Owner2 = S("owner2"), Culture = S("culture").ToLowerInvariant(),
                                    Ref = S("ref"), Grudge = S("grudge"), Died = S("died"), Makes = S("makes") };
            if (_byId.ContainsKey(p.Id)) { Problems.Add($"row {number}: id {p.Id} twice"); return; }
            if (!Num("x", out p.X) || !Num("y", out p.Y) || !Num("z", out p.Z)) { Problems.Add($"row {number}: {p.Id}: x, y or z is not a number"); return; }
            p.HasFacing = Num("facing", out p.Facing) || Num("heading", out p.Facing);
            if (Num("use_x", out float ux)) p.UseX = ux;
            if (Num("use_y", out float uy)) p.UseY = uy;
            if (Num("radius", out float rd)) p.Radius = rd;
            if (int.TryParse(S("built"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int built)) p.Built = built;
            if (Num("road", out float road)) p.RoadMetres = road;
            if (int.TryParse(S("founded"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int since)) p.Founded = since;
            if (int.TryParse(S("changed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int year)) p.Changed = year;
            if (Num("households", out float hh)) p.Households = hh;
            if (Num("harvest", out float hv)) p.Harvest = hv;
            if (Num("stock", out float st)) p.Stock = st;
            if (Num("flow", out float fl)) p.Flow = fl;
            foreach (string link in S("links").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int c = link.IndexOf(':');
                if (c <= 0 || c >= link.Length - 1) { Problems.Add($"row {number}: {p.Id}: link '{link}' is not role:id"); continue; }
                p.Links.Add(new KeyValuePair<string, string>(link.Substring(0, c).Trim().ToLowerInvariant(), link.Substring(c + 1).Trim()));
            }
            foreach (string role in S("roles").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) Role(p, role, number);
            Places.Add(p);
            _byId[p.Id] = p;
            long k = KeyOf((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell));
            if (!_grid.TryGetValue(k, out List<LandPlace> cell)) _grid[k] = cell = new List<LandPlace>();
            cell.Add(p);
        }

        /// <summary>"role:from-to" in hours, over midnight too (a watchman, 20-6).</summary>
        private void Role(LandPlace p, string role, int number)
        {
            int c = role.IndexOf(':'), d = role.IndexOf('-', c + 1);
            var inv = CultureInfo.InvariantCulture;
            if (c > 0 && d > c && float.TryParse(role.Substring(c + 1, d - c - 1), NumberStyles.Float, inv, out float a) &&
                float.TryParse(role.Substring(d + 1), NumberStyles.Float, inv, out float b))
                p.Roles.Add((role.Substring(0, c).Trim().ToLowerInvariant(), a, b));
            else Problems.Add($"row {number}: {p.Id}: role '{role}' is not role:from-to");
        }

        /// <summary>Is this hour within a role's hours (from-to, over midnight when from is the later)?</summary>
        public static bool Present(float from, float to, float hour) => from <= to ? hour >= from && hour < to : hour >= from || hour < to;
    }

    /// <summary>
    /// An event's condition on a place's row, as an event file writes it: "flow&lt;0.5;fate=deserted;culture!=empire;died~plague", all of them true.
    /// Operators: = != &lt; &lt;= &gt; &gt;= and ~ (contains). A number the row doesn't know makes its condition false, never true, so an event is never
    /// offered on a state the simulation didn't state.
    /// </summary>
    public sealed class PlaceCondition
    {
        private readonly List<(string Name, string Op, string Value)> _all = new List<(string, string, string)>();
        private static readonly string[] Ops = { "!=", "<=", ">=", "=", "<", ">", "~" };
        /// <summary>The last four aren't columns but what is true now: the years since a place began, the days since the last real robbery near it, and the metres to the nearest painted woods and to the nearest water (R-125, the valley RPG brief).</summary>
        private static readonly HashSet<string> Numbers = new HashSet<string> { "households", "harvest", "stock", "flow", "road", "founded", "changed", "built", "age", "robbed", "woods", "water" };
        private static readonly HashSet<string> Words = new HashSet<string> { "kind", "cause", "fate", "owner", "owner2", "culture", "grudge", "died", "makes", "founder" };

        public int Count => _all.Count;

        /// <summary>The condition read, or null and a reason: an unknown name or operator is an error here, not a condition that is always false.</summary>
        public static PlaceCondition Parse(string text, out string error)
        {
            error = null;
            var c = new PlaceCondition();
            foreach (string raw in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                string op = null;
                int at = -1;
                foreach (string o in Ops)
                {
                    int i = part.IndexOf(o, StringComparison.Ordinal);
                    if (i > 0 && (at < 0 || i < at)) { at = i; op = o; }
                }
                if (op == null) { error = $"'{part}' has no operator"; return null; }
                string name = part.Substring(0, at).Trim().ToLowerInvariant(), value = part.Substring(at + op.Length).Trim().ToLowerInvariant();
                bool number = Numbers.Contains(name);
                if (!number && !Words.Contains(name)) { error = $"'{name}' is not a column an event may ask for"; return null; }
                if (value.Length == 0) { error = $"'{part}' has no value"; return null; }
                if (number && (op == "~" || !float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))) { error = $"'{part}' needs a number"; return null; }
                if (!number && op != "=" && op != "!=" && op != "~") { error = $"'{part}': {name} is a word, use = != or ~"; return null; }
                c._all.Add((name, op, value));
            }
            return c;
        }

        /// <summary>Does any part ask for this name? (An event that asks for a robbery is about one.)</summary>
        public bool Asks(string name)
        {
            foreach (var part in _all) if (part.Name == name) return true;
            return false;
        }

        public bool Holds(LandPlace p) => Holds(p, null);

        /// <summary>now: what is true at this moment by its name (age, robbed), null when it isn't known; asked only for a name that isn't a column.</summary>
        public bool Holds(LandPlace p, Func<string, float?> now)
        {
            foreach ((string name, string op, string value) in _all)
            {
                if (Numbers.Contains(name))
                {
                    float? v = p.Number(name) ?? now?.Invoke(name);
                    if (v == null) return false;
                    float want = float.Parse(value, CultureInfo.InvariantCulture);
                    bool ok = op == "=" ? Math.Abs(v.Value - want) < 1e-4f : op == "!=" ? Math.Abs(v.Value - want) >= 1e-4f
                        : op == "<" ? v.Value < want : op == "<=" ? v.Value <= want : op == ">" ? v.Value > want : v.Value >= want;
                    if (!ok) return false;
                    continue;
                }
                string w = p.Word(name);
                if (op == "!=") { if (w != null && string.Equals(w, value, StringComparison.OrdinalIgnoreCase)) return false; continue; }
                if (w == null) return false;
                if (op == "~" ? w.ToLowerInvariant().IndexOf(value, StringComparison.Ordinal) < 0 : !string.Equals(w, value, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
    }
}
