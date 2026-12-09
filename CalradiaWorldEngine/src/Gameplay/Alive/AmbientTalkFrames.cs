using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // Ambient talk's frames (R-94, tools/design/AMBIENT_TALK.md section 4b; the user, 11-14: "Ok extend voice to place names and
    // news"): a line with slots, "They've closed the road to {town}.", filled live from what the town has heard (a TalkFact from the
    // knowledge layer) with names recorded in the same voice (names.tsv). No game types: the offline tests compile this file.
    // Rules: a slot ends its clause (only . , ! ? ; may follow it), so a name is always said as a clause's end, where a join is
    // hidden by the pause and the falling pitch; a frame names exactly one fact_ tag, and its slots are ones that fact can fill.
    // No people's names (the user's decision 6): kingdoms, places and time words only.

    /// <summary>One thing the town has heard, as the frames see it.</summary>
    public sealed class TalkFact
    {
        /// <summary>war, peace, siege, battle, raid, taken, death, marriage, deed, famine (its fact_ tag without the prefix).</summary>
        public string Kind;
        /// <summary>A settlement's id in names.tsv (the place it happened at or nearest), or null.</summary>
        public string Place;
        /// <summary>Kingdom ids in names.tsv: the realm concerned, and the other side (a war's enemy, a battle's foe), or null.</summary>
        public string Kingdom, Kingdom2;
        public double HoursAgo;
        /// <summary>It concerns this town's own realm (the tag "ours" while a frame is bound to it): "we" are at war, "our" village burned.</summary>
        public bool Ours;
        /// <summary>A lord's news (death, marriage): the hero's id in names.tsv, whether this town would know the name
        /// (KnownLords.WouldKnow), whether it is the town's own lord (the tag "ourlord") and a woman (the tag "lady").</summary>
        public string Hero;
        public bool HeroKnown, OurLord, Lady;
        public override string ToString() => $"{Kind} {Place ?? "-"} {Kingdom ?? "-"}/{Kingdom2 ?? "-"} {HoursAgo:F0} h ago{(Ours ? ", ours" : "")}" +
                                             (Hero != null ? $", lord {Hero}{(HeroKnown ? " (known)" : " (not known here)")}{(OurLord ? ", ours" : "")}" : "");
    }

    /// <summary>A name as the voice says it: shown text, spoken words (a clause's end, with its full stop) and the clip key.</summary>
    public sealed class TalkName
    {
        public string Id, Kind, Culture, Text, Spoken, Key;
        public float X, Y;
    }

    /// <summary>The names table (ModuleData/AmbientTalk/names.tsv, made by tools/voice/ambient_names.py).</summary>
    public sealed class TalkNames
    {
        public readonly Dictionary<string, TalkName> ById = new Dictionary<string, TalkName>();
        public readonly List<string> Problems = new List<string>();
        public const string Header = "id\tkind\tculture\tx\ty\ttext\tspoken";
        public static readonly HashSet<string> Kinds = new HashSet<string> { "town", "castle", "village", "kingdom", "when", "lord" };

        public static TalkNames Parse(string tsv)
        {
            var t = new TalkNames();
            bool header = false;
            string[] rows = (tsv ?? "").Replace("\r", "").Split('\n');
            for (int n = 0; n < rows.Length; n++)
            {
                string raw = rows[n];
                if (raw.Trim().Length == 0 || raw.StartsWith("#")) continue;
                if (!header) { header = true; if (raw.Trim() != Header) t.Problems.Add($"names line {n + 1}: header"); continue; }
                string[] c = raw.Split('\t');
                if (c.Length != 7 || !Kinds.Contains(c[1])) { t.Problems.Add($"names line {n + 1}: {raw}"); continue; }
                var name = new TalkName
                {
                    Id = c[0], Kind = c[1], Culture = c[2], Text = c[5], Spoken = c[6], Key = TalkTable.Key(c[6]),
                    X = float.Parse(c[3], CultureInfo.InvariantCulture), Y = float.Parse(c[4], CultureInfo.InvariantCulture),
                };
                if (t.ById.ContainsKey(name.Id)) t.Problems.Add($"names: {name.Id} twice");
                t.ById[name.Id] = name;
            }
            return t;
        }

        public TalkName Get(string id) => id != null && ById.TryGetValue(id, out TalkName n) ? n : null;
    }

    /// <summary>One part of a line: words (a clip of their own) or a slot (a name's clip).</summary>
    public struct TalkPart
    {
        public string Text, Key, Slot;
        public bool IsSlot => Slot != null;
    }

    /// <summary>A lord as the "would they know" rule sees them, from this town (the user's decision 12, 11-14: "I think lord names
    /// should be used where realistic. Like if it's the lord of the town you're in then they should know it's their lord that was
    /// killed right?").</summary>
    public struct TalkLordView
    {
        public string Clan, Kingdom;
        public bool Ruler;
        public int ClanTier;
        /// <summary>Map units from this town to the nearest town or castle of the lord's clan (float.MaxValue for none).</summary>
        public float NearestFief;
    }

    /// <summary>The town as the rule sees it: the clan that owns it and its realm.</summary>
    public struct TalkTownView
    {
        public string OwnerClan, Kingdom;
    }

    /// <summary>Who a town knows by name: its own lord and their clan; its realm's ruler; the lords of fiefs within a day's ride;
    /// lords famous across its realm. Anyone else is "a lord of {kingdom}".</summary>
    public static class KnownLords
    {
        /// <summary>A day's ride in map units (a party covers about 4 an hour on a road).</summary>
        public const float DayRide = 100f;
        /// <summary>Famous: a clan of this tier or higher is known across its realm.</summary>
        public const int FamousTier = 5;

        public static bool WouldKnow(TalkLordView lord, TalkTownView town, out string why)
        {
            why = null;
            if (lord.Clan != null && lord.Clan == town.OwnerClan) why = "the town's own lord's clan";
            else if (lord.Ruler && lord.Kingdom != null && lord.Kingdom == town.Kingdom) why = "the realm's ruler";
            else if (lord.NearestFief <= DayRide) why = "holds a fief within a day's ride";
            else if (lord.ClanTier >= FamousTier && lord.Kingdom != null && lord.Kingdom == town.Kingdom) why = "famous across the realm";
            return why != null;
        }

        public static bool WouldKnow(TalkLordView lord, TalkTownView town) => WouldKnow(lord, town, out _);
    }

    public static class TalkFrames
    {
        /// <summary>The slots a fact of each kind can fill.</summary>
        public static readonly Dictionary<string, HashSet<string>> SlotsOf = new Dictionary<string, HashSet<string>>
        {
            ["war"] = new HashSet<string> { "kingdom", "kingdom2", "when" },
            ["peace"] = new HashSet<string> { "kingdom", "kingdom2", "when" },
            ["siege"] = new HashSet<string> { "place", "town", "castle", "kingdom", "when" },
            ["battle"] = new HashSet<string> { "place", "kingdom", "kingdom2", "when" },
            ["raid"] = new HashSet<string> { "place", "village", "kingdom", "when" },
            ["taken"] = new HashSet<string> { "place", "town", "castle", "kingdom", "kingdom2", "when" },
            ["death"] = new HashSet<string> { "kingdom", "when", "lord" },
            ["marriage"] = new HashSet<string> { "kingdom", "when", "lord" },
            ["deed"] = new HashSet<string> { "place", "when" },
            ["famine"] = new HashSet<string> { "place", "town" },
        };

        public static readonly HashSet<string> Slots = new HashSet<string> { "place", "town", "castle", "village", "kingdom", "kingdom2", "when", "lord" };

        /// <summary>The fact_ tags a frame may name (one each).</summary>
        public static IEnumerable<string> FactTags { get { foreach (string k in SlotsOf.Keys) yield return "fact_" + k; } }

        /// <summary>Splits a line into parts; null when it has no slot. Problems (a slot mid-clause, an unknown slot) are added.</summary>
        public static List<TalkPart> Split(string text, List<string> problems)
        {
            if (text.IndexOf('{') < 0 && text.IndexOf('}') < 0) return null;
            var parts = new List<TalkPart>();
            int i = 0;
            while (i < text.Length)
            {
                int open = text.IndexOf('{', i);
                if (open < 0)
                {
                    string tail = text.Substring(i).Trim();
                    if (tail.Trim('.', ',', '!', '?', ';', ' ').Length > 0) AddWords(parts, tail);
                    break;
                }
                int close = text.IndexOf('}', open);
                if (close < 0) { problems?.Add($"an unclosed slot: {text}"); return parts; }
                string before = text.Substring(i, open - i).Trim();
                // a clause's punctuation before the next slot belongs to the words before it; the slot's own words are the name's
                if (before.Trim('.', ',', '!', '?', ';', ' ').Length > 0) AddWords(parts, before);
                string slot = text.Substring(open + 1, close - open - 1);
                if (!Slots.Contains(slot)) problems?.Add($"unknown slot {{{slot}}}: {text}");
                parts.Add(new TalkPart { Slot = slot });
                i = close + 1;
                if (i < text.Length && ".,!?;".IndexOf(text[i]) < 0)
                    problems?.Add($"{{{slot}}} must end its clause (only . , ! ? ; may follow it): {text}");
                while (i < text.Length && ".,!?; ".IndexOf(text[i]) >= 0) i++;
            }
            return parts;
        }

        private static void AddWords(List<TalkPart> parts, string words)
        {
            // A part said before a name ends without its own full stop: voiced as a lead-in ("They've closed the road to").
            parts.Add(new TalkPart { Text = words, Key = TalkTable.Key(words) });
        }

        /// <summary>The time word for a fact this many hours old (names.tsv's when_ ids).</summary>
        public static string WhenWord(double hoursAgo) =>
            hoursAgo < 12 ? "when_today" : hoursAgo < 36 ? "when_yesterday" : hoursAgo < 60 ? "when_2d" : hoursAgo < 84 ? "when_3d" :
            hoursAgo < 108 ? "when_4d" : hoursAgo < 132 ? "when_5d" : hoursAgo < 192 ? "when_week" : hoursAgo < 336 ? "when_lastweek" :
            hoursAgo < 500 ? "when_fortnight" : hoursAgo < 1000 ? "when_month" : "when_long";

        /// <summary>The name that fills a slot from a fact, or null when the fact cannot (no place, a place of another kind...).</summary>
        public static TalkName Fill(string slot, TalkFact f, TalkNames names)
        {
            if (f == null || names == null) return null;
            TalkName n;
            switch (slot)
            {
                case "place": return names.Get(f.Place);
                case "town": n = names.Get(f.Place); return n != null && n.Kind == "town" ? n : null;
                case "castle": n = names.Get(f.Place); return n != null && n.Kind == "castle" ? n : null;
                case "village": n = names.Get(f.Place); return n != null && n.Kind == "village" ? n : null;
                case "kingdom": n = names.Get(f.Kingdom); return n != null && n.Kind == "kingdom" ? n : null;
                case "kingdom2": n = names.Get(f.Kingdom2); return n != null && n.Kind == "kingdom" && f.Kingdom2 != f.Kingdom ? n : null;
                case "when": return names.Get(WhenWord(f.HoursAgo));
                // a lord's name only where the town would know it (KnownLords); else the slot stays empty and a frame without it is said
                case "lord": n = f.HeroKnown ? names.Get(f.Hero) : null; return n != null && n.Kind == "lord" ? n : null;
                default: return null;
            }
        }

        /// <summary>Whether a voice can say a framed line about this fact: every slot filled and every part (words and names) voiced.</summary>
        public static bool CanSay(TalkLine l, string voice, TalkFact f, TalkNames names, Func<string, string, bool> hasClip)
        {
            if (l.Parts == null) return hasClip(voice, l.Key);
            if (f == null || l.FactKind != f.Kind) return false;
            foreach (TalkPart p in l.Parts)
            {
                if (p.IsSlot) { TalkName n = Fill(p.Slot, f, names); if (n == null || !hasClip(voice, n.Key)) return false; }
                else if (!hasClip(voice, p.Key)) return false;
            }
            return true;
        }

        /// <summary>The clips to play for a line, in order: (key, words) per part, the names filled from the fact.</summary>
        public static List<KeyValuePair<string, string>> Segments(TalkLine l, TalkFact f, TalkNames names)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (l.Parts == null) { list.Add(new KeyValuePair<string, string>(l.Key, l.Text)); return list; }
            foreach (TalkPart p in l.Parts)
            {
                if (!p.IsSlot) { list.Add(new KeyValuePair<string, string>(p.Key, p.Text)); continue; }
                TalkName n = Fill(p.Slot, f, names);
                list.Add(new KeyValuePair<string, string>(n?.Key, n?.Spoken));
            }
            return list;
        }

        /// <summary>The line as the subtitle shows it, the names put in.</summary>
        public static string Render(TalkLine l, TalkFact f, TalkNames names)
        {
            if (l.Parts == null) return l.Text;
            string s = l.Text;
            foreach (string slot in Slots)
            {
                string token = "{" + slot + "}";
                if (s.IndexOf(token, StringComparison.Ordinal) < 0) continue;
                TalkName n = Fill(slot, f, names);
                string shown = n == null ? "" : n.Kind == "kingdom" ? n.Spoken.TrimEnd('.') : n.Text;
                if (shown.StartsWith("The ", StringComparison.Ordinal) && s.IndexOf(token, StringComparison.Ordinal) > 0) shown = "the" + shown.Substring(3);
                s = s.Replace(token, shown);
            }
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }
    }
}
