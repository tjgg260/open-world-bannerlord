using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-158 wave 1 (tools/design/AII_BRIDGE.md, "Wave 1"): the rules of what our world tells AI Influence beyond where and
    /// who (the weather and the day's work, the innkeeper's real leads, local news, the player's deeds), and of what its talk
    /// may do in our world (point the way, mark a place, give a lead, offer work). No TaleWorlds or AI Influence types, so
    /// it is unit-tested offline (AiiWave1Tests). Nothing here calls a model, and nothing here makes AI Influence send a request.
    /// </summary>
    public static class AiiWave1
    {
        // ---------------- the actions' names (AI Influence shares one namespace among all mods: ours carry cwe_) ----------------

        public const string PointWay = "cwe_point_way", MarkPlace = "cwe_mark_place", GiveLead = "cwe_give_lead", OfferWork = "cwe_offer_work";
        public const string PointWayParam = "to", MarkPlaceParam = "place", GiveLeadParam = "lead";
        /// <summary>The most of our actions one reply may carry (a model that chains five actions is a model gone wrong).</summary>
        public const int MaxOursPerReply = 2;

        /// <summary>Which wave 1 parts are on (read once per build of the board, so every rule sees one consistent set).</summary>
        public struct Switches
        {
            public bool Veto, PointWay, MarkPlace, GiveLead, OfferWork;
            public bool On(string action)
            {
                switch (action)
                {
                    case AiiWave1.PointWay: return PointWay;
                    case AiiWave1.MarkPlace: return MarkPlace;
                    case AiiWave1.GiveLead: return GiveLead;
                    case AiiWave1.OfferWork: return OfferWork;
                    default: return false;
                }
            }
        }

        // ---------------- the world rules (the one cached text) ----------------

        public const int WorldRulesCap = 700;
        public const string WeatherRule = " Never invent the weather or the season: speak of them only as given for this turn.";
        public const string LeadsRule = " Tell of robberies, troubles, work for hire and places worth a visit only from the list given to you; " +
                                        "make no quests or errands of your own, and never promise a reward.";
        public const string ActionsRule = " Use a mod action only with an id from this turn's lists, copied exactly; never say an id aloud.";

        /// <summary>The world rules for the parts that are on: phase 1's text, and one sentence per part. It is set once (it
        /// sits in AI Influence's cached part), so it changes only when a switch does.</summary>
        public static string WorldRules(string baseRules, bool weather, bool leads, bool actions)
        {
            var sb = new StringBuilder(baseRules ?? "");
            if (weather) sb.Append(WeatherRule);
            if (leads) sb.Append(LeadsRule);
            if (actions) sb.Append(ActionsRule);
            return AiiRules.Cap(sb.ToString(), WorldRulesCap);
        }

        // ---------------- budget and cooldown ----------------

        /// <summary>
        /// One helper for every "not again so soon" rule: a key (an action and a person, a lead, a settlement's news) may be
        /// taken once per cooldown and at most so many times a day. Time is campaign hours. Main thread only.
        /// </summary>
        public sealed class Budget
        {
            private readonly Dictionary<string, double> _last = new Dictionary<string, double>();
            private readonly Dictionary<string, int> _today = new Dictionary<string, int>();
            private double _day = double.NaN;

            private void Roll(double nowHours)
            {
                double day = Math.Floor(nowHours / 24.0);
                if (day == _day) return;
                _day = day;
                _today.Clear();
                if (_last.Count > 4000) _last.Clear();   // (a long session's bound)
            }

            /// <summary>May the key be taken now (not within its cooldown, not over its count for the day)?</summary>
            public bool Can(string key, double nowHours, double cooldownHours, int perDay)
            {
                if (string.IsNullOrEmpty(key)) return false;
                Roll(nowHours);
                if (_last.TryGetValue(key, out double t) && nowHours - t < cooldownHours && nowHours >= t) return false;
                return perDay <= 0 || !_today.TryGetValue(key, out int n) || n < perDay;
            }

            /// <summary>Takes the key if it may be taken.</summary>
            public bool TryTake(string key, double nowHours, double cooldownHours, int perDay)
            {
                if (!Can(key, nowHours, cooldownHours, perDay)) return false;
                _last[key] = nowHours;
                _today[key] = (_today.TryGetValue(key, out int n) ? n : 0) + 1;
                return true;
            }

            public void Clear() { _last.Clear(); _today.Clear(); _day = double.NaN; }
        }

        // ---------------- the board: what each speaker may act on this turn ----------------

        /// <summary>Something real a speaker may name in an action: a place in sight, a place told of, or a standing trouble.</summary>
        public sealed class Target
        {
            public readonly string Id, What, Kind;   // Kind: "place" (in sight), "told" (a place told of), "lead" (a standing trouble)
            public readonly float X, Y;
            /// <summary>For a lead: the key of the quest it leads to. For a told place: its place id in the land table.</summary>
            public readonly string Key;
            public Target(string id, string what, string kind, float x, float y, string key = null)
            { Id = id; What = what ?? ""; Kind = kind ?? "place"; X = x; Y = y; Key = key; }
        }

        /// <summary>One speaker's offers (immutable once built).</summary>
        public sealed class SpeakerOffers
        {
            public static readonly SpeakerOffers None = new SpeakerOffers(new Dictionary<string, Target>(), false, false);
            private readonly Dictionary<string, Target> _byId;
            /// <summary>The speaker is at work at a site the player may lend a hand at today.</summary>
            public readonly bool Work;
            public readonly bool Innkeeper;
            public SpeakerOffers(Dictionary<string, Target> byId, bool work, bool innkeeper) { _byId = byId; Work = work; Innkeeper = innkeeper; }

            public Target Find(string id) => id != null && _byId.TryGetValue(CleanId(id), out Target t) ? t : null;
            public int Count => _byId.Count;

            public bool Any(string kind)
            {
                foreach (Target t in _byId.Values) if (t.Kind == kind) return true;
                return false;
            }

            /// <summary>Is the action offered to this speaker this turn at all (AI Influence's IsAvailable)?</summary>
            public bool Offers(string action)
            {
                switch (action)
                {
                    case PointWay: return Any("place") || Any("told") || Any("robbery");
                    case MarkPlace: return Any("place") || Any("told") || Any("robbery");
                    case GiveLead: return Any("lead") || Any("robbery");
                    case OfferWork: return Work;
                    default: return false;
                }
            }

            /// <summary>The target an action's id names, if this speaker was offered it for that action; else null.</summary>
            public Target For(string action, string id)
            {
                Target t = Find(id);
                if (t == null) return null;
                switch (action)
                {
                    case PointWay: case MarkPlace: return t.Kind == "place" || t.Kind == "told" || t.Kind == "robbery" ? t : null;
                    case GiveLead: return t.Kind == "lead" || t.Kind == "robbery" ? t : null;   // (a robbery told of is pencilled where it happened)
                    default: return null;
                }
            }
        }

        /// <summary>
        /// Every near speaker's offers, built on the main thread with the snapshot and swapped as one reference. AI Influence's
        /// IsAvailable and ReplyReceived (which run off the main thread) only read it.
        /// </summary>
        public sealed class Board
        {
            public static readonly Board Empty = new Board(new Dictionary<int, SpeakerOffers>(), default(Switches));
            private readonly Dictionary<int, SpeakerOffers> _byIndex;
            public readonly Switches On;
            /// <summary>The player stands in a town (AI Influence's town duel is fought on the arena: a scene load).</summary>
            public readonly bool InTown;
            public Board(Dictionary<int, SpeakerOffers> byIndex, Switches on, bool inTown = false) { _byIndex = byIndex; On = on; InTown = inTown; }
            public int Count => _byIndex.Count;

            /// <summary>A resident's offers; a hero, an unknown index or junk gets none (heroes are AI Influence's own).</summary>
            public SpeakerOffers Of(string speakerId)
            {
                int i = AiiRules.ResidentIndex(speakerId);
                return i >= 0 && _byIndex.TryGetValue(i, out SpeakerOffers o) ? o : SpeakerOffers.None;
            }

            public bool Offers(string speakerId, string action) => On.On(action) && Of(speakerId).Offers(action);
        }

        /// <summary>A scene point written "x,y" (an R-126 job's lead: the stretch a band holds); false for anything else.</summary>
        public static bool TryPoint(string text, out float x, out float y)
        {
            x = y = 0f;
            string[] p = (text ?? "").Split(',');
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return p.Length == 2 && float.TryParse(p[0], System.Globalization.NumberStyles.Float, inv, out x)
                   && float.TryParse(p[1], System.Globalization.NumberStyles.Float, inv, out y);
        }

        /// <summary>An id as we compare it: trimmed, lower case, without brackets or quotes (models add them).</summary>
        public static string CleanId(string id)
        {
            if (id == null) return "";
            return id.Trim().Trim('[', ']', '<', '>', '"', '\'', '.', ' ').ToLowerInvariant();
        }

        /// <summary>An id we hand out: letters, digits, '_' and '-' only, lower case, at most 40 characters ("" if nothing is left).</summary>
        public static string MakeId(string prefix, string raw)
        {
            var sb = new StringBuilder(prefix ?? "");
            foreach (char c in raw ?? "")
            {
                char l = char.ToLowerInvariant(c);
                if ((l >= 'a' && l <= 'z') || (l >= '0' && l <= '9') || l == '_' || l == '-') sb.Append(l);
                else if (l == ' ' || l == ':' || l == '.') sb.Append('_');
                if (sb.Length >= 40) break;
            }
            return sb.Length == (prefix ?? "").Length ? "" : sb.ToString();
        }

        // ---------------- the action validator and the veto table ----------------

        /// <summary>Splits AI Influence's "mod:name,key:value,..." into the name and its parameters (lower-case keys). False for
        /// any other command.</summary>
        public static bool ParseMod(string command, out string name, out Dictionary<string, string> pars)
        {
            name = null; pars = null;
            if (string.IsNullOrWhiteSpace(command)) return false;
            string c = command.Trim();
            if (!c.StartsWith("mod:", StringComparison.OrdinalIgnoreCase)) return false;
            string[] parts = c.Substring(4).Split(',');
            name = parts[0].Trim().ToLowerInvariant();
            if (name.Length == 0) return false;
            pars = new Dictionary<string, string>();
            for (int i = 1; i < parts.Length; i++)
            {
                int colon = parts[i].IndexOf(':');
                if (colon <= 0) continue;
                string k = parts[i].Substring(0, colon).Trim().ToLowerInvariant();
                if (k.Length > 0 && !pars.ContainsKey(k)) pars[k] = parts[i].Substring(colon + 1).Trim();
            }
            return true;
        }

        /// <summary>The verb of one of AI Influence's own commands ("attack:main_hero" gives "attack"), as its NpcReply.VerbOf.</summary>
        public static string VerbOf(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return "";
            string c = command.Trim();
            int i = c.IndexOfAny(new[] { ':', ',' });
            return (i < 0 ? c : c.Substring(0, i)).Trim().ToLowerInvariant();
        }

        /// <summary>The id parameter an action of ours needs ("" for one that takes none, null for an action that isn't ours).</summary>
        public static string ParamOf(string action)
        {
            switch (action)
            {
                case PointWay: return PointWayParam;
                case MarkPlace: return MarkPlaceParam;
                case GiveLead: return GiveLeadParam;
                case OfferWork: return "";
                default: return null;
            }
        }

        /// <summary>
        /// Commands a resident (a field hand, a townsman, an innkeeper: no party, no army, no clan) can't mean in our world.
        /// AI Influence's own "attack" from a resident would start its settlement fight, which is unproven in our in-place
        /// world (audit AII-6); the rest are campaign-party orders. A hero's commands are never touched here.
        /// </summary>
        public static readonly HashSet<string> ResidentNever = new HashSet<string>
        {
            "attack", "siege", "raid", "create_party", "patrol", "wait_near", "go_to_settlement", "follow", "return",
            "transfer_troops_and_prisoners", "kingdom",
        };

        /// <summary>
        /// Commands that would leave the world the player stands in, whoever says them (TECHNICAL_GUIDE_EN.md section 2, AI
        /// Influence 7.1.3; from things-todo-wild's table): a door into another native location, the cells, and in a town a duel,
        /// which is fought 1v1 on the arena. True: only in a town.
        /// </summary>
        public static readonly Dictionary<string, bool> SceneLoads = new Dictionary<string, bool>
        {
            ["go_into"] = false, ["take_prisoner"] = false, ["friendly_duel"] = true, ["hostile_duel"] = true, ["accept_duel"] = true,
        };

        /// <summary>Is this action of ours, as the model wrote it, one this speaker was offered with that id?</summary>
        public static bool Valid(string action, Dictionary<string, string> pars, SpeakerOffers offers, Switches on)
        {
            string p = ParamOf(action);
            if (p == null || !on.On(action) || offers == null) return false;
            if (p.Length == 0) return offers.Offers(action);
            return pars != null && pars.TryGetValue(p, out string id) && offers.For(action, id) != null;
        }

        /// <summary>
        /// The veto table (AI Influence's ReplyReceived: off the main thread, edits the command list only). It removes:
        /// an action of ours that is off, was not offered to this speaker, or names an id not on the speaker's list; a second
        /// use of the same action; any of ours past <see cref="MaxOursPerReply"/>; and, for a resident, the commands in
        /// <see cref="ResidentNever"/>. With the veto switch off it only validates our own actions. Returns how many it removed;
        /// <paramref name="removed"/> (optional) gets them for the log.
        /// </summary>
        public static int Veto(IList<string> commands, bool speakerIsHero, SpeakerOffers offers, Switches on, List<string> removed = null, bool inTown = false)
        {
            if (commands == null) return 0;
            int n = 0, ours = 0;
            HashSet<string> seen = null;
            for (int i = 0; i < commands.Count; i++)
            {
                string c = commands[i];
                bool drop = false;
                if (ParseMod(c, out string name, out Dictionary<string, string> pars))
                {
                    if (ParamOf(name) != null)   // one of ours (another mod's action is none of our business)
                    {
                        if (seen == null) seen = new HashSet<string>();
                        drop = speakerIsHero || !Valid(name, pars, offers, on) || !seen.Add(name) || ours >= MaxOursPerReply;
                        if (!drop) ours++;
                    }
                }
                else if (on.Veto)
                {
                    string verb = VerbOf(c);
                    if (!speakerIsHero && ResidentNever.Contains(verb)) drop = true;
                    else if (SceneLoads.TryGetValue(verb, out bool townOnly) && (!townOnly || inTown)) drop = true;   // (a hero's too: a scene load)
                }
                if (!drop) continue;
                removed?.Add(c);
                commands.RemoveAt(i--);
                n++;
            }
            return n;
        }

        // ---------------- #1: the weather, the season and the day's work ----------------

        public const int WeatherCap = 150, WorkCap = 150, OwnWorkCap = 120;
        public const double WeatherHours = 6.0;
        public const int Clear = 0, Rain = 1, Snow = 2;

        public struct WeatherSample
        {
            public double Hour;   // campaign hours
            public int Kind;
            public float Density;
            public WeatherSample(double hour, int kind, float density) { Hour = hour; Kind = kind; Density = density; }
        }

        /// <summary>The weather of the last six hours as we saw it: a sample when it changes, and one a quarter hour otherwise.</summary>
        public sealed class WeatherLog
        {
            private readonly List<WeatherSample> _s = new List<WeatherSample>();
            public IList<WeatherSample> Samples => _s;

            public void Add(double hour, int kind, float density)
            {
                if (_s.Count > 0)
                {
                    WeatherSample last = _s[_s.Count - 1];
                    if (hour < last.Hour) _s.Clear();   // (a load into an earlier time)
                    else if (last.Kind == kind && hour - last.Hour < 0.25) return;
                }
                _s.Add(new WeatherSample(hour, kind, density));
                while (_s.Count > 0 && hour - _s[0].Hour > WeatherHours + 0.5) _s.RemoveAt(0);
            }

            public void Clear() => _s.Clear();
        }

        private static string Falling(int kind, float density) =>
            kind == Snow ? (density >= 0.6f ? "snowing hard" : "snowing") : (density >= 0.6f ? "raining hard" : density < 0.25f ? "raining lightly" : "raining");

        private static string Fell(int kind) => kind == Snow ? "snow" : "rain";

        private static string Hours(double h)
        {
            if (h < 0.75) return "a little while";
            int n = (int)Math.Round(h);
            return n <= 1 ? "about an hour" : $"about {n} hours";
        }

        /// <summary>
        /// "Weather: it is raining now, and has been for about 2 hours." / "Weather: dry now; the rain stopped about 3 hours
        /// ago." / "Weather: dry, as it has been these 6 hours." It never says more than the log holds: with no history it says
        /// only what falls now. Under <see cref="WeatherCap"/>.
        /// </summary>
        public static string WeatherLine(int kindNow, float densityNow, IList<WeatherSample> log, double nowHours)
        {
            double since = -1, lastWet = -1, covered = 0;
            int lastWetKind = Rain;
            if (log != null && log.Count > 0)
            {
                covered = Math.Min(WeatherHours, nowHours - log[0].Hour);
                // how long the weather has been as it is now: back from the newest sample while the kind holds
                double start = nowHours;
                for (int i = log.Count - 1; i >= 0; i--)
                {
                    if (nowHours - log[i].Hour > WeatherHours) break;
                    if (log[i].Kind != kindNow) break;
                    start = log[i].Hour;
                }
                since = nowHours - start;
                if (kindNow == Clear)
                    for (int i = log.Count - 1; i >= 0; i--)
                    {
                        if (nowHours - log[i].Hour > WeatherHours) break;
                        if (log[i].Kind == Clear) continue;
                        // the wet spell ended at the next sample (the first dry one after it)
                        lastWet = nowHours - (i + 1 < log.Count ? log[i + 1].Hour : nowHours);
                        lastWetKind = log[i].Kind;
                        break;
                    }
            }
            string s;
            if (kindNow != Clear)
                s = since >= 0.75 ? $"Weather: it is {Falling(kindNow, densityNow)} now, and has been for {Hours(since)}." : $"Weather: it is {Falling(kindNow, densityNow)} now.";
            else if (lastWet >= 0)
                s = $"Weather: dry now; the {Fell(lastWetKind)} stopped {Hours(lastWet)} ago.";
            else if (covered >= 2.0)
                s = $"Weather: dry, as it has been these {(int)Math.Round(covered)} hours.";
            else
                s = "Weather: dry now.";
            return AiiRules.Cap(s, WeatherCap);
        }

        /// <summary>A labour (the name of our work calendar's kind) as people say it, for the season; null for one we don't name.</summary>
        public static string LabourWord(string labour, string season, string siteKind = null, string crop = null)
        {
            season = (season ?? "").ToLowerInvariant();
            switch (labour)
            {
                case "Digging":
                    if (crop == "vine") return "tending the vines";
                    return season == "spring" ? "ploughing and sowing" : season == "autumn" ? "ploughing" : season == "summer" ? "weeding and digging" : "digging";
                case "Harvest": return crop == "vine" ? "the grape harvest" : "the hay and the harvest";
                case "Hedging": return "hedging and ditching";
                case "Wood": return "cutting wood";
                case "Fishing": return "fishing";
                case "Nets": return "mending nets";
                case "Laundry": return "the washing";
                case "Cleaning": return "sweeping and cleaning";
                case "Smith": return "work at the forge";
                case "Craft": return "craft work";
                case "Grooming": return "seeing to the horses";
                case "Rest": return "resting";
                case "Site":
                    switch (siteKind)
                    {
                        case "quarry": return "work at the quarry";
                        case "mine": return "work at the mine";
                        case "clay": return "digging clay";
                        case "field": return "work in the field";
                        case null: case "": return "work out at the sites";
                        default: return "work at the " + siteKind.Replace('_', ' ');
                    }
                default: return null;
            }
        }

        public struct LabourShare
        {
            public string Labour;
            public float Share;
            public LabourShare(string labour, float share) { Labour = labour; Share = share; }
        }

        /// <summary>The labours of the land, in the order they are named when several are on.</summary>
        private static readonly string[] LandLabours = { "Harvest", "Digging", "Hedging", "Wood", "Fishing", "Nets" };

        /// <summary>
        /// "The day's work around Calioc: the hay and the harvest; cutting wood." from the work calendar's shares now (the
        /// same shares that put the visible workers in the fields, so the talk matches what the player sees). The two
        /// busiest land labours with half or more of their spots in use; at an hour with none: "No one is at work in the
        /// fields at this hour." Under <see cref="WorkCap"/>.
        /// </summary>
        public static string WorkLine(string settlement, string season, IList<LabourShare> shares)
        {
            var named = new List<string>(2);
            float best = 0f;
            if (shares != null)
                foreach (string l in LandLabours)
                {
                    if (named.Count == 2) break;
                    foreach (LabourShare s in shares)
                    {
                        if (s.Labour != l || s.Share < 0.5f) continue;
                        string w = LabourWord(l, season);
                        if (w != null && !named.Contains(w)) { named.Add(w); best = Math.Max(best, s.Share); }
                        break;
                    }
                }
            if (named.Count == 0) return "No one is at work in the fields at this hour.";
            string where = string.IsNullOrEmpty(settlement) ? "hereabouts" : "around " + settlement;
            return AiiRules.Cap($"The day's work {where}: {string.Join("; ", named)}.", WorkCap);
        }

        /// <summary>"Your work today is cutting wood; you are at it now." / "...; you have left it for the moment." For the
        /// speaker's own notes; "" for someone with no work of ours.</summary>
        public static string OwnWorkLine(string labour, string season, string siteKind, string crop, bool atItNow)
        {
            string w = LabourWord(labour, season, siteKind, crop);
            if (w == null) return "";
            if (labour == "Rest") return "You are resting from the day's work.";
            return AiiRules.Cap($"Your work today is {w}; {(atItNow ? "you are at it now" : "you have left it for the moment")}.", OwnWorkCap);
        }

        // ---------------- #2: the innkeeper's news, and leads that are real ----------------

        public const int LeadsCap = 520, PlacesCap = 360, InnLeads = 4, OtherLeads = 1, MaxActionPlaces = 6;
        /// <summary>A lead given to the player is not offered again, by anyone, for this many campaign hours.</summary>
        public const double LeadRepeatHours = 1.0;

        public struct LeadIn
        {
            public string Id, Text;     // Text: a whole sentence, as our own tavern would say it
            public bool Trouble;        // a standing trouble (a job someone has) rather than a place
            public float Metres;        // from the speaker
            public bool Told;           // the player has had it already
            public LeadIn(string id, string text, bool trouble, float metres, bool told) { Id = id; Text = text; Trouble = trouble; Metres = metres; Told = told; }
        }

        /// <summary>
        /// The leads a speaker carries this turn: troubles first (they are news), then places; not yet told before told;
        /// nearest first; at most <paramref name="max"/>, and at most half of them places when there are troubles. Leads with
        /// no id or text, and ones on cooldown (<paramref name="onCooldown"/>), are left out: every lead picked is real.
        /// </summary>
        public static List<LeadIn> PickLeads(IList<LeadIn> all, int max, Func<string, bool> onCooldown = null)
        {
            var ok = new List<LeadIn>();
            var ids = new HashSet<string>();
            if (all != null)
                foreach (LeadIn l in all)
                {
                    if (string.IsNullOrEmpty(l.Id) || string.IsNullOrWhiteSpace(l.Text)) continue;
                    if (onCooldown != null && onCooldown(l.Id)) continue;
                    if (ids.Add(l.Id)) ok.Add(l);
                }
            ok.Sort((a, b) =>
            {
                if (a.Trouble != b.Trouble) return a.Trouble ? -1 : 1;
                if (a.Told != b.Told) return a.Told ? 1 : -1;
                int d = a.Metres.CompareTo(b.Metres);
                return d != 0 ? d : string.CompareOrdinal(a.Id, b.Id);
            });
            var picked = new List<LeadIn>(max);
            int places = 0, troubles = 0;
            foreach (LeadIn l in ok) if (l.Trouble) troubles++;
            int placeCap = troubles > 0 ? Math.Max(1, max / 2) : max;
            foreach (LeadIn l in ok)
            {
                if (picked.Count == max) break;
                if (!l.Trouble && places >= placeCap) continue;
                picked.Add(l);
                if (!l.Trouble) places++;
            }
            return picked;
        }

        /// <summary>
        /// "You have heard, and it is true: [q_3f2a] A carter was robbed on the mill road; the headman of Calioc wants it
        /// seen to. [inn_wayhyll] There's an inn by Wayhyll, an hour's walk north-east. Tell of these in your own words; to
        /// put one on the player's map use its id." Whole leads only, under <see cref="LeadsCap"/>; nothing: "".
        /// </summary>
        public static string LeadsLine(IList<LeadIn> picked, bool innkeeper)
        {
            if (picked == null || picked.Count == 0) return "";
            const string tail = " Tell of these in your own words, as things you have heard; to act on one use its id.";
            var sb = new StringBuilder(LeadsCap).Append(innkeeper ? "You keep the inn and hear what passes the door. You have heard, and it is true:" : "You have heard, and it is true:");
            int n = 0;
            foreach (LeadIn l in picked)
            {
                string t = l.Text.Trim();
                if (!(t.EndsWith(".") || t.EndsWith("!") || t.EndsWith("?"))) t += ".";
                string item = $" [{l.Id}] {t}";
                if (sb.Length + item.Length + tail.Length > LeadsCap) break;
                sb.Append(item); n++;
            }
            return n == 0 ? "" : sb.Append(tail).ToString();
        }

        public struct PlaceIn
        {
            public string Id, Name;
            public float Metres;
            public string Compass;   // from the speaker ("north-east")
            public PlaceIn(string id, string name, float metres, string compass) { Id = id; Name = name; Metres = metres; Compass = compass; }
        }

        /// <summary>
        /// "Places you can point out or mark (ids): [village_v3] Calioc, 400 m east; [p_chapel_2] the chapel of ease, 110 m
        /// north." Nearest first, at most <see cref="MaxActionPlaces"/>, whole places only, under <see cref="PlacesCap"/>.
        /// <paramref name="kept"/> gets the ones that made it into the line (only those may be acted on).
        /// </summary>
        public static string PlacesLine(IList<PlaceIn> places, List<PlaceIn> kept)
        {
            if (places == null || places.Count == 0) return "";
            var list = new List<PlaceIn>();
            var ids = new HashSet<string>();
            foreach (PlaceIn p in places)
                if (!string.IsNullOrEmpty(p.Id) && !string.IsNullOrEmpty(p.Name) && ids.Add(p.Id)) list.Add(p);
            list.Sort((a, b) => { int d = a.Metres.CompareTo(b.Metres); return d != 0 ? d : string.CompareOrdinal(a.Id, b.Id); });
            var sb = new StringBuilder(PlacesCap).Append("Places you can point out or mark (ids):");
            int n = 0;
            foreach (PlaceIn p in list)
            {
                if (n == MaxActionPlaces) break;
                string item = (n == 0 ? " " : "; ") + $"[{p.Id}] {p.Name}, {AiiRules.Distance(p.Metres)}" + (string.IsNullOrEmpty(p.Compass) || p.Compass == "here" ? "" : " " + p.Compass);
                if (sb.Length + item.Length + 1 > PlacesCap) break;
                sb.Append(item); n++;
                kept?.Add(p);
            }
            return n == 0 ? "" : sb.Append('.').ToString();
        }

        public const int WaysCap = 240, WaysMax = 3;
        public const float WaysMaxMetres = 15000f;

        /// <summary>
        /// "Ways from here, past sight (ids): [town_v1] Sargot, about 7 km north; [village_v4] Echarfurd, about 4 km east."
        /// The settlements beyond sight (<see cref="AiiRules.SightMaxMetres"/>) and within <see cref="WaysMaxMetres"/> that a
        /// speaker can direct the player to: nearest first, at most <see cref="WaysMax"/>, whole entries only, under
        /// <see cref="WaysCap"/>. <paramref name="kept"/> gets the ones in the line (only those may be pointed to).
        /// </summary>
        public static string WaysLine(IList<PlaceIn> ways, List<PlaceIn> kept)
        {
            if (ways == null || ways.Count == 0) return "";
            var list = new List<PlaceIn>();
            var ids = new HashSet<string>();
            foreach (PlaceIn p in ways)
                if (!string.IsNullOrEmpty(p.Id) && !string.IsNullOrEmpty(p.Name) && p.Metres > AiiRules.SightMaxMetres && p.Metres <= WaysMaxMetres && ids.Add(p.Id)) list.Add(p);
            list.Sort((a, b) => { int d = a.Metres.CompareTo(b.Metres); return d != 0 ? d : string.CompareOrdinal(a.Id, b.Id); });
            var sb = new StringBuilder(WaysCap).Append("Ways from here, past sight (ids):");
            int n = 0;
            foreach (PlaceIn p in list)
            {
                if (n == WaysMax) break;
                string item = (n == 0 ? " " : "; ") + $"[{p.Id}] {p.Name}, {AiiRules.Distance(p.Metres)}" + (string.IsNullOrEmpty(p.Compass) || p.Compass == "here" ? "" : " " + p.Compass);
                if (sb.Length + item.Length + 1 > WaysCap) break;
                sb.Append(item); n++;
                kept?.Add(p);
            }
            return n == 0 ? "" : sb.Append('.').ToString();
        }

        /// <summary>A real robbery from our robbery log, as an innkeeper tells it: "A caravan was robbed on the road near here,
        /// yesterday."</summary>
        public static string RobberyText(string kind, double daysAgo)
        {
            string when = daysAgo < 0.5 ? "today" : daysAgo < 1.5 ? "yesterday" : $"{(int)Math.Round(daysAgo)} days ago";
            return (kind == "caravan" ? "A caravan was robbed" : "A village's carts were robbed") + $" on the road near here, {when}.";
        }

        /// <summary>What a robbery's spot is called on the map (the words our own tavern pencils).</summary>
        public static string RobberyWhat(string kind) => kind == "caravan" ? "where a caravan was robbed" : "where a village's carts were robbed";

        // ---------------- local news out ----------------

        public const int NewsCap = 400, NewsPerSettlementPerDay = 2, NewsPerDay = 8;
        public const double NewsRepeatHours = 72.0;

        /// <summary>The kinds of our facts that are local news for AI Influence's heroes. Sightings and couriers are too many
        /// and too small; wars, peaces and kingdom matters are AI Influence's own world events; a rumour is not something
        /// that happened.</summary>
        public static bool NewsKind(string factKind)
        {
            switch (factKind)
            {
                case "Battle": case "Raid": case "Death": case "Marriage": case "Bandits": case "Price": case "Deed": case "Crime":
                case "Siege": case "SettlementTaken": case "Prisoner": case "Other":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether one of our facts goes out as local news, and its text. Only true facts (a distorted or false one is never
        /// reported as something that happened), with a settlement, of a news kind; the same text not again for
        /// <see cref="NewsRepeatHours"/>; at most <see cref="NewsPerSettlementPerDay"/> a settlement and
        /// <see cref="NewsPerDay"/> in all a day.
        /// </summary>
        public static bool AdmitNews(Budget budget, string text, string settlementId, string factKind, bool isTrue, double nowHours, out string description)
        {
            description = null;
            if (budget == null || !isTrue || string.IsNullOrWhiteSpace(text) || string.IsNullOrEmpty(settlementId) || !NewsKind(factKind)) return false;
            string d = AiiRules.Cap(text.Trim(), NewsCap);
            string textKey = "news:" + AiiRules.StableKey(d.ToLowerInvariant());
            if (!budget.Can(textKey, nowHours, NewsRepeatHours, 0)) return false;
            if (!budget.Can("news@" + settlementId, nowHours, 0, NewsPerSettlementPerDay)) return false;
            if (!budget.Can("news*", nowHours, 0, NewsPerDay)) return false;
            budget.TryTake(textKey, nowHours, NewsRepeatHours, 0);
            budget.TryTake("news@" + settlementId, nowHours, 0, NewsPerSettlementPerDay);
            budget.TryTake("news*", nowHours, 0, NewsPerDay);
            description = d;
            return true;
        }

        // ---------------- the player's deeds, to the heroes who were there ----------------

        public const int DeedNoteCap = 300, DeedWitnesses = 3, DeedsPerHero = 3;
        public const double DeedsWindowHours = 30 * 24.0;

        /// <summary>"You were in Calioc when it happened and saw it yourself: a stranger won a fight against looters near
        /// Calioc." The deed's own text is our fact's (named or "a stranger" by the player's renown), so the hero knows no
        /// more than a witness would.</summary>
        public static string DeedNote(string factText, string place)
        {
            if (string.IsNullOrWhiteSpace(factText)) return "";
            string t = factText.Trim().TrimEnd('.');
            string head = string.IsNullOrEmpty(place) ? "You saw it yourself: " : $"You were in {place} when it happened and saw it yourself: ";
            return AiiRules.Cap(head + t + ".", DeedNoteCap);
        }

        public struct Witness
        {
            public string HeroId;
            public int Rank;   // lower is first: 0 the headman or the place's owner, 1 a notable, 2 anyone else of note
            public Witness(string heroId, int rank) { HeroId = heroId; Rank = rank; }
        }

        /// <summary>
        /// The heroes who get a deed in their history: at most <see cref="DeedWitnesses"/>, by rank then id; none twice; and a
        /// hero who already holds <see cref="DeedsPerHero"/> of the player's deeds from the last 30 days gets no more (their
        /// history is theirs, not ours to fill). Takes the budget for those picked.
        /// </summary>
        public static List<string> PickWitnesses(IList<Witness> present, Budget budget, string deedKey, double nowHours)
        {
            var picked = new List<string>(DeedWitnesses);
            if (present == null || budget == null || string.IsNullOrEmpty(deedKey)) return picked;
            var list = new List<Witness>();
            var ids = new HashSet<string>();
            foreach (Witness w in present) if (!string.IsNullOrEmpty(w.HeroId) && w.HeroId != "main_hero" && ids.Add(w.HeroId)) list.Add(w);
            list.Sort((a, b) => { int d = a.Rank.CompareTo(b.Rank); return d != 0 ? d : string.CompareOrdinal(a.HeroId, b.HeroId); });
            foreach (Witness w in list)
            {
                if (picked.Count == DeedWitnesses) break;
                string once = "deed:" + deedKey + "@" + w.HeroId;
                if (!budget.Can(once, nowHours, DeedsWindowHours, 0)) continue;
                if (!HeroDeedRoom(budget, w.HeroId, nowHours)) continue;
                budget.TryTake(once, nowHours, DeedsWindowHours, 0);
                TakeHeroDeed(budget, w.HeroId, nowHours);
                picked.Add(w.HeroId);
            }
            return picked;
        }

        // A hero's three slots in the 30-day window: slot keys with the window as their cooldown.
        private static bool HeroDeedRoom(Budget b, string hero, double now)
        {
            for (int i = 0; i < DeedsPerHero; i++) if (b.Can($"deeds:{hero}#{i}", now, DeedsWindowHours, 0)) return true;
            return false;
        }

        private static void TakeHeroDeed(Budget b, string hero, double now)
        {
            for (int i = 0; i < DeedsPerHero; i++) if (b.TryTake($"deeds:{hero}#{i}", now, DeedsWindowHours, 0)) return;
        }

        // ---------------- the stacking check (R-156 own_economy and AI Influence patch the same models) ----------------

        public struct PatchIn
        {
            public string Owner, Kind;   // Kind: "prefix", "postfix", "transpiler", "finalizer"
            public bool ReturnsBool;     // a prefix that can skip the original and every later prefix
            public bool Aii;
            public PatchIn(string owner, string kind, bool returnsBool, bool aii) { Owner = owner; Kind = kind; ReturnsBool = returnsBool; Aii = aii; }
        }

        /// <summary>
        /// Do two mods' patches on one method stack (each one's change survives the other's)? Postfixes stack: each runs and
        /// adds to the result. They do not when either side has a prefix that can skip the original (the other side's postfix
        /// then works on a default result, or the skipped side's prefix never runs) or a transpiler (it rewrites the body the
        /// other counted on). "" when they stack, else why not.
        /// </summary>
        public static string StackFault(IList<PatchIn> patches)
        {
            if (patches == null) return "";
            bool aii = false, other = false;
            foreach (PatchIn p in patches) { if (p.Aii) aii = true; else other = true; }
            if (!aii || !other) return "";
            foreach (PatchIn p in patches)
            {
                if (p.Kind == "prefix" && p.ReturnsBool) return $"{p.Owner} has a prefix that can skip the original";
                if (p.Kind == "transpiler") return $"{p.Owner} rewrites the method (transpiler)";
            }
            return "";
        }
    }
}
