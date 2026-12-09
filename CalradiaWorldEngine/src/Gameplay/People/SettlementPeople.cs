using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interiors;
using CalradiaWorldEngine.Gameplay.Settlements;
using HarmonyLib;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// The native cast of the settlement the player is in (SettlementPresence.Inside), as agents at their native spots.
    /// <list type="bullet">
    /// <item>Who: the settlement's LocationComplex, as native fills it. Heroes (notables, the ruler and lords in the
    /// hall, wanderers in the tavern, prisoners) arrive with the visit itself (HeroAgentSpawnCampaignBehavior on
    /// SettlementEntered); everyone else (tavern keeper, barmaid, musicians, merchants, smiths, guards, townsfolk,
    /// mercenaries) comes from CampaignEvents.LocationCharactersAreReadyToSpawn, which MissionAgentHandler fires as a
    /// native mission opens -- fired here once per location per visit, with CampaignMission.Current.Location set to
    /// it and the location's free spawn-point counts by tag.</item>
    /// <item>Where: the centre's spots from native_spots_&lt;world&gt;.tsv (tools/world/settlement_spots.py: the spawn
    /// prefabs of the world's prop rows, their tags resolved -- the streamed copies lost both tags and usable-point
    /// scripts), the tavern's, lord's hall's and dungeon's from the interior pockets (InteriorInfo.SpawnSpots), once a
    /// pocket is ready. A character goes to a free spot with its SpecialTargetTag, else (unless forced) npc_common_limited,
    /// npc_common, any -- MissionAgentHandler.SpawnWanderingAgent's order.</item>
    /// <item>How: as MissionAgentHandler.SpawnWanderingAgentWithInitialFrame builds them (the character's own agent data,
    /// team by relation, settlement colours, civilian equipment, its action set), a few per frame. With native_behaviours
    /// their native behaviours run on the visit's rebuilt prop index (UsablePoints: walking between places, benches,
    /// stalls, guard posts), and outdoors they are set onto their chosen place at spawn, as native's opening simulation
    /// does; without it they stand at their spots.</item>
    /// <item>Kept in step: every second each location's character list is compared with the agents (a lord leaves the
    /// hall, a prisoner is ransomed); CampaignMission.Current.Location follows the player into and out of interiors;
    /// all of them go when the visit ends.</item>
    /// </list>
    /// </summary>
    public class SettlementPeople : MissionLogic
    {
        public static SettlementPeople Instance => Mission.Current?.GetMissionBehavior<SettlementPeople>();

        private static readonly string[] TownLocations = { "center", "tavern", "lordshall", "prison", "arena", "port", "house_1", "house_2", "house_3" };
        private static readonly string[] VillageLocations = { "village_center" };

        private static readonly string[] TownLocationsWithHouses = { "center", "tavern", "lordshall", "prison", "arena", "port", "house_1", "house_2", "house_3" };

        private string[] Locations => _visit != null && _visit.IsVillage ? VillageLocations : Quests.QuestScenes.Enabled ? TownLocationsWithHouses : TownLocations;

        /// <summary>The visit's cast is filled (every location's characters, as a native mission opening would have them).</summary>
        public static event Action<Settlement> Populated;
        /// <summary>CampaignMission.Current.Location moved (into or out of an interior), its cast up.</summary>
        public static event Action<string> LocationChanged;

        /// <summary>The open-air location (the town or castle centre, a village's centre): spots from the world.</summary>
        private static bool Outdoors(string location) => location == "center" || location == "village_center";
        private const int SpawnsPerFrame = 3;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public sealed class Person
        {
            public LocationCharacter Character;
            public string Location;
            public Agent Agent;
            public string SpotTag;
            public Vec3 SpotAt = Vec3.Invalid;
        }

        /// <summary>Someone of the cast on his way out through a house door (routines: dusk, a guard's shift end).</summary>
        private sealed class Leaver
        {
            public Agent Agent;
            public Vec3 Door;
            public float Since;
        }

        private readonly List<Leaver> _leaving = new List<Leaver>();
        private List<Vec3> _doors;
        private float _arriveUntil = -1f;
        private UsablePoints _points;
        private Interiors.DoorGuards _guards;

        /// <summary>The visit's native prop index (native_behaviours), or null.</summary>
        public UsablePoints Points => _points;
        private const float LeaveGiveUp = 45f, ArrivalWindow = 90f, DoorRange = 80f;

        public int Refreshes { get; private set; }
        public int Arrivals { get; private set; }
        public int Departures { get; private set; }
        /// <summary>Door traffic (native_behaviours): townsfolk gone into a house this mission, and come out of one.</summary>
        public int DoorTripsIn { get; private set; }
        public int DoorTripsOut { get; private set; }

        // Door traffic: now and then a commoner outdoors walks into a house; a while later he comes out of one.
        private readonly Dictionary<LocationCharacter, float> _awayUntil = new Dictionary<LocationCharacter, float>();
        private readonly HashSet<LocationCharacter> _fromDoor = new HashSet<LocationCharacter>();
        private float _nextDoorTrip = -1f;
        public int GuardChanges { get; private set; }
        public string LastRefresh { get; private set; } = "";

        private sealed class Spot
        {
            public Vec3 Position;
            public Vec2 Facing;
            public string[] Tags;
        }

        private System.Threading.Tasks.Task<Dictionary<string, List<Spot>>> _spotTable;
        private Settlement _visit;
        private List<Spot> _inArea;          // the visited settlement's outdoor spots within its visit area
        private bool _populated;
        private float _scan;
        private readonly Dictionary<LocationCharacter, Person> _people = new Dictionary<LocationCharacter, Person>();
        private readonly Dictionary<string, HashSet<Spot>> _used = new Dictionary<string, HashSet<Spot>>();
        private readonly Queue<(LocationCharacter, string)> _queue = new Queue<(LocationCharacter, string)>();
        private string _location;

        public int Spawned { get; private set; }
        public int Removed { get; private set; }
        public int NoSpot { get; private set; }
        /// <summary>Of those, gang members (alley_*: native's whole gang is in the location; their alleys' points ran out) and
        /// everyone else, with the first of the latter logged by tag.</summary>
        public int NoSpotGang { get; private set; }
        public int NoSpotOther { get; private set; }
        public string LastReport { get; private set; } = "";

        /// <summary>The settlement whose native cast is in the world now (the one being visited), else null: the old
        /// Townsfolk step aside there.</summary>
        public static string VisitedId => Instance?._visit?.StringId;
        /// <summary>The visit's cast is in (it follows once the settlement has streamed in: tens of seconds after a far teleport).</summary>
        public bool CastIn => _visit != null && _populated;

        /// <summary>The agents of the current visit (by character).</summary>
        public IEnumerable<Person> People => _people.Values;

        /// <summary>How far from its centre (x, y) a settlement's cast stands: its farthest spawn spot, or -1 while the
        /// spot table is loading. SettlementPresence's visit area covers it.</summary>
        public static float CastExtent(string settlementId, Vec2 centre)
        {
            SettlementPeople p = Instance;
            if (p?._spotTable == null || !p._spotTable.IsCompleted) return -1f;
            if (!p._spotTable.Result.TryGetValue(settlementId, out List<Spot> l) || l.Count == 0) return 0f;
            return l.Max(x => (x.Position.AsVec2 - centre).Length);
        }

        /// <summary>Tests: the spot table's centre spots of a settlement (world position, tags).</summary>
        internal IEnumerable<(Vec3 Position, string[] Tags)> CentreSpots(string settlementId) =>
            _spotTable != null && _spotTable.IsCompleted && _spotTable.Result.TryGetValue(settlementId, out List<Spot> l)
                ? l.Select(x => (x.Position, x.Tags)) : Enumerable.Empty<(Vec3, string[])>();

        /// <summary>Location characters another piece spawns and drives itself (VC4: the prison break's prisoner and
        /// guards, the characters following the player): never spawned or faded here.</summary>
        public static readonly HashSet<LocationCharacter> Claimed = new HashSet<LocationCharacter>();
        /// <summary>Characters a quest placed for this visit (VisitMissionEvents.OnVisitBegins): the dusk and dawn redo keeps them.</summary>
        public static readonly HashSet<LocationCharacter> QuestPlaced = new HashSet<LocationCharacter>();

        private static bool InConversation(Agent a) =>
            Campaign.Current?.ConversationManager?.IsConversationInProgress == true &&
            (Campaign.Current.ConversationManager.ConversationAgents?.Any(x => x == (IAgent)a) == true || Campaign.Current.ConversationManager.OneToOneConversationAgent == (IAgent)a);

        /// <summary>The person playing a location character this visit, or null.</summary>
        public Person Find(LocationCharacter lc) => lc != null && _people.TryGetValue(lc, out Person p) ? p : null;

        /// <summary>The agent playing a location character, or null.</summary>
        public Person Of(Agent a) => a == null ? null : _people.Values.FirstOrDefault(p => p.Agent == a);

        public static void Register(Mission mission)
        {
            mission.AddMissionBehavior(new SettlementPeople());
            Interaction.InteractionHub.Register(new PeopleTalkHandler());
            AutoTestPeople.Create(mission);
            Patch();
        }

        public override void AfterStart()
        {
            Interiors.Interiors.Hiding += OnPocketHiding;
            UsablePoints.ResetDoomed();   // (the last mission's doomed points belong to a scene that is gone)
            if (BattleSettings.NativeBehaviours) UsablePoints.Prepare();
            string path = Path.Combine(WorldData.Root, $"native_spots_{Mission.SceneName}.tsv");
            if (File.Exists(path)) _spotTable = System.Threading.Tasks.Task.Run(() => ReadSpots(path));
            else Log.Info($"people: no native_spots_{Mission.SceneName}.tsv -- town centres get no cast");
        }

        private static Dictionary<string, List<Spot>> ReadSpots(string path)
        {
            var inv = CultureInfo.InvariantCulture;
            var table = new Dictionary<string, List<Spot>>();
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 7) continue;
                if (!table.TryGetValue(f[0], out List<Spot> list)) table[f[0]] = list = new List<Spot>();
                list.Add(new Spot
                {
                    Position = new Vec3(float.Parse(f[1], inv), float.Parse(f[2], inv), float.Parse(f[3], inv)),
                    Facing = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)),
                    Tags = f[6].Split(','),
                });
            }
            Log.Info($"people: {table.Values.Sum(l => l.Count)} native spots in {table.Count} settlements");
            return table;
        }

        protected override void OnEndMission() => Interiors.Interiors.Hiding -= OnPocketHiding;

        public override void OnRemoveBehavior()
        {
            Interiors.Interiors.Hiding -= OnPocketHiding;
            base.OnRemoveBehavior();
        }

        /// <summary>An interior is about to be hidden: its cast goes at once (a hidden pocket's floor has no collision --
        /// left there they fell 400 m into the market, onto its stalls and roofs: playtest 2). They come back when it is
        /// shown again (the player walks up to its door).</summary>
        private void OnPocketHiding(string settlementId, string location)
        {
            if (_visit == null || _visit.StringId != settlementId) return;
            int n = 0;
            foreach (Person p in _people.Values.Where(x => x.Location == location).ToList())
            {
                if (p.Agent != null && p.Agent.IsActive()) { PopIn.PopLog.FadeOut("townsfolk", p.Agent, true, true); n++; }
                _people.Remove(p.Character);
            }
            _used.Remove(location);
            if (_queue.Any(q => q.Item2 == location))
            {
                var keep = _queue.Where(q => q.Item2 != location).ToList();
                _queue.Clear();
                foreach (var q in keep) _queue.Enqueue(q);
            }
            if (n > 0) Log.Info($"people: {n} of {_visit.Name}'s {location} cast gone with its pocket (hidden)");
        }

        public static int SiegeEnds;

        private bool UnderSiege(Settlement s)
        {
            bool siege = s.IsUnderSiege || Mission.GetMissionBehavior<NativeSettlementLoader>()?.IsUnderSiege(s.StringId) == true;
            if (siege && _visit == s) { SiegeEnds++; Log.Info($"people: {s.Name} is under siege -- its cast goes"); }
            return siege;
        }

        /// <summary>A ready room's native points (native_behaviours), built before its cast spawns.</summary>
        private bool RoomIndexed(string location)
        {
            if (ClosedRoom(location)) return true;   // (closed doors: the room's people stand outside, on no points of its own)
            if (_points == null || _points.RoomIndexed(location)) return true;
            try { _points.BuildRoom(location, Interiors.Interiors.Loaded(_visit.StringId, location)); }
            catch (Exception e) { Log.Info($"people: {_visit.Name} {location}: its points failed: {e.GetType().Name}: {e.Message}"); }
            return true;
        }

        /// <summary>An interior's cast stands in it only while it is shown (its floor has collision then).</summary>
        private bool InteriorReady(string location) =>
            ClosedRoom(location) || Interiors.Interiors.IsReady(_visit.StringId, location) && Interiors.Interiors.IsShown(_visit.StringId, location);

        // ---- interiors_closed: the tavern's, the lord's hall's and the dungeon's people stand outside their shut doors, so
        // native's conversations (companions, mercenaries, the ransom broker, lords, prisoners) still open. Who comes out:
        // the hall's and the tavern's heroes (lords, the ruler, wanderers), the tavern's staff and trade (keeper, wench, game
        // host, mercenary leader, ransom broker, musicians) and the whole dungeon (its prisoners and their guards); not the
        // tavern's drinkers nor the hall's guards and servants. The hall and the dungeon keep native's access rules
        // (InteriorAccess): where the player may not go in, their people do not come out.

        private static readonly HashSet<Occupation> TavernTrades = new HashSet<Occupation>
        {
            Occupation.Tavernkeeper, Occupation.TavernWench, Occupation.TavernGameHost, Occupation.Mercenary, Occupation.RansomBroker, Occupation.Musician,
        };
        public static int ClosedOut { get; private set; }

        private bool ClosedRoom(string location) => Interiors.Interiors.IsClosedRoom(_visit?.StringId, location);   // (a room in its own building is open)

        /// <summary>The room's people may be out now: the tavern always; the hall and dungeon while native would let the
        /// player in (a bribe paid counts).</summary>
        private bool ClosedOpen(string location)
        {
            if (location == "tavern") return true;
            return InteriorAccess.Check(_visit.StringId, location).Allowed;
        }

        private static bool ComesOut(LocationCharacter lc, string location)
        {
            CharacterObject ch = lc?.Character;
            if (ch == null) return false;
            if (location == "prison") return true;
            if (ch.IsHero) return true;
            // hall_household_outside: your hall's household (steward, captain, chaplain, scribe) out before its shut door, as the hall's
            // heroes are; without it their treasury, garrison, books and realm lines can't be had where the hall is shut.
            if (location == "lordshall" && BattleSettings.HallHouseholdOutside && Properties.Household.Tagged(lc) != null) return true;
            return location == "tavern" && TavernTrades.Contains(ch.Occupation);
        }

        private readonly Dictionary<string, List<Spot>> _yards = new Dictionary<string, List<Spot>>();

        /// <summary>Standing places before a shut door: rows on the navmesh in front of it (2.5-11 m out, +-70 degrees), at the
        /// door's own height, facing out. Null when the catalog has no door for it.</summary>
        private List<Spot> Yard(string location)
        {
            if (_yards.TryGetValue(location, out List<Spot> got)) return got;
            var frame = Interiors.Interiors.DoorFrame(_visit.StringId, location);
            if (!frame.HasValue) { _yards[location] = null; return null; }
            Vec3 door = frame.Value.Door;
            Vec2 outward = frame.Value.Outward.LengthSquared > 1e-4f ? frame.Value.Outward.Normalized() : new Vec2(0f, 1f);
            var list = new List<Spot>();
            Vec2? drinkers = location == "tavern" && BattleSettings.AliveTavernYard ? Alive.TavernLife.DrinkersTable(Mission.Scene, door, outward) : null;
            // yard_place_heights: the face is asked at four heights over the door's, not only 1.5 m up (Sargot's tavern: 5 places for 25 people before the door, run 20261124_201538,
            // while S5's read of the same navmesh has faces under most of the forecourt). Either way the other way's count is logged, so one run says what the switch changes.
            List<Spot> Places(bool wide)
            {
                var places = new List<Spot>();
                // (The wide way also looks closer together: run 20261125_020713 gave 13 places for the tavern's 25 people from the 6 x 7 candidates, the forecourt
                // being a small floor with furniture holes; places are kept 1.1 m apart either way.)
                float[] radii = wide ? new[] { 2.5f, 3.5f, 4.5f, 5.5f, 7f, 8.5f, 10f, 11.5f } : new[] { 2.5f, 4f, 5.5f, 7f, 9f, 11f };
                int rays = wide ? 5 : 3;
                float step = wide ? 0.25f : 0.4f;   // (+-72 or +-69 degrees)
                foreach (float r in radii)
                {
                    for (int k = -rays; k <= rays; k++)
                    {
                        float ang = k * step;
                        Vec2 d = outward;
                        d.RotateCCW(ang);
                        Vec3 at = door + (d * r).ToVec3();
                        float z;
                        if (wide)
                        {
                            if (!Alive.TavernLife.YardGroundAt(Mission.Scene, at.AsVec2, door.z, out z, 2.5f)) continue;
                        }
                        else
                        {
                            var face = PathFaceRecord.NullFaceRecord;
                            Mission.Scene.GetNavMeshFaceIndex(ref face, at + new Vec3(0f, 0f, 1.5f), true);
                            if (!face.IsValid()) continue;
                            z = new WorldPosition(Mission.Scene, at + new Vec3(0f, 0f, 1.5f)).GetNavMeshZ();
                            if (float.IsNaN(z) || Math.Abs(z - door.z) > 2.5f) continue;
                        }
                        if (places.Any(s => (s.Position.AsVec2 - at.AsVec2).LengthSquared < 1.2f)) continue;
                        // (Clear of the tavern yard's board table: TavernLife.SetupYard sets it 6 m out and 5 m to the left.)
                        if (location == "tavern" && (at.AsVec2 - (door.AsVec2 + outward * 6f + outward.LeftVec() * 5f)).LengthSquared < 6.25f) continue;
                        // (And of the drinkers' table, alive_tavern_yard: TavernLife.DrinkersTable gives the same place each time.)
                        if (location == "tavern" && drinkers.HasValue && (at.AsVec2 - drinkers.Value).LengthSquared < 9f) continue;
                        places.Add(new Spot { Position = new Vec3(at.x, at.y, z), Facing = d, Tags = new[] { "closed_yard" } });
                    }
                }
                return places;
            }
            bool useWide = BattleSettings.YardPlaceHeights;
            list = Places(useWide);
            Log.Info($"people: {_visit.Name}: {list.Count} places before the shut {location} door at ({door.x:F0},{door.y:F0}) (the face asked {(useWide ? "at four heights, on a closer grid" : "1.5 m up, on the old grid")}; {(useWide ? "1.5 m up on the old grid" : "at four heights on the closer one")} would give {Places(!useWide).Count})");
            _yards[location] = list;
            return list;
        }

        /// <summary>The player talks to one of a shut room's people: native's conversations read CampaignMission.Current.Location
        /// (the wanderer's tavern lines, the tavern's staff), so for the talk it is the room they came out of.</summary>
        public static void BeforeTalk(Agent agent)
        {
            SettlementPeople sp = Instance;
            if (sp?._visit == null || agent == null || !BattleSettings.InteriorsClosed || !(CampaignMission.Current is CampaignMissionComponent c)) return;
            Person p = sp._people.Values.FirstOrDefault(x => x.Agent == agent);
            if (p == null || !sp.ClosedRoom(p.Location)) return;
            Location loc = sp._visit.LocationComplex?.GetLocationWithId(p.Location);
            if (loc == null) return;
            c.Location = loc;
            sp._talkRoom = true;
        }

        /// <summary>The talk is over: the location back to where the player is.</summary>
        public static void AfterTalk()
        {
            SettlementPeople sp = Instance;
            if (sp == null || !sp._talkRoom) return;
            sp._talkRoom = false;
            if (sp._visit == null || sp._location == null || !(CampaignMission.Current is CampaignMissionComponent c)) return;
            Location back = sp._visit.LocationComplex?.GetLocationWithId(sp._location);
            if (back != null) c.Location = back;
        }

        private bool _talkRoom;

        public override void OnMissionTick(float dt)
        {
            if (Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            try
            {
                Tick(dt);
            }
            catch (Exception e)
            {
                Log.Info($"people: tick failed: {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}");
            }
        }

        /// <summary>People of a visit left behind mid-talk: they go once it is over.</summary>
        private readonly List<Agent> _afterTalk = new List<Agent>();

        // ---------------------------------------------------------------- the village runs when a raid ends the visit (raid_cast_runs)

        private readonly List<Leaver> _runners = new List<Leaver>();
        public int RunnersSent { get; private set; }

        /// <summary>A village's cast, seen, at the end of a visit that a raid made: not faded where he stands, but running for the nearest house door (or, with
        /// none in reach, away from the village) and gone in at it. False: unseen (gone at once, as before).</summary>
        private bool RunAway(Agent a)
        {
            if (a == null || !a.IsActive()) return false;
            if (Party.PartyPresence.Instance == null || Party.PartyPresence.Instance.Hidden(a.Position)) return false;
            Vec3 to = NearestDoor(a.Position);
            if (!to.IsValid)
            {
                Vec2 centre = Vec2.Invalid;
                if (_visit != null) Settlements.SettlementPresence.Instance?.GateOf(_visit, out centre, out _);
                Vec2 away = centre.IsValid && (a.Position.AsVec2 - centre).LengthSquared > 1f ? (a.Position.AsVec2 - centre).Normalized() : new Vec2(1f, 0f);
                Vec2 p = a.Position.AsVec2 + away * 70f;
                to = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true));
            }
            UsablePoints.Silence(a);   // (native's walking reads the visit's settlement)
            a.SetMaximumSpeedLimit(-1f, false);
            var wp = new WorldPosition(Mission.Scene, to);
            a.SetScriptedPosition(ref wp, false);
            _runners.Add(new Leaver { Agent = a, Door = to, Since = Mission.CurrentTime });
            RunnersSent++;
            return true;
        }

        private void TickRunners()
        {
            for (int i = _runners.Count - 1; i >= 0; i--)
            {
                Leaver l = _runners[i];
                if (!l.Agent.IsActive()) { _runners.RemoveAt(i); continue; }
                if ((l.Agent.Position.AsVec2 - l.Door.AsVec2).Length < 2.5f || Mission.CurrentTime - l.Since > 25f || Party.PartyPresence.Instance?.Hidden(l.Agent.Position) == true)
                {
                    PopIn.PopLog.FadeOut("townsfolk", l.Agent, true, false);
                    _runners.RemoveAt(i);
                }
            }
        }

        // people_trace_ms: the frame's phases (ms), logged when the frame is over the threshold
        private static readonly string[] TraceNames = { "head+tail", "visit change", "points", "populate", "1 s scan", "spawn: pick spot", "spawn: SpawnAgent", "spawn: action set", "spawn: behaviours", "spawn: after-created", "spawn: rest", "leavers", "sync+loader", "doomed points", "after-talk fades", "runners", "recruitment" };
        private readonly double[] _trace = new double[17];
        private bool _pointsReady;
        private long _traceAt;
        private bool _tracing;
        private readonly List<string> _traceSpawns = new List<string>();
        private float _trailUntil = -1f;   // (crash_trail: the visit's first 30 s are written step by step)

        private void Mark(int phase)
        {
            if (!_tracing) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            _trace[phase] += (now - _traceAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _traceAt = now;
        }

        private void Tick(float dt)
        {
            float traceMs = BattleSettings.PeopleTraceMs;
            _tracing = traceMs > 0f;
            if (_tracing) { Array.Clear(_trace, 0, _trace.Length); _traceSpawns.Clear(); _traceAt = System.Diagnostics.Stopwatch.GetTimestamp(); }
            try { TickPhases(dt); }
            finally
            {
                if (_tracing)
                {
                    Mark(0);
                    double total = 0; foreach (double v in _trace) total += v;
                    if (total >= traceMs)
                    {
                        var parts = new List<string>();
                        for (int i = 0; i < _trace.Length; i++) if (_trace[i] >= 0.5) parts.Add($"{TraceNames[i]} {_trace[i]:F1}");
                        Log.Info($"people trace: {total:F0} ms at {_visit?.Name?.ToString() ?? "no visit"} -- {string.Join(", ", parts)}" +
                                 (_traceSpawns.Count > 0 ? $"; spawns: {string.Join(", ", _traceSpawns)}" : ""));
                    }
                    _tracing = false;
                }
            }
        }

        // "castcensus" (test word): the visit's cast 10 s and 30 s after it was populated, one line each, sorted: character,
        // location, the spot's tag and position (m), spawned or not -- people_spread_steps' visit census, arm against arm.
        private float _populatedAt = -1f;
        private int _censusDone;
        private static readonly bool CastCensus = AutoTest.Arguments.Contains("castcensus");
        private void CensusTick()
        {
            if (!CastCensus || _visit == null || _populatedAt < 0f || _censusDone >= 2) return;
            float at = _censusDone == 0 ? 10f : 30f;
            if (Mission.CurrentTime < _populatedAt + at) return;
            _censusDone++;
            var rows = new List<string>();
            foreach (Person p in _people.Values)
            {
                string spot = p.SpotAt.IsValid ? $"({p.SpotAt.x:F0},{p.SpotAt.y:F0})" : "-";
                rows.Add($"{p.Character?.Character?.StringId} {p.Location} {p.SpotTag ?? "-"} {spot} {(p.Agent != null ? (p.Agent.IsActive() ? "in" : "gone") : "none")}");
            }
            rows.Sort(StringComparer.Ordinal);
            int active = _people.Values.Count(p => p.Agent != null && p.Agent.IsActive());
            Log.Info($"castcensus {_visit.StringId} +{at:F0}s: {_people.Count} people ({active} active), {_queue.Count} queued");
            foreach (string row in rows) Log.Info($"castcensus {_visit.StringId} +{at:F0}s {row}");
        }

        private void TickPhases(float dt)
        {
            UsablePoints.TickDoomed(Mission.CurrentTime);
            Mark(13);
            _gateWatch.RemoveAll(g => !g.Agent.IsActive() || Mission.CurrentTime > g.Until);
            if (_populated) _guards?.Tick(Mission.CurrentTime);
            for (int i = _afterTalk.Count - 1; i >= 0; i--)
            {
                Agent a = _afterTalk[i];
                if (!a.IsActive()) { _afterTalk.RemoveAt(i); continue; }
                if (InConversation(a)) continue;
                PopIn.PopLog.FadeOut("townsfolk", a, true, false);
                _afterTalk.RemoveAt(i);
            }
            Mark(14);
            if (_runners.Count > 0) TickRunners();
            Mark(15);
            Recruitment.AddDialog();
            Recruitment.Tick();
            Mark(16);
            Settlement s = SettlementPresence.Instance?.Inside;
            // A settlement under siege has no cast: native's siege missions hold soldiers only. Its townsfolk, guards,
            // their points and door guards go at once (guards in the defenders' team, walkers pathing, and the points'
            // usable machines under the siege AI's scans brought the siege to 600-760 ms frames: sieges lane bisect
            // 86c54a0..1d35109), and none come while it lasts.
            if (s != null && UnderSiege(s)) s = null;
            var phase = System.Diagnostics.Stopwatch.StartNew();
            void Slow(string what) { if (phase.Elapsed.TotalMilliseconds > 50) Log.Info($"people: {what} took {phase.Elapsed.TotalMilliseconds:F0} ms in one frame"); phase.Restart(); }
            Mark(0);
            if (s != _visit)
            {
                if (_visit != null) EndVisit();
                Slow("the visit's end");
                if (s != null) { _trailUntil = Mission.CurrentTime + 30f; CrashTrail.Step($"people: visit begins {s.StringId}"); BeginVisit(s); }
                Slow("the visit's start");
            }
            Mark(1);
            if (_visit == null) return;
            CensusTick();
            SyncLocation();
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            bool streamed = loader == null || !loader.Streamed || loader.StreamComplete(_visit.StringId);
            phase.Restart();
            Mark(12);
            if (!_populated)
            {
                if (!streamed || _spotTable == null || !_spotTable.IsCompleted) return;
                // (The usable points first: the cast is placed on them as it spawns, as native's opening simulation does.)
                bool pointsDone = _points == null || _points.Tick(loader, streamed);
                Slow("the usable points' step");
                Mark(2);
                if (!pointsDone) return;
                bool spread = BattleSettings.PeopleSpreadSteps;
                // people_spread_steps: the points' last step and the populate in different frames, and nothing else after the populate
                if (spread && !_pointsReady) { _pointsReady = true; return; }
                CrashTrail.Step("people: populate");
                Populate();
                CrashTrail.Step("people: populate done");
                if (_populatedAt < 0f) { _populatedAt = Mission.CurrentTime; _censusDone = 0; }
                Slow("populating the cast");
                Mark(3);
                if (spread) return;
            }
            bool scanned = false;
            if ((_scan -= dt) <= 0f)
            {
                scanned = true;
                _scan = 1f;
                bool tr = BattleSettings.CrashTrail && Mission.CurrentTime < _trailUntil;
                if (tr) CrashTrail.Step("people: scan: reconcile");
                Reconcile(streamed);
                if (tr) CrashTrail.Step("people: scan: door traffic");
                if (_points != null && streamed) DoorTraffic();
                if (tr) CrashTrail.Step("people: scan: crowd budget");
                CrowdBudget();
                if (tr) CrashTrail.Step("people: scan: watch stuck");
                _points?.WatchStuck(_people.Values.Where(p => p.Agent != null).Select(p => (p.Agent, p.SpotAt)), Mission.CurrentTime);
                if (tr) CrashTrail.Step("people: scan done");
                Slow("the 1 s scan (reconcile, doors, crowd budget)");
                Mark(4);
            }
            // people_spawn_budget_ms: spawns stop once this frame's spawns took that long (at least one a frame); 0 = SpawnsPerFrame
            // whatever they cost (R1 run 20261107_173024: a village's cast, 187 ms in one frame).
            float budget = BattleSettings.PeopleSpawnBudgetMs;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int spawned = 0;
            // (people_spread_steps: no spawn in a frame that ran the 1 s scan)
            for (int n = 0; n < SpawnsPerFrame && _queue.Count > 0 && !(scanned && BattleSettings.PeopleSpreadSteps); n++)
            {
                if (budget > 0f && spawned > 0 && sw.Elapsed.TotalMilliseconds >= budget) break;
                (LocationCharacter lc, string loc) = _queue.Dequeue();
                if (_people.ContainsKey(lc)) continue;
                if (BattleSettings.CrashTrail && Mission.CurrentTime < _trailUntil) CrashTrail.Step($"people: spawn {lc.Character?.StringId} ({lc.SpecialTargetTag}) in {loc}");
                Spawn(lc, loc);
                spawned++;
            }
            if (spawned > 0 && sw.Elapsed.TotalMilliseconds > 50) Log.Info($"people: {spawned} spawned in one frame in {sw.Elapsed.TotalMilliseconds:F0} ms ({_queue.Count} queued)");
            Mark(10);
            if (spawned > 0 && BattleSettings.CrashTrail && Mission.CurrentTime < _trailUntil) CrashTrail.Step($"people: {spawned} spawned, leavers next");
            TickLeavers();
            Mark(11);
        }

        // ------------------------------------------------------------------ routines: the cast changes during a visit

        /// <summary>Routines (dawn, dusk): the locations are filled again as a native mission opening now would fill them
        /// (merchants by day, the night's few), keeping whoever is still in them -- the same character for the same spot
        /// -- so only the difference moves: those no longer there walk out through a house door, newcomers come out of
        /// one. Heroes stay as they are (their native lists are not time-dependent; a second copy is dropped).</summary>
        public bool Refresh(string why)
        {
            if (_visit == null || !_populated || !(CampaignMission.Current is CampaignMissionComponent)) return false;
            _eveningAway.Clear();
            var before = new Dictionary<string, List<LocationCharacter>>();
            foreach (string id in Locations)
            {
                Location loc = _visit.LocationComplex?.GetLocationWithId(id);
                if (loc == null) continue;
                before[id] = loc.GetCharacterList().ToList();
                // (The arena master stays: native adds him once, on entering the town -- ArenaMasterCampaignBehavior's
                // SettlementEntered -- not when a location is filled, so a redo never brought him back.)
                loc.RemoveAllCharacters(lc => lc.Character == null || (!lc.Character.IsHero && lc.Character.Occupation != Occupation.ArenaMaster && !Claimed.Contains(lc) && !QuestPlaced.Contains(lc)));   // (nor a character a quest drives itself or placed)
            }
            _inArea = null;   // the spots native closes at night (disable_at_night), open again by day
            _points?.Refresh();
            // Filled as on arrival: an interior not loaded answers its spots from its own scene only while unpopulated --
            // refilled populated, the tavern, hall and prison got 0 spots and native put nobody in them (no tavern keeper
            // or smith after the dusk redo: integration run 2026-10-19).
            _populated = false;
            Populate(refill: true);
            int kept = 0, added = 0, dropped = 0, heroCopies = 0;
            foreach (var kv in before)
            {
                Location loc = _visit.LocationComplex.GetLocationWithId(kv.Key);
                List<LocationCharacter> now = loc.GetCharacterList().ToList();
                foreach (LocationCharacter lc in now.Where(l => l.Character != null && l.Character.IsHero))
                {
                    if (!kv.Value.Contains(lc) && kv.Value.Any(o => o.Character == lc.Character))
                    {
                        loc.RemoveLocationCharacter(lc);
                        heroCopies++;
                    }
                }
                List<LocationCharacter> old = kv.Value.Where(l => l.Character != null && !l.Character.IsHero).ToList();
                foreach (LocationCharacter lc in now.Where(l => l.Character != null && !l.Character.IsHero))
                {
                    LocationCharacter same = old.FirstOrDefault(o => o.Character == lc.Character && o.SpecialTargetTag == lc.SpecialTargetTag);
                    if (same == null) { added++; continue; }
                    old.Remove(same);
                    loc.RemoveLocationCharacter(lc);
                    loc.AddCharacter(same);
                    kept++;
                }
                dropped += old.Count;
            }
            _arriveUntil = Mission.CurrentTime + ArrivalWindow;
            _scan = 0f;   // reconcile at once: the dropped leave through the doors, the new ones come out of them
            Refreshes++;
            LastRefresh = $"{_visit.Name} ({why}): {kept} stay, {dropped} leave, {added} arrive{(heroCopies > 0 ? $", {heroCopies} second hero copies dropped" : "")}";
            Log.Info("people: routine: " + LastRefresh);
            return true;
        }

        /// <summary>Routines: a guard shift ends -- this share of the guards on duty walk off through a door, and a fresh
        /// man for each post comes out of one (the same location character: the post stays manned in the campaign).</summary>
        public int ChangeGuards(float share)
        {
            if (_visit == null || !_populated) return 0;
            var guards = _people.Values.Where(p => p.Agent != null && p.Agent.IsActive() && p.SpotTag != null && p.SpotTag.StartsWith("sp_guard") && Outdoors(p.Location)).ToList();
            int n = (int)Math.Round(guards.Count * share);
            foreach (Person p in guards.OrderBy(_ => MBRandom.RandomInt()).Take(n))
            {
                _people.Remove(p.Character);
                FreeSpot(p);
                Dismiss(p.Agent);
            }
            if (n > 0)
            {
                _arriveUntil = Mission.CurrentTime + ArrivalWindow;
                _scan = 0f;
            }
            GuardChanges += n;
            return n;
        }

        /// <summary>The visited settlement's house doors (not its gates), from the streamed props.</summary>
        private List<Vec3> Doors()
        {
            if (_doors == null && _visit != null)
                _doors = Mission.GetMissionBehavior<NativeSettlementLoader>()?.PropPositions(_visit.StringId, n => n.Contains("door") && !n.Contains("gate")) ?? new List<Vec3>();
            return _doors ?? new List<Vec3>();
        }

        private Vec3 NearestDoor(Vec3 from)
        {
            List<Vec3> doors = Doors();
            if (doors.Count == 0) return Vec3.Invalid;
            Vec3 d = doors.OrderBy(x => (x.AsVec2 - from.AsVec2).LengthSquared).First();
            return (d.AsVec2 - from.AsVec2).Length <= DoorRange ? d : Vec3.Invalid;
        }

        /// <summary>Off he goes: to the nearest house door if there is one in reach and he can be seen, else gone now.</summary>
        private void Dismiss(Agent a)
        {
            if (a == null || !a.IsActive()) return;
            Departures++;
            Vec3 door = NearestDoor(a.Position);
            bool seen = Party.PartyPresence.Instance != null && !Party.PartyPresence.Instance.Hidden(a.Position);
            if (!door.IsValid || !seen)
            {
                PopIn.PopLog.FadeOut("townsfolk", a, true, false);
                return;
            }
            UsablePoints.Silence(a);   // (native's walking would take him back to a bench)
            var wp = new WorldPosition(Mission.Scene, door);
            a.SetScriptedPosition(ref wp, false);
            _leaving.Add(new Leaver { Agent = a, Door = door, Since = Mission.CurrentTime });
        }

        private void TickLeavers()
        {
            for (int i = _leaving.Count - 1; i >= 0; i--)
            {
                Leaver l = _leaving[i];
                if (!l.Agent.IsActive()) { _leaving.RemoveAt(i); continue; }
                if ((l.Agent.Position.AsVec2 - l.Door.AsVec2).Length < 2.5f || Mission.CurrentTime - l.Since > LeaveGiveUp)
                {
                    PopIn.PopLog.FadeOut("townsfolk", l.Agent, true, false);
                    _leaving.RemoveAt(i);
                }
            }
        }

        /// <summary>Door traffic, once a second: every 15-30 s one of the common townsfolk (or villagers) outdoors, unseen
        /// or in view, walks to the nearest house door and goes in (Dismiss); 40-120 s later the same character comes out
        /// of a door near the spot he is given and walks to a place of his own (native's walking). Not mid-talk, not a
        /// hero, not one a quest drives.</summary>
        private void DoorTraffic()
        {
            float now = Mission.CurrentTime;
            if (_nextDoorTrip < 0f) { _nextDoorTrip = now + 10f; return; }
            if (now < _nextDoorTrip) return;
            _nextDoorTrip = now + 15f + MBRandom.RandomFloat * 15f;
            Person p = _people.Values.Where(x => Outdoors(x.Location) && x.Agent != null && x.Agent.IsActive() && !Claimed.Contains(x.Character)
                                                 && x.Character.Character != null && !x.Character.Character.IsHero
                                                 && (x.Character.Character.Occupation == Occupation.Townsfolk || x.Character.Character.Occupation == Occupation.Villager)
                                                 && !InConversation(x.Agent) && NearestDoor(x.Agent.Position).IsValid)
                .OrderBy(_ => MBRandom.RandomInt()).FirstOrDefault();
            if (p == null) return;
            _people.Remove(p.Character);
            FreeSpot(p);
            _awayUntil[p.Character] = now + 40f + MBRandom.RandomFloat * 80f;
            _fromDoor.Add(p.Character);
            Dismiss(p.Agent);
            DoorTripsIn++;
        }

        // ---------------------------------------------------------------- the evening (evening_life, D161)

        private readonly HashSet<LocationCharacter> _eveningAway = new HashSet<LocationCharacter>();

        /// <summary>D161: the common townsfolk and villagers gone home for the evening this visit (Alive.EveningLife); cleared by a refresh.</summary>
        public int EveningAway => _eveningAway.Count;

        /// <summary>D161: the common townsfolk and villagers outdoors now, with an agent (the ones the evening sends home). No LINQ.</summary>
        public int CountCommonOutdoors()
        {
            int n = 0;
            foreach (Person p in _people.Values)
                if (Outdoors(p.Location) && p.Agent != null && p.Agent.IsActive() && GenericStroller(p.Character)) n++;
            return n;
        }

        /// <summary>D161: one common townsperson outdoors for the evening: out of the player's sight (hidden true) or in it (false),
        /// standing (not on his way anywhere), not mid-talk, not <paramref name="not"/>, within <paramref name="within"/> metres of
        /// <paramref name="near"/> when it is valid. Null when there is none.</summary>
        public Person PickCommon(bool hidden, Vec3 near, float within, Agent not = null)
        {
            Party.PartyPresence pres = Party.PartyPresence.Instance;
            Person best = null;
            float bestD = float.MaxValue;
            foreach (Person p in _people.Values)
            {
                Agent a = p.Agent;
                if (a == null || a == not || !a.IsActive() || !Outdoors(p.Location) || !GenericStroller(p.Character) || InConversation(a)) continue;
                bool h = pres == null || pres.Hidden(a.Position);
                if (h != hidden) continue;
                float d = near.IsValid ? (a.Position.AsVec2 - near.AsVec2).Length : 0f;
                if (near.IsValid && d > within) continue;
                if (!hidden && a.MovementVelocity.LengthSquared > 0.04f) continue;
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        /// <summary>D161: the evening takes this person: no longer the cast's (no spot, no door trips, not counted), away until the next
        /// refresh (dusk brings native's night list). Returns his agent, now the caller's to move and to send off.</summary>
        public Agent TakeForEvening(Person p)
        {
            if (p == null || !_people.ContainsKey(p.Character)) return null;
            _people.Remove(p.Character);
            FreeSpot(p);
            _awayUntil[p.Character] = float.MaxValue;
            _eveningAway.Add(p.Character);
            return p.Agent;
        }

        /// <summary>D161: send a taken agent home: to the nearest house door if he can be seen, else gone now (as the cast's own leavers).</summary>
        public void SendOff(Agent a) => Dismiss(a);

        // ---------------------------------------------------------------- the crowd budget (town_crowd_budget)

        /// <summary>The native cast's generic strollers are the visited town's budget (the headcount native has at that spot and hour: the townsfolk and
        /// villagers of its outdoor location). Every extra the life systems made outdoors in the visit area (Alive.AlivePeople.Extras: children's play, queues,
        /// carts, wash day, the work life, events, the crier's audience...) takes one place: as many native strollers as there are extras are sent home --
        /// the ones out of sight first, then the farthest -- and come back (out of a door) as the extras go.</summary>
        private static readonly string[] BudgetExempt = { "RoomLife.", "DistrictCrowd.", "Triumph.", "WildlifeLogic." };
        private readonly HashSet<LocationCharacter> _budgetAway = new HashSet<LocationCharacter>();
        private float _budgetNext, _budgetLogAt;
        private int _budgetRef, _budgetActive, _budgetExtras, _budgetPeakAway, _budgetPeakExtras;
        /// <summary>compat_living_economy: how crowded this town's square is against the middle town's (Living Economy's people and events;
        /// 1 with it off). Under 1 more strollers are sent home, over 1 the life scenes may stand more people before the budget is full.</summary>
        private float _budgetCrowd = 1f;
        public float BudgetCrowd => _budgetCrowd;
        private string _budgetLastLog = "";
        private readonly Dictionary<string, int> _budgetPeakBySource = new Dictionary<string, int>();

        /// <summary>Native strollers sent home for the extras now.</summary>
        public int BudgetDisplaced => _budgetAway.Count;
        public int BudgetReference => _budgetRef;
        public int BudgetExtras => _budgetExtras;
        public int BudgetActive => _budgetActive;
        /// <summary>No place is left: every native stroller is gone or away and the extras fill the headcount. Optional scenes do not begin.</summary>
        public bool BudgetFull => BattleSettings.TownCrowdBudget && _populated && _budgetRef > 0 && _budgetActive == 0 && _budgetExtras >= (int)Math.Ceiling(_budgetRef * Math.Max(1f, _budgetCrowd));
        public string BudgetReport { get; private set; } = "";

        private bool GenericStroller(LocationCharacter lc) =>
            lc?.Character != null && !lc.Character.IsHero && !Claimed.Contains(lc) && !QuestPlaced.Contains(lc) &&
            (lc.Character.Occupation == Occupation.Townsfolk || lc.Character.Occupation == Occupation.Villager);

        private void CrowdBudget()
        {
            if (!BattleSettings.TownCrowdBudget || _visit == null || !_populated) return;
            float now = Mission.CurrentTime;
            if (now < _budgetNext) return;
            _budgetNext = now + 2f;
            Location outdoor = _visit.LocationComplex?.GetLocationWithId(_visit.IsVillage ? "village_center" : "center");
            if (outdoor == null) return;
            var active = _people.Values.Where(p => Outdoors(p.Location) && p.Agent != null && p.Agent.IsActive() && GenericStroller(p.Character)).ToList();
            _budgetActive = active.Count;
            // (The headcount native shows here: those out, those home for a while -- door trips and the budget's own -- and those still to come
            // out; a native character with no spot never comes, and is not counted.)
            _budgetRef = active.Count + _awayUntil.Count(kv => kv.Value > now && !_people.ContainsKey(kv.Key) && GenericStroller(kv.Key)) + _queue.Count(q => Outdoors(q.Item2) && GenericStroller(q.Item1) && !_awayUntil.ContainsKey(q.Item1));
            // The extras of this visit, outdoors, in the visit area.
            // people_extras_mission_guard (HOTFIX_0_1_1 row 36): the list is static and outlives a load, so it can hold the
            // agents of a mission that has ended. Agent.IsActive reads the native agent's state through a cached pointer:
            // on a dead mission's agent that is freed memory, and once it is unmapped the read is an AccessViolationException
            // the game does not survive (runs 20261115_011531, 20261115_014325, 20261115_042559: the trail's last step is
            // this one). An agent of another mission is dropped first, by its managed Mission field, before anything is
            // asked of it.
            if (BattleSettings.PeopleExtrasMissionGuard)
            {
                Mission here = Mission;
                int stale = Alive.AlivePeople.Extras.RemoveAll(e => e.Agent != null && e.Agent.Mission != here);
                if (stale > 0)
                {
                    CrashTrail.Step("people: stale extras dropped");
                    Log.Info($"people: {stale} extras of an ended mission dropped from the crowd budget's list (people_extras_mission_guard)");
                }
            }
            CrashTrail.Step("people: crowd budget: extras");
            Alive.AlivePeople.Extras.RemoveAll(e => e.Agent == null || !e.Agent.IsActive());
            CrashTrail.Step("people: crowd budget: extras pruned");
            var mine = new List<(Agent Agent, string Source)>();
            foreach (var e in Alive.AlivePeople.Extras)
            {
                if (BudgetExempt.Any(x => e.Source.StartsWith(x))) continue;
                Vec3 pos = e.Agent.Position;
                if (pos.z - Mission.Scene.GetTerrainHeight(pos.AsVec2, true) > 60f) continue;   // (in a pocket above the town)
                if (!Settlements.SettlementPresence.Contains(_visit, pos.AsVec2)) continue;
                mine.Add(e);
            }
            _budgetExtras = mine.Count;
            _budgetPeakExtras = Math.Max(_budgetPeakExtras, mine.Count);
            foreach (var g in mine.GroupBy(e => e.Source)) _budgetPeakBySource[g.Key] = Math.Max(_budgetPeakBySource.TryGetValue(g.Key, out int n) ? n : 0, g.Count());
            _budgetCrowd = Compat.LivingEconomyBridge.CrowdOf(_visit);
            int allowed = Math.Max(0, (int)Math.Round(_budgetRef * Math.Min(1f, _budgetCrowd)) - mine.Count);
            Agent me = Mission.MainAgent;
            if (active.Count > allowed)
            {
                // Out of sight first, then the farthest from the player; not mid-talk, not one already leaving.
                var candidates = active.Where(p => !InConversation(p.Agent) && !_leaving.Any(l => l.Agent == p.Agent) && NearestDoor(p.Agent.Position).IsValid)
                    .OrderBy(p => Party.PartyPresence.Instance != null && !Party.PartyPresence.Instance.Hidden(p.Agent.Position) ? 1 : 0)
                    .ThenByDescending(p => me == null ? 0f : (p.Agent.Position - me.Position).LengthSquared).ToList();
                foreach (Person p in candidates.Take(Math.Min(3, active.Count - allowed)))
                {
                    _people.Remove(p.Character);
                    FreeSpot(p);
                    _awayUntil[p.Character] = float.MaxValue;
                    _budgetAway.Add(p.Character);
                    _fromDoor.Add(p.Character);
                    Dismiss(p.Agent);
                }
            }
            else if (active.Count < allowed && _budgetAway.Count > 0)
            {
                // Room again: a couple come back, out of a door.
                foreach (LocationCharacter lc in _budgetAway.Take(Math.Min(2, allowed - active.Count)).ToList())
                {
                    _budgetAway.Remove(lc);
                    _awayUntil.Remove(lc);
                }
            }
            _budgetPeakAway = Math.Max(_budgetPeakAway, _budgetAway.Count);
            BudgetReport = $"{_visit.Name}: native {_budgetRef} strollers, {active.Count} out, {_budgetAway.Count} sent home for {mine.Count} extras ({string.Join(", ", mine.GroupBy(e => e.Source).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))})";
            if (now >= _budgetLogAt && BudgetReport != _budgetLastLog && (mine.Count > 0 || _budgetAway.Count > 0))
            {
                _budgetLogAt = now + 30f;
                _budgetLastLog = BudgetReport;
                Log.Info("people: crowd budget -- " + BudgetReport);
            }
        }

        private void EndBudget()
        {
            if (_budgetRef > 0 || _budgetPeakExtras > 0)
                Log.Info($"people: crowd budget at {_visit?.Name} over the visit -- native {_budgetRef}; at most {_budgetPeakExtras} extras and {_budgetPeakAway} native strollers sent home for them; by system at most: " +
                         string.Join(", ", _budgetPeakBySource.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
            _budgetAway.Clear();
            _budgetPeakBySource.Clear();
            _budgetRef = _budgetActive = _budgetExtras = _budgetPeakAway = _budgetPeakExtras = 0;
            _budgetLastLog = "";
        }

        /// <summary>The spot a person held is free again (his replacement may take it).</summary>
        private void FreeSpot(Person p)
        {
            if (!p.SpotAt.IsValid || !_used.TryGetValue(p.Location, out HashSet<Spot> used)) return;
            used.RemoveWhere(u => (u.Position - p.SpotAt).LengthSquared < 0.25f);
        }

        private void BeginVisit(Settlement s)
        {
            _visit = s;
            _pointsReady = false;
            _populatedAt = -1f; _censusDone = 0;
            _inArea = null;
            _populated = false;
            _location = null;
            _scan = 0f;
            _points = BattleSettings.NativeBehaviours ? new UsablePoints(Mission, s) : null;
            _guards = s.IsVillage ? null : new Interiors.DoorGuards(Mission, s);
            Log.Info($"people: visit to {s.Name} -- the cast follows once it has streamed in");
        }

        private void EndVisit()
        {
            EndBudget();
            // (A village whose visit a raid ends: its cast runs for the doors, seen, instead of vanishing where it stands.)
            bool run = BattleSettings.RaidCastRuns && _visit != null && _visit.IsVillage && Raids.RaidPresence.Emptied(_visit.StringId);
            int n = 0;
            // (One the player is talking to stays until the talk is over -- faded mid-conversation the game died silently:
            // integration run 2026-10-18, a test teleport out of Epicrotea during a talk, 173 agents removed, then nothing.)
            foreach (Person p in _people.Values)
            {
                if (p.Agent == null || !p.Agent.IsActive()) continue;
                if (_points != null) UsablePoints.Silence(p.Agent);   // (native's walking reads the visit's settlement)
                if (InConversation(p.Agent)) _afterTalk.Add(p.Agent);
                else if (run && RunAway(p.Agent)) { }
                else PopIn.PopLog.FadeOut("townsfolk", p.Agent, true, false);
                n++;
            }
            Removed += n;
            foreach (Leaver l in _leaving)
            {
                if (!l.Agent.IsActive()) continue;
                if (InConversation(l.Agent)) _afterTalk.Add(l.Agent);
                else PopIn.PopLog.FadeOut("townsfolk", l.Agent, true, false);
            }
            _leaving.Clear();
            _awayUntil.Clear();
            _fromDoor.Clear();
            if (BattleSettings.LeakSweepAgents) _shutSeen.Clear();   // (it gained a visit's shut-in people every night visit)
            _nextDoorTrip = -1f;
            _doors = null;
            _arriveUntil = -1f;
            _people.Clear();
            _used.Clear();
            _queue.Clear();
            _yards.Clear();
            // (Counted before the points go: the log below read them from a null and always said 0.)
            int putBack = _points?.PutBack ?? 0, strolls = _points?.Strolls ?? 0, rerouted = _points?.Rerouted ?? 0, unstuck = _points?.Unstuck ?? 0;
            _points?.Clear();
            _guards?.Clear();
            _guards = null;
            _points = null;
            Log.Info($"people: left {_visit.Name} -- {n} agents removed (walking ticks held with no settlement current so far: {WalkingTicksSkipped}; put back onto the navmesh {putBack}; idle people sent strolling {strolls}, gave up a point {rerouted}, stuck short and unstuck {unstuck}; stroll legs walked in all {StrollBehavior.Legs}; beside a crowded spot in all {Strollers}; doomed points removed so far {UsablePoints.DoomedRemoved} over {UsablePoints.DoomedFrames} frames, {UsablePoints.DoomedLeft} queued)");
            _visit = null;
        }

        /// <summary>The location's characters, as a native mission opening in it would have them.</summary>
        /// <param name="refill">A routine's redo of the cast (Refresh): no Populated event -- its listeners replay the visit's
        /// quest mission hooks, once a visit.</param>
        private void Populate(bool refill = false)
        {
            if (!(CampaignMission.Current is CampaignMissionComponent c)) { _populated = true; return; }
            Location was = c.Location;
            var counts = new List<string>();
            foreach (string id in Locations)
            {
                Location loc = _visit.LocationComplex?.GetLocationWithId(id);
                if (loc == null) continue;
                Dictionary<string, int> free = FreeTags(id);
                CrashTrail.Step($"people: fill {id}");
                c.Location = loc;
                try
                {
                    CampaignEventDispatcher.Instance.LocationCharactersAreReadyToSpawn(free);
                }
                catch (Exception e)
                {
                    Log.Info($"people: {_visit.Name} {id}: filling it failed: {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}");
                }
                counts.Add($"{id} {loc.GetCharacterList().Count()} ({free.Values.Sum()} spots)");
            }
            c.Location = was;
            _populated = true;   // (after counting: Spots() answers for unloaded interiors only until then)
            LastReport = $"{_visit.Name}: {string.Join(", ", counts)}";
            Log.Info($"people: {LastReport}");
            if (refill) return;
            CrashTrail.Step("people: Populated listeners");
            try { Populated?.Invoke(_visit); }
            catch (Exception e) { Log.Info($"people: after filling {_visit.Name}: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Free spawn spots of a location by tag (MissionAgentHandler.FindUnusedUsablePointCount's role).</summary>
        private Dictionary<string, int> FreeTags(string location)
        {
            var d = new Dictionary<string, int>();
            foreach (Spot sp in Spots(location) ?? Enumerable.Empty<Spot>())
            {
                foreach (string t in sp.Tags) d[t] = d.TryGetValue(t, out int n) ? n + 1 : 1;
            }
            return d;
        }

        /// <summary>A location's spots in world coordinates; null while they are not there (an interior not loaded).</summary>
        private List<Spot> Spots(string location)
        {
            // Closed doors: before the populate the room's own spot counts (native fills it by them), then the yard.
            if (ClosedRoom(location) && _populated) return Yard(location);
            if (Outdoors(location))
            {
                // Only spots within the visit area: one beyond it (Epicrotea's farthest are 135 m out, the area 81 m and
                // its doors) would end the visit for whoever walks up to talk.
                if (_inArea == null && _spotTable != null && _spotTable.IsCompleted)
                    _inArea = _spotTable.Result.TryGetValue(_visit.StringId, out List<Spot> l) ? UsableSpots(l) : new List<Spot>();
                return _inArea ?? new List<Spot>();
            }
            InteriorInfo i = Interiors.Interiors.IsReady(_visit.StringId, location) ? Interiors.Interiors.Loaded(_visit.StringId, location) : null;
            if (i == null)
            {
                // Not loaded (yet): its counts, for filling the location, from the interior scene itself.
                return _populated ? null : Interiors.Interiors.SpotTags(_visit.StringId, location)?.Select(t => new Spot { Tags = t }).ToList() ?? new List<Spot>();
            }
            return i.SpawnSpots.Select(x => new Spot { Position = x.Frame.origin, Facing = x.Frame.rotation.f.AsVec2, Tags = x.Tags }).ToList();
        }

        internal const float SpreadRadius = 12f;
        internal const int SpreadCap = 5;
        /// <summary>Cast members set beside a crowded spot because no spot was free (all visits).</summary>
        public static int Strollers { get; private set; }

        private static readonly HashSet<string> GenericTags = new HashSet<string> { "npc_common", "npc_common_limited", "npc_wait", "npc_idle", "unaffected_by_area", "disable_at_night", "hold_tag_always" };

        /// <summary>The outdoor spots the cast may stand on this visit:
        /// - within the visit area (one beyond it would end the visit for whoever walks up to talk);
        /// - on the world's navmesh at the spot's own height (a spot whose height the table got wrong, on a canopy or a
        ///   roof, is left out; the rest are put on the navmesh);
        /// - not the ones native leaves empty at night (disable_at_night);
        /// - of the generic standing spots, only town_crowd of them (a whole town's crowd in the market area was far too
        ///   many: playtest 2).</summary>
        private List<Spot> UsableSpots(List<Spot> all)
        {
            var list = new List<Spot>();
            bool night = Campaign.Current.IsNight;
            float crowd = BattleSettings.TownCrowd;
            var rng = new Random(_visit.StringId.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            int offNav = 0, nightOff = 0, thinned = 0, alley = 0, roleMoved = 0;
            List<Quests.WorldAlleys.Area> areas = Quests.QuestScenes.Enabled ? Quests.WorldAlleys.Areas(_visit.StringId) : null;
            foreach (Spot sp0 in all)
            {
                Spot sp = sp0;
                string[] alleyTags = areas == null ? null : Quests.WorldAlleys.Retag(areas, sp.Position, sp.Tags);
                if (alleyTags != null) { sp = new Spot { Position = sp.Position, Facing = sp.Facing, Tags = alleyTags }; alley++; }
                if (!Settlements.SettlementPresence.Contains(_visit, sp.Position.AsVec2)) continue;
                if (night && sp.Tags.Contains("disable_at_night")) { nightOff++; continue; }
                if (sp.Tags.All(t => GenericTags.Contains(t)) && rng.NextDouble() > crowd) { thinned++; continue; }
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, sp.Position + new Vec3(0f, 0f, 0.5f), true);
                float nz = face.IsValid() ? new WorldPosition(Mission.Scene, sp.Position + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ() : float.NaN;
                Vec3 at = sp.Position;
                if ((float.IsNaN(nz) || Math.Abs(nz - sp.Position.z) > 1.2f) && sp.Tags.Any(t => t.StartsWith("sp_") && !RolelessTags.Contains(t)))
                {
                    // A spot with a role of its own (the smith at his forge, a merchant at his stall) stands where the
                    // navmesh is cut out round its prop: on the nearest navmesh within 3 m, not dropped (Epicrotea's only
                    // sp_blacksmith: no smith in every people run since 2026-10-19).
                    nz = NearestNavmesh(ref at);
                    if (!float.IsNaN(nz)) roleMoved++;
                }
                if (float.IsNaN(nz) || Math.Abs(nz - at.z) > 1.2f)
                {
                    if (offNav++ == 0)
                    {
                        var any = PathFaceRecord.NullFaceRecord;
                        Mission.Scene.GetNavMeshFaceIndex(ref any, sp.Position + new Vec3(0f, 0f, 0.5f), false);
                        float anyZ = any.IsValid() ? new WorldPosition(Mission.Scene, sp.Position + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ() : float.NaN;
                        Log.Info($"people: {_visit.Name}: first spot off the navmesh at ({sp.Position.x:F1},{sp.Position.y:F1},{sp.Position.z:F2}) {string.Join(",", sp.Tags)}: " +
                                 $"face (enabled only) {face.IsValid()} id {(face.IsValid() ? face.FaceGroupIndex : -1)}, any face {any.IsValid()} id {(any.IsValid() ? any.FaceGroupIndex : -1)} z {anyZ:F2}, " +
                                 $"terrain {Mission.Scene.GetTerrainHeight(sp.Position.AsVec2, true):F2}, ground {Mission.Scene.GetGroundHeightAtPosition(sp.Position + new Vec3(0f, 0f, 1f)):F2}");
                    }
                    continue;
                }
                list.Add(new Spot { Position = new Vec3(at.x, at.y, nz), Facing = sp.Facing, Tags = sp.Tags });
            }
            Log.Info($"people: {_visit.Name}: {list.Count} spots for the cast ({offNav} off the navmesh, {roleMoved} role spots moved onto it, {nightOff} closed at night, {thinned} generic ones thinned to {crowd:P0}{(areas != null ? $"; {alley} in its {areas.Count} alleys" : "")})");
            return list;
        }

        /// <summary>Spot tags that name no role of their own (area and crowd tags: such a spot off the navmesh is dropped).</summary>
        private static readonly HashSet<string> RolelessTags = new HashSet<string> { "sp_guard", "sp_guard_unarmed", "sp_notable", "sp_npc_wait" };

        /// <summary>The navmesh height nearest a point within 3 m (rings of 1, 2 and 3 m, eight bearings each), the point
        /// moved there; NaN if none within 1.2 m of its height.</summary>
        private float NearestNavmesh(ref Vec3 at)
        {
            for (float r = 1f; r <= 3f; r += 1f)
            {
                for (int k = 0; k < 8; k++)
                {
                    float b = k * (float)Math.PI / 4f;
                    Vec3 p = at + new Vec3((float)Math.Cos(b) * r, (float)Math.Sin(b) * r, 0f);
                    var face = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref face, p + new Vec3(0f, 0f, 0.5f), true);
                    if (!face.IsValid()) continue;
                    float z = new WorldPosition(Mission.Scene, p + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                    if (float.IsNaN(z) || Math.Abs(z - at.z) > 1.2f) continue;
                    at = new Vec3(p.x, p.y, z);
                    return z;
                }
            }
            return float.NaN;
        }

        /// <summary>Spawns missing characters, removes those no longer in their location.</summary>
        private void Reconcile(bool centreReady)
        {
            var present = new HashSet<LocationCharacter>();
            foreach (string id in Locations)
            {
                Location loc = _visit.LocationComplex?.GetLocationWithId(id);
                if (loc == null) continue;
                bool closed = ClosedRoom(id);
                bool ready = Outdoors(id) ? centreReady : closed ? centreReady && ClosedOpen(id) : InteriorReady(id) && RoomIndexed(id);
                foreach (LocationCharacter lc in loc.GetCharacterList())
                {
                    present.Add(lc);
                    if (Claimed.Contains(lc)) continue;
                    if (closed && !ComesOut(lc, id)) continue;
                    if (!ready || _people.ContainsKey(lc) || _queue.Any(q => q.Item1 == lc)) continue;
                    if (_awayUntil.TryGetValue(lc, out float back) && back > Mission.CurrentTime) continue;   // (in a house for now)
                    if (Shut(lc, id)) { _shutSeen.Add(lc); continue; }
                    if (_shutSeen.Remove(lc) && Outdoors(id)) _fromDoor.Add(lc);   // (back at noon: out of a house door)
                    _queue.Enqueue((lc, id));
                }
            }
            foreach (Person p in _people.Values.Where(p => !present.Contains(p.Character) || Shut(p.Character, p.Location) || (!Outdoors(p.Location) && !InteriorReady(p.Location)) ||
                                                            (ClosedRoom(p.Location) && !ClosedOpen(p.Location))).ToList())
            {
                // Out in the open and gone from his location (routines): he walks off through a door; otherwise (an
                // interior unloading) he goes at once.
                if (p.Agent != null && p.Agent.IsActive() && InConversation(p.Agent)) continue;   // not mid-talk (VC4)
                if (Shut(p.Character, p.Location)) _shutSeen.Add(p.Character);
                if (Outdoors(p.Location) && (!present.Contains(p.Character) || Shut(p.Character, p.Location))) Dismiss(p.Agent);
                else if (p.Agent != null && p.Agent.IsActive()) PopIn.PopLog.FadeOut("townsfolk", p.Agent, true, false);
                FreeSpot(p);
                _people.Remove(p.Character);
                Removed++;
            }
        }

        private static readonly HashSet<string> ShopTags = new HashSet<string> { "sp_merchant", "sp_armorer", "sp_weaponsmith", "sp_horse_merchant", "sp_barber", "sp_merchant_notary", "sp_shop_seller" };
        private readonly HashSet<LocationCharacter> _shutSeen = new HashSet<LocationCharacter>();

        /// <summary>This character is not out now: on a feast day the shopkeepers' stalls are shut till noon (holy_shops); at night
        /// the lord's hall holds only its guards and heroes (hall_night). They return as the day turns: shopkeepers out of a house door.</summary>
        private bool Shut(LocationCharacter lc, string location)
        {
            if (lc?.Character == null || _visit == null || lc.Character.IsHero) return false;
            string tag = lc.SpecialTargetTag;
            if (Outdoors(location) && BattleSettings.HolyShops && tag != null && ShopTags.Contains(tag) &&
                Festivals.Festivals.HolyDay(_visit) != null && Alive.WorkCalendar.Hour < 12f) return true;
            if (location == "lordshall" && BattleSettings.HallNight && Campaign.Current != null && Campaign.Current.IsNight &&
                !(tag != null && tag.StartsWith("sp_guard"))) return true;
            return false;
        }

        private readonly List<(Agent Agent, float Until)> _gateWatch = new List<(Agent, float)>();
        public int GateWalks { get; private set; }

        /// <summary>Curfew (curfew_guard_walk): the guards nearest the gate walk to it as it shuts, stand there a while and go back
        /// to their posts. Returns how many went.</summary>
        public int GuardsToGate(Vec3 gate, int count)
        {
            if (!BattleSettings.CurfewGuardWalk || _visit == null || !_populated || !gate.IsValid) return 0;
            var guards = _people.Values.Where(p => p.Agent != null && p.Agent.IsActive() && Outdoors(p.Location) && !_gateWatch.Any(g => g.Agent == p.Agent) &&
                                                   (p.Character.SpecialTargetTag?.StartsWith("sp_guard") == true))
                .OrderBy(p => (p.Agent.Position.AsVec2 - gate.AsVec2).LengthSquared).Take(count).ToList();
            int n = 0;
            foreach (Person p in guards)
            {
                Vec3 to = gate + (Vec2.FromRotation(n * 2.4f) * 2.5f).ToVec3();
                if (!UsablePoints.Errand(p.Agent, to, 45f)) continue;
                _gateWatch.Add((p.Agent, Mission.CurrentTime + 50f));
                n++;
            }
            GateWalks += n;
            if (n > 0) Log.Info($"people: {n} guards of {_visit.Name} walk to the gate for the curfew");
            return n;
        }

        private Spot PickSpot(LocationCharacter lc, string location)
        {
            List<Spot> spots = Spots(location);
            if (spots == null || spots.Count == 0) return null;
            if (!_used.TryGetValue(location, out HashSet<Spot> used)) _used[location] = used = new HashSet<Spot>();
            bool Taken(Spot s) => used.Any(u => (u.Position - s.Position).LengthSquared < 0.25f);
            Spot Random(IEnumerable<Spot> from)
            {
                List<Spot> free = from.Where(s => !Taken(s)).ToList();
                return free.Count == 0 ? null : free[MBRandom.RandomInt(free.Count)];   // as native: a random free point
            }
            Spot Free(string tag) => tag == null ? null : Random(spots.Where(s => s.Tags.Contains(tag)));
            // The generic crowd spread out: a free generic spot where fewer than SpreadCap are already taken within
            // SpreadRadius; none free so: no spot (they are elsewhere in town, as native when its spots run out).
            // Native's spots bunch in squares: playtest 2 still had 18-20 in one 15 m circle of Epicrotea after the
            // thinning, the least crowded fallback filling a square once the others were full.
            Spot Spread(string tag)
            {
                if (!Outdoors(location)) return Free(tag);   // (a tavern's crowd stands close: rooms keep native's pick)
                List<Spot> free = spots.Where(s => s.Tags.Contains(tag) && !Taken(s)).ToList();
                if (free.Count == 0) return null;
                // With native behaviours the cast already out stands where native's placement put it (on its points), not
                // at the spots it was given: count the people where they are, or a square got both its spot-takers and
                // the points' users (Epicrotea's craft street: 15 in a 15 m circle).
                List<Vec2> standing = _points != null
                    ? _people.Values.Where(p => p.Agent != null && p.Agent.IsActive() && Outdoors(p.Location)).Select(p => p.Agent.Position.AsVec2).ToList()
                    : used.Select(u => u.Position.AsVec2).ToList();
                int Near(Spot s) => standing.Count(u => (u - s.Position.AsVec2).LengthSquared < SpreadRadius * SpreadRadius);
                // The spread only breaks ties (user, 2026-10-24: the crowd matches native's headcount): a spot where fewer
                // than SpreadCap stand, else the free one with the fewest near it -- never none while one is free.
                List<Spot> open = free.Where(s => Near(s) < SpreadCap).ToList();
                if (open.Count > 0) return open[MBRandom.RandomInt(open.Count)];
                int least = free.Min(Near);
                List<Spot> quietest = free.Where(s => Near(s) == least).ToList();
                return quietest[MBRandom.RandomInt(quietest.Count)];
            }
            // No free generic spot at all (557 spots, 189 people: the spots are fewer than native's cast once the
            // night's and the alleys' are gone): he stands 1-3 m beside one anyone has, and walks as natively
            // (StrollBehavior and WalkingBehavior over npc_common points).
            Spot Beside()
            {
                List<Spot> generic = spots.Where(s => s.Tags.All(t => GenericTags.Contains(t))).ToList();
                if (generic.Count == 0) return null;
                Spot at = generic[MBRandom.RandomInt(generic.Count)];
                for (int i = 0; i < 8; i++)
                {
                    float ang = MBRandom.RandomFloat * 6.2832f, r = 1.2f + MBRandom.RandomFloat * 1.8f;
                    Vec3 p = at.Position + new Vec3((float)Math.Cos(ang) * r, (float)Math.Sin(ang) * r, 0f);
                    var face = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref face, p + new Vec3(0f, 0f, 0.5f), true);
                    if (!face.IsValid()) continue;
                    float nz = new WorldPosition(Mission.Scene, p + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                    if (float.IsNaN(nz) || Math.Abs(nz - at.Position.z) > 1f) continue;
                    return new Spot { Position = new Vec3(p.x, p.y, nz), Facing = at.Facing, Tags = at.Tags };
                }
                return new Spot { Position = at.Position, Facing = at.Facing, Tags = at.Tags };
            }
            string want = lc.SpecialTargetTag;
            Spot spot = want != null && GenericTags.Contains(want) ? Spread(want) : Free(want);
            // Our own people (Properties: cwe_household_*) take any free spot of the room when it has none of theirs.
            if (spot == null && want != null && want.StartsWith("cwe_")) spot = Free("npc_common") ?? Random(spots);
            // (A hall with no throne spot -- the wall level 2 keeps of the Empire, the Aserai and Vlandia -- seats its ruler, or your
            // spouse, at a notable's spot, else on any of the room's common ones: forced onto a tag with no spot he never came.)
            if (spot == null && want == "sp_throne") spot = Free("sp_king") ?? Free("sp_notable") ?? Free("npc_common");
            // A gang member keeps to his alley: native adds the whole gang (Epicrotea: 126) and its alleys' points ran out at
            // ~10 each here, so the rest stood on the town's common spots -- one by the market started his talk with whoever
            // stood within 5 m (MissionAlleyHandler), within seconds of arriving (integration run 2026-10-20). With no
            // alley spot free he is elsewhere in town.
            bool gang = want != null && want.StartsWith("alley_");
            if (spot == null && !lc.ForceSpawnInSpecialTargetTag && !gang)
            {
                spot = Spread("npc_common_limited") ?? Spread("npc_common");   // (no spot left: they are elsewhere in town)
                // Indoors native's last resort: any free point of the scene (MissionAgentHandler.SpawnWanderingAgent) -- a
                // port's 166 townsfolk outnumber its common spots (Quyaz showed 131 of 190).
                if (spot == null && !Outdoors(location)) spot = Random(spots);
                if (spot == null && Outdoors(location)) { spot = Beside(); if (spot != null) Strollers++; }
            }
            // Closed doors: the yard has no tags of the room's (spawnpoint_tavernkeeper, sp_throne, sp_prisoner): anyone
            // forced onto his own tag stands at any free place before the door.
            if (spot == null && ClosedRoom(location)) spot = Random(spots);
            if (spot != null) used.Add(spot);
            return spot;
        }

        /// <summary>The character's native behaviours (lc.AddBehaviors, as SpawnWanderingAgentWithInitialFrame gives them),
        /// pointed at the visit's prop index for its location. Built with CampaignMission.Current.Location set to the
        /// character's own location: WalkingBehavior reads indoors / outdoors from it once, when it is made.</summary>
        private bool GiveBehaviours(Agent agent, LocationCharacter lc, string location)
        {
            if (!(CampaignMission.Current is CampaignMissionComponent c)) return false;
            Location loc = _visit.LocationComplex?.GetLocationWithId(location);
            if (loc == null) return false;
            Location was = c.Location;
            try
            {
                c.Location = loc;
                MissionAgentHandler h = _points.HandlerFor(location);
                Quests.QuestScenes.GiveNavigator(agent, lc, h);
                SandBox.AgentNavigator nav = agent.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator;
                UsablePoints.KeepToSpotIfPlaceless(nav, h, lc.SpecialTargetTag);
                // A common tag (npc_common_limited, npc_wait, ...) is no place of one's own: with every point of it taken,
                // native's walking makes the rest wait beside the tag's first point -- all of them, at the one point
                // (Epicrotea: 13-18 in one 15 m circle). Without it they take any free common place, or stay put.
                if (nav != null && lc.SpecialTargetTag != null && UsablePoints.GenericTags.Contains(lc.SpecialTargetTag)) nav.SpecialTargetTag = null;
            }
            finally
            {
                c.Location = was;
            }
            return agent.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator != null;
        }

        /// <summary>One location character as MissionAgentHandler.SpawnWanderingAgentWithInitialFrame builds it.</summary>
        private void Spawn(LocationCharacter lc, string location)
        {
            long ts0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Mark(10);
            Spot spot = PickSpot(lc, location);
            Mark(5);
            if (spot == null)
            {
                bool gangMember = lc.SpecialTargetTag != null && lc.SpecialTargetTag.StartsWith("alley_");
                NoSpot++;
                if (gangMember) NoSpotGang++;
                else if (NoSpotOther++ < 20) Log.Info($"people: no spot for {lc.Character?.Name} ({lc.SpecialTargetTag ?? "no tag"}{(lc.ForceSpawnInSpecialTargetTag ? ", forced" : "")}) in {_visit.Name} {location}");
                _people[lc] = new Person { Character = lc, Location = location };   // not retried every second
                return;
            }
            try
            {
                Team team = lc.CharacterRelation == LocationCharacter.CharacterRelations.Friendly ? Mission.PlayerAllyTeam
                    : lc.CharacterRelation == LocationCharacter.CharacterRelations.Enemy ? Mission.PlayerEnemyTeam : Team.Invalid;
                (uint c1, uint c2) = MissionAgentHandler.GetAgentSettlementColors(lc);
                Vec3 at = spot.Position + new Vec3(0f, 0f, 0.05f);
                Vec2 dir = spot.Facing.LengthSquared > 1e-4f ? spot.Facing.Normalized() : new Vec2(0f, 1f);
                // During a routine change newcomers come out of the nearest house door and walk to their spot.
                bool fromHouse = _fromDoor.Remove(lc);
                Vec3 door = (Mission.CurrentTime < _arriveUntil || fromHouse) && Outdoors(location) ? NearestDoor(spot.Position) : Vec3.Invalid;
                if (fromHouse && door.IsValid) DoorTripsOut++;
                if (door.IsValid) at = door + new Vec3(0f, 0f, 0.05f);
                AgentBuildData data = new AgentBuildData(lc.AgentData).Team(team).InitialPosition(in at).InitialDirection(in dir)
                    .ClothingColor1(c1).ClothingColor2(c2).CivilianEquipment(lc.UseCivilianEquipment).NoHorses(true)
                    .Banner(lc.Character?.HeroObject?.Clan?.Banner);
                Mark(10);
                Agent agent = Mission.SpawnAgent(data);
                Mark(6);
                if (PopIn.PopLog.On) PopIn.PopLog.Came("townsfolk", agent);   // (the pop-in gate)
                if (!string.IsNullOrEmpty(lc.ActionSetCode))
                {
                    AnimationSystemData anim = data.AgentMonster.FillAnimationSystemData(MBGlobals.GetActionSet(lc.ActionSetCode), lc.Character.GetStepSize(), false);
                    agent.SetActionSet(ref anim);
                }
                Mark(7);
                bool closedRoom = ClosedRoom(location);
                bool native = !closedRoom && _points != null && GiveBehaviours(agent, lc, location);
                Mark(8);
                if (closedRoom)
                {
                    // Before the shut door they keep their place (no room points to walk to); a navigator for the quests'
                    // and conversations' sake.
                    Quests.QuestScenes.GiveNavigator(agent, lc);
                    if (ClosedOut++ < 60) Log.Info($"people: {lc.Character?.Name} ({(lc.Character?.IsHero == true ? "hero, " : "")}{lc.Character?.Occupation}) out before {_visit.Name}'s shut {location} door");
                }
                // Outdoors anyone with no place of his own strolls while native's walking has no free point for him.
                if (native && Outdoors(location) && (lc.SpecialTargetTag == null || UsablePoints.GenericTags.Contains(lc.SpecialTargetTag)))
                    UsablePoints.AddStroll(agent, spot.Position);
                if (!native && !closedRoom && Quests.QuestScenes.Enabled) Quests.QuestScenes.GiveNavigator(agent, lc);   // quests drive their characters through it
                Mark(10);
                lc.AfterAgentCreated?.Invoke(agent);
                Mark(9);
                if (native && (Outdoors(location) ? _points.Complete : _points.RoomIndexed(location)))
                {
                    // Native from here: out of the door he walks to the place he chose; otherwise he is set on it at once.
                    if (door.IsValid) Arrivals++;
                    else UsablePoints.Simulate(agent, at);
                }
                else if (door.IsValid)
                {
                    var to = new WorldPosition(Mission.Scene, spot.Position);
                    agent.SetScriptedPositionAndDirection(ref to, dir.RotationInRadians, false);
                    Arrivals++;
                }
                _people[lc] = new Person { Character = lc, Location = location, Agent = agent, SpotTag = spot.Tags.FirstOrDefault(), SpotAt = spot.Position };
                Spawned++;
                if (_tracing) _traceSpawns.Add($"{lc.Character?.StringId} {(System.Diagnostics.Stopwatch.GetTimestamp() - ts0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0}");
            }
            catch (Exception e)
            {
                _people[lc] = new Person { Character = lc, Location = location };
                Log.Info($"people: spawning {lc.Character?.Name} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>CampaignMission.Current.Location follows the player: the interior they are in, else the centre.</summary>
        private void SyncLocation()
        {
            InteriorInfo inside = Interiors.Interiors.Current;
            string want = inside != null && inside.SettlementId == _visit.StringId ? inside.LocationId : _visit.IsVillage ? "village_center" : "center";
            if (want == _location || !(CampaignMission.Current is CampaignMissionComponent c)) return;
            Location loc = _visit.LocationComplex?.GetLocationWithId(want);
            if (loc == null) return;
            if (Quests.QuestScenes.Enabled && want.StartsWith("house_") && loc.GetCharacterList().Any(x => !Claimed.Contains(x) && !_people.ContainsKey(x)))   // (only for those not yet tried: a dead thug or one with no spot is not waited for)
            {
                // A quest's house (Prodigal Son) acts on its first tick there: not before its people stand in it.
                _scan = 0f;
                return;
            }
            c.Location = loc;
            _location = want;
            Log.Info($"people: location now {want}");
            try { LocationChanged?.Invoke(want); }
            catch (Exception e) { Log.Info($"people: after moving to {want}: {e.GetType().Name}: {e.Message}"); }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            foreach (Person p in _people.Values)
            {
                if (p.Agent == affectedAgent) p.Agent = null;
            }
        }

        // ---- CampaignMissionComponent.OnCharacterLocationChanged: natively MissionAgentHandler fades the character out or
        // spawns it at the door; there is no MissionAgentHandler in the world (a NullReferenceException), and Reconcile
        // picks the change up within a second.
        private static bool _patched;

        private static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            _patched = true;
            try
            {
                MethodInfo m = typeof(CampaignMissionComponent).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .FirstOrDefault(x => x.Name.EndsWith("OnCharacterLocationChanged"));
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(SettlementPeople).GetMethod(nameof(LocationChangedPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                GameplayHost.Patched.Add("CampaignMissionComponent.OnCharacterLocationChanged (prefix, people)");
                Log.Info("people: CampaignMissionComponent.OnCharacterLocationChanged patched");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("CampaignMissionComponent.OnCharacterLocationChanged: " + e.Message);
                Log.Info("people: patching OnCharacterLocationChanged failed: " + e.Message);
            }
            try
            {
                GameplayHost.Harmony.Patch(AccessTools.Method(typeof(SandBox.Missions.AgentBehaviors.WalkingBehavior), "Tick"),
                    prefix: new HarmonyMethod(typeof(SettlementPeople).GetMethod(nameof(WalkingTickPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                GameplayHost.Patched.Add("WalkingBehavior.Tick (prefix, people)");
                Log.Info("people: WalkingBehavior.Tick patched (waits while no settlement is current)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("WalkingBehavior.Tick: " + e.Message);
                Log.Info("people: patching WalkingBehavior.Tick failed: " + e.Message);
            }
        }

        public static int WalkingTicksSkipped;

        /// <summary>Native's walking reads Settlement.CurrentSettlement (a village's people linger longer) on the first tick
        /// after a simulation. In the world the visit can end a frame before its cast is silenced (SettlementPresence leaves
        /// first, SettlementPeople's tick follows): a NullReferenceException in the agents' tick, the game down (naval run
        /// 2026-10-20, leaving Vostrum). With no settlement current the walking waits a frame.</summary>
        private static bool WalkingTickPrefix()
        {
            if (OpenWorldCampaignContext.Current == null || Settlement.CurrentSettlement != null) return true;
            WalkingTicksSkipped++;
            return false;
        }

        private static bool LocationChangedPrefix(CampaignMissionComponent __instance)
        {
            if (OpenWorldCampaignContext.Current == null || __instance.Mission?.GetMissionBehavior<MissionAgentHandler>() != null) return true;
            SettlementPeople p = Instance;
            if (p != null) p._scan = 0f;
            return false;
        }
    }
}
