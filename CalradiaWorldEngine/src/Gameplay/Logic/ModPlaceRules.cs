using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// mod_places (MOD_COMPAT_PLAN workstream 4; tools/design/MOD_PLACES.md): the rules for putting a happening some mod made
    /// somewhere real. Game-free, so xUnit-tested (ModPlaceRulesTests). A quest or event a mod starts names a settlement, a hero or
    /// a party; here is how to tell a mod's quest from a native one, which of the named places the news belongs at, what is said,
    /// how often, and what the minimap's marker is. Nothing here is per mod: a native QuestBase's giver, tracked objects and
    /// typed fields are all it reads.
    /// </summary>
    public static class ModPlaceRules
    {
        // ---------------- whose is it ----------------

        /// <summary>Assembly names (prefixes) whose quests are native or ours: the base game, its DLCs, the story, our own.</summary>
        private static readonly string[] NativePrefixes =
        {
            "TaleWorlds.", "SandBox", "StoryMode", "NavalDLC", "Helpers", "CalradiaWorldEngine", "System", "mscorlib", "Assembly-CSharp",
        };

        /// <summary>Is a quest or event from this assembly a mod's (neither the game's nor ours)?</summary>
        public static bool IsModAssembly(string assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName)) return false;
            foreach (string p in NativePrefixes)
                if (assemblyName.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>The mod's name as a person says it: the assembly name, version tails off ("Bannerlord.Diplomacy.1.5.7" is
        /// "Diplomacy"; "WeeklyQuests" stays).</summary>
        public static string ModName(string assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName)) return "a mod";
            string s = assemblyName.Trim();
            if (s.StartsWith("Bannerlord.", StringComparison.OrdinalIgnoreCase)) s = s.Substring("Bannerlord.".Length);
            // drop a trailing version ("1.5.7", "v1.4.8")
            string[] parts = s.Split('.');
            int end = parts.Length;
            while (end > 1 && IsVersionPart(parts[end - 1])) end--;
            return string.Join(".", parts, 0, end);
        }

        private static bool IsVersionPart(string p)
        {
            if (p.Length == 0) return false;
            int i = (p[0] == 'v' || p[0] == 'V') ? 1 : 0;
            if (i >= p.Length) return false;
            for (; i < p.Length; i++) if (p[i] < '0' || p[i] > '9') return false;
            return true;
        }

        // ---------------- the places a happening names ----------------

        public enum Kind { Settlement, Hero, Party }

        /// <summary>One place a quest or event named: a settlement, a hero (and the settlement they stand in, if any) or a party
        /// (and the settlement nearest it). Map positions are the campaign's (the minimap and the news read them from here).</summary>
        public struct Named
        {
            public Kind Kind;
            public string Id, Name;
            public float MapX, MapY;
            /// <summary>The settlement a hero stands in, or a party is in or near; null on the road.</summary>
            public string SettlementId, SettlementName;
            public bool IsGiver;
            public Named(Kind kind, string id, string name, float mapX, float mapY, string settlementId, string settlementName, bool isGiver = false)
            {
                Kind = kind; Id = id; Name = name; MapX = mapX; MapY = mapY; SettlementId = settlementId; SettlementName = settlementName; IsGiver = isGiver;
            }
        }

        /// <summary>Which of the named places the news is held at (the settlement people there will tell it): the giver's, else the
        /// first settlement named, else the settlement a named hero stands in, else the one nearest a named party. -1 for none
        /// (a quest that names nothing has no place).</summary>
        public static int NewsPlace(IList<Named> named)
        {
            if (named == null) return -1;
            for (int i = 0; i < named.Count; i++) if (named[i].IsGiver && !string.IsNullOrEmpty(SettlementOf(named[i]))) return i;
            for (int i = 0; i < named.Count; i++) if (named[i].Kind == Kind.Settlement && !string.IsNullOrEmpty(named[i].Id)) return i;
            for (int i = 0; i < named.Count; i++) if (named[i].Kind == Kind.Hero && !string.IsNullOrEmpty(named[i].SettlementId)) return i;
            for (int i = 0; i < named.Count; i++) if (named[i].Kind == Kind.Party && !string.IsNullOrEmpty(named[i].SettlementId)) return i;
            return -1;
        }

        /// <summary>The settlement id a named place belongs to (a settlement is its own).</summary>
        public static string SettlementOf(Named n) => n.Kind == Kind.Settlement ? n.Id : n.SettlementId;

        /// <summary>Adds a place to a list once: the same id of the same kind is the same place (a giver is kept as a giver).</summary>
        public static void AddOnce(List<Named> into, Named n)
        {
            if (into == null || string.IsNullOrEmpty(n.Id)) return;
            for (int i = 0; i < into.Count; i++)
            {
                if (into[i].Kind != n.Kind || into[i].Id != n.Id) continue;
                if (n.IsGiver && !into[i].IsGiver) { Named g = into[i]; g.IsGiver = true; into[i] = g; }
                return;
            }
            into.Add(n);
        }

        // ---------------- what is said ----------------

        public const int NewsCap = 200;

        /// <summary>The news a quest's start makes at a settlement (a Knowledge fact the people there tell: "What news?", the inn,
        /// the notice board). With a giver: "Arwen of Calioc asks for help: Clear the hideout." Without: "Word in Calioc: Clear the
        /// hideout." Under <see cref="NewsCap"/>, no game variables ("{" and "}" mean the title was not rendered: no news).</summary>
        public static string QuestNews(string title, string giverName, string settlementName)
        {
            string t = Clean(title);
            if (t.Length == 0 || t.Contains("{") || t.Contains("}")) return "";
            string where = Clean(settlementName);
            string who = Clean(giverName);
            string text;
            if (who.Length > 0 && where.Length > 0) text = $"{who} of {where} asks for help: {t}";
            else if (who.Length > 0) text = $"{who} asks for help: {t}";
            else if (where.Length > 0) text = $"Word in {where}: {t}";
            else text = t;
            return Cap(text);
        }

        /// <summary>A quest's end, as news: "Arwen of Calioc has what was asked: Clear the hideout." ("" for a quest not told of).</summary>
        public static string QuestDoneNews(string title, string giverName, string settlementName, bool success)
        {
            string t = Clean(title);
            if (t.Length == 0 || t.Contains("{") || t.Contains("}")) return "";
            string who = Clean(giverName), where = Clean(settlementName);
            if (who.Length > 0)
            {
                string head = where.Length > 0 ? $"{who} of {where}" : who;
                return Cap(success ? $"{head} has what was asked: {t}" : $"{head} has given up on: {t}");
            }
            if (where.Length > 0) return Cap(success ? $"In {where}, what was asked is done: {t}" : $"In {where}, they have given up on: {t}");
            return "";
        }

        /// <summary>A faction a clan raises in a kingdom (Diplomacy's civil war), which no native event reports. Treaties are not here:
        /// they are living-letters' crier_treaties (relay 12-06).</summary>
        public static string FactionNews(string sponsorClan, string kingdom, string demand)
        {
            string c = Clean(sponsorClan), k = Clean(kingdom), d = Clean(demand);
            if (c.Length == 0 || k.Length == 0) return "";
            return Cap(d.Length > 0 ? $"{c} has raised a faction against the rule of {k}: {d}" : $"{c} has raised a faction against the rule of {k}.");
        }

        private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? "" : s.Replace('\n', ' ').Replace('\r', ' ').Trim().TrimEnd('.');

        private static string Cap(string s)
        {
            if (s.Length <= NewsCap) return s.EndsWith(".") || s.EndsWith("!") || s.EndsWith("?") ? s : s + ".";
            int cut = s.LastIndexOf(' ', NewsCap - 2);
            if (cut < NewsCap / 2) cut = NewsCap - 2;
            return s.Substring(0, cut).TrimEnd(',', ';', ':', ' ') + ".";
        }

        // ---------------- how often ----------------

        /// <summary>At most this many mod quests are told of in a campaign day, and none twice (a mod that starts a quest a minute
        /// would otherwise fill every inn with the same news).</summary>
        public const int NewsPerDay = 6;

        /// <summary>A day's count and the quest ids already told of.</summary>
        public sealed class Told
        {
            private double _day = double.NaN;
            private int _today;
            private readonly HashSet<string> _ids = new HashSet<string>();

            /// <summary>May this quest be told of now (not yet, and the day's count not used up)? Takes the slot when it may.</summary>
            public bool TryTake(string questId, double nowDays)
            {
                if (string.IsNullOrEmpty(questId)) return false;
                double day = Math.Floor(nowDays);
                if (day != _day) { _day = day; _today = 0; }
                if (_ids.Contains(questId) || _today >= NewsPerDay) return false;
                _ids.Add(questId);
                _today++;
                return true;
            }

            public bool Has(string questId) => questId != null && _ids.Contains(questId);
            public void Forget(string questId) { if (questId != null) _ids.Remove(questId); }
            public void Clear() { _ids.Clear(); _day = double.NaN; _today = 0; }
            public int Count => _ids.Count;
        }

        // ---------------- the minimap's marker ----------------

        /// <summary>What R-162's minimap reads for a mod happening: one marker per named place, with what to print by it.</summary>
        public struct Marker
        {
            public string HappeningId, Label, Source;
            public Kind Kind;
            public float MapX, MapY;
            public bool IsGiver;
        }

        /// <summary>The markers of a happening: its quest title as the label, a settlement and hero and party each where they are.
        /// A hero standing in a settlement is marked at that settlement's position (the settlement's marker would hide the hero's).</summary>
        public static List<Marker> Markers(string happeningId, string title, string source, IList<Named> named)
        {
            var list = new List<Marker>();
            if (named == null) return list;
            string label = Clean(title);
            foreach (Named n in named)
                list.Add(new Marker { HappeningId = happeningId, Label = label, Source = source, Kind = n.Kind, MapX = n.MapX, MapY = n.MapY, IsGiver = n.IsGiver });
            return list;
        }
    }
}
