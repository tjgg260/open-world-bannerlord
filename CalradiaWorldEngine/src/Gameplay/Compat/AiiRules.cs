using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-158 (tools/design/AII_BRIDGE.md): the AI Influence bridge's rules, with no TaleWorlds or AI Influence types, so they
    /// are unit-tested offline (AiiRulesTests). They cover the text the bridge hands AI Influence's prompt (where the speaker
    /// stands, what is in sight, who they are, what they know), its size caps, the snapshot the prompt providers read off the
    /// main thread, stable names, and the voice owner (one voice per person). The bridge never calls a model.
    /// </summary>
    public static class AiiRules
    {
        public const int WorldRulesCap = 300, WhereCap = 300, SightCap = 300, WhoCap = 200, KnowsCap = 400;
        /// <summary>The most a turn adds to AI Influence's prompt: turn context plus the speaker's notes.</summary>
        public const int TurnTotalCap = WhereCap + SightCap + WhoCap + KnowsCap;
        public const int MaxPlaces = 4, MinFacts = 2, MaxFacts = 4;
        public const float SightMaxMetres = 3000f, RebuildSeconds = 1f, LiveTalkMetres = 30f, NameClashMetres = 200f;
        public const string ResidentPrefix = "scene_agent_";

        public const string WorldRules =
            "There is no world map here: people walk and ride real distances over open country. Name only the places listed " +
            "for this turn, as they are given; never invent buildings, villages or landmarks. A person on the road or in the " +
            "fields is not at home unless told so.";

        // ---------------- text ----------------

        /// <summary>The text cut to at most <paramref name="cap"/> characters, at a word boundary where it can, never mid-word
        /// unless one word is longer than the cap. Null and empty give "".</summary>
        public static string Cap(string text, int cap)
        {
            if (string.IsNullOrEmpty(text) || cap <= 0) return "";
            text = text.Trim();
            if (text.Length <= cap) return text;
            int cut = text.LastIndexOf(' ', cap - 1, cap);
            if (cut <= 0) return text.Substring(0, cap);
            string s = text.Substring(0, cut).TrimEnd(',', ';', ':', ' ');
            if (!s.EndsWith(".")) s = s.Length < cap ? s + "." : s;
            return s;
        }

        /// <summary>Where something lies from someone facing (fx, fy): "ahead", "to your right", "to your left" or "behind".
        /// (dx, dy) is the offset to it. x east, y north (TaleWorlds' ground plane).</summary>
        public static string Bearing(float fx, float fy, float dx, float dy)
        {
            float fl = (float)Math.Sqrt(fx * fx + fy * fy), dl = (float)Math.Sqrt(dx * dx + dy * dy);
            if (fl < 1e-4f || dl < 1e-4f) return "here";
            float dot = (fx * dx + fy * dy) / (fl * dl);
            float cross = fx * dy - fy * dx;          // > 0: to the left (counter-clockwise from the facing)
            if (dot >= 0.7071f) return "ahead";
            if (dot <= -0.7071f) return "behind";
            return cross > 0 ? "to your left" : "to your right";
        }

        private static readonly string[] Compass = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };

        /// <summary>The compass word for an offset (x east, y north).</summary>
        public static string CompassOf(float dx, float dy)
        {
            if (Math.Abs(dx) < 1e-4f && Math.Abs(dy) < 1e-4f) return "here";
            double a = Math.Atan2(dy, dx);               // 0 = east, counter-clockwise
            int i = (int)Math.Round(a / (Math.PI / 4));
            return Compass[((i % 8) + 8) % 8];
        }

        /// <summary>A distance as a person says it: "close by", "110 m", "about 1 km", "about 3 km".</summary>
        public static string Distance(float m)
        {
            if (m < 40f) return "close by";
            if (m < 950f) return $"{(int)(Math.Round(m / 10f) * 10)} m";
            return $"about {(int)Math.Round(m / 1000f)} km";
        }

        // ---------------- the turn ----------------

        public struct WhereIn
        {
            public string Spot;            // "on the road", "in the fields", "in the square", "at the mill"
            public string Settlement;      // the nearest settlement's name; null in the wilds
            public string SettlementKind;  // "village", "town", "castle"
            public float MetresFrom;       // from the settlement's centre
            public string CompassFrom;     // where the speaker is from it ("east")
            public string Lord, Realm;     // null when unknown
            public string Time, Season, Weather;
        }

        /// <summary>"You stand on the road 400 m east of Calioc, a village of Lord X's, realm Y. Morning, summer, dry." AI
        /// Influence otherwise says "settlement scene, , realm: ." in our world (audit AII-1).</summary>
        public static string WhereLine(WhereIn w)
        {
            var sb = new StringBuilder(160);
            sb.Append("You stand ").Append(string.IsNullOrEmpty(w.Spot) ? "out of doors" : w.Spot);
            if (!string.IsNullOrEmpty(w.Settlement))
            {
                if (w.MetresFrom < 150f) sb.Append(" in ").Append(w.Settlement);
                else sb.Append(' ').Append(Distance(w.MetresFrom)).Append(' ').Append(w.CompassFrom ?? "out").Append(" of ").Append(w.Settlement);
                if (!string.IsNullOrEmpty(w.SettlementKind))
                {
                    sb.Append(", a ").Append(w.SettlementKind);
                    if (!string.IsNullOrEmpty(w.Lord)) sb.Append(" of ").Append(w.Lord).Append("'s");
                }
                if (!string.IsNullOrEmpty(w.Realm)) sb.Append(", in the realm of ").Append(w.Realm);
            }
            else sb.Append(" in the wilds, far from any settlement");
            sb.Append('.');
            string when = Join(", ", w.Time, w.Season, w.Weather);
            if (when.Length > 0) sb.Append(' ').Append(char.ToUpperInvariant(when[0])).Append(when, 1, when.Length - 1).Append('.');
            return Cap(sb.ToString(), WhereCap);
        }

        public struct Seen
        {
            public string Name;
            public float Metres;
            public string Bearing;   // from the speaker's facing
            public Seen(string name, float metres, string bearing) { Name = name; Metres = metres; Bearing = bearing; }
        }

        /// <summary>The places to name: nearest first, at most <see cref="MaxPlaces"/>, within <see cref="SightMaxMetres"/>,
        /// one entry a name (the nearest). Ties keep input order.</summary>
        public static List<Seen> PickPlaces(IList<Seen> all)
        {
            var list = new List<Seen>(all.Count);
            for (int i = 0; i < all.Count; i++)
                if (!string.IsNullOrEmpty(all[i].Name) && all[i].Metres <= SightMaxMetres) list.Add(all[i]);
            // stable sort by distance (insertion sort: lists are a few dozen at most)
            for (int i = 1; i < list.Count; i++)
            {
                Seen x = list[i]; int j = i - 1;
                while (j >= 0 && list[j].Metres > x.Metres) { list[j + 1] = list[j]; j--; }
                list[j + 1] = x;
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var outp = new List<Seen>(MaxPlaces);
            foreach (Seen s in list)
            {
                if (!names.Add(s.Name)) continue;
                outp.Add(s);
                if (outp.Count == MaxPlaces) break;
            }
            return outp;
        }

        /// <summary>"In sight: the chapel of ease, 110 m to your left; the old timber tower mound, about 1 km ahead. Name only
        /// these." With nothing in sight: "Nothing built is in sight here; do not name any building."</summary>
        public static string SightLine(IList<Seen> picked)
        {
            if (picked == null || picked.Count == 0) return "Nothing built is in sight here; do not name any building.";
            const string tail = " Name only these.";
            var sb = new StringBuilder(200).Append("In sight:");
            for (int i = 0; i < picked.Count; i++)
            {
                Seen s = picked[i];
                string item = (i == 0 ? " " : "; ") + s.Name + ", " + Distance(s.Metres) + (s.Bearing == "here" || string.IsNullOrEmpty(s.Bearing) ? "" : " " + s.Bearing);
                if (sb.Length + item.Length + 1 + tail.Length > SightCap) break;   // whole places only
                sb.Append(item);
            }
            return sb.Append('.').Append(tail).ToString();
        }

        // ---------------- the speaker ----------------

        public struct WhoIn
        {
            public string Name, Trade, Home, Age, Voice;   // Age: "young", "about 50"; Voice: "old, soft-spoken"
            public bool AtHome;                           // standing in their own settlement
        }

        /// <summary>"Your name is Aldric, a reaper of Calioc, about 50; your voice is old and soft-spoken. You live in Calioc,
        /// not here."</summary>
        public static string WhoLine(WhoIn w)
        {
            var sb = new StringBuilder(160);
            if (!string.IsNullOrEmpty(w.Name)) sb.Append("Your name is ").Append(w.Name);
            else sb.Append("You are");
            if (!string.IsNullOrEmpty(w.Trade))
            {
                sb.Append(string.IsNullOrEmpty(w.Name) ? " " : ", ").Append(Article(w.Trade)).Append(' ').Append(w.Trade);
                if (!string.IsNullOrEmpty(w.Home)) sb.Append(" of ").Append(w.Home);
            }
            if (!string.IsNullOrEmpty(w.Age)) sb.Append(", ").Append(w.Age);
            if (!string.IsNullOrEmpty(w.Voice)) sb.Append("; your voice is ").Append(w.Voice);
            sb.Append('.');
            if (!string.IsNullOrEmpty(w.Home)) sb.Append(w.AtHome ? $" You are at home in {w.Home}." : $" You live in {w.Home}, not here.");
            return Cap(sb.ToString(), WhoCap);
        }

        /// <summary>A trade word from native's Occupation name (as a string, so the rule needs no TaleWorlds types); null for
        /// one we don't name (AI Influence then keeps its own guess).</summary>
        public static string TradeOf(string occupation, bool female, bool inTown)
        {
            switch (occupation)
            {
                case "Villager": case "RuralNotable": return female ? "village woman" : "villager";
                case "Headman": return "headman";
                case "Townsfolk": return inTown ? (female ? "townswoman" : "townsman") : (female ? "countrywoman" : "countryman");
                case "Merchant": return "merchant";
                case "Artisan": return "craftsman";
                case "ShopWorker": return female ? "shop woman" : "shop hand";
                case "Tavernkeeper": return "innkeeper";
                case "TavernWench": return "serving woman";
                case "Musician": return "musician";
                case "Soldier": case "Mercenary": return "soldier";
                case "Guard": case "PrisonGuard": return "guard";
                case "Blacksmith": return "smith";
                case "Weaponsmith": return "weaponsmith";
                case "HorseTrader": return "horse trader";
                case "Armorer": return "armourer";
                case "GoodsTrader": return "trader";
                case "Bandit": case "Gangster": return null;
                default: return null;
            }
        }

        /// <summary>An age as a person is seen: "young", "about 30", "about 50", "old"; "" for nothing known.</summary>
        public static string AgeWord(float age)
        {
            if (age <= 0f) return "";
            if (age < 22f) return "young";
            if (age >= 62f) return "old";
            return $"about {(int)(Math.Round(age / 10f) * 10)}";
        }

        /// <summary>The time of day for an hour 0-24: "night", "dawn", "morning", "midday", "afternoon", "evening", "dusk".</summary>
        public static string TimeWord(float hour)
        {
            hour = ((hour % 24f) + 24f) % 24f;
            if (hour < 5f) return "night";
            if (hour < 7f) return "dawn";
            if (hour < 11f) return "morning";
            if (hour < 14f) return "midday";
            if (hour < 18f) return "afternoon";
            if (hour < 20f) return "evening";
            if (hour < 21.5f) return "dusk";
            return "night";
        }

        /// <summary>Where someone stands when not in a settlement: "on the road", "in the fields" (near a village or town),
        /// or "out in the country".</summary>
        public static string SpotWord(bool onRoad, float metresFromSettlement, bool settlementIsVillageOrTown)
        {
            if (onRoad) return "on the road";
            if (settlementIsVillageOrTown && metresFromSettlement < 1200f) return "in the fields";
            return "out in the country";
        }

        private static string Article(string word) =>
            word.Length > 0 && "aeiouAEIOU".IndexOf(word[0]) >= 0 ? "an" : "a";

        public struct Known
        {
            public string Text;
            public bool True;     // false: a rumour (or the speaker's lie)
            public Known(string text, bool isTrue) { Text = text; True = isTrue; }
        }

        /// <summary>"You know: the bridge toll is three coppers now (true); bandits on the mill road (rumour)." At most
        /// <see cref="MaxFacts"/>, whole facts only, under the cap. Nothing known: "".</summary>
        public static string KnowsLine(IList<Known> facts)
        {
            if (facts == null || facts.Count == 0) return "";
            const string head = "You know:";
            var sb = new StringBuilder(KnowsCap).Append(head);
            int n = 0;
            foreach (Known k in facts)
            {
                if (n == MaxFacts) break;
                if (string.IsNullOrEmpty(k.Text)) continue;
                string t = k.Text.Trim().TrimEnd('.');
                string item = (n == 0 ? " " : "; ") + t + (k.True ? " (true)" : " (rumour)");
                if (sb.Length + item.Length + 1 > KnowsCap) break;
                sb.Append(item); n++;
            }
            return n == 0 ? "" : sb.Append('.').ToString();
        }

        private static string Join(string sep, params string[] parts)
        {
            var sb = new StringBuilder();
            foreach (string p in parts)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (sb.Length > 0) sb.Append(sep);
                sb.Append(p);
            }
            return sb.ToString();
        }

        // ---------------- residents and names ----------------

        /// <summary>The agent index in AI Influence's resident id "scene_agent_N", or -1 (a hero id, junk, null).</summary>
        public static int ResidentIndex(string id)
        {
            if (id == null || !id.StartsWith(ResidentPrefix, StringComparison.Ordinal) || id.Length == ResidentPrefix.Length) return -1;
            int n = 0;
            for (int i = ResidentPrefix.Length; i < id.Length; i++)
            {
                char c = id[i];
                if (c < '0' || c > '9' || n > 100000000) return -1;
                n = n * 10 + (c - '0');
            }
            return n;
        }

        /// <summary>A name for a resident that no one else near has: <paramref name="generate"/>(attempt) gives the
        /// attempt's candidate (seeded by the person, so the same person gets the same name), and the first not in
        /// <paramref name="taken"/> wins. After <paramref name="tries"/> clashes the last candidate gets a byname
        /// (" the Younger", " of <home>") so two near men never share a name (audit: two "Godric"s).</summary>
        public static string PickName(Func<int, string> generate, ICollection<string> taken, string home, int tries = 8)
        {
            string last = null;
            for (int i = 0; i < tries; i++)
            {
                string c = generate(i);
                if (string.IsNullOrEmpty(c)) continue;
                last = c;
                if (taken == null || !taken.Contains(c)) return c;
            }
            if (last == null) return null;
            string[] bynames = { " the Younger", " the Elder", string.IsNullOrEmpty(home) ? " the Smith's son" : " of " + home };
            foreach (string b in bynames)
                if (taken == null || !taken.Contains(last + b)) return last + b;
            return last + " " + (taken?.Count ?? 0);
        }

        /// <summary>The key of one person in the snapshot: the agent index and its spawn serial, so a reused index is a new
        /// person (audit AII-10).</summary>
        public static long PersonKey(int agentIndex, int serial) => ((long)agentIndex << 32) | (uint)serial;

        // ---------------- R-158 1b: one person across visits (compat_aii_talk_all, compat_aii_person_memory) ----------------

        /// <summary>The spawn cell a person's id rounds to: our spawners put a worker, a farm family's member or a townsman back
        /// on the same slot when its place streams in again.</summary>
        public const float PersonCellMetres = 16f;

        /// <summary>A person's id across stream-outs, scenes and saves: home (settlement id, or "wild"), who they are (troop id
        /// and sex), and the cell they were spawned in; a second like them in the same cell gets "#2" and so on.</summary>
        public static string StablePersonId(string home, string characterId, bool female, float spawnX, float spawnY, int ordinal)
        {
            int cx = (int)Math.Floor(spawnX / PersonCellMetres), cy = (int)Math.Floor(spawnY / PersonCellMetres);
            string id = $"{(string.IsNullOrEmpty(home) ? "wild" : home)}:{characterId ?? "?"}:{(female ? "f" : "m")}:{cx},{cy}";
            return ordinal > 1 ? id + "#" + ordinal : id;
        }

        /// <summary>A stable id as a dictionary key (FNV-1a 64, the same in every session and build).</summary>
        public static long StableKey(string personId)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                foreach (char c in personId ?? "") { h ^= c; h *= 1099511628211UL; }
                return (long)(h & 0x7fffffffffffffffUL);
            }
        }

        public const int MemoryExchanges = 3, MemoryTextCap = 200, MemoryPeopleCap = 400, MemoryCap = 400;
        public const double MemoryForgetDays = 60;

        /// <summary>One exchange the player had with a person (AI Influence's own words, kept: no LLM of ours).</summary>
        public sealed class Exchange
        {
            public double Day;
            public string Asked, Answer;
        }

        /// <summary>What a person remembers of the player (saved with the knowledge store).</summary>
        public sealed class PersonEntry
        {
            public double Seen;
            public List<Exchange> Last = new List<Exchange>();
        }

        /// <summary>A line cut to its first sentence and the cap, on a word.</summary>
        public static string FirstSentence(string text, int cap)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string t = text.Trim().Replace('\n', ' ').Replace("\"", "'");
            int end = -1;
            for (int i = 0; i < t.Length - 1; i++)
                if ((t[i] == '.' || t[i] == '!' || t[i] == '?') && t[i + 1] == ' ') { end = i + 1; break; }
            if (end > 0) t = t.Substring(0, end);
            if (t.Length <= cap) return t;
            int sp = t.LastIndexOf(' ', cap - 1);
            return (sp > cap / 2 ? t.Substring(0, sp) : t.Substring(0, cap - 1)) + "…";
        }

        /// <summary>Keeps an exchange for a person: the newest <see cref="MemoryExchanges"/>, each cut to its first sentence. Over
        /// <see cref="MemoryPeopleCap"/> people, the longest unseen is forgotten.</summary>
        public static void Remember(Dictionary<string, PersonEntry> people, string personId, double day, string asked, string answer)
        {
            if (people == null || string.IsNullOrEmpty(personId) || string.IsNullOrWhiteSpace(answer)) return;
            if (!people.TryGetValue(personId, out PersonEntry e)) people[personId] = e = new PersonEntry();
            e.Seen = day;
            e.Last.Add(new Exchange { Day = day, Asked = FirstSentence(asked, MemoryTextCap), Answer = FirstSentence(answer, MemoryTextCap) });
            while (e.Last.Count > MemoryExchanges) e.Last.RemoveAt(0);
            while (people.Count > MemoryPeopleCap)
            {
                string oldest = null; double t = double.MaxValue;
                foreach (var kv in people) if (kv.Value.Seen < t) { t = kv.Value.Seen; oldest = kv.Key; }
                people.Remove(oldest);
            }
        }

        /// <summary>People unseen for <see cref="MemoryForgetDays"/> are forgotten.</summary>
        public static int Forget(Dictionary<string, PersonEntry> people, double today)
        {
            if (people == null) return 0;
            var gone = new List<string>();
            foreach (var kv in people) if (today - kv.Value.Seen >= MemoryForgetDays) gone.Add(kv.Key);
            foreach (string k in gone) people.Remove(k);
            return gone.Count;
        }

        /// <summary>For the character notes: what this person remembers of the player, newest last, under <see cref="MemoryCap"/>;
        /// "" if nothing.</summary>
        public static string MemoryLine(PersonEntry e, double today)
        {
            if (e == null || e.Last.Count == 0) return "";
            var sb = new StringBuilder("You have spoken with the player before:");
            foreach (Exchange x in e.Last)
            {
                int ago = (int)Math.Max(0, Math.Floor(today - x.Day));
                string when = ago == 0 ? "today" : ago == 1 ? "yesterday" : $"{ago} days ago";
                string part = string.IsNullOrEmpty(x.Asked) ? $" {when} you said \"{x.Answer}\"." : $" {when} they asked \"{x.Asked}\" and you said \"{x.Answer}\".";
                if (sb.Length + part.Length > MemoryCap) break;
                sb.Append(part);
            }
            return sb.ToString();
        }

        // ---------------- the snapshot the providers read ----------------

        /// <summary>One person's notes, as AI Influence's character-notes provider hands them over.</summary>
        public sealed class Resident
        {
            public readonly int Index, Serial;
            public readonly string Name, Notes;
            public Resident(int index, int serial, string name, string notes) { Index = index; Serial = serial; Name = name; Notes = notes ?? ""; }
        }

        /// <summary>Built on the main thread, never changed after; the providers (which AI Influence may call off the main
        /// thread) read whichever snapshot the one reference held when they started. The turn's text is per speaker (their
        /// sight and where), keyed like the notes.</summary>
        public sealed class Snapshot
        {
            public static readonly Snapshot Empty = new Snapshot(0f, new Dictionary<int, Resident>(), new Dictionary<int, string>(), "");
            public readonly float BuiltAt;
            private readonly Dictionary<int, Resident> _byIndex;
            private readonly Dictionary<int, string> _turnByIndex;
            /// <summary>The turn text for a hero or anyone not in the snapshot: the player's own where and sight.</summary>
            public readonly string PlayerTurn;

            public Snapshot(float builtAt, Dictionary<int, Resident> byIndex, Dictionary<int, string> turnByIndex, string playerTurn)
            {
                BuiltAt = builtAt; _byIndex = byIndex; _turnByIndex = turnByIndex; PlayerTurn = playerTurn ?? "";
            }

            public int Count => _byIndex.Count;
            /// <summary>The residents' names (tests: no two the same).</summary>
            public IEnumerable<string> Names { get { foreach (Resident r in _byIndex.Values) if (r.Name != null) yield return r.Name; } }

            /// <summary>The notes for AI Influence's subject id: a resident's, or "" (heroes are AI Influence's own, and an
            /// unknown index gets nothing rather than a stranger's notes).</summary>
            public string NotesFor(string subjectId)
            {
                int i = ResidentIndex(subjectId);
                return i >= 0 && _byIndex.TryGetValue(i, out Resident r) ? r.Notes : "";
            }

            public string NameFor(string subjectId)
            {
                int i = ResidentIndex(subjectId);
                return i >= 0 && _byIndex.TryGetValue(i, out Resident r) ? r.Name : null;
            }

            /// <summary>The turn context for a speaker: their own where and sight if we have it, else the player's.</summary>
            public string TurnFor(string speakerId)
            {
                int i = ResidentIndex(speakerId);
                return i >= 0 && _turnByIndex.TryGetValue(i, out string t) ? t : PlayerTurn;
            }
        }

        /// <summary>Rebuild the snapshot now? Only while a talk is live near the player, at most once a
        /// <see cref="RebuildSeconds"/>, and at once when the talk starts (no snapshot yet for it).</summary>
        public static bool ShouldRebuild(bool talkLive, bool haveForThisTalk, float now, float lastBuilt) =>
            talkLive && (!haveForThisTalk || now - lastBuilt >= RebuildSeconds);

        // ---------------- one voice per person ----------------

        /// <summary>
        /// Who voices a person this session (audit AII-3): once AI Influence has spoken for someone, our voice pack gives them
        /// text only (AI Influence's TTS can't be stopped or pointed at our files, so ours steps back). Whether ours spoke
        /// first is kept so the bridge's notes give AI Influence our voice's persona. Keyed by <see cref="PersonKey"/>; a
        /// removed agent is forgotten so a reused index starts clean. Main thread only.
        /// </summary>
        public sealed class VoiceOwner
        {
            private readonly Dictionary<long, byte> _state = new Dictionary<long, byte>();
            private const byte Ours = 1, Aii = 2;

            public void OursSpoke(long key) { if (!_state.ContainsKey(key)) _state[key] = Ours; }
            public void AiiSpoke(long key) { _state[key] = (byte)((_state.TryGetValue(key, out byte s) ? s : 0) | Aii); }
            public void Forget(long key) => _state.Remove(key);
            public void Clear() => _state.Clear();

            /// <summary>May our pack voice this person? Not once AI Influence has.</summary>
            public bool MayVoiceOurs(long key) => !(_state.TryGetValue(key, out byte s) && (s & Aii) != 0);
            /// <summary>Did our pack voice them first (so AI Influence should be told our voice's persona)?</summary>
            public bool OursFirst(long key) => _state.TryGetValue(key, out byte s) && (s & Ours) != 0;
            public int Count => _state.Count;
        }
    }
}
