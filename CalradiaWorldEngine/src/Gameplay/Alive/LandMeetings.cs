using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Roads;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 11; battle_settings land_meetings, 0): what happens at the places the land simulation says exist
    /// (land_places_&lt;scene&gt;.tsv, S5's). A place becomes a find of the wayside's (<see cref="Finds"/>) and the tale engine offers it an event whose
    /// condition its row meets now (ModuleData/cwe_land_events.xml): a lonely stretch worth robbing, a cross where somebody died, a wayside house with
    /// custom. Nothing is spawned to fill a gap and nothing is invented: "robbed here" is only ever a real battle of the campaign
    /// (<see cref="LandRobberies"/>). Leads are written down as a countryman gives them (<see cref="LandWords"/>) and pencilled on the map.
    /// </summary>
    public static class LandMeetings
    {
        public static bool On => BattleSettings.LandMeetings && BattleSettings.AliveWayside && BattleSettings.AliveWaysideTales;

        /// <summary>A robbery is a place's when it is this near it; a lead is looked for within <see cref="LeadReach"/>; it is reached at <see cref="SeekMetres"/>.</summary>
        public const float RobbedMetres = 1500f, RoadReach = 80f, SeekMetres = 70f, LeadReach = 4000f;

        // ---------------------------------------------------------------- the tables

        private static LandPlaceTable _table;
        private static LandCauses _causes;
        private static Dictionary<string, List<LandAnchor>> _anchors;
        private static string _for;

        /// <summary>The world's places; null when the world has none.</summary>
        public static LandPlaceTable Table
        {
            get
            {
                if (_for != LivingWorld.Scene) Load();
                return _table;
            }
        }

        /// <summary>The run's own places, or (a test run's "landtable:" word only) a file named by it.</summary>
        private static void Load()
        {
            _for = LivingWorld.Scene;
            _table = null;
            _causes = null;
            _anchors = null;
            if (string.IsNullOrEmpty(_for)) return;
            try
            {
                string file = Path.Combine(WorldData.Root, $"land_places_{_for}.tsv");
                string test = AutoTest.Enabled ? AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("landtable:")) : null;
                if (test != null) file = test.Substring("landtable:".Length);
                if (!File.Exists(file)) { if (test != null) Log.Info($"land places: no file {file}"); return; }
                LandPlaceTable t = LandPlaceTable.Read(File.ReadAllLines(file));
                _table = t.Places.Count > 0 ? t : null;
                string causes = Path.Combine(Path.GetDirectoryName(file) ?? "", "land_causes.tsv");
                var bad = new List<string>();
                if (File.Exists(causes)) _causes = LandCauses.Read(File.ReadAllLines(causes), bad);
                string anchors = Path.Combine(Path.GetDirectoryName(file) ?? "", $"land_anchors_{_for}.tsv");
                if (test == null && File.Exists(anchors)) _anchors = LandAnchor.Read(File.ReadAllLines(anchors), bad);
                Log.Info($"land places: {t.Places.Count} in {_for} ({string.Join(", ", t.Places.GroupBy(p => p.Kind).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}"))}), " +
                         $"run year {(t.RunYear == int.MinValue ? "not said" : t.RunYear.ToString())}, {_causes?.Count ?? 0} causes, {_anchors?.Count ?? 0} places with anchors{(test != null ? ", A TEST TABLE: " + file : "")}");
                foreach (string p in t.Problems.Concat(bad).Take(10)) Log.Info($"land places: {p}");
                if (t.Problems.Count > 10) Log.Info($"land places: and {t.Problems.Count - 10} more");
            }
            catch (Exception e)
            {
                Log.Info($"land places: {e.GetType().Name}: {e.Message}");
            }
        }

        private static readonly Dictionary<string, string[]> Groups = new Dictionary<string, string[]>
        {
            ["house"] = new[] { "inn", "alehouse" }, ["mill"] = new[] { "mill", "windmill" }, ["ruin"] = new[] { "deserted", "deserted_hamlet" },
        };

        private static string[] KindsOf(string word) => Groups.TryGetValue(word, out string[] k) ? k : new[] { word };

        // ---------------------------------------------------------------- the finds

        /// <summary>Every place that some event could be about, as a find: the road it lies on, and where someone stands.</summary>
        public static List<Wayside.Find> Finds(RoadNetwork net)
        {
            var made = new List<Wayside.Find>();
            LandPlaceTable t = On ? Table : null;
            if (t == null || net == null) return made;   // (a world with no table has its real robberies all the same: Wayside.Live)
            var kinds = new HashSet<string>(TaleBook.All.Values.Where(d => d.Place != null).SelectMany(d => d.Finds));
            int off = 0, keepers = 0;
            foreach (LandPlace p in t.Places)
            {
                if (!kinds.Contains(p.Kind)) continue;
                var at = new Vec2(p.X, p.Y);
                if (p.Kind == "inn" && Wilderness.WildSites.All(LivingWorld.Scene).Any(s => s.Kind == "inn" && (s.At - at).Length < 60f)) { keepers++; continue; }   // (its keeper is the inn's own: WildDialogue)
                Vec2 road = at, along = new Vec2(1f, 0f);
                if (net.NearestRoad(at, RoadReach, out RoadNetwork.Segment seg, out int pt, out float _))
                {
                    road = seg.Points[pt];
                    along = Direction(seg, pt, along);
                }
                else off++;   // (a trodden path, not a built road)
                var normal = new Vec2(along.y, -along.x);
                Vec2 away = at - road;
                bool beside = away.LengthSquared > 4f;
                if (beside ? Vec2.DotProduct(away, normal) < 0f : (TaleBook.Hash(p.Id) & 1) == 0) normal = -normal;
                Vec2 stand;
                if (p.Kind == "cross") stand = at + along * 1.6f;
                else if (!float.IsNaN(p.UseX) && !float.IsNaN(p.UseY)) stand = new Vec2(p.UseX, p.UseY);
                else stand = road + normal * (beside ? Math.Min(5f, Math.Max(3f, away.Length - 4f)) : 4.5f);
                made.Add(new Wayside.Find
                {
                    Id = p.Id, Kind = p.Kind, Culture = p.Culture.Length > 0 ? p.Culture : seg?.Culture, Land = p, Standing = true,
                    Road = road, Normal = normal, Along = along, Stand = stand,
                });
            }
            Log.Info($"land meetings: {made.Count} places an event could be about ({string.Join(", ", made.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}"))}), {off} of them not on a built road; {keepers} inns have a keeper of their own");
            return made;
        }

        /// <summary>A robbery is shown for this long and this far from a road; its find is made when the player is this near it.</summary>
        public const double RobberyDays = 3.0;
        public const float RobberyRoad = 600f, RobberyReach = 2500f;

        /// <summary>Where a real robbery can be come on: the nearest point of a built road, someone on its side of it; null when no road is near. Its spilt
        /// goods lie where it was (SpiltGoods). No table of the land's is needed.</summary>
        public static Wayside.Find RobberyFind(Robbery r, RoadNetwork net)
        {
            var at = new Vec2(r.X, r.Y);
            if (net == null || !net.NearestRoad(at, RobberyRoad, out RoadNetwork.Segment seg, out int pt, out float _)) return null;
            Vec2 road = seg.Points[pt], along = Direction(seg, pt, new Vec2(1f, 0f));
            var normal = new Vec2(along.y, -along.x);
            if (Vec2.DotProduct(at - road, normal) < 0f) normal = -normal;
            return new Wayside.Find
            {
                Id = r.Id, Kind = "robbery", Culture = seg.Culture, Standing = true, Road = road, Normal = normal, Along = along, Stand = road + normal * 4.5f, Rob = r,
                Land = new LandPlace { Id = r.Id, Kind = "robbery", X = road.x, Y = road.y },
            };
        }

        private static Vec2 Direction(RoadNetwork.Segment seg, int pt, Vec2 otherwise)
        {
            Vec2 d = seg.Points[Math.Min(pt + 1, seg.Points.Length - 1)] - seg.Points[Math.Max(pt - 1, 0)];
            return d.LengthSquared > 0.01f ? d.Normalized() : otherwise;
        }

        /// <summary>Half the length of a lonely stretch, as far as its row says.</summary>
        public static float EdgeOf(LandPlace p) => float.IsNaN(p.Radius) ? 90f : MathF.Clamp(p.Radius, 60f, 150f);

        /// <summary>Where someone stands at a place, for someone coming from a side of it: at the near end of a stretch, or by the cross, or at the
        /// house's use point.</summary>
        public static Vec2 StandFor(Wayside.Find f, Vec2 from)
        {
            if (f.Land.Kind != "lurk") return Anchor(f.Land) is LandAnchor a ? new Vec2(a.X, a.Y) : f.Stand;
            float side = Vec2.DotProduct(from - f.Road, f.Along) >= 0f ? 1f : -1f;
            Vec2 edge = f.Road + f.Along * (side * EdgeOf(f.Land));
            RoadNetwork net = RoadNetwork.Current;
            if (net != null && net.NearestRoad(edge, 40f, out RoadNetwork.Segment seg, out int pt, out float _))
            {
                Vec2 along = Direction(seg, pt, f.Along);
                var n = new Vec2(along.y, -along.x);
                if (Vec2.DotProduct(n, f.Normal) < 0f) n = -n;
                return seg.Points[pt] + n * 4.5f;
            }
            return edge + f.Normal * 4.5f;
        }

        /// <summary>The kit's own spot for someone at a place: where it is come up to, or where its work is; null when the kit has none.</summary>
        private static LandAnchor Anchor(LandPlace p) => _anchors != null && _anchors.TryGetValue(p.Id, out List<LandAnchor> list) ? LandAnchor.Pick(list, "approach", "work_1") : null;

        /// <summary>Which way someone at a place looks: the kit's spot's own facing (degrees, 0 = +x), else to the road.</summary>
        public static Vec2 FaceFor(Wayside.Find f, Vec2 at)
        {
            if (f.Land.Kind != "lurk" && Anchor(f.Land) is LandAnchor a) return new Vec2((float)Math.Cos(a.Facing * Math.PI / 180.0), (float)Math.Sin(a.Facing * Math.PI / 180.0));
            Vec2 to = f.Road - at;
            return to.LengthSquared < 1f ? f.Along : to.Normalized();
        }

        /// <summary>How far on from where the walk began the far side of a stretch is.</summary>
        public static float FarOf(TaleRun run)
        {
            LandPlace p = Table?.Get(run.Place);
            return p == null ? 200f : EdgeOf(p) * 1.7f;
        }

        // ---------------------------------------------------------------- what is true now

        /// <summary>The numbers an event may ask for that aren't columns: age (years since it began) and robbed (days since the last real robbery near it).</summary>
        public static float? Now(string name, LandPlace p)
        {
            switch (name)
            {
                case "age": return Table?.Age(p);
                case "woods": return Wildlife.ValleyWoods.NearestStand(new Vec2(p.X, p.Y), 3000f, out _, out float wm) ? wm : (float?)null;
                case "water": return Wildlife.ValleyWoods.NearestWater(new Vec2(p.X, p.Y), 3000f, out _, out float am) ? am : (float?)null;
                case "robbed":
                    Robbery r = RobberyNear(p.X, p.Y, RobbedMetres, RobberyLog.KeepDays);
                    return r == null ? (float?)null : (float)(CampaignTime.Now.ToDays - r.Day);
            }
            return null;
        }

        public static Robbery RobberyNear(float x, float y, float reach, double days) => LandRobberies.Instance?.Book.Near(x, y, reach, days, CampaignTime.Now.ToDays);

        /// <summary>Does an event's side of the world fit a place now: its kind's row, its hours?</summary>
        public static bool Fits(TaleDef def, Wayside.Find f)
        {
            if (!On || f.Land == null || def.Place == null) return false;
            if (def.Hours != null && !LandPlaceTable.Present(def.Hours.Item1, def.Hours.Item2, MeetingDirector.Hour())) return false;
            if (!def.Place.Holds(f.Land, name => Now(name, f.Land))) return false;
            float share = def.ShareRobbed >= 0f && RobberyNear(f.Land.X, f.Land.Y, RobbedMetres, 3.0) != null ? def.ShareRobbed : def.Share;
            return LandPresence.Here(f.Id, def.Id, CampaignTime.Now.ToHours, share);
        }

        // ---------------------------------------------------------------- a run's leads

        /// <summary>A run begun at a place: which, and the robbery it is about, if it is about one.</summary>
        public static void Begin(TaleRun run, TaleDef def, Wayside.Find f, Robbery robbery)
        {
            run.Place = f.Land.Id;
            run.AtX = f.At.x;
            run.AtY = f.At.y;
            if (robbery == null) return;
            run.Rob = robbery.Row();
            Settlement camp = Settlement.Find(robbery.Camp);
            if (camp?.Hideout != null && camp.Hideout.IsInfested) run.Hideout = camp.StringId;
        }

        /// <summary>The robbery a run is about, or the freshest near where it began.</summary>
        private static Robbery RobberyOf(TaleRun run) =>
            Robbery.Parse(run.Rob) ?? (string.IsNullOrEmpty(run.Place) ? null : RobberyNear(run.AtX, run.AtY, 3000f, 5.0));

        /// <summary>Where a lead of a word (house, mill, lurk, cross, smithy, robbery) is for this run; invalid if there's none.</summary>
        private static Vec2 LeadAt(TaleRun run, string word, float within = LeadReach)
        {
            if (word == "robbery")
            {
                Robbery r = RobberyOf(run);
                return r == null ? Vec2.Invalid : new Vec2(r.X, r.Y);
            }
            var here = new Vec2(run.AtX, run.AtY);
            if (word == "wood") return Wildlife.ValleyWoods.NearestStand(here, within, out Vec2 stand, out float _) ? stand : Vec2.Invalid;
            if (word == "water") return Wildlife.ValleyWoods.NearestWater(here, within, out Vec2 wet, out float _) ? wet : Vec2.Invalid;
            LandPlace p = Near(run, word, within);
            return p == null ? Vec2.Invalid : new Vec2(p.X, p.Y);
        }

        private static LandPlace Near(TaleRun run, string word, float within) => Table?.Nearest(run.AtX, run.AtY, within, KindsOf(word), run.Place);

        /// <summary>A choice's condition on the land: near:house:4000, robbed:5:3000, norobbed:5:3000, camp:6000.</summary>
        public static bool Allowed(TaleRun run, string[] f)
        {
            float N(int at) => float.Parse(f[at], System.Globalization.CultureInfo.InvariantCulture);
            switch (f[0])
            {
                case "near": return (f[1] == "wood" || f[1] == "water" ? LeadAt(run, f[1], N(2)).IsValid : Near(run, f[1], N(2)) != null);
                case "robbed": return RobberyNear(run.AtX, run.AtY, N(2), N(1)) != null;
                case "norobbed": return RobberyNear(run.AtX, run.AtY, N(2), N(1)) == null;
                case "camp": return (run.HideoutS?.Hideout?.IsInfested ?? false) || TalesBehavior.NearestCamp(new Vec2(run.AtX, run.AtY), N(1)) != null;
            }
            return false;
        }

        /// <summary>A lead pencilled on the player's map, and said to have been; false if there's nothing of the kind near.</summary>
        public static bool Pencil(TaleRun run, string word)
        {
            Vec2 at = LeadAt(run, word);
            if (!at.IsValid) return false;
            run.Lead = string.Join(":", word, at.x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), at.y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            TravelFamiliarityBehavior.Instance?.AddPin(at);
            string line = new TextObject("{=cwe_land_pencilled}Pencilled on your map: {WHAT}, {WHERE}.").SetTextVariable("WHAT", What(run, word)).SetTextVariable("WHERE", Where(run, at)).ToString();
            InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
            Log.Info($"land meetings: {run.Tale} at {run.Find}: a lead, {word} at ({at.x:F0},{at.y:F0}): {line}");
            return true;
        }

        /// <summary>A place pencilled on the player's map, and said to have been, as seen from where he stands.</summary>
        public static void PencilAt(Vec2 from, Vec2 at, string what)
        {
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            if (BattleSettings.RumourPinsOnce && fam != null && Logic.PinRules.IsPinned(fam.PinPoints(), at.x, at.y))
            {
                // rumour_pins_once (D088): the spot is on the map already; no second pin on it.
                InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=cwe_land_pencilled_again}Already on your map: {WHAT}, {WHERE}.").SetTextVariable("WHAT", what)
                    .SetTextVariable("WHERE", LandWords.Where(at.x - from.x, at.y - from.y)).ToString(), Colors.Yellow));
                return;
            }
            fam?.AddPin(at);
            InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=cwe_land_pencilled}Pencilled on your map: {WHAT}, {WHERE}.").SetTextVariable("WHAT", what)
                .SetTextVariable("WHERE", LandWords.Where(at.x - from.x, at.y - from.y)).ToString(), Colors.Yellow));
        }

        /// <summary>What the keeper of an inn answers about the road: the last real robbery near, else the nearest lonely stretch, each pencilled; null when the
        /// land says nothing about it (the line isn't offered).</summary>
        public static string KeeperSays(Vec2 inn, bool tell)
        {
            LandPlaceTable t = On ? Table : null;
            if (t == null) return null;
            Robbery r = RobberyNear(inn.x, inn.y, 3000f, 5.0);
            if (r != null)
            {
                if (tell) PencilAt(inn, new Vec2(r.X, r.Y), r.Kind == "caravan" ? "where a caravan was robbed" : "where a village's carts were robbed");
                return "More carts, and not far. I'll show you where. Mind how you go.";
            }
            LandPlace lurk = t.Nearest(inn.x, inn.y, LeadReach, KindsOf("lurk"));
            if (lurk == null) return null;
            if (tell) PencilAt(inn, new Vec2(lurk.X, lurk.Y), "the stretch where the trees close in");
            return "Quiet, where the trees close in. Too quiet, for what goes through it.";
        }

        private static string What(TaleRun run, string word)
        {
            switch (word)
            {
                case "house": return "the house by the road";
                case "mill": return "the mill";
                case "lurk": return "the stretch where the trees close in";
                case "cross": return "the cross by the road";
                case "smithy": return "the smithy";
                case "wood": return "the wood where the deer and the boar lie";
                case "water": return "the water where the fish rise";
                case "ruin": return "the old house in the grass";
                case "robbery": return RobbedWho(RobberyOf(run));
            }
            return word;
        }

        private static string Where(TaleRun run, Vec2 at) => LandWords.Where(at.x - run.AtX, at.y - run.AtY);

        private static string RobbedWho(Robbery r)
        {
            string home = r == null ? null : Settlement.Find(r.Home)?.Name?.ToString();
            string who = r?.Kind == "caravan" ? "a caravan" : "a village's carts";
            return home == null ? $"where {who} were robbed" : r.Kind == "caravan" ? $"where a caravan of {home} was robbed" : $"where the carts of {home} were robbed";
        }

        /// <summary>Is the player at the run's lead?</summary>
        public static bool AtLead(TaleRun run, Vec2 here)
        {
            string[] f = (run.Lead ?? "").Split(':');
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return f.Length == 3 && float.TryParse(f[1], System.Globalization.NumberStyles.Float, inv, out float x) && float.TryParse(f[2], System.Globalization.NumberStyles.Float, inv, out float y)
                   && (new Vec2(x, y) - here).Length <= SeekMetres;
        }

        /// <summary>The land's words in a line that is read, not said. A token without an answer is left as the land's plain word for it.</summary>
        public static void Fill(TextObject t, TaleRun run, string raw)
        {
            if (string.IsNullOrEmpty(run.Place) || raw.IndexOf('{') < 0) return;
            LandPlace here = Table?.Get(run.Place);
            void Set(string token, Func<string> value) { if (raw.Contains("{" + token + "}")) t.SetTextVariable(token, value() ?? ""); }
            string At(string word) { Vec2 at = LeadAt(run, word); return at.IsValid ? Where(run, at) : "somewhere near"; }
            Set("STRETCH", () => At("lurk"));
            Set("HOUSE", () => At("house"));
            Set("CROSS", () => At("cross"));
            Set("MILL", () => At("mill"));
            Set("ROBBED_WHERE", () => At("robbery"));
            Set("ROBBED_WHEN", () => { Robbery r = RobberyOf(run); return r == null ? "lately" : LandWords.Ago(CampaignTime.Now.ToDays - r.Day); });
            Set("ROBBED_WHO", () => { Robbery r = RobberyOf(run); string home = r == null ? null : Settlement.Find(r.Home)?.Name?.ToString(); return home == null ? "carters" : r.Kind == "caravan" ? $"a caravan of {home}" : $"the carts of {home}"; });
            Set("PASSERS", () => { LandPlace p = here?.Kind == "lurk" ? here : Near(run, "lurk", LeadReach); return p == null || float.IsNaN(p.Flow) ? "some" : LandWords.Passers(p.Flow); });
            Set("YEARS", () => { int? age = Table?.Age(here); return age == null ? "long ago" : LandWords.Years(age.Value); });
        }

        // ---------------------------------------------------------------- names

        /// <summary>A person's name at a place of the land's, from the names of its own people; null for a find that isn't the land's.</summary>
        public static string NameOf(string find, string person, bool male)
        {
            if (!On) return null;
            Wayside.Find f = Wayside.Planned?.FirstOrDefault(x => x.Id == find && x.Land != null);
            if (f == null) return null;
            string id = f?.Land?.Culture.Length > 0 ? f.Land.Culture : f?.LandCulture;
            CultureObject c = string.IsNullOrEmpty(id) ? null : MBObjectManager.Instance.GetObject<CultureObject>(id);
            MBReadOnlyList<TextObject> names = male ? c?.MaleNameList : c?.FemaleNameList;
            if (names == null || names.Count == 0) return null;
            return names[(TaleBook.Hash(find + "/" + person) & 0x7fffffff) % names.Count]?.ToString();
        }
    }

    /// <summary>The real robberies of the last days, as they end on the campaign map (saved as plain rows). land_meetings on. Each is also news, as
    /// anything that happens is (Knowledge): the settlements and parties in sight know it at once, it travels with the campaign's own parties, and
    /// whoever knows tells it when asked for news. The player who hears of one has the place pencilled on the map, where its goods still lie (SpiltGoods).</summary>
    public sealed class LandRobberies : CampaignBehaviorBase
    {
        public static LandRobberies Instance { get; private set; }
        public readonly RobberyLog Book = new RobberyLog();
        private List<string> _rows = new List<string>();

        public LandRobberies() { Instance = this; }

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving)
            {
                Book.Trim(CampaignTime.Now.ToDays);
                _rows = Book.Rows();
            }
            dataStore.SyncData("cwe_land_robberies", ref _rows);
            if (dataStore.IsLoading) Book.Load(_rows);
        }

        private static void Tell(Robbery r, Vec2 map, MobileParty victim)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            string home = victim.HomeSettlement?.Name?.ToString();
            string who = victim.IsCaravan ? (home == null ? "a caravan" : $"a caravan of {home}") : home == null ? "a village's carts" : $"the carts of {home}";
            Settlement near = LogFacts.Nearest(map);
            var f = new Fact
            {
                Kind = FactKind.Bandits, Importance = Importance.Local, Truth = Truth.True, X = map.x, Y = map.y, Settlement = near?.StringId,
                Text = near == null || near.Name?.ToString() == home ? $"bandits robbed {who}" : $"bandits robbed {who} near {near.Name}",
            };
            r.News = k.Add(f)?.Id ?? 0;
        }

        /// <summary>The player has learned some news: if it is of a robbery, where it was goes on the map in pencil.</summary>
        public void Learned(Fact f)
        {
            try
            {
                Robbery r = f == null || !LandMeetings.On ? null : Book.OfNews(f.Id);
                Agent me = Mission.Current?.MainAgent;
                if (r == null || me == null) return;
                var at = new Vec2(r.X, r.Y);
                Vec2 from = me.Position.AsVec2;
                LandMeetings.PencilAt(from, at, r.Kind == "caravan" ? "where a caravan was robbed" : "where a village's carts were robbed");
                Log.Info($"land meetings: the player has heard of the robbery at ({r.X:F0},{r.Y:F0}): {f.Text} ({f.PlayerSource}); pencilled");
            }
            catch (Exception e)
            {
                Log.Info($"land meetings: {e.GetType().Name}: {e.Message}");
            }
        }

        private void OnMapEventEnded(MapEvent e)
        {
            // (A throw in a campaign listener stops campaign time.)
            try
            {
                if (!LandMeetings.On || e == null || !e.HasWinner || !e.IsFieldBattle) return;
                MobileParty victim = null, band = null;
                foreach (MapEventParty p in e.GetMapEventSide(e.DefeatedSide)?.Parties ?? Enumerable.Empty<MapEventParty>())
                {
                    MobileParty m = p?.Party?.MobileParty;
                    if (m != null && (m.IsVillager || m.IsCaravan)) { victim = m; break; }
                }
                if (victim == null) return;
                foreach (MapEventParty p in e.GetMapEventSide(e.WinningSide)?.Parties ?? Enumerable.Empty<MapEventParty>())
                {
                    MobileParty m = p?.Party?.MobileParty;
                    if (m != null && m.IsBandit) { band = m; break; }
                }
                if (band == null) return;
                Vec2 at = LivingWorld.MapToScene(e.Position.ToVec2());
                Settlement camp = band.HomeSettlement;
                var r = new Robbery
                {
                    X = at.x, Y = at.y, Day = CampaignTime.Now.ToDays, Kind = victim.IsCaravan ? "caravan" : "villagers",
                    Home = victim.HomeSettlement?.StringId ?? "", Camp = camp != null && camp.IsHideout ? camp.StringId : "",
                };
                Tell(r, e.Position.ToVec2(), victim);
                Book.Add(r, r.Day);
                Agent me = Mission.Current?.MainAgent;
                if (me != null && me.IsActive() && (me.Position.AsVec2 - at).Length < 8000f)
                    Log.Info($"land meetings: {victim.Name} robbed by {band.Name} at ({at.x:F0},{at.y:F0}), {(me.Position.AsVec2 - at).Length:F0} m from the player; {Book.Count} kept");
            }
            catch (Exception ex)
            {
                Log.Info($"land meetings: a robbery not kept: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
