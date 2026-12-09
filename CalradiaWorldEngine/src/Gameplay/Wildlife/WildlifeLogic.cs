using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Wildlife and hunting, the Kingdom Come way (WISHLIST_WORLD.md 4; battle_settings wildlife=1, wildlife_max,
    /// wildlife_wolves, wildlife_poaching):
    /// <list type="bullet">
    /// <item><b>Streaming by biome</b> (this file): the world in <see cref="Cell"/> m cells; those within
    /// <see cref="Radius"/> m of the player, nearest first, get a population by the campaign map's terrain under them,
    /// the hour, the season and what is near (decided once per cell and day, seeded): forest has deer, boar, hares and
    /// birds; fields and plains hares (deer on the meadows); the Khuzait steppe horse herds; the desert camels; swamps
    /// boar; a village's beasts by its produce with a herder by day (its sheep are Alive/WorkLife's flock), geese and hens
    /// by the houses. Nothing near a town's or castle's streets, nothing in a hunted-out cell (WildlifeBehavior). At most
    /// wildlife_max animals (keeping <see cref="WolfReserve"/> free at night for a pack).</item>
    /// <item><b>No popping, no frame spikes:</b> animals appear one a frame, only out of the player's view and at least
    /// <see cref="MinSpawn"/> m off, always on the navmesh (an off-navmesh spawn costs a whole-world search), and leave
    /// beyond <see cref="Despawn"/> m out of view. Herds think a few a frame (<see cref="ThinkPerFrame"/>); the frame
    /// cost is measured (<see cref="TickMsMean"/>, Perf "WildlifeLogic").</item>
    /// <item><b>Behaviour</b> (WildlifeLogic.AI.cs): graze, wander, look up, flee together from a man they see or hear at
    /// their species' distances; wounded animals run, a hurt boar turns on its hunter. <b>Wolves</b> (Wolves.cs): packs
    /// at night in the wild and round the player's camp, held off by fire and torches. <b>Hunting</b> (Hunting.cs): kill
    /// with bow or javelin, butcher at the body ([F]), meat and hides, Scouting and weapon XP; the herders' beasts are
    /// theft, deer and boar in a lord's forest (Reserves) poaching, a crime through Society/Law when someone sees it.</item>
    /// </list>
    /// Deer, boar and wolves are our own species on native skeletons, shown as native stand-ins until the editor import
    /// brings their meshes in (AnimalAssets).
    /// </summary>
    public partial class WildlifeLogic : MissionLogic
    {
        public const float Cell = 256f, Radius = 600f, Despawn = 720f, MinSpawn = Logic.PackRules.GameMin, MinSpawnSmall = Logic.PackRules.SmallMin;
        public const int WolfReserve = 8, ThinkPerFrame = 4, PlansPerSecond = 3;

        public enum State { Graze, Wander, Alert, Flee, Approach, Circle, Attack, Retreat }

        public sealed class Group
        {
            public Species Kind;
            /// <summary>The item id the group spawned as for a native beast ("cow", a horse's id); our species' name.</summary>
            public string Species, Cell;
            public ItemObject Item;
            public List<Agent> Members = new List<Agent>();
            public Vec2 Home, Target, Focus, ThreatAt;
            public State State;
            public float NextThink, NextMove, StateUntil, FleeUntil, Orbit, Born;
            /// <summary>The man it last saw or heard (tests: who it fled from).</summary>
            public Agent LastThreat;
            public Settlement Owner;
            public Agent Herder;
            /// <summary>R-145 farm_livestock: the farm row whose beasts these are (WildlifeLogic.Farms), or null for the wild and the cells' herds.</summary>
            public Farm Farm;
            public int Size, Deaths, Hits, Scares, Bites;
            public string How = "";
            /// <summary>Kept for play:wildlife: the flight range of the old native tier (the species' sight now).</summary>
            public float FleeRange => Kind.Sight;

            public Vec2 Centre
            {
                get
                {
                    if (Members.Count == 0) return Home;
                    Vec2 s = Vec2.Zero;
                    int n = 0;
                    for (int i = 0; i < Members.Count; i++)
                    {
                        if (!Members[i].IsActive()) continue;
                        s += Members[i].Position.AsVec2;
                        n++;
                    }
                    return n == 0 ? Home : s * (1f / n);
                }
            }
        }

        private sealed class Pending
        {
            public Group G;
            public Vec3 At;
            public Vec2 Dir;
            public bool Herder;
        }

        private readonly List<Group> _groups = new List<Group>();
        private readonly Dictionary<Agent, Group> _of = new Dictionary<Agent, Group>();
        private readonly Dictionary<string, string> _planned = new Dictionary<string, string>();
        private readonly Dictionary<string, GameEntity> _flocks = new Dictionary<string, GameEntity>();
        private readonly LinkedList<Pending> _toSpawn = new LinkedList<Pending>();
        private readonly List<(string Key, Vec2 Centre)> _cells = new List<(string, Vec2)>();
        private readonly MBList<Agent> _near = new MBList<Agent>();
        private string _cellsFor;
        private float _t, _nextPopulate;
        private int _thinkCursor;
        private Random _rng = new Random(23);

        // Frame cost (the brief's budget: under 0.5 ms a frame).
        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private double _msSum;
        private int _msFrames;

        public static WildlifeLogic Instance => Mission.Current?.GetMissionBehavior<WildlifeLogic>();
        public IEnumerable<Group> Groups => _groups;
        public int Shown => _of.Count;
        public int Queued => _toSpawn.Count;
        public int Spawned { get; private set; }
        public int Despawned { get; private set; }
        public int Flights { get; private set; }
        public int Flocks => _flocks.Values.Count(e => e != null);
        public int RefusedOffNavmesh { get; private set; }
        public int SpawnedInView { get; private set; }
        public int SkippedInView { get; private set; }
        public int Planned { get; private set; }
        public double TickMsMax { get; private set; }
        public double TickMsMean => _msFrames == 0 ? 0 : _msSum / _msFrames;
        public int CostFrames => _msFrames;
        public float Now => _t;

        public void ResetCost()
        {
            _msSum = 0;
            _msFrames = 0;
            TickMsMax = 0;
        }

        /// <summary>The hour the world shows, and the night (21-5) the wolves come out in.</summary>
        public static float Hour => CampaignTicker.Hour;
        public static bool IsNight => Hour < 5f || Hour >= 21f;
        /// <summary>R-125: cells planned as forest because the world's woods table says so (the map's face said plain land).</summary>
        public static int ForestByWoods { get; private set; }
        public static bool IsWinter => CampaignTime.Now.GetSeasonOfYear == CampaignTime.Seasons.Winter;

        public static int Cap => BattleSettings.WildlifeMax;

        public override void OnMissionTick(float dt)
        {
            StrikeDeathGuard.Release();   // (deaths the guard held from an earlier frame: first, whatever the switches)
            if (!BattleSettings.Wildlife && _groups.Count == 0 && _flocks.Count == 0 && _toSpawn.Count == 0 && _hunt == null) { _t += dt; return; }
            long perf = Perf.Start();
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                TickBody(dt);
            }
            finally
            {
                double ms = (Stopwatch.GetTimestamp() - t0) * TicksToMs;
                _msSum += ms;
                _msFrames++;
                if (ms > TickMsMax) TickMsMax = ms;
                Perf.Add("WildlifeLogic", perf);
            }
        }

        private void TickBody(float dt)
        {
            _t += dt;
            if (!BattleSettings.Wildlife || Campaign.Current == null)
            {
                try { if (_groups.Count > 0 || _flocks.Count > 0 || _toSpawn.Count > 0) Clear(); }
                catch (Exception e) { Log.Info($"wildlife: switching off failed: {e.GetType().Name}: {e.Message} {e.StackTrace}"); _groups.Clear(); _of.Clear(); _flocks.Clear(); _toSpawn.Clear(); }
                return;
            }
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            try
            {
                TickHunting(me);
                CheckStrike();
                TickAttackers(me);
                ThinkHunt(me);
                SpawnOne(me);
                ThinkSome(me);
                if (_t > _nextPopulate)
                {
                    _nextPopulate = _t + 1f;
                    Populate(me);
                    TickReserve(me);
                    TickWolves(me);
                    TickFarms(me);
                    TickHunters(me);
                }
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _nextPopulate = _t + 5f;
            }
        }

        // ---------------------------------------------------------------- populating

        private static string Key(int cx, int cy) => cx + "_" + cy;

        private void Populate(Agent me)
        {
            if (MobileParty.MainParty?.IsCurrentlyAtSea == true) return;
            if (Context.OpenWorldCampaignContext.InPlayerFight) return;   // no new animals while the player fights (a battle's agents first)
            Vec2 p = me.Position.AsVec2;
            int pcx = (int)Math.Floor(p.x / Cell), pcy = (int)Math.Floor(p.y / Cell);
            string here = Key(pcx, pcy);
            if (here != _cellsFor)
            {
                // The cells in range, nearest first; cells left behind are planned again when the player comes back.
                _cellsFor = here;
                _cells.Clear();
                int r = (int)Math.Ceiling(Radius / Cell);
                for (int cx = pcx - r; cx <= pcx + r; cx++)
                {
                    for (int cy = pcy - r; cy <= pcy + r; cy++)
                    {
                        Vec2 centre = new Vec2((cx + 0.5f) * Cell, (cy + 0.5f) * Cell);
                        if ((centre - p).Length <= Radius) _cells.Add((Key(cx, cy), centre));
                    }
                }
                _cells.Sort((a, b) => (a.Centre - p).LengthSquared.CompareTo((b.Centre - p).LengthSquared));
                var inRange = new HashSet<string>(_cells.Select(c => c.Key));
                foreach (string key in _planned.Keys.Where(k => !inRange.Contains(k)).ToList())
                {
                    _planned.Remove(key);
                    if (_flocks.TryGetValue(key, out GameEntity e)) { _flocks.Remove(key); FlockGoes(key, e); }
                }
            }
            if (_birdsWaiting.Count > 0 || _birdsLeaving.Count > 0) TendBirds();
            int plans = 0;
            foreach (var (key, centre) in _cells)
            {
                if (_planned.ContainsKey(key)) continue;
                if (Budget() <= 0 || plans >= PlansPerSecond) break;
                _planned[key] = Plan(key, centre, me);
                plans++;
                Planned++;
            }
        }

        /// <summary>Animals that may still be planned: the cap less those shown and queued (and a pack's room at night).</summary>
        private int Budget() => Cap - (IsNight && BattleSettings.WildlifeWolves && _pack == null ? WolfReserve : 0) - _of.Count - _toSpawn.Count;

        /// <summary>What lives in a cell (and queues it to spawn, out of view): returns the species or "none".</summary>
        private string Plan(string key, Vec2 centre, Agent me)
        {
            float pressure = WildlifeBehavior.Instance?.Pressure(key) ?? 0f;
            if (pressure > WildlifeBehavior.NoSpawnAbove) return "none";
            var rnd = new Random(key.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            Scene scene = Mission.Scene;
            float ground = scene.GetTerrainHeight(centre, true);
            if (ground < Naval.WorldWater.SeaLevelAt(scene, centre) + 0.5f)
            {
                if (rnd.NextDouble() < 0.35) { Birds(key, centre, rnd, "seagull_flying"); return "birds"; }
                return "none";
            }
            Reserves.Nearest(Reserves.Forts, centre, out float dFort);
            Reserves.Place village = Reserves.Nearest(Reserves.Villages, centre, out float dVillage);
            if (dFort < 300f) return "none";   // a town's or castle's streets and fields
            TerrainType terrain = TerrainAt(centre);
            // R-125 (wildlife_valley_woods): the simulation's woods are forest to the planner, where the map's face says plain land.
            if ((terrain == TerrainType.Plain || terrain == TerrainType.Steppe) && ValleyWoods.Forest(centre, Cell * 0.5f)) { terrain = TerrainType.Forest; ForestByWoods++; }
            float hour = Hour;
            bool night = IsNight, twilight = hour >= 5f && hour < 8f || hour >= 18f && hour < 21f;
            CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
            float density = (season == CampaignTime.Seasons.Winter ? 0.6f : season == CampaignTime.Seasons.Spring ? 1.15f : 1f) * (1f - pressure / (WildlifeBehavior.NoSpawnAbove * 1.6f));
            float active = night ? 0.5f : twilight ? 1.3f : 1f;   // deer and boar feed at dawn and dusk
            double r = rnd.NextDouble();
            string species = "none";
            Settlement owner = null;
            bool herder = false;
            if (village != null && dVillage < 550f)
            {
                if (night) return "none";   // the beasts are in their folds
                ItemObject produce = village.Settlement.Village?.VillageType?.PrimaryProduction;
                bool livestock = produce?.HorseComponent != null && produce.HorseComponent.IsLiveStock;
                bool flockElsewhere = produce?.StringId == "sheep" && BattleSettings.AliveWork;   // WorkLife walks the village's sheep with its shepherd
                if (FarmsActive) { if (r < 0.3) species = "hare"; }   // R-145: the farms' own beasts (native_livestock) are the village's, not a roll per cell
                else if (livestock && !flockElsewhere && dVillage > 120f) { species = produce.StringId; owner = village.Settlement; herder = true; }
                else if (dVillage < 220f && r < 0.6) { species = rnd.Next(2) == 0 ? "goose" : "chicken"; owner = village.Settlement; }
                else if (r < 0.3) species = "hare";   // hares in the fields
            }
            else
            {
                switch (terrain)
                {
                    case TerrainType.Forest:
                        if (r < 0.30 * active) species = "deer";
                        else if (r < 0.52 * active) species = "boar";
                        else if (r < 0.70) species = "hare";
                        else if (r < 0.85) { Birds(key, centre, rnd, rnd.Next(3) == 0 ? "crow_flying" : "flow_birds_a"); return "birds"; }
                        break;
                    case TerrainType.Steppe:
                        if (r < 0.45 && !night) species = "horse";
                        else if (r < 0.70) species = "hare";
                        else if (r < 0.80) { Birds(key, centre, rnd, "crow_flying"); return "birds"; }
                        break;
                    case TerrainType.Desert:
                    case TerrainType.Dune:
                        if (r < 0.35) species = "camel";
                        else if (r < 0.45) species = "hare";
                        break;
                    case TerrainType.Mountain:
                    case TerrainType.Snow:
                    case TerrainType.Canyon:
                        if (r < 0.30) species = "hare";
                        else if (r < 0.45) { Birds(key, centre, rnd, "crow_flying"); return "birds"; }
                        break;
                    case TerrainType.Swamp:
                        if (r < 0.35 * active) species = "boar";
                        else if (r < 0.60) { Birds(key, centre, rnd, "flow_birds_a"); return "birds"; }
                        break;
                    case TerrainType.Beach:
                        if (r < 0.5) { Birds(key, centre, rnd, "seagull_flying"); return "birds"; }
                        break;
                    default:   // plain, rural land, fords
                        if (r < 0.35) species = "hare";
                        else if (r < 0.45 * active) species = "deer";   // on the meadows by the woods
                        else if (r < 0.60) { Birds(key, centre, rnd, rnd.Next(2) == 0 ? "crow_flying" : "flow_birds_a"); return "birds"; }
                        break;
                }
            }
            if (species == "none") return "none";
            bool standIn = false;
            if (species == "hare" && Logic.HareRules.StandInTakesRoll(BattleSettings.WildlifeOpenGame, BattleSettings.WildlifeHares,
                    BattleSettings.WildlifeHares && AnimalAssets.ItemFor("hare") != null))
            {
                // No hare to show (wildlife_hares off, or on with no cwe_hare: its clips aren't in the game), which left their
                // rolls empty: a third of the plain, a quarter of the steppe and all the game of the mountains. Deer and boar take
                // them, in small groups, not on a village's fields (night: the deer's own rule for the open, they lie up).
                if (village != null && dVillage < 550f) return "none";
                if (terrain == TerrainType.Desert || terrain == TerrainType.Dune) return "none";
                species = (terrain == TerrainType.Mountain || terrain == TerrainType.Canyon || terrain == TerrainType.Snow) && r < 0.1 ? "boar" : night ? "boar" : "deer";
                standIn = true;
            }
            ItemObject item = species == "horse" ? WildHorse() : AnimalAssets.ItemFor(species);
            if (item == null) return "none";
            Species kind = Wildlife.Species.Of(species);
            int n = standIn ? kind.MinGroup : Math.Max(kind.MinGroup, (int)Math.Round(rnd.Next(kind.MinGroup, kind.MaxGroup + 1) * density));
            n = Math.Min(n, Budget());
            if (n <= 0) return "none";
            return QueueGroup(key, centre, species, kind, item, n, owner, herder, me, rnd, false) != null ? species : "none";
        }

        private static ItemObject _wildHorse;

        /// <summary>The steppe herds' horse: our unmountable wild horse (a native horse that can't be ridden away).</summary>
        private static ItemObject WildHorse()
        {
            if (_wildHorse == null) _wildHorse = MBObjectManager.Instance.GetObject<ItemObject>("cwe_wild_horse");
            return _wildHorse != null && AnimalAssets.Unanimated(_wildHorse) == null ? _wildHorse : null;
        }

        public static TerrainType TerrainAt(Vec2 scene)
        {
            try
            {
                var map = new CampaignVec2(LivingWorld.SceneToMap(scene), true);
                PathFaceRecord face = Campaign.Current.MapSceneWrapper.GetFaceIndex(in map);
                TerrainType t = face.IsValid() ? Campaign.Current.MapSceneWrapper.GetFaceTerrainType(face) : TerrainType.Plain;
                // R-125 (wildlife_valley_woods): painted woods are forest to everything that asks (the planner, the hunters, foraging, the compass, the hunting words).
                if ((t == TerrainType.Plain || t == TerrainType.Steppe || t == TerrainType.RuralArea) && ValleyWoods.Forest(scene, 12f)) return TerrainType.Forest;
                return t;
            }
            catch (Exception)
            {
                return TerrainType.Plain;
            }
        }

        /// <summary>A group's home spot (in the cell, on the navmesh, out of view unless a test asks) and its members'
        /// spawn spots, queued; they come in one a frame (<see cref="SpawnOne"/>).</summary>
        private Group QueueGroup(string key, Vec2 centre, string species, Species kind, ItemObject item, int n, Settlement owner, bool herder, Agent me, Random rnd, bool test, float spread = Cell * 0.8f)
        {
            bool farm = key.StartsWith("farm:", StringComparison.Ordinal);   // (R-145: a farm's beasts keep LivestockRules.SpawnMin, not the game's 200 m)
            if (item == null || n <= 0) return null;
            Vec3 home = Vec3.Invalid;
            for (int tries = 0; tries < 10 && !home.IsValid; tries++)
            {
                Vec2 c = test ? centre : centre + new Vec2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * spread;
                if (!test && !Hidden(c, me, kind, farm)) { SkippedInView++; continue; }
                Vec3 at = OnNavmesh(c);
                if (at.IsValid) home = at; else RefusedOffNavmesh++;
                if (test && !home.IsValid) centre += new Vec2(3f, 0f);
            }
            if (!home.IsValid) return null;
            var g = new Group
            {
                Kind = kind, Species = species, Item = item, Cell = key, Home = home.AsVec2, Target = home.AsVec2, Owner = owner, Size = n,
                NextMove = _t + 5f + (float)rnd.NextDouble() * 10f, NextThink = _t + 1f, State = kind.Predator ? State.Approach : State.Graze, Born = _t,
            };
            float r = kind.Predator ? 6f : Math.Max(4f, 2.5f * (float)Math.Sqrt(n) * (kind.Id == "hare" ? 3f : 1f));
            for (int i = 0; i < n; i++)
            {
                Vec2 off = new Vec2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * (2f * r);
                Vec3 at = OnNavmesh(home.AsVec2 + off);
                if (!at.IsValid) at = home;
                Vec2 dir = new Vec2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f).Normalized();
                if (!dir.IsNonZero()) dir = new Vec2(1f, 0f);
                _toSpawn.AddLast(new Pending { G = g, At = at, Dir = dir });
            }
            if (herder && owner != null)
            {
                Vec3 at = OnNavmesh(home.AsVec2 + new Vec2(r + 6f, 0f));
                if (at.IsValid) _toSpawn.AddLast(new Pending { G = g, At = at, Dir = new Vec2(-1f, 0f), Herder = true });
            }
            _groups.Add(g);
            Log.Info($"wildlife: {n} {species}{(item.StringId.EndsWith("_standin") ? " (stand-in)" : "")} for cell {key} at ({home.x:F0},{home.y:F0}){(owner != null ? $", {owner.Name}'s" : "")}{(herder ? " with a herder" : "")}");
            return g;
        }

        /// <summary>One queued animal (or herder) in, if its spot is still out of view (else it is dropped): one a frame.</summary>
        private void SpawnOne(Agent me)
        {
            if (_toSpawn.Count == 0) return;
            Pending p = _toSpawn.First.Value;
            _toSpawn.RemoveFirst();
            Group g = p.G;
            if (!_groups.Contains(g)) return;
            bool test = g.Cell.StartsWith("test");
            if (!test && !Hidden(p.At.AsVec2, me, g.Kind, g.Farm != null || g.Cell.StartsWith("farm:", StringComparison.Ordinal)))
            {
                SkippedInView++;
                g.Size--;
                return;
            }
            try
            {
                if (p.Herder)
                {
                    g.Herder = AlivePeople.Spawn(Mission, g.Owner, AlivePeople.Kind.Herder, p.At, p.Dir);
                    return;
                }
                if (AnimalAssets.NotSpawnable(g.Item) != null) { g.Size--; return; }   // (an agent native can't make dies natively: the 2026-10-24 hares)
                Agent a = Mission.SpawnMonster(new EquipmentElement(g.Item), EquipmentElement.Invalid, in p.At, in p.Dir);
                if (a == null) { g.Size--; return; }
                if (PopIn.PopLog.On) PopIn.PopLog.Came("animal", a, MetresOf(g.Kind));   // (the pop-in gate)
                a.SetAgentFlags(a.GetAgentFlags() & ~AgentFlag.CanWander);   // our herd moves it, not the native wander
                a.SetMaximumSpeedLimit(g.Kind.Walk, false);
                g.Members.Add(a);
                _of[a] = g;
                Spawned++;
                if (!test && (p.At.AsVec2 - me.Position.AsVec2).Length < MinSpawnSmall) SpawnedInView++;            }
            catch (Exception e)
            {
                Log.Info($"wildlife: {g.Species} could not be spawned: {e.GetType().Name}: {e.Message}");
                g.Size--;
            }
        }

        /// <summary>Whether a spot may get an animal now: never closer than <see cref="MinSpawn"/> m (a hare's
        /// <see cref="MinSpawnSmall"/>, and a wolf's with wildlife_packs_come: Logic/PackRules), and out of the camera's view or beyond 380 m.</summary>
        private bool Hidden(Vec2 spot, Agent me, Species kind, bool farm = false)
        {
            Vec2 d = spot - me.Position.AsVec2;
            float dist = d.Length;
            if (dist < (farm ? LivestockRules.SpawnMin : Logic.PackRules.MinSpawn(kind?.Id == "hare", kind?.Predator == true, BattleSettings.WildlifePacksCome))) return false;
            bool popView = BattleSettings.PopView;
            if (!popView && dist > 380f) return true;
            Vec3 at = OnGround(spot);
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp != null && !(popView ? pp.Hidden(at, MetresOf(kind)) : pp.Hidden(at))) return false;
            if (dist > 380f) return true;   // (pop_view: past 380 m the camera's own test above decides: out of view, under 4 px, or behind the land)
            Vec2 look = me.LookDirection.AsVec2;
            return !(look.IsNonZero() && Vec2.DotProduct(d * (1f / dist), look.Normalized()) > 0.2f);
        }

        private Vec3 OnGround(Vec2 p) => new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true));

        /// <summary>How tall a thing of this kind stands for pop_view (no kind: a hunter or a keeper, a man on foot).</summary>
        private static float MetresOf(Species kind) => kind == null ? Party.PartyPresence.WalkerMetres : Logic.PopView.AnimalMetres(kind.Id);

        /// <summary>pop_view: flocks whose spot was in view when their cell was planned, placed once it is not; and flocks whose
        /// cell has gone, removed once nobody sees them (or taken back when the cell comes back first). Tended once a second.</summary>
        private readonly List<(string Key, Vec3 At, string Prefab)> _birdsWaiting = new List<(string, Vec3, string)>();
        private readonly List<(string Key, GameEntity E)> _birdsLeaving = new List<(string, GameEntity)>();
        public int BirdsWaited { get; private set; }
        public int BirdsLeftUnseen { get; private set; }
        /// <summary>pop_view: animals of a leaving group still in view that faded slowly instead of blinking out.</summary>
        public int FadedInViewOnLeaving { get; private set; }

        private static bool FlockHidden(Vec3 at) => Party.PartyPresence.Instance?.Hidden(at, Logic.PopView.FlockMetres) ?? true;

        private void Birds(string key, Vec2 centre, Random rnd, string prefab)
        {
            if (_flocks.ContainsKey(key)) return;
            try
            {
                Scene scene = Mission.Scene;
                Vec3 at = new Vec3(centre.x, centre.y, Math.Max(scene.GetTerrainHeight(centre, true), Naval.WorldWater.SeaLevelAt(scene, centre)) + 18f + (float)rnd.NextDouble() * 10f);
                if (BattleSettings.PopView && !key.StartsWith("test") && !FlockHidden(at))
                {
                    // In view: it comes once the spot is out of sight (TendBirds).
                    if (!_birdsWaiting.Exists(w => w.Key == key)) { _birdsWaiting.Add((key, at, prefab)); BirdsWaited++; }
                    return;
                }
                PlaceFlock(key, at, prefab);
            }
            catch (Exception ex)
            {
                _flocks[key] = null;
                Log.Info($"wildlife: birds ({prefab}) could not be placed: {ex.Message}");
            }
        }

        private void PlaceFlock(string key, Vec3 at, string prefab)
        {
            GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, true);
            if (e == null) { _flocks[key] = null; return; }
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = at;
            e.SetGlobalFrame(in f);
            if (PopIn.PopLog.On) PopIn.PopLog.Event("flock", true, at, Logic.PopView.FlockMetres, 15f, 0f);   // (the pop-in gate)
            _flocks[key] = e;
        }

        /// <summary>A planned cell's flock leaves the world: at once out of sight; with pop_view, if in view, once it is not.</summary>
        private void FlockGoes(string key, GameEntity e)
        {
            if (e == null) return;
            if (BattleSettings.PopView && !FlockHidden(e.GlobalPosition)) { _birdsLeaving.Add((key, e)); return; }
            if (PopIn.PopLog.On) PopIn.PopLog.Event("flock", false, e.GlobalPosition, Logic.PopView.FlockMetres, 15f, 0f);   // (the pop-in gate)
            e.Remove(0);
        }

        /// <summary>pop_view, once a second: waiting flocks placed where now unseen (their cell still planned), leaving ones removed once
        /// unseen or taken back by their cell.</summary>
        private void TendBirds()
        {
            for (int i = _birdsWaiting.Count - 1; i >= 0; i--)
            {
                var w = _birdsWaiting[i];
                if (!_planned.ContainsKey(w.Key) || _flocks.ContainsKey(w.Key)) { _birdsWaiting.RemoveAt(i); continue; }
                if (!FlockHidden(w.At)) continue;
                _birdsWaiting.RemoveAt(i);
                try { PlaceFlock(w.Key, w.At, w.Prefab); }
                catch (Exception ex) { _flocks[w.Key] = null; Log.Info($"wildlife: birds ({w.Prefab}) could not be placed: {ex.Message}"); }
            }
            for (int i = _birdsLeaving.Count - 1; i >= 0; i--)
            {
                var l = _birdsLeaving[i];
                if (_planned.ContainsKey(l.Key) && !_flocks.ContainsKey(l.Key)) { _flocks[l.Key] = l.E; _birdsLeaving.RemoveAt(i); continue; }   // (its cell came back first)
                if (!FlockHidden(l.E.GlobalPosition)) continue;
                _birdsLeaving.RemoveAt(i);
                try { if (PopIn.PopLog.On) PopIn.PopLog.Event("flock", false, l.E.GlobalPosition, Logic.PopView.FlockMetres, 15f, 0f); l.E.Remove(0); BirdsLeftUnseen++; }
                catch (Exception ex) { Log.Info($"wildlife: a flock could not be removed: {ex.GetType().Name}: {ex.Message}"); }
            }
        }

        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            float h = scene.GetTerrainHeight(p, true);
            if (h < Naval.WorldWater.SeaLevelAt(scene, p) + 0.3f) return Vec3.Invalid;
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 at = new Vec3(p.x, p.y, h + 0.3f);
            scene.GetNavMeshFaceIndex(ref face, at, true);
            return face.IsValid() ? at : Vec3.Invalid;
        }

        // ---------------------------------------------------------------- thinking

        /// <summary>Up to <see cref="ThinkPerFrame"/> groups whose turn has come, round the list.</summary>
        private void ThinkSome(Agent me)
        {
            int n = _groups.Count;
            if (n == 0) return;
            int done = 0;
            List<Group> gone = null;
            for (int k = 0; k < n && done < ThinkPerFrame; k++)
            {
                _thinkCursor = (_thinkCursor + 1) % n;
                Group g = _groups[_thinkCursor];
                if (_t < g.NextThink) continue;
                done++;
                if (!Think(g, me)) (gone ?? (gone = new List<Group>())).Add(g);
            }
            if (gone == null) return;
            foreach (Group g in gone) RemoveGroup(g);
        }

        private void RemoveGroup(Group g)
        {
            _groups.Remove(g);
            if (g == _pack) EndPack();
            DropHerder(g, false);
            List<Agent> going = g.Members.ToList();
            g.Members.Clear();
            bool popView = BattleSettings.PopView;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            foreach (Agent a in going)
            {
                _of.Remove(a);
                _attackers.Remove(a);
                if (!a.IsActive()) continue;
                // pop_view: the group went by its middle; one of it still in view fades (native's slow fade) instead of blinking out.
                bool seen = popView && pp != null && !pp.Hidden(a.Position, MetresOf(g.Kind));
                try { PopIn.PopLog.FadeOut("animal", a, !seen, true, MetresOf(g.Kind)); Despawned++; if (seen) FadedInViewOnLeaving++; }
                catch (Exception e) { Log.Info($"wildlife: an animal could not be faded: {e.GetType().Name}: {e.Message}"); }
            }
        }

        private void DropHerder(Group g, bool walkOff)
        {
            Agent h = g.Herder;
            g.Herder = null;
            if (h == null || !h.IsActive()) return;
            try { PopIn.PopLog.FadeOut("field gang", h, true, true); }
            catch (Exception) { }
        }

        // ---------------------------------------------------------------- tests and cleanup

        /// <summary>Tests: a group placed now at a point (on the navmesh), whatever the cell's plan; its members come in over
        /// the next frames.</summary>
        public Group SpawnForTest(string species, Vec2 at, int n, float flee = 0f)
        {
            ItemObject item = species == "horse" ? WildHorse() : AnimalAssets.ItemFor(species);
            if (item == null) return null;
            Species kind = Wildlife.Species.Of(species);
            Group g = QueueGroup("test_" + Spawned + "_" + _groups.Count, at, species, kind, item, n, null, false, Mission.MainAgent, new Random(Spawned + 1), true);
            if (g != null && kind.Predator) { _pack = g; g.Focus = Mission.MainAgent.Position.AsVec2; }
            return g;
        }

        /// <summary>Tests (R-127 huntshots): a group of a species wearing a given item (ours or native's stand-in), so the two
        /// can stand side by side whatever <see cref="AnimalAssets.ItemFor"/> would pick.</summary>
        public Group SpawnItemForTest(string species, ItemObject item, Vec2 at, int n)
        {
            if (item == null) return null;
            Species kind = Wildlife.Species.Of(species);
            return QueueGroup("test_" + Spawned + "_" + _groups.Count + "_" + item.StringId, at, species, kind, item, n, null, false, Mission.MainAgent, new Random(Spawned + 7), true);
        }

        /// <summary>Tests: a bird flock placed over a point now, whatever the terrain.</summary>
        public bool BirdsForTest(Vec2 at)
        {
            const string key = "test_birds";
            Birds(key, at, new Random(1), "flow_birds_a");
            return _flocks.TryGetValue(key, out GameEntity e) && e != null;
        }

        /// <summary>Tests: every queued animal in at once.</summary>
        public void FlushSpawnsForTest()
        {
            Agent me = Mission.MainAgent;
            for (int i = 0; i < 64 && _toSpawn.Count > 0; i++) SpawnOne(me);
        }

        private void Clear()
        {
            int agents = _of.Count, flocks = _flocks.Values.Count(e => e != null);
            Log.Info($"wildlife: switched off: {agents} animals and {flocks} flocks go");
            // Forget them first, then fade a copy: an agent faded instantly is removed at once, and OnAgentRemoved
            // would take it out of the herd list being walked here (the integration run's crash at switch-off).
            List<Agent> going = _groups.SelectMany(g => g.Members).Where(a => a.IsActive()).ToList();
            going.AddRange(_groups.Select(g => g.Herder).Where(h => h != null && h.IsActive()));
            if (_keeper != null && _keeper.IsActive()) going.Add(_keeper);
            List<GameEntity> entities = _flocks.Values.Where(e => e != null).ToList();
            entities.AddRange(_birdsLeaving.Select(l => l.E).Where(e => e != null));
            _birdsLeaving.Clear();
            _birdsWaiting.Clear();
            EndHunt(true);
            _groups.Clear();
            _of.Clear();
            _planned.Clear();
            _flocks.Clear();
            _toSpawn.Clear();
            _carcasses.Clear();
            _attackers.Clear();
            _hurt.Clear();
            _cellsFor = null;
            _pack = null;
            _keeper = null;
            _butchering = null;
            _prompted = null;
            foreach (Agent a in going)
            {
                try { a.FadeOut(true, true); }
                catch (Exception e) { Log.Info($"wildlife: an animal could not be faded: {e.GetType().Name}: {e.Message}"); }
            }
            foreach (GameEntity e in entities)
            {
                try { e.Remove(0); }
                catch (Exception ex) { Log.Info($"wildlife: a flock could not be removed: {ex.GetType().Name}: {ex.Message}"); }
            }
            Log.Info("wildlife: switched off: cleared");
        }

        protected override void OnEndMission()
        {
            _hunt = null;
            _groups.Clear();
            _of.Clear();
            _flocks.Clear();
            _birdsWaiting.Clear();
            _birdsLeaving.Clear();
            _toSpawn.Clear();
            _carcasses.Clear();
            _attackers.Clear();
            StrikeDeathGuard.Reset();
            AnimalAssets.Reset();
            Reserves.Reset();
        }
    }
}
