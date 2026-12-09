using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // R-142 lasting marks on the land (tools/design/LASTING_MARKS.md). The pure rules: no game types, so
    // tools/tests/CalradiaWorldEngine.Tests compiles them (LandMarksRulesTests). Everything the player sees here is a state of
    // the land worked out from the campaign's day, a site's seed and the few saved events (raids); only those events are saved.

    /// <summary>How a furlong's corn looks. The first four are CropCalendar.Stages' indices (spring, summer, ripe, bare).</summary>
    public enum FieldLook { Young = 0, Growing = 1, Ripe = 2, Bare = 3, Burned = 4 }

    /// <summary>The state a PB state prefab is shown in.</summary>
    public enum MarkState { Growing, Grown, Harvested, Empty, Fruits, Unlit, Burning, Ready, Full, Depleted }

    /// <summary>One saved change to the land: what (kind), which (key), where, when (campaign hours) and one number.</summary>
    public sealed class LandMark
    {
        public string Kind, Key;
        public float X, Y;
        public double Hours;
        public float Value;
    }

    /// <summary>One furlong of S5's land plan (land_work_&lt;scene&gt;.tsv): its crop, its disc and the days of its year's
    /// operations.</summary>
    public sealed class Furlong
    {
        public string Id = "", Crop = "", Village = "";
        public float X, Y, Radius;
        public readonly HashSet<int> Sow = new HashSet<int>(), Reap = new HashSet<int>(), Plough = new HashSet<int>();
    }

    /// <summary>The land plan read as furlongs (columns by name, as LandWorkPlan reads them; bad rows skipped).</summary>
    public static class FurlongTable
    {
        public static Dictionary<string, Furlong> Parse(IEnumerable<string> lines)
        {
            var all = new Dictionary<string, Furlong>(StringComparer.Ordinal);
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
                if (col == null) continue;
                string[] f = line.Split('\t');
                string Get(string name) => col.TryGetValue(name, out int i) && i < f.Length ? f[i].Trim() : "";
                string id = Get("furlong");
                if (id.Length == 0 || Get("kind") != "field") continue;
                if (!int.TryParse(Get("day_from"), NumberStyles.Integer, inv, out int d0) || !int.TryParse(Get("day_to"), NumberStyles.Integer, inv, out int d1) || d1 < d0) continue;
                if (!all.TryGetValue(id, out Furlong fu))
                {
                    if (!float.TryParse(Get("x"), NumberStyles.Float, inv, out float x) || !float.TryParse(Get("y"), NumberStyles.Float, inv, out float y)) continue;
                    float.TryParse(Get("radius"), NumberStyles.Float, inv, out float r);
                    fu = new Furlong { Id = id, Crop = FieldRules.ParseCrop(Get("crop")), Village = Get("village"), X = x, Y = y, Radius = r > 0f ? r : 60f };
                    all[id] = fu;
                }
                string op = Get("op").ToLowerInvariant();
                HashSet<int> into = op.Contains("sowing") ? fu.Sow : op.Contains("reaping") ? fu.Reap : op.Contains("plough") ? fu.Plough : null;
                if (into == null) continue;
                for (int d = d0; d <= d1 && d - d0 < LandMarksRules.Year; d++) into.Add(Mod(d));
            }
            return all;
        }

        private static int Mod(int d) => ((d % LandMarksRules.Year) + LandMarksRules.Year) % LandMarksRules.Year;
    }

    public static class LandMarksRules
    {
        public const int Year = 84, Season = 21;

        // ------------------------------------------------------------------ fields (land_marks_fields)

        /// <summary>How a furlong looks on this day of the year (0 = the first of spring), and the share of it already reaped
        /// while the reapers are on it. Null: not a corn furlong the plan sows and reaps (fallow, a pasture, an old row): the
        /// season's crop calendar is left as it is. A raid on its village while the corn stood (burnedDoy: the day of the year
        /// it came, daysSinceBurn: how long ago) leaves it Burned until it is next ploughed or sown, a year at the most.</summary>
        public static FieldLook? FieldLookOn(Furlong f, int doy, out float reapedShare, int burnedDoy = -1, double daysSinceBurn = -1)
        {
            reapedShare = 0f;
            if (f == null || f.Sow.Count == 0 || f.Reap.Count == 0) return null;
            doy = Mod(doy);
            if (burnedDoy >= 0 && daysSinceBurn >= 0 && daysSinceBurn < Year)
            {
                FieldLook then = Standing(f, Mod(burnedDoy), out _);
                if (then != FieldLook.Bare && daysSinceBurn < DaysToNextWork(f, Mod(burnedDoy))) return FieldLook.Burned;
            }
            return Standing(f, doy, out reapedShare);
        }

        private static FieldLook Standing(Furlong f, int doy, out float reaped)
        {
            reaped = 0f;
            int sowEnd = RunEnd(f.Sow), reapStart = RunStart(f.Reap), reapEnd = RunEnd(f.Reap);
            int reapLen = Mod(reapEnd - reapStart) + 1;
            int intoReap = Mod(doy - reapStart);
            if (intoReap < reapLen) { reaped = (intoReap + 1) / (float)(reapLen + 1); return FieldLook.Ripe; }
            int grow = Mod(reapStart - sowEnd);
            int age = Mod(doy - sowEnd);
            if (f.Sow.Contains(doy) || age == 0 || age >= grow) return FieldLook.Bare;   // ploughed and sown, or stubble after the reaping
            float u = age / (float)grow;
            return u < 0.4f ? FieldLook.Young : u < 0.8f ? FieldLook.Growing : FieldLook.Ripe;
        }

        /// <summary>Days from this day of the year to the furlong's next ploughing or sowing (1..84).</summary>
        public static int DaysToNextWork(Furlong f, int doy)
        {
            for (int k = 1; k <= Year; k++)
            {
                int d = Mod(doy + k);
                if (f.Sow.Contains(d) || f.Plough.Contains(d)) return k;
            }
            return Year;
        }

        /// <summary>The last day of the furlong's longest run of these days (cyclic over the year).</summary>
        public static int RunEnd(HashSet<int> days) => Run(days, true);
        public static int RunStart(HashSet<int> days) => Run(days, false);

        private static int Run(HashSet<int> days, bool end)
        {
            int best = -1, bestLen = -1;
            foreach (int d in days)
            {
                if (days.Contains(Mod(d - 1))) continue;   // d starts a run
                int len = 1;
                while (len < Year && days.Contains(Mod(d + len))) len++;
                int pick = end ? Mod(d + len - 1) : d;
                if (len > bestLen || (len == bestLen && pick < best)) { bestLen = len; best = pick; }
            }
            return best < 0 ? 0 : best;
        }

        /// <summary>Whether one strip of a furlong being reaped is already cut: a stable draw by the strip's key against the
        /// share, so the same strips go first every time the cell streams back.</summary>
        public static bool StripReaped(string stripKey, float share) => share > 0f && Hash01(stripKey) < share;

        // ------------------------------------------------------------------ fruit trees (land_marks_states)

        /// <summary>Apples hang from mid-summer to mid-autumn; olives from autumn to the middle of winter (beaten then).</summary>
        public static MarkState FruitOn(string prefab, int doy)
        {
            doy = Mod(doy);
            bool olive = (prefab ?? "").IndexOf("olive", StringComparison.Ordinal) >= 0;
            bool fruit = olive ? doy >= 2 * Season && doy < 3 * Season + 10 : doy >= Season + 10 && doy < 2 * Season + 12;
            return fruit ? MarkState.Fruits : MarkState.Empty;
        }

        /// <summary>A garden bed's crop (the pb_*_crop beds): growing in spring and early summer, grown to the end of summer, lifted
        /// (nothing shown) in autumn and winter.</summary>
        public static MarkState BedOn(int doy)
        {
            doy = Mod(doy);
            if (doy < Season + 7) return MarkState.Growing;
            if (doy < 2 * Season) return MarkState.Grown;
            return MarkState.Harvested;
        }

        // ------------------------------------------------------------------ the charcoal kiln (land_marks_kilns)

        public const int KilnCycle = 12, KilnStackDays = 3, KilnBurnDays = 6;

        /// <summary>A charcoal burners' kiln on this campaign day: the mound stacked and covered (unlit) for 3 days, burning for 6,
        /// opened and raked (ready: charcoal on the ground) for 3, each site at its own point of the 12-day round. Nobody burns in
        /// winter, nor while the village is looted or the site not worked: the mound stands cold.</summary>
        public static MarkState KilnOn(string siteKey, int day, int season, bool worked)
        {
            if (!worked || season == FieldRules.Winter) return MarkState.Unlit;
            int p = Mod12(day + (int)(Mix(WoodChopRules.Hash(siteKey ?? "")) % KilnCycle));
            return p < KilnStackDays ? MarkState.Unlit : p < KilnStackDays + KilnBurnDays ? MarkState.Burning : MarkState.Ready;
        }

        private static int Mod12(int d) => ((d % KilnCycle) + KilnCycle) % KilnCycle;

        // ------------------------------------------------------------------ mines (land_marks_mines)

        /// <summary>Worked days a face gives before it is spent, and the days the miners then take to drive a new one (PB's
        /// pb_resources: gold the slowest, coal and iron the quickest; their seconds read as days of a village's work).</summary>
        public static int FaceDays(string ore)
        {
            switch (ore)
            {
                case "gold": return 40;
                case "silver": return 28;
                case "coal": return 14;
                default: return 18;   // iron and the rest
            }
        }

        public const int NewFaceDays = 7, SpoilEvery = 12, MaxSpoil = 6;

        /// <summary>Days worked since the layer began: six days in seven (the seventh a rest day).</summary>
        public static int WorkedDays(double daysSinceEpoch) => daysSinceEpoch <= 0 ? 0 : (int)(Math.Floor(daysSinceEpoch) * 6 / 7);

        /// <summary>A mine face on this day: full while it is worked, depleted for a week while a new face is driven, at its own
        /// point of the round by the site's seed.</summary>
        public static MarkState MineOn(string siteKey, string ore, double daysSinceEpoch)
        {
            int face = FaceDays(ore), round = face + NewFaceDays;
            int w = WorkedDays(daysSinceEpoch) + (int)(Mix(WoodChopRules.Hash(siteKey ?? "")) % (uint)round);
            return w % round < face ? MarkState.Full : MarkState.Depleted;
        }

        /// <summary>The spoil heaps beside a mine or quarry: one from the start, one more every 12 worked days, six at most. They
        /// never go away.</summary>
        public static int SpoilHeaps(double daysSinceEpoch) => Math.Min(MaxSpoil, 1 + WorkedDays(daysSinceEpoch) / SpoilEvery);

        /// <summary>Where spoil heap i lies in the site's frame (+x the site's facing, metres): an arc behind the cart, clear of the
        /// builder's own kit (countryside.py LAYOUTS['mine'] and ['quarry'] reach 10 m).</summary>
        public static readonly (float X, float Y)[] SpoilSlots = { (-13f, 3f), (-14f, -5f), (-11f, 14f), (-17f, 0f), (-16f, 7f), (-13f, -10f) };

        /// <summary>A spoil heap's size: 0.8 to 1.2 of its prefab, by the site and the heap's number.</summary>
        public static float SpoilScale(string siteId, int i) => 0.8f + 0.4f * (float)Hash01(siteId + "#spoil" + i);

        /// <summary>The yaw of a site piece: the site's facing turned a quarter back (the prefab's front is +y), and up to 0.3 rad either
        /// way by its key, so no two sites' pieces stand alike.</summary>
        public static float SiteYaw(float fx, float fy, string key) => (float)Math.Atan2(fy, fx) - (float)Math.PI / 2f + (float)(Hash01(key) - 0.5) * 0.6f;

        /// <summary>Where the PB kiln and mine face stand in the site's frame: beyond the builder's kit, which reaches about 10 m.</summary>
        public static readonly (float X, float Y) KilnSlot = (0f, -12f), MineSlot = (14f, 4f);

        /// <summary>The ore a mine works, from its village's production (Village.VillageType id).</summary>
        public static string OreOf(string villageType)
        {
            string t = (villageType ?? "").ToLowerInvariant();
            if (t.Contains("silver")) return "silver";
            if (t.Contains("salt")) return "salt";
            if (t.Contains("gold")) return "gold";
            if (t.Contains("coal")) return "coal";
            return "iron";
        }

        /// <summary>The PB mine prefab for an ore (salt and stone have no depleted state: only their spoil grows).</summary>
        public static string MinePrefab(string ore)
        {
            switch (ore)
            {
                case "silver": return "pb_silver_mine";
                case "salt": return "pb_salt_mine";
                case "gold": return "pb_gold_mine";
                case "coal": return "pb_coal_mine";
                default: return "pb_iron_mine";
            }
        }

        // ------------------------------------------------------------------ felled trees grow back (felling_saplings)

        public const double StumpOnlyDays = 21.0;
        public static readonly string[] SaplingPrefabs = { "flora_tree_high_n_sprout_a", "flora_tree_high_n_sprout_b", "flora_tree_high_n_sprout_c" };

        /// <summary>A felled tree's sapling: none for its first season (the bare stump), then a sapling beside the stump growing
        /// from 0.35 to 1 of the sprout prefab's size until the tree is back (FellingRules.RegrowDays). Scale 0: no sapling.</summary>
        public static float SaplingScale(double ageDays)
        {
            if (ageDays < StumpOnlyDays || ageDays >= FellingRules.RegrowDays) return 0f;
            double u = (ageDays - StumpOnlyDays) / (FellingRules.RegrowDays - StumpOnlyDays);
            return (float)(0.35 + 0.65 * u);
        }

        /// <summary>Which sprout prefab, and its offset from the stump (0.7-1.2 m, a stable bearing), by the tree's key.</summary>
        public static string SaplingPrefab(string treeKey) => SaplingPrefabs[(int)(Mix(WoodChopRules.Hash(treeKey ?? "")) % (uint)SaplingPrefabs.Length)];

        public static (float X, float Y) SaplingOffset(string treeKey)
        {
            double a = Hash01((treeKey ?? "") + "#a") * Math.PI * 2.0, r = 0.7 + 0.5 * Hash01((treeKey ?? "") + "#r");
            return ((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
        }

        // ------------------------------------------------------------------ the PB state prefabs (children shown per state)

        /// <summary>The PB prefab families with states, and the direct child shown in each state (null: none shown). The rest of
        /// the family's state children are hidden. Read from companion/CalradiaWorldEnginePB/Prefabs (LandMarksRulesTests holds
        /// this table to those files).</summary>
        public static readonly Dictionary<string, Dictionary<MarkState, string>> States = BuildStates();

        private static Dictionary<string, Dictionary<MarkState, string>> BuildStates()
        {
            var t = new Dictionary<string, Dictionary<MarkState, string>>(StringComparer.Ordinal);
            foreach (string c in new[] { "cabbage", "flax", "watermelon", "garlic", "wheat", "leek", "melon" })
            {
                string p = "pb_" + c + "_crop";
                t[p] = new Dictionary<MarkState, string> { [MarkState.Growing] = p + "_growing", [MarkState.Grown] = p + "_grown", [MarkState.Harvested] = null };
            }
            t["pb_apple_tree"] = new Dictionary<MarkState, string> { [MarkState.Empty] = "pb_apple_tree_empty", [MarkState.Fruits] = "pb_apple_tree_fruits" };
            t["pb_charcoal_kiln"] = new Dictionary<MarkState, string>
            {
                [MarkState.Unlit] = "pb_charcoal_kiln_unlit", [MarkState.Burning] = "pb_charcoal_kiln_burning", [MarkState.Ready] = "pb_charcoal_kiln_destroyed",
            };
            foreach (string o in new[] { "coal", "iron", "gold", "silver" })
            {
                string p = "pb_" + o + "_mine";
                // PB's iron, gold and silver mines reuse the coal mine's spent face as their depleted child.
                t[p] = new Dictionary<MarkState, string> { [MarkState.Full] = p + "_full", [MarkState.Depleted] = "pb_coal_mine_depleted" };
            }
            return t;
        }

        /// <summary>The child to show for a family in a state, and whether the family has that state at all.</summary>
        public static bool ChildFor(string prefab, MarkState s, out string child)
        {
            child = null;
            return prefab != null && States.TryGetValue(prefab, out var m) && m.TryGetValue(s, out child);
        }

        // ------------------------------------------------------------------ the saved ledger (land_marks)

        public const float CellMetres = 256f;
        public const int MaxMarks = 400;

        /// <summary>How long a mark of a kind is kept (days); a kind not listed is kept a year.</summary>
        public static double KeepDays(string kind) => kind == "raid" ? Year : Year;

        /// <summary>The ledger's cell of a point (256 m squares, the streaming's own grain).</summary>
        public static long Cell(float x, float y) => ((long)Math.Floor(x / CellMetres) << 32) ^ (uint)(int)Math.Floor(y / CellMetres);

        /// <summary>The save: "@v1;e&lt;epoch days&gt;;kind,key,x,y,hours,value;...". The epoch is the campaign day the layer began
        /// (the mines' and spoil heaps' count runs from it).</summary>
        public static string Write(double epochDays, IEnumerable<LandMark> marks)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("@v1;e");
            sb.Append(epochDays.ToString("R", inv)).Append(';');
            foreach (LandMark m in marks)
                sb.Append(Clean(m.Kind)).Append(',').Append(Clean(m.Key)).Append(',').Append(m.X.ToString("R", inv)).Append(',')
                  .Append(m.Y.ToString("R", inv)).Append(',').Append(m.Hours.ToString("R", inv)).Append(',').Append(m.Value.ToString("R", inv)).Append(';');
            return sb.ToString();
        }

        private static string Clean(string s) => (s ?? "").Replace(";", "").Replace(",", "").Replace("@", "");

        /// <summary>The marks of a saved string and its epoch (-1: none saved); bad rows are skipped, never thrown on.</summary>
        public static List<LandMark> Parse(string saved, out double epochDays)
        {
            epochDays = -1;
            var list = new List<LandMark>();
            if (string.IsNullOrEmpty(saved)) return list;
            var inv = CultureInfo.InvariantCulture;
            foreach (string part in saved.Split(';'))
            {
                if (part.Length == 0 || part[0] == '@') continue;
                if (part[0] == 'e' && part.IndexOf(',') < 0)
                {
                    if (double.TryParse(part.Substring(1), NumberStyles.Float, inv, out double e) && !double.IsNaN(e)) epochDays = e;
                    continue;
                }
                string[] f = part.Split(',');
                if (f.Length != 6 || f[0].Length == 0 || f[1].Length == 0) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, inv, out float x) || !float.TryParse(f[3], NumberStyles.Float, inv, out float y) ||
                    !double.TryParse(f[4], NumberStyles.Float, inv, out double h) || !float.TryParse(f[5], NumberStyles.Float, inv, out float v)) continue;
                if (float.IsNaN(x) || float.IsNaN(y) || double.IsNaN(h) || float.IsNaN(v)) continue;
                list.Add(new LandMark { Kind = f[0], Key = f[1], X = x, Y = y, Hours = h, Value = v });
            }
            return list;
        }

        /// <summary>The ledger kept: expired marks dropped, one a kind and key (the newest wins), the oldest past MaxMarks.</summary>
        public static List<LandMark> Trim(IEnumerable<LandMark> marks, double nowHours)
        {
            var byKey = new Dictionary<string, LandMark>(StringComparer.Ordinal);
            foreach (LandMark m in marks)
            {
                if (m == null || nowHours - m.Hours >= KeepDays(m.Kind) * 24.0) continue;
                string k = m.Kind + "|" + m.Key;
                if (!byKey.TryGetValue(k, out LandMark had) || had.Hours < m.Hours) byKey[k] = m;
            }
            var list = new List<LandMark>(byKey.Values);
            list.Sort((a, b) => b.Hours.CompareTo(a.Hours));
            if (list.Count > MaxMarks) list.RemoveRange(MaxMarks, list.Count - MaxMarks);
            list.Reverse();
            return list;
        }

        // ------------------------------------------------------------------ helpers

        public static int Mod(int d) => ((d % Year) + Year) % Year;

        /// <summary>A stable 0-1 draw from a key: FNV (WoodChopRules.Hash) with a final mix, since FNV alone leaves keys that differ
        /// only in their last characters close together.</summary>
        public static double Hash01(string key) => Mix(WoodChopRules.Hash(key ?? "")) / (double)uint.MaxValue;

        public static uint Mix(uint h)
        {
            h ^= h >> 16; h *= 0x85ebca6bu; h ^= h >> 13; h *= 0xc2b2ae35u; h ^= h >> 16;
            return h;
        }
    }

    /// <summary>The ledger indexed by cell, rebuilt whenever the ledger changes (an immutable snapshot, as FelledSet).</summary>
    public sealed class LandMarkIndex
    {
        private readonly Dictionary<long, List<LandMark>> _cells = new Dictionary<long, List<LandMark>>();
        private readonly Dictionary<string, LandMark> _byKey = new Dictionary<string, LandMark>(StringComparer.Ordinal);
        private static readonly List<LandMark> None = new List<LandMark>();
        public static readonly LandMarkIndex Empty = new LandMarkIndex(new List<LandMark>());

        public LandMarkIndex(IEnumerable<LandMark> marks)
        {
            foreach (LandMark m in marks)
            {
                long c = LandMarksRules.Cell(m.X, m.Y);
                if (!_cells.TryGetValue(c, out var l)) _cells[c] = l = new List<LandMark>();
                l.Add(m);
                _byKey[m.Kind + "|" + m.Key] = m;
            }
        }

        public IReadOnlyList<LandMark> InCell(float x, float y) => _cells.TryGetValue(LandMarksRules.Cell(x, y), out var l) ? l : None;
        public LandMark Of(string kind, string key) => _byKey.TryGetValue(kind + "|" + key, out LandMark m) ? m : null;
        public int Count => _byKey.Count;
    }
}
