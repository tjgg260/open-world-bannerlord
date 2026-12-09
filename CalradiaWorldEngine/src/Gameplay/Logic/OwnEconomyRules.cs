using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-156 own_economy (owner R-134; LAND_MODEL L3 hooks), game-free (tests: OwnEconomyRulesTests). The settlement ledger's
    /// hooks.tsv says what each of our standalone buildings does for its root settlement in native terms: a mill adds to its
    /// village's grain and hearths, an inn to its town's prosperity, tax and volunteers, an abbey to its town's loyalty and
    /// its grange's wool or olives. Each hook is one named line in the native model's explanation (the tooltip), added with
    /// ExplainedNumber.Add / AddFactor only, so another mod's postfix on the same model (AI Influence) stacks with it.
    /// Hooks of a building the built world does not stand (buildings.stood 0) are left out; a hook that requires
    /// "not_raided" is off while its root is raided, looted or besieged.
    /// </summary>
    public static class OwnEconomyRules
    {
        public sealed class Hook
        {
            public string Id, Bid, Model, Target, Label, Requires, Item;
            public float Amount;      // +8% -> 0.08 (Factor true); +0.4 -> 0.4
            public bool Factor;
        }

        /// <summary>The models own_economy patches (hooks.tsv `model`).</summary>
        public const string VillageProduction = "VillageProduction", Hearth = "Hearth", Prosperity = "Prosperity",
                            TownTax = "TownTax", Loyalty = "Loyalty", Volunteer = "Volunteer";

        /// <summary>"+8%" -> (0.08, factor); "+0.4" -> (0.4, flat); "-2" -> (-2, flat). False on anything else.</summary>
        public static bool ParseEffect(string effect, out float amount, out bool factor)
        {
            amount = 0f;
            factor = false;
            if (string.IsNullOrWhiteSpace(effect)) return false;
            string s = effect.Trim();
            if (s.EndsWith("%", StringComparison.Ordinal)) { factor = true; s = s.Substring(0, s.Length - 1); }
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v) || float.IsInfinity(v)) return false;
            amount = factor ? v / 100f : v;
            return true;
        }

        /// <summary>hooks.tsv read by column name ('#' lines skipped); rows whose bid is not stood, or whose effect does not
        /// parse, are left out. stood: null keeps every row.</summary>
        public static List<Hook> Parse(IEnumerable<string> lines, ISet<string> stood)
        {
            var hooks = new List<Hook>();
            if (lines == null) return hooks;
            string[] head = null;
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (head == null) { head = f; continue; }
                string Col(string name) { int i = Array.IndexOf(head, name); return i >= 0 && i < f.Length ? f[i] : ""; }
                string bid = Col("bid");
                if (bid.Length == 0 || (stood != null && !stood.Contains(bid))) continue;
                if (!ParseEffect(Col("effect"), out float amount, out bool factor)) continue;
                hooks.Add(new Hook
                {
                    Id = Col("hook_id"), Bid = bid, Model = Col("model"), Target = Col("target"), Label = Col("label"),
                    Requires = Col("requires"), Item = Col("item"), Amount = amount, Factor = factor,
                });
            }
            return hooks;
        }

        /// <summary>buildings.tsv: the bids the world stands (stood 1, or no stood column).</summary>
        public static HashSet<string> Stood(IEnumerable<string> lines)
        {
            var stood = new HashSet<string>(StringComparer.Ordinal);
            if (lines == null) return stood;
            string[] head = null;
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (head == null) { head = f; continue; }
                int b = Array.IndexOf(head, "bid"), s = Array.IndexOf(head, "stood");
                if (b < 0 || b >= f.Length) continue;
                if (s < 0 || s >= f.Length || f[s] != "0") stood.Add(f[b]);
            }
            return stood;
        }

        /// <summary>The hooks by (model, target settlement id), built once.</summary>
        public static Dictionary<string, List<Hook>> Index(List<Hook> hooks)
        {
            var by = new Dictionary<string, List<Hook>>(StringComparer.Ordinal);
            foreach (Hook h in hooks)
            {
                string key = Key(h.Model, h.Target);
                if (!by.TryGetValue(key, out List<Hook> l)) by[key] = l = new List<Hook>();
                l.Add(h);
            }
            return by;
        }

        public static string Key(string model, string target) => model + "|" + target;

        /// <summary>A production item belongs to a hook's family: the item's id is the family (grain, wool, olives, grape),
        /// "olive" and "olives" alike; an empty family matches no item.</summary>
        public static bool ItemMatches(string family, string itemId)
        {
            if (string.IsNullOrEmpty(family) || string.IsNullOrEmpty(itemId)) return false;
            string a = family.TrimEnd('s'), b = itemId.TrimEnd('s');
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether a hook acts now: "not_raided" is off while the root is raided, looted or besieged.</summary>
        public static bool Acts(Hook h, bool rootRaidedOrBesieged) =>
            h != null && !(rootRaidedOrBesieged && h.Requires == "not_raided");
    }
}
