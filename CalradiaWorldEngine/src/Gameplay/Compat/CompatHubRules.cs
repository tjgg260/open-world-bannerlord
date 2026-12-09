using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>The master compat patch's rules (switch compat_hub; tools/design/MASTER_COMPAT.md): the master manifest
    /// (ModuleData/compat_manifest.tsv, generated from tools/design/MOD_AUDIT.md) read, matched against the modules the game loaded, and
    /// one line per mod written to compat_report.txt: which of our bridges and integration submods serve it, and what needs the player's
    /// attention (a mod the audit says to leave off, a version too old for 1.5.7, our world not loaded last). No game types: xUnit
    /// CompatHubRulesTests.</summary>
    public static class CompatHubRules
    {
        public sealed class Row
        {
            public string Id = "", Name = "", Verdict = "", System = "", Submod = "", MinVersion = "", Note = "";
            public int Batch, Order;
            public string[] Bridges = new string[0];
        }

        public sealed class Manifest
        {
            public readonly List<Row> Rows = new List<Row>();
            public readonly List<string> Problems = new List<string>();
            internal readonly Dictionary<string, Row> ById = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string, Row> ByName = new Dictionary<string, Row>(StringComparer.Ordinal);

            public Row Find(string id, string name)
            {
                if (!string.IsNullOrEmpty(id) && ById.TryGetValue(id, out Row r)) return r;
                string key = NameKey(name);
                return key.Length > 0 && ByName.TryGetValue(key, out r) ? r : null;
            }
        }

        public static readonly string[] Verdicts = { "in", "in-unread", "needs-port", "alternative", "skip", "turn-off", "game", "ours" };
        public static readonly string[] KnownBridges =
            { "data", "menus_as_talk", "popups_as_talk", "mod_parties", "mod_places", "notices", "battle_gate", "model_reattach", "map_only" };
        public static readonly string[] KnownSubmods =
            { "sas", "diplomacy", "bellum", "fourberie", "living_economy", "customspawns", "aii", "retinues", "feastmod", "tournaments" };

        /// <summary>A mod name reduced for matching: lower case, letters and digits only, without a bracketed part or a trailing version.</summary>
        public static string NameKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length);
            int depth = 0;
            foreach (char c in name)
            {
                if (c == '(') { depth++; continue; }
                if (c == ')') { if (depth > 0) depth--; continue; }
                if (depth > 0) continue;
                sb.Append(c);
            }
            string s = sb.ToString().Trim();
            int end = s.Length;
            while (end > 0 && (char.IsDigit(s[end - 1]) || s[end - 1] == '.')) end--;
            s = s.Substring(0, end);
            sb.Clear();
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        public static Manifest Parse(string text)
        {
            var m = new Manifest();
            if (text == null) { m.Problems.Add("no manifest"); return m; }
            string[] lines = text.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i];
                if (ln.Length == 0 || ln[0] == '#') continue;
                string[] c = ln.Split('\t');
                if (c.Length < 10) { m.Problems.Add($"line {i + 1}: {c.Length} columns, 10 wanted"); continue; }
                var r = new Row
                {
                    Id = c[0].Trim(), Name = c[1].Trim(), Verdict = c[4].Trim(), System = c[5].Trim(), Submod = c[7].Trim(),
                    MinVersion = c[8].Trim(), Note = c[9].Trim(),
                };
                int.TryParse(c[2], out r.Batch);
                int.TryParse(c[3], out r.Order);
                r.Bridges = c[6].Trim().Length == 0 ? new string[0] : c[6].Trim().Split(',');
                if (Array.IndexOf(Verdicts, r.Verdict) < 0) m.Problems.Add($"line {i + 1}: verdict '{r.Verdict}'");
                foreach (string b in r.Bridges) if (Array.IndexOf(KnownBridges, b) < 0) m.Problems.Add($"line {i + 1}: bridge '{b}'");
                if (r.Submod.Length > 0 && Array.IndexOf(KnownSubmods, r.Submod) < 0) m.Problems.Add($"line {i + 1}: submod '{r.Submod}'");
                if (r.Id.Length == 0 && r.Name.Length == 0) { m.Problems.Add($"line {i + 1}: no id and no name"); continue; }
                if (r.Id.Length > 0)
                {
                    if (m.ById.ContainsKey(r.Id)) m.Problems.Add($"line {i + 1}: id '{r.Id}' twice");
                    else m.ById[r.Id] = r;
                }
                string key = NameKey(r.Name);
                if (key.Length > 0 && !m.ByName.ContainsKey(key)) m.ByName[key] = r;
                m.Rows.Add(r);
            }
            return m;
        }

        /// <summary>True when version a is at least b. Versions like "v1.5.7.2", "e1.4.5" or "1.5": the numbers compared in turn; a
        /// version that can't be read counts as new enough (we warn only on what we can prove).</summary>
        public static bool AtLeast(string a, string b)
        {
            int[] x = Numbers(a), y = Numbers(b);
            if (x.Length == 0 || y.Length == 0) return true;
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
                if (p != q) return p > q;
            }
            return true;
        }

        private static int[] Numbers(string v)
        {
            if (string.IsNullOrEmpty(v)) return new int[0];
            int s = 0;
            while (s < v.Length && !char.IsDigit(v[s])) s++;
            var list = new List<int>();
            foreach (string part in v.Substring(s).Split('.'))
            {
                int n = 0, k = 0;
                while (k < part.Length && char.IsDigit(part[k])) { n = n * 10 + (part[k] - '0'); k++; }
                if (k == 0) break;
                list.Add(n);
                if (k < part.Length) break;
            }
            return list.ToArray();
        }

        public enum Level { Ok, Info, Attention }

        public sealed class Line
        {
            public Level Level;
            public string Id, Text;
            public override string ToString() => (Level == Level.Attention ? "ATTENTION " : Level == Level.Info ? "info      " : "ok        ") + Text;
        }

        public sealed class Loaded
        {
            public string Id, Name, Version;
            public Loaded(string id, string name, string version) { Id = id; Name = name; Version = version; }
        }

        /// <summary>One line per loaded module, in load order, then the order check. submodActive says, for an integration submod's
        /// name, whether its bridge found the mod's types and is on (null: not asked).</summary>
        public static List<Line> Report(Manifest m, IList<Loaded> loaded, Func<string, bool?> submodActive, string ownId = "CalradiaWorldEngine")
        {
            var lines = new List<Line>();
            int ownAt = -1;
            for (int i = 0; i < loaded.Count; i++)
            {
                Loaded l = loaded[i];
                if (string.Equals(l.Id, ownId, StringComparison.OrdinalIgnoreCase)) { ownAt = i; continue; }
                Row r = m.Find(l.Id, l.Name);
                string who = string.IsNullOrEmpty(l.Name) || l.Name == l.Id ? l.Id : $"{l.Name} [{l.Id}]";
                if (!string.IsNullOrEmpty(l.Version)) who += " " + l.Version;
                if (r == null)
                {
                    lines.Add(new Line { Level = Level.Info, Id = l.Id, Text = $"{who}: not in the audit; served by the generic bridges (popups and notices as talk, its quests placed in the world, its parties walking)" });
                    continue;
                }
                switch (r.Verdict)
                {
                    case "game":
                        lines.Add(new Line { Level = Level.Ok, Id = l.Id, Text = $"{who}: the game" });
                        continue;
                    case "alternative":
                    case "skip":
                    case "turn-off":
                        lines.Add(new Line { Level = Level.Attention, Id = l.Id, Text = $"{who}: the audit says leave it off ({r.Verdict}): {r.Note}" });
                        continue;
                }
                if (r.MinVersion.Length > 0 && !string.IsNullOrEmpty(l.Version) && !AtLeast(l.Version, r.MinVersion))
                {
                    lines.Add(new Line { Level = Level.Attention, Id = l.Id, Text = $"{who}: older than {r.MinVersion}, the least that works on 1.5.7: update it or leave it off" });
                    continue;
                }
                var sb = new StringBuilder(who).Append(": batch ").Append(r.Batch);
                if (r.Bridges.Length > 0) sb.Append("; bridges ").Append(string.Join(", ", r.Bridges));
                Level level = Level.Ok;
                if (r.Submod.Length > 0)
                {
                    bool? on = submodActive?.Invoke(r.Submod);
                    sb.Append("; our submod ").Append(r.Submod).Append(on == true ? " on" : on == false ? " NOT on (its types not found, or switched off)" : "");
                    if (on == false) level = Level.Attention;
                }
                if (Array.IndexOf(r.Bridges, "map_only") >= 0) { sb.Append("; map only: it shows nothing in the world"); if (level == Level.Ok) level = Level.Info; }
                lines.Add(new Line { Level = level, Id = l.Id, Text = sb.ToString() });
            }
            if (ownAt >= 0 && ownAt < loaded.Count - 1)
            {
                var after = new List<string>();
                for (int i = ownAt + 1; i < loaded.Count; i++) after.Add(loaded[i].Id);
                lines.Add(new Line { Level = Level.Attention, Id = ownId, Text = $"load order: our world should load last; after it: {string.Join(", ", after)}" });
            }
            return lines;
        }

        public static int Count(List<Line> lines, Level level)
        {
            int n = 0;
            foreach (Line l in lines) if (l.Level == level) n++;
            return n;
        }
    }
}
