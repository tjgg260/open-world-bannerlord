using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// Key-map rules with no game types (tools/tests: KeyRulesTests). HOTFIX row 12: our quicksave sat on F5, which is also native's
    /// order key 5 (MissionOrderHotkeyCategory/SelectOrder5), so giving that order while travelling saved the game. The census the
    /// play:things_keys word prints (every key table of the game -- native, War Sails, ours -- plus the keys our code polls itself)
    /// is read here into users by key, so a chosen key can be checked against it offline.
    /// </summary>
    public static class KeyRules
    {
        /// <summary>quicksave_key's "native": the campaign map's own QuickSave binding (0.1.2's F5).</summary>
        public static bool IsNative(string value) => string.Equals(value?.Trim(), "native", StringComparison.OrdinalIgnoreCase);

        /// <summary>The census lines of play:things_keys: "  &lt;Key&gt;: user, user" and "  free of every table and of ours: K K K".
        /// Returns the users by key name (case-insensitive); <paramref name="free"/> gets the free list.</summary>
        public static Dictionary<string, List<string>> ParseCensus(IEnumerable<string> lines, out HashSet<string> free)
        {
            var users = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            free = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string FreeHead = "free of every table and of ours:";
            foreach (string raw in lines)
            {
                string line = raw?.Trim() ?? "";
                if (line.Length == 0) continue;
                if (line.StartsWith(FreeHead, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string k in line.Substring(FreeHead.Length).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) free.Add(k);
                    continue;
                }
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line.Substring(0, colon).Trim();
                if (key.IndexOf(' ') >= 0) continue;   // ("key tables: 25 categories ..." and other sentences)
                if (!users.TryGetValue(key, out List<string> l)) users[key] = l = new List<string>();
                foreach (string u in line.Substring(colon + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string who = u.Trim();
                    if (who.Length > 0 && !l.Contains(who)) l.Add(who);
                }
            }
            return users;
        }

        /// <summary>The users of <paramref name="key"/> other than <paramref name="self"/> (its own binding): empty = no clash.</summary>
        public static List<string> Clashes(string key, IDictionary<string, List<string>> users, string self = null)
        {
            var other = new List<string>();
            if (key == null || users == null || !users.TryGetValue(key.Trim(), out List<string> l)) return other;
            foreach (string u in l)
                if (self == null || !string.Equals(u, self, StringComparison.OrdinalIgnoreCase)) other.Add(u);
            return other;
        }
    }
}
