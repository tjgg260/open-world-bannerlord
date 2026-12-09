using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// Native's prop index for the visited settlement, so native's own daily behaviours run in the world: people walk
    /// between their places, sit on benches and chairs, lean, browse stalls, gossip in pairs, and guards keep their posts.
    /// <list type="bullet">
    /// <item>Natively MissionAgentHandler.GetAllProps indexes every UsableMachine of the scene (UsablePlace, Chair, the
    /// AnimationPoint sets) by its entity tags; WalkingBehavior, StandGuardBehavior, PatrollingGuardBehavior, FleeBehavior
    /// and ChangeLocationBehavior ask it for a free point with the character's SpecialTargetTag (else npc_common). The
    /// streamed world lost those scripts (the bake keeps meshes and collision only), so there was nothing to ask and the
    /// cast stood at its spots.</item>
    /// <item>Rebuilt here per visit from the world's prop rows (NativeSettlementLoader.PropFrames): every row whose native
    /// prefab carries a usable script (read from the game's prefab XMLs) is instantiated at its world frame without
    /// physics and with its meshes taken off -- the streamed copy stays the visible, solid one -- leaving only the
    /// scripts and their standing points.</item>
    /// <item>The index lives in a MissionAgentHandler per location that is never added to the world mission (nothing
    /// else in the world sees one: its ticks, start-up scan and agent bookkeeping would run over the whole map), filled
    /// through its own private steps (navmesh and night checks, paired points). The behaviours of the visit's cast are
    /// pointed at their location's handler (Inject) instead of being stripped (QuestScenes.GiveNavigator).</item>
    /// <item>Rooms (tavern, hall, prison, houses) get theirs once their pocket is ready (BuildRoom): the pocket's own
    /// machines if its pieces kept their scripts, else copies of the room's usable markers.</item>
    /// </list>
    /// </summary>
    public sealed class UsablePoints
    {
        private static readonly string[] UsableScripts = { "UsablePlace", "Chair", "AnimationPoint", "SmithingMachine" };
        /// <summary>The only scripts a copied prefab may carry (PatrolArea: the guards' beats, sp_guard_patrol): others
        /// (Bird, LightCycle, MusicianGroup, popup cameras, passages) would act a second time beside the world's own or
        /// need a native scene's handlers.</summary>
        private static readonly string[] AllowedScripts = { "UsablePlace", "Chair", "AnimationPoint", "ChairUsePoint", "PatrolArea", "SmithingMachine" };
        private static System.Threading.Tasks.Task<HashSet<string>> _usable;

        private const int PlacePerFrame = 12;
        /// <summary>Common places within SettlementPeople.SpreadRadius: fewer than the spawn spots' SpreadCap, as the spawn
        /// spread counts the people already on them too.</summary>
        private const int CommonPlaces = SettlementPeople.SpreadCap;

        private static readonly AccessTools.FieldRef<MissionAgentHandler, Dictionary<string, List<UsableMachine>>> PointsOf =
            AccessTools.FieldRefAccess<MissionAgentHandler, Dictionary<string, List<UsableMachine>>>("_usablePoints");
        private static readonly AccessTools.FieldRef<MissionAgentHandler, Dictionary<string, List<UsableMachine>>> PairedOf =
            AccessTools.FieldRefAccess<MissionAgentHandler, Dictionary<string, List<UsableMachine>>>("_pairedUsablePoints");
        private static readonly MethodInfo DisableUnavailable = AccessTools.Method(typeof(MissionAgentHandler), "DisableUnavailableWaypoints");
        private static readonly MethodInfo DropDeactivated = AccessTools.Method(typeof(MissionAgentHandler), "RemoveDeactivatedUsablePlacesFromList");
        private static readonly MethodInfo InitPaired = AccessTools.Method(typeof(MissionAgentHandler), "InitializePairedUsableObjects");
        private static readonly PropertyInfo MissionOf = AccessTools.Property(typeof(MissionBehavior), "Mission");
        private static readonly FieldInfo GroupsOf = AccessTools.Field(typeof(AgentNavigator), "_behaviorGroups");
        private static readonly Dictionary<Type, List<FieldInfo>> HandlerFields = new Dictionary<Type, List<FieldInfo>>();

        internal static readonly HashSet<string> GenericTags = new HashSet<string> { "npc_common", "npc_common_limited", "npc_wait", "npc_idle", "unaffected_by_area", "disable_at_night", "hold_tag_always" };

        private readonly Mission _mission;
        private readonly Settlement _visit;
        private readonly string _outdoor;
        private readonly Dictionary<string, MissionAgentHandler> _handlers = new Dictionary<string, MissionAgentHandler>();
        private readonly Queue<(string Prefab, MatrixFrame Frame)> _toPlace = new Queue<(string, MatrixFrame)>();
        private readonly List<GameEntity> _entities = new List<GameEntity>();
        private readonly List<UsableMachine> _machines = new List<UsableMachine>();
        private bool _queued;

        /// <summary>Whether the outdoor index is built (every row placed and indexed).</summary>
        public bool Complete { get; private set; }

        public string Report { get; private set; } = "";
        public int Machines => _machines.Count;

        /// <summary>The prefab names with a usable script, read once from the game's prefab XMLs on a worker thread.</summary>
        public static void Prepare()
        {
            if (_usable == null) _usable = System.Threading.Tasks.Task.Run(ReadUsablePrefabs);
        }

        public UsablePoints(Mission mission, Settlement visit)
        {
            _mission = mission;
            _visit = visit;
            _outdoor = visit.IsVillage ? "village_center" : "center";
        }

        /// <summary>The location's handler (made on first ask; an interior's stays empty).</summary>
        public MissionAgentHandler HandlerFor(string location)
        {
            location = location ?? _outdoor;
            if (_handlers.TryGetValue(location, out MissionAgentHandler h)) return h;
            h = new MissionAgentHandler();
            MissionOf?.SetValue(h, _mission);
            return _handlers[location] = h;
        }

        /// <summary>One step of the build: queues the rows once the settlement has streamed in, then places a few a frame,
        /// and indexes them when all are placed. True once complete.</summary>
        public bool Tick(NativeSettlementLoader loader, bool streamed)
        {
            if (Complete) return true;
            if (!_queued)
            {
                if (!streamed || _usable == null || !_usable.IsCompleted || loader == null) return false;
                if (_usable.IsFaulted) { Complete = true; Report = "no usable prefabs read"; return true; }
                HashSet<string> usable = _usable.Result;
                // (Work spots are WorkLife's while it runs: its own workers stand on them by season and hour.)
                bool work = BattleSettings.AliveWork;
                // (The smith's anvil is the town's own blacksmith's: WorkLife leaves the visited town's smithing to him.)
                bool Worklife(string n) => work && Alive.WorkCalendar.Of(n, out Alive.Labour l) && l != Alive.Labour.Smith;
                foreach (var row in loader.PropFrames(_visit.StringId, n => usable.Contains(n) && !Worklife(n)))
                {
                    if (Settlements.SettlementPresence.Contains(_visit, row.Frame.origin.AsVec2)) _toPlace.Enqueue(row);
                }
                _queued = true;
            }
            for (int i = 0; i < PlacePerFrame && _toPlace.Count > 0; i++) Place(_toPlace.Dequeue());
            if (_toPlace.Count > 0) return false;
            Index();
            Complete = true;
            return true;
        }

        private void Place((string Prefab, MatrixFrame Frame) row) => PlaceInto(row.Prefab, row.Frame, _machines);

        private void PlaceInto(string prefab, MatrixFrame frame, List<UsableMachine> into)
        {
            try
            {
                GameEntity e = GameEntity.Instantiate(_mission.Scene, prefab, true, false);
                if (e == null) return;
                e.SetGlobalFrame(in frame);
                StripVisuals(e);
                var found = new List<UsableMachine>();
                Collect(e, found);
                if (found.Count == 0) { e.Remove(0); return; }
                _entities.Add(e);
                into.AddRange(found);
            }
            catch (Exception ex)
            {
                Log.Info($"people: usable point {prefab} at {_visit.StringId} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Takes the meshes and particles off the instance and its children: the streamed copy is the one seen.</summary>
        private static void StripVisuals(GameEntity e)
        {
            for (int i = e.MultiMeshComponentCount - 1; i >= 0; i--)
            {
                MetaMesh m = e.GetMetaMesh(i);
                if (m != null) e.RemoveMultiMesh(m);
            }
            foreach (GameEntity.ComponentType t in new[] { GameEntity.ComponentType.Light, GameEntity.ComponentType.Decal, GameEntity.ComponentType.ClothSimulator })
            {
                for (int i = e.GetComponentCount(t) - 1; i >= 0; i--)
                {
                    GameEntityComponent c = e.GetComponentAtIndex(i, t);
                    if (c != null) e.RemoveComponent(c);
                }
            }
            e.RemoveAllParticleSystems();
            foreach (GameEntity c in e.GetChildren()) StripVisuals(c);
        }

        private static void Collect(GameEntity e, List<UsableMachine> into)
        {
            into.AddRange(e.GetScriptComponents<UsableMachine>());
            foreach (GameEntity c in e.GetChildren()) Collect(c, into);
        }

        /// <summary>MissionAgentHandler.GetAllProps on our machines: by tag (sp_guard without the spear posts), the
        /// generic standing places thinned as the spawn spots are (town_crowd), then native's own checks -- standing points
        /// off the navmesh or closed at this time of day are deactivated, deactivated places dropped, paired points
        /// (two people at one animation) moved to their own list.</summary>
        private void Index()
        {
            Report = $"{_visit.Name}: " + IndexInto(HandlerFor(_outdoor), _machines, true) + $" (from {_entities.Count} props)";
            Log.Info($"people: {Report}");
        }

        /// <summary>One location's index from its machines; outdoors also the thinning and the alleys. Returns a report.</summary>
        private string IndexInto(MissionAgentHandler h, List<UsableMachine> machines, bool outdoor)
        {
            Dictionary<string, List<UsableMachine>> points = PointsOf(h), paired = PairedOf(h);
            points.Clear();
            paired.Clear();
            float crowd = BattleSettings.TownCrowd;
            var rng = new Random(_visit.StringId.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            int thinned = 0, alley = 0, dense = 0;
            var keptCommon = new List<(Vec2 At, int Places)>();
            // The alleys' AreaMarkers (MissionAgentHandler.GetAllProps): common places inside an alley belong to it alone,
            // keyed by its tag, so its gang keeps to it (WorldAlleys' areas, as the spawn spots are retagged).
            List<Quests.WorldAlleys.Area> areas = outdoor && Quests.QuestScenes.Enabled ? Quests.WorldAlleys.Areas(_visit.StringId) : null;
            foreach (UsableMachine m in machines)
            {
                // (Reopened before native's checks run again; a patrol area keeps its own: one waypoint open at a time.)
                if (!(m is SandBox.Objects.Usables.PatrolArea)) foreach (StandingPoint sp in m.StandingPoints) sp.IsDeactivated = false;
                string[] tags = m.GameEntity.Tags;
                if (tags.Length == 0) continue;
                string[] alleyTags = areas == null ? null : Quests.WorldAlleys.Retag(areas, m.GameEntity.GlobalPosition, tags);
                if (alleyTags != null)
                {
                    foreach (string t in alleyTags) if (!m.GameEntity.HasTag(t)) m.GameEntity.AddTag(t);
                    tags = alleyTags;
                    alley++;
                }
                else if (outdoor && tags.All(t => GenericTags.Contains(t)))
                {
                    if (rng.NextDouble() > crowd) { thinned++; continue; }
                    // Spread as the spawn spots are (SettlementPeople.SpreadCap within SpreadRadius): native's walking sends
                    // people to any free common place, and the market's bunch packed 18 into one 15 m circle (playtest 2, 017).
                    Vec2 at2 = m.GameEntity.GlobalPosition.AsVec2;
                    float r2 = SettlementPeople.SpreadRadius * SettlementPeople.SpreadRadius;
                    int places = Math.Max(1, m.StandingPoints.Count);
                    int near = keptCommon.Where(k => (k.At - at2).LengthSquared < r2).Sum(k => k.Places);
                    if (near > 0 && near + places > CommonPlaces) { dense++; continue; }
                    keptCommon.Add((at2, places));
                }
                foreach (string t in tags)
                {
                    if (t == "sp_guard" && m.GameEntity.HasTag("sp_guard_with_spear")) continue;
                    if (!points.TryGetValue(t, out List<UsableMachine> l)) points[t] = l = new List<UsableMachine>();
                    l.Add(m);
                }
            }
            try
            {
                DisableUnavailable?.Invoke(h, null);
                DropDeactivated?.Invoke(h, null);
                InitPaired?.Invoke(h, null);
            }
            catch (Exception e)
            {
                Log.Info($"people: native checks of {_visit.Name}'s points failed: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
            }
            int common = points.TryGetValue("npc_common", out List<UsableMachine> c) ? c.Count : 0;
            return $"{machines.Count} usable points, {points.Count} tags ({common} npc_common, {paired.Values.Sum(l => l.Count)} paired), {thinned} generic ones thinned, {dense} left out where they bunch, {alley} in alleys";
        }

        // ------------------------------------------------------------------ rooms

        private readonly Dictionary<string, List<UsableMachine>> _rooms = new Dictionary<string, List<UsableMachine>>();

        /// <summary>Rooms indexed so far, with their reports.</summary>
        public readonly Dictionary<string, string> RoomReports = new Dictionary<string, string>();

        public bool RoomIndexed(string location) => _rooms.ContainsKey(location);

        /// <summary>A room's index, once its pocket is ready: the pocket's own usable machines if its copied pieces kept
        /// their scripts, else script-only copies of its usable markers (the interior scene's M rows) at their frames.</summary>
        public void BuildRoom(string location, Interiors.InteriorInfo info)
        {
            if (info == null || _rooms.ContainsKey(location)) return;
            var machines = new List<UsableMachine>();
            foreach (GameEntity root in info.Entities ?? new List<GameEntity>()) Collect(root, machines);
            int own = machines.Count, copies = 0;
            if (own == 0 && _usable != null && _usable.IsCompleted && !_usable.IsFaulted)
            {
                HashSet<string> usable = _usable.Result;
                foreach (Interiors.InteriorSpot m in info.Spots)
                {
                    if (string.IsNullOrEmpty(m.Name) || !usable.Contains(m.Name)) continue;
                    int before = machines.Count;
                    PlaceInto(m.Name, m.Frame, machines);
                    if (machines.Count > before) copies++;
                }
            }
            _rooms[location] = machines;
            string r = IndexInto(HandlerFor(location), machines, false) + (own > 0 ? " (the room's own)" : $" ({copies} copied)");
            RoomReports[location] = r;
            Log.Info($"people: {_visit.Name} {location}: {r}");
        }

        /// <summary>A routine's redo (dawn, dusk): the night's closed places close, the day's open again.</summary>
        public void Refresh()
        {
            if (Complete) Index();
            foreach (var kv in _rooms) IndexInto(HandlerFor(kv.Key), kv.Value, false);
        }

        /// <summary>The visit is over: the instances go.</summary>
        public void Clear()
        {
            // Nobody keeps using or heading for a point that goes; the copies go a few seconds later, once the cast's
            // agents (faded in the same frame) are gone from the AI (a run died silently 23 s after leaving Sargot).
            foreach (UsableMachine m in _machines.Concat(_rooms.Values.SelectMany(l => l)))
            {
                foreach (StandingPoint sp in m.StandingPoints)
                {
                    try
                    {
                        if (sp.HasUser && sp.UserAgent != null && sp.UserAgent.IsActive()) sp.UserAgent.StopUsingGameObject(false);
                        if (sp.HasAIMovingTo && sp.MovingAgent != null && sp.MovingAgent.IsActive()) sp.MovingAgent.StopUsingGameObject(false);
                    }
                    catch { }
                }
            }
            float at = _mission.CurrentTime + 3f;
            foreach (GameEntity e in _entities) Doomed.Add((e, at));
            _entities.Clear();
            _machines.Clear();
            _rooms.Clear();
            RoomReports.Clear();
            foreach (MissionAgentHandler h in _handlers.Values)
            {
                PointsOf(h).Clear();
                PairedOf(h).Clear();
            }
            Complete = false;
        }

        private static readonly List<(GameEntity Entity, float At)> Doomed = new List<(GameEntity, float)>();
        internal static readonly bool WorldStateDoomed = WorldStatics.Register("UsablePoints.Doomed", ResetDoomed, () => Doomed.Count);

        /// <summary>Removes the copies of past visits whose time has come (SettlementPeople's tick).</summary>
        public static void TickDoomed(float now)
        {
            // people_doomed_budget_ms: the removals stop for this frame once they took that long (at least one a frame); the
            // rest go on the next frames, in the same order. R2_pt1 (2026-11-09): Sargot's points, 3 s after leaving, one
            // 313 ms frame -- each Remove pays the mission's object-list scans. 0 = all due points at once, as before.
            float budget = BattleSettings.PeopleDoomedBudgetMs;
            var sw = budget > 0f ? System.Diagnostics.Stopwatch.StartNew() : null;
            int removed = 0;
            for (int i = Doomed.Count - 1; i >= 0; i--)
            {
                if (Doomed[i].At > now) continue;
                if (sw != null && removed > 0 && sw.Elapsed.TotalMilliseconds >= budget) break;
                try { Doomed[i].Entity.Remove(0); } catch { }
                Doomed.RemoveAt(i);
                removed++;
            }
            if (removed > 0) { DoomedFrames++; DoomedRemoved += removed; }
        }

        /// <summary>people_doomed_budget_ms's frames that removed points, and the points removed in them.</summary>
        public static int DoomedFrames, DoomedRemoved;
        public static int DoomedLeft => Doomed.Count;

        /// <summary>At a mission's start: points a previous mission queued (its last 3 s) are dropped unremoved -- their scene went with that
        /// mission -- and the counters start again.</summary>
        public static void ResetDoomed() { Doomed.Clear(); DoomedFrames = DoomedRemoved = 0; }

        // ------------------------------------------------------------------ the cast's behaviours

        /// <summary>Points every behaviour of the navigator that keeps a MissionAgentHandler at this handler. False if the
        /// navigator's groups could not be read.</summary>
        public static bool Inject(AgentNavigator nav, MissionAgentHandler h)
        {
            if (!(GroupsOf?.GetValue(nav) is List<AgentBehaviorGroup> groups) || h == null) return false;
            foreach (AgentBehaviorGroup g in groups)
            {
                for (int i = g.Behaviors.Count - 1; i >= 0; i--)
                {
                    AgentBehavior b = g.Behaviors[i];
                    // Changing location goes through native passages (none here: the doors are ours), and it reads the
                    // character from the player's location -- for anyone elsewhere a NullReferenceException in the AI tick.
                    if (b is ChangeLocationBehavior) { b.IsActive = false; g.Behaviors.RemoveAt(i); continue; }
                    foreach (FieldInfo f in FieldsOf(b.GetType())) f.SetValue(b, h);
                }
            }
            return true;
        }

        /// <summary>A character with a place of his own (sp_blacksmith, sp_armorer, ...) that the index lacks (its prefab was
        /// left out, or it is indoors) keeps to his spot: native's walking would send him round the common places instead.</summary>
        public static void KeepToSpotIfPlaceless(AgentNavigator nav, MissionAgentHandler h, string tag)
        {
            if (nav == null || h == null || string.IsNullOrEmpty(tag) || GenericTags.Contains(tag) || h.HasUsablePointWithTag(tag)) return;
            if (!(GroupsOf?.GetValue(nav) is List<AgentBehaviorGroup> groups)) return;
            foreach (AgentBehaviorGroup g in groups)
            {
                for (int i = g.Behaviors.Count - 1; i >= 0; i--)
                {
                    if (!(g.Behaviors[i] is WalkingBehavior)) continue;
                    g.Behaviors[i].IsActive = false;
                    g.Behaviors.RemoveAt(i);
                }
            }
        }

        private static List<FieldInfo> FieldsOf(Type t)
        {
            if (HandlerFields.TryGetValue(t, out List<FieldInfo> l)) return l;
            l = new List<FieldInfo>();
            for (Type x = t; x != null && x != typeof(object); x = x.BaseType)
                l.AddRange(x.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Where(f => f.FieldType == typeof(MissionAgentHandler)));
            return HandlerFields[t] = l;
        }

        /// <summary>Native's placement at spawn (MissionAgentHandler.SimulateAgent): the navigator thinks a few seconds
        /// ahead, which sets the person straight onto the point he chose (at a stall, on a bench) instead of the whole
        /// cast setting off at once.</summary>
        public static void Simulate(Agent a, Vec3 home)
        {
            AgentNavigator nav = a?.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
            if (nav == null) return;
            int n = MBRandom.RandomInt(35, 50);
            for (int i = 0; i < n; i++)
            {
                nav.Tick(0.1f, true);
                if (a.IsUsingGameObject) a.CurrentlyUsedGameObject.SimulateTick(0.1f);
            }
            if (a.IsUsingGameObject || !home.IsValid) return;
            // Set on a point he cannot use, off the navmesh (a smith's platform the world's navmesh lacks: Sargot's barber,
            // weaponsmith and blacksmith, stuck there): back to his spot, and he keeps to it.
            var face = PathFaceRecord.NullFaceRecord;
            a.Mission.Scene.GetNavMeshFaceIndex(ref face, a.Position + new Vec3(0f, 0f, 0.3f), false);
            if (face.IsValid()) return;
            a.TeleportToPosition(home);
            StandStill(nav);
            SentBack++;
        }

        /// <summary>People native's placement set off the navmesh and sent back to their spots (all visits).</summary>
        public static int SentBack { get; private set; }

        /// <summary>He stays where he is: no walking, no target.</summary>
        public static void StandStill(AgentNavigator nav)
        {
            if (nav == null || !(GroupsOf?.GetValue(nav) is List<AgentBehaviorGroup> groups)) return;
            foreach (AgentBehaviorGroup g in groups)
            {
                for (int i = g.Behaviors.Count - 1; i >= 0; i--)
                {
                    if (!(g.Behaviors[i] is WalkingBehavior)) continue;
                    g.Behaviors[i].IsActive = false;
                    g.Behaviors.RemoveAt(i);
                }
            }
            nav.ClearTarget();
        }

        private readonly Dictionary<Agent, (Vec3 At, float Since)> _watch = new Dictionary<Agent, (Vec3, float)>();
        private readonly Dictionary<Agent, float> _offSince = new Dictionary<Agent, float>();
        private readonly Dictionary<Agent, float> _idleSince = new Dictionary<Agent, float>();

        /// <summary>A stroll (StrollBehavior) in the person's daily behaviours, for while walking has no point for him.</summary>
        public static void AddStroll(Agent a, Vec3 home)
        {
            DailyBehaviorGroup g = a?.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>();
            if (g == null) return;
            g.AddBehavior<StrollBehavior>().Home = home;
        }

        /// <summary>Sends a person on an errand: he walks to the place on the navmesh, stays a moment and goes back to his usual
        /// behaviours (within the seconds given). False when he has no daily group to hold it.</summary>
        public static bool Errand(Agent a, Vec3 to, float seconds)
        {
            DailyBehaviorGroup g = a?.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>();
            if (g == null || !g.IsActive) return false;
            ErrandBehavior e = g.AddBehavior<ErrandBehavior>();
            if (e == null) return false;
            e.Target = to;
            e.Until = a.Mission.CurrentTime + seconds;
            g.ForceThink(0f);
            return true;
        }

        /// <summary>Idle people sent strolling this visit.</summary>
        public int Strolls { get; private set; }

        /// <summary>Someone with a stroll who has stood 5 s with no target and no point (native's walking found no free place:
        /// it re-thinks only every 40-60 s) thinks again now -- the stroll wins while walking has nothing.</summary>
        private int _idleLogged;

        private void Idle(Agent a, AgentNavigator nav, float now)
        {
            DailyBehaviorGroup g = nav?.GetBehaviorGroup<DailyBehaviorGroup>();
            if (g == null || !g.IsActive || g.ScriptedBehavior != null || a.IsUsingGameObject || Alive.TownIdles.Holds(a) ||   // (town_idles: his idle runs its time first)
                g.GetBehavior<StrollBehavior>() == null || g.GetActiveBehavior() is StrollBehavior || a.MovementVelocity.LengthSquared > 0.04f)
            {
                _idleSince.Remove(a);
                return;
            }
            if (!_idleSince.TryGetValue(a, out float since)) { _idleSince[a] = now; return; }
            UsableMachine target = nav.TargetUsableMachine;
            // Heading for a point and standing still, not using it, for 10 s (the point taken, or a prop between): he gives it
            // up (WatchStuck only does so 2 m or more short of it) and thinks again.
            if (now - since < (target != null ? 10f : 5f)) return;
            _idleSince.Remove(a);
            if (target != null)
            {
                nav.GetBehavior<WalkingBehavior>()?.SetCustomWanderTarget(null);
                nav.ClearTarget();
                Rerouted++;
            }
            g.ForceThink(0f);
            bool stroll = g.GetActiveBehavior() is StrollBehavior;
            if (stroll) Strolls++;
            if (_idleLogged++ < 12)
                Log.Info($"people: idle {a.Name} at ({a.Position.x:F0},{a.Position.y:F0}) {(target != null ? "with a point (" + target.GameEntity.Name + ") he does not use" : "with no point")}: now {g.GetActiveBehavior()?.GetType().Name ?? "nothing"}");
        }

        /// <summary>Idle people who gave up a point they stood at without using this visit.</summary>
        public int Rerouted { get; private set; }

        /// <summary>People put back onto the navmesh this visit.</summary>
        public int PutBack { get; private set; }

        /// <summary>Someone not on a point who has stood off the navmesh for 5 s (set on a platform's point by native's
        /// placement, then done with it: Sargot's smiths and townsfolk, unable to walk off) goes to the nearest navmesh
        /// within 8 m, else back to his spot, and keeps to it.</summary>
        private void OffNavmesh(Agent a, Vec3 home, AgentNavigator nav, float now)
        {
            if (a.IsUsingGameObject) { _offSince.Remove(a); return; }
            var face = PathFaceRecord.NullFaceRecord;
            a.Mission.Scene.GetNavMeshFaceIndex(ref face, a.Position + new Vec3(0f, 0f, 0.3f), false);
            if (face.IsValid()) { _offSince.Remove(a); return; }
            if (!_offSince.TryGetValue(a, out float since)) { _offSince[a] = now; return; }
            if (now - since < 5f) return;
            _offSince.Remove(a);
            Vec3 to = Ambush.Hiding.OnNavmesh(a.Mission.Scene, a.Position.AsVec2, out Vec3 near) && Math.Abs(near.z - a.Position.z) < 3f ? near : home;
            if (!to.IsValid) return;
            if (PutBack < 12) Log.Info($"people: {a.Name} off the navmesh 5 s at ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F1}) -- put at ({to.x:F0},{to.y:F0},{to.z:F1})");
            a.TeleportToPosition(to);
            StandStill(nav);
            PutBack++;
        }

        /// <summary>People who gave up short of a point this visit.</summary>
        public int Unstuck { get; private set; }

        /// <summary>Once a second: someone heading for a point who has not moved half a metre in 8 s, more than 2 m short of
        /// it (a point the navmesh cannot reach, a prop in the way), gives it up -- a place of his own: he keeps to where he
        /// is; a common one: his walking picks another.</summary>
        public void WatchStuck(IEnumerable<(Agent Agent, Vec3 Home)> people, float now)
        {
            var seen = new HashSet<Agent>();
            CalradiaWorldEngine.Gameplay.Alive.FistFights fists = BattleSettings.FistFightsAiFight ? CalradiaWorldEngine.Gameplay.Alive.FistFights.Instance : null;
            foreach ((Agent a, Vec3 home) in people)
            {
                if (a == null || !a.IsActive()) continue;
                seen.Add(a);
                // fist_fights_ai_fight: a man in a fist fight is the fight's, not the crowd's. Batch 4 (vc10 20261127_164407): a townswoman up
                // from her bench for the brawl stood off the navmesh 5 s and was put at her spot 18 m off (the put-back's 8 m search reads the
                // terrain's height, the street under a room in its building, not the room's floor).
                if (fists != null && fists.InFight(a)) { _watch.Remove(a); _offSince.Remove(a); _idleSince.Remove(a); continue; }
                AgentNavigator nav = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
                OffNavmesh(a, home, nav, now);
                Idle(a, nav, now);
                UsableMachine t = nav?.TargetUsableMachine;
                if (t == null || a.IsUsingGameObject || (a.Position.AsVec2 - t.GameEntity.GlobalPosition.AsVec2).Length < 2f) { _watch.Remove(a); continue; }
                if (!_watch.TryGetValue(a, out var w) || (a.Position - w.At).Length > 0.5f) { _watch[a] = (a.Position, now); continue; }
                // (8 s: at 15 people stood pressed against market stalls long enough to be seen -- playtest 2026-10-21.)
                if (now - w.Since < 8f) continue;
                _watch.Remove(a);
                Unstuck++;
                string tag = nav.SpecialTargetTag;
                if (!string.IsNullOrEmpty(tag) && !GenericTags.Contains(tag)) StandStill(nav);
                else
                {
                    nav.GetBehavior<WalkingBehavior>()?.SetCustomWanderTarget(null);
                    nav.ClearTarget();
                }
            }
            foreach (Agent a in _watch.Keys.Where(x => !seen.Contains(x)).ToList()) _watch.Remove(a);
            foreach (Agent a in _offSince.Keys.Where(x => !seen.Contains(x)).ToList()) _offSince.Remove(a);
            foreach (Agent a in _idleSince.Keys.Where(x => !seen.Contains(x)).ToList()) _idleSince.Remove(a);
        }

        /// <summary>No more native behaviour for this agent (he walks off through a door, or a scene takes him over).</summary>
        public static void Silence(Agent a)
        {
            AgentNavigator nav = a?.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
            if (nav == null) return;
            if (a.IsUsingGameObject) a.StopUsingGameObject(false);
            nav.ClearTarget();
            if (GroupsOf?.GetValue(nav) is List<AgentBehaviorGroup> groups)
            {
                foreach (AgentBehaviorGroup g in groups) g.DisableAllBehaviors();
                groups.Clear();
            }
        }

        // ------------------------------------------------------------------ which prefabs are usable

        private static HashSet<string> ReadUsablePrefabs()
        {
            var set = new HashSet<string>();
            string modules = Path.GetDirectoryName(ModulePaths.Own.TrimEnd('\\', '/'));
            int files = 0;
            foreach (string m in new[] { "Native", "SandBoxCore", "SandBox", "NavalDLC" })
            {
                string dir = Path.Combine(modules, m, "Prefabs");
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.EnumerateFiles(dir, "*.xml", SearchOption.AllDirectories))
                {
                    try { Scan(f, set); files++; }
                    catch (Exception e) { Log.Info($"people: prefab file {Path.GetFileName(f)} unreadable: {e.Message}"); }
                }
            }
            Log.Info($"people: {set.Count} usable prefabs in {files} prefab files");
            return set;
        }

        /// <summary>The top-level prefabs of a file whose tree has a usable script and no script outside AllowedScripts.</summary>
        private static void Scan(string file, HashSet<string> set)
        {
            var settings = new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore };
            using (XmlReader r = XmlReader.Create(file, settings))
            {
                string top = null;
                int topDepth = -1;
                bool usable = false, other = false;
                while (r.Read())
                {
                    if (r.NodeType == XmlNodeType.Element)
                    {
                        if (r.Name == "game_entity" && top == null)
                        {
                            if (r.IsEmptyElement) continue;
                            top = r.GetAttribute("name") ?? "";
                            topDepth = r.Depth;
                            usable = other = false;
                        }
                        else if (top != null && r.Name == "script")
                        {
                            string n = r.GetAttribute("name");
                            if (Array.IndexOf(UsableScripts, n) >= 0) usable = true;
                            if (Array.IndexOf(AllowedScripts, n) < 0) other = true;
                        }
                    }
                    else if (r.NodeType == XmlNodeType.EndElement && top != null && r.Name == "game_entity" && r.Depth == topDepth)
                    {
                        if (usable && !other && top.Length > 0) set.Add(top);
                        top = null;
                    }
                }
            }
        }
    }
}
