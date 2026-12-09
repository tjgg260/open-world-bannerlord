using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using LandLogic = CalradiaWorldEngine.Gameplay.Logic;
using SightNs = CalradiaWorldEngine.Gameplay.Sight;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Discoverable places (ALIVE_WORLD.md section 5, first cut), behind battle_settings alive_places, on the world's
    /// wilderness sites (wilderness_sites_&lt;scene&gt;.tsv, read here so main needs no Wilderness code):
    /// <list type="bullet">
    /// <item><b>Ruins</b> (qasr, longhouse ruins, old forts, kurgans, burnt stockades and mottes): found within 40 m;
    /// their lore (by culture and kind); a cache searched there once every 10 days (coins and an old item of the culture
    /// that built it, by remoteness).</item>
    /// <item><b>Shrines</b> (old shrines, ovoo, idols, wayside crosses, rune and standing stones, hermitages): found within
    /// 20 m; praying there (once a day) gives the party +3 morale.</item>
    /// <item><b>Lookouts</b> (towers and hilltop cairns): found at the top (within 15 m); every place within 1.5 km is
    /// pencilled on the map ("heard of", not found until visited), and the parties within 2 km are named.</item>
    /// </list>
    /// Found and heard-of places are drawn on the traveller's map (found inked, heard pencilled; an emptied cache
    /// ticked) through <see cref="WorldMapState.Providers"/>, and saved (<see cref="PlacesBehavior"/>). Caves and old
    /// battlefields wait for the builder; new atlas cells (ruin, shrine, lookout) wait for a re-bake: existing cells are
    /// used (cross, flame, ring).
    /// </summary>
    public sealed class Places : MissionLogic
    {
        public sealed class Place
        {
            public string Id, Kind, Template, Culture, OwnerId;
            public Vec2 At;
            public float Radius;
            public string Class;   // ruin, shrine, lookout
            public string Name => $"{Template.Replace('_', ' ')} near {Settlement.Find(OwnerId ?? "")?.Name?.ToString() ?? "the wilds"}";
        }

        public static Places Instance => Mission.Current?.GetMissionBehavior<Places>();

        private static List<Place> _all;
        private float _t, _next;

        public static IReadOnlyList<Place> All
        {
            get
            {
                if (_all != null) return _all;
                List<Place> list = Load();
                list.AddRange(LandLookouts.Load());   // (alive_places_land_lookouts: the summits a road passes, from the world's heights)
                // alive_places_load_fix: a list read before the world exists, and empty, is not kept (0.1: the quest lines asked
                // first, during campaign creation, and the empty list stood for the whole session).
                if (list.Count > 0 || !BattleSettings.AlivePlacesLoadFix || Mission.Current != null) _all = list;
                return list;
            }
        }
        public int Found { get; private set; }
        public string LastLore { get; private set; } = "";
        public string LastCache { get; private set; } = "";
        public int Pencilled { get; private set; }

        public override void OnBehaviorInitialize()
        {
            WorldMapState.Providers.Add(MapMarks);
        }

        public override void OnRemoveBehavior()
        {
            WorldMapState.Providers.Remove(MapMarks);
        }

        private static List<Place> Load()
        {
            var list = new List<Place>();
            string file;
            if (BattleSettings.AlivePlacesLoadFix)
            {
                // The world's own table, by the world's name (known from its data folder before any mission: LivingWorld.Scene).
                // 0.1 asked the mission, which doesn't exist yet when the quest lines first ask, fell back to cwe_naval_full's
                // name, and found no file in the released module: no place in any new campaign (the user's playtest of 11-12,
                // "places: no ...wilderness_sites_cwe_naval_full.tsv"). On Mini the old world's file was there and was read instead.
                file = Path.Combine(WorldData.Root, $"wilderness_sites_{LivingWorld.Scene}.tsv");
            }
            else
            {
                file = Path.Combine(WorldData.Root, $"wilderness_sites_{Mission.Current?.SceneName ?? "cwe_naval_full"}.tsv");
                if (!File.Exists(file)) file = Path.Combine(WorldData.Root, "wilderness_sites_cwe_naval_full.tsv");
            }
            if (!File.Exists(file)) { Log.Info($"places: no {file}"); return list; }
            CultureInfo inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(file))
            {
                if (line.StartsWith("#")) continue;
                string[] f = line.Split('\t');
                if (f.Length < 11) continue;
                string cls = ClassOf(f[1], f[10]);
                if (cls == null) continue;
                list.Add(new Place
                {
                    Id = f[0], Kind = f[1], Culture = f[2], OwnerId = f[3], Template = f[10], Class = cls,
                    At = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)), Radius = float.Parse(f[8], inv),
                });
            }
            Log.Info($"places: {list.Count} ({string.Join(", ", list.GroupBy(p => p.Class).Select(g => $"{g.Count()} {g.Key}"))})");
            return list;
        }

        private static string ClassOf(string kind, string template)
        {
            switch (kind)
            {
                case "ruin": return "ruin";
                case "hermitage": return "shrine";
                case "tower": return "lookout";
                case "landmark": return template == "cairn" ? "lookout" : "shrine";
            }
            return null;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_t < _next) return;
            _next = _t + 1f;
            if (!BattleSettings.AlivePlaces || Campaign.Current == null) return;
            Agent me = Mission.MainAgent;
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (me == null || pb == null) return;
            try
            {
                Vec2 p = me.Position.AsVec2;
                LandLookouts.Tend(All, p);
                foreach (Place pl in All)
                {
                    float range = pl.Class == "ruin" ? 40f : pl.Class == "shrine" ? 20f : 15f;
                    if (Math.Abs(pl.At.x - p.x) > range + pl.Radius || Math.Abs(pl.At.y - p.y) > range + pl.Radius) continue;
                    if ((pl.At - p).Length > range + pl.Radius) continue;
                    if (!pb.IsFound(pl.Id)) Discover(pl);
                }
                if (BattleSettings.AlivePlacesSaddle) Sight(me, p, pb);
                // The search / prayer point at the nearest found ruin or shrine.
                Place near = All.Where(o => o.Class != "lookout" && pb.IsFound(o.Id) && (o.At - p).Length < 30f + o.Radius).OrderBy(o => (o.At - p).LengthSquared).FirstOrDefault();
                if (near != PointPlace) SetPoint(near);
            }
            catch (Exception e)
            {
                Log.Info($"places: {e.GetType().Name}: {e.Message}");
                _next = _t + 30f;
            }
        }

        // ---------------------------------------------------------------- seen from the road (alive_places_saddle)

        /// <summary>How far off a place shows to someone looking its way: walls and towers, and the smaller shrines and stones.</summary>
        public const float SightBig = 170f, SightSmall = 110f;
        public int Sighted { get; private set; }
        public string LastSighted { get; private set; } = "";
        private int _sightBlocked, _sightOffLook;
        /// <summary>Tests: in-reach places passed over because nothing was in clear sight, or not where the rider looked.</summary>
        public string SightReport => $"sighted {Sighted}, line blocked {_sightBlocked}, off his look {_sightOffLook}";
        private readonly HashSet<string> _sighted = new HashSet<string>();
        private static HashSet<string> _standing;
        private static string _standingFor;

        /// <summary>Whether the builder put something at the place (a custom_assets row within its radius and 25 m): the
        /// wilderness table lists sites that were never built (S5: 90 of the 134 ruins, shielings and hermitages stand), and a
        /// rider is only told of what is there to see.</summary>
        public static bool Stands(Place pl)
        {
            if (LandLookouts.Is(pl)) return true;   // (a land lookout's cairn is raised when the player is within 320 m, which is before it can be told of at 170)
            string scene = LivingWorld.Scene;
            if (_standing == null || _standingFor != scene)
            {
                _standing = new HashSet<string>();
                _standingFor = scene;
                var assets = new List<Vec2>();
                string file = Path.Combine(WorldData.Root, $"custom_assets_{scene}.tsv");
                if (File.Exists(file))
                {
                    CultureInfo inv = CultureInfo.InvariantCulture;
                    foreach (string line in File.ReadAllLines(file))
                    {
                        if (line.Length == 0 || line[0] == '#') continue;
                        string[] f = line.Split('\t');
                        if (f.Length > 2 && float.TryParse(f[1], NumberStyles.Float, inv, out float x) && float.TryParse(f[2], NumberStyles.Float, inv, out float y)) assets.Add(new Vec2(x, y));
                    }
                }
                foreach (Place o in All)
                {
                    float reach = o.Radius + 25f;
                    foreach (Vec2 a in assets)
                    {
                        if (Math.Abs(a.x - o.At.x) > reach || Math.Abs(a.y - o.At.y) > reach) continue;
                        if ((a - o.At).Length <= reach) { _standing.Add(o.Id); break; }
                    }
                }
                Log.Info($"places: {_standing.Count} of {All.Count} stand in this world ({assets.Count} built assets read)");
            }
            return _standing.Contains(pl.Id);
        }

        /// <summary>Once a second: a place not yet found that stands within sight, the way the player looks, with a clear line
        /// to it, is pointed out (which side, how far) and pencilled on the map as heard of. Before, a ruin was found only
        /// within 40 m, a shrine within 20 and a lookout within 15, so a rider passed them unseen (THINGS_TO_DO_STATUS.md).</summary>
        private void Sight(Agent me, Vec2 p, PlacesBehavior pb)
        {
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation || Interiors.Interiors.IsInside) return;
            Vec2 look = me.LookDirection.AsVec2;
            if (look.LengthSquared < 0.0001f) return;
            look = look.Normalized();
            foreach (Place pl in All)
            {
                float reach = pl.Class == "shrine" ? SightSmall : SightBig;
                if (Math.Abs(pl.At.x - p.x) > reach || Math.Abs(pl.At.y - p.y) > reach) continue;
                if (_sighted.Contains(pl.Id) || pb.IsFound(pl.Id)) continue;
                Vec2 to = pl.At - p;
                float d = to.Length;
                if (d > reach || d < 50f + pl.Radius) continue;   // (nearer, it is about to be found)
                if (!Stands(pl)) { _sighted.Add(pl.Id); continue; }
                to = to.Normalized();
                if (Vec2.DotProduct(look, to) < 0.26f) { _sightOffLook++; continue; }   // (not within 75 degrees of where he looks)
                string meeting = MeetingDirector.On ? "place:" + pl.Class : null;
                if (!MeetingDirector.May(meeting)) continue;   // (before the ray, which costs more)
                Vec3 eye = me.GetEyeGlobalPosition();
                // Seen if either the near face (just outside the place, on the rider's side, 2.5 m up) or a point 4 m over its middle
                // is in clear sight. The middle alone sat inside a tower's own walls, so a tower hid itself (run 20261113_064420: the
                // lookout wild_tower_182c6731 never told, the standing stone told only when ridden at).
                Vec2 face2 = pl.At - to * (pl.Radius + 1.5f);
                var face = new Vec3(face2.x, face2.y, Mission.Scene.GetTerrainHeight(face2, true) + 2.5f);
                var top = new Vec3(pl.At.x, pl.At.y, Mission.Scene.GetTerrainHeight(pl.At, true) + 4f);
                bool clear;
                try { clear = Mission.Scene.CheckPointCanSeePoint(eye, face, null) || Mission.Scene.CheckPointCanSeePoint(eye, top, null); }
                catch (Exception) { clear = true; }
                if (!clear) { _sightBlocked++; continue; }
                MeetingDirector.Told(meeting);
                _sighted.Add(pl.Id);
                Sighted++;
                float turn = look.x * to.y - look.y * to.x;
                string side = turn > 0.35f ? "off to your left" : turn < -0.35f ? "off to your right" : "ahead";
                string what = pl.Template.Replace('_', ' ');
                LastSighted = pl.Class == "ruin" ? $"Old walls {side}, some {Math.Round(d / 10f) * 10f:F0} paces away: a {what}. It may be worth riding over to look through."
                    : pl.Class == "lookout" ? $"A {what} stands {side}, some {Math.Round(d / 10f) * 10f:F0} paces away. From its top you would see the country round."
                    : $"A {what} {side}, some {Math.Round(d / 10f) * 10f:F0} paces away. Travellers stop at such places.";
                InformationManager.DisplayMessage(new InformationMessage(LastSighted));
                if (!pb.IsHeard(pl.Id)) { pb.SetHeard(pl.Id); Pencilled++; }
                Log.Info($"places: sighted {pl.Id} ({pl.Class}, {pl.Template}) at {d:F0} m, {side}");
                return;   // (one a second)
            }
        }

        private TaleWorlds.Engine.GameEntity _pointEntity;
        public SandBox.Objects.AnimationPoints.AnimationPoint Point { get; private set; }
        public Place PointPlace { get; private set; }

        private void SetPoint(Place pl)
        {
            if (_pointEntity != null) { try { _pointEntity.Remove(0); } catch (Exception) { } }
            _pointEntity = null;
            Point = null;
            PointPlace = pl;
            if (pl == null) return;
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(pl.At.x, pl.At.y, Mission.Scene.GetTerrainHeight(pl.At, true));
            _pointEntity = TaleWorlds.Engine.GameEntity.Instantiate(Mission.Scene, "sp_npc_wait_wall", f);
            if (_pointEntity != null) Point = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<SandBox.Objects.AnimationPoints.AnimationPoint>(_pointEntity).FirstOrDefault();
        }

        protected override void OnEndMission()
        {
            SetPoint(null);
            LandLookouts.Clear();
        }

        public void Discover(Place pl)
        {
            PlacesBehavior.Instance?.SetFound(pl.Id);
            Found++;
            LastLore = PlacesMore.LoreFor(pl) ?? Lore(pl);
            Hero.MainHero.AddSkillXp(DefaultSkills.Scouting, 20f);
            InformationManager.DisplayMessage(new InformationMessage($"You have found the {pl.Name}.", Colors.Yellow));
            InformationManager.DisplayMessage(new InformationMessage(LastLore));
            Log.Info($"places: found {pl.Id} ({pl.Class}, {pl.Template}): {LastLore}");
            if (pl.Class == "lookout") Look(pl);
            PlacesMore.OnFound(pl);
        }

        // ---------------------------------------------------------------- what places give

        /// <summary>A ruin's cache: coins and an old item of its culture, once every 10 days.</summary>
        public string Search(Place pl)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (pl?.Class != "ruin" || pb == null) return "";
            if (!pb.CacheReady(pl.Id))
            {
                if (!BattleSettings.AliveQuestLinesFetchAgain) { LastCache = "Someone has been here before you. Nothing left."; return LastCache; }
                // alive_quest_lines_fetch_again: a quest line that sent the player here still finds what it came for. (A ruin
                // searched in the ten days before the quest was given answered "nothing left" without counting, so the stage
                // could not be met until the cache was ready again.) And the empty answer is shown: it was only kept for tests.
                bool sent = Campaign.Current.QuestManager.Quests.OfType<LineQuest>().Any(q => q.WaitsOnSearch(pl.Id));
                if (sent) pb.CacheTaken(pl.Id);
                LastCache = sent ? "The cache is long gone, but what you were sent for is still here under the dust." : "Someone has been here before you. Nothing left.";
                InformationManager.DisplayMessage(sent ? new InformationMessage(LastCache, Colors.Green) : new InformationMessage(LastCache));
                Log.Info($"places: cache at {pl.Id}: {LastCache}");
                return LastCache;
            }
            pb.CacheTaken(pl.Id);
            var rnd = new Random(pl.Id.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            float remote = Remoteness(pl.At);
            string trailEnd = PlacesMore.TrailEnd(pl);
            if (trailEnd != null) { LastCache = trailEnd; return LastCache; }
            int coins = (int)((40 + rnd.Next(120)) * (1f + remote) * PlacesMore.DangerScale(pl));
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, coins, true);
            CultureObject c = MBObjectManager.Instance.GetObject<CultureObject>(pl.Culture);
            ItemObject old = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.Culture == c && (int)i.Tier >= 2 && (int)i.Tier <= 4 && (i.IsCraftedWeapon || i.ItemType == ItemObject.ItemTypeEnum.HeadArmor || i.ItemType == ItemObject.ItemTypeEnum.Shield) && !i.NotMerchandise)
                .OrderBy(_ => rnd.Next()).FirstOrDefault();
            if (old != null) MobileParty.MainParty.ItemRoster.AddToCounts(old, 1);
            LastCache = $"Under a loose stone: {coins} old coins{(old != null ? $" and {old.Name}" : "")}." + PlacesMore.MapScrap(pl, rnd);
            InformationManager.DisplayMessage(new InformationMessage(LastCache, Colors.Green));
            Log.Info($"places: cache at {pl.Id}: {LastCache}");
            return LastCache;
        }

        /// <summary>A prayer at a shrine: +3 morale, once a day.</summary>
        public bool Pray(Place pl)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (pl?.Class != "shrine" || pb == null) return false;
            pb.PrayedAt(pl.Id);   // (a prayer said counts for a quest that asked for it, whether or not the men take heart today)
            TalesBehavior.Instance?.Prayed(pl.Id);
            if (!pb.PrayReady()) return false;
            pb.Prayed();
            MobileParty.MainParty.RecentEventsMorale += 3f;
            Happenings.Pose(Agent.Main, "act_main_story_conspirator_kneel_down_1");
            PlacesMore.Prayed(pl);
            InformationManager.DisplayMessage(new InformationMessage("You kneel a while. The men march easier for it.", Colors.Green));
            Log.Info($"places: prayed at {pl.Id}");
            return true;
        }

        /// <summary>A lookout: every place within 1.5 km pencilled, the parties within 2 km named.</summary>
        public void Look(Place pl)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            int n = 0;
            foreach (Place o in All.Where(o => o != pl && (o.At - pl.At).Length < 1500f && !pb.IsFound(o.Id) && !pb.IsHeard(o.Id)))
            {
                pb.SetHeard(o.Id);
                n++;
            }
            // alive_places_lookout_land: and the land's own places in sight from the top (Logic/LookoutView).
            List<LandLogic.LandPlace> land = BattleSettings.AlivePlacesLookoutLand ? LandSeen(pl, pb) : null;
            if (land != null) foreach (LandLogic.LandPlace p in land) pb.SetHeard(p.Id);
            int nLand = land?.Count ?? 0;
            Pencilled += n + nLand;
            LandSketched += nLand;
            PlacesMore.LookFacts(pl);
            var parties = MobileParty.All.Where(m => m.IsActive && m != MobileParty.MainParty && (LivingWorld.MapToScene(m.Position.ToVec2()) - pl.At).Length < 2000f)
                .Select(m => m.Name.ToString()).Distinct().Take(5).ToList();
            string seen = land == null ? $"From up here: {n} places sketched on your map."
                : nLand > 0 ? LandLogic.LookoutView.Sentence(land, pl.At.x, pl.At.y) + (n > 0 ? $" Old stones and towers round about too: {LandLogic.LandWords.Count(n)} more pencilled in." : "")
                : n > 0 ? $"From up here: {n} places sketched on your map."
                : "From up here the land lies open, and there is nothing on it you don't know already.";
            LastLook = seen + (parties.Count > 0 ? $" On the roads below: {string.Join(", ", parties)}." : "");
            InformationManager.DisplayMessage(new InformationMessage(LastLook));
            Log.Info($"places: lookout {pl.Id}: {n} places pencilled{(land != null ? $", {nLand} of the land's" : "")}, parties {string.Join(", ", parties)}");
        }

        /// <summary>Tests: the land's places sketched from lookouts so far, and the last lookout's line.</summary>
        public int LandSketched { get; private set; }
        public string LastLook { get; private set; } = "";

        /// <summary>The land's places in sight from a lookout's top and not yet known (LookoutView.Choose), by the sight map when it is loaded.</summary>
        private List<LandLogic.LandPlace> LandSeen(Place pl, PlacesBehavior pb)
        {
            var none = new List<LandLogic.LandPlace>();
            LandLogic.LandPlaceTable t = LandMeetings.Table;
            if (t == null) { Log.Info($"places: lookout {pl.Id}: no land places table"); return none; }
            var near = new List<LandLogic.LandPlace>();
            t.Near(pl.At.x, pl.At.y, LandLogic.LookoutView.Reach, near);
            SightNs.SightRaster map = SightNs.SightLogic.Map;
            Agent me = Mission.MainAgent;
            float eye = me != null && me.HasMount ? SightNs.SightRules.EyeMounted : SightNs.SightRules.EyeFoot;
            if (map != null) eye = LandLogic.LookoutView.EyeAbove(eye, Mission.Scene.GetTerrainHeight(pl.At, true), map.HeightAt(pl.At.x, pl.At.y));
            int rays = 0;
            List<LandLogic.LandPlace> picked = LandLogic.LookoutView.Choose(near, pl.At.x, pl.At.y, pb.IsHeard, p => { rays++; return LandLogic.LookoutView.Sees(map, pl.At.x, pl.At.y, eye, p); });
            Log.Info($"places: lookout {pl.Id} over the land: {picked.Count} sketched of {near.Count} land places within {LandLogic.LookoutView.Reach:F0} m, {rays} sight lines, " +
                     $"eye {eye:F1} m over the {(map == null ? "ground (no sight map: by distance)" : "sight map")}: {string.Join(", ", picked.Select(p => $"{p.Id} ({p.Kind})"))}");
            return picked;
        }

        private static float Remoteness(Vec2 at)
        {
            float d = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage).Min(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - at).Length);
            return MathF.Clamp((d - 500f) / 2000f, 0f, 1f);
        }

        public static Place Nearest(Vec2 at, string cls) => All.Where(p => cls == null || p.Class == cls).OrderBy(p => (p.At - at).LengthSquared).FirstOrDefault();

        public static Place PlaceNear(Vec2 at, float range) => All.Where(p => (p.At - at).Length < range + p.Radius).OrderBy(p => (p.At - at).LengthSquared).FirstOrDefault();

        // ---------------------------------------------------------------- lore

        private static string Lore(Place pl)
        {
            var rnd = new Random(pl.Id.GetHashCode());
            string[] lines;
            switch (pl.Template)
            {
                case "qasr": lines = new[] { "A desert fort of the Nahasa clans, long before the Aserai banners. Its well is dry; its gate still faces the old caravan road.", "The Aserai say a sultan's governor held this qasr against the Empire's legions for a summer, then walked out with his men one night and was never seen again." }; break;
                case "longhouse_ruin": lines = new[] { "The posts of a longhouse, burnt to the stumps. Whoever lived here ate well: the midden is full of bones and broken pots.", "A northern hall. The hearth stones are still in their ring, black from fires a hundred winters cold." }; break;
                case "old_fort": lines = new[] { "A legion's marching fort from the old Empire, its ditch half-filled. The camp was laid out to the rule: gates on all four sides.", "The fort was built in the days when one Emperor held the whole land. It was abandoned when the frontier moved, and never needed again." }; break;
                case "kurgan": lines = new[] { "A barrow of the steppe. The Khuzaits leave it alone; whoever lies under it was a great man to someone, once.", "Grass over stone. The herders say the dead under kurgans ride out on the longest night." }; break;
                case "burnt_stockade": case "burnt_motte": lines = new[] { "A timber fort, burnt in some feud no one remembers rightly. The stakes still stand like teeth.", "Someone held this place, and someone else wanted it badly enough to put it to the torch." }; break;
                default: lines = new[] { $"An old place. The {pl.Culture} folk hereabouts have a dozen stories about it, and none of them agree." }; break;
            }
            if (pl.Class == "shrine") lines = new[] { "A holy place of the countryside: travellers leave a coin or a ribbon and go on lighter.", "The stones are worn smooth where hands have touched them for prayers.", "Herders and carters stop here; even soldiers bare their heads." };
            if (pl.Class == "lookout") lines = new[] { "From the top the land opens out: roads, rivers, and the smoke of farms for leagues.", "A watch-post high over the valleys. Whoever stood here first wanted to see trouble coming." };
            return lines[rnd.Next(lines.Length)];
        }

        // ---------------------------------------------------------------- the map

        private static string Cell(WorldMapSheet s, string wanted, string fallback) => s.AtlasCells != null && System.Array.IndexOf(s.AtlasCells, wanted) >= 0 ? wanted : fallback;

        private IEnumerable<MapMark> MapMarks(WorldMapSheet s)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (pb == null || !BattleSettings.AlivePlaces) yield break;
            foreach (Place pl in All)
            {
                bool found = pb.IsFound(pl.Id), heard = !found && pb.IsHeard(pl.Id);
                if (!found && !heard) continue;
                // The new atlas cells (ruin, shrine, lookout, cache) once the map sheet has been baked with them; else the old stand-ins.
                string cell = Cell(s, pl.Class == "ruin" ? "ruin" : pl.Class == "shrine" ? "shrine" : "lookout", pl.Class == "ruin" ? "cross" : pl.Class == "shrine" ? "flame" : "ring");
                if (pl.Class == "ruin" && found && !pb.CacheReady(pl.Id)) cell = Cell(s, "cache", "tick");
                yield return new MapMark
                {
                    Kind = MarkKind.Icon, Cell = cell, UV = s.WorldToUV(pl.At), SizePx = found ? 20f : 16f, Alpha = found ? 0.95f : 0.45f,
                    Color = found ? new Color(0.10f, 0.10f, 0.16f) : new Color(0.25f, 0.25f, 0.28f), Hover = (found ? "" : "Heard of: ") + pl.Name,
                };
            }
            // alive_places_lookout_land: the land's places sketched from a lookout, pencilled (a ruin's cell for a deserted hamlet, a dot for the rest).
            if (!BattleSettings.AlivePlacesLookoutLand) yield break;
            LandLogic.LandPlaceTable t = LandMeetings.Table;
            if (t == null) yield break;
            foreach (string id in pb.HeardIds)
            {
                LandLogic.LandPlace lp = t.Get(id);
                if (lp == null || !LandLogic.LookoutView.OfNote(lp.Kind)) continue;
                yield return new MapMark
                {
                    Kind = MarkKind.Icon, Cell = lp.Kind == "deserted_hamlet" ? Cell(s, "ruin", "cross") : Cell(s, "dot", "ring"), UV = s.WorldToUV(new Vec2(lp.X, lp.Y)), SizePx = 12f,
                    Alpha = 0.5f, Color = new Color(0.25f, 0.25f, 0.28f), Hover = "Seen from a lookout: " + LandLogic.LookoutView.Noun(lp.Kind, 1),
                };
            }
        }
    }

    /// <summary>The found set (saved): found and heard-of place ids, caches taken (campaign day), the last prayer.</summary>
    public sealed class PlacesBehavior : CampaignBehaviorBase
    {
        public static PlacesBehavior Instance { get; private set; }

        private List<string> _found = new List<string>(), _heard = new List<string>(), _caches = new List<string>();
        private double _prayed = -10;
        private List<string> _prayedAt = new List<string>(), _pilgrim = new List<string>(), _trailRows = new List<string>();
        private HashSet<string> _prayedAtSet = new HashSet<string>(), _pilgrimSet = new HashSet<string>();
        private List<string> _prayedDayRows = new List<string>();
        private Dictionary<string, double> _prayedDays = new Dictionary<string, double>();
        private readonly List<Trail> _trails = new List<Trail>();

        /// <summary>A lore trail: the places in order, the weapon at the end, the legend it belongs to.</summary>
        public sealed class Trail
        {
            public List<string> Ids = new List<string>();
            public string Weapon = "", Name = "";
            public bool Done;
        }
        private HashSet<string> _foundSet = new HashSet<string>(), _heardSet = new HashSet<string>();
        private Dictionary<string, double> _cacheDays = new Dictionary<string, double>();

        public PlacesBehavior() { Instance = this; }

        public int FoundCount => _foundSet.Count;
        public int HeardCount => _heardSet.Count;

        public override void RegisterEvents() { Instance = this; }

        public override void SyncData(IDataStore dataStore)
        {
            var inv = CultureInfo.InvariantCulture;
            if (dataStore.IsSaving)
            {
                _found = _foundSet.ToList();
                _heard = _heardSet.ToList();
                _caches = _cacheDays.Select(kv => kv.Key + "|" + kv.Value.ToString("F1", inv)).ToList();
            }
            dataStore.SyncData("cwe_places_found", ref _found);
            dataStore.SyncData("cwe_places_heard", ref _heard);
            dataStore.SyncData("cwe_places_caches", ref _caches);
            dataStore.SyncData("cwe_places_prayed", ref _prayed);
            if (dataStore.IsSaving)
            {
                _prayedAt = _prayedAtSet.ToList();
                _prayedDayRows = _prayedDays.Select(kv => kv.Key + "|" + kv.Value.ToString("F2", inv)).ToList();
                _pilgrim = _pilgrimSet.ToList();
                _trailRows = _trails.Select(t => string.Join(",", t.Ids) + "|" + t.Weapon + "|" + t.Name + "|" + (t.Done ? "1" : "0")).ToList();
            }
            dataStore.SyncData("cwe_places_prayed_at", ref _prayedAt);
            dataStore.SyncData("cwe_places_prayed_days", ref _prayedDayRows);
            dataStore.SyncData("cwe_places_pilgrim", ref _pilgrim);
            dataStore.SyncData("cwe_places_trails", ref _trailRows);
            if (dataStore.IsLoading)
            {
                _foundSet = new HashSet<string>(_found ?? new List<string>());
                _heardSet = new HashSet<string>(_heard ?? new List<string>());
                _prayedAtSet = new HashSet<string>(_prayedAt ?? new List<string>());
                _prayedDays = new Dictionary<string, double>();
                foreach (string row in _prayedDayRows ?? new List<string>())
                {
                    int bar = row.LastIndexOf('|');
                    if (bar > 0 && double.TryParse(row.Substring(bar + 1), NumberStyles.Float, inv, out double day)) _prayedDays[row.Substring(0, bar)] = day;
                }
                _pilgrimSet = new HashSet<string>(_pilgrim ?? new List<string>());
                _trails.Clear();
                foreach (string row in _trailRows ?? new List<string>())
                {
                    string[] f = row.Split('|');
                    if (f.Length < 4) continue;
                    _trails.Add(new Trail { Ids = f[0].Split(',').ToList(), Weapon = f[1], Name = f[2], Done = f[3] == "1" });
                }
                _cacheDays = new Dictionary<string, double>();
                foreach (string row in _caches ?? new List<string>())
                {
                    int bar = row.LastIndexOf('|');
                    if (bar > 0 && double.TryParse(row.Substring(bar + 1), NumberStyles.Float, inv, out double d)) _cacheDays[row.Substring(0, bar)] = d;
                }
            }
        }

        public bool IsFound(string id) => _foundSet.Contains(id);
        public bool IsHeard(string id) => _heardSet.Contains(id);
        /// <summary>Every heard-of id: the places', and the land's places sketched from a lookout (alive_places_lookout_land), saved in the same list.</summary>
        public IEnumerable<string> HeardIds => _heardSet;
        public void SetFound(string id) { _foundSet.Add(id); _heardSet.Remove(id); }
        public void SetHeard(string id) { if (!_foundSet.Contains(id)) _heardSet.Add(id); }
        public bool CacheReady(string id) => !_cacheDays.TryGetValue(id, out double d) || CampaignTime.Now.ToDays - d >= 10;
        public void CacheTaken(string id) => _cacheDays[id] = CampaignTime.Now.ToDays;
        public void PrayedAt(string id) { _prayedAtSet.Add(id); _prayedDays[id] = CampaignTime.Now.ToDays; }
        public double PrayedDay(string id) => _prayedDays.TryGetValue(id, out double d) ? d : -1.0;
        public double CacheDay(string id) => _cacheDays.TryGetValue(id, out double d) ? d : -1.0;
        public bool HasPrayedAt(string id) => _prayedAtSet.Contains(id);
        public bool PilgrimageDone(string culture) => _pilgrimSet.Contains(culture);
        public void PilgrimageComplete(string culture) => _pilgrimSet.Add(culture);
        public void AddTrail(Trail t) => _trails.Add(t);
        public Trail TrailWith(string id) => _trails.FirstOrDefault(t => t.Ids.Contains(id));
        public int OpenTrails() => _trails.Count(t => !t.Done);
        public IReadOnlyList<Trail> Trails => _trails;
        public bool PrayReady() => CampaignTime.Now.ToDays - _prayed >= 1.0;
        public void Prayed() => _prayed = CampaignTime.Now.ToDays;

        /// <summary>Tests: forget a place (found again).</summary>
        public void ForgetForTest(string id) { _foundSet.Remove(id); _heardSet.Remove(id); _cacheDays.Remove(id); }
    }

    /// <summary>"[F] Search" a ruin and "[F] Pray" at a shrine: a native wait point placed at the found place nearest the
    /// player (within 30 m) is what the prompt is on.</summary>
    public class PlaceHandler : Interaction.IInteractionHandler
    {
        public string Id => "place";

        public bool CanInteract(Agent player, IFocusable target, out TaleWorlds.Localization.TextObject verb)
        {
            verb = null;
            Places p = Places.Instance;
            if (!BattleSettings.AlivePlaces || p?.Point == null || !(target is UsableMissionObject u) || u != p.Point || p.PointPlace == null) return false;
            verb = new TaleWorlds.Localization.TextObject(p.PointPlace.Class == "ruin" ? "{=cwe_place_search}Search" : "{=cwe_place_pray}Pray");
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            Places p = Places.Instance;
            Places.Place pl = p?.PointPlace;
            if (pl == null) return false;
            if (pl.Class == "ruin") p.Search(pl);
            else p.Pray(pl);
            return true;
        }
    }
}
