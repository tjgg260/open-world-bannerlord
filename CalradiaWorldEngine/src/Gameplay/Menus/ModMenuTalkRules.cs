using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// Mod menu options as talk (mod compatibility workstream 2; switch mod_menus_as_talk; tools/design/MOD_MENUS_AS_TALK.md). Our world skips
    /// the town, castle and village visit menus, so an option another mod adds to them would never be seen. Each row of
    /// ModuleData/ModMenuTalk/mod_menu_talk.tsv names such an option and the kind of person who should offer it; the player asks that person
    /// ("I have other business with you."), picks the option's line, and the option's own code runs, its own condition checked first.
    /// Pure: no game types, so the table and the choice of what a person offers are tested offline (xUnit ModMenuTalkRulesTests).
    /// </summary>
    public static class ModMenuTalkRules
    {
        /// <summary>Who may offer an option.</summary>
        public static class Kinds
        {
            public const string Merchant = "merchant", Notable = "notable", Innkeeper = "innkeeper", Lord = "lord", Guard = "guard", Arena = "arena";
            /// <summary>Added for the mods' own menus (B4 of R-163): the person the option is really about. Quartermaster: the smith or armourer
            /// who stands for a camp's stores. Priest: a preacher. Banker: a merchant notable. Companion and family: the player's own people.</summary>
            public const string Quartermaster = "quartermaster", Priest = "priest", Banker = "banker", Companion = "companion", Family = "family";
            public static readonly string[] All = { Merchant, Notable, Innkeeper, Lord, Guard, Arena, Quartermaster, Priest, Banker, Companion, Family };
        }

        /// <summary>How the option is reached. Run: its code runs from the talk. Menu: its own menu opens over the world for the player to pick
        /// it there (an option whose code needs its menu's context, as the scan or a run shows).</summary>
        public static class Hows
        {
            public const string Run = "run", Menu = "menu";
            /// <summary>The option only leads to a wait: the line sends the player to "pass time" (R-163 B1's verb, one call: ModMenuTalk.PassTime)
            /// and the option's own code does not run. Needs the row's hours.</summary>
            public const string Time = "time";
        }

        /// <summary>Where the option sits: Visit (a settlement menu the world never shows, or one native menu under it), or one of the mods'
        /// own menus: Wait (a wait menu), Event (an answer to something that happened), Camp (a place of the mod's: hideout, port, camp),
        /// Other (any other menu of the mod's own). A blank kind is Visit.</summary>
        public static class RowKinds
        {
            public const string Visit = "visit", Wait = "wait", Event = "event", Camp = "camp", Other = "other";
            public static readonly string[] All = { Visit, Wait, Event, Camp, Other };
        }

        /// <summary>The most hours one "pass time" line asks for (a week).</summary>
        public const int MaxPassHours = 168;

        /// <summary>The visit menus the world never shows (Settlements.SettlementPresence.VisitMenus).</summary>
        public static readonly string[] VisitMenus = { "town", "castle", "village" };

        public sealed class Row
        {
            public string Mod, Menu, Option, Line, Answer, How = Hows.Run, Note, Kind = RowKinds.Visit;
            /// <summary>For how=time: the hours to pass.</summary>
            public int Hours;
            public readonly List<string> Speakers = new List<string>();
            public int LineNo;
            public override string ToString() => $"{Mod}:{Menu}/{Option}";
        }

        public sealed class Table
        {
            public readonly List<Row> Rows = new List<Row>();
            public readonly List<string> Problems = new List<string>();
        }

        public static readonly string[] Columns = { "mod", "menu", "option", "speaker", "line", "answer", "how", "note" };

        /// <summary>
        /// Reads the table: tab-separated, '#' comments, a header row naming the columns (any order; mod, menu, option and speaker needed).
        /// speaker holds one kind or several joined by '|'. line and answer are optional (the option's own text and a stock answer by kind
        /// then). A row with a problem is left out and named in Problems.
        /// </summary>
        public static Table Parse(string text)
        {
            var t = new Table();
            string[] head = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string[] lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                string raw = lines[n];
                if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                string[] p = raw.Split('\t');
                if (head == null)
                {
                    head = p;
                    for (int i = 0; i < head.Length; i++) head[i] = head[i].Trim().ToLowerInvariant();
                    foreach (string need in new[] { "mod", "menu", "option", "speaker" })
                        if (Array.IndexOf(head, need) < 0) t.Problems.Add($"header: no '{need}' column");
                    if (t.Problems.Count > 0) return t;
                    continue;
                }
                string Get(string col)
                {
                    int i = Array.IndexOf(head, col);
                    return i >= 0 && i < p.Length ? p[i].Trim() : "";
                }
                var r = new Row
                {
                    Mod = Get("mod"), Menu = Get("menu"), Option = Get("option"), Line = Get("line"), Answer = Get("answer"),
                    How = Get("how").ToLowerInvariant(), Note = Get("note"), LineNo = n + 1,
                };
                if (r.How.Length == 0) r.How = Hows.Run;
                string kind = Get("kind").ToLowerInvariant();
                if (kind.Length > 0) r.Kind = kind;
                string hours = Get("hours");
                int.TryParse(hours, out r.Hours);
                string bad = null;
                if (r.Mod.Length == 0 || r.Menu.Length == 0 || r.Option.Length == 0) bad = "mod, menu and option are needed";
                else if (r.How != Hows.Run && r.How != Hows.Menu && r.How != Hows.Time) bad = $"how '{r.How}' is not run, menu or time";
                else if (Array.IndexOf(RowKinds.All, r.Kind) < 0) bad = $"kind '{r.Kind}' is not one of {string.Join(", ", RowKinds.All)}";
                else if (r.How == Hows.Time && (r.Hours < 1 || r.Hours > MaxPassHours)) bad = $"how 'time' needs hours from 1 to {MaxPassHours} (got '{hours}')";
                else if (r.How == Hows.Menu && Array.IndexOf(VisitMenus, r.Menu) >= 0) bad = $"how 'menu' on a visit menu ({r.Menu}) would open nothing the world shows";
                foreach (string s in Get("speaker").Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string k = s.Trim().ToLowerInvariant();
                    if (Array.IndexOf(Kinds.All, k) < 0 && !IsModKind(k)) { bad = bad ?? $"speaker '{k}' is not one of {string.Join(", ", Kinds.All)}, nor a mod_ kind"; continue; }
                    if (!r.Speakers.Contains(k)) r.Speakers.Add(k);
                }
                if (bad == null && r.Speakers.Count == 0) bad = "no speaker";
                if (bad == null && !seen.Add(r.Mod + ":" + r.Menu + "/" + r.Option)) bad = $"{r} is in the table twice";   // (two versions of a mod may name the same option: one row each, offered once)
                if (bad != null) { t.Problems.Add($"line {r.LineNo} ({r}): {bad}"); continue; }
                t.Rows.Add(r);
            }
            if (head == null) t.Problems.Add("the table has no header row");
            return t;
        }

        /// <summary>
        /// A kind a compat module defines for one particular person (Fourberie's gang leader: "mod_fourberie_gang"): "mod_", then letters,
        /// digits or underscores. Its test is registered at run time (ModMenuTalk.RegisterKind); a row naming one nobody registered is
        /// never offered.
        /// </summary>
        public static bool IsModKind(string k)
        {
            if (k == null || k.Length <= 4 || !k.StartsWith("mod_", StringComparison.Ordinal)) return false;
            for (int i = 4; i < k.Length; i++)
                if (!(char.IsLetterOrDigit(k[i]) && k[i] < 128 || k[i] == '_')) return false;
            return true;
        }

        /// <summary>
        /// The kinds a person counts as, from native's occupation name (CharacterObject.Occupation.ToString()) and whether they are a hero, a
        /// notable or a lord. A merchant notable is both a notable and a merchant; the player and nobody at all are nothing.
        /// </summary>
        public static List<string> KindsOf(string occupation, bool isHero, bool isNotable, bool isLord) =>
            KindsCore(occupation, isHero, isNotable, isLord, false, false, false);

        /// <summary>As above, and the player's own people: a companion of the player (isCompanion), a hero of the player's clan other than the
        /// player (isFamily). Also the mods' own-menu kinds: a preacher is a priest, a merchant notable a banker, a smith or armourer a quartermaster.</summary>
        public static List<string> KindsOf(string occupation, bool isHero, bool isNotable, bool isLord, bool isCompanion, bool isFamily) =>
            KindsCore(occupation, isHero, isNotable, isLord, isCompanion, isFamily, true);

        private static List<string> KindsCore(string occupation, bool isHero, bool isNotable, bool isLord, bool isCompanion, bool isFamily, bool own)
        {
            var k = new List<string>(2);
            if (isCompanion) k.Add(Kinds.Companion);
            if (isFamily) k.Add(Kinds.Family);
            if (isLord) k.Add(Kinds.Lord);
            if (isNotable) k.Add(Kinds.Notable);
            switch (occupation ?? "")
            {
                case "Tavernkeeper": k.Add(Kinds.Innkeeper); break;
                case "ArenaMaster": k.Add(Kinds.Arena); break;
                case "Merchant": case "GoodsTrader": case "Weaponsmith": case "Armorer": case "HorseTrader": case "Blacksmith": case "ShopWorker": case "Artisan":
                    k.Add(Kinds.Merchant);
                    if (own && (occupation == "Weaponsmith" || occupation == "Armorer" || occupation == "Blacksmith")) k.Add(Kinds.Quartermaster);
                    if (own && isNotable && (occupation == "Merchant" || occupation == "GoodsTrader")) k.Add(Kinds.Banker);
                    break;
                case "Preacher": if (own) k.Add(Kinds.Priest); break;
                case "Guard": case "PrisonGuard":
                    if (!isHero) k.Add(Kinds.Guard);
                    break;
                case "Lord": case "Lady":
                    if (!k.Contains(Kinds.Lord)) k.Add(Kinds.Lord);
                    break;
            }
            return k;
        }

        /// <summary>The most options one person offers at once (the talk's slots).</summary>
        public const int MaxOffered = 12;

        /// <summary>
        /// What a person offers: the rows one of their kinds may offer whose option exists in this game (its mod loaded: exists) and is
        /// available now (available: its own condition and enabled), in table order, at most MaxOffered. Nothing for nobody.
        /// </summary>
        public static List<Row> Offer(IList<Row> rows, ICollection<string> kinds, Func<Row, bool> exists, Func<Row, bool> available) =>
            Offer(rows, kinds, exists, available, true, true);

        /// <summary>
        /// As above, and: ownMenus off (the mod_own_menus_as_talk switch) leaves out every row that is not a visit row; timeVerb off (nothing has
        /// registered the "pass time" call yet) leaves out the how=time rows, which have no other way to run.
        /// </summary>
        public static List<Row> Offer(IList<Row> rows, ICollection<string> kinds, Func<Row, bool> exists, Func<Row, bool> available, bool ownMenus, bool timeVerb)
        {
            var o = new List<Row>();
            if (rows == null || kinds == null || kinds.Count == 0) return o;
            foreach (Row r in rows)
            {
                bool fits = false;
                foreach (string s in r.Speakers) if (kinds.Contains(s)) { fits = true; break; }
                if (!fits) continue;
                if (!ownMenus && r.Kind != RowKinds.Visit) continue;
                if (!timeVerb && r.How == Hows.Time) continue;
                if (!exists(r) || !available(r)) continue;
                bool same = false;   // the same option named by two versions of a mod: offered once
                foreach (Row x in o) if (x.Menu == r.Menu && x.Option == r.Option) { same = true; break; }
                if (same) continue;
                o.Add(r);
                if (o.Count >= MaxOffered) break;
            }
            return o;
        }

        private static readonly Dictionary<string, string[]> StockAnswers = new Dictionary<string, string[]>
        {
            [Kinds.Merchant] = new[] { "Of course. Let's see to it.", "Certainly. This way." },
            [Kinds.Notable] = new[] { "Very well. I'll see it done.", "Let's speak of it, then." },
            [Kinds.Innkeeper] = new[] { "Aye, I can see to that.", "Right you are." },
            [Kinds.Lord] = new[] { "Very well.", "Let us see to it." },
            [Kinds.Guard] = new[] { "As you wish.", "Go on, then." },
            [Kinds.Arena] = new[] { "Right. Let's get you set up.", "Aye, that can be arranged." },
            [Kinds.Quartermaster] = new[] { "Aye, I'll see to it.", "Right. Come by the stores." },
            [Kinds.Priest] = new[] { "As the faith asks. Let us begin.", "Peace be with you. Come." },
            [Kinds.Banker] = new[] { "Of course. Let me see your account.", "A sound thought. Let us look at the books." },
            [Kinds.Companion] = new[] { "Right away.", "Say the word and it is done." },
            [Kinds.Family] = new[] { "Of course. Let us see to it.", "Yes. Let us talk of it." },
        };

        /// <summary>The person's answer: the row's own, else a stock one for the first kind the person and the row share, picked by seed.</summary>
        public static string AnswerFor(Row r, ICollection<string> kinds, int seed)
        {
            if (!string.IsNullOrEmpty(r.Answer)) return r.Answer;
            string kind = r.Speakers[0];
            foreach (string s in r.Speakers) if (kinds != null && kinds.Contains(s)) { kind = s; break; }
            string[] a = StockAnswers.TryGetValue(kind, out string[] own) ? own : StockAnswers[Kinds.Notable];   // (a mod_ kind: a notable's words)
            return a[(int)((uint)seed % (uint)a.Length)];
        }
    }
}
