using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// SettingsLoadTime: the keys a test's "set:" cannot change, because they are read while the module loads (before the first
    /// application tick, where set: lands). The list is checked against the mod's source: every BattleSettings key read in code
    /// reached from the load roots must be classified, every listed key must really be read there, and a Fixed key must be read
    /// nowhere after load. The source is read as text (comments and strings blanked, methods matched by braces, calls followed
    /// by name), so a new load-time read can't slip in unlisted.
    /// </summary>
    public class SettingsLoadTimeTests
    {
        // ---- VoidReason ------------------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("water_field_surf_filter", "1", "0", true)]    // Fixed: either way
        [InlineData("water_field_surf_filter", "0", "1", true)]
        [InlineData("water_field_surf_filter", "1", "1", false)]   // the same value: nothing to say
        [InlineData("water_field_surf_filter", "1", " 1.0 ", false)]
        [InlineData("path_search_cap", "16384", "8192", true)]
        [InlineData("widen_search_fast", "1", "0", true)]          // OnLate: off can't
        [InlineData("widen_search_fast", "0", "1", false)]         //   on is applied late
        [InlineData("widen_search_fast", "1", "2", false)]         //   another level: read per call
        [InlineData("WATER_FIELD_QUERY", "1", "0", true)]          // keys are not case-sensitive
        [InlineData("manual_save", "0", "1", true)]                // OffPerCall: on can't
        [InlineData("manual_save", "1", "0", false)]               //   off is read per call
        [InlineData("charge_line_fast", "1", "0", false)]          // set: works (SetWorksAtRunTime)
        [InlineData("battle_size", "2000", "6000", false)]         // read per call
        [InlineData("not_a_key", "1", "0", false)]
        [InlineData("crash_probe", null, "1", true)]               // unset at load, asked on
        public void VoidReason_says_VOID_only_when_set_cannot_change_the_key(string key, string loaded, string asked, bool isVoid)
        {
            string r = SettingsLoadTime.VoidReason(key, loaded, asked);
            Assert.Equal(isVoid, r != null);
            if (r != null)
            {
                Assert.StartsWith($"VOID: {key} is applied at load; set: cannot change it (loaded {loaded ?? "(unset)"}, asked {asked}", r);
            }
        }

        /// <summary>Each kind, both ways: TestPrepared (patched at load in every test run, read per call) is never VOID.</summary>
        [Theory]
        [InlineData(nameof(SettingsLoadTime.Kind.Fixed), "1", "0", true)]
        [InlineData(nameof(SettingsLoadTime.Kind.Fixed), "0", "1", true)]
        [InlineData(nameof(SettingsLoadTime.Kind.OnLate), "1", "0", true)]
        [InlineData(nameof(SettingsLoadTime.Kind.OnLate), "0", "1", false)]
        [InlineData(nameof(SettingsLoadTime.Kind.OffPerCall), "1", "0", false)]
        [InlineData(nameof(SettingsLoadTime.Kind.OffPerCall), "0", "1", true)]
        [InlineData(nameof(SettingsLoadTime.Kind.TestPrepared), "1", "0", false)]
        [InlineData(nameof(SettingsLoadTime.Kind.TestPrepared), "0", "1", false)]
        [InlineData(nameof(SettingsLoadTime.Kind.TestPrepared), "0", "2", false)]
        [InlineData(nameof(SettingsLoadTime.Kind.Fixed), "1", "1.0", false)]   // the same value: never VOID
        public void Each_kind_both_ways(string kind, string loaded, string asked, bool isVoid)
        {
            Assert.Equal(isVoid, SettingsLoadTime.IsVoid((SettingsLoadTime.Kind)Enum.Parse(typeof(SettingsLoadTime.Kind), kind), loaded, asked));
        }

        // ---- the list against the source -------------------------------------------------------------------------------------

        /// <summary>Reads after load that only report (a log line, a test's record, the readiness list): allowed for a Fixed key.</summary>
        private static readonly Dictionary<string, string[]> ReportOnly = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["water_field_counters"] = new[] { "WaterFieldQuery.OnRemoveBehavior" },   // the caves' hit counts logged at mission end
            ["worker_marshal"] = new[] { "WorldLog.Close" },                            // its stats in the world's last log line
            ["combat_directions_exact"] = new[] { "CombatMechanics.DirectionsHit" },    // the block-rule agreement tally (debug count)
            ["phase4_fixes"] = new[] { "Household.AddDialogs" },                        // two dialogue lines' conditions; the layer is fixed
            ["pad_keys"] = new[] { "CampRest.AfterStart" },                             // a hint line naming the pad keys; the keys are registered at load
            ["quicksave_key"] = new[] { "QuickSaveKey.KeyName", "QuickSaveKey.AfterStart" },   // the key's name for messages; whether it is native's own key (the same answer as at load; the key itself is registered at load)
        };

        private static readonly Regex ReportFiles = new Regex(@"(^|/)(AutoTest[^/]*\.cs|WorldReady\.cs|DayNightTest\.cs|Gameplay/Tests/.*|Gameplay/Combat/AutoTestDirections\.cs)$");

        [Fact]
        public void Every_key_read_at_load_is_classified()
        {
            Scan s = Scan.Get();
            var missing = s.LoadReads.Keys
                .Where(k => !SettingsLoadTime.List.ContainsKey(k) && !SettingsLoadTime.SetWorksAtRunTime.ContainsKey(k))
                .Select(k => $"{k} (read at load in {string.Join(", ", s.LoadReads[k].Take(3))})").ToList();
            Assert.True(missing.Count == 0,
                "keys read while the module loads, not in SettingsLoadTime.List or SetWorksAtRunTime -- a set: of them may silently do " +
                "nothing; classify each:\n" + string.Join("\n", missing));
        }

        [Fact]
        public void Every_classified_key_is_really_read_at_load()
        {
            Scan s = Scan.Get();
            var stale = SettingsLoadTime.List.Keys.Concat(SettingsLoadTime.SetWorksAtRunTime.Keys).Where(k => !s.LoadReads.ContainsKey(k)).ToList();
            Assert.True(stale.Count == 0, "listed but not read in code reached at load (moved? remove or fix the entry): " + string.Join(", ", stale));
        }

        [Fact]
        public void Fixed_keys_are_read_nowhere_after_load()
        {
            Scan s = Scan.Get();
            var bad = new List<string>();
            foreach (KeyValuePair<string, SettingsLoadTime.Entry> kv in SettingsLoadTime.List.Where(e => e.Value.Kind == SettingsLoadTime.Kind.Fixed))
            {
                if (!s.LaterReads.TryGetValue(kv.Key, out List<(string File, string Method)> later)) continue;
                ReportOnly.TryGetValue(kv.Key, out string[] allowed);
                foreach ((string file, string method) in later)
                {
                    if (ReportFiles.IsMatch(file) || (allowed != null && allowed.Contains(method))) continue;
                    bad.Add($"{kv.Key}: read in {file}:{method}");
                }
            }
            Assert.True(bad.Count == 0, "a Fixed key read after load: if that read changes behaviour, set: works at least one way -- " +
                                        "make it OnLate / OffPerCall / SetWorksAtRunTime, or list the read as report-only:\n" + string.Join("\n", bad));
        }

        [Fact]
        public void Listed_keys_are_settings_of_the_shipping_profile()
        {
            var profile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in BattleSettings.ProfileText().Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (!line.StartsWith("#") && eq > 0) profile.Add(line.Substring(0, eq).Trim());
            }
            var keys = SettingsLoadTime.List.Keys.Concat(SettingsLoadTime.SetWorksAtRunTime.Keys).ToList();
            Assert.Empty(keys.Where(k => !profile.Contains(k)));
            Assert.Empty(SettingsLoadTime.List.Keys.Where(SettingsLoadTime.SetWorksAtRunTime.ContainsKey));
        }

        [Fact]
        public void The_scan_reaches_the_load_roots()
        {
            Scan s = Scan.Get();
            Assert.Contains("NativePatcher.ApplyConfigured", s.Reached);
            Assert.Contains("GameplayHost.ApplyPatches", s.Reached);
            Assert.Contains("WaterFieldPatch.Apply", s.Reached);
            Assert.True(s.Reached.Count > 100, $"{s.Reached.Count} methods reached");
            Assert.True(s.Properties > 500, $"{s.Properties} settings properties found in BattleSettings.cs");
        }

        // ---- the source scan -------------------------------------------------------------------------------------------------

        private sealed class Scan
        {
            private static Scan _one;
            private static readonly object Gate = new object();
            public static Scan Get() { lock (Gate) return _one ?? (_one = new Scan()); }

            /// <summary>Where the module starts: everything these call runs before the first application tick.</summary>
            private static readonly string[] Roots = { "SubModule.OnSubModuleLoad", "SubModule.OnBeforeInitialModuleScreenSetAsRoot" };

            public readonly Dictionary<string, List<string>> LoadReads = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, List<(string, string)>> LaterReads = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Reached = new HashSet<string>();
            public readonly int Properties;

            private Scan()
            {
                string src = FindSrc();
                // BattleSettings' properties and the keys each reads
                var props = new Dictionary<string, string[]>();
                foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(src, "BattleSettings.cs")),
                             @"public static [\w<>\[\],. ]+? (\w+)\s*=>\s*(.*?);\s*$", RegexOptions.Multiline))
                {
                    string[] keys = Regex.Matches(m.Groups[2].Value, @"(?:Int|Float|Str|Raw|Double|Bool)\(""([a-z0-9_]+)""")
                        .Cast<Match>().Select(k => k.Groups[1].Value).Distinct().ToArray();
                    if (keys.Length > 0) props[m.Groups[1].Value] = keys;
                }
                Properties = props.Count;

                // every method body: "Class.Method" -> [(file, body)]
                var bodies = new Dictionary<string, List<(string File, string Body)>>();
                foreach (string path in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
                {
                    string rel = path.Substring(src.Length + 1).Replace('\\', '/');
                    foreach ((string name, string body) in Methods(Strip(File.ReadAllText(path))))
                    {
                        if (!bodies.TryGetValue(name, out var list)) bodies[name] = list = new List<(string, string)>();
                        list.Add((rel, body));
                    }
                }

                // follow calls from the roots: "Class.Method(" anywhere, "Method(" within the same class
                var call = new Regex(@"(?:\b(\w+)\s*\.\s*)?\b(\w+)\s*\(");
                var queue = new Stack<string>(Roots);
                while (queue.Count > 0)
                {
                    string k = queue.Pop();
                    if (!bodies.ContainsKey(k) || !Reached.Add(k)) continue;
                    string cls = k.Substring(0, k.IndexOf('.'));
                    foreach ((string _, string body) in bodies[k])
                        foreach (Match m in call.Matches(body))
                        {
                            string target = (m.Groups[1].Success ? m.Groups[1].Value : cls) + "." + m.Groups[2].Value;
                            if (bodies.ContainsKey(target)) queue.Push(target);
                        }
                }

                var read = new Regex(@"\bBattleSettings\.(\w+)");
                foreach (KeyValuePair<string, List<(string File, string Body)>> kv in bodies)
                    foreach ((string file, string body) in kv.Value)
                        foreach (Match m in read.Matches(body))
                        {
                            if (!props.TryGetValue(m.Groups[1].Value, out string[] keys) || file == "BattleSettings.cs") continue;
                            foreach (string key in keys)
                            {
                                if (Reached.Contains(kv.Key))
                                {
                                    if (!LoadReads.TryGetValue(key, out var l)) LoadReads[key] = l = new List<string>();
                                    l.Add($"{file}:{kv.Key}");
                                }
                                else
                                {
                                    if (!LaterReads.TryGetValue(key, out var l)) LaterReads[key] = l = new List<(string, string)>();
                                    l.Add((file, kv.Key));
                                }
                            }
                        }
            }

            private static string FindSrc()
            {
                for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                {
                    string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                    if (File.Exists(Path.Combine(src, "BattleSettings.cs"))) return src;
                }
                throw new DirectoryNotFoundException("CalradiaWorldEngine/src not found above " + AppContext.BaseDirectory);
            }

            /// <summary>The text with comments, strings and chars blanked (lengths and newlines kept).</summary>
            private static string Strip(string t)
            {
                var o = new StringBuilder(t.Length);
                int i = 0, n = t.Length;
                while (i < n)
                {
                    char c = t[i];
                    if (c == '/' && i + 1 < n && t[i + 1] == '/')
                    {
                        int j = t.IndexOf('\n', i); if (j < 0) j = n;
                        o.Append(' ', j - i); i = j;
                    }
                    else if (c == '/' && i + 1 < n && t[i + 1] == '*')
                    {
                        int j = t.IndexOf("*/", i + 2, StringComparison.Ordinal); j = j < 0 ? n : j + 2;
                        for (int k = i; k < j; k++) o.Append(t[k] == '\n' ? '\n' : ' ');
                        i = j;
                    }
                    else if (c == '"' || ((c == '@' || c == '$') && i + 1 < n && (t[i + 1] == '"' || ((t[i + 1] == '@' || t[i + 1] == '$') && i + 2 < n && t[i + 2] == '"'))))
                    {
                        int q = t.IndexOf('"', i);
                        bool verbatim = t.Substring(i, q - i).Contains('@');
                        int j = q + 1;
                        while (j < n)
                        {
                            if (verbatim) { if (t[j] == '"') { if (j + 1 < n && t[j + 1] == '"') { j += 2; continue; } break; } }
                            else if (t[j] == '\\') { j += 2; continue; }
                            else if (t[j] == '"') break;
                            j++;
                        }
                        for (int k = i; k <= j && k < n; k++) o.Append(k == q || k == j ? '"' : t[k] == '\n' ? '\n' : ' ');
                        i = j + 1;
                    }
                    else if (c == '\'')
                    {
                        int j = i + 1;
                        while (j < n && t[j] != '\'') j += t[j] == '\\' ? 2 : 1;
                        o.Append(' ', Math.Min(j + 1, n) - i); i = j + 1;
                    }
                    else { o.Append(c); i++; }
                }
                return o.ToString();
            }

            private static readonly Regex Header = new Regex(
                @"(?:(?:public|private|internal|protected|static|override|unsafe|virtual|sealed|extern|async|new)\s+)+[\w<>\[\],.? ]*?\b(\w+)\s*\([^;{}]*\)\s*(?:where[^{]*)?$");
            private static readonly Regex Ctor = new Regex(@"(?:static|public|private|internal)\s+(\w+)\s*\([^;{}]*\)\s*(?::\s*(?:base|this)\s*\([^{}]*\))?\s*$");
            private static readonly Regex Type = new Regex(@"\b(?:class|struct)\s+(\w+)");
            private static readonly Regex Arrow = new Regex(@"(?:static|override|public|private|internal)[^;{}=]*?\b(\w+)\s*\([^;{}]*\)\s*=>([^;]*);");

            /// <summary>"Class.Method" and body for each method that is not inside another method (lambdas stay in their method).</summary>
            private static IEnumerable<(string, string)> Methods(string t)
            {
                var stack = new List<(char Kind, string Name, int Start)>();
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i] == '{')
                    {
                        int from = Math.Max(0, i - 400);
                        string head = t.Substring(from, i - from);
                        int cut = Math.Max(head.LastIndexOf(';'), Math.Max(head.LastIndexOf('}'), head.LastIndexOf('{')));
                        head = Regex.Replace(head.Substring(cut + 1), @"\s+", " ").Trim();
                        Match ty = Type.Match(head), mh;
                        if (ty.Success && !head.EndsWith(")")) stack.Add(('c', ty.Groups[1].Value, i));
                        else if (!Regex.IsMatch(head, @"\b(namespace|enum|interface)\b") && ((mh = Header.Match(head)).Success || (mh = Ctor.Match(head)).Success))
                            stack.Add(('m', mh.Groups[1].Value, i));
                        else stack.Add(('b', null, i));
                    }
                    else if (t[i] == '}' && stack.Count > 0)
                    {
                        (char kind, string name, int start) = stack[stack.Count - 1];
                        stack.RemoveAt(stack.Count - 1);
                        if (kind == 'm' && !stack.Any(s => s.Kind == 'm'))
                        {
                            string cls = stack.LastOrDefault(s => s.Kind == 'c').Name ?? "?";
                            yield return (cls + "." + name, t.Substring(start, i - start));
                        }
                    }
                }
                foreach (Match m in Arrow.Matches(t))
                {
                    string cls = Type.Matches(t.Substring(0, m.Index)).Cast<Match>().Select(x => x.Groups[1].Value).LastOrDefault() ?? "?";
                    yield return (cls + "." + m.Groups[1].Value, m.Groups[2].Value);
                }
            }
        }
    }
}
