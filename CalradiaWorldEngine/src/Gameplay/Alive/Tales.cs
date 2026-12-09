using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using CalradiaWorldEngine.Gameplay.Hideouts;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Roads;
using CalradiaWorldEngine.Gameplay.WorldMap;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.Conversation;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Wayside tales (tools/design/THINGS_TO_DO_STATUS.md; battle_settings alive_wayside_tales, with alive_wayside): small human stories
    /// that hang off the finds beside the road, written as data in ModuleData/cwe_wayside_tales.xml so more can be added. A tale is
    /// stages; a stage is a person at a find, a thing at a find, a notable in a settlement, or something to go and do; a choice
    /// has effects and leads on. Several ways through each, and a result that shows: reputation, the person met again down the
    /// road, a find that stands differently afterwards, a real bandit camp gone. This file: the data (<see cref="TaleBook"/>), the
    /// saved runs and the talk (<see cref="TalesBehavior"/>), the people in the world (<see cref="Tales"/>), the journal
    /// (<see cref="TaleQuest"/>). Political quests are the story's (tools/design/WORLD_STORY.md); these aren't. A tale told comes round
    /// again in another form, and a find whose own tale can't be told now takes another of its kind, so the share of finds that
    /// lead somewhere holds through a long game (<see cref="TalesBehavior.TaleFor"/>; the real share is logged on rides, Wayside).
    /// </summary>
    public sealed class TaleChoice
    {
        public string Id, Text, Say, Go, End, Log;
        public readonly List<string> If = new List<string>();
        public readonly Dictionary<string, string> Do = new Dictionary<string, string>();
    }

    public sealed class TaleStage
    {
        public string Id, Kind, Person, Who, To, Then, Fail, Text, Line, Log, Where;
        public int Count;
        public float Days;
        public readonly List<TaleChoice> Choices = new List<TaleChoice>();
    }

    /// <summary>The tale told another way, when it comes round again.</summary>
    public sealed class TaleForm
    {
        public string Hook, Text;
        public bool? Male;   // the first person, if this form changes them
    }

    public sealed class TaleDef
    {
        public string Id, Title, Hook, Props;
        public HashSet<string> Finds;   // the kinds of find it can hang off
        public float Days = 20f, NeedsHideout;
        public bool War, Raided;
        public HashSet<string> Cultures, Seasons;   // null: anywhere, any time
        /// <summary>R-125: an event at a place of the land's (cwe_land_events.xml): what its row must say, and the hours. Null: a wayside tale.</summary>
        public PlaceCondition Place;
        public Tuple<float, float> Hours;
        /// <summary>The share of the time somebody is there (LandPresence), and what it is when a real robbery was near in the last three days (below 0: the same).</summary>
        public float Share = 1f, ShareRobbed = -1f;
        public readonly List<TaleForm> Forms = new List<TaleForm>();
        public readonly Dictionary<string, bool> People = new Dictionary<string, bool>();   // id -> male
        public readonly Dictionary<string, TaleStage> Stages = new Dictionary<string, TaleStage>();
        public readonly Dictionary<string, string> Leave = new Dictionary<string, string>();
        public readonly List<(string Flag, string Text)> Rumours = new List<(string, string)>();
    }

    public static class TaleBook
    {
        private static Dictionary<string, TaleDef> _all;
        private static bool _land;
        public const string Start = "start";

        public static IReadOnlyDictionary<string, TaleDef> All
        {
            get
            {
                if (_all == null) { _all = new Dictionary<string, TaleDef>(); Load("cwe_wayside_tales.xml"); }
                if (!_land && BattleSettings.LandMeetings) { _land = true; Load("cwe_land_events.xml"); }   // (R-125: the land's events, only with their switch)
                return _all;
            }
        }

        /// <summary>A tale for a find of this kind in this land: whichever of those that fit has been given to fewest finds so far (a
        /// land's own counts half, so it comes up twice as often), the find's own hash breaking ties. Null if the book has none.</summary>
        public static string Pick(string kind, string find, string culture, Dictionary<string, int> given)
        {
            TaleDef best = null;
            float least = float.MaxValue;
            int tie = 0;
            foreach (TaleDef t in All.Values.Where(x => x.Place == null && x.Finds.Contains(kind) && (x.Cultures == null || x.Cultures.Contains(culture))))
            {
                given.TryGetValue(t.Id, out int n);
                float score = t.Cultures != null ? n * 0.5f : n;
                int h = Hash(WorldStory.QuestSalt.Prefix + find + t.Id);   // (R-126 world_quests_salt: the campaign's id first; empty = as before)
                if (best != null && (score > least || (score == least && h >= tie))) continue;
                best = t;
                least = score;
                tie = h;
            }
            return best?.Id;
        }

        /// <summary>FNV-1a: the same in every run and in tools/design/things_to_do/route_density.py.</summary>
        public static int Hash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s) h = (h ^ c) * 16777619;
                return (int)h;
            }
        }

        private static HashSet<string> Set(string s) => string.IsNullOrEmpty(s) ? null : new HashSet<string>(s.Split(','));

        private static string Attr(XmlNode n, string name) => n.Attributes?[name]?.Value;

        private static void Load(string name)
        {
            string file = Path.Combine(ModulePaths.Own, "ModuleData", name);
            if (!File.Exists(file)) { Log.Info($"tales: no {name}"); return; }
            try
            {
                int before = _all.Count;
                var doc = new XmlDocument();
                doc.Load(file);
                foreach (XmlNode t in doc.DocumentElement.ChildNodes)
                {
                    if (t.Name != "tale") continue;
                    var def = new TaleDef { Id = Attr(t, "id"), Finds = Set(Attr(t, "find")) ?? new HashSet<string>(), Title = Attr(t, "title"), Hook = Attr(t, "hook"), Props = Attr(t, "props") };
                    if (float.TryParse(Attr(t, "days"), NumberStyles.Float, CultureInfo.InvariantCulture, out float days)) def.Days = days;
                    string needs = Attr(t, "needs");
                    if (needs != null && needs.StartsWith("hideout:")) float.TryParse(needs.Substring(8), NumberStyles.Float, CultureInfo.InvariantCulture, out def.NeedsHideout);
                    def.Cultures = Set(Attr(t, "culture"));
                    def.Seasons = Set(Attr(t, "season"));
                    string place = Attr(t, "place");
                    if (place != null)
                    {
                        def.Place = PlaceCondition.Parse(place, out string wrong);
                        if (def.Place == null) { Log.Info($"tales: {def.Id}: place=\"{place}\": {wrong}; left out"); continue; }
                        string[] hours = (Attr(t, "hours") ?? "").Split('-');
                        if (hours.Length == 2 && float.TryParse(hours[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float h0) && float.TryParse(hours[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float h1)) def.Hours = Tuple.Create(h0, h1);
                        if (float.TryParse(Attr(t, "share"), NumberStyles.Float, CultureInfo.InvariantCulture, out float share)) def.Share = share;
                        if (float.TryParse(Attr(t, "share_robbed"), NumberStyles.Float, CultureInfo.InvariantCulture, out float robbed)) def.ShareRobbed = robbed;
                    }
                    def.War = Attr(t, "war") == "1";
                    def.Raided = Attr(t, "raided") == "1";
                    foreach (XmlNode c in t.ChildNodes)
                    {
                        switch (c.Name)
                        {
                            case "person": def.People[Attr(c, "id")] = Attr(c, "male") != "0"; break;
                            case "form": def.Forms.Add(new TaleForm { Hook = Attr(c, "hook"), Text = Attr(c, "text"), Male = Attr(c, "male") == null ? (bool?)null : Attr(c, "male") != "0" }); break;
                            case "leave": def.Leave[Attr(c, "outcome")] = Attr(c, "props") ?? ""; break;
                            case "rumour": def.Rumours.Add((Attr(c, "flag"), Attr(c, "text"))); break;
                            case "stage": def.Stages[Attr(c, "id")] = ReadStage(c); break;
                        }
                    }
                    _all[def.Id] = def;
                }
                Log.Info($"tales: {_all.Count - before} in {name}: {string.Join(", ", _all.Keys.Skip(before))}");
            }
            catch (Exception e)
            {
                Log.Info($"tales: {file}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static readonly HashSet<string> NotEffects = new HashSet<string> { "id", "text", "say", "if", "go", "end", "log" };

        private static TaleStage ReadStage(XmlNode n)
        {
            var s = new TaleStage { Id = Attr(n, "id"), Kind = Attr(n, "kind") ?? "talk", Person = Attr(n, "person"), Who = Attr(n, "who"), To = Attr(n, "to"), Then = Attr(n, "then"), Fail = Attr(n, "fail"), Text = Attr(n, "text"), Line = Attr(n, "line"), Log = Attr(n, "log"), Where = Attr(n, "where") };
            int.TryParse(Attr(n, "count"), out s.Count);
            float.TryParse(Attr(n, "days"), NumberStyles.Float, CultureInfo.InvariantCulture, out s.Days);
            foreach (XmlNode c in n.ChildNodes)
            {
                if (c.Name != "choice") continue;
                var ch = new TaleChoice { Id = Attr(c, "id"), Text = Attr(c, "text"), Say = Attr(c, "say"), Go = Attr(c, "go"), End = Attr(c, "end"), Log = Attr(c, "log") };
                string cond = Attr(c, "if");
                if (cond != null) ch.If.AddRange(cond.Split(','));
                foreach (XmlAttribute a in c.Attributes) if (!NotEffects.Contains(a.Name)) ch.Do[a.Name] = a.Value;
                s.Choices.Add(ch);
            }
            return s;
        }
    }

    /// <summary>A tale under way.</summary>
    public sealed class TaleRun
    {
        public string Tale, Find, Stage, Town, Village, Hideout, Hero, Person, QuestId = "", Town2, Village2;
        public int Form;   // which telling: 0 the tale's own, then its forms
        public string Realm, Realm2;   // who held Town and Town2 when last looked (Reconcile)
        public string Place, Lead, Rob;   // R-125: the land's place it began at, where its lead is (word:x:y), the robbery it's about (LandMeetings)
        public double StageDay, Day0;
        public readonly HashSet<string> Flags = new HashSet<string>();
        public readonly HashSet<string> Prayed = new HashSet<string>();
        public float AtX, AtY;

        public TaleDef Def => TaleBook.All.TryGetValue(Tale ?? "", out TaleDef d) ? d : null;
        public TaleStage Cur => Def != null && Def.Stages.TryGetValue(Stage ?? "", out TaleStage s) ? s : null;
        public Settlement TownS => Settlement.Find(Town ?? "");
        public Settlement VillageS => Settlement.Find(Village ?? "");
        public Settlement Town2S => Settlement.Find(Town2 ?? "");
        public Settlement Village2S => Settlement.Find(Village2 ?? "");
        public Settlement HideoutS => string.IsNullOrEmpty(Hideout) ? null : Settlement.Find(Hideout);
        public Hero HeroH => string.IsNullOrEmpty(Hero) ? null : TaleWorlds.CampaignSystem.Campaign.Current.AliveHeroes.FirstOrDefault(h => h.StringId == Hero);

        public string Row()
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Join("\t", Tale, Find, Stage, Town ?? "", Village ?? "", Hideout ?? "", Hero ?? "", Person ?? "", QuestId ?? "", StageDay.ToString("F3", inv), Day0.ToString("F3", inv),
                string.Join(",", Flags), string.Join(",", Prayed), AtX.ToString("F1", inv), AtY.ToString("F1", inv), Town2 ?? "", Village2 ?? "", Form.ToString(inv), Realm ?? "", Realm2 ?? "",
                Place ?? "", Lead ?? "", Rob ?? "");
        }

        public static TaleRun Parse(string row)
        {
            string[] f = row.Split('\t');
            if (f.Length < 15) return null;
            var inv = CultureInfo.InvariantCulture;
            var r = new TaleRun { Tale = f[0], Find = f[1], Stage = f[2], Town = f[3], Village = f[4], Hideout = f[5], Hero = f[6], Person = f[7], QuestId = f[8] };
            double.TryParse(f[9], NumberStyles.Float, inv, out r.StageDay);
            double.TryParse(f[10], NumberStyles.Float, inv, out r.Day0);
            foreach (string x in f[11].Split(',')) if (x.Length > 0) r.Flags.Add(x);
            foreach (string x in f[12].Split(',')) if (x.Length > 0) r.Prayed.Add(x);
            float.TryParse(f[13], NumberStyles.Float, inv, out r.AtX);
            float.TryParse(f[14], NumberStyles.Float, inv, out r.AtY);
            if (f.Length >= 18)
            {
                r.Town2 = f[15];
                r.Village2 = f[16];
                int.TryParse(f[17], NumberStyles.Integer, inv, out r.Form);
            }
            if (f.Length >= 20)
            {
                r.Realm = f[18];
                r.Realm2 = f[19];
            }
            if (f.Length >= 23)
            {
                r.Place = f[20];
                r.Lead = f[21];
                r.Rob = f[22];
            }
            return r;
        }
    }

    /// <summary>The saved runs, what became of each find, and the talk.</summary>
    public class TalesBehavior : CampaignBehaviorBase
    {
        public const int MaxRuns = 8;
        /// <summary>A tale isn't offered again for this long after it ends: the short wait while it has a telling not yet heard.</summary>
        public const float AgainDays = 4f, AgainHeardDays = 12f;
        /// <summary>A find where a tale ended shows what it left for this long; then another tale can come to it.</summary>
        public const float RehostDays = 20f;
        public const float RaidedMetres = 5000f;
        /// <summary>The test words' season: what a run can't wait for (see CampaignTicker.ForcedHour).</summary>
        public static string ForcedSeason;
        public static TalesBehavior Instance { get; private set; }

        public readonly List<TaleRun> Runs = new List<TaleRun>();
        public readonly Dictionary<string, string> Finished = new Dictionary<string, string>();   // find id -> tale|outcome
        private readonly Dictionary<string, double> _lastDone = new Dictionary<string, double>();
        private readonly Dictionary<string, double> _finishedOn = new Dictionary<string, double>();   // find id -> day
        private readonly Dictionary<string, int> _told = new Dictionary<string, int>();   // tale -> how many times it has ended
        private List<string> _runRows = new List<string>(), _finishedRows = new List<string>(), _doneRows = new List<string>(), _finishedOnRows = new List<string>(), _toldRows = new List<string>();

        public int Ended { get; private set; }
        /// <summary>This session, what the world did to tales: someone taking a dead notable's place, a town under new masters, a tale overtaken.</summary>
        public int Recast { get; private set; }
        public int NewMasters { get; private set; }
        public int Overtaken { get; private set; }
        public string LastEnd { get; private set; } = "";
        public string LastAnswer { get; private set; } = "";

        public TalesBehavior() { Instance = this; }

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
        }

        public override void SyncData(IDataStore dataStore)
        {
            var inv = CultureInfo.InvariantCulture;
            if (dataStore.IsSaving)
            {
                _runRows = Runs.Where(r => r.Stage != TaleBook.Start).Select(r => r.Row()).ToList();
                _finishedRows = Finished.Select(kv => kv.Key + "|" + kv.Value).ToList();
                _doneRows = _lastDone.Select(kv => kv.Key + "|" + kv.Value.ToString("F2", inv)).ToList();
                _finishedOnRows = _finishedOn.Select(kv => kv.Key + "|" + kv.Value.ToString("F2", inv)).ToList();
                _toldRows = _told.Select(kv => kv.Key + "|" + kv.Value.ToString(inv)).ToList();
            }
            dataStore.SyncData("cwe_tale_runs", ref _runRows);
            dataStore.SyncData("cwe_tale_finished", ref _finishedRows);
            dataStore.SyncData("cwe_tale_done", ref _doneRows);
            dataStore.SyncData("cwe_tale_finished_on", ref _finishedOnRows);
            dataStore.SyncData("cwe_tale_told", ref _toldRows);
            if (!dataStore.IsLoading) return;
            Runs.Clear();
            foreach (string row in _runRows ?? new List<string>())
            {
                TaleRun r = TaleRun.Parse(row);
                if (r != null) Runs.Add(r);
            }
            Finished.Clear();
            foreach (string row in _finishedRows ?? new List<string>())
            {
                int bar = row.IndexOf('|');
                if (bar > 0) Finished[row.Substring(0, bar)] = row.Substring(bar + 1);
            }
            _lastDone.Clear();
            foreach (string row in _doneRows ?? new List<string>())
            {
                int bar = row.LastIndexOf('|');
                if (bar > 0 && double.TryParse(row.Substring(bar + 1), NumberStyles.Float, inv, out double d)) _lastDone[row.Substring(0, bar)] = d;
            }
            _finishedOn.Clear();
            foreach (string row in _finishedOnRows ?? new List<string>())
            {
                int bar = row.LastIndexOf('|');
                if (bar > 0 && double.TryParse(row.Substring(bar + 1), NumberStyles.Float, inv, out double d)) _finishedOn[row.Substring(0, bar)] = d;
            }
            _told.Clear();
            foreach (string row in _toldRows ?? new List<string>())
            {
                int bar = row.LastIndexOf('|');
                if (bar > 0 && int.TryParse(row.Substring(bar + 1), NumberStyles.Integer, inv, out int n)) _told[row.Substring(0, bar)] = n;
            }
        }

        // ---------------------------------------------------------------- offering and running

        /// <summary>Whether a tale can be offered at a find now: nothing over here lately, not running, not told too lately, not too
        /// many under way, and the land, the season and what it needs are right.</summary>
        public bool Offerable(TaleDef def, Wayside.Find f)
        {
            if (def == null || Finished.ContainsKey(f.Id)) return false;
            if (Runs.Any(r => r.Tale == def.Id && r.Stage != TaleBook.Start)) return false;
            if (Runs.Count(r => r.Stage != TaleBook.Start) >= MaxRuns) return false;
            if (_lastDone.TryGetValue(def.Id, out double d) && CampaignTime.Now.ToDays - d < Again(def)) return false;
            return Fits(def, f);
        }

        public static string SeasonNow => ForcedSeason ?? CampaignTime.Now.GetSeasonOfYear.ToString().ToLowerInvariant();

        /// <summary>The world's side of it: land, season, war, a raid, a camp near.</summary>
        public static bool Fits(TaleDef def, Wayside.Find f)
        {
            Locate(f);
            if ((def.Place != null || f.Land != null) && !LandMeetings.Fits(def, f)) return false;   // (a place of the land's takes only its own events, and they only it)
            if (def.Cultures != null && !def.Cultures.Contains(f.LandCulture ?? "")) return false;
            if (def.Seasons != null && !def.Seasons.Contains(SeasonNow)) return false;
            if (def.War && !AtWar(Settlement.Find(f.Town ?? "")?.MapFaction)) return false;
            if (def.Raided && RaidedNear(f.Road) == null) return false;
            if (def.NeedsHideout > 0f && NearestCamp(f.Road, def.NeedsHideout) == null) return false;
            return true;
        }

        private static bool AtWar(IFaction realm) => realm != null && Kingdom.All.Any(k => k != realm && !k.IsEliminated && realm.IsAtWarWith(k));

        public static Settlement RaidedNear(Vec2 at) =>
            Settlement.All.Where(s => s.IsVillage && s.Village.VillageState == Village.VillageStates.Looted && (LivingWorld.MapToScene(s.Position.ToVec2()) - at).Length < RaidedMetres)
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - at).LengthSquared).FirstOrDefault();

        /// <summary>The settlements around a find, worked out once: they never move.</summary>
        public static void Locate(Wayside.Find f)
        {
            if (f.Located) return;
            f.Located = true;
            List<Settlement> near = Settlement.All.Where(s => s.IsTown || s.IsVillage).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - f.Road).LengthSquared).ToList();
            List<Settlement> towns = near.Where(s => s.IsTown).Take(4).ToList(), villages = near.Where(s => s.IsVillage).Take(4).ToList();
            f.TownsNear = towns.Select(s => s.StringId).ToList();
            f.VillagesNear = villages.Select(s => s.StringId).ToList();
            f.Town = towns.ElementAtOrDefault(0)?.StringId;
            f.Town2 = towns.ElementAtOrDefault(1)?.StringId;
            f.Village = villages.ElementAtOrDefault(0)?.StringId;
            f.Village2 = villages.ElementAtOrDefault(1)?.StringId;
            f.LandCulture = villages.ElementAtOrDefault(0)?.Culture?.StringId;
        }

        /// <summary>A place a new tale can send the player to: not under siege, not burned or being burned.</summary>
        private static bool OpenNow(string id)
        {
            Settlement s = Settlement.Find(id);
            return s != null && !s.IsUnderSiege && !(s.IsVillage && (s.Village.VillageState == Village.VillageStates.Looted || s.Village.VillageState == Village.VillageStates.BeingRaided));
        }

        /// <summary>Those open now first, nearest first; then the rest, if everything near is shut.</summary>
        private static List<string> OpenFirst(List<string> near) => near.Where(OpenNow).Concat(near.Where(id => !OpenNow(id))).ToList();

        /// <summary>How many times this tale has ended; the next telling comes from that.</summary>
        public int Told(string tale) => _told.TryGetValue(tale, out int n) ? n : 0;

        public int NextForm(TaleDef def) => Told(def.Id) % (def.Forms.Count + 1);

        public float Again(TaleDef def) => Told(def.Id) <= def.Forms.Count ? AgainDays : AgainHeardDays;

        public string HookOf(TaleDef def)
        {
            int form = NextForm(def);
            return form == 0 ? def.Hook : def.Forms[form - 1].Hook;
        }

        /// <summary>What this find has to tell just now: a tale running here; its own, if that can be told; or another of its kind that
        /// can, the least told first, so a find with a tale isn't left plain. A find where one ended stays as it was left for
        /// <see cref="RehostDays"/>. taken: tales on offer at finds in sight. Finds the plan gave no tale have none.</summary>
        public string TaleFor(Wayside.Find f, ICollection<string> taken = null)
        {
            TaleRun here = Runs.FirstOrDefault(r => r.Find == f.Id && r.Stage != TaleBook.Start);
            if (here != null) return here.Tale;
            if (f.Tale == null && f.Land == null) return null;
            if (Finished.ContainsKey(f.Id))
            {
                if (_finishedOn.TryGetValue(f.Id, out double d) && CampaignTime.Now.ToDays - d < RehostDays) return null;
                Finished.Remove(f.Id);
                _finishedOn.Remove(f.Id);
            }
            bool Free(TaleDef t) => (taken == null || !taken.Contains(t.Id)) && Offerable(t, f);
            if (f.Tale != null && TaleBook.All.TryGetValue(f.Tale, out TaleDef own) && Free(own)) return own.Id;
            return TaleBook.All.Values.Where(t => t.Finds.Contains(f.Kind) && t.Id != f.Tale && Free(t)).OrderBy(t => Told(t.Id)).ThenBy(t => TaleBook.Hash(WorldStory.QuestSalt.Prefix + f.Id + t.Id)).FirstOrDefault()?.Id;
        }

        public static Settlement NearestCamp(Vec2 at, float within)
        {
            Settlement best = null;
            float bd = within;
            foreach (Hideout h in Hideout.All)
            {
                if (!h.IsInfested) continue;
                float d = (LivingWorld.MapToScene(h.Settlement.Position.ToVec2()) - at).Length;
                if (d < bd) { bd = d; best = h.Settlement; }
            }
            return best;
        }

        private static readonly string[] Men = { "Oswin", "Bran", "Tolan", "Haldor", "Ivo", "Garet", "Marek", "Corin", "Yusa", "Temur", "Aldan", "Rurik" };
        private static readonly string[] Women = { "Maren", "Edda", "Sefa", "Ilva", "Oda", "Runa", "Tessa", "Nazli", "Aiga", "Brida", "Helga", "Ysolt" };

        /// <summary>A person's name, drawn from the find, so it's the same when they're met again. The nameplate shows it; their lines don't say it.</summary>
        public static string NameOf(string find, string person, bool male)
        {
            string ours = LandMeetings.NameOf(find, person, male);
            if (ours != null) return ours;
            string[] names = male ? Men : Women;
            return names[(TaleBook.Hash(WorldStory.QuestSalt.Prefix + find + "/" + person) & 0x7fffffff) % names.Length];
        }

        /// <summary>Whether a person in a tale is a man, in this telling: a form may change the first person.</summary>
        public static bool IsMale(TaleDef def, string person, int form)
        {
            if (form > 0 && form <= def.Forms.Count && def.Forms[form - 1].Male.HasValue && def.Stages.TryGetValue(TaleBook.Start, out TaleStage s) && s.Person == person) return def.Forms[form - 1].Male.Value;
            return person == null || !def.People.TryGetValue(person, out bool male) || male;
        }

        /// <summary>A run begun at a find: its places, its telling, person's name and (a tale that needs one) camp fixed now.</summary>
        public TaleRun Begin(TaleDef def, Wayside.Find f)
        {
            TaleRun run = Runs.FirstOrDefault(r => r.Tale == def.Id && r.Find == f.Id);
            if (run != null) return run;
            Locate(f);
            int form = NextForm(def);
            string first = def.Stages.TryGetValue(TaleBook.Start, out TaleStage s) ? s.Person : null;
            List<string> towns = OpenFirst(f.TownsNear), villages = OpenFirst(f.VillagesNear);
            if (def.Raided && RaidedNear(f.Road) != null) villages.Insert(0, RaidedNear(f.Road).StringId);   // (its own village is the burned one)
            Robbery robbery = f.Land != null && def.Place != null && def.Place.Asks("robbed") ? f.Rob ?? LandMeetings.RobberyNear(f.Land.X, f.Land.Y, LandMeetings.RobbedMetres, RobberyLog.KeepDays) : null;
            if (robbery != null && Settlement.Find(robbery.Home)?.IsVillage == true) villages.Insert(0, robbery.Home);   // (the robbed are of that village)
            villages = villages.Distinct().ToList();
            run = new TaleRun
            {
                Tale = def.Id, Find = f.Id, Stage = TaleBook.Start, Day0 = CampaignTime.Now.ToDays, StageDay = CampaignTime.Now.ToDays, Form = form,
                Town = towns.ElementAtOrDefault(0), Town2 = towns.ElementAtOrDefault(1), Village = villages.ElementAtOrDefault(0), Village2 = villages.ElementAtOrDefault(1),
                Person = NameOf(f.Id, first, IsMale(def, first, form)), AtX = f.Road.x, AtY = f.Road.y,
            };
            run.Realm = run.TownS?.MapFaction?.StringId;
            run.Realm2 = run.Town2S?.MapFaction?.StringId;
            if (def.NeedsHideout > 0f) run.Hideout = NearestCamp(f.Road, def.NeedsHideout)?.StringId;
            run.Hero = HeroFor(run, "town_merchant")?.StringId;
            if (f.Land != null) LandMeetings.Begin(run, def, f, robbery);
            Runs.Add(run);
            return run;
        }

        /// <summary>town, village, town2, village2: the run's settlement of that name.</summary>
        public static Settlement Place(TaleRun run, string place)
        {
            switch (place)
            {
                case "town": return run.TownS;
                case "village": return run.VillageS;
                case "town2": return run.Town2S;
                case "village2": return run.Village2S;
            }
            return null;
        }

        /// <summary>The settlement a who is in: "village2_headman" is at village2.</summary>
        public static Settlement PlaceOf(TaleRun run, string who) => who == null ? null : Place(run, who.Split('_')[0]);

        private static Hero HeroFor(TaleRun run, string who)
        {
            Settlement at = PlaceOf(run, who);
            if (at == null) return null;
            switch (who.Split('_')[1])
            {
                case "merchant": return at.Notables.FirstOrDefault(n => n.IsMerchant) ?? at.Notables.FirstOrDefault();
                case "gang": return at.Notables.FirstOrDefault(n => n.IsGangLeader) ?? at.Notables.FirstOrDefault();
                case "headman": return at.Notables.FirstOrDefault(n => n.IsHeadman) ?? at.Notables.FirstOrDefault();
            }
            return null;
        }

        /// <summary>A stage's opening line, in this telling.</summary>
        public static string TextOf(TaleRun run, TaleStage s)
        {
            if (s.Id == TaleBook.Start && run.Form > 0 && run.Form <= (run.Def?.Forms.Count ?? 0)) return Say(run, $"{s.Id}_form{run.Form}", run.Def.Forms[run.Form - 1].Text);
            return Say(run, s.Id, s.Text);
        }

        public static string Say(TaleRun run, string id, string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var t = new TextObject($"{{=cwe_tale_{run.Tale}_{id}}}{raw}");
            t.SetTextVariable("TOWN", run.TownS?.Name ?? new TextObject("the town"));
            t.SetTextVariable("VILLAGE", run.VillageS?.Name ?? new TextObject("the village"));
            t.SetTextVariable("TOWN2", run.Town2S?.Name ?? new TextObject("the far town"));
            t.SetTextVariable("VILLAGE2", run.Village2S?.Name ?? new TextObject("the next village"));
            t.SetTextVariable("PERSON", run.Person ?? "");
            t.SetTextVariable("HERO", run.HeroH?.Name ?? new TextObject("the merchant"));
            string rumour = run.Def?.Rumours.FirstOrDefault(x => run.Flags.Contains(x.Flag)).Text;
            t.SetTextVariable("RUMOUR", rumour ?? "");
            LandMeetings.Fill(t, run, raw);
            return t.ToString();
        }

        public static bool Allowed(TaleRun run, TaleChoice c)
        {
            foreach (string cond in c.If)
            {
                string[] f = cond.Trim().Split(':');
                switch (f[0])
                {
                    case "skill":
                        SkillObject s = MBObjectManager.Instance.GetObject<SkillObject>(f[1]);
                        if (s == null || Hero.MainHero.GetSkillValue(s) < int.Parse(f[2])) return false;
                        break;
                    case "gold":
                        if (Hero.MainHero.Gold < int.Parse(f[1])) return false;
                        break;
                    case "item":
                        ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(f[1]);
                        if (item == null || MobileParty.MainParty.ItemRoster.GetItemNumber(item) < int.Parse(f[2])) return false;
                        break;
                    case "flag":
                        if (!run.Flags.Contains(f[1])) return false;
                        break;
                    case "near":
                    case "robbed":
                    case "norobbed":
                    case "camp":
                        if (!LandMeetings.Allowed(run, f)) return false;
                        break;
                }
            }
            return true;
        }

        /// <summary>The choice taken: its effects, then on to the next stage or the tale's end. Returns the answer.</summary>
        public string Take(TaleRun run, TaleChoice c)
        {
            TaleStage from = run.Cur;
            string answer = Say(run, $"{from?.Id}_{c.Id}_say", c.Say);
            foreach (var kv in c.Do) Effect(run, kv.Key, kv.Value);
            Log.Info($"tales: {run.Tale} at {run.Find}, {from?.Id}: {c.Id}");
            LastAnswer = answer;
            if (c.End != null) End(run, c.End);
            else if (c.Go != null) Enter(run, c.Go, c.Log);
            else if (run.Stage == TaleBook.Start) Runs.Remove(run);   // said no: the tale waits as it was
            return answer;
        }

        public void Enter(TaleRun run, string stage, string log = null)
        {
            if (stage != null && stage.StartsWith("end:")) { End(run, stage.Substring(4)); return; }   // (a lead followed to its place and nothing more to say)
            bool first = run.Stage == TaleBook.Start && stage != TaleBook.Start;
            run.Stage = stage;
            run.StageDay = CampaignTime.Now.ToDays;
            TaleStage s = run.Cur;
            if (s == null) { Log.Info($"tales: {run.Tale} has no stage {stage}"); End(run, "broken"); return; }
            if (s.Who != null) run.Hero = HeroFor(run, s.Who)?.StringId;
            Settlement target = s.Kind == "hero" ? PlaceOf(run, s.Who) : s.Kind == "hideout" ? run.HideoutS : Place(run, s.To ?? s.Where);
            if (s.Kind == "hideout" && run.HideoutS != null) HideoutNative.SetSpottedFlag(run.HideoutS, true);
            if (target != null) TravelFamiliarityBehavior.Instance?.AddPin(LivingWorld.MapToScene(target.Position.ToVec2()));
            if (s.Kind == "seek" && !LandMeetings.Pencil(run, s.To)) { Log.Info($"tales: {run.Tale}: nothing of kind {s.To} near to seek"); End(run, "lapsed"); return; }
            string line = Say(run, $"{s.Id}_log", log ?? s.Log);
            TaleQuest q = first ? TaleQuest.Open(run) : TaleQuest.Of(run);
            if (!string.IsNullOrEmpty(line))
            {
                q?.Note(line);
                InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
            }
            Log.Info($"tales: {run.Tale} at {run.Find}: stage {stage} ({s.Kind}{(run.HeroH != null && s.Kind == "hero" ? ", " + run.HeroH.Name : "")})");
            Tales.Instance?.Staged(run);
        }

        public void End(TaleRun run, string outcome)
        {
            Runs.Remove(run);
            Finished[run.Find] = run.Tale + "|" + outcome;
            _finishedOn[run.Find] = CampaignTime.Now.ToDays;
            _lastDone[run.Tale] = CampaignTime.Now.ToDays;
            _told[run.Tale] = Told(run.Tale) + 1;
            Ended++;
            LastEnd = $"{run.Tale}: {outcome}";
            if (outcome == "lapsed") TaleQuest.Of(run)?.Note(Say(run, "lapsed", "Too long has gone by. Whatever came of it, it came without you."));
            TaleQuest.Of(run)?.Close(outcome == "lapsed" || outcome == OvertakenOutcome);
            Log.Info($"tales: {run.Tale} at {run.Find} ends: {outcome}");
            Tales.Instance?.Ended(run);
        }

        // ---------------------------------------------------------------- when the world moves under a tale

        public const string OvertakenOutcome = "overtaken";

        private void Hourly()
        {
            if (!BattleSettings.AliveWaysideTales) return;
            foreach (TaleRun run in Runs.ToList())
            {
                // (A throw in a campaign listener stops campaign time.)
                try { if (run.Stage != TaleBook.Start && !(run == _talk && Campaign.Current.ConversationManager.IsConversationInProgress)) Reconcile(run); }
                catch (Exception e) { Log.Info($"tales: {run.Tale}: {e.GetType().Name}: {e.Message}"); }
            }
        }

        /// <summary>Whether a tale still has business at this place: a stage from here on is there.</summary>
        private static bool StillNeeds(TaleRun run, string place)
        {
            TaleDef def = run.Def;
            var seen = new HashSet<string>();
            var todo = new Stack<string>();
            todo.Push(run.Stage);
            while (todo.Count > 0)
            {
                string id = todo.Pop();
                if (id == null || !seen.Add(id) || !def.Stages.TryGetValue(id, out TaleStage s)) continue;
                if (s.Where == place || s.To == place || (s.Who != null && s.Who.StartsWith(place + "_"))) return true;
                todo.Push(s.Then);
                todo.Push(s.Fail);
                foreach (TaleChoice c in s.Choices) todo.Push(c.Go);
            }
            return false;
        }

        private void Tell(TaleRun run, string line)
        {
            TaleQuest.Of(run)?.Note(line);
            InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
            Log.Info($"tales: {run.Tale} at {run.Find}, {run.Stage}: {line}");
        }

        /// <summary>What has changed under a tale, each hour: what the world does comes first, and nothing fails the player for it.
        /// A village it still has business in raided: it's over, told so. A notable it waits on dead: the next one there, or over if
        /// there's nobody. A town changing hands: told, and it goes on, since notables stay; a crime the old watch knew dies with
        /// them. A town under siege: it waits (a gate meeting holds off) until it lapses. No tale waits on a lord.</summary>
        public void Reconcile(TaleRun run)
        {
            TaleDef def = run.Def;
            TaleStage s = run.Cur;
            if (def == null || s == null) return;
            foreach (string place in new[] { "village", "village2" })
            {
                Settlement v = Place(run, place);
                if (v?.Village == null || !StillNeeds(run, place)) continue;
                Village.VillageStates state = v.Village.VillageState;
                // (A tale that began on a burned village only minds it being burned again.)
                if (state != Village.VillageStates.BeingRaided && (state != Village.VillageStates.Looted || (def.Raided && place == "village"))) continue;
                Tell(run, new TextObject("{=cwe_tale_any_raided}Raiders have been through {THERE}. There's no one there to see now, and this is past mending.").SetTextVariable("THERE", v.Name).ToString());
                Overtaken++;
                End(run, OvertakenOutcome);
                return;
            }
            if (s.Kind == "hero" && run.HeroH == null)
            {
                string was = Hero.Find(run.Hero ?? "")?.Name?.ToString() ?? new TextObject("{=cwe_tale_any_someone}The one you were to see").ToString();
                Settlement there = PlaceOf(run, s.Who);
                run.Hero = HeroFor(run, s.Who)?.StringId;
                if (run.HeroH == null)
                {
                    Tell(run, new TextObject("{=cwe_tale_any_nobody}{WAS} has died, and there's nobody at {THERE} to take it to.").SetTextVariable("WAS", was).SetTextVariable("THERE", there?.Name ?? TextObject.GetEmpty()).ToString());
                    Overtaken++;
                    End(run, OvertakenOutcome);
                    return;
                }
                Recast++;
                Tell(run, new TextObject("{=cwe_tale_any_recast}{WAS} has died. {HERO} at {THERE} will hear you now.").SetTextVariable("WAS", was).SetTextVariable("HERO", run.HeroH.Name).SetTextVariable("THERE", there?.Name ?? TextObject.GetEmpty()).ToString());
            }
            NoteMasters(run, run.TownS, "town", ref run.Realm);
            NoteMasters(run, run.Town2S, "town2", ref run.Realm2);
        }

        private void NoteMasters(TaleRun run, Settlement town, string place, ref string seen)
        {
            IFaction now = town?.MapFaction;
            if (now == null || now.StringId == seen) return;
            bool first = string.IsNullOrEmpty(seen);
            seen = now.StringId;
            if (first) return;
            if (place == "town") run.Flags.Add(NewMastersFlag);
            if (!StillNeeds(run, place)) return;
            NewMasters++;
            Tell(run, new TextObject("{=cwe_tale_any_masters}{THERE} has changed hands: it's held for {REALM} now.{WAR}")
                .SetTextVariable("THERE", town.Name).SetTextVariable("REALM", now.Name)
                .SetTextVariable("WAR", Hero.MainHero.MapFaction != null && Hero.MainHero.MapFaction.IsAtWarWith(now) ? new TextObject("{=cwe_tale_any_masters_war} They're at war with you.") : TextObject.GetEmpty()).ToString());
        }

        public const string NewMastersFlag = "new_masters";

        /// <summary>An outcome reached at this find, if the tale is over here.</summary>
        public string OutcomeAt(string find, out TaleDef def)
        {
            def = null;
            if (!Finished.TryGetValue(find, out string v)) return null;
            int bar = v.IndexOf('|');
            if (bar < 0) return null;
            TaleBook.All.TryGetValue(v.Substring(0, bar), out def);
            return v.Substring(bar + 1);
        }

        public void Prayed(string place)
        {
            foreach (TaleRun run in Runs.ToList())
            {
                TaleStage s = run.Cur;
                if (s?.Kind != "shrines") continue;
                run.Prayed.Add(place);
                Log.Info($"tales: {run.Tale}: {run.Prayed.Count} of {s.Count} shrines");
                if (run.Prayed.Count < s.Count)
                {
                    InformationManager.DisplayMessage(new InformationMessage($"That's {run.Prayed.Count} of the {s.Count} said."));
                    continue;
                }
                Enter(run, s.Then);
            }
        }

        private void Effect(TaleRun run, string key, string value)
        {
            MobileParty party = MobileParty.MainParty;
            Hero me = TaleWorlds.CampaignSystem.Hero.MainHero;
            string[] f = value.Split(':');
            int N(int at) => int.Parse(f[at], CultureInfo.InvariantCulture);
            switch (key.TrimEnd('2'))   // (relation2: a second of the same on one choice)
            {
                case "gold":
                    if (N(0) > 0) GiveGoldAction.ApplyBetweenCharacters(null, me, N(0), false);
                    else GiveGoldAction.ApplyBetweenCharacters(me, null, -N(0), false);
                    break;
                case "item":
                    ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(f[0]);
                    if (item != null) party.ItemRoster.AddToCounts(item, N(1));
                    break;
                case "morale": party.RecentEventsMorale += N(0); break;
                case "renown": Clan.PlayerClan?.AddRenown(N(0)); break;
                case "relation":
                    IEnumerable<Hero> who = f[0] == "hero" ? (run.HeroH != null ? new[] { run.HeroH } : new Hero[0]) : Place(run, f[0])?.Notables ?? Enumerable.Empty<Hero>();
                    foreach (Hero h in who.ToList()) ChangeRelationAction.ApplyPlayerRelation(h, N(1), false, true);
                    break;
                case "crime":
                    IFaction realm = (run.TownS ?? run.VillageS)?.MapFaction;
                    if (run.Flags.Contains(NewMastersFlag)) Log.Info($"tales: {run.Tale}: the crime dies with the old watch");   // (the town has new masters, who never heard of it)
                    else if (realm != null) ChangeCrimeRatingAction.Apply(realm, N(0), true);
                    break;
                case "trait":
                    TraitObject trait = f[0] == "Mercy" ? DefaultTraits.Mercy : f[0] == "Honor" ? DefaultTraits.Honor : f[0] == "Generosity" ? DefaultTraits.Generosity : f[0] == "Valor" ? DefaultTraits.Valor : f[0] == "Calculating" ? DefaultTraits.Calculating : null;
                    if (trait != null) TaleWorlds.CampaignSystem.CharacterDevelopment.TraitLevelingHelper.OnIncidentResolved(trait, N(1));
                    break;
                case "xp":
                    SkillObject skill = MBObjectManager.Instance.GetObject<SkillObject>(f[0]);
                    if (skill != null) me.AddSkillXp(skill, N(1));
                    break;
                case "flag": run.Flags.Add(value); break;
                case "pencil": LandMeetings.Pencil(run, value); break;
                case "reveal":
                    Settlement camp = run.HideoutS ?? NearestCamp(new Vec2(run.AtX, run.AtY), 8000f);
                    if (camp != null)
                    {
                        run.Hideout = camp.StringId;
                        HideoutNative.SetSpottedFlag(camp, true);
                        TravelFamiliarityBehavior.Instance?.AddPin(LivingWorld.MapToScene(camp.Position.ToVec2()));
                    }
                    break;
                case "fact": Deed(run, Say(run, "fact", value)); break;
                case "troop":
                    CharacterObject basic = (run.VillageS ?? run.TownS)?.Culture?.BasicTroop;
                    if (basic != null) party.MemberRoster.AddToCounts(basic, N(0));
                    break;
                case "hearth":
                    Village v = Place(run, f[0])?.Village;
                    if (v != null) v.Hearth = Math.Max(10f, v.Hearth + N(1));
                    break;
                case "prosperity":
                    Town rich = Place(run, f[0])?.Town;
                    if (rich != null) rich.Prosperity += N(1);
                    break;
                case "security":
                    Town safe = Place(run, f[0])?.Town;
                    if (safe != null) safe.Security += N(1);
                    break;
                case "loyalty":
                    Town loyal = Place(run, f[0])?.Town;
                    if (loyal != null) loyal.Loyalty += N(1);
                    break;
                default: Log.Info($"tales: unknown effect {key}"); break;
            }
        }

        private static void Deed(TaleRun run, string what)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            Vec2 map = LivingWorld.SceneToMap(new Vec2(run.AtX, run.AtY));
            Settlement where = run.VillageS ?? run.TownS;
            var f = new Fact { Kind = FactKind.Deed, Importance = Importance.Local, Truth = Truth.True, Text = $"{RoadsideExtras.Who()} {what}.", X = map.x, Y = map.y, Settlement = where?.StringId, Hero = null };
            k.Add(f);
            if (where != null) f.Settlements[where.StringId] = f.When;
        }

        // ---------------------------------------------------------------- the talk

        private const int Options = 6;
        private TaleRun _talk;
        private bool _continues;

        private void AddDialogs(CampaignGameStarter st)
        {
            st.AddDialogLine("cwe_tale_start", "start", "cwe_tale_hub", "{=!}{CWE_TALE_TEXT}", PersonTalk, null, 210);
            st.AddPlayerLine("cwe_tale_hero", "hero_main_options", "cwe_tale_hero_r", "{=!}{CWE_TALE_HERO}", HeroTalk, null, 127);
            st.AddDialogLine("cwe_tale_hero_r", "cwe_tale_hero_r", "cwe_tale_hub", "{=!}{CWE_TALE_TEXT}", null, null);
            for (int i = 0; i < Options; i++)
            {
                int k = i;
                st.AddPlayerLine($"cwe_tale_opt_{k}", "cwe_tale_hub", "cwe_tale_r", $"{{=!}}{{CWE_TALE_O{k}}}", () => OptionShown(k), () => OptionTaken(k), 100 - k);
            }
            st.AddDialogLine("cwe_tale_more", "cwe_tale_r", "cwe_tale_hub", "{=!}{CWE_TALE_ANSWER}", () => _continues, null);
            st.AddDialogLine("cwe_tale_bye", "cwe_tale_r", "close_window", "{=!}{CWE_TALE_ANSWER}", () => !_continues, null);
        }

        private bool PersonTalk()
        {
            if (!BattleSettings.AliveWaysideTales || Tales.Instance == null) return false;
            var a = Campaign.Current.ConversationManager.OneToOneConversationAgent as Agent;
            TaleRun run = Tales.Instance.RunOf(a);
            if (run?.Cur == null) return false;
            _talk = run;
            MBTextManager.SetTextVariable("CWE_TALE_TEXT", TextOf(run, run.Cur));
            return true;
        }

        private bool HeroTalk()
        {
            if (!BattleSettings.AliveWaysideTales) return false;
            Hero h = TaleWorlds.CampaignSystem.Hero.OneToOneConversationHero;
            TaleRun run = Runs.FirstOrDefault(r => r.Cur?.Kind == "hero" && r.HeroH == h && h != null);
            if (run == null) return false;
            _talk = run;
            MBTextManager.SetTextVariable("CWE_TALE_HERO", Say(run, run.Cur.Id + "_line", run.Cur.Line));
            MBTextManager.SetTextVariable("CWE_TALE_TEXT", Say(run, run.Cur.Id, run.Cur.Text));
            return true;
        }

        private bool OptionShown(int k)
        {
            if (_talk?.Cur == null || k >= _talk.Cur.Choices.Count) return false;
            TaleChoice c = _talk.Cur.Choices[k];
            if (!Allowed(_talk, c)) return false;
            MBTextManager.SetTextVariable($"CWE_TALE_O{k}", Say(_talk, $"{_talk.Cur.Id}_{c.Id}", c.Text));
            return true;
        }

        private void OptionTaken(int k)
        {
            TaleRun run = _talk;
            TaleStage from = run?.Cur;
            if (from == null) return;
            string answer = Take(run, from.Choices[k]);
            TaleStage next = Runs.Contains(run) ? run.Cur : null;
            _continues = next != null && next != from && (next.Kind == "talk" && next.Person == from.Person);
            if (_continues) answer += " " + TextOf(run, next);
            MBTextManager.SetTextVariable("CWE_TALE_ANSWER", answer);
        }
    }

    /// <summary>The people of the tales in the world, and what the mission must watch for them.</summary>
    public sealed class Tales : MissionLogic
    {
        public static Tales Instance => Mission.Current?.GetMissionBehavior<Tales>();

        private sealed class Held { public Agent Agent; public TaleDef Def; public Wayside.Find Find; public TaleRun Run; public bool Offer; public string Name; }

        private readonly List<Held> _people = new List<Held>();
        private float _t, _next, _leftBehind;
        public int Offered { get; private set; }
        public int Met { get; private set; }
        public string LastObject { get; private set; } = "";
        /// <summary>The name last put on the talk's title: what the test word reads.</summary>
        public string LastPlate = "";
        public const float GateMetres = 350f;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public bool On => BattleSettings.AliveWaysideTales && BattleSettings.AliveWayside && TalesBehavior.Instance != null;

        public TaleRun RunOf(Agent a)
        {
            Held h = _people.FirstOrDefault(x => x.Agent == a);
            if (h == null) return null;
            if (h.Run != null && TalesBehavior.Instance.Runs.Contains(h.Run)) return h.Run;
            if (!h.Offer) return null;
            h.Run = TalesBehavior.Instance.Begin(h.Def, h.Find);
            return h.Run;
        }

        public bool Holds(Agent a) => _people.Any(x => x.Agent == a && x.Agent.IsActive());

        public Agent PersonAt(string findId) => _people.FirstOrDefault(x => x.Find?.Id == findId && x.Agent.IsActive())?.Agent;

        public Agent PersonOf(TaleRun run) => _people.FirstOrDefault(x => x.Run == run && x.Agent.IsActive())?.Agent;

        /// <summary>The name on someone of the tales; null for anyone else.</summary>
        public string NameOf(Agent a) => a == null ? null : (_people.FirstOrDefault(x => x.Agent == a) ?? _gone.FirstOrDefault(x => x.Agent == a))?.Name;

        private static readonly FieldInfo AgentName = typeof(Agent).GetField("_name", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>Someone of the tales: a passer-by's body with their own name, on the agent, so everything that reads one has it.</summary>
        private Agent Spawn(Settlement owner, Vec2 at, Vec2 face, bool male, string name)
        {
            Vec3 ground = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f);
            Agent a = AlivePeople.Spawn(Mission, owner, AlivePeople.Kind.Adult, ground, face.IsNonZero() ? face : new Vec2(1f, 0f), male);
            if (a != null) AgentName?.SetValue(a, new TextObject("{=!}" + name));
            return a;
        }

        /// <summary>At a find; bornAt: the find whose tale they're from, which their name comes from.</summary>
        private Agent SpawnAt(Wayside.Find f, string bornAt, TaleDef def, string person, int form, out string name)
        {
            TalesBehavior.Locate(f);
            bool male = TalesBehavior.IsMale(def, person, form);
            name = TalesBehavior.NameOf(bornAt, person, male);
            Vec2 at = f.Land != null ? f.At.AsVec2 : f.At.AsVec2 + f.Normal * 3f;
            Vec2 face = f.Land != null ? LandMeetings.FaceFor(f, at) : (f.Road - at).Normalized();
            return Spawn(Settlement.Find(f.Village ?? ""), at, face, male, name);
        }

        /// <summary>What a find has to tell, out of what the others in sight aren't already telling.</summary>
        public string TaleFor(Wayside.Find f)
        {
            if (!On) return null;
            var taken = new HashSet<string>();
            foreach (Wayside.Find o in Wayside.Instance?.Shown ?? Enumerable.Empty<Wayside.Find>()) if (o != f && o.TaleNow != null) taken.Add(o.TaleNow);
            return TalesBehavior.Instance.TaleFor(f, taken);
        }

        private static bool StagedAt(TaleRun r, Wayside.Find f) => r.Find == f.Id && r.Cur?.Kind == "talk" || r.Find == f.Id && r.Cur?.Kind == "follow";

        /// <summary>A find has come into the world: its tale's person, if it has one now; or someone from a tale who is due to be
        /// met again.</summary>
        public void Shown(Wayside.Find f)
        {
            if (!On || f == null || _people.Any(x => x.Find == f)) return;
            TalesBehavior b = TalesBehavior.Instance;
            TaleRun due = b.Runs.FirstOrDefault(r => r.Cur?.Kind == "meet" && r.Cur.Where == null && CampaignTime.Now.ToDays - r.StageDay >= r.Cur.Days && !_people.Any(x => x.Run == r));
            if (due != null)
            {
                Agent m = SpawnAt(f, due.Find, due.Def, due.Cur.Person, due.Form, out string called);
                if (m != null)
                {
                    _people.Add(new Held { Agent = m, Def = due.Def, Find = f, Run = due, Name = called });
                    Met++;
                    Log.Info($"tales: {due.Tale}'s {due.Cur.Person} stands at {f.Id} to be met again");
                }
                return;
            }
            TaleRun here = b.Runs.FirstOrDefault(r => StagedAt(r, f));
            if (here != null)
            {
                Agent p = SpawnAt(f, here.Find, here.Def, here.Cur.Person, here.Form, out string called);
                if (p != null) _people.Add(new Held { Agent = p, Def = here.Def, Find = f, Run = here, Name = called });
                return;
            }
            if (f.TaleNow == null || !TaleBook.All.TryGetValue(f.TaleNow, out TaleDef def) || !def.Stages.TryGetValue(TaleBook.Start, out TaleStage s) || s.Kind != "talk" || !b.Offerable(def, f)) return;
            Agent o = SpawnAt(f, f.Id, def, s.Person, b.NextForm(def), out string name);
            if (o == null) return;
            _people.Add(new Held { Agent = o, Def = def, Find = f, Offer = true, Name = name });
            Offered++;
            Log.Info($"tales: {def.Id} offered at {f.Id} ({f.Kind})");
        }

        /// <summary>A find has gone from the world: its people go too, unless one is walking with the player.</summary>
        public void Hidden(Wayside.Find f)
        {
            foreach (Held h in _people.Where(x => x.Find == f && x.Run?.Cur?.Kind != "follow").ToList()) Remove(h);
        }

        private void Remove(Held h)
        {
            _people.Remove(h);
            try { if (h.Agent.IsActive()) h.Agent.FadeOut(true, true); } catch (Exception e) { Log.Info($"tales: {e.Message}"); }
        }

        /// <summary>What a rider is told of this find: the tale's hook if it's on offer, or a person from one standing here.</summary>
        public string HookFor(Wayside.Find f)
        {
            if (!On) return null;
            Held h = _people.FirstOrDefault(x => x.Find == f);
            if (h != null) return h.Run != null && !h.Offer ? "Someone by the road is looking your way. Get down and talk." : TalesBehavior.Instance.HookOf(h.Def);
            if (f.TaleNow != null && TaleBook.All.TryGetValue(f.TaleNow, out TaleDef def) && def.Stages.TryGetValue(TaleBook.Start, out TaleStage s) && s.Kind == "object" && TalesBehavior.Instance.Offerable(def, f)) return TalesBehavior.Instance.HookOf(def);
            return null;
        }

        /// <summary>The use key at a find: a tale's thing to look at, if it has one here. True if it was the tale's.</summary>
        public bool ActAt(Wayside.Find f)
        {
            if (!On || f.TaleNow == null || !TaleBook.All.TryGetValue(f.TaleNow, out TaleDef def)) return false;
            if (!def.Stages.TryGetValue(TaleBook.Start, out TaleStage s) || s.Kind != "object" || !TalesBehavior.Instance.Offerable(def, f)) return false;
            ShowObject(TalesBehavior.Instance.Begin(def, f));
            Log.Info($"tales: {def.Id} at {f.Id}: looked at it");
            return true;
        }

        private void ShowObject(TaleRun run)
        {
            var items = run.Cur.Choices.Where(c => TalesBehavior.Allowed(run, c)).Select(c => new InquiryElement(c.Id, TalesBehavior.Say(run, $"{run.Cur.Id}_{c.Id}", c.Text), null)).ToList();
            LastObject = TalesBehavior.TextOf(run, run.Cur);
            _object = run;
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(TalesBehavior.Say(run, "title", run.Def.Title), LastObject, items, false, 1, 1, new TextObject("{=WiNRdfsm}Done").ToString(), "", list => { if (list.Count > 0) ChooseObject((string)list[0].Identifier); }, null), true);
        }

        private TaleRun _object;
        public TaleRun ObjectRun => _object;

        /// <summary>What picking a line on the find's inquiry calls.</summary>
        public void ChooseObject(string choice)
        {
            TaleRun run = _object;
            _object = null;
            TaleChoice c = run?.Cur?.Choices.FirstOrDefault(x => x.Id == choice);
            if (c == null) return;
            InformationManager.DisplayMessage(new InformationMessage(TalesBehavior.Instance.Take(run, c)));
        }

        /// <summary>A stage entered: a person who's gone on stays until the player has left; a person walking along is held.</summary>
        public void Staged(TaleRun run)
        {
            string kind = run.Cur?.Kind;
            foreach (Held h in _people.Where(x => x.Run == run).ToList())
            {
                h.Offer = false;
                if (kind == "talk" || kind == "follow") continue;
                // Their part here is over: they go about their business, and a stage to meet them again brings them back later.
                _people.Remove(h);
                _gone.Add(h);
            }
            _leftBehind = 0f;
        }

        public void Ended(TaleRun run)
        {
            foreach (Held h in _people.Where(x => x.Run == run).ToList())
            {
                // They go about their business: fade when out of the player's sight.
                h.Agent.DisableScriptedMovement();
                h.Agent.SetMaximumSpeedLimit(-1f, false);
                _gone.Add(h);
                _people.Remove(h);
            }
        }

        private readonly List<Held> _gone = new List<Held>();

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                if (!On || Campaign.Current == null) return;
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive() || Mission.Mode == MissionMode.Conversation) return;
                if (_t < _next) return;
                _next = _t + 1f;
                foreach (Held g in _gone.ToList())
                {
                    if (!g.Agent.IsActive()) { _gone.Remove(g); continue; }
                    if ((g.Agent.Position - me.Position).Length > 90f) { g.Agent.FadeOut(true, true); _gone.Remove(g); }
                }
                foreach (TaleRun run in TalesBehavior.Instance.Runs.ToList()) Watch(run, me);
            }
            catch (Exception e)
            {
                Log.Info($"tales: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 20f;
            }
        }

        private void Watch(TaleRun run, Agent me)
        {
            TaleStage s = run.Cur;
            TalesBehavior b = TalesBehavior.Instance;
            if (s == null) { b.End(run, "broken"); return; }
            if (run.Stage != TaleBook.Start && CampaignTime.Now.ToDays - run.Day0 > (run.Def?.Days ?? 20f)) { b.End(run, "lapsed"); return; }
            switch (s.Kind)
            {
                case "reach":
                {
                    Settlement at = TalesBehavior.Place(run, s.To);
                    if (at != null && (LivingWorld.MapToScene(at.Position.ToVec2()) - me.Position.AsVec2).Length < 300f) b.Enter(run, s.Then);
                    break;
                }
                case "wait":
                    if (CampaignTime.Now.ToDays - run.StageDay >= s.Days) b.Enter(run, s.Then);
                    break;
                case "object":
                    if (run.Stage != TaleBook.Start && _object != run) ShowObject(run);   // (mid-tale: as soon as the talk before it has closed)
                    break;
                case "meet":
                    if (s.Where != null) WaitAtGate(run, s, me);
                    break;
                case "hideout":
                    if (run.HideoutS?.Hideout == null || !run.HideoutS.Hideout.IsInfested) b.Enter(run, s.Then);
                    break;
                case "seek":
                    if (LandMeetings.AtLead(run, me.Position.AsVec2)) b.Enter(run, s.Then);
                    break;
                case "follow":
                    Follow(run, s, me);
                    break;
            }
        }

        /// <summary>Where someone waits to be met at a settlement: its gate on the road graph, or the place itself.</summary>
        public static Vec2 GateOf(Settlement at)
        {
            RoadNetwork.Node gate = RoadNetwork.Current?.Nodes.FirstOrDefault(n => n.Settlement == at.StringId);
            return gate?.Pos ?? LivingWorld.MapToScene(at.Position.ToVec2());
        }

        /// <summary>A person to be met at a settlement: they're at its gate once the days are up and the player comes near, and gone again if the player rides off.</summary>
        private void WaitAtGate(TaleRun run, TaleStage s, Agent me)
        {
            if (CampaignTime.Now.ToDays - run.StageDay < s.Days) return;
            Settlement at = TalesBehavior.Place(run, s.Where);
            if (at == null) return;
            Vec2 gate = GateOf(at);
            float d = (gate - me.Position.AsVec2).Length;
            Held h = _people.FirstOrDefault(x => x.Run == run);
            bool shut = at.IsUnderSiege || at.IsUnderRaid || Mission.Mode == MissionMode.Battle;   // nobody waits at a gate with an army at it
            if (h != null)
            {
                if (shut || d > GateMetres + 120f) Remove(h);
                return;
            }
            if (shut || d > GateMetres) return;
            Vec2 toMe = (me.Position.AsVec2 - gate).Normalized();
            Vec2 spot = gate + toMe * 12f + toMe.LeftVec() * 5f;
            bool male = TalesBehavior.IsMale(run.Def, s.Person, run.Form);
            string name = TalesBehavior.NameOf(run.Find, s.Person, male);
            Agent a = Spawn(at, spot, toMe, male, name);
            if (a == null) return;
            _people.Add(new Held { Agent = a, Def = run.Def, Run = run, Name = name });
            Met++;
            InformationManager.DisplayMessage(new InformationMessage($"Someone at the gate of {at.Name} is looking your way."));
            Log.Info($"tales: {run.Tale}'s {s.Person} ({name}) waits at the gate of {at.Name}");
        }

        private void Follow(TaleRun run, TaleStage s, Agent me)
        {
            TalesBehavior b = TalesBehavior.Instance;
            Held h = _people.FirstOrDefault(x => x.Run == run);
            bool far = s.To == "far";   // (R-125: through a lonely stretch, not to a settlement)
            Settlement goal = far ? null : TalesBehavior.Place(run, s.To);
            if (h == null || !h.Agent.IsActive())
            {
                // (A reload, or the find gone: she catches up from out of sight.)
                Vec2 back = me.Position.AsVec2 - me.LookDirection.AsVec2.Normalized() * 40f;
                Agent a = Spawn(goal ?? run.VillageS, back, me.LookDirection.AsVec2.Normalized(), TalesBehavior.IsMale(run.Def, s.Person, run.Form), run.Person);
                if (a == null) return;
                h = new Held { Agent = a, Def = run.Def, Run = run, Name = run.Person };
                _people.Add(h);
            }
            float apart = (h.Agent.Position.AsVec2 - me.Position.AsVec2).Length;
            bool there = far ? (h.Agent.Position.AsVec2 - new Vec2(run.AtX, run.AtY)).Length >= LandMeetings.FarOf(run) && apart < 30f
                             : goal != null && (LivingWorld.MapToScene(goal.Position.ToVec2()) - h.Agent.Position.AsVec2).Length < 150f;
            if (there)
            {
                h.Agent.DisableScriptedMovement();
                b.Enter(run, s.Then);
                return;
            }
            _leftBehind = apart > 150f ? _leftBehind + 1f : 0f;
            if (_leftBehind > 60f)
            {
                Log.Info($"tales: {run.Tale}: left behind ({apart:F0} m)");
                Remove(h);
                b.Enter(run, s.Fail);
                return;
            }
            Vec2 to = me.Position.AsVec2 - me.LookDirection.AsVec2.Normalized() * 3f;
            var pos = new Vec3(to.x, to.y, Mission.Scene.GetTerrainHeight(to, true) + 0.2f);
            h.Agent.SetMaximumSpeedLimit(Math.Max(1.3f, Math.Min(me.GetCurrentVelocity().Length, 3.5f) + 0.4f), false);
            var wp = new WorldPosition(Mission.Scene, pos);
            h.Agent.SetScriptedPosition(ref wp, false);
        }

        protected override void OnEndMission()
        {
            _people.Clear();
            _gone.Clear();
        }
    }

    /// <summary>The talk's title reads the body's troop ("Villager"): someone of the tales shows their own name.</summary>
    public static class TaleNamePatch
    {
        public static void Apply(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(MissionConversationVM), nameof(MissionConversationVM.Refresh)), postfix: new HarmonyMethod(typeof(TaleNamePatch), nameof(After)));
            GameplayHost.Patched.Add("MissionConversationVM.Refresh (postfix, alive_wayside_tales)");
        }

        private static void After(MissionConversationVM __instance)
        {
            long probe = Compat.AiiFacts.ProbeOn ? Perf.Start() : 0;   // R-158 freeze probe: our conversation-time work, timed
            try
            {
                if (!BattleSettings.AliveWaysideTales) return;
                Tales tales = Tales.Instance;
                string name = tales?.NameOf(Campaign.Current?.ConversationManager?.SpeakerAgent as Agent);
                if (name == null) return;
                __instance.CurrentCharacterNameLbl = name;
                tales.LastPlate = name;
            }
            catch (Exception e)
            {
                Log.Info($"tales: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                if (probe != 0) Perf.Add("ConvNamePlate", probe);
            }
        }
    }

    /// <summary>"[F] Talk" to someone in a tale.</summary>
    public class TaleTalkHandler : IInteractionHandler
    {
        public string Id => "tale";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            if (!(target is Agent agent) || agent == player || !agent.IsActive() || !agent.IsHuman) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            return Tales.Instance?.On == true && Tales.Instance.Holds(agent) && Happenings.AnimationReady(agent);
        }

        public bool Interact(Agent player, IFocusable target) =>
            target is Agent agent && Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(agent);
    }

    /// <summary>A tale in the journal (J): a thin native quest, so it's in the scroll and saved with its log; the state is
    /// <see cref="TalesBehavior"/>'s.</summary>
    public class TaleQuest : QuestBase
    {
        [SaveableField(10)] private string _title;

        public TaleQuest(string id, Hero giver, string title, float days) : base(id, giver, CampaignTime.DaysFromNow(days), 0)
        {
            _title = title;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public override TextObject Title => new TextObject("{=!}" + _title);
        public override bool IsRemainingTimeHidden => false;
        protected override void SetDialogs() { }
        protected override void InitializeQuestOnGameLoad() => SetDialogs();
        protected override void HourlyTick() { }

        public void Note(string line) => AddLog(new TextObject("{=!}" + line));

        public void Close(bool lapsed)
        {
            if (!IsOngoing) return;
            if (lapsed) CompleteQuestWithCancel();
            else CompleteQuestWithSuccess();
        }

        public static TaleQuest Of(TaleRun run) => string.IsNullOrEmpty(run.QuestId) ? null : Campaign.Current.QuestManager.Quests.OfType<TaleQuest>().FirstOrDefault(q => q.StringId == run.QuestId);

        /// <summary>A quest for a run that has begun. Its giver is the nearest village's notable (native wants one); none, no journal entry.</summary>
        public static TaleQuest Open(TaleRun run)
        {
            Hero giver = run.VillageS?.Notables.FirstOrDefault() ?? run.TownS?.Notables.FirstOrDefault();
            if (giver == null || run.Def == null) return null;
            try
            {
                string id = $"cwe_tale_{run.Tale}_{(int)(CampaignTime.Now.ToHours)}";
                var q = new TaleQuest(id, giver, TalesBehavior.Say(run, "title", run.Def.Title), run.Def.Days);
                q.StartQuest();
                run.QuestId = q.StringId;
                return q;
            }
            catch (Exception e)
            {
                Log.Info($"tales: the journal entry failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }
    }
}
