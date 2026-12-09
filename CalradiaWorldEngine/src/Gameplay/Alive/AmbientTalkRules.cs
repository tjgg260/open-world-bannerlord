using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // The rules of ambient talk (R-94, tools/design/AMBIENT_TALK.md; battle_settings ambient_talk), with no game types so the offline
    // tests (tools/tests) compile this file as it is: the line table and its conditions, who may speak which set, how often, no
    // repeats, distance and priority, and what stops a scene. AmbientTalk (the mission logic) feeds it people and the world's tags
    // and plays what it decides. Keep TaleWorlds out of this file.

    public enum TalkKind { Convo, Bark, Hawk }

    /// <summary>One written line: a row of ModuleData/ambient_talk.tsv.</summary>
    public sealed class TalkLine
    {
        public string Set;
        public TalkKind Kind;
        /// <summary>open, body, close (a conversation's parts) or line (a bark or a hawker's call).</summary>
        public string Part;
        /// <summary>'A' or 'B' for a body line; the opener is said by the one who does not say the first body line, the closer by the
        /// one who did not say the last.</summary>
        public char Speaker;
        /// <summary>Who may say it (a body line: its speaker's roles, from the set's "A/B" column).</summary>
        public string[] Roles;
        public TalkCondition When;
        public string Text;
        /// <summary>The clip key (VoiceLines.Key's form: "cwe_v_" + SHA-1 8 hex of the words, lower case).</summary>
        public string Key;
        /// <summary>A frame's parts (words and slots, AmbientTalkFrames), null for a plain line.</summary>
        public List<TalkPart> Parts;
        /// <summary>A frame's fact kind (its condition's one fact_ tag without the prefix), null for a plain line.</summary>
        public string FactKind;
        public override string ToString() => $"{Set}/{Part}{(Speaker != '\0' ? "/" + Speaker : "")}: {Text}";
    }

    /// <summary>A conversation's body (its lines in order) or a pool of barks.</summary>
    public sealed class TalkSet
    {
        public string Id;
        public TalkKind Kind;
        public string[] RolesA, RolesB;
        public TalkCondition When;
        public readonly List<TalkLine> Lines = new List<TalkLine>();
    }

    /// <summary>
    /// A line's condition over the world's tags: tokens separated by spaces must all hold; a token "a|b" holds if either does;
    /// "!a" holds if a does not. Empty or "-": always.
    /// </summary>
    public sealed class TalkCondition
    {
        private readonly string[][] _any;
        private readonly bool[][] _not;
        public readonly string Source;
        public static readonly TalkCondition Always = new TalkCondition("");

        public TalkCondition(string source)
        {
            Source = (source ?? "").Trim();
            if (Source == "-") Source = "";
            string[] tokens = Source.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            _any = new string[tokens.Length][];
            _not = new bool[tokens.Length][];
            for (int i = 0; i < tokens.Length; i++)
            {
                string[] alts = tokens[i].Split('|');
                _any[i] = new string[alts.Length];
                _not[i] = new bool[alts.Length];
                for (int j = 0; j < alts.Length; j++)
                {
                    string a = alts[j].Trim().ToLowerInvariant();
                    _not[i][j] = a.StartsWith("!");
                    _any[i][j] = _not[i][j] ? a.Substring(1) : a;
                }
            }
        }

        public bool Holds(ICollection<string> tags)
        {
            for (int i = 0; i < _any.Length; i++)
            {
                bool ok = false;
                for (int j = 0; j < _any[i].Length && !ok; j++) ok = tags.Contains(_any[i][j]) != _not[i][j];
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>Whether a tag the condition asks for (not "!") is news and true now: such a set is weighted up.</summary>
        public bool NamesTrueNews(ICollection<string> tags) => NewsWeight(tags) > 1;

        /// <summary>How loud the condition's true news is (AmbientTalkRules.NewsWeights: the gravest of its true news tags), 1 for none.</summary>
        public int NewsWeight(ICollection<string> tags)
        {
            int w = 1;
            for (int i = 0; i < _any.Length; i++)
                for (int j = 0; j < _any[i].Length; j++)
                    if (!_not[i][j] && AmbientTalkRules.NewsWeights.TryGetValue(_any[i][j], out int k) && k > w && tags.Contains(_any[i][j])) w = k;
            return w;
        }

        /// <summary>Whether the condition asks (not "!") for one of these tags that is true now.</summary>
        public bool NamesTrue(HashSet<string> among, ICollection<string> tags)
        {
            for (int i = 0; i < _any.Length; i++)
                for (int j = 0; j < _any[i].Length; j++)
                    if (!_not[i][j] && among.Contains(_any[i][j]) && tags.Contains(_any[i][j])) return true;
            return false;
        }

        public IEnumerable<string> Tags()
        {
            for (int i = 0; i < _any.Length; i++)
                for (int j = 0; j < _any[i].Length; j++) yield return _any[i][j];
        }
    }

    /// <summary>The line table: sets of conversation bodies, openers, closers and barks.</summary>
    public sealed class TalkTable
    {
        public readonly List<TalkSet> Bodies = new List<TalkSet>();
        public readonly List<TalkLine> Openers = new List<TalkLine>();
        public readonly List<TalkLine> Closers = new List<TalkLine>();
        public readonly List<TalkLine> Barks = new List<TalkLine>();
        public readonly List<TalkLine> All = new List<TalkLine>();
        public readonly List<string> Problems = new List<string>();

        public const string Header = "set\tkind\tpart\tspeaker\troles\twhen\ttext";

        /// <summary>Reads the TSV (a header line, then rows; '#' lines and blank lines skipped). Problems are listed, not thrown.</summary>
        public static TalkTable Parse(string tsv)
        {
            var t = new TalkTable();
            var sets = new Dictionary<string, TalkSet>();
            string[] rows = (tsv ?? "").Replace("\r", "").Split('\n');
            bool header = false;
            for (int n = 0; n < rows.Length; n++)
            {
                string raw = rows[n];
                if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#")) continue;
                if (!header) { header = true; if (raw.Trim() != Header) t.Problems.Add($"line {n + 1}: header is not \"{Header}\""); continue; }
                string[] c = raw.Split('\t');
                if (c.Length != 7) { t.Problems.Add($"line {n + 1}: {c.Length} columns, not 7"); continue; }
                string set = c[0].Trim(), kind = c[1].Trim().ToLowerInvariant(), part = c[2].Trim().ToLowerInvariant(), sp = c[3].Trim().ToUpperInvariant(), roles = c[4].Trim(), text = c[6].Trim();
                TalkKind k;
                if (kind == "convo") k = TalkKind.Convo;
                else if (kind == "bark") k = TalkKind.Bark;
                else if (kind == "hawk") k = TalkKind.Hawk;
                else { t.Problems.Add($"line {n + 1}: kind \"{kind}\""); continue; }
                if (text.Length == 0) { t.Problems.Add($"line {n + 1}: no text"); continue; }
                var line = new TalkLine { Set = set, Kind = k, Part = part, When = new TalkCondition(c[5]), Text = text, Key = Key(text) };
                if (!Frame(line, part, n + 1, t.Problems)) continue;
                if (k == TalkKind.Convo && part == "body")
                {
                    if (sp != "A" && sp != "B") { t.Problems.Add($"line {n + 1}: a body line's speaker is A or B, not \"{sp}\""); continue; }
                    line.Speaker = sp[0];
                    string[] ab = roles.Split('/');
                    if (ab.Length != 2) { t.Problems.Add($"line {n + 1}: a body line's roles are \"A roles/B roles\""); continue; }
                    if (!sets.TryGetValue(set, out TalkSet s))
                    {
                        s = new TalkSet { Id = set, Kind = k, RolesA = SplitRoles(ab[0]), RolesB = SplitRoles(ab[1]), When = line.When };
                        sets[set] = s;
                        t.Bodies.Add(s);
                    }
                    else if (s.When.Source != line.When.Source) t.Problems.Add($"line {n + 1}: set {set}'s lines must share one condition");
                    line.Roles = line.Speaker == 'A' ? s.RolesA : s.RolesB;
                    s.Lines.Add(line);
                }
                else if (k == TalkKind.Convo && (part == "open" || part == "close"))
                {
                    line.Roles = SplitRoles(roles);
                    (part == "open" ? t.Openers : t.Closers).Add(line);
                }
                else if (k != TalkKind.Convo && part == "line")
                {
                    line.Roles = SplitRoles(roles);
                    t.Barks.Add(line);
                }
                else { t.Problems.Add($"line {n + 1}: part \"{part}\" for kind {kind}"); continue; }
                t.All.Add(line);
            }
            var seen = new Dictionary<string, string>();
            foreach (TalkLine l in t.All)
            {
                if (seen.TryGetValue(l.Key, out string other) && other != l.Text) t.Problems.Add($"two texts share a key: \"{other}\" / \"{l.Text}\"");
                seen[l.Key] = l.Text;
                foreach (string tag in l.When.Tags())
                    if (!AmbientTalkRules.KnownTags.Contains(tag)) t.Problems.Add($"{l}: unknown tag \"{tag}\"");
                foreach (string r in l.Roles)
                    if (!AmbientTalkRules.KnownRoles.Contains(r)) t.Problems.Add($"{l}: unknown role \"{r}\"");
            }
            foreach (TalkSet s in t.Bodies)
            {
                if (s.Lines.Count < 2) t.Problems.Add($"set {s.Id}: a conversation body needs two lines or more");
                if (s.Lines[0].FactKind != null && !s.Lines.Exists(l => l.Parts != null)) t.Problems.Add($"set {s.Id}: a fact_ set names its news: at least one line with a slot");
            }
            foreach (TalkLine l in t.All)
                foreach (string tag in l.When.Tags())
                    if (l.When.Source.Contains("!" + tag) && System.Text.RegularExpressions.Regex.IsMatch(l.When.Source, @"(^|[\s|])" + tag + @"($|[\s|])"))
                        t.Problems.Add($"{l}: \"{tag}\" and \"!{tag}\" clash in one condition");
            return t;
        }

        /// <summary>A line with slots is a frame: its slots end their clauses, its condition names exactly one fact_ tag, and that fact
        /// can fill every slot (AmbientTalkFrames). A line without slots names no fact_ tag. Openers and closers have none.</summary>
        private static bool Frame(TalkLine line, string part, int row, List<string> problems)
        {
            var found = new List<string>();
            List<TalkPart> parts = TalkFrames.Split(line.Text, found);
            string fact = null;
            int facts = 0;
            foreach (string tag in line.When.Tags())
                if (tag.StartsWith("fact_", StringComparison.Ordinal)) { facts++; fact = tag.Substring(5); }
            if (parts == null)
            {
                if (facts == 0) return true;
                // a reply in a framed conversation ("Gods help them.") shares the set's fact without a slot of its own
                if (part == "body" && facts == 1 && TalkFrames.SlotsOf.ContainsKey(fact)) { line.FactKind = fact; return true; }
                problems.Add($"line {row}: a fact_ tag on a {part} line with no slot (it needs a {{place}}, {{kingdom}} or {{when}}): {line.Text}");
                return false;
            }
            foreach (string f in found) problems.Add($"line {row}: {f}");
            if (found.Count > 0) return false;
            if (part == "open" || part == "close") { problems.Add($"line {row}: openers and closers have no slots: {line.Text}"); return false; }
            if (facts != 1 || !TalkFrames.SlotsOf.ContainsKey(fact)) { problems.Add($"line {row}: a frame names exactly one known fact_ tag ({facts}): {line.Text}"); return false; }
            foreach (TalkPart p in parts)
                if (p.IsSlot && !TalkFrames.SlotsOf[fact].Contains(p.Slot)) { problems.Add($"line {row}: a {fact} fact cannot fill {{{p.Slot}}}: {line.Text}"); return false; }
            bool words = false;
            foreach (TalkPart p in parts) if (!p.IsSlot) words = true;
            if (!words) { problems.Add($"line {row}: a frame has words of its own, not only slots: {line.Text}"); return false; }
            line.Parts = parts;
            line.FactKind = fact;
            return true;
        }

        private static string[] SplitRoles(string s) => s.ToLowerInvariant().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>VoiceLines.Key's twin (tools/voice/voice_pack.py voice_key): the clip key of a line's words.</summary>
        public static string Key(string rendered)
        {
            string t = rendered ?? "";
            t = Regex.Replace(t, @"^\{=[^}]*\}", "");
            t = Regex.Replace(t, "<[^>]*>", "");
            t = string.Join(" ", t.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(t));
                var sb = new StringBuilder("cwe_v_", 14);
                for (int i = 0; i < 4; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }

    /// <summary>Someone who might speak, as the mission logic sees them this second (a struct list it refills without allocating).</summary>
    public struct TalkPerson
    {
        /// <summary>A stable id for the person (the agent's index): cooldowns and "one scene at a time" are kept by it.</summary>
        public int Id;
        public string Role;
        /// <summary>What the person does (SpeakerTrades: peasant, townsman, caravan, soldier, clergy, entertainer), null when line_fit is off: every set fits.</summary>
        public string Trade;
        /// <summary>The voice this person speaks with (VoiceLines' choice), null if the pack has none for them: they stay silent.</summary>
        public string Voice;
        public float X, Y;
        public float Dist;
        /// <summary>In front of the player (within 100 degrees of where they walk or look).</summary>
        public bool InFront;
        /// <summary>Faces the player (the player within 110 degrees of their look): people speak to whom they see.</summary>
        public bool FacesPlayer;
        /// <summary>Free to talk: standing, not in a conversation, a fight, or another system's scene.</summary>
        public bool Free;
        /// <summary>At a work site (WorkLife: using a work spot): a gang's people stand farther apart than a market pair and talk while they work.</summary>
        public bool AtWork;
        /// <summary>Walking in a settlement (D107): free only to remark in passing (PassingBarks), never to start a conversation.</summary>
        public bool Walking;
    }

    /// <summary>One thing to say: who says which line.</summary>
    public struct TalkTurn
    {
        public int Person;
        public TalkLine Line;
    }

    /// <summary>A planned scene: a conversation (two people, turns in order) or a bark (one turn).</summary>
    public sealed class TalkScene
    {
        public TalkKind Kind;
        public string SetId;
        public int A = -1, B = -1;
        public readonly List<TalkTurn> Turns = new List<TalkTurn>();
        public bool News;
        /// <summary>Both at work: they keep working (nobody turns to the other) and may stand farther apart.</summary>
        public bool AtWork;
        /// <summary>A bark by someone walking past (D107): they keep walking, turn their head to the player, and the voice goes with them.</summary>
        public bool Passing;
        /// <summary>The fact a framed scene speaks of (its names fill the slots), or null.</summary>
        public TalkFact Fact;
        public override string ToString() => $"{Kind} {SetId} ({A}{(B >= 0 ? "+" + B : "")}, {Turns.Count} lines{(News ? ", news" : "")})";
    }

    /// <summary>What may stop a scene at once (AMBIENT_TALK.md section 3, "Ducking").</summary>
    public struct TalkDuck
    {
        /// <summary>InInterior: an interior other than a tavern (a tavern has talk of its own). PlaceChanged: the player went
        /// through a door, into or out of a settlement, since the scene began.</summary>
        public bool InConversation, InCombat, ScreenOpen, Paused, InInterior, PlaceChanged;

        public string Reason =>
            InConversation ? "a conversation" : InCombat ? "combat" : ScreenOpen ? "a screen" : Paused ? "paused" :
            InInterior ? "an interior" : PlaceChanged ? "the place changed" : null;
    }

    /// <summary>
    /// The director: given the people and tags of this second, plans at most one conversation and at most one bark, keeps the
    /// cooldowns and the no-repeat memory, and says when a playing scene must end. Times are seconds of play (the mission's clock).
    /// </summary>
    public sealed class AmbientTalkRules
    {
        /// <summary>Tags a condition may name (AMBIENT_TALK.md section 4).</summary>
        public static readonly HashSet<string> KnownTags = new HashSet<string>
        {
            "war", "peace", "siege", "battle", "raid", "famine", "unrest", "riot", "prosper", "poor", "festival",
            "rain", "snow", "clear", "hot", "cold", "morning", "day", "evening", "night", "market",
            "fame0", "fame1", "fame2", "fame3", "crime", "noble", "armed", "mounted", "stranger", "local", "female", "male",
            // the place: a town's streets, its tavern, the road outside settlements, a village, a castle, a town with a harbour
            "street", "tavern", "road", "village", "castle", "port",
            // the valley's places (VALLEY_SOUND_TALK.md): near a furlong's gang, a vine or olive plot's gang, a flock, a mill, an inn or alehouse yard
            "field", "vines", "pasture", "mill", "inn",
            // "anywhere": a line that fits any place (weather, children, the news, a greeting), true everywhere (AmbientTalk.RefreshValley adds it)
            "anywhere",
            // the season of the year (WorkCalendar.Season): the land's work and talk change with it
            "spring", "summer", "autumn", "winter",
            // R-148 (PlanReaction): the reaction answers the player's greeting, and that greeting was the rough one; never true in passing
            "answer", "threatened",
            // a frame's fact (AmbientTalkFrames): true only while a scene is bound to such a fact the town has heard
            "ours", "ourlord", "lady", "fact_war", "fact_peace", "fact_siege", "fact_battle", "fact_raid", "fact_taken", "fact_death", "fact_marriage", "fact_deed", "fact_famine",
            // a line said only as the answer to the player's "What news?" (news_ask, Knowledge/NewsTellRules): never true in passing
            "tell",
        };

        /// <summary>The cultures with a line table (ModuleData/AmbientTalk/&lt;culture id&gt;.tsv).</summary>
        public static readonly string[] Cultures = { "vlandia", "empire", "sturgia", "battania", "khuzait", "aserai", "nord" };

        /// <summary>The world's news and how loud it is: a set (or bark) that names one of these, true now, weighs this much against small
        /// talk's 1. The graver the news, the more a town talks of little else (a siege or a famine: six to one).</summary>
        public static readonly Dictionary<string, int> NewsWeights = new Dictionary<string, int>
        {
            ["siege"] = 6, ["famine"] = 6, ["riot"] = 6, ["battle"] = 5, ["raid"] = 5, ["war"] = 4, ["unrest"] = 4, ["festival"] = 4,
            ["crime"] = 3, ["fame3"] = 3, ["fame2"] = 2,
            // a frame bound to a fact speaks of that fact by name: as loud as its news
            ["fact_siege"] = 6, ["fact_taken"] = 6, ["fact_famine"] = 6, ["fact_battle"] = 5, ["fact_raid"] = 5, ["fact_war"] = 4,
            ["fact_death"] = 4, ["fact_deed"] = 4, ["fact_peace"] = 3, ["fact_marriage"] = 3,
        };

        public static readonly HashSet<string> NewsTags = new HashSet<string>(NewsWeights.Keys);

        /// <summary>Places with talk of their own: there, a body or a bark must be written for the place (name it), so the street's
        /// "Shouldn't you be indoors?" is never said in a tavern nor a market call on the road. Openers and closers go anywhere.</summary>
        public static readonly HashSet<string> OwnPlaces = new HashSet<string> { "tavern", "road", "village", "field", "vines", "pasture", "mill", "inn", "anywhere" };

        /// <summary>A line or set fits the place: in a street (or a castle) anything its condition allows; in a place of OwnPlaces,
        /// only what names it.</summary>
        public static bool PlaceFits(TalkCondition when, ICollection<string> tags)
        {
            bool own = false;
            foreach (string p in OwnPlaces) if (p != "anywhere" && tags.Contains(p)) { own = true; break; }   // ("anywhere" is always true: it makes no place of its own)
            return !own || when.NamesTrue(OwnPlaces, tags);
        }

        public static readonly HashSet<string> KnownRoles = new HashSet<string> { "towns", "merchant", "guard", "keeper", "any" };

        // Distances (metres) and times (seconds), AMBIENT_TALK.md sections 3 and 5.
        /// <summary>Two at work stand at their spots, a ring's width apart: this far still counts as together (and ends the scene beyond it).</summary>
        public float WorkPairMetres = 10f;
        public float PairMetres = 5f, ConvoStartMin = 4f, ConvoStartMax = 22f, HearMax = 25f, SubtitleMax = 12f;
        public float BarkWalk = 5f, BarkRide = 8f, HawkMax = 15f, BarkQuietNearConvo = 15f;
        public float ConvoGapMin = 25f, ConvoGapMax = 50f, BarkGapMin = 15f, BarkGapMax = 30f, HawkGapMin = 30f, HawkGapMax = 60f;
        public float PersonBarkCooldown = 600f, PersonSceneCooldown = 180f, SetFresh = 3600f, LineFresh = 1800f;
        public int MaxPairsTried = 6;
        /// <summary>Percent (ambient_talk_rate): 100 as designed, 50 half as often, 0 nothing.</summary>
        public int Rate = 100;
        /// <summary>ambient_talk_passing (D107): someone walking past who faces the player within bark reach may remark in passing.
        /// Off, a walker in a settlement is never free (the pre-D107 rule), so nothing changes.</summary>
        public bool PassingBarks;

        private readonly Random _rng;
        private readonly TalkTable _table;
        private readonly Dictionary<string, double> _setHeard = new Dictionary<string, double>();
        private readonly Dictionary<string, double> _lineHeard = new Dictionary<string, double>();
        private readonly Dictionary<int, double> _personScene = new Dictionary<int, double>();
        private readonly Dictionary<int, double> _personBark = new Dictionary<int, double>();
        private readonly Dictionary<int, double> _hawkNext = new Dictionary<int, double>();
        private double _nextConvo, _nextBark;
        // Scratch lists, reused (no allocation in the steady state but for a planned scene).
        private readonly List<TalkSet> _sets = new List<TalkSet>();
        private readonly List<int> _weights = new List<int>();
        private readonly List<TalkLine> _pool = new List<TalkLine>();
        private readonly List<long> _pairs = new List<long>();

        /// <summary>What the town has heard, most important first (the mission logic refills it), and the names table: frames take
        /// their fillers from these. Empty or null: frames are not said.</summary>
        public IList<TalkFact> Facts;
        public TalkNames Names;
        private readonly HashSet<string> _withFact = new HashSet<string>();
        private readonly List<TalkFact> _setFacts = new List<TalkFact>();

        /// <summary>The tags with a fact's tag added (a scratch set, refilled).</summary>
        private ICollection<string> WithFact(ICollection<string> tags, TalkFact f)
        {
            _withFact.Clear();
            foreach (string t in tags) _withFact.Add(t);
            _withFact.Add("fact_" + f.Kind);
            if (f.Ours) _withFact.Add("ours");
            if (f.OurLord) _withFact.Add("ourlord");
            if (f.Lady) _withFact.Add("lady");
            return _withFact;
        }

        /// <summary>The first fact (most important first) a frame set can be said about by these two voices, or null.</summary>
        private TalkFact FactFor(TalkSet s, string voiceA, string voiceB, ICollection<string> tags, Func<string, string, bool> hasClip)
        {
            if (Facts == null || Names == null) return null;
            string kind = s.Lines[0].FactKind;
            foreach (TalkFact f in Facts)
            {
                if (f.Kind != kind || !s.When.Holds(WithFact(tags, f)) || !PlaceFits(s.When, _withFact)) continue;
                bool ok = true;
                foreach (TalkLine l in s.Lines)
                    if (!TalkFrames.CanSay(l, l.Speaker == 'A' ? voiceA : voiceB, f, Names, hasClip)) { ok = false; break; }
                if (ok) return f;
            }
            return null;
        }

        public TalkScene Convo { get; private set; }
        public TalkScene Bark { get; private set; }
        public int ConvosPlanned, BarksPlanned;

        public AmbientTalkRules(TalkTable table, int seed = 94)
        {
            _table = table;
            _rng = new Random(seed);
        }

        /// <summary>Night and rain halve the chances (gaps doubled), as does a low rate.</summary>
        public float Pace(ICollection<string> tags)
        {
            float p = Rate / 100f;
            if (tags.Contains("night")) p *= 0.5f;
            if (tags.Contains("rain") || tags.Contains("snow")) p *= 0.5f;
            if (tags.Contains("poor")) p *= 0.5f;
            return p;
        }

        private float Gap(float min, float max, float pace) => (float)(min + _rng.NextDouble() * (max - min)) / Math.Max(pace, 0.05f);

        public bool LineFreshAt(TalkLine l, double now) => !_lineHeard.TryGetValue(l.Key, out double t) || now - t >= LineFresh;
        public bool SetFreshAt(string set, double now) => !_setHeard.TryGetValue(set, out double t) || now - t >= SetFresh;

        private static bool RoleFits(string[] roles, string role)
        {
            for (int i = 0; i < roles.Length; i++) if (roles[i] == "any" || roles[i] == role) return true;
            return false;
        }

        private bool PersonFree(TalkPerson p, double now) => p.Free && !p.Walking && p.Voice != null && (!_personScene.TryGetValue(p.Id, out double t) || now - t >= PersonSceneCooldown);

        /// <summary>
        /// A conversation to start now, or null: none playing, the gap since the last one passed, a free pair standing within
        /// PairMetres of each other, ConvoStartMin-ConvoStartMax from the player and in front, a set whose roles and condition fit,
        /// fresh, and every line voiced in its speaker's voice (hasClip(voice, key)).
        /// </summary>
        public TalkScene PlanConvo(double now, IList<TalkPerson> people, ICollection<string> tags, Func<string, string, bool> hasClip)
        {
            if (Convo != null || Rate <= 0 || now < _nextConvo) return null;
            _pairs.Clear();
            for (int i = 0; i < people.Count; i++)
            {
                TalkPerson a = people[i];
                if (!PersonFree(a, now) || !a.InFront || a.Dist < ConvoStartMin || a.Dist > ConvoStartMax) continue;
                for (int j = 0; j < people.Count; j++)
                {
                    if (j == i) continue;
                    TalkPerson b = people[j];
                    if (b.Id == a.Id || !PersonFree(b, now) || b.Dist > ConvoStartMax + WorkPairMetres) continue;
                    float dx = a.X - b.X, dy = a.Y - b.Y;
                    float together = a.AtWork && b.AtWork ? WorkPairMetres : PairMetres;
                    if (dx * dx + dy * dy > together * together) continue;
                    // nearer pairs first: the key sorts by the pair's nearer distance (cm), then the indices
                    long d = (long)(Math.Min(a.Dist, b.Dist) * 100f);
                    _pairs.Add((d << 32) | ((long)i << 16) | (long)j);
                }
            }
            if (_pairs.Count == 0) return null;
            _pairs.Sort();
            int tried = 0;
            for (int n = 0; n < _pairs.Count && tried < MaxPairsTried; n++)
            {
                int i = (int)((_pairs[n] >> 16) & 0xFFFF), j = (int)(_pairs[n] & 0xFFFF);
                tried++;
                TalkScene s = TryPair(people[i], people[j], now, tags, hasClip);
                if (s == null) continue;
                Convo = s;
                ConvosPlanned++;
                _setHeard[s.SetId] = now;
                _personScene[s.A] = now;
                _personScene[s.B] = now;
                return s;
            }
            return null;
        }

        private TalkScene TryPair(TalkPerson a, TalkPerson b, double now, ICollection<string> tags, Func<string, string, bool> hasClip)
        {
            _sets.Clear();
            _weights.Clear();
            _setFacts.Clear();
            int total = 0;
            foreach (TalkSet s in _table.Bodies)
            {
                if (!RoleFits(s.RolesA, a.Role) || !RoleFits(s.RolesB, b.Role) || !SpeakerTrades.Fits(s.Id, a.Trade) || !SpeakerTrades.Fits(s.Id, b.Trade) || !SetFreshAt(s.Id, now)) continue;
                TalkFact fact = null;
                int w;
                if (s.Lines[0].FactKind != null)
                {
                    bool fresh = true;
                    foreach (TalkLine l in s.Lines) if (!LineFreshAt(l, now)) { fresh = false; break; }
                    if (!fresh || (fact = FactFor(s, a.Voice, b.Voice, tags, hasClip)) == null) continue;
                    w = s.When.NewsWeight(WithFact(tags, fact));
                }
                else
                {
                    if (!s.When.Holds(tags) || !PlaceFits(s.When, tags)) continue;
                    bool ok = true;
                    foreach (TalkLine l in s.Lines)
                    {
                        string v = l.Speaker == 'A' ? a.Voice : b.Voice;
                        if (!LineFreshAt(l, now) || !hasClip(v, l.Key)) { ok = false; break; }
                    }
                    if (!ok) continue;
                    w = s.When.NewsWeight(tags);
                }
                _sets.Add(s);
                _setFacts.Add(fact);
                _weights.Add(w);
                total += w;
            }
            if (_sets.Count == 0) return null;
            int roll = _rng.Next(total), k = 0;
            while (roll >= _weights[k]) { roll -= _weights[k]; k++; }
            TalkSet body = _sets[k];
            TalkFact bound = _setFacts[k];
            var scene = new TalkScene { Kind = TalkKind.Convo, SetId = body.Id, A = a.Id, B = b.Id, Fact = bound, AtWork = a.AtWork && b.AtWork,
                                        News = bound != null || body.When.NamesTrueNews(tags) };
            // The opener is the other one's: the one who does not say the body's first line greets, and the first line answers.
            TalkPerson opener = body.Lines[0].Speaker == 'A' ? b : a;
            TalkLine open = PickLine(_table.Openers, opener.Role, opener.Trade, opener.Voice, now, tags, hasClip, null);
            if (open != null) scene.Turns.Add(new TalkTurn { Person = opener.Id, Line = open });
            foreach (TalkLine l in body.Lines) scene.Turns.Add(new TalkTurn { Person = l.Speaker == 'A' ? a.Id : b.Id, Line = l });
            bool lastA = body.Lines[body.Lines.Count - 1].Speaker == 'A';
            TalkPerson closer = lastA ? b : a;
            TalkLine close = PickLine(_table.Closers, closer.Role, closer.Trade, closer.Voice, now, tags, hasClip, null);
            if (close != null) scene.Turns.Add(new TalkTurn { Person = closer.Id, Line = close });
            return scene;
        }

        private TalkLine PickLine(List<TalkLine> from, string role, string trade, string voice, double now, ICollection<string> tags, Func<string, string, bool> hasClip, TalkKind? kind) =>
            PickLine(from, role, trade, voice, now, tags, hasClip, kind, out _);

        /// <summary>onlySet: a reaction's bark (R-148) picks from that set alone; otherwise the react_ sets are never picked (they are said
        /// only as someone reacts to the player, PlanReaction).</summary>
        private TalkLine PickLine(List<TalkLine> from, string role, string trade, string voice, double now, ICollection<string> tags, Func<string, string, bool> hasClip, TalkKind? kind, out TalkFact fact, string onlySet = null)
        {
            _pool.Clear();
            _weights.Clear();
            _setFacts.Clear();
            int total = 0;
            fact = null;
            foreach (TalkLine l in from)
            {
                if (onlySet != null ? l.Set != onlySet : l.Set != null && l.Set.StartsWith(ReactPrefix, StringComparison.Ordinal)) continue;
                if ((kind != null && l.Kind != kind.Value) || !RoleFits(l.Roles, role) || !SpeakerTrades.Fits(l.Set, trade) || !LineFreshAt(l, now)) continue;
                TalkFact f = null;
                int w;
                if (l.FactKind != null)
                {
                    if (Facts == null || Names == null) continue;
                    foreach (TalkFact c in Facts)
                    {
                        if (c.Kind != l.FactKind || !l.When.Holds(WithFact(tags, c)) || !PlaceFits(l.When, _withFact) || !TalkFrames.CanSay(l, voice, c, Names, hasClip)) continue;
                        f = c;
                        break;
                    }
                    if (f == null) continue;
                    w = l.When.NewsWeight(WithFact(tags, f));
                }
                else
                {
                    if (!l.When.Holds(tags) || !hasClip(voice, l.Key)) continue;
                    if (kind != null && !PlaceFits(l.When, tags)) continue;   // a bark or call fits the place; openers and closers (kind null) go anywhere
                    w = l.When.NewsWeight(tags);
                }
                _pool.Add(l);
                _setFacts.Add(f);
                _weights.Add(w);
                total += w;
            }
            if (_pool.Count == 0) return null;
            int roll = _rng.Next(total), k = 0;
            while (roll >= _weights[k]) { roll -= _weights[k]; k++; }
            fact = _setFacts[k];
            return _pool[k];
        }

        /// <summary>
        /// A bark or a hawker's call to play now, or null. A bark: someone free who faces the player within BarkWalk (BarkRide on
        /// a horse), not barked at the player in PersonBarkCooldown, nearest first. A hawker: a merchant within HawkMax on a market
        /// or by day, at their own pace. Never while a conversation line plays within BarkQuietNearConvo (convoNear).
        /// </summary>
        public TalkScene PlanBark(double now, IList<TalkPerson> people, ICollection<string> tags, Func<string, string, bool> hasClip, bool convoNear)
        {
            if (Bark != null || Rate <= 0 || convoNear || now < _nextBark) return null;
            float reach = tags.Contains("mounted") ? BarkRide : BarkWalk;
            int best = -1;
            for (int i = 0; i < people.Count; i++)
            {
                TalkPerson p = people[i];
                if (!p.Free || p.Voice == null || !p.FacesPlayer || p.Dist > reach) continue;
                if (p.Walking && !PassingBarks) continue;
                if (_personBark.TryGetValue(p.Id, out double t) && now - t < PersonBarkCooldown) continue;
                if (Convo != null && (p.Id == Convo.A || p.Id == Convo.B)) continue;
                if (best < 0 || p.Dist < people[best].Dist) best = i;
            }
            TalkScene s = null;
            if (best >= 0)
            {
                TalkPerson p = people[best];
                TalkLine l = PickLine(_table.Barks, p.Role, p.Trade, p.Voice, now, tags, hasClip, TalkKind.Bark, out TalkFact bf);
                if (l != null)
                {
                    s = new TalkScene { Kind = TalkKind.Bark, SetId = l.Set, A = p.Id, Fact = bf, News = bf != null || l.When.NamesTrueNews(tags), Passing = p.Walking };
                    s.Turns.Add(new TalkTurn { Person = p.Id, Line = l });
                    _personBark[p.Id] = now;
                }
            }
            if (s == null && (tags.Contains("market") || tags.Contains("day") || tags.Contains("morning")))
            {
                for (int i = 0; i < people.Count && s == null; i++)
                {
                    TalkPerson p = people[i];
                    if (p.Role != "merchant" || p.Voice == null || !p.Free || p.Walking || p.Dist > HawkMax) continue;
                    if (_hawkNext.TryGetValue(p.Id, out double t) && now < t) continue;
                    TalkLine l = PickLine(_table.Barks, p.Role, p.Trade, p.Voice, now, tags, hasClip, TalkKind.Hawk);
                    if (l == null) continue;
                    s = new TalkScene { Kind = TalkKind.Hawk, SetId = l.Set, A = p.Id };
                    s.Turns.Add(new TalkTurn { Person = p.Id, Line = l });
                    _hawkNext[p.Id] = now + Gap(HawkGapMin, HawkGapMax, Pace(tags));
                }
            }
            if (s == null) return null;
            Bark = s;
            BarksPlanned++;
            return s;
        }

        /// <summary>
        /// D162: whether a playing clip is over. talkSeconds &gt; 0 (a clip made since D162, which runs on in silence after its words): when
        /// its words are, or sooner if its sound has stopped. 0 (a clip made before): when its sound has stopped, once settle seconds have
        /// passed (a sound reads "not playing" for a frame or two after it starts).
        /// </summary>
        public static bool ClipOver(float elapsed, float talkSeconds, bool soundPlaying, float settle) =>
            talkSeconds > 0f ? elapsed >= talkSeconds || (!soundPlaying && elapsed > settle) : !soundPlaying && elapsed > settle;

        // ------------------------------------------------------------------------------------------------ R-148: said as they react

        /// <summary>The sets said only as someone reacts to the player passing (PassReactions' tags: react_greet, react_bow, ...).</summary>
        public const string ReactPrefix = "react_";
        /// <summary>One person barks at most once a ReactPersonCooldown for their reactions (PassReactions' own cooldown is 120 s too), and
        /// reactions' barks start at least ReactGap apart, so a crowd stepping aside is one "Mind the horse!", not a chorus.</summary>
        public float ReactPersonCooldown = 120f, ReactGap = 3f;
        public int ReactsPlanned;
        private double _nextReact;
        private readonly HashSet<string> _reactTags = new HashSet<string>();

        /// <summary>How often a reaction is said aloud: a greeting or a bow mostly, a stare seldom (a stare is mostly silent), a child's
        /// follow never (no child's voice is cast).</summary>
        public static float ReactChance(string tag)
        {
            switch (tag)
            {
                case "react_greet": return 0.6f;
                case "react_bow": return 0.7f;
                case "react_step_aside": return 0.6f;
                case "react_flee": return 0.7f;
                case "react_snub": return 0.5f;
                case "react_stare": return 0.3f;
                default: return 0f;
            }
        }

        /// <summary>
        /// The bark for a reaction as it shows (R-148, PassReactions.Reacted), or null. The line comes from the reaction's own set (its
        /// tag), said by that person in their voice, knowing the player's sex (male/female: "My lord." or "My lady."). answer: the
        /// reaction answers the player's own greeting (the greeting key): always said, past the cooldowns and the chance, and lines
        /// tagged answer may be picked ("And good day to you."); threatened: that greeting was the rough one. Never over another bark.
        /// </summary>
        public TalkScene PlanReaction(double now, TalkPerson p, string reactTag, bool answer, bool threatened, bool playerFemale,
                                      ICollection<string> tags, Func<string, string, bool> hasClip)
        {
            if (Rate <= 0 || Bark != null || p.Voice == null || reactTag == null) return null;   // (TalkPerson is a struct: no voice = nobody)
            if (!answer)
            {
                if (now < _nextReact) return null;
                if (_personBark.TryGetValue(p.Id, out double t) && now - t < ReactPersonCooldown) return null;
                if (_rng.NextDouble() >= ReactChance(reactTag) * Math.Min(Rate, 100) / 100.0) return null;
            }
            _reactTags.Clear();
            foreach (string x in tags) _reactTags.Add(x);
            _reactTags.Add(playerFemale ? "female" : "male");
            if (answer) _reactTags.Add("answer");
            if (threatened) _reactTags.Add("threatened");
            TalkLine l = PickLine(_table.Barks, p.Role, p.Trade, p.Voice, now, _reactTags, hasClip, TalkKind.Bark, out _, reactTag);
            if (l == null) return null;
            var s = new TalkScene { Kind = TalkKind.Bark, SetId = l.Set, A = p.Id };
            s.Turns.Add(new TalkTurn { Person = p.Id, Line = l });
            _personBark[p.Id] = now;
            _nextReact = now + ReactGap;
            Bark = s;
            BarksPlanned++;
            ReactsPlanned++;
            return s;
        }

        /// <summary>A line began to play: it is heard from now (the no-repeat memory counts what was said, not what was planned).</summary>
        public void Heard(TalkLine l, double now) => _lineHeard[l.Key] = now;

        /// <summary>A scene is over (played out, walked away from, or ducked): the next of its kind waits its gap.</summary>
        public void Ended(TalkScene s, double now, ICollection<string> tags)
        {
            if (s == null) return;
            float pace = Pace(tags);
            if (s == Convo) { Convo = null; _nextConvo = now + Gap(ConvoGapMin, ConvoGapMax, pace); }
            if (s == Bark) { Bark = null; _nextBark = now + Gap(BarkGapMin, BarkGapMax, pace); }
        }

        /// <summary>A playing scene goes on while its listener is within HearMax of the speaker: else it ends after the current line.</summary>
        public bool KeepPlaying(float speakerDist) => speakerDist <= HearMax;

        public bool Subtitle(float speakerDist) => speakerDist <= SubtitleMax;

        /// <summary>The next gaps, for the log and the tests.</summary>
        public double NextConvoAt => _nextConvo;
        public double NextBarkAt => _nextBark;
    }

    /// <summary>The valley's place tags (VALLEY_SOUND_TALK.md): which tag a work site or a land place gives the player who stands near it.</summary>
    public static class ValleyTags
    {
        /// <summary>Metres from the player within which a gang, a flock, an inn's yard or a mill gives its tag.</summary>
        public const float GangReach = 45f, FlockReach = 60f, InnReach = 40f, MillReach = 45f;

        /// <summary>The tag a countryside work site gives its workers' neighbours: a furlong's arable (field), a vine or olive plot (vines), a fold
        /// (pasture); null for a quarry, a mine, a kiln...: their talk is the trade's, not the land's. crop: a furlong's FieldRules crop.</summary>
        public static string ForSite(string kind, string crop)
        {
            switch (kind)
            {
                case "field":
                    return crop == "vine" || crop == "olive" ? "vines" : "field";
                case "vines":
                case "olive":
                    return "vines";
                case "fold":
                case "horses":
                    return "pasture";
                default:
                    return null;
            }
        }

        /// <summary>The tag a land place gives: inn and alehouse yards (inn), mills and windmills (mill); null for the rest.</summary>
        public static string ForPlace(string kind, out float reach)
        {
            switch (kind)
            {
                case "inn":
                case "alehouse":
                    reach = InnReach;
                    return "inn";
                case "mill":
                case "windmill":
                    reach = MillReach;
                    return "mill";
                default:
                    reach = 0f;
                    return null;
            }
        }

        public static readonly string[] All = { "field", "vines", "pasture", "mill", "inn" };
    }

    /// <summary>
    /// Lines fit who says them (R-94; the audit of 12-01, ALI-5: a musician said "The mill's stopped. The wheel's cracked."; the user: "every line
    /// should sound like the character they're supposed to be"; tools/design/VOICE_VARIETY.md "Lines fit the speaker"; line_fit). The roles
    /// column says who may say a set (towns, merchant, guard, keeper); this adds what the person does. A set's family decides who may say it:
    /// - a musician or game host at work says nothing in passing (entertainers on duty don't gossip);
    /// - the land's own talk (the valley's field, mill, pasture and vines, the harvest and the tithe, a villein on the road) is a peasant's;
    /// - a town's work (the smith, the mason, the porter) and household small talk are a townsman's or a peasant's (a priest may speak of the
    ///   church and the sick, not of hawking);
    /// - caravan men and soldiers keep to the road, the inn, the news and the barks;
    /// - everything else (the news, frames, greetings, partings, the tavern, the inn, the road) anyone may say.
    /// Null trade (line_fit off): every set fits, as before.
    /// </summary>
    public static class SpeakerTrades
    {
        public const string Peasant = "peasant", Townsman = "townsman", Caravan = "caravan", Soldier = "soldier", Clergy = "clergy", Entertainer = "entertainer";
        public static readonly string[] All = { Peasant, Townsman, Caravan, Soldier, Clergy, Entertainer };

        /// <summary>A person's trade from native's occupation name, whether they travel with a caravan, and whether they stand in the country.</summary>
        public static string TradeOf(string occupation, bool inCaravan, bool rural)
        {
            switch (occupation ?? "")
            {
                case "Musician": case "TavernGameHost": return Entertainer;
                case "CaravanGuard": case "Mercenary": return Caravan;
                case "Soldier": case "Guard": case "PrisonGuard": return Soldier;
                case "Preacher": return Clergy;
                case "Villager": case "Headman": case "RuralNotable": return Peasant;
            }
            if (inCaravan) return Caravan;
            return rural ? Peasant : Townsman;
        }

        private static bool Starts(string s, string p) => s.StartsWith(p, StringComparison.Ordinal);

        /// <summary>The land's own talk: the valley's farm work (not its inn), the harvest, the tithe, a villein on the road.</summary>
        public static bool LandTalk(string set) =>
            Starts(set, "valley_field") || Starts(set, "valley_mill") || Starts(set, "valley_pasture") || Starts(set, "valley_vines")
            || Starts(set, "small_harvest") || Starts(set, "small_tithe") || Starts(set, "road_villein");

        public static bool Fits(string set, string trade)
        {
            if (trade == null || set == null) return true;
            if (trade == Entertainer) return false;
            if (LandTalk(set)) return trade == Peasant;
            bool work = Starts(set, "work_"), small = Starts(set, "small_");
            if (work) return trade == Townsman || trade == Peasant;
            if (small)
            {
                if (trade == Clergy) return Starts(set, "small_church") || Starts(set, "small_sick") || Starts(set, "small_wedding") || Starts(set, "small_children");
                return trade == Townsman || trade == Peasant;
            }
            if (Starts(set, "hawk_")) return trade != Clergy && trade != Soldier;
            return true;
        }
    }
}