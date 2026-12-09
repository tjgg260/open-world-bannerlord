using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// Settlement interiors as "pockets" of the open world. When the player comes within <see cref="NearRadius"/> of a
    /// town's or castle's doors, its tavern, lord's hall and dungeon -- the native interior scenes, cut and packed by
    /// tools/world/stream_interiors.py -- are unpacked and copied into the world piece by piece, within what is left of
    /// the per-frame streaming budget (NativeSettlementLoader.ReadAndCopy: the same read / copy / deferred-body code as
    /// the settlements). Each sits high above the settlement's own centre (<see cref="PocketHeight"/> + 200 m per
    /// location), hidden while the player is outside: the campaign party, terrain and settlement streaming all follow
    /// the player's x, y, so being "inside" changes none of them. Each interior scene's navmesh is imported once, kept,
    /// and moved to whichever pocket uses it (faces attached to an entity follow its frame, as the DLC's ship decks do).
    /// The *_dungeon_stealth floors are scene terrain, rebuilt as mesh tiles (<see cref="InteriorFloor"/>).
    ///
    /// Enter moves the player to the interior's sp_player and shows it; Exit (the API, Ctrl+E, or walking into the
    /// interior's exit door) puts them back outside the door they came in by. Everything else goes through
    /// <see cref="Interiors"/>.
    /// </summary>
    public class InteriorLoader : MissionBehavior
    {
        public const float NearRadius = 350f, FarRadius = 600f, PocketHeight = 400f, PocketStep = 200f;
        /// <summary>Pocket order (and height: PocketHeight + PocketStep * index). The first CoreCount load with the
        /// settlement; the others -- the arena and the War Sails port are big outdoor scenes, houses are rarely visited
        /// -- once the player comes within SecondaryRadius of their door (or asks to enter).</summary>
        private static readonly string[] Order = { "tavern", "lordshall", "prison", "arena", "house_1", "house_2", "house_3", "port" };
        private const int CoreCount = 3;
        internal static int OrderOf(string location) => Array.IndexOf(Order, location);
        internal static bool IsCore(string location) => OrderOf(location) >= 0 && OrderOf(location) < CoreCount;
        public const float SecondaryRadius = 60f;
        private const int RemovePerFrame = 3;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        internal sealed class Pocket
        {
            public InteriorLocation Location;
            public InteriorScene Scene;
            public MatrixFrame Frame;
            public readonly List<GameEntity> Pieces = new List<GameEntity>();
            public int Next;
            public InteriorFloor Floor;
            public bool FloorRead;
            public int Warmed;                 // pieces whose meshes and shaders are preloaded
            public bool Shown;
            public bool InBuilding;            // interiors_in_buildings: inside its own building, shown while the town is loaded
            public InBuildings.Ring Ring;      // an arena in its town's own ring: working pieces only, moved in (InBuildings.Ring)
            public int RingKept, RingDropped;
            public readonly List<GameEntity> RingHidden = new List<GameEntity>();   // (their physics off again once the bodies are in)
            public bool CastsShadow = true;    // false while shown for a doorway with the player outside (interiors_no_outside_shadow)
            public bool Ready;
            public bool Wanted;                // loading (core locations at once, the others near their door)
            public int Lights;                 // light-bearing entities once ready (the scene's torches and candles)
            public double LoadMs, WorstPieceMs;
            public long StartedAt;
            public long ReadyAfterMs;
        }

        private sealed class SceneState
        {
            public System.Threading.Tasks.Task Unpack, Delete;
            public bool Unpacked;
            public GameEntity Nav;
            public int NavId = -1;
            public float NavLift;          // combined prefab: its faces sit this far below the frame they're attached at
            public int Users;
            public int ParkSlot = -1;      // its own parking place while no pocket shows it (ParkFrame)
            /// <summary>interiors_piece_merge: the merged pieces its unpack wrote (null: the scene's pieces as built).</summary>
            public List<(string Scene, string Group, Vec2 At)> Merged;
            public List<(string Scene, string Group, Vec2 At)> PiecesOf(InteriorScene scene) => Merged ?? scene.Pieces;
        }

        private Vec2 _parkBase = Vec2.Invalid;
        private int _nextParkSlot;
        private const float ParkSpacing = 300f;

        /// <summary>Where a scene's navmesh waits while no pocket shows it: a slot of its own, ParkSpacing apart on an 8-wide
        /// grid around the point of the map farthest from any settlement. Not the identity: all of them there filled grid
        /// cell (0,0) at the map's corner with 26,360 faces, and lookups from off-grid positions land in that cell -- the
        /// defenders' 11.5 s siege set-up (integration landing run, 2026-10-21). One scene a slot keeps every cell near
        /// a few hundred faces wherever a lookup lands.</summary>
        private MatrixFrame ParkFrame(SceneState st)
        {
            if (st.ParkSlot < 0) st.ParkSlot = _nextParkSlot++;
            if (!_parkBase.IsValid) _parkBase = FarFromSettlements();
            var f = MatrixFrame.Identity;
            f.origin = new Vec3(_parkBase.x + (st.ParkSlot % 8 - 3.5f) * ParkSpacing, _parkBase.y + (st.ParkSlot / 8 - 3.5f) * ParkSpacing, 0f);
            return f;
        }

        /// <summary>The point of a 500 m grid over the settlements' extent (its outer tenth left out: no map edge) farthest
        /// from every settlement (native_settlements_&lt;world&gt;.tsv: id, kind, x, y).</summary>
        private Vec2 FarFromSettlements()
        {
            var centres = new List<Vec2>();
            try
            {
                string path = System.IO.Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                foreach (string line in System.IO.File.ReadLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 4 && f[1] != "tile" && float.TryParse(f[2], System.Globalization.NumberStyles.Float, inv, out float x) &&
                        float.TryParse(f[3], System.Globalization.NumberStyles.Float, inv, out float y)) centres.Add(new Vec2(x, y));
                }
            }
            catch (Exception e) { Log.Info($"interiors: settlements for the navmesh park unreadable: {e.Message}"); }
            if (centres.Count == 0) return new Vec2(5000f, 5000f);
            float x0 = centres.Min(c => c.x), x1 = centres.Max(c => c.x), y0 = centres.Min(c => c.y), y1 = centres.Max(c => c.y);
            float mx = (x1 - x0) * 0.1f, my = (y1 - y0) * 0.1f;
            Vec2 best = new Vec2((x0 + x1) / 2f, (y0 + y1) / 2f);
            float bestD = -1f;
            for (float x = x0 + mx; x <= x1 - mx; x += 500f)
                for (float y = y0 + my; y <= y1 - my; y += 500f)
                {
                    var p = new Vec2(x, y);
                    float d = centres.Min(c => (c - p).LengthSquared);
                    if (d > bestD) { bestD = d; best = p; }
                }
            Log.Info($"interiors: navmesh park at ({best.x:F0},{best.y:F0}), {Math.Sqrt(bestD):F0} m from the nearest settlement");
            return best;
        }

        private InteriorCatalog _catalog;
        /// <summary>The world's interiors catalogue (inn_rooms borrows a culture's tavern atmosphere from it).</summary>
        internal InteriorCatalog Catalog => _catalog;
        private NativeSettlementLoader _settlements;
        private readonly Dictionary<string, SceneState> _scenes = new Dictionary<string, SceneState>();
        private string _current;                                    // settlement whose interiors are (being) loaded
        private readonly List<Pocket> _pockets = new List<Pocket>();
        private readonly List<GameEntity> _removing = new List<GameEntity>();
        private System.Threading.Tasks.Task _cleanup;
        private string _obj, _module, _world;
        private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();
        private bool _failed;
        private readonly Dictionary<string, int> _combinedStart = new Dictionary<string, int>();

        // Inside: the pocket the player is in, and where they came in.
        private Pocket _inside;
        private Vec3 _returnAt;
        private Vec2 _returnFacing;
        private bool _exitArmed;
        private (string Settlement, string Location)? _pendingEnter;
        private float _pendingSince;
        private string _hintDoor;

        /// <summary>Stats for tests and logs.</summary>
        public int PiecesLoaded { get; private set; }
        public double WorstPieceMs { get; private set; }
        public double LastEnterMs { get; private set; }
        public double LastExitMs { get; private set; }
        public string CurrentSettlement => _current;

        public override void AfterStart()
        {
            _world = Mission.SceneName;
            _catalog = InteriorCatalog.Load(WorldData.Root, _world);
            _settlements = Mission.GetMissionBehavior<NativeSettlementLoader>();
            _obj = Path.Combine(ModulePaths.Own, "SceneObj");
            _module = Path.GetFileName(ModulePaths.Own.TrimEnd('\\', '/'));
            if (_catalog == null)
            {
                Log.Info($"interiors: no native_interiors_{_world}.tsv -- interiors off");
                return;
            }
            string prefix = _world + "_" + _catalog.Set + "__";
            Directory.CreateDirectory(_obj);
            // Piece folders left by an earlier run (a crash) go first; every unpack waits for this.
            _cleanup = System.Threading.Tasks.Task.Run(() => NativeSettlementLoader.DeleteFolders(
                Directory.GetDirectories(_obj, prefix + "*").Where(d => !d.EndsWith("__prewarm")).ToList()));
            Log.Info($"interiors: set {_catalog.Set}, {_catalog.Scenes.Count} interior scenes, {_catalog.Locations.Count} settlements with interiors " +
                     $"({_catalog.Locations.Values.Sum(l => l.Count)} locations); loaded within {NearRadius:F0} m of a settlement's doors");
            Interiors.Loader = this;
            ImportCombined();
            if (File.Exists(Path.Combine(ModulePaths.Own, "stream_options.txt")) &&
                File.ReadAllText(Path.Combine(ModulePaths.Own, "stream_options.txt")).Contains("interiorprewarm")) Prewarm();
        }

        protected override void OnEndMission()
        {
            if (Interiors.Loader == this) Interiors.Loader = null;
            InteriorLighting.Reset();
        }

        public override void OnRemoveBehavior()
        {
            if (Interiors.Loader == this) Interiors.Loader = null;
            InteriorLighting.Reset();
            base.OnRemoveBehavior();
        }

        public override void OnMissionTick(float dt)
        {
            if (_catalog == null || _failed) return;
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e)
            {
                // Off for the session (WorldHealth's failure policy; before, it logged the same failure every frame).
                _failed = true;
                Gameplay.World.WorldHealth.Fail(nameof(InteriorLoader), e);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private string _near;
        private float _nearFor;
        private Vec2 _nearFrom;

        private void Tick(float dt)
        {
            _clock.Restart();
            Agent me = Mission.MainAgent;
            if (me == null) return;
            DebugKeys(me);
            if (_stepOut != null && Mission.CurrentTime >= _stepOutAt)
            {
                if (_inside == _stepOut) Exit(_stepOutRaise, true);   // the move, in the black
                _stepOut = null;
            }
            if (_stepIn != null && Mission.CurrentTime >= _stepAt)
            {
                if (me.IsActive() && !me.HasMount && _stepIn.Ready) DoEnter(me, _stepIn);
                else _stepIn = null;
            }
            if (_inside != null && PortalDoors.Current?.Active?.Pocket != _inside) WatchExit(me);
            // The settlement whose doors are nearest (within NearRadius) gets its interiors; beyond FarRadius they go.
            Vec3 p = _inside != null ? _returnAt : me.Position;
            // The nearest settlement's doors, searched over every interior of the map (~0.15 ms): again once the player
            // has moved 10 m or after half a second.
            _nearFor -= dt;
            if (_nearFor <= 0f || (p.AsVec2 - _nearFrom).Length > 10f)
            {
                _nearFor = 0.5f;
                _nearFrom = p.AsVec2;
                _near = null;
                float best = NearRadius;
                foreach (KeyValuePair<string, Dictionary<string, InteriorLocation>> kv in _catalog.Locations)
                {
                    foreach (InteriorLocation l in kv.Value.Values)
                    {
                        if (!l.HasDoor) continue;
                        float d = (l.Door.AsVec2 - p.AsVec2).Length;
                        if (d < best) { best = d; _near = kv.Key; }
                    }
                }
            }
            string near = _near;
            if (_current != null && near != _current && _inside == null && FarFrom(_current, p))
            {
                Unload();
            }
            if (_current == null && near != null && !HoldUnloaded) Begin(near);
            if (_current != null) WantNear(p);
            RemoveStep();
            if (_pendingEnter.HasValue) PendingEnter(me, dt);
            LoadStep();
            Gameplay.World.FrameGovernor.Spent(Gameplay.World.FrameGovernor.Slice.Interiors, _clock.Elapsed.TotalMilliseconds);
        }

        private bool FarFrom(string settlement, Vec3 p) =>
            !_catalog.Locations.TryGetValue(settlement, out var locs) || locs.Values.All(l => !l.HasDoor || (l.Door.AsVec2 - p.AsVec2).Length > FarRadius);

        /// <summary>The wall level a settlement's interiors are chosen by (Town.GetWallLevel, as native), 3 without a campaign.</summary>
        private static int WallLevel(string settlement)
        {
            try
            {
                return TaleWorlds.CampaignSystem.Settlements.Settlement.Find(settlement)?.Town?.GetWallLevel() ?? 3;
            }
            catch
            {
                return 3;
            }
        }

        /// <summary>Tests (the doorway stills sweep): the interior scene this location loads.</summary>
        internal string SceneOf(InteriorLocation l) => SceneFor(l);

        /// <summary>The scene the campaign itself would open for this location (LocationComplex), else the manifest's.</summary>
        private string SceneFor(InteriorLocation l)
        {
            int level = WallLevel(l.Settlement);
            string name = null;
            try
            {
                name = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(l.Settlement)?.LocationComplex?.GetLocationWithId(l.Location)?.GetSceneName(level);
            }
            catch
            {
            }
            name = string.IsNullOrEmpty(name) ? InteriorCatalog.SceneAt(l, level) : name.Replace(' ', '_');
            return _catalog.Scenes.ContainsKey(name) ? name : InteriorCatalog.SceneAt(l, level);
        }

        private void Begin(string settlement)
        {
            _current = settlement;
            Vec2 centre = _settlements?.Centre(settlement) ?? Vec2.Invalid;
            var locs = _catalog.Locations[settlement];
            if (!centre.IsValid) centre = locs.Values.First(l => l.HasDoor).Door.AsVec2;
            float ground = Mission.Scene.GetTerrainHeight(centre, true);
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            int k = 0;
            foreach (string id in Order)
            {
                if (!locs.TryGetValue(id, out InteriorLocation l)) { k++; continue; }
                bool placed = InBuildings.TryFrame(settlement, id, out MatrixFrame inBuilding);   // interiors_in_buildings
                if (!placed && Interiors.IsClosedRoom(id)) { k++; continue; }   // interiors_closed: no pocket, the door stays shut
                string sceneName = (placed ? InBuildings.SceneOf(settlement, id) : null) ?? SceneFor(l);   // (the scene its building fits)
                if (!_catalog.Scenes.TryGetValue(sceneName, out InteriorScene scene)) { k++; continue; }
                var frame = MatrixFrame.Identity;
                frame.origin = new Vec3(centre.x, centre.y, ground + PocketHeight + PocketStep * k);
                if (placed) frame = inBuilding;   // inside its own building (InBuildings), not above the town
                var pk = new Pocket { Location = l, Scene = scene, Frame = frame, StartedAt = now, InBuilding = placed,
                                      Ring = placed ? InBuildings.RingOf(settlement, id) : null };
                _pockets.Add(pk);
                // (interiors_prison_on_demand: the prison -- 252 pieces at Epicrotea, the biggest room and the least entered --
                // loads like the secondary rooms, near its door, not with the town.)
                bool core = placed || (k++ < CoreCount && !(id == "prison" && BattleSettings.InteriorsPrisonOnDemand));
                if (placed) k++;
                if (core) Want(pk);
            }
            Log.Info($"interiors: {settlement} -- loading {string.Join(", ", _pockets.Where(x => x.Wanted).Select(x => $"{x.Location.Location} {x.Scene.Name} ({x.Scene.Pieces.Count} pieces)"))} " +
                     $"above ({centre.x:F0},{centre.y:F0}), {_pockets.Count(x => !x.Wanted)} more near their doors; private {NativeSettlementLoader.PrivateMb()} MB");
        }

        /// <summary>A ring arena's piece (InBuildings.Ring): its working entities -- the arena sets (each set's items moved one by
        /// one), spawn points, cameras -- moved in to the town's floor (InBuildings.Relay) and set on its ground; everything else
        /// (the scene's own stands, walls, crowd stand-ins, houses, floor dressing, torches, its exit passage) hidden, its
        /// physics off and its usables disabled. Hidden, not removed: the piece's deferred bodies are kept per root.</summary>
        private void RingPiece(Pocket pk, GameEntity root)
        {
            foreach (GameEntity e in root.GetChildren().ToList())
            {
                string name = e.Name ?? "";
                bool set = e.HasTag("arena_set");
                bool spot = name.StartsWith("sp_") || name.StartsWith("camera_") || e.Tags.Any(t => t.StartsWith("sp_"));
                if (set)
                {
                    foreach (GameEntity item in e.GetChildren().ToList()) RingMove(pk, item);
                    pk.RingKept++;
                }
                else if (spot && !e.HasTag("npc_wait"))
                {
                    RingMove(pk, e);
                    pk.RingKept++;
                }
                else
                {
                    e.SetVisibilityExcludeParents(false);
                    try { e.SetPhysicsState(false, true); } catch (Exception) { }
                    DisableUsables(e);
                    pk.RingHidden.Add(e);
                    pk.RingDropped++;
                }
            }
        }

        public static int StandInsHidden;

        /// <summary>arena_hide_standins (the NPC audit's item 34): a pocket arena's crowd stand-ins (the scene's 'audience' meshes, which
        /// native dresses as agents and we don't) hidden, as a ring arena's are: empty stands read better than rows of white figures.</summary>
        private static int HideStandIns(GameEntity e)
        {
            int n = 0;
            foreach (GameEntity c in e.GetChildren().ToList())
            {
                if (c.HasTag("audience") || (c.Name ?? "").StartsWith("crowd_"))
                {
                    c.SetVisibilityExcludeParents(false);
                    try { c.SetPhysicsState(false, true); } catch (Exception) { }
                    n++;
                }
                else n += HideStandIns(c);
            }
            return n;
        }

        private void RingMove(Pocket pk, GameEntity e)
        {
            MatrixFrame g = e.GetGlobalFrame();
            Vec3 local = pk.Frame.TransformToLocal(g.origin);
            Vec3 w = pk.Frame.TransformToParent(InBuildings.Relay(pk.Ring, local));
            float ground = Mission.Scene.GetTerrainHeight(w.AsVec2, true);
            if (ground > -1e5f) w.z = ground;   // (the town's ring floor, not the arena scene's)
            g.origin = w;
            e.SetGlobalFrame(g);
        }

        private static void DisableUsables(GameEntity e)
        {
            foreach (UsableMissionObject u in e.GetScriptComponents<UsableMissionObject>()) { try { u.SetDisabled(); } catch (Exception) { } }
            foreach (GameEntity c in e.GetChildren()) DisableUsables(c);
        }

        /// <summary>The ring arena of a settlement the player stands in (inside its floor radius), once loaded: the arena code's
        /// "in the arena" for a town whose arena is its own ring.</summary>
        internal Pocket RingArenaAt(string settlement, Vec3 at)
        {
            foreach (Pocket pk in _pockets)
            {
                if (pk.Ring == null || !pk.Ready || pk.Location.Settlement != settlement) continue;
                Vec3 c = pk.Frame.TransformToParent(new Vec3(pk.Ring.Centre.x, pk.Ring.Centre.y, 0f));
                if ((at.AsVec2 - c.AsVec2).Length <= pk.Ring.RMax + 2f) return pk;
            }
            return null;
        }

        /// <summary>Starts loading a pocket (its scene unpacks once, however many pockets use it).</summary>
        private void Want(Pocket pk)
        {
            if (pk.Wanted) return;
            pk.Wanted = true;
            pk.StartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            SceneState st = State(pk.Scene.Name);
            st.Users++;
            if (!st.Unpacked && st.Unpack == null) StartUnpack(pk.Scene, st, pk.Ring != null);
        }

        /// <summary>The secondary locations (arena, houses, port) load once the player is near their door.</summary>
        private void WantNear(Vec3 p)
        {
            foreach (Pocket pk in _pockets)
            {
                if (pk.Wanted || !pk.Location.HasDoor || (pk.Location.Door.AsVec2 - p.AsVec2).Length > SecondaryRadius) continue;
                Want(pk);
                Log.Info($"interiors: {pk.Location.Settlement} {pk.Location.Location} ({pk.Scene.Name}, {pk.Scene.Pieces.Count} pieces) -- loading, the player is near its door");
            }
        }

        private SceneState State(string scene)
        {
            if (!_scenes.TryGetValue(scene, out SceneState st)) _scenes[scene] = st = new SceneState();
            return st;
        }

        private void StartUnpack(InteriorScene scene, SceneState st, bool ring)
        {
            System.Threading.Tasks.Task before = st.Delete ?? _cleanup ?? System.Threading.Tasks.Task.CompletedTask;
            string pack = Path.Combine(_catalog.PackDir, scene.Name + ".pack"), obj = _obj, name = scene.Name;
            // interiors_piece_merge: k pieces a read (a ring arena's pieces stay as built: RingPiece sorts each one's entities).
            int merge = ring ? 1 : BattleSettings.InteriorsPieceMerge;
            List<(string Scene, string Group, Vec2 At)> manifest = merge > 1 && scene.Pieces.Count > merge ? scene.Pieces.ToList() : null;
            st.Unpack = before.ContinueWith(_ =>
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                // (set here, after the scene's last delete has run: that delete reads the merged folders it must remove)
                st.Merged = null;
                if (manifest != null)
                {
                    st.Merged = NativeSettlementLoader.UnpackMerged(pack, obj, manifest, merge, out int written);
                    Log.Info($"interiors: {name}: {manifest.Count} pieces merged into {written} in {w.ElapsedMilliseconds} ms (interiors_piece_merge {merge})");
                    return;
                }
                int n = NativeSettlementLoader.UnpackTo(pack, obj);
                Log.Info($"interiors: {name}: {n} pieces unpacked in {w.ElapsedMilliseconds} ms");
            }, System.Threading.Tasks.TaskScheduler.Default);
        }

        /// <summary>Copies interior pieces while this frame's streaming budget lasts (what the settlements left of it;
        /// at least one piece a frame while the player waits at a door).</summary>
        private void LoadStep()
        {
            bool waiting = _pendingEnter.HasValue;
            // The frame governor's interiors slice (last in its order); without the governor, what the settlements left of
            // the fixed stream budget. A player waiting at a door gets 12 ms regardless.
            double budget = Gameplay.World.FrameGovernor.On ? Gameplay.World.FrameGovernor.Grant(Gameplay.World.FrameGovernor.Slice.Interiors)
                : NativeSettlementLoader.BudgetMs - (_settlements?.StreamSpentMs ?? 0);
            if (_pockets.Any(pk => !pk.Ready && pk.Wanted)) Gameplay.World.FrameGovernor.Want(Gameplay.World.FrameGovernor.Slice.Interiors, NativeSettlementLoader.BudgetMs);
            if (waiting) budget = Math.Max(budget, 12.0);
            if (budget <= 0.3)
            {
                // Nothing left of the frame: under the governor a piece still goes in after a few refused frames.
                if (!Gameplay.World.FrameGovernor.On || !_pockets.Any(pk => !pk.Ready && pk.Wanted)
                    || !Gameplay.World.FrameGovernor.MayStart(Gameplay.World.FrameGovernor.Slice.Interiors, 3.0)) return;
                budget = 0.31;   // one piece
            }
            // (interiors_nearest_first: the room whose door is nearest goes first, so the one the player walks to is ready.)
            Vec2 here = Mission.MainAgent?.Position.AsVec2 ?? Vec2.Invalid;
            IEnumerable<Pocket> order = BattleSettings.InteriorsNearestFirst && here.IsValid
                ? _pockets.Where(x => !x.Ready && x.Wanted).OrderBy(x => x.Location.HasDoor ? (x.Location.Door.AsVec2 - here).LengthSquared : float.MaxValue).ToList()
                : (IEnumerable<Pocket>)_pockets;
            foreach (Pocket pk in order)
            {
                if (pk.Ready || !pk.Wanted) continue;
                // Ordered: the pocket the player waits for first.
                if (waiting && (pk.Location.Settlement != _pendingEnter.Value.Settlement || pk.Location.Location != _pendingEnter.Value.Location) &&
                    _pockets.Any(o => !o.Ready && o.Location.Settlement == _pendingEnter.Value.Settlement && o.Location.Location == _pendingEnter.Value.Location)) continue;
                SceneState st = State(pk.Scene.Name);
                if (!st.Unpacked)
                {
                    if (st.Unpack == null || !st.Unpack.IsCompleted) continue;
                    if (st.Unpack.IsFaulted)
                    {
                        Log.Info($"interiors: {pk.Scene.Name}: unpack failed: {st.Unpack.Exception?.GetBaseException().Message}");
                        st.Unpack = null;
                        continue;
                    }
                    st.Unpacked = true;
                }
                if (pk.Ring == null && pk.Scene.NavPrefab != null && st.NavId < 0) { ImportNav(pk, st); if (_clock.Elapsed.TotalMilliseconds >= budget) return; }
                // (Its navmesh stays parked until the pocket is shown: PlaceNav.)
                if (st.Nav != null && !pk.Shown) PlaceNav(pk, false);
                List<(string Scene, string Group, Vec2 At)> pieces = st.PiecesOf(pk.Scene);
                while (pk.Next < pieces.Count)
                {
                    (string scene, string group, Vec2 _) = pieces[pk.Next++];
                    var w = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        // Indoors, as in the native mission: the LightCycle torches and candles keep their fire by day.
                        GameEntity copy = _settlements.ReadAndCopy(scene, group, _module, pk.Frame, w, pk.Scene.IsIndoor);
                        if (copy != null && pk.Ring != null) RingPiece(pk, copy);   // (its working entities only, moved in)
                        else if (copy != null && BattleSettings.ArenaHideStandins && pk.Location.Location == "arena") StandInsHidden += HideStandIns(copy);
                        if (copy != null)
                        {
                            copy.SetVisibilityExcludeParents(pk.Shown);
                            pk.Pieces.Add(copy);
                            if (!pk.CastsShadow) { pk.CastsShadow = true; CastShadows(pk, false); }   // a late piece joins the pocket's state
                            PiecesLoaded++;
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Info($"interiors: piece {scene} failed: {e.GetType().Name}: {e.Message}");
                    }
                    double ms = w.Elapsed.TotalMilliseconds;
                    pk.LoadMs += ms;
                    pk.WorstPieceMs = Math.Max(pk.WorstPieceMs, ms);
                    WorstPieceMs = Math.Max(WorstPieceMs, ms);
                    if (ms > 30) Log.Info($"interiors: slow piece {scene} {ms:F0} ms");
                    if (_clock.Elapsed.TotalMilliseconds >= budget) return;
                }
                if (pk.Scene.HasFloor && pk.Ring == null)   // (a ring arena stands on the town's own ground)
                {
                    if (!pk.FloorRead)
                    {
                        pk.FloorRead = true;
                        try { pk.Floor = InteriorFloor.Read(Path.Combine(_catalog.PackDir, pk.Scene.Name + ".floor")); }
                        catch (Exception e) { Log.Info($"interiors: {pk.Scene.Name} floor unreadable: {e.Message}"); }
                    }
                    while (pk.Floor != null && !pk.Floor.Done)
                    {
                        var w = System.Diagnostics.Stopwatch.StartNew();
                        if (pk.Floor.Step(Mission.Scene, pk.Frame)) pk.Floor.Tiles[pk.Floor.Tiles.Count - 1].SetVisibilityExcludeParents(pk.Shown);
                        pk.LoadMs += w.Elapsed.TotalMilliseconds;
                        if (_clock.Elapsed.TotalMilliseconds >= budget) return;
                    }
                }
                // Hidden entities are never drawn, so their meshes, textures and shaders would load the first time the
                // player sees them -- on entering. Preload them now, a piece at a time.
                while (pk.Warmed < pk.Pieces.Count)
                {
                    var w = System.Diagnostics.Stopwatch.StartNew();
                    Warm(pk.Pieces[pk.Warmed++]);
                    pk.LoadMs += w.Elapsed.TotalMilliseconds;
                    if (_clock.Elapsed.TotalMilliseconds >= budget) return;
                }
                // Ready once every piece's bodies are in (deferred ones are made by the settlement loader's budget).
                if (pk.Pieces.Any(_settlements.BodiesPending)) return;
                pk.Ready = true;
                // A ring arena's hidden stands and walls: the deferred bodies (NativeSettlementLoader's SetPhysicsState(true, true)
                // on the whole copy) put their physics back on -- off again, or the scene's own stands stand invisible in the ring.
                foreach (GameEntity e in pk.RingHidden) { try { e.SetPhysicsState(false, true); } catch (Exception) { } }
                if (pk.InBuilding) Show(pk, true);   // inside its building's walls: there, with its cast, before anyone walks in
                pk.ReadyAfterMs = (System.Diagnostics.Stopwatch.GetTimestamp() - pk.StartedAt) * 1000 / System.Diagnostics.Stopwatch.Frequency;
                pk.Lights = CountLights(pk.Pieces);
                Log.Info($"interiors: {pk.Location.Settlement} {pk.Location.Location} ({pk.Scene.Name}) ready -- {pk.Pieces.Count} pieces, {pk.Lights} lights" +
                         $"{(pk.Floor != null ? $", {pk.Floor.Tiles.Count} floor tiles" : "")}" +
                         $"{(pk.Ring != null ? $", in its town's ring: {pk.RingKept} working entities moved in (ratio {pk.Ring.Ratio:F2}, floor {pk.Ring.RMax:F0} m), {pk.RingDropped} hidden" : "")}" +
                         $", {pk.LoadMs:F0} ms of loading over {pk.ReadyAfterMs} ms, " +
                         $"worst piece {pk.WorstPieceMs:F0} ms; private {NativeSettlementLoader.PrivateMb()} MB");
                if (_pockets.All(x => x.Ready || !x.Wanted))
                {
                    _settlements.ReleaseScratch();
                }
                return;
            }
        }

        /// <summary>The navmesh entity's frame for a pocket: a combined prefab's faces were written NavLift metres low.</summary>
        private static MatrixFrame NavFrame(Pocket pk, SceneState st)
        {
            MatrixFrame f = pk.Frame;
            f.origin.z += st.NavLift;
            return f;
        }

        /// <summary>Every interior navmesh at once, as the mission starts (combined prefabs, stream_interiors.py): an
        /// import costs ~1 s on the whole-map navmesh whatever the prefab's size, and attaching one scene's faces to
        /// its entity ~50 ms (a pass over every face), so neither may happen in play. Each scene's entity is parked at
        /// the identity (its faces stay where they were imported, deep below the world) until a pocket moves it --
        /// SetGlobalFrame + UpdateAttachedNavigationMeshFaces, which costs next to nothing.</summary>
        private void ImportCombined()
        {
            foreach (string prefab in _catalog.Scenes.Values.Select(s => s.CombinedPrefab).Where(p => p != null).Distinct())
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                int idStart = Mission.GetNextDynamicNavMeshIdStart();
                Mission.Scene.ImportNavigationMeshPrefab(prefab, idStart);
                _combinedStart[prefab] = idStart;
                long tImport = w.ElapsedMilliseconds;
                int n = 0;
                foreach (InteriorScene scene in _catalog.Scenes.Values.Where(s => s.CombinedPrefab == prefab))
                {
                    SceneState st = State(scene.Name);
                    int id = idStart + scene.CombinedId;
                    GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
                    // (Attached at the identity, where the faces were imported -- as always -- then moved to its slot.)
                    e.SetGlobalFrame(MatrixFrame.Identity);
                    e.AttachNavigationMeshFaces(id, isConnected: false);
                    e.SetUpdateValidtyOnFrameChangedOfFacesWithId(id, true);
                    e.UpdateAttachedNavigationMeshFaces();
                    MatrixFrame park = ParkFrame(st);
                    e.SetGlobalFrame(park);
                    e.UpdateAttachedNavigationMeshFaces();
                    st.Nav = e;
                    st.NavId = id;
                    st.NavLift = scene.CombinedDz;
                    n++;
                }
                Log.Info($"interiors: navmesh {prefab} imported at id {idStart} in {tImport} ms, {n} interiors attached in {w.ElapsedMilliseconds - tImport} ms; " +
                         $"scene faces now {Mission.Scene.GetNavMeshFaceCount()}");
            }
        }

        private static int CountLights(List<GameEntity> roots)
        {
            int n = 0;
            var tree = new List<GameEntity>();
            foreach (GameEntity root in roots)
            {
                tree.Clear();
                root.GetChildrenRecursive(ref tree);
                tree.Add(root);
                foreach (GameEntity e in tree) if (e.GetLight() != null) n++;
            }
            return n;
        }

        private static void Warm(GameEntity root)
        {
            var tree = new List<GameEntity>();
            root.GetChildrenRecursive(ref tree);
            tree.Add(root);
            foreach (GameEntity e in tree)
            {
                for (int i = 0; i < e.MultiMeshComponentCount; i++)
                {
                    MetaMesh m = e.GetMetaMesh(i);
                    if (m == null) continue;
                    m.PreloadForRendering();
                    m.PreloadShaders(false, false);
                }
            }
        }

        private void ImportNav(Pocket pk, SceneState st)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            int id;
            double tImport = 0;
            if (pk.Scene.CombinedPrefab != null && _combinedStart.TryGetValue(pk.Scene.CombinedPrefab, out int start))
            {
                id = start + pk.Scene.CombinedId;
                st.NavLift = pk.Scene.CombinedDz;
            }
            else
            {
                int idStart = Mission.GetNextDynamicNavMeshIdStart();
                Mission.Scene.ImportNavigationMeshPrefab(pk.Scene.NavPrefab, idStart);
                id = idStart + 1;
                tImport = w.Elapsed.TotalMilliseconds;
            }
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            MatrixFrame frame = NavFrame(pk, st);
            e.SetGlobalFrame(frame);
            double t0 = w.Elapsed.TotalMilliseconds;
            e.AttachNavigationMeshFaces(id, isConnected: false);
            double t1 = w.Elapsed.TotalMilliseconds;
            e.SetUpdateValidtyOnFrameChangedOfFacesWithId(id, true);
            double t2 = w.Elapsed.TotalMilliseconds;
            e.SetGlobalFrame(frame);
            e.UpdateAttachedNavigationMeshFaces();
            st.Nav = e;
            st.NavId = id;
            Log.Info($"interiors: navmesh of {pk.Scene.Name} attached as face id {id} in {w.Elapsed.TotalMilliseconds:F0} ms (import {tImport:F0}, " +
                     $"attach {t1 - t0:F0}, validity {t2 - t1:F0}, frame+update {w.Elapsed.TotalMilliseconds - t2:F0})");
        }

        /// <summary>Removes the interiors of the current settlement (a few pieces a frame) and deletes their folders.</summary>
        private void Unload()
        {
            Log.Info($"interiors: {_current} -- unloading {_pockets.Count} interiors ({_pockets.Sum(x => x.Pieces.Count)} pieces); private {NativeSettlementLoader.PrivateMb()} MB");
            foreach (Pocket pk in _pockets)
            {
                if (!pk.Wanted) continue;
                _removing.AddRange(pk.Pieces);
                if (pk.Floor != null) _removing.AddRange(pk.Floor.Tiles);
                SceneState st = State(pk.Scene.Name);
                if (--st.Users <= 0 && (st.Unpacked || st.Unpack != null))
                {
                    var dirs = pk.Scene.Pieces.Select(x => Path.Combine(_obj, x.Scene)).ToList();
                    System.Threading.Tasks.Task after = st.Unpack ?? System.Threading.Tasks.Task.CompletedTask;
                    // (interiors_piece_merge: the merged folders too, known once its unpack has run)
                    SceneState gone = st;
                    string obj = _obj;
                    st.Delete = after.ContinueWith(_ => NativeSettlementLoader.DeleteFolders(
                        gone.Merged == null ? dirs : dirs.Concat(gone.Merged.Select(x => Path.Combine(obj, x.Scene))).ToList()), System.Threading.Tasks.TaskScheduler.Default);
                    st.Unpack = null;
                    st.Unpacked = false;
                    st.Users = 0;
                }
            }
            _pockets.Clear();
            _current = null;
        }

        private void RemoveStep()
        {
            int n = 0;
            while (_removing.Count > 0 && n++ < RemovePerFrame)
            {
                GameEntity g = _removing[_removing.Count - 1];
                _removing.RemoveAt(_removing.Count - 1);
                _settlements.RemovePiece(g);
                if (_removing.Count == 0) Log.Info($"interiors: removed; private {NativeSettlementLoader.PrivateMb()} MB");
            }
        }

        // ---- entering and leaving ---------------------------------------------------------------------------------

        internal Pocket FindPocket(string settlement, string location) =>
            _pockets.FirstOrDefault(p => p.Location.Settlement == settlement && p.Location.Location == location);

        internal InteriorLocation LocationOf(string settlement, string location) =>
            _catalog != null && _catalog.Locations.TryGetValue(settlement, out var l) && l.TryGetValue(location, out InteriorLocation x) ? x : null;

        internal IEnumerable<InteriorLocation> AllLocations => _catalog?.Locations.Values.SelectMany(l => l.Values) ?? Enumerable.Empty<InteriorLocation>();

        /// <summary>The interior scene a settlement's location uses now (its wall level), or null.</summary>
        internal InteriorScene SceneOf(string settlement, string location)
        {
            InteriorLocation l = LocationOf(settlement, location);
            return l != null && _catalog.Scenes.TryGetValue(SceneFor(l), out InteriorScene s) ? s : null;
        }

        internal int NavFaceId(string scene) => _scenes.TryGetValue(scene, out SceneState st) ? st.NavId : -1;

        internal bool IsReady(string settlement, string location) => FindPocket(settlement, location)?.Ready == true;

        /// <summary>A room of the settlement is asked for and not ready yet (location null: any of its rooms). HOTFIX_0_1_1 row 36's
        /// levers ask this before the cast or a door's guards are set out.</summary>
        internal bool IsLoading(string settlement, string location)
        {
            for (int i = 0; i < _pockets.Count; i++)
            {
                Pocket p = _pockets[i];
                if (p.Wanted && !p.Ready && p.Location.Settlement == settlement && (location == null || p.Location.Location == location)) return true;
            }
            return false;
        }

        /// <summary>Tests: the locations of a settlement loading or loaded now, and whether all of them are ready.</summary>
        internal List<string> Wanted(string settlement) => _pockets.Where(p => p.Wanted && p.Location.Settlement == settlement).Select(p => p.Location.Location).ToList();
        internal bool WantedReady(string settlement) => _current == settlement && _pockets.Where(p => p.Wanted).All(p => p.Ready);

        internal Pocket Inside => _inside;
        internal IEnumerable<Pocket> Pockets => _pockets;

        /// <summary>Portal doors: the pocket of a door the player is near is shown, so its doorway can show it.</summary>
        internal void SetShown(Pocket pk, bool show)
        {
            if (pk.Shown != show) Show(pk, show);
        }

        /// <summary>Portal doors: the player has walked through the door into this pocket (already moved).</summary>
        internal void CrossedIn(Pocket pk, bool light = true)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            if (_inside != null && _inside != pk) Exit(false);
            (_returnAt, _returnFacing) = OutsideDoor(pk.Location, Mission.MainAgent.Position);
            Show(pk, true);
            SceneState st = State(pk.Scene.Name);
            if (st.Nav != null && !st.Nav.GetGlobalFrame().origin.NearlyEquals(NavFrame(pk, st).origin, 0.01f))
            {
                st.Nav.SetGlobalFrame(NavFrame(pk, st));
                st.Nav.UpdateAttachedNavigationMeshFaces();
            }
            _inside = pk;
            _exitArmed = false;
            CastShadows(pk, true);
            if (light) InteriorLighting.Apply(Mission.Scene, pk.Scene);
            LastEnterMs = w.Elapsed.TotalMilliseconds;
            Log.Info($"interiors: walked into {pk.Location.Settlement} {pk.Location.Location} ({pk.Scene.Name}) -- {LastEnterMs:F1} ms");
            Interiors.RaiseEntered(Interiors.Current);
        }

        /// <summary>Portal doors: the player has walked out through the door (already moved); the pocket stays shown
        /// while they are near it.</summary>
        internal void CrossedOut(bool light = true)
        {
            if (_inside == null) return;
            var w = System.Diagnostics.Stopwatch.StartNew();
            InteriorInfo was = Interiors.Current;
            if (light) InteriorLighting.Restore(Mission.Scene);
            Log.Info($"interiors: walked out of {_inside.Location.Settlement} {_inside.Location.Location}");
            Pocket left = _inside;
            _inside = null;
            if (left.Shown) CastShadows(left, false);
            LastExitMs = w.Elapsed.TotalMilliseconds;
            Interiors.RaiseExited(was);
        }

        /// <summary>Tests: drop the loaded interiors now (they load again once the player is near the doors).</summary>
        internal void ForceUnload()
        {
            if (_inside == null && _current != null) Unload();
        }

        internal bool Removing => _removing.Count > 0;

        /// <summary>Tests: while set, no settlement's interiors start loading.</summary>
        internal bool HoldUnloaded;

        internal EnterResult Enter(string settlement, string location)
        {
            Agent me = Mission.MainAgent;
            InteriorLocation l = LocationOf(settlement, location);
            if (me == null || !me.IsActive() || l == null) return EnterResult.Unavailable;
            if (me.HasMount)
            {
                InformationManager.DisplayMessage(new InformationMessage("Dismount to go inside."));
                return EnterResult.Mounted;
            }
            if (!InteriorAccess.TryPass(settlement, location)) return EnterResult.Refused;
            if (_inside != null) Exit(false);
            if (_current != settlement)
            {
                // Its interiors are not the ones loaded (the player is not near its doors): load them now.
                if (_current != null) Unload();
                Begin(settlement);
            }
            Pocket pk = FindPocket(settlement, location);
            if (pk == null) return EnterResult.Unavailable;
            Want(pk);
            if (!pk.Ready)
            {
                _pendingEnter = (settlement, location);
                _pendingSince = 0f;
                Log.Info($"interiors: enter {settlement} {location}: still loading ({pk.Next}/{State(pk.Scene.Name).PiecesOf(pk.Scene).Count} pieces) -- entering when ready");
                return EnterResult.Loading;
            }
            DoEnter(me, pk);
            return EnterResult.Entered;
        }

        private void PendingEnter(Agent me, float dt)
        {
            (string s, string l) = _pendingEnter.Value;
            Pocket pk = FindPocket(s, l);
            _pendingSince += dt;
            if (pk == null || _pendingSince > 60f)
            {
                Log.Info($"interiors: enter {s} {l} given up ({(pk == null ? "not loaded" : "60 s")})");
                _pendingEnter = null;
                return;
            }
            if (!pk.Ready) return;
            _pendingEnter = null;
            if (me.IsActive() && !me.HasMount) DoEnter(me, pk);
        }

        private Pocket _stepIn, _stepOut;
        private float _stepAt, _stepOutAt;
        private bool _stepOutRaise = true;

        private void DoEnter(Agent me, Pocket pk)
        {
            if (pk.InBuilding && _stepIn != pk)
            {
                // Step through on use (INTERIORS_IN_BUILDINGS.md): the door's sound and a short fade; the move itself once black.
                InBuildings.Step(pk.Location.Door, true);
                _stepIn = pk;
                _stepAt = Mission.CurrentTime + InBuildings.FadeOut;
                return;
            }
            _stepIn = null;
            if (pk.Ring != null)
            {
                // A ring arena is open ground: no interior to be inside. The door's use (it stands in the ring's gap) puts the
                // player on the floor at the arena's own entry, moved in, facing the centre; the arena code finds them there
                // (RingArenaAt).
                InteriorMarker e0 = pk.Scene.Markers.FirstOrDefault(m => m.Name == "sp_player");
                Vec3 at0 = pk.Frame.TransformToParent(InBuildings.Relay(pk.Ring, e0?.Local ?? Vec3.Zero));
                float g0 = Mission.Scene.GetTerrainHeight(at0.AsVec2, true);
                if (g0 > -1e5f) at0.z = g0;
                Vec3 c0 = pk.Frame.TransformToParent(new Vec3(pk.Ring.Centre.x, pk.Ring.Centre.y, 0f));
                Vec2 f0 = (c0.AsVec2 - at0.AsVec2).Normalized();
                me.TeleportToPosition(at0 + new Vec3(0f, 0f, 0.1f));
                me.LookDirection = new Vec3(f0.x, f0.y, 0f);
                me.SetMovementDirection(f0);
                Log.Info($"interiors: into {pk.Location.Settlement}'s arena ring ({pk.Scene.Name}) at ({at0.x:F1},{at0.y:F1},{at0.z:F1}), " +
                         $"{(at0.AsVec2 - c0.AsVec2).Length:F1} m from its centre");
                return;
            }
            var w = System.Diagnostics.Stopwatch.StartNew();
            InteriorLocation l = pk.Location;
            (_returnAt, _returnFacing) = OutsideDoor(l, me.Position);
            Show(pk, true);
            // A scene used by several pockets (a town's three houses) has one navmesh: under the one entered.
            SceneState st = State(pk.Scene.Name);
            if (st.Nav != null && !st.Nav.GetGlobalFrame().origin.NearlyEquals(NavFrame(pk, st).origin, 0.01f))
            {
                st.Nav.SetGlobalFrame(NavFrame(pk, st));
                st.Nav.UpdateAttachedNavigationMeshFaces();
            }
            InteriorMarker sp = pk.Scene.Markers.FirstOrDefault(m => m.Name == "sp_player");
            Vec3 at = pk.Frame.TransformToParent(sp?.Local ?? Vec3.Zero);
            float rz = sp?.RotZ ?? 0f;
            Vec2 facing = pk.Frame.rotation.TransformToParent(new Vec3(-MathF.Sin(rz), MathF.Cos(rz), 0f)).AsVec2.Normalized();
            me.TeleportToPosition(at + new Vec3(0f, 0f, 0.1f));
            me.LookDirection = new Vec3(facing.x, facing.y, 0f);
            me.SetMovementDirection(facing);
            _inside = pk;
            _exitArmed = false;
            InteriorLighting.Apply(Mission.Scene, pk.Scene);
            LastEnterMs = w.Elapsed.TotalMilliseconds;
            Log.Info($"interiors: entered {l.Settlement} {l.Location} ({pk.Scene.Name}) in {LastEnterMs:F1} ms -- at ({at.x:F1},{at.y:F1},{at.z:F1}), " +
                     $"back to ({_returnAt.x:F1},{_returnAt.y:F1},{_returnAt.z:F1})");
            Interiors.RaiseEntered(Interiors.Current);
        }

        /// <summary>Leaves the interior the player is in: back outside its door, facing away from it.</summary>
        internal bool Exit(bool raise = true, bool force = false)
        {
            Agent me = Mission.MainAgent;
            if (_inside == null || me == null) return false;
            string hold = force ? null : Interiors.ExitHold?.Invoke();
            if (hold != null)
            {
                if (Mission.CurrentTime - _holdSaid > 4f) { InformationManager.DisplayMessage(new InformationMessage(hold)); _holdSaid = Mission.CurrentTime; }
                return false;
            }
            if (_inside.InBuilding && !force)
            {
                // The door's step out (the coordinator, after perf on look 2): the sound and the fade now, the move and the world's
                // lighting once black, so any long frame at the door falls in the black. A forced exit (a fight, a quest) goes at once;
                // asked again while the step is under way (WatchExit, every frame at the exit), it waits for it.
                if (_stepOut != _inside)
                {
                    InBuildings.Step(_inside.Location.Door, false);
                    _stepOut = _inside;
                    _stepOutAt = Mission.CurrentTime + InBuildings.FadeOut;
                    _stepOutRaise = raise;
                }
                return true;
            }
            _stepOut = null;
            var w = System.Diagnostics.Stopwatch.StartNew();
            InteriorInfo was = Interiors.Current;
            me.TeleportToPosition(_returnAt);
            me.LookDirection = new Vec3(_returnFacing.x, _returnFacing.y, 0f);
            me.SetMovementDirection(_returnFacing);
            if (!_inside.InBuilding) Show(_inside, false);   // a room in its building stays, its cast with it
            InteriorLighting.Restore(Mission.Scene, !_inside.InBuilding);
            Log.Info($"interiors: left {_inside.Location.Settlement} {_inside.Location.Location} -> ({_returnAt.x:F1},{_returnAt.y:F1},{_returnAt.z:F1})");
            _inside = null;
            LastExitMs = w.Elapsed.TotalMilliseconds;
            if (raise) Interiors.RaiseExited(was);
            return true;
        }

        /// <summary>A pocket's navmesh is under it only while it is shown, parked far off (the identity: where it was
        /// imported, deep below the map's corner) otherwise. Faces straight above a town share its navmesh grid cells
        /// (~48 m, z ignored): a town's tavern, hall, dungeon, arena, port and houses stacked over its streets put
        /// 26,360 entries in one cell, scanned by every face lookup in those streets -- an 11 s siege set-up (integration
        /// lane, 2026-10-21). Moving it costs ~0.3 ms; nothing walks a hidden pocket (its cast goes with it).</summary>
        private void PlaceNav(Pocket pk, bool shown)
        {
            SceneState st = State(pk.Scene.Name);
            if (st.Nav == null) return;
            // A scene several pockets use (a town's houses) has one navmesh: under the shown one, parked when none is.
            if (!shown && _pockets.Any(o => o != pk && o.Shown && o.Scene == pk.Scene)) return;
            MatrixFrame want = shown ? NavFrame(pk, st) : ParkFrame(st);
            if (st.Nav.GetGlobalFrame().origin.NearlyEquals(want.origin, 0.01f)) return;
            var mw = System.Diagnostics.Stopwatch.StartNew();
            st.Nav.SetGlobalFrame(want);
            st.Nav.UpdateAttachedNavigationMeshFaces();
            NavMoves++;
            Log.Info($"interiors: navmesh of {pk.Scene.Name} {(shown ? $"moved to {pk.Location.Settlement}" : "parked")} in {mw.Elapsed.TotalMilliseconds:F1} ms");
        }

        public static int NavMoves;

        private void Show(Pocket pk, bool show)
        {
            if (!show && pk.Shown)
            {
                try { Interiors.RaiseHiding(pk.Location.Settlement, pk.Location.Location); }
                catch (Exception e) { Log.Info($"interiors: hiding {pk.Location.Settlement} {pk.Location.Location}: {e.Message}"); }
            }
            pk.Shown = show;
            PlaceNav(pk, show);
            foreach (GameEntity e in pk.Pieces) e.SetVisibilityExcludeParents(show);
            if (pk.Floor != null) foreach (GameEntity e in pk.Floor.Tiles) e.SetVisibilityExcludeParents(show);
            if (show) CastShadows(pk, _inside == pk);
        }

        /// <summary>A pocket shown for its doorway while the player is outside casts no sun shadow: parked 400 m+ above
        /// the settlement it shaded the whole town for every sun direction (perf lane, build 54: Sargot's market flat-lit
        /// with interiors on, sunlit with hard shadows with them off). Inside, its walls and roof cast as before.</summary>
        private void CastShadows(Pocket pk, bool cast)
        {
            if (!BattleSettings.InteriorsNoOutsideShadow) cast = true;
            if (pk.CastsShadow == cast) return;
            pk.CastsShadow = cast;
            var stack = new Stack<GameEntity>(pk.Pieces);
            if (pk.Floor != null) foreach (GameEntity t in pk.Floor.Tiles) stack.Push(t);
            while (stack.Count > 0)
            {
                GameEntity e = stack.Pop();
                if (e == null) continue;
                EntityVisibilityFlags f = e.EntityVisibilityFlags;
                EntityVisibilityFlags want = cast ? f & ~EntityVisibilityFlags.NoShadow : f | EntityVisibilityFlags.NoShadow;
                if (want != f) e.EntityVisibilityFlags = want;
                foreach (GameEntity c in e.GetChildren()) stack.Push(c);
            }
        }

        /// <summary>The spot outside a door to put the player back on: on the passage's use-point side (-forward),
        /// on the navmesh, facing away from the door. Falls back to where the player stood.</summary>
        private (Vec3, Vec2) OutsideDoor(InteriorLocation l, Vec3 fallback)
        {
            Vec2 f = l.DoorForward.AsVec2.Normalized();
            // In front of the door first, then behind it: straight out, then the nearest point up to 6 m out and 3 m to
            // either side (a port gate at the town's edge has no navmesh right in front: town_A1's).
            var offsets = new[] { 1.5f, 1f, 2f, 2.5f, 3f }.Select(d => new Vec2(0f, d)).Concat(
                Enumerable.Range(1, 12).SelectMany(i => Enumerable.Range(-6, 13).Select(j => new Vec2(j * 0.5f, i * 0.5f)))
                          .OrderBy(o => o.Length)).ToList();
            foreach (float side in new[] { -1f, 1f })
            {
                foreach (Vec2 o in offsets)
                {
                    Vec2 xy = l.Door.AsVec2 + f * (side * o.y) + f.RightVec() * o.x;
                    float z = l.Door.z;
                    var face = PathFaceRecord.NullFaceRecord;
                    var probe = new Vec3(xy.x, xy.y, z + 0.5f);
                    Mission.Scene.GetNavMeshFaceIndex(ref face, probe, true);
                    if (!face.IsValid()) continue;
                    // The navmesh's own height at the door's level: the physics ground there can be an awning or a
                    // ledge above the doorway (town_V1's dungeon: 2.3 m up, off the navmesh).
                    var wp = new WorldPosition(Mission.Scene, probe);
                    float nz = wp.GetNavMeshZ();
                    if (float.IsNaN(nz) || Math.Abs(nz - z) > 1.5f) continue;
                    return (new Vec3(xy.x, xy.y, nz + 0.05f), f * side);
                }
            }
            Log.Info($"interiors: no navmesh outside the {l.Settlement} {l.Location} door; returning to where the player stood");
            return (fallback, Mission.MainAgent?.LookDirection.AsVec2 ?? new Vec2(0f, 1f));
        }

        private float _holdSaid = -100f;

        /// <summary>Walking into the interior's exit door (after first stepping away from it) leaves.</summary>
        private void WatchExit(Agent me)
        {
            InteriorMarker exit = _inside.Scene.Exit;
            if (exit == null) return;
            Vec3 door = _inside.Frame.TransformToParent(exit.Local);
            float d = (me.Position.AsVec2 - door.AsVec2).Length;
            if (!_exitArmed) { _exitArmed = d > 2.5f; return; }
            if (d < 1.2f && Math.Abs(me.Position.z - door.z) < 2.5f) Exit();
        }

        private void DebugKeys(Agent me)
        {
            bool ctrl = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            if (_inside == null)
            {
                var near = Interiors.DoorNear(me.Position, 4f);
                string key = near.HasValue ? near.Value.Settlement + "/" + near.Value.Location : null;
                if (key != null && key != _hintDoor)
                {
                    InformationManager.DisplayMessage(new InformationMessage($"{near.Value.Location} door -- Ctrl+E to go inside"));
                }
                _hintDoor = key;
                if (ctrl && Input.IsKeyPressed(InputKey.E) && near.HasValue) Enter(near.Value.Settlement, near.Value.Location);
            }
            else if (ctrl && Input.IsKeyPressed(InputKey.E)) Exit();
        }

        /// <summary>Reads the interiors' prewarm scene (stream_interiors.py: every interior resource once) and drops it,
        /// so no interior piece pays a first-time mesh / body load (stream option "interiorprewarm").</summary>
        private void Prewarm()
        {
            string name = _world + "_" + _catalog.Set + "__prewarm";
            string file = Path.Combine(WorldData.Root, "SceneObj", name, "scene.xscene");
            if (!File.Exists(file)) return;
            try
            {
                long before = NativeSettlementLoader.PrivateMb();
                var w = System.Diagnostics.Stopwatch.StartNew();
                Scene scratch = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_interior_prewarm");
                var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
                scratch.Read(name, ref init);
                scratch.ForceLoadResources(true);
                scratch.PreloadForRendering();
                var bodies = new HashSet<string>();
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "<physics shape=\"([^\"]+)\""))
                    bodies.Add(m.Groups[1].Value);
                foreach (string body in bodies) PhysicsShape.AddPreloadQueueWithName(body, new Vec3(1f, 1f, 1f));
                PhysicsShape.ProcessPreloadQueue();
                scratch.ClearAll();
                scratch.ManualInvalidate();
                Log.Info($"interiors: prewarmed in {w.ElapsedMilliseconds} ms ({bodies.Count} bodies); private {before} -> {NativeSettlementLoader.PrivateMb()} MB");
            }
            catch (Exception e)
            {
                Log.Info($"interiors: prewarm failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
