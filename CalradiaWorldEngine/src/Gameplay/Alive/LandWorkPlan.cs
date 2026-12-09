using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>One stretch of work of S5's land plan (<c>land_work_&lt;scene&gt;.tsv</c>, tools/world/land_growth_labour.py): a gang of a village on one furlong, one operation, from day to day of the 84-day year, from hour to hour.</summary>
    public struct LandWorkRow
    {
        public string Furlong, Kind, Village, Op;
        public int DayFrom, DayTo, People, Teams;
        public float HourFrom, HourTo;
    }

    /// <summary>
    /// The land plan read for field work (battle_settings field_work_plan, default 0; needs field_work): which furlong is worked when, by how many, at what (R-122 / R-125, tools/design/VALLEY_PEOPLE.md). No game types, so
    /// tests/CalradiaWorldEngine.Tests runs it. The table's columns (header line <c># id kind crop x y radius village op day_from day_to hour_from hour_to people carts teams area_ha walk_m furlong</c>) are read by name, so a
    /// later column does not move them; comment lines (the header, the <c># made_by</c> line) and unreadable rows are skipped. The year is the campaign's: 4 seasons of 21 days, day 0 the first of spring.
    /// </summary>
    public sealed class LandWorkPlan
    {
        public const int DaysPerSeason = 21, Year = 84;

        private readonly Dictionary<string, List<LandWorkRow>> _byFurlong = new Dictionary<string, List<LandWorkRow>>();

        /// <summary>Rows read, and rows skipped as unreadable.</summary>
        public int Rows { get; private set; }
        public int Bad { get; private set; }

        /// <summary>Furlongs with at least one row.</summary>
        public int Furlongs => _byFurlong.Count;

        /// <summary>The day of the plan's year of a campaign season (0 spring .. 3 winter) and day of that season (0 based).</summary>
        public static int DayOfYear(int season, int dayOfSeason)
        {
            int d = ((season % 4 + 4) % 4) * DaysPerSeason + Math.Max(0, Math.Min(DaysPerSeason - 1, dayOfSeason));
            return d;
        }

        /// <summary>What the plan's operation asks for at the furlong's spots: the scythe, pitchfork and cart for reaping, carting, haymaking and gathering; the digging and shovelling spots for the rest (ploughing, sowing,
        /// hoeing, weeding, digging).</summary>
        public static FieldTask TaskOf(string op)
        {
            string o = (op ?? "").ToLowerInvariant();
            if (o.Contains("reap") || o.Contains("cart") || o.Contains("hay") || o.Contains("vintage") || o.Contains("pulling") || o.Contains("beating")) return FieldTask.Harvest;
            return FieldTask.Dig;
        }

        /// <summary>Reads the table's lines.</summary>
        public static LandWorkPlan Parse(IEnumerable<string> lines)
        {
            var plan = new LandWorkPlan();
            Dictionary<string, int> col = null;
            var inv = CultureInfo.InvariantCulture;
            foreach (string raw in lines)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string line = raw.TrimEnd('\r');
                if (line[0] == '#')
                {
                    if (col == null && line.IndexOf('\t') >= 0)
                    {
                        string[] h = line.Substring(1).Trim().Split('\t');
                        col = new Dictionary<string, int>();
                        for (int i = 0; i < h.Length; i++) col[h[i].Trim()] = i;
                    }
                    continue;
                }
                if (col == null || !col.ContainsKey("furlong") || !col.ContainsKey("op")) { plan.Bad++; continue; }
                string[] f = line.Split('\t');
                string Get(string name) => col.TryGetValue(name, out int i) && i < f.Length ? f[i].Trim() : "";
                string furlong = Get("furlong");
                if (furlong.Length == 0 ||
                    !int.TryParse(Get("day_from"), NumberStyles.Integer, inv, out int d0) || !int.TryParse(Get("day_to"), NumberStyles.Integer, inv, out int d1) ||
                    !float.TryParse(Get("hour_from"), NumberStyles.Float, inv, out float h0) || !float.TryParse(Get("hour_to"), NumberStyles.Float, inv, out float h1) ||
                    !int.TryParse(Get("people"), NumberStyles.Integer, inv, out int people) || d1 < d0 || h1 <= h0 || people < 0)
                {
                    plan.Bad++;
                    continue;
                }
                int.TryParse(Get("teams"), NumberStyles.Integer, inv, out int teams);
                var row = new LandWorkRow { Furlong = furlong, Kind = Get("kind").ToLowerInvariant(), Village = Get("village"), Op = Get("op"), DayFrom = d0, DayTo = d1, HourFrom = h0, HourTo = h1, People = people, Teams = teams };
                if (!plan._byFurlong.TryGetValue(furlong, out List<LandWorkRow> list)) plan._byFurlong[furlong] = list = new List<LandWorkRow>();
                list.Add(row);
                plan.Rows++;
            }
            return plan;
        }

        /// <summary>
        /// The furlong's work at this day of the year and hour: how many people (the rows that cover it summed, at most <paramref name="cap"/>), what they do (the largest gang's task; ties to the earlier row) and its
        /// operation; with <paramref name="kind"/> only the rows of that kind of land (field, vine, olive, flax, garden, meadow, pasture). False with 0 people when nothing is planned then (or the furlong has no row): the furlong lies idle. Allocation-free: WorkLife asks it every second for the furlongs near the player.
        /// </summary>
        public bool Active(string furlong, int dayOfYear, float hour, int cap, out int people, out FieldTask task, out string op, string kind = null)
        {
            people = 0;
            task = FieldTask.Dig;
            op = "";
            if (string.IsNullOrEmpty(furlong) || !_byFurlong.TryGetValue(furlong, out List<LandWorkRow> rows)) return false;
            int best = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                LandWorkRow r = rows[i];
                if (dayOfYear < r.DayFrom || dayOfYear > r.DayTo || hour < r.HourFrom || hour >= r.HourTo || r.People <= 0) continue;
                if (kind != null && r.Kind != kind) continue;   // (a furlong's field row takes its field's gangs, its vine row its vines')
                people += r.People;
                if (best < 0 || r.People > rows[best].People) best = i;
            }
            if (best < 0) return false;
            if (people > cap) people = cap;
            task = TaskOf(rows[best].Op);
            op = rows[best].Op;
            return people > 0;
        }

        /// <summary>The furlong has rows at all (a furlong of the build with no plan row is left idle with the plan on, and counted).</summary>
        public bool Has(string furlong) => !string.IsNullOrEmpty(furlong) && _byFurlong.ContainsKey(furlong);
    }
}
