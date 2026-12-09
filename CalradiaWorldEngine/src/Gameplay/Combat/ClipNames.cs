using System;
using System.Collections.Generic;
using System.IO;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// The names of our combat clips, from ModuleData/cwe_combat_clips.txt ("key=value", '#' comments), so the clips the
    /// editor import produces (blocked on the Modding Kit version, 2026-10-25) drop in under whatever names they get,
    /// without a code change:
    /// <list type="bullet">
    /// <item><c>swing_pattern</c>: the 360-degree sector clips (COMBAT.md 9.4), with {stage} (ready / release / blocked),
    /// {anchor} (045, 135, 225, 315), {half} (a / b), {cls} (1h / 2h / staff / fist) and {mount} ("_horseback" mounted,
    /// else empty);</item>
    /// <item><c>swing.{anchor}{half}.{cls}.{stage}</c> (and <c>....horseback</c>): one clip named outright, over the
    /// pattern;</item>
    /// <item><c>shield_punch</c>, <c>dodge_right</c>, <c>dodge_left</c>, <c>limp_walk</c>, <c>limp_set</c>,
    /// <c>limp_set_female</c>: CombatAnims' clips and movement sets.</item>
    /// </list>
    /// A name the agent's action set has no clip for is skipped where it's used (native's clip plays), as before.
    /// </summary>
    public static class ClipNames
    {
        public const string File = "cwe_combat_clips.txt";
        public const string DefaultSwingPattern = "act_{stage}_swing_{anchor}{half}_{cls}{mount}";
        private static Dictionary<string, string> _names;

        public static string Get(string key, string fallback)
        {
            Load();
            return _names.TryGetValue(key, out string v) && v.Length > 0 ? v : fallback;
        }

        /// <summary>The sector clip's name for this stage, anchor, half, weapon class and mount.</summary>
        public static string Swing(string stage, int anchor, char half, string cls, bool mounted)
        {
            Load();
            string key = $"swing.{anchor:000}{half}.{cls}.{stage}{(mounted ? ".horseback" : "")}";
            if (_names.TryGetValue(key, out string named) && named.Length > 0) return named;
            return Get("swing_pattern", DefaultSwingPattern)
                .Replace("{stage}", stage).Replace("{anchor}", anchor.ToString("000")).Replace("{half}", half.ToString())
                .Replace("{cls}", cls).Replace("{mount}", mounted ? "_horseback" : "");
        }

        /// <summary>Reads the file again (tests, or after the import's names change).</summary>
        public static void Reload() => _names = null;

        private static void Load()
        {
            if (_names != null) return;
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(ModulePaths.Own, "ModuleData", File);
                if (System.IO.File.Exists(path))
                {
                    foreach (string line in System.IO.File.ReadAllLines(path))
                    {
                        string l = line.Trim();
                        int eq = l.IndexOf('=');
                        if (l.Length == 0 || l.StartsWith("#") || eq <= 0) continue;
                        names[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
                    }
                    Log.Info($"combat: clip names from {File} ({names.Count})");
                }
            }
            catch (Exception e) { Log.Info($"combat: reading {File} failed: {e.Message}"); }
            _names = names;
        }
    }
}
