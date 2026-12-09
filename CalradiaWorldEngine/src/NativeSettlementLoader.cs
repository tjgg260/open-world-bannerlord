using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Streams the settlements build_native_scene.py placed into a native scene. Their terrain is part of the scene;
    /// their entities (native_props_&lt;scene&gt;.tsv, column 16 = owning settlement, 17 = variant c/s/cs) are spawned
    /// when the player comes within LoadRadius of the settlement and removed beyond UnloadRadius: prefab instances, or
    /// raw meshes with their static collision body, at exact frames, a few hundred per frame. The settlement's navmesh
    /// pieces are imported on the first visit (one per frame) and kept.
    ///
    /// Peace and siege: a settlement shows its peacetime props (c) or its siege props (s); SetSiege swaps only the
    /// props that differ. Its navmesh is the siege variant in both states: gate passage faces (CastleGate
    /// NavigationMeshId) are enabled while the gates are open and disabled when they close -- that, not the door
    /// models, is what stops agents -- and ladder / siege-tower faces stay disabled.
    /// </summary>
    public partial class NativeSettlementLoader : MissionBehavior
    {
        private const int PerFrame = 400;
        private const float LoadRadius = 900f;
        /// <summary>Baked world: settlements are drawn within this distance of the player and hidden beyond
        /// <see cref="HideRadius"/> (they stay in the scene, collision and all -- the engine's per-frame draw list holds
        /// 131,072 items, and every settlement in view range at once overflows it).</summary>
        private const float ShowRadius = 1800f;
        private const float HideRadius = 2100f;
        private const float UnloadRadius = 1300f;

        private sealed class Settlement
        {
            public string Id;
            public string Kind;
            public List<GameEntity> PhysicsLater;
            /// <summary>A city cell (city_districts: a "city_*" unit of a district plan, streamed like a battle tile, Kind
            /// "tile"), with its own stream radii; its pieces' bodies wait in BodiesFar until it is within
            /// city_cell_physics_m.</summary>
            public bool Cell;
            public List<GameEntity> BodiesFar;
            public Vec2 Centre;
            public float Radius, Outer;                                   // tsv columns 7-8: footprint, own native ground reach
            public Gameplay.World.SceneLook.Look Look;                    // tsv columns 9-14 (scene look), when the builder wrote them
            public float Dz = float.NaN;                                  // tsv column 16: world z - native scene z (the builder's level offset)
            // Prop rows (native_props tsv): read on first use from this settlement's byte range of the file and dropped
            // when a streamed settlement unloads -- a whole-map world has ~766k rows (~0.6 GB parsed) of which only
            // nearby settlements' are ever needed.
            public List<string[]> Rows { get { if (_rows == null) _rows = RowSource != null ? RowSource(this) : new List<string[]>(); return _rows; } }
            private List<string[]> _rows;
            public long RowsOffset;
            public int RowsBytes, RowCount;
            public static Func<Settlement, List<string[]>> RowSource;
            public void ReleaseRows() { _rows = null; RowIndex = null; LiveRows = new HashSet<int>(); Prepared = default; }
            /// <summary>stream_read_ahead: the piece scenes whose file the unpack worker has read (null = no read-ahead).</summary>
            public System.Collections.Concurrent.ConcurrentDictionary<string, byte> ReadAhead;
            /// <summary>stream_read_ahead: completes when its read-ahead has ended (StartDelete waits for it); cancelled on unload.</summary>
            public System.Threading.Tasks.Task ReadAheadDone;
            public System.Threading.CancellationTokenSource ReadAheadStop;
            /// <summary>Rows, row index and peacetime rows built on the unpack thread; taken over when loading starts.</summary>
            public (List<string[]> Rows, Dictionary<string, int> Index, HashSet<int> Live) Prepared;
            public bool TakePrepared()
            {
                if (Prepared.Rows == null) return false;
                _rows = Prepared.Rows;
                RowIndex = Prepared.Index;
                LiveRows = Prepared.Live;
                Prepared = default;
                return true;
            }
            public List<GameEntity> Live;
            public List<int> LiveRow;
            public HashSet<int> LiveRows;
            public List<(GameEntity Entity, CastleGate Gate)> Gates = new List<(GameEntity, CastleGate)>();
            public bool GatesOpen = true;
            /// <summary>The state the gate passage faces were last set to (they may lag the doors: Scene.SetAbilityOfFacesWithId
            /// costs ~0.6 s a face id on the whole map -- the curfew switches only the settlement the player is at).</summary>
            public bool FacesOpen = true;
            public bool Siege;
            public bool Near;
            public List<GameEntity> Groups = new List<GameEntity>();   // baked: the settlement's group entities
            public GameEntity Far;                                        // baked: its distant stand-in (map model), or its far shell
            public GameEntity BakedFar;                                   // the map model while a far shell stands in (FarShells)
            public bool ShellIn;                                          // a far shell stands in (BakedFar may be null: ports have no map model)
            public bool Shown = true;
            public int Next;
            public List<string> NavPrefabs = new List<string>();   // tiles, then the bridge
            public bool HasBridge;
            public List<GameEntity> NavLive;
            public int NavNext;
            public int BridgeFaceId = -1;
            public Dictionary<string, Dictionary<int, int>> PieceSpecials = new Dictionary<string, Dictionary<int, int>>();
            public Dictionary<int, List<int>> SpecialFaces = new Dictionary<int, List<int>>();   // authored id -> runtime ids
            public HashSet<int> GatePassage = new HashSet<int>(), GateDisableOnOpen = new HashSet<int>();
            public List<(string Scene, string Group, Vec2 At)> Pieces;   // streamed: its piece scenes (stream_settlements.py)
            public List<(string Scene, string Group, Vec2 At)> Manifest; // stream_piece_merge: the pieces as built (Pieces = the merged ones)
            public List<(string Scene, string Group, Vec2 At)> Merged;   // stream_piece_merge: written by the unpack worker, taken over when it is done
            public System.Threading.Tasks.Task Unpack, Delete;           // packed worlds: its piece folders written / removed
            public bool Unpacked;
            public FloraCellRow FloraRow;                                 // a map-wide flora cell (FloraRegions.cs), else null
            public int FloraSeason;                                       // the native season its Pieces are for
            public int PieceNext = -1;                                    // streamed: next piece to load, -1 = not loading
            public bool Complete;                                        // streamed: every piece is in the world
            public bool Removing;                                        // streamed: its pieces are being removed (finishes wherever the player is)
            public List<GameEntity> MarginHid;                            // stream_margin_standin_m: the pieces it hid, while its stand-in shows
            public Dictionary<string, int> RowIndex;                     // prop rows by prefab + position
            public long LoadMs, WorstPieceMs;
            public double ReadMs, CopyMs, AdoptMs;
            public string WorstPiece;
        }

        private Dictionary<string, Settlement> _settlements;
        private float _checkTimer;
        private bool _gatesResynced;
        private float _resyncTimer;
        public int Spawned { get; private set; }
        public int Failed { get; private set; }
        public int Loaded { get; private set; }
        public bool Done { get; private set; }
        /// <summary>The settlements are part of the scene itself (bake_entities.py): nothing is streamed; only the
        /// siege-only props are spawned when a siege starts (and peacetime-only ones removed).</summary>
        public bool Baked { get; private set; }
        public int GatesInitialised { get; private set; }

        /// <summary>Settlements are not in the world scene but loaded within sight, piece by piece, by the engine's own
        /// scene loader (native_stream_&lt;scene&gt;.tsv; tools/world/stream_settlements.py): a few milliseconds per
        /// frame, nearest pieces first; removed again beyond <see cref="StreamOut"/>. Same engine data as baked.</summary>
        public bool Streamed { get; private set; }
        private const float StreamIn = 2500f, StreamOut = 3200f;
        private static double StreamBudgetMs => StreamOption("onebatch") ? 1e9 : StreamOption("budget50") ? 50.0 : BattleSettings.StreamBudgetMs;   // tests: a whole settlement in one frame / 50 ms a frame
        private Scene _pieceScratch;
        private static string _streamOptions;

        /// <summary>stream_options.txt (tests only): e.g. "nophysics" copies pieces without physics bodies.</summary>
        internal static bool StreamOption(string name)
        {
            if (_streamOptions == null)
            {
                string f = Path.Combine(ModulePaths.Own, "stream_options.txt");
                _streamOptions = File.Exists(f) ? File.ReadAllText(f) : "";
                if (_streamOptions.Length > 0) Log.Info("stream options: " + _streamOptions.Trim());
            }
            return _streamOptions.Contains(name);
        }

        /// <summary>The value of a "name=value" stream option, or null.</summary>
        internal static string StreamOptionValue(string name)
        {
            if (!StreamOption(name + "=")) return null;
            int i = _streamOptions.IndexOf(name + "=", StringComparison.Ordinal) + name.Length + 1;
            int j = i;
            while (j < _streamOptions.Length && !char.IsWhiteSpace(_streamOptions[j]) && _streamOptions[j] != ',' && _streamOptions[j] != ';') j++;
            return _streamOptions.Substring(i, j - i);
        }
        private double _lastRead;
        private readonly System.Diagnostics.Stopwatch _streamClock = new System.Diagnostics.Stopwatch();
        public int PiecesLoaded { get; private set; }
        /// <summary>True on a frame in which StreamStep loaded or removed anything.</summary>
        public bool StreamedThisFrame { get; private set; }
        public long WorstPieceMs { get; private set; }

        /// <summary>Diagnostics: the last heavy step the loader started (named in long-frame reports).</summary>
        public static string Step = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private static NativeSettlementLoader _current;

        /// <summary>The group roots of every settlement in the world now (streamed pieces and baked groups), and each one's
        /// far stand-in (null when it has none) -- for the flicker A/B (Gameplay/World/FlickerAb).</summary>
        public static IEnumerable<(string Id, GameEntity Root)> LoadedRoots()
        {
            var all = _current?._settlements;
            if (all == null) yield break;
            foreach (Settlement s in all.Values)
            {
                foreach (GameEntity g in s.Groups) if (g != null && g.Scene != null) yield return (s.Id, g);
            }
        }

        /// <summary>Every settlement of the world's table (native_settlements tsv): id, kind, centre, footprint radius and
        /// outer reach -- for the atmosphere weights and the scene look (Gameplay/World), whether or not it is loaded.</summary>
        public static IEnumerable<(string Id, string Kind, Vec2 Centre, float Radius, float Outer)> AllSettlements()
        {
            var all = _current?._settlements;
            if (all == null) yield break;
            foreach (Settlement s in all.Values) yield return (s.Id, s.Kind, s.Centre, s.Radius, s.Outer);
        }

        /// <summary>Each settlement's centre, own-ground reach and level offset (world z - native scene z; NaN on a world built
        /// before the builder wrote column 16), for the light that depends on the native scene's height (cloud shadows).</summary>
        public static IEnumerable<(string Id, Vec2 Centre, float Outer, float Dz)> SettlementLevels()
        {
            var all = _current?._settlements;
            if (all == null) yield break;
            foreach (Settlement s in all.Values) if (s.Kind != "tile") yield return (s.Id, s.Centre, s.Outer, s.Dz);
        }

        /// <summary>Ids of the settlements whose props are live now (within LoadRadius), for other systems' streaming.</summary>
        public static IEnumerable<string> LiveSettlementIds()
        {
            NativeSettlementLoader c = _current;
            if (c == null) return Enumerable.Empty<string>();
            return c.LiveSettlements.Select(s => s.Id).ToList();
        }

        /// <summary>The scene looks the builder wrote into the tsv (columns 9-14), by settlement id.</summary>
        public static IEnumerable<(string Id, Gameplay.World.SceneLook.Look Look)> SceneLooks()
        {
            var all = _current?._settlements;
            if (all == null) yield break;
            foreach (Settlement s in all.Values) if (s.Look != null) yield return (s.Id, s.Look);
        }

        /// <summary>A settlement's centre and whether all its pieces are in (tests: the ceiling's pair waits for its town).</summary>
        public static (Vec2 Centre, bool Complete)? State(string id)
        {
            var all = _current?._settlements;
            if (all == null || !all.TryGetValue(id, out Settlement s)) return null;
            return (s.Centre, s.Complete);
        }

        /// <summary>Each settlement's far stand-in and whether its pieces are all in (Shown).</summary>
        public static IEnumerable<(string Id, GameEntity Far, bool Shown)> StandIns()
        {
            var all = _current?._settlements;
            if (all == null) yield break;
            foreach (Settlement s in all.Values) if (s.Far != null) yield return (s.Id, s.Far, s.Shown);
        }

        /// <summary>Set up before the first frame is drawn: a baked world must hide its far settlements by then.</summary>
        public override void AfterStart()
        {
            _current = this;
            Gameplay.World.CityClutter.Reset();
            Gameplay.World.CropCalendar.Clear();
            if (_settlements == null)
            {
                Init();
            }
        }

        private float _standInWatch;

        /// <summary>Test "standinwatch": every second, each settlement within 3 km: its far stand-in's visibility and its pieces in
        /// (the stand-in and the pieces drawn together = the same walls twice, the buildings' approach-flicker suspect).</summary>
        private void StandInWatch(float dt)
        {
            if ((_standInWatch -= dt) > 0f || _settlements == null || Agent.Main == null) return;
            _standInWatch = 1f;
            Vec2 p = Agent.Main.Position.AsVec2;
            var parts = new List<string>();
            foreach (Settlement s in _settlements.Values)
            {
                if (s.Pieces == null || s.FloraRow != null || s.Cell || (s.Centre - p).Length > 3000f) continue;
                bool far = s.Far != null && s.Far.IsVisibleIncludeParents();
                parts.Add($"{s.Id} {(s.Centre - p).Length:F0} m: pieces {s.Live?.Count ?? 0}/{s.Pieces.Count}{(s.Complete ? " all in" : s.PieceNext >= 0 ? " loading" : "")}, stand-in {(s.Far == null ? "none" : far ? "SHOWN" : "hidden")}{(far && (s.Live?.Count ?? 0) > 0 ? " OVER PIECES" : "")}");
            }
            if (parts.Count > 0) Log.Info("standinwatch: " + string.Join("; ", parts));
        }

        public override void OnMissionTick(float dt)
        {
            if (FrameBudgetAb.Frozen) return;   // (frameab removal groups: the test's last phases, entities removed under it)
            if (DiagHold) return;   // (test only: diag_static_ceiling's measured window, Gameplay/Battle/StaticCeiling)
            long perfStart = Perf.Start();
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("standinwatch")) StandInWatch(dt);
            try { MissionTickBody(dt); }
            catch (Exception e)
            {
                // The failure policy (Gameplay/World/WorldHealth): a settlement whose streaming throws stops streaming,
                // every other keeps going (before, the exception escaped to the engine every frame).
                string id = _working;
                _working = null;
                if (id != null)
                {
                    if (Gameplay.World.WorldHealth.FailSettlement(id, e)) Log.Info($"settlement {id}: streaming stopped ({_copySplit})");
                    try { DropScratch(); } catch (Exception) { }
                }
                else if (_tickErrors.Add(e.GetType().Name + e.Message)) Log.Info($"settlements: tick failed (logged once per error): {e}");
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        /// <summary>The settlement the stream step is working on (the one a failure belongs to).</summary>
        private string _working;
        private readonly HashSet<string> _tickErrors = new HashSet<string>();
        /// <summary>Settlements completely in the world so far (WorldHealth shows its line after the first).</summary>
        public static int SettlementsIn { get; private set; }

        private void MissionTickBody(float dt)
        {
            if (_settlements == null)
            {
                Init();
            }
            if (!_gatesResynced && _settlements.Count > 0 && (_resyncTimer += dt) > 1f)
            {
                // The gates' own start-up (CastleGate.AfterMissionStart) runs after we take them over and, in a battle
                // mission, shuts them: put every gate back to its settlement's state once the mission is running.
                _gatesResynced = true;
                int n = 0;
                foreach (Settlement s in _settlements.Values)
                {
                    foreach ((GameEntity _, CastleGate g) in s.Gates)
                    {
                        NoAutoOpen(g);
                        SwingGate(g, s.GatesOpen);
                        n++;
                    }
                }
                Log.Info($"settlements: {n} gates set to their settlement's state after mission start");
            }
            if (_settlements.Count == 0 || Mission.MainAgent == null)
            {
                Done = true;
                return;
            }
            // The one anchor (the frame governor's: the camera, the player's position until it has one).
            Vec2 player = Gameplay.World.FrameGovernor.Anchor.IsValid ? Gameplay.World.FrameGovernor.Anchor : Mission.MainAgent.Position.AsVec2;
            if (Streamed)
            {
                StreamStep(player);
                StreamSpentMs = _streamClock.Elapsed.TotalMilliseconds;
                StreamMsTotal += StreamSpentMs;
                Gameplay.World.FrameGovernor.Spent(Gameplay.World.FrameGovernor.Slice.Settlements, StreamSpentMs);
                FloraBodiesStep(player);
            }
            _checkTimer -= dt;
            if (_checkTimer <= 0f)
            {
                _checkTimer = 0.5f;
                // Gate collision bodies follow the door bones as they swing (the gate's own tick would do this).
                foreach (Settlement s in _settlements.Values)
                {
                    foreach ((GameEntity _, CastleGate g) in s.Gates)
                    {
                        UpdateDoorBodiesMethod?.Invoke(g, new object[] { true });
                    }
                }
                foreach (Settlement s in _settlements.Values)
                {
                    float d = (s.Centre - player).Length;
                    s.Near = d < LoadRadius;
                    if (Baked)
                    {
                        if (Streamed) continue;                  // StreamStep loads / removes it instead
                        bool show = s.Shown ? d < HideRadius : d < ShowRadius;
                        if (show != s.Shown)
                        {
                            s.Shown = show;
                            foreach (GameEntity g in s.Groups) ShowGroup(g, show);
                            s.Far?.SetVisibilityExcludeParents(!show);
                        }
                        continue;
                    }
                    if (s.Live == null && d < LoadRadius)
                    {
                        s.Live = new List<GameEntity>(s.Rows.Count);
                        s.LiveRow = new List<int>(s.Rows.Count);
                        s.LiveRows = new HashSet<int>();
                        s.Next = 0;
                        if (s.NavLive == null)
                        {
                            s.NavLive = new List<GameEntity>();
                            s.NavNext = 0;
                        }
                        Loaded++;
                        Log.Info($"settlement {s.Id}: loading {s.Rows.Count} entities ({d:F0} m away)");
                    }
                    else if (s.Live != null && d > UnloadRadius)
                    {
                        foreach (GameEntity e in s.Live)
                        {
                            e.Remove(0);
                        }
                        s.Live = null;
                        s.LiveRow = null;
                        s.LiveRows = null;
                        s.Gates.Clear();
                        // The navmesh stays: detached faces are never freed by the engine, so unloading and re-importing
                        // stacked a duplicate copy of the settlement's navmesh on every visit. Pieces sit at their final
                        // scene positions, so keeping them attached costs nothing but their (bounded) face count.
                        Loaded--;
                        Log.Info($"settlement {s.Id}: unloaded ({d:F0} m away)");
                    }
                }
            }
            // Navmesh: one piece per settlement (settlement_nav.py): interior unconnected, footprint ring + bridge
            // connected (joins the static countryside navmesh), scripted faces (gates, ladders) connected.
            if (!_navFirst && Streamed)
            {
                // First tick: the navmesh of every settlement near the player goes in now, all of it -- a player (or
                // anyone) standing in a settlement's hole in the countryside navmesh costs a whole-world nearest-face
                // search per frame.
                _navFirst = true;
                foreach (Settlement s in _settlements.Values)
                {
                    if (s.NavPrefabs.Count == 0 || (s.Centre - player).Length > StreamIn + UnpackAhead) continue;
                    if (s.NavLive == null) { s.NavLive = new List<GameEntity>(); s.NavNext = 0; }
                    while (s.NavNext < s.NavPrefabs.Count) ImportNavPiece(s);
                }
            }
            foreach (Settlement s in _settlements.Values)
            {
                if (s.NavLive == null || s.NavNext >= s.NavPrefabs.Count)
                {
                    continue;
                }
                ImportNavPiece(s);
                break;
            }
            // Spend this frame's budget on settlements still assembling; rows of the other state (peace/siege) and
            // rows already live (after a SetSiege swap) are skipped.
            int budget = PerFrame;
            bool pending = false;
            foreach (Settlement s in _settlements.Values)
            {
                if (s.Live == null || s.Next >= s.RowCount)   // RowCount: Rows would read the rows from disk
                {
                    continue;
                }
                pending = true;
                bool inPieces = SiegeRowsSkipStreamed && Streamed && s.Pieces != null;
                for (; s.Next < s.Rows.Count && budget > 0; s.Next++)
                {
                    if (!InState(s, s.Rows[s.Next]) || s.LiveRows.Contains(s.Next))
                    {
                        continue;
                    }
                    if (inPieces && InPieces(s, s.Rows[s.Next]))
                    {
                        RowsSkippedInPieces++;
                        continue;
                    }
                    budget--;
                    GameEntity e = Spawn(s, s.Rows[s.Next]);
                    if (e != null)
                    {
                        s.Live.Add(e);
                        s.LiveRow.Add(s.Next);
                        s.LiveRows.Add(s.Next);
                        Spawned++;
                    }
                    else
                    {
                        Failed++;
                    }
                }
                if (budget == 0) break;
            }
            Done = !pending;
        }

        /// <summary>"siege_rows_skip_streamed" (default 0, off): in a streamed world a SetSiege swap (an occupied hideout's
        /// look, a town's siege) ran the row spawn pass over the settlement's whole new state -- but its pieces already hold
        /// every row with the peace state in it ('c', 'cs': the bake keeps the peacetime variant, and a hideout's group is its
        /// abandoned camp). Each such row came in a second time as a loose root, for good (2026-11-08 ROOTS: 40,446 loose
        /// roots, all at the 40 occupied hideouts' gates; hideout_seaside_8's 2,698 = its 1,855 cs + 843 s rows). On: only the
        /// rows the pieces lack spawn -- siege-only / occupied-only 's' rows (a town's siege props, a camp's fires and tents).</summary>
        private static bool SiegeRowsSkipStreamed => BattleSettings.SiegeRowsSkipStreamed;
        public static int RowsSkippedInPieces;

        private static bool InPieces(Settlement s, string[] row) => (row.Length > 16 ? row[16] : "cs").IndexOf('c') >= 0;

        private static bool InState(Settlement s, string[] row) => (row.Length > 16 ? row[16] : "cs").IndexOf(s.Siege ? 's' : 'c') >= 0;

        /// <summary>Settlements whose props are live (within LoadRadius), with whether their props have all spawned (a
        /// streamed one: and every piece is in -- its Next is RowCount from the start, so it read as assembled before
        /// any piece had loaded: townsfolk spawned in mid-air, a siege was declared on an empty site).</summary>
        public IEnumerable<(string Id, string Kind, Vec2 Centre, bool Assembled)> LiveSettlements =>
            _settlements == null ? Enumerable.Empty<(string, string, Vec2, bool)>() :
            _settlements.Values.Where(s => s.Live != null && (!Baked || s.Near) && s.Kind != "tile").Select(s => (s.Id, s.Kind, s.Centre, s.Next >= s.RowCount && (s.Pieces == null || s.Complete)));

        /// <summary>stream_margin_standin_m: swaps found so far (pieces hidden behind the stand-in, shown again), and the last
        /// one's settlement, for the ride's "carryshot" test word.</summary>
        public static int MarginHides, MarginShows;
        public static string MarginLast;

        /// <summary>stream_margin_standin_m (StreamMarginRules): a whole settlement held only by the removal margin hides its
        /// pieces and shows its stand-in; back within its load radius, the reverse. Visibility only, and the stand-in shows and
        /// hides as at the loader's own load-in (fade_what). Only the pieces visible when hidden are shown again.</summary>
        private void MarginStandIn(Settlement s, float d)
        {
            bool hidden = s.MarginHid != null;
            bool eligible = s.Complete && s.Far != null && s.Kind != "tile" && !s.Removing;
            bool want = StreamMarginRules.Hidden(hidden, eligible, d, InOf(s), BattleSettings.StreamMarginStandinM);
            float angle = float.NaN;
            if (want && !hidden && Mission?.Scene != null)
            {
                // Swapped only out of view (StreamMarginRules.InView): the camera's forward is -rotation.u (TaleWorlds'
                // Camera.Direction); its origin is the streaming anchor.
                MatrixFrame cam = Mission.Scene.LastFinalRenderCameraFrame;
                Vec3 f = new Vec3(-cam.rotation.u.x, -cam.rotation.u.y, -cam.rotation.u.z);
                Vec2 to = s.Centre - cam.origin.AsVec2;
                angle = (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, (f.x * to.x + f.y * to.y) / Math.Max(1e-4, Math.Sqrt(f.x * f.x + f.y * f.y) * to.Length)))) * 180.0 / Math.PI);
                if (StreamMarginRules.InView(f.x, f.y, to.x, to.y)) return;   // in view: later, once the camera looks away
            }
            if (want == hidden) return;
            if (want)
            {
                var hid = new List<GameEntity>(s.Groups.Count);
                foreach (GameEntity g in s.Groups)
                {
                    if (!g.GetVisibilityExcludeParents()) continue;
                    g.SetVisibilityExcludeParents(false);
                    hid.Add(g);
                }
                s.MarginHid = hid;
                s.Shown = false;
                if (Gameplay.World.StreamFade.Standins) Gameplay.World.StreamFade.Show(s.Far);
                else s.Far.SetVisibilityExcludeParents(true);
                MarginHides++;
            }
            else
            {
                foreach (GameEntity g in s.MarginHid) g.SetVisibilityExcludeParents(true);
                s.MarginHid = null;
                s.Shown = true;
                if (s.Far != null)
                {
                    if (Gameplay.World.StreamFade.Standins) Gameplay.World.StreamFade.Hide(s.Far);
                    else s.Far.SetVisibilityExcludeParents(false);
                }
                MarginShows++;
            }
            MarginLast = s.Id;
            Log.Info($"settlement {s.Id}: {(want ? $"held by the margin, pieces hidden behind its stand-in ({angle:F0} deg off the camera's view)" : "pieces shown again")} at {d:F0} m " +
                     $"(stand-in {(s.Far == null ? "none" : s.ShellIn ? "far shell" : "map model")}; load radius {InOf(s):F0}, removed at {OutOf(s):F0}; stream_margin_standin_m {BattleSettings.StreamMarginStandinM:F0}; {MarginHides} hidden, {MarginShows} shown so far)");
        }

        /// <summary>carryshot: the whole settlement nearest to its margin swap (stream_margin_standin_m) that is within the given
        /// metres of it, with how many metres are left; null when none (or the switch is off).</summary>
        public static (string Id, Vec2 Centre, float Left)? MarginSoon(Vec2 at, float within)
        {
            var all = _current?._settlements;
            float m = BattleSettings.StreamMarginStandinM;
            if (all == null || m <= 0f) return null;
            (string, Vec2, float)? best = null;
            foreach (Settlement s in all.Values)
            {
                if (s.MarginHid != null || !s.Complete || s.Far == null || s.Kind == "tile" || s.Removing) continue;
                float left = InOf(s) + m - (s.Centre - at).Length;
                if (left > 0f && left <= within && (best == null || left < best.Value.Item3)) best = (s.Id, s.Centre, left);
            }
            return best;
        }

        /// <summary>The ride's "ridecarry" line (RideCarryRules): live units and those held only by the removal margin, from the
        /// loader's own records. A diagnostic, every 30 s of a ride: no scene walk.</summary>
        public string CarryLine(Vec2 at)
        {
            if (_settlements == null) return "ridecarry: no settlements";
            var units = new List<RideCarryRules.Unit>();
            foreach (Settlement s in _settlements.Values)
                if (s.Groups.Count > 0)
                    units.Add(new RideCarryRules.Unit { Id = s.Id, Tile = s.Kind == "tile", Dist = (s.Centre - at).Length, InM = InOf(s), Groups = s.Groups.Count, Hidden = s.MarginHid != null });
            return RideCarryRules.Line(units);
        }

        /// <summary>Positions of a settlement's props of the current state (peace/siege) whose prefab name matches.</summary>
        public List<Vec3> PropPositions(string settlementId, Func<string, bool> prefab)
        {
            var list = new List<Vec3>();
            if (_settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s))
            {
                return list;
            }
            var inv = CultureInfo.InvariantCulture;
            foreach (string[] f in s.Rows)
            {
                if (f[0] == "prefab" && InState(s, f) && prefab(f[1]))
                {
                    list.Add(new Vec3(float.Parse(f[2], inv), float.Parse(f[3], inv), float.Parse(f[4], inv)));
                }
            }
            return list;
        }

        /// <summary>Tests: no settlement is loading or removing pieces (the streaming queue is empty).</summary>
        public bool StreamingIdle => _settlements == null || _settlements.Values.All(s => !s.Removing && !(s.PieceNext >= 0 && !s.Complete));

        /// <summary>A settlement's prefab rows in its current state (peace or siege), with their world frames (axes as
        /// stored: scaled).</summary>
        public List<(string Prefab, MatrixFrame Frame)> PropFrames(string settlementId, Func<string, bool> prefab)
        {
            var list = new List<(string, MatrixFrame)>();
            if (_settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s)) return list;
            var inv = CultureInfo.InvariantCulture;
            float F(string[] f, int i) => float.Parse(f[i], inv);
            foreach (string[] f in s.Rows)
            {
                if (f.Length < 14 || f[0] != "prefab" || !InState(s, f) || !prefab(f[1])) continue;
                var m = new Mat3(new Vec3(F(f, 5), F(f, 6), F(f, 7)), new Vec3(F(f, 8), F(f, 9), F(f, 10)), new Vec3(F(f, 11), F(f, 12), F(f, 13)));
                list.Add((f[1], new MatrixFrame(m, new Vec3(F(f, 2), F(f, 3), F(f, 4)))));
            }
            return list;
        }

        /// <summary>Face id of a loaded settlement's bridge strip (the faces joining it to the countryside), else -1.</summary>
        public int BridgeFaceId(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) && s.NavLive != null ? s.BridgeFaceId : -1;

        public bool IsUnderSiege(string settlementId) => _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) && s.Siege;

        /// <summary>Peace -> siege: the gates close (their passage faces are disabled, so no agent paths through them)
        /// and the peacetime props make way for the siege props (barricades, ...). Siege -> peace reverses it.</summary>
        public void SetSiege(string settlementId, bool siege, bool gatesNow = true)
        {
            if (_settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s) || s.Siege == siege)
            {
                return;
            }
            s.Siege = siege;
            int removed = 0;
            if (s.Live != null)
            {
                var keep = new List<GameEntity>(s.Live.Count);
                var keepRow = new List<int>(s.Live.Count);
                for (int i = 0; i < s.Live.Count; i++)
                {
                    if (InState(s, s.Rows[s.LiveRow[i]]))
                    {
                        keep.Add(s.Live[i]);
                        keepRow.Add(s.LiveRow[i]);
                        continue;
                    }
                    s.Gates.RemoveAll(g => g.Entity == s.Live[i]);
                    s.Live[i].Remove(0);
                    s.LiveRows.Remove(s.LiveRow[i]);
                    removed++;
                }
                s.Live = keep;
                s.LiveRow = keepRow;
                s.Next = 0;   // the spawn pass adds the new state's props that are not live yet
            }
            if (gatesNow || !siege) SetGates(settlementId, !siege);   // else the gate guards shut them (SiegeTransition)
            Log.Info($"settlement {s.Id}: {(siege ? "SIEGE" : "peace")} -- {removed} props removed, gates {(siege ? (gatesNow ? "closed" : "left to the guards") : "open")}");
        }

        /// <summary>Gates of a loaded settlement: open or closed, with their passage faces following.</summary>
        public int SetGates(string settlementId, bool open) => SetGates(settlementId, open, true);

        /// <summary>Gates of a loaded settlement: open or closed; their passage faces follow only when faces is true (each
        /// face id switched walks the whole map's navmesh: ~0.6 s, two ids a settlement -- the curfew's dusk and dawn froze the
        /// game 1.2-1.4 s per gated settlement, performance run 2026-10-20 07:22).</summary>
        public int SetGates(string settlementId, bool open, bool faces)
        {
            if (_settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s))
            {
                return 0;
            }
            s.GatesOpen = open;
            if (faces) s.FacesOpen = open;
            foreach ((GameEntity _, CastleGate g) in s.Gates)
            {
                // We drive the gates: vanilla's auto-open (for the defending side only) also auto-closes them on
                // everyone else, which shut a peacetime gate in a traveller's face.
                NoAutoOpen(g);
                SwingGate(g, open);
            }
            if (faces) ApplyNavState(s);
            return s.Gates.Count;
        }

        /// <summary>Whether a settlement's passage faces match its doors.</summary>
        public bool FacesMatch(string settlementId) =>
            _settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s) || s.FacesOpen == s.GatesOpen;

        /// <summary>Whether a settlement's passage faces are on (agents may path through its gates).</summary>
        public bool FacesOpen(string settlementId) =>
            _settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s) || s.FacesOpen;

        /// <summary>A settlement's passage faces set (open: through the gates; one switch, ~1.2 s on the whole map).</summary>
        public void SetGateFaces(string settlementId, bool open)
        {
            if (_settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s) || s.FacesOpen == open) return;
            s.FacesOpen = open;
            ApplyNavState(s);
        }

        /// <summary>Diagnostics: each gate's state and agent-collider entities.</summary>
        public IEnumerable<string> GateReport(string settlementId)
        {
            if (_settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s)) yield break;
            var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            foreach ((GameEntity e, CastleGate g) in s.Gates)
            {
                var left = typeof(CastleGate).GetField("_agentColliderLeft", bf)?.GetValue(g) as GameEntity;
                var right = typeof(CastleGate).GetField("_agentColliderRight", bf)?.GetValue(g) as GameEntity;
                var door = typeof(CastleGate).GetField("_door", bf)?.GetValue(g);
                yield return $"gate {e.Name} at ({e.GlobalPosition.x:F0},{e.GlobalPosition.y:F0}) state={g.State} open={g.IsGateOpen} door={(door != null)} " +
                             $"agentColliders L={(left != null ? (left.HasBody() ? "body" : "nobody") : "none")} R={(right != null ? (right.HasBody() ? "body" : "nobody") : "none")}";
            }
        }

        /// <summary>Diagnostics: live settlement props whose world bounding box exceeds minSize metres.</summary>
        public IEnumerable<string> LargeProps(float minSize)
        {
            if (_settlements == null) yield break;
            foreach (Settlement s in _settlements.Values)
            {
                if (s.Live == null) continue;
                for (int i = 0; i < s.Live.Count; i++)
                {
                    GameEntity e = s.Live[i];
                    Vec3 size = e.GlobalBoxMax - e.GlobalBoxMin;
                    if (Math.Max(size.x, Math.Max(size.y, size.z)) > minSize)
                    {
                        string[] row = s.Rows[s.LiveRow[i]];
                        yield return $"{s.Id}: {row[0]} {row[1]} at ({row[2]},{row[3]},{row[4]}) box {size.x:F0} x {size.y:F0} x {size.z:F0} m";
                    }
                }
            }
        }

        /// <summary>Gate positions (world) of a live settlement, from its spawned CastleGate entities.</summary>
        public List<Vec3> GatePositions(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s)
                ? s.Gates.Select(g => g.Entity.GlobalPosition).ToList() : new List<Vec3>();

        /// <summary>Test: the settlement's navmesh pieces are all imported (or it has none: baked into the scene).</summary>
        public bool NavLoaded(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) && (s.NavPrefabs.Count == 0 || s.NavLive != null && s.NavNext >= s.NavPrefabs.Count);

        /// <summary>Gameplay/World/WorldLoadGate (load_hold): of the streamed units within <paramref name="radius"/> of <paramref name="at"/> and inside their
        /// own load radius (those the loader will bring in), how many are not yet wholly in; <paramref name="first"/> is the nearest of them. -1 before
        /// the loader has read its units. (Called once a frame while the loading screen is up, and not after.)</summary>
        public int NotYetIn(Vec2 at, float radius, out int within, out string first)
        {
            within = 0;
            first = null;
            if (_settlements == null) return -1;
            int left = 0;
            float best = float.MaxValue;
            Settlement nearest = null;
            foreach (Settlement s in _settlements.Values)
            {
                if (s.Pieces == null || Gameplay.World.WorldHealth.SettlementFailed(s.Id)) continue;
                float d = (s.Centre - at).Length;
                if (d > radius || d >= InOf(s)) continue;
                within++;
                if (s.Complete) continue;
                left++;
                if (d < best) { best = d; nearest = s; }
            }
            if (nearest != null)
                first = $"{nearest.Id} {(nearest.PieceNext >= 0 ? $"{nearest.PieceNext}/{nearest.Pieces.Count} pieces" : nearest.Unpack != null && !nearest.Unpack.IsCompleted ? "unpacking" : "not started")}, {best:F0} m";
            return left;
        }

        /// <summary>Test: every streamed piece of the settlement is in the world.</summary>
        public bool StreamComplete(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) && s.Complete;

        /// <summary>Is this id one of the world's settlements (or tiles)?</summary>
        public bool Knows(string settlementId) => _settlements != null && _settlements.ContainsKey(settlementId);

        /// <summary>Test: the entities of a streamed settlement's pieces (children of its piece groups).</summary>
        public List<GameEntity> StreamedEntities(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s)
                ? s.Groups.SelectMany(g => g.GetChildren()).ToList() : new List<GameEntity>();

        /// <summary>Test ("mocensus", scratch_skip_oninit's census): the script components of the given classes under each
        /// settlement's piece copies (its Groups, in load order), as (settlement, copy index, copy name, class -> count) for
        /// every copy holding any, so two arms that loaded the same pieces diff piece by piece.</summary>
        public List<(string Settlement, int Index, string Name, Dictionary<string, int> Counts)> ScriptTally(ICollection<string> classes)
        {
            var rows = new List<(string, int, string, Dictionary<string, int>)>();
            if (_settlements == null) return rows;
            foreach (Settlement s in _settlements.Values.OrderBy(x => x.Id, StringComparer.Ordinal))
            {
                for (int i = 0; i < s.Groups.Count; i++)
                {
                    GameEntity g = s.Groups[i];
                    if (g == null || g.Scene == null) continue;
                    var tree = new List<GameEntity>();
                    g.GetChildrenRecursive(ref tree);
                    tree.Add(g);
                    Dictionary<string, int> counts = null;
                    foreach (GameEntity e in tree)
                        foreach (ScriptComponentBehavior c in e.GetScriptComponents())
                        {
                            if (c == null) continue;
                            string k = c.GetType().Name;
                            if (!classes.Contains(k)) continue;
                            counts ??= new Dictionary<string, int>();
                            counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1;
                        }
                    if (counts != null) rows.Add((s.Id, i, g.Name, counts));
                }
            }
            return rows;
        }

        public Vec2 Centre(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) ? s.Centre : Vec2.Invalid;

        /// <summary>A settlement's footprint radius (tsv column 7), or 0 when unknown.</summary>
        public float RadiusOf(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) ? s.Radius : 0f;

        public int GateCount(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) ? s.Gates.Count : 0;

        /// <summary>Routines (CurfewGates): the loaded settlements that have gates in the world.</summary>
        public IEnumerable<string> GatedSettlements() =>
            _settlements == null ? Enumerable.Empty<string>() : _settlements.Values.Where(s => s.Gates.Count > 0).Select(s => s.Id).ToList();

        public bool GatesOpen(string settlementId) =>
            _settlements == null || !_settlements.TryGetValue(settlementId, out Settlement s) || s.GatesOpen;

        /// <summary>The loader's siege state for a settlement (its gates are the siege's then).</summary>
        public bool InSiegeState(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s) && s.Siege;

        /// <summary>Runtime ids of a settlement's gate passage faces (enabled while the gates are open).</summary>
        public IEnumerable<int> GatePassageFaceIds(string settlementId) =>
            _settlements != null && _settlements.TryGetValue(settlementId, out Settlement s)
                ? s.SpecialFaces.Where(kv => s.GatePassage.Contains(kv.Key)).SelectMany(kv => kv.Value) : Enumerable.Empty<int>();

        /// <summary>Scripted faces: gate passages follow the gates, faces disabled-on-open the opposite, and ladder /
        /// siege-tower faces stay off (no siege machines stand there to make them reachable).</summary>
        private void ApplyNavState(Settlement s)
        {
            foreach (KeyValuePair<int, List<int>> kv in s.SpecialFaces)
            {
                bool enabled = s.GatePassage.Contains(kv.Key) ? s.FacesOpen : s.GateDisableOnOpen.Contains(kv.Key) && !s.FacesOpen;
                foreach (int id in kv.Value)
                {
                    int n = Mission.Scene.SetAbilityOfFacesWithId(id, enabled);
                    if (s.GatePassage.Contains(kv.Key) || s.GateDisableOnOpen.Contains(kv.Key))
                    {
                        Log.Info($"settlement {s.Id}: gate face id {kv.Key} (runtime {id}) -> {(enabled ? "on" : "off")}, {n} faces");
                    }
                }
            }
        }

        private static readonly System.Reflection.MethodInfo UpdateDoorBodiesMethod =
            typeof(CastleGate).GetMethod("UpdateDoorBodies", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        private static readonly System.Reflection.FieldInfo GateDoor = typeof(CastleGate).GetField("_door", Any);
        private static readonly System.Reflection.FieldInfo GateSkeleton = typeof(CastleGate).GetField("_doorSkeleton", Any);
        private static readonly System.Reflection.FieldInfo GatePlank = typeof(CastleGate).GetField("_plank", Any);
        private static readonly System.Reflection.FieldInfo GateOpening = typeof(CastleGate).GetField("_openingAnimationIndex", Any);
        private static readonly System.Reflection.FieldInfo GateClosing = typeof(CastleGate).GetField("_closingAnimationIndex", Any);
        private static readonly System.Reflection.PropertyInfo GateState = typeof(CastleGate).GetProperty("State", Any);

        /// <summary>Open / close a gate: the door animation, and its collision bodies right away (the gate's own tick,
        /// which moves them as the doors swing, does not run for gates spawned into a running mission).
        /// What CastleGate.OpenDoor / CloseDoor do, minus their navmesh switching: our gates point it at an id with no
        /// faces (ApplyNavState switches the real passage faces), yet each Scene.SetAbilityOfFacesWithId still walks
        /// the whole navmesh -- 3.5M faces on the whole map, 60-85 ms for a piece with a gate (two or three calls per
        /// gate). Stream option "gatenav": the game's own calls (A/B tests).</summary>
        private static void SwingGate(CastleGate g, bool open)
        {
            if (StreamOption("gatenav") || GateDoor == null || GateSkeleton == null || GateState == null)
            {
                if (open) g.OpenDoor(); else g.CloseDoor();
            }
            else if (!g.IsDisabled)
            {
                var door = (SynchedMissionObject)GateDoor.GetValue(g);
                var skeleton = (Skeleton)GateSkeleton.GetValue(g);
                int opening = (int)GateOpening.GetValue(g), closing = (int)GateClosing.GetValue(g);
                GateState.SetValue(g, open ? CastleGate.GateState.Open : CastleGate.GateState.Closed);
                if (door != null && skeleton != null)
                {
                    int was = skeleton.GetAnimationIndexAtChannel(0);
                    float progress = skeleton.GetAnimationParameterAtChannel(0);
                    door.SetAnimationAtChannelSynched(open ? opening : closing, 0);
                    if (was == (open ? closing : opening)) door.SetAnimationChannelParameterSynched(0, 1f - progress);
                }
                if (open) ((SynchedMissionObject)GatePlank?.GetValue(g))?.SetVisibleSynched(false);
            }
            UpdateDoorBodiesMethod?.Invoke(g, new object[] { open });
        }

        /// <summary>CastleGate.SetAutoOpenState(false) without its navmesh switching (see SwingGate).</summary>
        private static void NoAutoOpen(CastleGate g)
        {
            if (StreamOption("gatenav")) g.SetAutoOpenState(false);
            else g.AutoOpen = false;
        }

        /// <summary>A gate's own navmesh switching points at no faces (GateFaceRules): its first tick as an open gate, its
        /// start-up and its door calls would each walk every face of the world (gate_no_face_scan).</summary>
        private static void GateFaces(Settlement s, CastleGate gate)
        {
            Gameplay.Naval.ShipNavmeshFaces.Walks.Place = s.Id;
            bool on = BattleSettings.GateNoFaceScan;
            gate.NavigationMeshId = GateFaceRules.Unused;
            gate.NavigationMeshIdToDisableOnOpen = GateFaceRules.DisableOnOpen(on);
            if (on && (!Gameplay.Naval.ShipNavmeshFaces.Applied || GateFaceRules.WalksForNothing(true, gate.NavigationMeshId, gate.NavigationMeshIdToDisableOnOpen)) && _gateFaceWarnings++ < 5)
                Log.Info($"settlement {s.Id}: GATE FACES: a gate carries ids {gate.NavigationMeshId} / {gate.NavigationMeshIdToDisableOnOpen} that make the engine walk the whole navmesh (face patch {(Gameplay.Naval.ShipNavmeshFaces.Applied ? "in" : "NOT in")})");
        }

        private static int _gateFaceWarnings;

        /// <summary>A gate prefab spawned into the live mission: its CastleGate script is brought up (the scene's own
        /// gates get this at mission start) and set to the settlement's state. The gate's own navmesh switching is
        /// pointed at an id with no faces: its passage faces live in our navmesh pieces under runtime ids, which
        /// ApplyNavState switches instead.</summary>
        private void InitGate(Settlement s, GameEntity e)
        {
            try
            {
                CastleGate gate = e.GetFirstScriptOfType<CastleGate>();
                if (gate == null)
                {
                    return;
                }
                GateFaces(s, gate);
                e.CallScriptCallbacks(true);
                typeof(CastleGate).GetMethod("AfterMissionStart", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(gate, null);
                NoAutoOpen(gate);
                SwingGate(gate, s.GatesOpen);
                s.Gates.Add((e, gate));
                if (GatesInitialised++ < 3)
                {
                    Log.Info($"settlement {s.Id}: gate {e.Name} live (open={s.GatesOpen})");
                }
            }
            catch (Exception ex)
            {
                Log.Info($"settlement {s.Id}: gate {e.Name} init failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Shows or hides a baked settlement group. Groups baked "visible only when editing" (build option
        /// --load-near) are not loaded by a scene that skips invisible entities (XmlPoolPatch, load_near.txt): their meshes,
        /// textures and bodies stay on disk until the player first comes within sight.</summary>
        private static void ShowGroup(GameEntity g, bool show)
        {
            EntityVisibilityFlags f = g.EntityVisibilityFlags;
            EntityVisibilityFlags want = show ? f & ~EntityVisibilityFlags.VisibleOnlyWhenEditing : f;
            if (want != f) g.EntityVisibilityFlags = want;
            g.SetVisibilityExcludeParents(show);
        }

        private void Init()
        {
            SettlementsIn = 0;
            _settlements = new Dictionary<string, Settlement>();
            var inv = CultureInfo.InvariantCulture;
            string centres = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
            string props = Path.Combine(WorldData.Root, $"native_props_{Mission.SceneName}.tsv");
            if (!File.Exists(centres) || !File.Exists(props))
            {
                return;
            }
            foreach (string line in File.ReadAllLines(centres))
            {
                string[] f = line.Split('\t');
                if (f.Length >= 4)
                {
                    var st = new Settlement { Id = f[0], Kind = f[1], Centre = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv)) };
                    if (f.Length > 6) float.TryParse(f[6], NumberStyles.Float, inv, out st.Radius);
                    st.Outer = f.Length > 7 && float.TryParse(f[7], NumberStyles.Float, inv, out float outer) ? outer : st.Radius;
                    st.Look = Gameplay.World.SceneLook.FromRow(f);
                    if (f.Length > 15 && float.TryParse(f[15], NumberStyles.Float, inv, out float dz)) st.Dz = dz;
                    _settlements[f[0]] = st;
                }
            }
            int rows = 0;
            // Debug switch: a debug_no_props.txt in the module folder leaves every settlement's props out.
            bool noProps = File.Exists(Path.Combine(WorldData.Root, "debug_no_props.txt"));
            if (!noProps) rows = IndexRows(props);
            // Index: id, tiles, has bridge, scripted faces (tile:local=authored,...;...), gates (passage/disableOnOpen,...)
            string navIndex = Path.Combine(WorldData.Root, $"native_settlement_nav_{Mission.SceneName}.tsv");
            int navPieces = 0;
            if (File.Exists(navIndex))
            {
                foreach (string line in File.ReadAllLines(navIndex))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 3 || !_settlements.TryGetValue(f[0], out Settlement s))
                    {
                        continue;
                    }
                    foreach (string suffix in f[1].Split(';'))
                    {
                        if (suffix.Length > 0) s.NavPrefabs.Add($"cwe_s_{s.Id}_{suffix}");
                    }
                    s.HasBridge = f[2] == "1";
                    if (s.HasBridge) s.NavPrefabs.Add($"cwe_b_{s.Id}");
                    navPieces += s.NavPrefabs.Count;
                    if (f.Length > 3)
                    {
                        foreach (string piece in f[3].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] kv = piece.Split(':');
                            var map = new Dictionary<int, int>();
                            foreach (string pair in kv[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                string[] p = pair.Split('=');
                                map[int.Parse(p[0])] = int.Parse(p[1]);
                            }
                            if (kv[0] == "static")
                            {
                                // Baked into the scene's static navmesh: the face ids are final.
                                foreach (KeyValuePair<int, int> fa in map)
                                {
                                    if (!s.SpecialFaces.TryGetValue(fa.Value, out List<int> ids)) s.SpecialFaces[fa.Value] = ids = new List<int>();
                                    ids.Add(fa.Key);
                                }
                                continue;
                            }
                            s.PieceSpecials[$"cwe_s_{s.Id}_{kv[0]}"] = map;
                        }
                    }
                    if (f.Length > 4)
                    {
                        foreach (string g in f[4].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] p = g.Split('/');
                            s.GatePassage.Add(int.Parse(p[0]));
                            if (p.Length > 1) s.GateDisableOnOpen.Add(int.Parse(p[1]));
                        }
                    }
                }
            }
            // Static navmesh: only gate passage faces are scripted, enabled (= open) by default -- nothing to switch now
            // (each SetAbilityOfFacesWithId scans every face of the scene, ~0.4 s here).
            if (File.Exists(Path.Combine(WorldData.Root, $"native_baked_{Mission.SceneName}.txt")))
            {
                AdoptBaked();
            }
            if (BattleSettings.ScratchSkipOnInit) Gameplay.Patches.ScratchOnInit.Patch();   // the scratch reads skip their script OnInit (only with the switch on)
            if (BattleSettings.ScriptListTrace) Gameplay.Patches.ScriptListTrace.Patch();   // diagnostic: the scratch drop's tick-list removals
            if (BattleSettings.EditorListSkip) { Gameplay.Patches.EditorListSkip.Patch(); Log.Info("settlements: editor_list_skip " + Gameplay.Patches.EditorListSkip.Status); }
            if (BattleSettings.CampaignTraceMs > 0f) Gameplay.Patches.CampaignTrace.Patch();   // diagnostic: the campaign tick's spike frames
            if (BattleSettings.SaveTrace) Gameplay.Patches.SaveTrace.Patch();   // diagnostic: a save's split (the autosave freeze)
            if (BattleSettings.BattleWarmup > 0) Gameplay.Patches.BattleWarmup.Run();   // the battle-end code compiled now, under the loading screen
            if (BattleSettings.FrontierFortsAtLoad) Gameplay.Wilderness.FrontierBehavior.Instance?.GarrisonAtStart();
            if (BattleSettings.ScratchDropSkipUnlist) Gameplay.Patches.ScratchUnlist.Patch();   // the drop's scratch objects skip the mission lists' scans
            if (BattleSettings.ReadPoolReuse) { ReadPoolReuse.Install(); Log.Info("settlements: read_pool_reuse " + ReadPoolReuse.Status); }
            int scripted = _settlements.Values.Sum(s => s.SpecialFaces.Count);
            Log.Info($"settlements: {_settlements.Count} in {Mission.SceneName}, {rows} entities, {navPieces} navmesh pieces " +
                     $"({scripted} scripted static face ids), streamed within {LoadRadius:F0} m; siege_rows_skip_streamed {(SiegeRowsSkipStreamed ? 1 : 0)}; " +
                     $"scratch_skip_oninit {(BattleSettings.ScratchSkipOnInit ? (Gameplay.Patches.ScratchOnInit.Patched ? "1" : "1 (NOT PATCHED)") : "0")}");
        }

        /// <summary>Baked scene: each settlement's entities sit under its cwe_set_&lt;id&gt; entity. They become the
        /// settlement's live props (matched to their rows by prefab and position, so a siege can swap the peacetime-only
        /// ones out), and its gates are taken over.</summary>
        private void AdoptBaked()
        {
            Baked = true;
            int matched = 0, total = 0, gates = 0;
            foreach (Settlement s in _settlements.Values)
            {
                s.Live = new List<GameEntity>();
                s.LiveRow = new List<int>();
                s.LiveRows = new HashSet<int>();
                s.Next = s.RowCount;
                // (Its navmesh pieces stay: native_settlement_nav_<scene>.tsv lists them only when the build kept the
                // settlement navmesh out of the scene's static one -- the lean whole-map build does.)
                // The settlement's prefab instance, plus (cwe_setx_) the props whose prefabs only exist in asset
                // packages: those cannot sit in a prefab file, so the scene holds them directly.
                var children = new List<GameEntity>();
                foreach (string groupName in new[] { "cwe_set_" + s.Id, "cwe_setx_" + s.Id })
                {
                    GameEntity group = Mission.Scene.FindEntityWithName(groupName);
                    if (group == null) continue;
                    children.AddRange(group.GetChildren());
                    s.Groups.Add(group);
                    ShowGroup(group, false);                    // hidden until the player comes near
                    s.Shown = false;
                }
                s.Far = Mission.Scene.FindEntityWithName("cwe_far_" + s.Id);
                s.Far?.SetVisibilityExcludeParents(!s.Shown);
                if (children.Count == 0)
                {
                    continue;
                }
                (int t, int m, int g) = AdoptChildren(s, children, true);
                total += t; matched += m; gates += g;
            }
            Log.Info($"settlements: baked into the scene -- {total} settlement entities, {matched} matched to prop rows, {gates} gates taken over");
            // Streamed world: the settlements' piece scenes (none of them is in the scene yet).
            string manifest = Path.Combine(WorldData.Root, $"native_stream_{Mission.SceneName}.tsv");
            if (File.Exists(manifest))
            {
                var inv = CultureInfo.InvariantCulture;
                int pieces = 0, tiles = 0;
                foreach (string line in File.ReadAllLines(manifest))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 5) continue;
                    if (!_settlements.TryGetValue(f[0], out Settlement s))
                    {
                        // A battle tile's props (stream_settlements.py --tile-stream): streamed as a unit of its own, a
                        // settlement with no rows, gates or navmesh, centred on its pieces. Never one of LiveSettlements.
                        // A city cell ("city_*", the builder's district cells: CITIES_1200 4.5 step 6): the same, with radii of its own.
                        bool cell = BattleSettings.CityDistricts && f[0].StartsWith("city_", StringComparison.Ordinal);
                        if (cell && !BattleSettings.CityDistrictsShown(CityOfCell(f[0]))) continue;   // city_districts_at
                        if (!cell && !f[0].StartsWith("tile_", StringComparison.Ordinal)) continue;
                        if (!BattleSettings.RockPilot && f[0].StartsWith("tile_k", StringComparison.Ordinal)) continue;   // the rock pilot off
                        if (!BattleSettings.FloraCells && (f[0].StartsWith("tile_fn", StringComparison.Ordinal) || f[0].StartsWith("tile_ff", StringComparison.Ordinal))) continue;   // flora cells off
                        _settlements[f[0]] = s = new Settlement { Id = f[0], Kind = "tile", Cell = cell, Live = new List<GameEntity>(), LiveRow = new List<int>(), LiveRows = new HashSet<int>() };
                        tiles++;
                    }
                    if (s.Pieces == null) s.Pieces = new List<(string, string, Vec2)>();
                    s.Pieces.Add((f[1], f[2], new Vec2(float.Parse(f[3], inv), float.Parse(f[4], inv))));
                    pieces++;
                }
                foreach (Settlement s in _settlements.Values)
                {
                    if (s.Pieces == null) continue;
                    if (s.Kind == "tile")
                    {
                        Vec2 sum = Vec2.Zero;
                        foreach ((string _, string _, Vec2 at) in s.Pieces) sum += at;
                        s.Centre = sum * (1f / s.Pieces.Count);
                    }
                    s.Shown = false;
                    s.Far?.SetVisibilityExcludeParents(true);   // the stand-in until every piece is in
                    // Row index + peacetime rows: built when the settlement starts loading (its rows are read then).
                }
                Streamed = true;
                string packs = Path.Combine(WorldData.Root, "StreamPacks", Mission.SceneName);
                if (Directory.Exists(packs))
                {
                    _packDir = packs;
                    // Pieces are unpacked into the RUNNING module's SceneObj and read by its name: a runtime-written scene
                    // is only found by module, and the world data module may not be loaded (the agent tests run a copy
                    // of this module that reads its world from the main one -- reading by the unloaded module's name
                    // crashed the engine, Native+0x71D3A0).
                    _pieceObj = Path.Combine(ModulePaths.Own, "SceneObj");
                    _dataModule = Path.GetFileName(ModulePaths.Own.TrimEnd('\\', '/'));
                    Directory.CreateDirectory(_pieceObj);
                    // Piece folders left by an earlier run (a crash) go first; every unpack waits for this. The build's own
                    // folders stay: the prewarm scene and the far shells' chunks (<scene>__<id>__farNN, written by
                    // stream_settlements.py into SceneObj, never in a pack). Deleting those at the first start after a build
                    // left native_far_shells_<scene>.tsv naming missing scenes; FarShells then opened one and the engine's
                    // xml loader crashed (Native+0x71D3A0, perf lane 2026-10-26 13:00).
                    _cleanup = System.Threading.Tasks.Task.Run(() => DeleteFolders(Directory.GetDirectories(_pieceObj, Mission.SceneName + "__*")
                        .Where(d => !d.EndsWith("__prewarm") && !IsFarShellFolder(d)).ToList()));
                    Log.Info($"settlements: packed world -- pieces unpacked from {packs} as settlements come within {StreamIn + UnpackAhead:F0} m");
                }
                FloraRegionsInit();
                Prewarm();
                if (_floraDir != null) Prewarm(FloraPrewarmScene());
                // A piece's first use of a mesh or texture must not stall the frame: let rendering go on while the
                // engine finishes loading it (the piece appears a moment later, ~2.5 km away).
                Mission.Scene.SetDoNotWaitForLoadingStatesToRender(true);
                Log.Info($"settlements: streamed -- {pieces} piece scenes for {_settlements.Values.Count(x => x.Pieces != null) - tiles} settlements and {tiles} battle tiles, " +
                         $"loaded within {StreamIn:F0} m ({StreamBudgetMs} ms per frame), removed beyond {StreamOut:F0} m");
            }
        }

        /// <summary>Reads the world's prewarm scene (stream_settlements.py: one bare copy of every distinct mesh / body /
        /// occluder / decal entity the settlement pieces use) once, as the mission starts, and drops it again: the
        /// resources stay in the engine's caches, so no streamed piece pays a first-time load (up to 150 ms a piece).</summary>
        private void Prewarm(string scene = null)
        {
            string name = scene ?? $"{Mission.SceneName}__prewarm";
            if (StreamOption("noprewarm") || !File.Exists(Path.Combine(WorldData.Root, "SceneObj", name, "scene.xscene"))) return;
            try
            {
                long before = PrivateMb();
                var w = System.Diagnostics.Stopwatch.StartNew();
                Scene scratch = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_prewarm");
                var counts = MissionObjectCounts();
                var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
                scratch.Read(name, ref init);
                long readMs = w.ElapsedMilliseconds;
                // Reading alone loads nothing (the world renders without waiting for loads): force every mesh and
                // texture of the prewarm scene in, and every physics body the pieces name (cooked once, then cached).
                scratch.ForceLoadResources(true);
                scratch.PreloadForRendering();
                long meshMs = w.ElapsedMilliseconds;
                if (StreamOption("prewarmcheck")) RecordPrewarm(scratch);   // flicker lane: do the pieces' meshes and materials all come from here?
                var bodies = new HashSet<string>();
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                             File.ReadAllText(Path.Combine(WorldData.Root, "SceneObj", name, "scene.xscene")), "<physics shape=\"([^\"]+)\""))
                {
                    bodies.Add(m.Groups[1].Value);
                }
                foreach (string body in bodies) PhysicsShape.AddPreloadQueueWithName(body, new Vec3(1f, 1f, 1f));
                if (scene == null && BattleSettings.PrewarmPrefabBodies) PrefabBodies(bodies);
                PhysicsShape.ProcessPreloadQueue();
                long bodyMs = w.ElapsedMilliseconds;
                PurgeMissionObjects(scratch, counts.All, counts.Active);
                scratch.ClearAll();
                scratch.ManualInvalidate();
                Log.Info($"settlements: prewarmed every piece resource -- read {readMs} ms, meshes and textures {meshMs - readMs} ms, " +
                         $"{bodies.Count} physics bodies {bodyMs - meshMs} ms, drop {w.ElapsedMilliseconds - bodyMs} ms; private {before} -> {PrivateMb()} MB");
            }
            catch (Exception e)
            {
                Log.Info($"settlements: prewarm failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>prewarm_prefab_bodies (D055 b, PrewarmBodiesRules): queues the physics shapes of every prefab the world's packs
        /// place that the prewarm scene does not already name. The xml and pack reads run on pool threads; the main thread (still
        /// under the loading screen) waits for them and queues the names. The caller's ProcessPreloadQueue loads them.</summary>
        private void PrefabBodies(HashSet<string> already)
        {
            if (_packDir == null || !Directory.Exists(_packDir)) { Log.Info("settlements: prefab bodies -- not a packed world, nothing queued"); return; }
            try
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                string modules = Path.GetDirectoryName(ModulePaths.Own.TrimEnd('\\', '/'));
                string[] names = TaleWorlds.Engine.Utilities.GetModulesNames();
                // One task a module (its files in order), merged in load order: the first definition of a name wins.
                var perModule = names.Select(m => System.Threading.Tasks.Task.Run(() =>
                {
                    var d = new Dictionary<string, PrewarmBodiesRules.Def>();
                    string dir = Path.Combine(modules, m, "Prefabs");
                    if (!Directory.Exists(dir)) return d;
                    foreach (string f in Directory.EnumerateFiles(dir, "*.xml", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        try { using (var sr = new StreamReader(f)) PrewarmBodiesRules.ReadDefs(sr, d); }
                        catch (Exception e) { Log.Info($"settlements: prefab bodies -- {m}\\{Path.GetFileName(f)} unreadable: {e.Message}"); }
                    }
                    return d;
                })).ToArray();
                var packs = Directory.GetFiles(_packDir, "*.pack");
                var placed = new HashSet<string>();
                System.Threading.Tasks.Parallel.ForEach(packs, () => new HashSet<string>(), (f, _, local) =>
                {
                    try { PrewarmBodiesRules.AddPlaced(File.ReadAllText(f), local); } catch (IOException) { }
                    return local;
                }, local => { lock (placed) placed.UnionWith(local); });
                var defs = new Dictionary<string, PrewarmBodiesRules.Def>();
                foreach (var t in perModule)
                {
                    foreach (var kv in t.Result) if (!defs.ContainsKey(kv.Key)) defs[kv.Key] = kv.Value;
                }
                long readMs = w.ElapsedMilliseconds;
                List<string> missing = PrewarmBodiesRules.Missing(defs, placed, already, out int unknown);
                foreach (string s in missing) PhysicsShape.AddPreloadQueueWithName(s, new Vec3(1f, 1f, 1f));
                Log.Info($"settlements: prefab bodies -- {placed.Count} prefabs placed in {packs.Length} packs ({unknown} defined in no Prefabs xml), " +
                         $"{defs.Count} definitions in {names.Length} modules; {missing.Count} shapes not in the prewarm scene queued " +
                         $"(reads {readMs} ms, all {w.ElapsedMilliseconds} ms; prewarm_prefab_bodies)");
            }
            catch (Exception e)
            {
                Log.Info($"settlements: prefab bodies failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Takes over a settlement's entities (baked group children, or a freshly loaded piece's): each is
        /// matched to its prop row by prefab and position (so a siege can swap the peacetime-only ones out), and its
        /// gates are taken over. first = also build the row index and mark every peacetime row present.</summary>
        private (int Total, int Matched, int Gates) AdoptChildren(Settlement s, List<GameEntity> children, bool first)
        {
            int matched = 0, total = 0, gates = 0;
            if (first || s.RowIndex == null)
            {
                s.RowIndex = new Dictionary<string, int>();
                var inv = CultureInfo.InvariantCulture;
                for (int i = 0; i < s.Rows.Count; i++)
                {
                    string[] f = s.Rows[i];
                    s.RowIndex[RowKey(f[0] == "prefab" ? f[1] : "", float.Parse(f[2], inv), float.Parse(f[3], inv))] = i;
                }
                // Every peacetime row counts as present (baked), matched or not: only siege-only rows are ever spawned.
                for (int i = 0; i < s.Rows.Count; i++)
                {
                    if ((s.Rows[i].Length > 16 ? s.Rows[i][16] : "cs").IndexOf('c') >= 0) s.LiveRows.Add(i);
                }
            }
            foreach (GameEntity e in children)
            {
                total++;
                Vec3 p = e.GlobalPosition;
                if (s.RowIndex.TryGetValue(RowKey(e.GetPrefabName() ?? "", p.x, p.y), out int r) || s.RowIndex.TryGetValue(RowKey("", p.x, p.y), out r))
                {
                    matched++;
                    s.Live.Add(e);
                    s.LiveRow.Add(r);
                }
                var found = new List<GameEntity>();
                e.GetChildrenRecursive(ref found);
                found.Add(e);
                foreach (GameEntity g in found)
                {
                    CastleGate gate = g.GetFirstScriptOfType<CastleGate>();
                    if (gate == null) continue;
                    GateFaces(s, gate);
                    NoAutoOpen(gate);
                    SwingGate(gate, first ? true : s.GatesOpen);
                    s.Gates.Add((g, gate));
                    gates++;
                }
            }
            return (total, matched, gates);
        }

        /// <summary>This frame's streaming budget: the frame governor's grant (tests' onebatch / budget50 and frame_governor=0:
        /// the fixed stream_budget_ms).</summary>
        private double _budget;
        /// <summary>A piece's usual read + copy time (ms, a running mean): the governor's estimate for the next one.</summary>
        private double _pieceMs = 6.0;
        /// <summary>The loader's whole step on a frame that reads a piece (ms, a running mean): stream_far_gap_frames' room test (D160).</summary>
        private double _pieceStepMs = 9.0;
        /// <summary>Frames a far unit has waited since its last far read (stream_far_gap_frames).</summary>
        private int _farSince;
        /// <summary>Far pieces read on a frame with room for them, and those read because the wait ran out (stream_far_gap_frames).</summary>
        public static int FarOnRoom, FarForced;
        private static bool Governed => Gameplay.World.FrameGovernor.On && !StreamOption("onebatch") && !StreamOption("budget50");

        /// <summary>Streamed world, every frame: removes the pieces of settlements beyond StreamOut, then loads pieces
        /// of the nearest incomplete settlement within StreamIn (nearest pieces first) -- within the frame governor's grant
        /// but never less than stream_budget_ms, at least one piece a frame while one is due.</summary>
        private void StreamStep(Vec2 player)
        {
            _streamClock.Restart();
            _working = null;
            _budget = Governed ? Gameplay.World.FrameGovernor.Grant(Gameplay.World.FrameGovernor.Slice.Settlements) : StreamBudgetMs;
            StreamedThisFrame = false;
            _player = player;
            PhysxShapeSets.Sweep(Mission?.Scene);   // physx_uncached_sets: shape sets no actor uses any more are released
            PhysicsLaterStep();
            // City cells near enough for bodies: theirs join the deferred queue (city_cell_physics_m).
            if (_farBodyCells.Count > 0)
            {
                foreach (Settlement c in _farBodyCells.ToList())
                {
                    if ((c.Centre - player).Length > BattleSettings.CityCellPhysicsM) continue;
                    if (c.BodiesFar != null) foreach (GameEntity e in c.BodiesFar) { _bodiesLater.Enqueue(e); _settlementBodiesLater.Add(e); }
                    c.BodiesFar = null;
                    _farBodyCells.Remove(c);
                }
            }
            if (BattleSettings.CityClutterM > 0f) Gameplay.World.CityClutter.Tick(player);
            Gameplay.World.CropCalendar.Tick();   // the fields turn with the season (crop_calendar)
            // Idle: a full step that found nothing to load, remove or unpack settles every unit for where the player
            // stood; the next is due once the player has moved IdleMove (or after IdleRecheck, for state changed from
            // outside: sieges, interiors). Walking all 1,219 units twice a frame cost ~0.2 ms standing still.
            _lastFrameMs = (float)_frameClock.Elapsed.TotalMilliseconds;
            _idleFor += Mission.Current?.Scene != null ? (float)_frameClock.Elapsed.TotalSeconds : 0f;
            _frameClock.Restart();
            FloraRegionsTick(player);   // the map-wide flora cells round the player join and leave the units (may end the idle)
            if (_idle && _bodiesLater.Count == 0 && (player - _idleAt).Length < IdleMove && _idleFor < IdleRecheck) return;
            _idle = false;
            Gameplay.World.FrameGovernor.Want(Gameplay.World.FrameGovernor.Slice.Settlements, BattleSettings.StreamBudgetMs);
            bool busy = _bodiesLater.Count > 0;
            int removed = 0;   // pieces removed this frame, over all settlements
            foreach (Settlement s in _settlements.Values)
            {
                if (s.Pieces == null || Gameplay.World.WorldHealth.SettlementFailed(s.Id)) continue;
                if (s.Groups.Count == 0 && s.PieceNext < 0)
                {
                    // Unpacked ahead (within StreamIn + UnpackAhead) but never loaded -- the player skirted it: its piece
                    // folders and prepared rows went nowhere and stayed for the session. Released once out of range.
                    if (_packDir != null && s.Unpacked && (s.Centre - player).Length > OutOf(s))
                    {
                        StartDelete(s);
                        s.ReleaseRows();
                    }
                    continue;
                }
                // A removal under way finishes even if the player turned back within StreamOut: stopped half way, its
                // leftover pieces stayed for good and the next load put every piece in again on top of them.
                if ((s.Centre - player).Length <= OutOf(s) && !s.Removing)
                {
                    MarginStandIn(s, (s.Centre - player).Length);
                    continue;
                }
                busy = true;
                if (s.PieceNext >= 0 || s.Complete)
                {
                    s.PieceNext = -1;
                    s.Complete = false;
                    s.PhysicsLater = null;
                    s.BodiesFar = null;
                    _farBodyCells.Remove(s);
                    s.Gates.Clear();
                    s.Live.Clear();
                    s.LiveRow.Clear();
                    if (Gameplay.PopIn.PopLog.On) Gameplay.PopIn.PopLog.Entity("stand-in", true, s.Far, 20f, Gameplay.World.StreamFade.Standins ? BattleSettings.FadeSeconds : 0f);   // (the pop-in gate)
                    if (Gameplay.World.StreamFade.Standins) Gameplay.World.StreamFade.Show(s.Far);   // back in as its pieces go
                    else s.Far?.SetVisibilityExcludeParents(true);
                    s.Shown = false;
                    s.MarginHid = null;   // (stream_margin_standin_m: its hidden pieces go with the rest)
                }
                s.Removing = true;
                _working = s.Id;
                // At most RemovePerFrame pieces a frame: removing one costs us nothing, but the engine destroys removed
                // entities (and their scripts) at the end of the frame -- a whole settlement at once was a 1-2.6 s frame.
                while (s.Groups.Count > 0 && removed++ < RemovePerFrame && _streamClock.Elapsed.TotalMilliseconds < Math.Max(_budget, 0.5))
                {
                    GameEntity g = s.Groups[s.Groups.Count - 1];
                    s.Groups.RemoveAt(s.Groups.Count - 1);
                    _bodiesPending.Remove(g);
                    if (Gameplay.PopIn.PopLog.On) Gameplay.PopIn.PopLog.Entity(s.FloraRow != null ? "flora cell" : "piece", false, g, 10f, 0f);   // (the pop-in gate: a piece goes at once)
                    RemoveTree(g);
                    if (!StreamOption("forcegc")) g.ManualInvalidate();
                    StreamedThisFrame = true;
                }
                if (s.Groups.Count == 0)
                {
                    s.Removing = false;
                    var rw = System.Diagnostics.Stopwatch.StartNew();
                    if (StreamOption("forcegc")) ReleaseRemoved();
                    Log.Info($"settlement {s.Id}: removed (out of sight), released in {rw.ElapsedMilliseconds} ms; private {PrivateMb()} MB{AllocTrace.PhysXSummary()}{PhysxShapeSets.Summary()}");
                    if (_packDir != null && s.Unpacked) StartDelete(s);
                    s.ReleaseRows();
                }
                if (_streamClock.Elapsed.TotalMilliseconds >= Math.Max(_budget, 0.5)) return;
            }
            // scratch_drop_own_frame: a full (or finished) scratch scene is dropped on a frame that reads no piece. Its
            // Scene.ClearAll first waits for one of the engine's job threads to run everything queued before it
            // (tools/re/SCRATCH_DROP.md): 4 ms typically, up to 92 ms on a clean machine, 449 ms on a stalling one.
            if (BattleSettings.ScratchDropOwnFrame && _pieceScratch != null && ScratchDropNow(out string why))
            {
                long mem0 = PrivateMb();
                var dw = System.Diagnostics.Stopwatch.StartNew();
                int n = _inScratch;
                DropScratch();
                double ms = dw.Elapsed.TotalMilliseconds;
                ScratchDrops++;
                ScratchDropWorstMs = Math.Max(ScratchDropWorstMs, ms);
                Log.Info($"scratch drop {ms:F0} ms ({n} pieces read into it, {why}; private {mem0} -> {PrivateMb()} MB; {ScratchDrops} drops so far, worst {ScratchDropWorstMs:F0} ms)");
                StreamedThisFrame = true;
                return;
            }
            Settlement next = null;
            float best = float.MaxValue;
            foreach (Settlement s in _settlements.Values)
            {
                if (s.Pieces == null || s.Complete || s.Removing || Gameplay.World.WorldHealth.SettlementFailed(s.Id)) continue;   // (loads once its removal is over)
                float d = (s.Centre - player).Length;
                if (_packDir != null && !s.Unpacked)
                {
                    // Packed world: the settlement's piece folders are written on a worker thread a little before it
                    // is due; it loads once they are all on disk.
                    if (d < UnpackWithin(s) && s.Unpack == null) StartUnpack(s);
                    if (s.Unpack != null) busy = true;
                    if (s.Unpack == null || !s.Unpack.IsCompleted) continue;
                    if (s.Unpack.IsFaulted) { Log.Info($"settlement {s.Id}: unpack failed: {s.Unpack.Exception?.GetBaseException().Message}"); s.Unpack = null; continue; }
                    s.Unpacked = true;
                    // stream_piece_merge: what was written is what loads (and what StartDelete removes).
                    s.Pieces = s.Merged ?? s.Manifest ?? s.Pieces;
                    s.Merged = null;
                }
                if (d < UnpackWithin(s) && s.NavLive == null && s.NavPrefabs.Count > 0)
                {
                    // Its navmesh (imported one piece per frame by the tick, kept for the mission) goes in well before
                    // its pieces and people: without it the settlement is a hole in the countryside navmesh -- no AI
                    // paths, and every agent standing in it sends the engine on a whole-world nearest-face search
                    // (seconds on the whole War Sails map).
                    s.NavLive = new List<GameEntity>();
                    s.NavNext = 0;
                }
                if (s.PieceNext < 0 && d >= InOf(s)) continue;    // (each unit's own stream-in radius)
                if (s.PieceNext >= 0) d -= 1000f;                 // finish the one under way first
                if (d < best) { best = d; next = s; }
            }
            if (next == null)
            {
                if (!busy) { _idle = true; _idleAt = player; _idleFor = 0f; }
                return;
            }
            // stream_skip_over_ms: no piece read on a frame that follows one longer than that (a town's pieces otherwise
            // land on frames already over budget: passing a big town, most frames were 33-50 ms for 20-30 s).
            float skipOver = BattleSettings.StreamSkipOverMs;
            // (At most 3 frames in a row: on a machine whose frames are all long the town must still come in.)
            if (skipOver > 0f && _lastFrameMs > skipOver && next.PieceNext >= 0 && _skipRun < 3) { _skipped++; _skipRun++; return; }
            _skipRun = 0;
            _working = next.Id;
            if (next.PieceNext < 0)
            {
                if (next.RowIndex == null && !next.TakePrepared())
                {
                    next.LiveRows = new HashSet<int>();
                    AdoptChildren(next, new List<GameEntity>(), true);   // reads its rows, builds the row index
                }
                // Nearest pieces first: the side facing the player fills in before the far side.
                next.Pieces.Sort((a, c) => (a.At - player).LengthSquared.CompareTo((c.At - player).LengthSquared));
                next.PieceNext = 0;
                next.LoadMs = 0;
                next.ReadMs = next.CopyMs = next.AdoptMs = 0;
                next.WorstPieceMs = 0;
                Log.Info($"settlement {next.Id}: loading {next.Pieces.Count} pieces ({(next.Centre - player).Length:F0} m away; private {PrivateMb()} MB)");
            }
            // A piece cannot be split: under the governor it starts only when the grant covers its usual cost (or after a few
            // refused frames), and more follow while the next still fits.
            // Settlements keep at least the fixed stream_budget_ms and a piece every frame while one is due (2026-10-24: under
            // the governor's forced cadence a town 400 m+ away took 60-90 s, its stand-in and half its pieces drawn together
            // all that time, and the one heavy frame in five read as judder). The governor still sees what they spend.
            // stream_far_pacing_m: a settlement still that far off (they come in from 2,500 m) reads at most one piece every
            // other frame within stream_far_budget_ms -- a 560-piece town then fills in ~20-40 s against the 2-4 minutes of
            // riding before it is near, and the 2.3 ms the loader cost while neighbours filled (budget run 20261024_205854)
            // stops landing on every frame. Nearer ones keep the full rate.
            float farM = BattleSettings.StreamFarPacingM;
            if (farM > 0f && !StreamOption("onebatch") && !Gameplay.World.WorldLoadGate.BoostingWide && (next.Centre - player).Length > farM)
            {
                if (unchecked(Environment.TickCount - _stallUntil) < 0) return;   // stream_stall_backoff_ms: the last read stalled
                if (DiskSlow) return;   // stream_read_ahead: a read-ahead on the worker stalled just now
                int gap = Gameplay.Logic.StreamPaceRules.Gap(BattleSettings.StreamFarGapFrames);
                if (gap > 0)
                {
                    // stream_far_gap_frames (D160): N frames apart at least, on a frame with room for it, at 3N frames whatever the frame.
                    _farSince++;
                    if (!Gameplay.Logic.StreamPaceRules.FarMayRead(_farSince, gap, _lastFrameMs, _pieceStepMs, Gameplay.Logic.StreamPaceRules.Target(BattleSettings.StreamFarTargetMs))) return;
                    if (Gameplay.Logic.StreamPaceRules.Forced(_farSince, gap)) FarForced++; else FarOnRoom++;
                    _farSince = 0;
                }
                else
                {
                    _farFrame = !_farFrame;
                    if (!_farFrame) return;
                }
                _budget = BattleSettings.StreamFarBudgetMs;
            }
            else _budget = Math.Max(_budget, StreamBudgetMs);
            // stream_read_ahead: no piece whose file the worker has not read yet (the next frame looks again).
            if (next.PieceNext < next.Pieces.Count && !PieceReady(next)) return;
            // stream_bodies_own_frame: this frame's deferred bodies took long enough -- the piece waits a frame (once).
            float bodiesOwn = BattleSettings.StreamBodiesOwnFrameMs;
            if (bodiesOwn > 0f && _bodiesMsThisFrame >= bodiesOwn && !_bodiesSkipped) { _bodiesSkipped = true; BodyFramesSkipped++; return; }
            _bodiesSkipped = false;
            StreamedThisFrame = true;
            do
            {
                double p0 = _streamClock.Elapsed.TotalMilliseconds;
                LoadPiece(next);
                _pieceMs = _pieceMs * 0.9 + (_streamClock.Elapsed.TotalMilliseconds - p0) * 0.1;
            }
            while (next.PieceNext < next.Pieces.Count && _streamClock.Elapsed.TotalMilliseconds < _budget && PieceReady(next) &&
                   !(BattleSettings.ScratchDropOwnFrame && _inScratch >= ScratchFullAt));   // (a full scratch scene: dropped next frame)
            _pieceStepMs = _pieceStepMs * 0.9 + _streamClock.Elapsed.TotalMilliseconds * 0.1;   // (the whole step on a frame that reads: stream_far_gap_frames' estimate)
            if (StreamOption("dropframe") && next.PieceNext < next.Pieces.Count) DropScratch();   // test: no scratch scene lives past its frame
            if (next.PieceNext >= next.Pieces.Count)
            {
                // The scratch scene is never ticked, so entities removed from it are never freed: drop it after each
                // settlement (a fresh one is made for the next) or every piece ever read stays in memory.
                // (scratch_drop_own_frame: on the next frame, which reads nothing.)
                // scratch_keep_small: a unit of at most that many pieces (tiles, flora cells) leaves its pieces in the scratch
                // scene for the next unit; the batch (or the cap) drops it. Its pieces are kept a little longer, never for good.
                var cw = System.Diagnostics.Stopwatch.StartNew();
                if (next.Pieces.Count <= BattleSettings.ScratchKeepSmall) { }
                else if (BattleSettings.ScratchDropOwnFrame) { if (!_scratchDropDue) _dueSince = Environment.TickCount; _scratchDropDue = true; }
                else DropScratch();
                Log.Info($"settlement {next.Id}: scratch scene {(next.Pieces.Count <= BattleSettings.ScratchKeepSmall ? $"kept ({_inScratch} pieces in it)" : BattleSettings.ScratchDropOwnFrame ? "drop due next frame" : $"dropped in {cw.ElapsedMilliseconds} ms")}");
                if (next.PhysicsLater != null)
                {
                    var pw = System.Diagnostics.Stopwatch.StartNew();
                    foreach (GameEntity e in next.PhysicsLater) e.SetPhysicsState(true, false);
                    SettlementBodyBursts++;
                    Log.Info($"settlement {next.Id}: {next.PhysicsLater.Count} bodies switched on in {pw.ElapsedMilliseconds} ms");
                    next.PhysicsLater = null;
                }
                next.Complete = true;
                next.PieceNext = -1;
                next.Shown = true;
                SettlementsIn++;
                // The stand-in goes once every piece is in: faded out over the pieces' own fade-in.
                if (Gameplay.PopIn.PopLog.On) Gameplay.PopIn.PopLog.Entity("stand-in", false, next.Far, 20f, Gameplay.World.StreamFade.Standins ? BattleSettings.FadeSeconds : 0f);   // (the pop-in gate)
                if (Gameplay.World.StreamFade.Standins) Gameplay.World.StreamFade.Hide(next.Far);
                else next.Far?.SetVisibilityExcludeParents(false);
                foreach (string walks in Gameplay.Naval.ShipNavmeshFaces.Walks.Take()) Log.Info($"face walks: {walks} (gate_no_face_scan {(BattleSettings.GateNoFaceScan ? 1 : 0)})");
                Log.Info($"settlement {next.Id}: collision check -- {CollisionProbe(next)}");
                Log.Info($"settlement {next.Id}: in the world (private {PrivateMb()} MB{AllocTrace.PhysXSummary()}{PhysxShapeSets.Summary()}, occlusion blocks freed {OcclusionLeakPatch.FreedBlocks}) -- {next.Pieces.Count} pieces, {next.LoadMs} ms of loading in all (read {next.ReadMs:F0}, copy {next.CopyMs:F0}, adopt {next.AdoptMs:F0}), worst piece {next.WorstPieceMs} ms = {next.WorstPiece}, {next.Gates.Count} gates; {_skipped} frames skipped as slow so far; {Gameplay.World.StreamFade.Report()}" +
                         (BattleSettings.StreamReadAhead ? $"; read-ahead: {ReadAheadFiles} files so far, {ReadAheadWaits} frames waited, {ReadAheadSlow} slow" : "") + (BattleSettings.StreamFarGapFrames > 0 ? $"; far pacing: {FarOnRoom} pieces on a frame with room, {FarForced} forced so far (step {_pieceStepMs:F1} ms)" : "") + PieceTimesReport());
            }
        }

        /// <summary>Removes a piece: one Remove on its root detaches the whole subtree (removing children one by one
        /// sends each through the engine's child-removal path).</summary>
        /// <summary>Sizes of the managed script holders' tick lists (scripts | to add | to remove per list) for the
        /// holder of the first scripted copy and of the scratch scene's first scripted entity, and the static prefab
        /// script list.</summary>
        private static string ScriptHolderReport(List<GameEntity> made, Scene scratch)
        {
            try
            {
                var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                ScriptComponentBehavior First(IEnumerable<GameEntity> roots)
                {
                    var stack = new Stack<GameEntity>(roots);
                    while (stack.Count > 0)
                    {
                        GameEntity e = stack.Pop();
                        ScriptComponentBehavior sc = e.GetScriptComponents().FirstOrDefault();
                        if (sc != null) return sc;
                        foreach (GameEntity c in e.GetChildren()) stack.Push(c);
                    }
                    return null;
                }
                string Holder(ScriptComponentBehavior sc)
                {
                    if (sc == null) return "none";
                    object h = typeof(ScriptComponentBehavior).GetProperty("ManagedScriptHolder", bf).GetValue(sc);
                    if (h == null) return "no holder";
                    var parts = new List<string> { $"#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(h)}" };
                    foreach (var f in h.GetType().GetFields(bf))
                    {
                        if (!f.Name.StartsWith("_to")) continue;
                        object rec = f.GetValue(h);
                        int N(string n) => ((System.Collections.ICollection)rec.GetType().GetField(n, bf).GetValue(rec)).Count;
                        parts.Add($"{f.Name.Substring(3)} {N("_scriptComponents")}|{N("_addTo")}|{N("_removeFrom")}");
                    }
                    return string.Join(" ", parts);
                }
                int prefab = ((System.Collections.ICollection)typeof(ScriptComponentBehavior).GetField("_prefabScriptComponents", bf).GetValue(null)).Count;
                var scratchRoots = new List<GameEntity>();
                if (scratch != null) { var all = new List<GameEntity>(); scratch.GetEntities(ref all); scratchRoots = all.Take(200).ToList(); }
                return $"world [{Holder(First(made))}] scratch [{Holder(First(scratchRoots))}] prefab {prefab}";
            }
            catch (Exception e)
            {
                return "report failed: " + e.Message;
            }
        }

        private static Dictionary<string, int> _lastCounts;

        /// <summary>Leak finder: every static collection field (anything with a Count) in the game's and this mod's
        /// assemblies; returns the ones that grew most since the last call, plus the managed heap size.</summary>
        private static string ObjectCounts()
        {
            var counts = new Dictionary<string, int>();
            var bf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly;
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string an = a.GetName().Name;
                if (!an.StartsWith("TaleWorlds") && !an.StartsWith("SandBox") && !an.StartsWith("CalradiaWorldEngine")) continue;
                Type[] types;
                try { types = a.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                foreach (Type t in types)
                {
                    if (t.ContainsGenericParameters) continue;
                    System.Reflection.FieldInfo[] fields;
                    try { fields = t.GetFields(bf); } catch { continue; }
                    foreach (var f in fields)
                    {
                        if (f.IsLiteral) continue;
                        try
                        {
                            object v = f.GetValue(null);
                            if (v == null || v is string || v is Array) continue;
                            var cp = v.GetType().GetProperty("Count");
                            if (cp == null || cp.PropertyType != typeof(int)) continue;
                            counts[t.FullName + "." + f.Name] = (int)cp.GetValue(v);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            // And the current mission's own collections (its fields and its behaviors' fields).
            var ibf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            void Instance(object o, string label)
            {
                for (Type t = o?.GetType(); t != null && t != typeof(object); t = t.BaseType)
                {
                    foreach (var f in t.GetFields(ibf | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        try
                        {
                            object v = f.GetValue(o);
                            if (v == null || v is string || v is Array) continue;
                            var cp = v.GetType().GetProperty("Count");
                            if (cp == null || cp.PropertyType != typeof(int)) continue;
                            counts[label + "." + f.Name] = (int)cp.GetValue(v);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            Mission mission = Mission.Current;
            Instance(mission, "Mission");
            if (mission != null) foreach (MissionBehavior mb in mission.MissionBehaviors) Instance(mb, mb.GetType().Name);
            Instance(mission?.Scene, "Scene");
            string grew = "";
            if (_lastCounts != null)
            {
                grew = string.Join(", ", counts.Where(kv => _lastCounts.ContainsKey(kv.Key))
                    .Select(kv => (kv.Key, kv.Value, d: kv.Value - _lastCounts[kv.Key]))
                    .Where(x => x.d != 0).OrderByDescending(x => Math.Abs(x.d)).Take(12)
                    .Select(x => $"{x.Key}={x.Value} ({x.d:+0;-0})"));
            }
            else
            {
                grew = "largest: " + string.Join(", ", counts.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key}={kv.Value}"));
            }
            _lastCounts = counts;
            return $"world navmesh faces {Mission.Current?.Scene?.GetNavMeshFaceCount()}, gc heap {GC.GetTotalMemory(false) >> 20} MB, {counts.Count} static collections; {grew}";
        }

        private static System.Reflection.FieldInfo _missionObjectsField, _activeMissionObjectsField;
        private static System.Reflection.MethodInfo _returnRuntimeIdMethod;

        /// <summary>Every MissionObject created while a mission runs joins Mission._missionObjects and
        /// _activeMissionObjects (MissionObject.OnPreInit), including the scripts of entities read into a scratch
        /// scene -- and a scratch scene's ClearAll never calls their OnRemoved, so they stay in both lists for good:
        /// ~23,000 per load of a large town. Each later removal of a mission object is a List.Remove over them (the
        /// unload of a settlement got slower with every load), and they hold their memory. Takes the scratch scene's
        /// mission objects out of both lists in one pass and returns their runtime ids, just before ClearAll. The few
        /// (~10%) whose OnRemoved ClearAll does call would return their id a second time: their ids are marked
        /// "not created at runtime" first, which Mission.OnMissionObjectRemoved skips.
        /// Also called right after every Read with the lists' lengths before it (a Read only appends): the mission
        /// must never see a scratch scene's objects -- at mission start (Mission.AfterStart) it calls every listed
        /// object's AfterMissionStart, and scripts that remove their own helper entities then leave dead entities in
        /// the scratch scene, which the next Read's script pass (0x1aa010 -> 0x3be510) dereferences (crash at
        /// 0x3BE6E9, a removed entity's null scene).</summary>
        internal static int PurgeMissionObjects(Scene scratch, int allFrom = 0, int activeFrom = 0)
        {
            Mission mission = Mission.Current;
            if (mission == null || scratch == null) return 0;
            var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            _missionObjectsField ??= typeof(Mission).GetField("_missionObjects", bf);
            _activeMissionObjectsField ??= typeof(Mission).GetField("_activeMissionObjects", bf);
            _returnRuntimeIdMethod ??= typeof(Mission).GetMethod("ReturnRuntimeMissionObjectId", bf);
            UIntPtr sp = scratch.Pointer;
            bool InScratch(MissionObject mo) => mo != null && mo.Scene != null && mo.Scene.Pointer == sp;
            var all = (List<MissionObject>)_missionObjectsField.GetValue(mission);
            var active = (List<MissionObject>)_activeMissionObjectsField.GetValue(mission);
            int RemoveFrom(List<MissionObject> list, int from, bool owner)
            {
                int w = Math.Max(0, Math.Min(from, list.Count)), start = w, n = 0;
                for (int i = start; i < list.Count; i++)
                {
                    MissionObject mo = list[i];
                    if (InScratch(mo))
                    {
                        if (owner)
                        {
                            if (mo.Id.CreatedAtRuntime && mo.Id.Id >= 0) _returnRuntimeIdMethod.Invoke(mission, new object[] { mo.Id.Id });
                            mo.Id = new MissionObjectId(-1, false);
                        }
                        n++;
                        continue;
                    }
                    list[w++] = mo;
                }
                list.RemoveRange(w, list.Count - w);
                return n;
            }
            int removed = RemoveFrom(all, allFrom, true);
            RemoveFrom(active, activeFrom, false);
            return removed;
        }

        /// <summary>Lengths of the mission's object lists, taken before a Read into a scratch scene.</summary>
        internal static (int All, int Active) MissionObjectCounts()
        {
            Mission mission = Mission.Current;
            if (mission == null) return (0, 0);
            var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            _missionObjectsField ??= typeof(Mission).GetField("_missionObjects", bf);
            _activeMissionObjectsField ??= typeof(Mission).GetField("_activeMissionObjects", bf);
            return (((List<MissionObject>)_missionObjectsField.GetValue(mission)).Count, ((List<MissionObject>)_activeMissionObjectsField.GetValue(mission)).Count);
        }

        /// <summary>Rays straight down from 60 m above up to 20 of the settlement's piece centres: how many hit a streamed
        /// entity above the ground (its collision exists) rather than bare terrain.</summary>
        private static string CollisionProbe(Settlement s)
        {
            int probes = 0, entity = 0, terrain = 0, nothing = 0;
            foreach (var p in s.Pieces.Take(20))
            {
                float ground = Mission.Current.Scene.GetTerrainHeight(p.At, false);
                var top = new Vec3(p.At.x, p.At.y, ground + 60f);
                var bottom = new Vec3(p.At.x, p.At.y, ground - 5f);
                probes++;
                if (!Mission.Current.Scene.RayCastForClosestEntityOrTerrain(top, bottom, out float dist, out WeakGameEntity hit, 0.01f)) { nothing++; continue; }
                if (hit.IsValid && top.z - dist > ground + 0.3f) entity++;
                else terrain++;
            }
            return $"{entity} of {probes} rays hit a streamed entity, {terrain} bare ground, {nothing} nothing";
        }

        private List<GameEntity> _held;

        /// <summary>One pass over the props tsv (rows grouped by settlement, id in column 15): each settlement's byte
        /// range and row count; the rows themselves are read when first needed (<see cref="Settlement.Rows"/>).</summary>
        private int IndexRows(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            int total = 0, start = 0;
            Settlement cur = null;
            for (int i = 0; i <= data.Length; i++)
            {
                if (i < data.Length && data[i] != (byte)'\n') continue;
                if (i > start)
                {
                    int col = 0, a = start;
                    for (int k = start; k < i && col < 15; k++) if (data[k] == (byte)'\t') { col++; a = k + 1; }
                    int e = a;
                    while (e < i && data[e] != (byte)'\t' && data[e] != (byte)'\r') e++;
                    string id = col == 15 ? System.Text.Encoding.UTF8.GetString(data, a, e - a) : null;
                    if (id != null && _settlements.TryGetValue(id, out Settlement s))
                    {
                        if (s != cur) { cur = s; s.RowsOffset = start; s.RowCount = 0; }
                        s.RowsBytes = i + 1 - (int)s.RowsOffset;
                        s.RowCount++;
                        total++;
                    }
                }
                start = i + 1;
            }
            string file = path;
            Settlement.RowSource = s =>
            {
                var list = new List<string[]>(s.RowCount);
                if (s.RowsBytes <= 0) return list;
                var buf = new byte[s.RowsBytes];
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fs.Seek(s.RowsOffset, SeekOrigin.Begin);
                    int got = 0;
                    while (got < buf.Length) { int r = fs.Read(buf, got, buf.Length - got); if (r <= 0) break; got += r; }
                }
                foreach (string line in System.Text.Encoding.UTF8.GetString(buf).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] f = line.TrimEnd('\r').Split('\t');
                    if (f.Length >= 16 && f[15] == s.Id) list.Add(f);
                }
                return list;
            };
            return total;
        }

        // ---- Packed worlds (stream_settlements.py --pack): StreamPacks/<world>/<id>.pack holds a settlement's piece
        // scenes; they are written into SceneObj before it loads and removed after it unloads, so only nearby
        // settlements' pieces exist on disk.
        private const float UnpackAhead = 600f;
        private string _packDir, _dataModule, _pieceObj;
        private System.Threading.Tasks.Task _cleanup;

        private void StartUnpack(Settlement s)
        {
            if (s.FloraRow != null) { StartFloraUnpack(s); return; }
            System.Threading.Tasks.Task before = s.Delete ?? _cleanup ?? System.Threading.Tasks.Task.CompletedTask;
            string pack = Path.Combine(_packDir, s.Id + ".pack"), obj = _pieceObj;
            string id = s.Id;
            bool ahead = BattleSettings.StreamReadAhead;
            var ready = ahead ? new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal) : null;
            s.ReadAhead = ready;
            // Nearest first from where the player is now: the order the load will mostly take.
            Vec2 at = _player;
            List<string> order = ahead ? s.Pieces.OrderBy(p => (p.At - at).LengthSquared).Select(p => p.Scene).ToList() : null;
            // Its folders are deleted only once the read-ahead has stopped (StartDelete cancels it and waits): a folder
            // deleted under an open read was left behind.
            var done = ahead ? new System.Threading.Tasks.TaskCompletionSource<bool>() : null;
            var stop = ahead ? new System.Threading.CancellationTokenSource() : null;
            s.ReadAheadDone = done?.Task;
            s.ReadAheadStop = stop;
            // stream_piece_merge: the pieces as built, k at a time into one scene (settlements; with the read-ahead, it reads
            // the merged scenes, nearest first).
            int merge = s.Kind == "tile" || s.Cell ? 1 : BattleSettings.StreamPieceMerge;
            if (s.Manifest == null) s.Manifest = s.Pieces.ToList();
            List<(string Scene, string Group, Vec2 At)> manifest = merge > 1 && s.Manifest.Count > merge ? s.Manifest : null;
            s.Merged = null;
            s.Unpack = before.ContinueWith(_ =>
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                int n;
                try
                {
                    if (manifest != null)
                    {
                        s.Merged = UnpackMerged(pack, obj, manifest, merge, out int written);
                        Log.Info($"settlement {id}: {manifest.Count} pieces merged into {written} (stream_piece_merge {merge})");
                        n = written;
                    }
                    else n = UnpackTo(pack, obj);
                }
                catch (Exception) { done?.TrySetResult(false); throw; }
                if (ahead)
                {
                    // stream_read_ahead: the Unpack task completes (and the settlement may start loading) at once; the files
                    // are read on a task of their own, and the main thread reads only the ones marked here.
                    List<string> files = s.Merged != null ? s.Merged.OrderBy(p => (p.At - at).LengthSquared).Select(p => p.Scene).ToList() : order;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { ReadAheadPieces(id, files, obj, ready, stop.Token); }
                        catch (Exception ex)
                        {
                            // Never strand the load: every piece is ready (the main thread then reads cold files, as before).
                            foreach (string scene in files) ready[scene] = 1;
                            Log.Info($"settlement {id}: read-ahead failed: {ex.GetType().Name}: {ex.Message}");
                        }
                        finally { done.TrySetResult(true); }
                    });
                    Log.Info($"settlement {id}: {n} pieces unpacked in {w.ElapsedMilliseconds} ms, read-ahead started");
                    try { s.Prepared = PrepareRows(s); }
                    catch (Exception ex) { Log.Info($"settlement {id}: rows not prepared: {ex.GetType().Name}: {ex.Message}"); }
                    return;
                }
                long tUnpack = w.ElapsedMilliseconds;
                // Its prop rows read and indexed here too: on the main thread that took 350-370 ms as it began to load.
                long tRows = w.ElapsedMilliseconds;
                try { s.Prepared = PrepareRows(s); }
                catch (Exception ex) { Log.Info($"settlement {id}: rows not prepared: {ex.GetType().Name}: {ex.Message}"); }
                Log.Info($"settlement {id}: {n} pieces unpacked in {tUnpack} ms, {s.Prepared.Rows?.Count ?? 0} rows indexed in {w.ElapsedMilliseconds - tRows} ms");
            }, System.Threading.Tasks.TaskScheduler.Default);
        }

        /// <summary>stream_read_ahead, on a worker: each piece file read whole (the disk read and the antivirus's on-open scan
        /// happen here), then marked ready for the main thread. A slow one sets DiskSlowUntil.</summary>
        private static void ReadAheadPieces(string id, List<string> scenes, string obj, System.Collections.Concurrent.ConcurrentDictionary<string, byte> ready,
                                            System.Threading.CancellationToken stop)
        {
            var all = System.Diagnostics.Stopwatch.StartNew();
            double worst = 0;
            string worstScene = null;
            int slow = 0;
            foreach (string scene in scenes)
            {
                if (stop.IsCancellationRequested) { Log.Info($"settlement {id}: read-ahead stopped (unloading)"); return; }
                double ms = ReadAheadFile(Path.Combine(obj, scene, "scene.xscene"));
                if (ms > worst) { worst = ms; worstScene = scene; }
                if (ms >= BattleSettings.StreamReadAheadSlowMs) slow++;
                ready[scene] = 1;   // (a file that failed to read is ready too: the main thread's read logs the failure)
            }
            System.Threading.Interlocked.Add(ref ReadAheadFiles, scenes.Count);
            Log.Info($"settlement {id}: read ahead {scenes.Count} piece files in {all.ElapsedMilliseconds} ms, worst {worst:F0} ms ({worstScene}), {slow} slow");
        }

        /// <summary>Reads one file whole on the calling (worker) thread; returns the ms it took. One at or over
        /// stream_read_ahead_slow_ms pauses far settlements' reads for stream_read_ahead_backoff_ms.</summary>
        internal static double ReadAheadFile(string file)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            try { File.ReadAllBytes(file); } catch (Exception) { }
            double ms = w.Elapsed.TotalMilliseconds;
            if (ms >= BattleSettings.StreamReadAheadSlowMs && BattleSettings.StreamReadAheadBackoffMs > 0)
            {
                System.Threading.Volatile.Write(ref _diskSlowUntil, unchecked(Environment.TickCount + (int)BattleSettings.StreamReadAheadBackoffMs));
                System.Threading.Interlocked.Increment(ref _readAheadSlow);
                Log.Info($"read-ahead: {Path.GetFileName(Path.GetDirectoryName(file))} took {ms:F0} ms: far settlements wait {BattleSettings.StreamReadAheadBackoffMs:F0} ms");
            }
            return ms;
        }

        private static int _diskSlowUntil = Environment.TickCount, _readAheadSlow;
        public static int ReadAheadFiles, ReadAheadWaits;
        public static int ReadAheadSlow => _readAheadSlow;
        /// <summary>stream_read_ahead: a read-ahead stalled within the last stream_read_ahead_backoff_ms.</summary>
        internal static bool DiskSlow => BattleSettings.StreamReadAhead && unchecked(Environment.TickCount - System.Threading.Volatile.Read(ref _diskSlowUntil)) < 0;

        /// <summary>stream_read_ahead: the settlement's next piece has been read ahead (a later one that has is moved up to
        /// PieceNext); true without read-ahead.</summary>
        private static bool PieceReady(Settlement s)
        {
            if (s.ReadAhead == null || s.PieceNext < 0 || s.PieceNext >= s.Pieces.Count) return true;
            for (int i = s.PieceNext; i < s.Pieces.Count; i++)
            {
                if (!s.ReadAhead.ContainsKey(s.Pieces[i].Scene)) continue;
                if (i != s.PieceNext) { var t = s.Pieces[i]; s.Pieces[i] = s.Pieces[s.PieceNext]; s.Pieces[s.PieceNext] = t; }
                return true;
            }
            ReadAheadWaits++;
            return false;
        }

        /// <summary>Off the main thread: a settlement's prop rows, their index by prefab + position, and the peacetime rows
        /// (as AdoptChildren's first pass builds them).</summary>
        private static (List<string[]>, Dictionary<string, int>, HashSet<int>) PrepareRows(Settlement s)
        {
            List<string[]> rows = Settlement.RowSource != null ? Settlement.RowSource(s) : new List<string[]>();
            var index = new Dictionary<string, int>();
            var live = new HashSet<int>();
            var inv = CultureInfo.InvariantCulture;
            for (int i = 0; i < rows.Count; i++)
            {
                string[] f = rows[i];
                index[RowKey(f[0] == "prefab" ? f[1] : "", float.Parse(f[2], inv), float.Parse(f[3], inv))] = i;
                if ((f.Length > 16 ? f[16] : "cs").IndexOf('c') >= 0) live.Add(i);
            }
            return (rows, index, live);
        }

        private void StartDelete(Settlement s)
        {
            s.Unpacked = false;
            System.Threading.Tasks.Task after = s.Unpack ?? System.Threading.Tasks.Task.CompletedTask;
            s.Unpack = null;
            if (s.ReadAheadDone != null)
            {
                // stream_read_ahead: stop it and delete only once it has let go of the files.
                s.ReadAheadStop?.Cancel();
                after = System.Threading.Tasks.Task.WhenAll(after.ContinueWith(_ => { }), s.ReadAheadDone);
            }
            s.ReadAheadDone = null;
            s.ReadAheadStop = null;
            s.ReadAhead = null;
            var dirs = s.Pieces.Select(p => Path.Combine(_pieceObj, p.Scene)).ToList();
            s.Delete = after.ContinueWith(_ => DeleteFolders(dirs), System.Threading.Tasks.TaskScheduler.Default);
        }

        /// <summary>A far shell's chunk folder: its name ends in "__far" and digits (stream_settlements.py: <c>{prefix}{sid}{tag}__far{k:02d}</c>).</summary>
        internal static bool IsFarShellFolder(string dir)
        {
            string n = Path.GetFileName(dir.TrimEnd('\\', '/'));
            int i = n.LastIndexOf("__far", StringComparison.Ordinal);
            return i >= 0 && n.Length > i + 5 && n.Substring(i + 5).All(char.IsDigit);
        }

        internal static void DeleteFolders(List<string> dirs)
        {
            foreach (string d in dirs)
            {
                try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
            }
        }

        /// <summary>Private bytes (MB) for the log lines: one call on our own process (ProcessMem), not the Process class's
        /// machine-wide snapshot (~14 ms a read, ~300 reads in a ring ride).</summary>
        internal static long PrivateMb() => ProcessMem.PrivateMb();

        /// <summary>Pieces read into one scratch scene before it is dropped whole.</summary>
        private static int ScratchBatch => BattleSettings.ScratchBatch;   // (scratch_batch, 20 as before)
        /// <summary>Pieces in the scratch scene at which a read drops it first: scratch_batch, or scratch_batch_cap while
        /// scratch_drop_when_still lets a full one keep taking pieces until the camera is still.</summary>
        private static int ScratchFullAt => BattleSettings.ScratchDropOwnFrame && BattleSettings.ScratchDropWhenStill ? BattleSettings.ScratchBatchCap : ScratchBatch;
        private MatrixFrame _lastCam;
        private bool _haveCam;
        private int _dueSince;

        /// <summary>scratch_drop_own_frame: whether this frame drops the scratch scene (and why). Without scratch_drop_when_still: when
        /// it is full (scratch_batch) or a finished settlement left it. With it: at scratch_batch_cap, a finished settlement's after 5 s,
        /// or as soon as the camera is still once it holds half a batch (or is due).</summary>
        private bool ScratchDropNow(out string why)
        {
            why = null;
            if (!BattleSettings.ScratchDropWhenStill)
            {
                if (_inScratch >= ScratchBatch) why = "full";
                else if (_scratchDropDue) why = "settlement done";
                return why != null;
            }
            bool still = CameraStill();
            if (_inScratch >= BattleSettings.ScratchBatchCap) why = "at the cap";
            else if (_scratchDropDue && unchecked(Environment.TickCount - _dueSince) > 5000) why = "settlement done 5 s ago";
            else if (still && (_scratchDropDue || _inScratch >= Math.Max(1, ScratchBatch / 2))) why = "camera still";
            return why != null;
        }

        /// <summary>scratch_drop_when_still: the camera moved under 2 cm and turned under ~0.2 deg since the last call, or a
        /// conversation is on.</summary>
        private bool CameraStill()
        {
            if (TaleWorlds.CampaignSystem.Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return true;
            Scene scene = Mission?.Scene;
            if (scene == null) return false;
            MatrixFrame cam = scene.LastFinalRenderCameraFrame;
            bool still = _haveCam && (cam.origin - _lastCam.origin).LengthSquared < 0.02f * 0.02f &&
                         Vec3.DotProduct(cam.rotation.f.NormalizedCopy(), _lastCam.rotation.f.NormalizedCopy()) > 0.999994f;
            _lastCam = cam;
            _haveCam = true;
            return still;
        }
        private int _inScratch;
        /// <summary>scratch_drop_own_frame: a settlement finished with pieces in the scratch scene; dropped on the next frame.</summary>
        private bool _scratchDropDue;
        public static int ScratchDrops;
        public static double ScratchDropWorstMs;
        public static double ScratchDropPurgeMs, ScratchDropClearMs, TraceDropWorstMs;
        public static int TraceDrops;

        private void DropScratch()
        {
            if (StreamOption("tracepieces")) Log.Info($"scratch scene dropped after {_inScratch} reads");   // the far13 reload crash: where a read sits in the cycle
            bool trace = Gameplay.Patches.ScriptListTrace.Patched && _pieceScratch != null;
            long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
            PurgeMissionObjects(_pieceScratch);
            long d1 = System.Diagnostics.Stopwatch.GetTimestamp();
            long c0 = Gameplay.Patches.ScriptListTrace.DropCalls, k0 = Gameplay.Patches.ScriptListTrace.DropTicks;
            Gameplay.Patches.ScriptListTrace.DropFirst = null;
            Gameplay.Patches.ScriptListTrace.InDrop = trace;
            if (Gameplay.Patches.ScratchUnlist.Patched && _pieceScratch != null) Gameplay.Patches.ScratchUnlist.BeginDrop(_pieceScratch.Pointer);
            try { _pieceScratch?.ClearAll(); }
            finally { Gameplay.Patches.ScriptListTrace.InDrop = false; Gameplay.Patches.ScratchUnlist.EndDrop(); }
            if (trace)
            {
                long d2 = System.Diagnostics.Stopwatch.GetTimestamp();
                double purge = Gameplay.Patches.ScriptListTrace.Ms(d1 - d0), clear = Gameplay.Patches.ScriptListTrace.Ms(d2 - d1);
                TraceDrops++;
                ScratchDropPurgeMs += purge;
                ScratchDropClearMs += clear;
                TraceDropWorstMs = Math.Max(TraceDropWorstMs, clear);
                Log.Info($"scratch drop after {_inScratch} reads: purge {purge:F1} ms, ClearAll {clear:F1} ms, of which tick-list removals " +
                         $"{Gameplay.Patches.ScriptListTrace.DropCalls - c0} ({Gameplay.Patches.ScriptListTrace.Ms(Gameplay.Patches.ScriptListTrace.DropTicks - k0):F1} ms); first went to holder {Gameplay.Patches.ScriptListTrace.DropFirst ?? "-"}");
            }
            // Our reference to the native scene goes now (ManualInvalidate), not at the next full collection: a forced
            // GC here cost a 30-60 ms hitch every 20 pieces. Wrappers the scene's scripts hold go with ordinary GCs.
            if (!StreamOption("forcegc")) _pieceScratch?.ManualInvalidate();
            _pieceScratch = null;
            _inScratch = 0;
            _scratchDropDue = false;
            if (StreamOption("forcegc"))
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Utilities.FlushManagedObjectsMemory();
            }
        }

        internal static void RemoveTree(GameEntity root)
        {
            Gameplay.World.LightSwitcher.Forget(root);   // (its torches out of the switcher's list before the remove)
            Gameplay.World.TickGate.Forget(root);   // (before the remove: a removed entity's flags must not be written)
            Gameplay.World.StreamFade.Forget(root);
            if (StreamOption("removephysics"))
            {
                // Test: physics bodies taken off every entity of the piece first.
                var all = new List<GameEntity>();
                root.GetChildrenRecursive(ref all);
                all.Add(root);
                foreach (GameEntity e in all) e.RemovePhysics(false);
            }
            root.Remove(0);
        }

        /// <summary>Lets the engine free removed entities: every managed GameEntity wrapper holds a native reference
        /// until it is finalized, so drop ours, collect, and flush the engine's managed-object releases.</summary>
        private static void ReleaseRemoved()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Utilities.FlushManagedObjectsMemory();
        }

        /// <summary>Read-only check of a scene's entity slot table (scene+0x990c8 registry: slots {u64 key, Entity*} at
        /// +0x99118, high-water count +0x99120, capacity registry+0x70): every live slot's entity must point back at the
        /// slot (+0x2e0) and the scene (+0x20). Returns a summary naming the first bad slot.</summary>
        public static string CheckSlotTable(Scene scene)
        {
            try
            {
                IntPtr sp = TerrainLod.ScenePointer(scene);
                IntPtr slots = System.Runtime.InteropServices.Marshal.ReadIntPtr(sp + 0x99118);
                long hw = System.Runtime.InteropServices.Marshal.ReadInt64(sp + 0x99120);
                long cap = System.Runtime.InteropServices.Marshal.ReadInt64(sp + 0x990c8 + 0x70);
                int live = 0, bad = 0;
                string first = "";
                for (long i = 0; i < hw; i++)
                {
                    long key = System.Runtime.InteropServices.Marshal.ReadInt64(slots + (int)(16 * i));
                    if ((key >> 32) == 0) continue;
                    live++;
                    IntPtr ent = System.Runtime.InteropServices.Marshal.ReadIntPtr(slots + (int)(16 * i + 8));
                    int back = System.Runtime.InteropServices.Marshal.ReadInt32(ent + 0x2e0);
                    IntPtr esc = System.Runtime.InteropServices.Marshal.ReadIntPtr(ent + 0x20);
                    if ((int)key != i || back != i || esc != sp)
                    {
                        bad++;
                        if (first.Length == 0) first = $" first bad slot {i}: key {key:X} entity {ent.ToInt64():X} back {back} scene {esc.ToInt64():X}";
                    }
                }
                return $"slots: high-water {hw}, capacity {cap}, live {live}, bad {bad}{first}";
            }
            catch (Exception e)
            {
                return "slot check failed: " + e.Message;
            }
        }

        /// <summary>Tests: load every piece of settlement id now (stage: "read" = read into the scratch scene only,
        /// "copy" = read + copy into the world, "full" = + adopt), then remove them all again; returns ms taken.</summary>
        public string TestCycle(string id, string stage)
        {
            if (!_settlements.TryGetValue(id, out Settlement s) || s.Pieces == null) return "no such streamed settlement";
            var w = System.Diagnostics.Stopwatch.StartNew();
            var made = new List<GameEntity>();
            bool hold = stage.Contains("hold");          // copies stay in the world until the next call removes them
            if (hold && _held != null)
            {
                made = _held;
                _held = null;
                long r0 = w.ElapsedMilliseconds;
                foreach (GameEntity g in made) RemoveTree(g);
                made.Clear();
                long r1 = w.ElapsedMilliseconds;
                ReleaseRemoved();
                return $"held copies removed in {r1 - r0} ms, released in {w.ElapsedMilliseconds - r1} ms; {ObjectCounts()}";
            }
            bool direct = stage.Contains("direct");   // read the piece scenes straight into the world scene (no CopyFrom)
            var m = System.Text.RegularExpressions.Regex.Match(stage, @"batch(\d+)");
            int batch = m.Success ? int.Parse(m.Groups[1].Value) : int.MaxValue;   // a fresh scratch scene every N pieces
            Scene scratch = direct ? Mission.Scene : Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_test_scratch");
            int inScratch = 0;
            double dropMs = 0, clearAllMs = 0;
            int purged = 0;
            string lateInfo = "";
            bool check = stage.Contains("check");        // slot table of the scratch scene checked after every Read
            string badPiece = null;
            foreach ((string scene, string group, Vec2 _) in s.Pieces)
            {
                if (!direct && inScratch >= batch)
                {
                    double d0 = w.Elapsed.TotalMilliseconds;
                    purged += PurgeMissionObjects(scratch);
                    scratch.ClearAll();
                    clearAllMs += w.Elapsed.TotalMilliseconds - d0;
                    scratch = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_test_scratch");
                    inScratch = 0;
                    dropMs += w.Elapsed.TotalMilliseconds - d0;
                }
                inScratch++;
                var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
                var before = MissionObjectCounts();
                scratch.Read(scene, ref init);
                if (!direct) purged += PurgeMissionObjects(scratch, before.All, before.Active);
                if (check && !direct && badPiece == null)
                {
                    string c = CheckSlotTable(scratch);
                    if (!c.Contains(" bad 0")) badPiece = $"{scene} leaves dead scratch slots ({c})";
                }
                GameEntity src = scratch.FindEntityWithName(group);
                if (src == null) continue;
                if (direct) { made.Add(src); continue; }
                if (!stage.StartsWith("read"))
                {
                    GameEntity copy = GameEntity.CopyFrom(Mission.Scene, src, !StreamOption("nophysics"), !StreamOption("noscripts"));
                    copy.SetGlobalFrame(src.GetGlobalFrame());
                    made.Add(copy);
                }
            }
            long loadMs = w.ElapsedMilliseconds;
            string holders = ScriptHolderReport(made, scratch);
            if (!direct) { purged += PurgeMissionObjects(scratch); scratch.ClearAll(); }
            scratch = null;
            if (stage.Contains("latephys"))
            {
                // Test: copies made without physics; does switching physics on create their bodies?
                int Bodies()
                {
                    int n = 0;
                    foreach (GameEntity g in made)
                    {
                        var all = new List<GameEntity>();
                        g.GetChildrenRecursive(ref all);
                        all.Add(g);
                        foreach (GameEntity e in all) if (e.HasPhysicsBody()) n++;
                    }
                    return n;
                }
                int before = Bodies();
                var pw = System.Diagnostics.Stopwatch.StartNew();
                foreach (GameEntity g in made) g.SetPhysicsState(true, true);
                long onMs = pw.ElapsedMilliseconds;
                lateInfo = $"latephys: bodies {before} before, {Bodies()} after SetPhysicsState(true) ({onMs} ms); ";
            }
            if (hold)
            {
                _held = made;
                return $"{lateInfo}{s.Pieces.Count} pieces loaded in {loadMs} ms and held in the world";
            }
            long t1 = w.ElapsedMilliseconds;
            double worstRemove = 0;
            string worstName = "";
            foreach (GameEntity g in made)
            {
                double r0 = w.Elapsed.TotalMilliseconds;
                string n = g.Name;
                RemoveTree(g);
                double r = w.Elapsed.TotalMilliseconds - r0;
                if (r > worstRemove) { worstRemove = r; worstName = n; }
            }
            made.Clear();
            long t2 = w.ElapsedMilliseconds;
            ReleaseRemoved();
            long t3 = w.ElapsedMilliseconds;
            return $"{(badPiece != null ? "FIRST BAD: " + badPiece + "; " : "")}{s.Pieces.Count} pieces, load {loadMs} ms (scratch drops {dropMs:F0}, of which ClearAll {clearAllMs:F0}; {purged} scratch mission objects purged), worst remove {worstRemove:F0} ms {worstName}, {ObjectCounts()}, clear {t1 - loadMs} ms, remove {t2 - t1} ms, release {t3 - t2} ms, total {t3} ms; world {CheckSlotTable(Mission.Scene)}; scripts {holders}";
        }

        /// <summary>Test: reads one piece scene into a scratch scene and copies its group's children into the world one
        /// at a time, logging each (name, prefab) before its copy -- the last line before a crash names the culprit.</summary>
        /// <summary>Copies a piece scene's children into the mission scene, moved as a group so their centre stands on
        /// the ground at <paramref name="at"/> (x, y; a test map is much smaller than the world the piece was cut from).
        /// Returns the collision check, to run a few frames later (physics is set up after the copy).</summary>
        public static Action TestPieceChildren(string scene, Action<string> record, Vec3 at)
        {
            int only = -1;                                       // piece:<scene>:<k> copies only child k
            int colon = scene.LastIndexOf(':');
            if (colon > 0 && int.TryParse(scene.Substring(colon + 1), out int kk)) { only = kk; scene = scene.Substring(0, colon); }
            Scene scratch = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_piece_test");
            var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
            var counts = MissionObjectCounts();
            if (scene.StartsWith("rt/"))
            {
                // Test: a piece folder written after the game started (on-demand unpacking needs this to read).
                scene = scene.Substring(3);
                string src = Path.Combine(WorldData.Root, "SceneObj", scene), name = scene + "_rt";
                string dst = Path.Combine(WorldData.Root, "SceneObj", name);
                Directory.CreateDirectory(dst);
                File.WriteAllText(Path.Combine(dst, "scene.xscene"),
                    File.ReadAllText(Path.Combine(src, "scene.xscene")).Replace($"<scene name=\"{scene}\"", $"<scene name=\"{name}\""));
                record($"piece test: wrote {name} at runtime");
                scene = name;
                scratch.Read(scene, "CalradiaWorldEngine", ref init);
            }
            else scratch.Read(scene, ref init);
            PurgeMissionObjects(scratch, counts.All, counts.Active);
            var all = new List<GameEntity>();
            scratch.GetEntities(ref all);
            GameEntity group = all.FirstOrDefault(e => e.Name.StartsWith("cwe_piece_"));
            if (group == null) { record($"piece test {scene}: no group"); return null; }
            var children = group.GetChildren().ToList();
            var placed = only >= 0 && only < children.Count ? new List<GameEntity> { children[only] } : children;
            Vec3 mean = Vec3.Zero;
            float lowest = float.MaxValue;
            foreach (GameEntity c in placed)
            {
                Vec3 o = c.GetGlobalFrame().origin;
                mean += o / placed.Count;
                lowest = Math.Min(lowest, o.z);
            }
            float groundAt = Mission.Current.Scene.GetTerrainHeight(at.AsVec2, true);
            Vec3 shift = new Vec3(at.x - mean.x, at.y - mean.y, groundAt - lowest);
            int k = 0;
            var copies = new List<(string, GameEntity)>();
            foreach (GameEntity c in children)
            {
                if (only >= 0 && k != only) { k++; continue; }
                string what = $"{c.Name} prefab {c.GetPrefabName()} scripts {string.Join(",", c.GetScriptComponents().Select(s => s.GetType().Name))}";
                Log.Info($"piece test {scene}: child {k}: {what} -- copying");
                GameEntity copy = GameEntity.CopyFrom(Mission.Current.Scene, c, true, true);
                MatrixFrame f = c.GetGlobalFrame();
                f.origin += shift;
                copy.SetGlobalFrame(f);
                Log.Info($"piece test {scene}: child {k} copied");
                copies.Add((what, copy));
                k++;
            }
            if (only >= 0 && only < children.Count && copies.Count == 1)
            {
                // The same entity copied again, side by side (40, 80, 120 m north), each with one physics treatment, for
                // the walk-into-it test: which makes a runtime copy block agents like scene-loaded entities do?
                GameEntity c = children[only];
                MatrixFrame Shifted(float dy)
                {
                    MatrixFrame f = c.GetGlobalFrame();
                    f.origin += shift + new Vec3(0f, dy, Mission.Current.Scene.GetTerrainHeight(new Vec2(at.x, at.y + dy), true) - groundAt);
                    return f;
                }
                void All(GameEntity root, Action<GameEntity> act)
                {
                    var list = new List<GameEntity>();
                    root.GetChildrenRecursive(ref list);
                    list.Add(root);
                    foreach (GameEntity x in list) act(x);
                }
                (string, Action<GameEntity>)[] treatments =
                {
                    ("B CreateVariableRatePhysics", x => x.CreateVariableRatePhysics(true)),
                    ("C SetPhysicsMoveToBatched", x => All(x, y => y.SetPhysicsMoveToBatched(true))),
                    ("D CreateVariableRatePhysics + SetPhysicsStateOnlyVariable", x => { x.CreateVariableRatePhysics(true); x.SetPhysicsStateOnlyVariable(true, true); }),
                };
                for (int t = 0; t < treatments.Length; t++)
                {
                    GameEntity v = GameEntity.CopyFrom(Mission.Current.Scene, c, true, true);
                    v.SetGlobalFrame(Shifted(40f * (t + 1)));
                    try { treatments[t].Item2(v); }
                    catch (Exception ex) { record($"collision: {treatments[t].Item1} failed: {ex.Message}"); }
                    copies.Add((treatments[t].Item1 + ": " + c.Name, v));
                }
                foreach ((string what, GameEntity v) in copies)
                {
                    var kids = new List<GameEntity>();
                    v.GetChildrenRecursive(ref kids);
                    kids.Add(v);
                    record($"collision: {what}: {kids.Count} entities, physics body {kids.Count(x => x.HasPhysicsBody())}, static body {kids.Count(x => x.HasStaticPhysicsBody())}, " +
                           $"batched-raycast {kids.Count(x => x.WeakEntity.HasBatchedRayCastPhysicsFlag())}, physics state on {kids.Count(x => x.GetPhysicsState())}");
                }
            }
            record($"piece test {scene}: all {k} children copied, moved by ({shift.x:F0}, {shift.y:F0}, {shift.z:F0}) to stand at ({at.x:F0}, {at.y:F0})");
            // Collision: a ray straight down through each copy's bounding box centre (from 40 m above its top to 40 m
            // below its bottom) must stop on the copy itself or one of its children.
            return () =>
            {
                // Control first: the test map's own entities (loaded natively, known to collide) through the same rays.
                var natives = new List<GameEntity>();
                Mission.Current.Scene.GetEntities(ref natives);
                int nctl = 0, withBox = 0;
                foreach (GameEntity e in natives)
                {
                    if (copies.Any(c => c.Item2.Pointer == e.Pointer || IsUnderEntity(e, c.Item2))) continue;
                    (Vec3 a, Vec3 b) = e.ComputeGlobalPhysicsBoundingBoxMinMax();
                    if (b.z - a.z < 1f || b.x - a.x > 300f) continue;
                    withBox++;
                    if (nctl >= 5) continue;
                    nctl++;
                    RayTest($"control (native) {e.Name} [{(e.Parent == null ? "root" : "child")}]", e, record);
                }
                record($"collision controls: {natives.Count} native entities, {withBox} with a physics box over 1 m tall");
                foreach (GameEntity e in natives)
                {
                    Vec3 gp = e.GlobalPosition;
                    if (Math.Abs(gp.x - 600f) > 15f || Math.Abs(gp.y - 600f) > 15f) continue;
                    (Vec3 a, Vec3 b) = e.ComputeGlobalPhysicsBoundingBoxMinMax();
                    record($"collision: near (600,600): '{e.Name}' prefab '{e.GetPrefabName()}' {(e.Parent == null ? "root" : "child of " + e.Parent.Name)} at ({gp.x:F1},{gp.y:F1},{gp.z:F1}) " +
                           $"children {e.ChildCount} body {e.HasBody()} phys box ({a.x:F1},{a.y:F1},{a.z:F1})..({b.x:F1},{b.y:F1},{b.z:F1}) flags {e.BodyFlag}");
                }
                int solid = 0, tried = 0;
                foreach ((string what, GameEntity copy) in copies)
                {
                    tried++;
                    if (RayTest(what, copy, record)) solid++;
                }
                record($"collision check: {solid} of {tried} copied entities stop a ray (physics present)");
                WalkTargets.Clear();
                foreach ((string what, GameEntity copy) in copies)
                {
                    (Vec3 mn, Vec3 mx) = copy.ComputeGlobalPhysicsBoundingBoxMinMax();
                    if (mx.z > mn.z) WalkTargets.Add((what, mn, mx));
                }
                // D by position: the root entity at (600, 600) in cwe_coltest; render box when it has no physics box.
                GameEntity dHouse = natives.FirstOrDefault(e => e.Parent == null && Math.Abs(e.GlobalPosition.x - 600f) < 2f && Math.Abs(e.GlobalPosition.y - 600f) < 2f);
                if (dHouse != null)
                {
                    (Vec3 pa, Vec3 pb) = dHouse.ComputeGlobalPhysicsBoundingBoxMinMax();
                    bool phys = pb.z > pa.z;
                    WalkTargets.Add(($"D loaded with the scene ({dHouse.Name}, {(phys ? "physics" : "render")} box)", phys ? pa : dHouse.GlobalBoxMin, phys ? pb : dHouse.GlobalBoxMax));
                }
                // D: the same prefab written into the test map itself (cwe_coltest), loaded with the scene like native props.
                string prefabName = copies.Count > 0 ? copies[0].Item2.GetPrefabName() : null;
                foreach (GameEntity e in natives)
                {
                    if (string.IsNullOrEmpty(prefabName) || copies.Any(c => c.Item2.Pointer == e.Pointer || IsUnderEntity(e, c.Item2))) continue;
                    if (e.GetPrefabName() != prefabName && e.Name != prefabName) continue;
                    record($"collision: scene-loaded candidate {e.Name} prefab '{e.GetPrefabName()}' parent {(e.Parent == null ? "none" : e.Parent.Name)} at {e.GlobalPosition}");
                    if (e.Parent != null) continue;
                    (Vec3 mn, Vec3 mx) = e.ComputeGlobalPhysicsBoundingBoxMinMax();
                    RayTest($"D loaded with the scene: {prefabName}", e, record);
                    if (mx.z > mn.z) WalkTargets.Add(($"D loaded with the scene: {prefabName}", mn, mx));
                }
            };
        }

        /// <summary>Physics boxes of the entities the last piece test placed (the walk-into-it test rides through each).</summary>
        public static readonly List<(string, Vec3, Vec3)> WalkTargets = new List<(string, Vec3, Vec3)>();

        /// <summary>Rays straight down through an entity's physics box centre: the scene ray cast (default and no
        /// excluded flags, fixed-physics variant) and the entity's own RayHitEntity (it and each child).</summary>
        public static bool RayTest(string what, GameEntity e, Action<string> record)
        {
            (Vec3 min, Vec3 max) = e.ComputeGlobalPhysicsBoundingBoxMinMax();
            if (max.z <= min.z) { record($"collision: {what}: no physics box"); return false; }
            Vec3 mid = (min + max) * 0.5f;
            var top = new Vec3(mid.x, mid.y, max.z + 40f);
            var bottom = new Vec3(mid.x, mid.y, min.z - 40f);
            Scene sc = Mission.Current.Scene;
            string Hit(bool any, float d, WeakGameEntity h) => any ? $"{(h.IsValid ? (h.Pointer == e.Pointer || IsUnder(h, e) ? "SELF " + h.Name : h.Name) : "terrain")} z {top.z - d:F1}" : "nothing";
            bool a1 = sc.RayCastForClosestEntityOrTerrain(top, bottom, out float d1, out WeakGameEntity h1, 0.01f);
            bool a2 = sc.RayCastForClosestEntityOrTerrain(top, bottom, out float d2, out WeakGameEntity h2, 0.01f, BodyFlags.None);
            bool a3 = sc.RayCastForClosestEntityOrTerrainFixedPhysics(top, bottom, out float d3, out WeakGameEntity h3, 0.01f, BodyFlags.None);
            int own = 0, kids = 0;
            float len = top.z - bottom.z;
            foreach (GameEntity c in new[] { e }.Concat(e.GetChildren()))
            {
                kids++;
                float rl = 0f;
                if (c.RayHitEntity(top, new Vec3(0f, 0f, -1f), len, ref rl)) own++;
            }
            bool self = (a1 && h1.IsValid && (h1.Pointer == e.Pointer || IsUnder(h1, e))) || (a2 && h2.IsValid && (h2.Pointer == e.Pointer || IsUnder(h2, e)));
            record($"collision: {what}: flags {e.BodyFlag} / desc {e.PhysicsDescBodyFlag}; box z {min.z:F1}..{max.z:F1} at ({mid.x:F0}, {mid.y:F0}); " +
                   $"ray {Hit(a1, d1, h1)}; no-exclude {Hit(a2, d2, h2)}; fixed {Hit(a3, d3, h3)}; RayHitEntity {own} of {kids} (self+children) -> {(self ? "SOLID" : "no hit")}");
            return self;
        }

        private static bool IsUnderEntity(GameEntity e, GameEntity root)
        {
            for (GameEntity p = e; p != null; p = p.Parent) if (p.Pointer == root.Pointer) return true;
            return false;
        }

        private static bool IsUnder(WeakGameEntity e, GameEntity root)
        {
            for (WeakGameEntity p = e; p.IsValid; p = p.Parent) if (p.Pointer == root.Pointer) return true;
            return false;
        }

        /// <summary>flora_cells_entity_flags: EntityFlags OR'ed onto a flora cell's entities as it comes in (test, build 65's tree
        /// blink). The cells' trees are native flora.bin instances drawn as plain meta-mesh components, so they miss the flora
        /// renderer's dithered LOD fade (USE_SMOOTH_FLORA_LOD_TRANSITION, grass.rs / flora_gpu_billboard.rs only) and switch LOD
        /// hard; the engine has per-entity SmoothLodTransitions (0x100000) and ComputePerComponentLod (0x800: a merged entity's
        /// thousand components each by its own distance, not the entity's). 0 = as before.</summary>
        private static void FloraCellFlags(GameEntity root, uint value)
        {
            var flags = (EntityFlags)value;
            var tree = new List<GameEntity>();
            root.GetChildrenRecursive(ref tree);
            tree.Add(root);
            foreach (GameEntity e in tree) e.EntityFlags |= flags;
        }

        private int _stallUntil = Environment.TickCount;
        public static int StallBackoffs { get; private set; }

        /// <summary>Pieces read so far (any unit): ridetour tells the frames that read one from those that did not.</summary>
        public static int PiecesRead;

        /// <summary>Run-wide Stopwatch ticks in ReadAndCopyPiece's steps -- counts, Scene.Read, purge, HasScripts, CopyFrom,
        /// LightSwitcher.Scan, the dead-slot walk -- logged with each settlement (ENGINE_PIECE_LOADS step 2: R1H's samples put
        /// 23 % of the piece reads in our own managed code, 27 % in the read's script pass, 23 % in CopyFrom).</summary>
        internal static readonly long[] PieceTimes = new long[7];
        internal static int PieceTimeCalls;

        private static string PieceTimesReport()
        {
            double ms(int i) => PieceTimes[i] * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return $"; piece steps so far ({PieceTimeCalls} reads, ms): read {ms(1):F0}, copy {ms(4):F0}, dead-slot walk {ms(6):F0}, " +
                   $"has-scripts {ms(3):F0}, light scan {ms(5):F0}, object counts {ms(0):F0}, purge {ms(2):F0}" +
                   (BattleSettings.ScratchSkipOnInit ? $"; scratch OnInits skipped {Gameplay.Patches.ScratchOnInit.Skipped}" : "") +
                   (ReadPoolReuse.Installed ? "; " + ReadPoolReuse.Report() : "") +
                   (Gameplay.Patches.ScratchUnlist.Patched ? "; " + Gameplay.Patches.ScratchUnlist.Report() : "") +
                   (Gameplay.Patches.ScriptListTrace.Patched ? $"; traced scratch drops {TraceDrops} (purge {ScratchDropPurgeMs:F0} ms, ClearAll {ScratchDropClearMs:F0} ms, worst ClearAll {TraceDropWorstMs:F0} ms); " + Gameplay.Patches.ScriptListTrace.Report() : "") +
                   "; " + AddsReport() + ProcessMemory();
        }

        /// <summary>The process's private bytes and working set (MB), for the pairs' memory rows.</summary>
        private static string ProcessMemory()
        {
            long priv, ws;
            // arrival_mem_one_call: one GetProcessMemoryInfo call instead of the Process class's machine-wide snapshot
            // (~5-6 ms on the user's PC, 11-16 ms on the test laptop, every arrival; relay audit 11-12 item 11)
            if (!BattleSettings.ArrivalMemOneCall || !ProcessMem.Read(out priv, out ws))
                using (var p = System.Diagnostics.Process.GetCurrentProcess()) { priv = p.PrivateMemorySize64 >> 20; ws = p.WorkingSet64 >> 20; }
            return $"; process private {priv} MB, working set {ws} MB; gc heap {GC.GetTotalMemory(false) >> 20} MB, " +
                   $"gen2 GCs {GC.CollectionCount(2)}; world editor tick list (scripts/waiting adds) {Gameplay.Patches.EditorListSkip.WorldEditorList()}" +
                   (Gameplay.Patches.EditorListSkip.Patched ? $", editor adds skipped {Gameplay.Patches.EditorListSkip.Skipped}" : "");
        }

        private void LoadPiece(Settlement s)
        {
            PiecesRead++;
            var w = System.Diagnostics.Stopwatch.StartNew();
            (string scene, string group, Vec2 _) = s.Pieces[s.PieceNext++];
            Step = "piece " + scene;
            try
            {
                _copyingCell = s.Cell ? s : null;
                GameEntity copy;
                // ("hangms:300 hangduring:piece_read": where a stalled Scene.Read sits, on this thread and the others.)
                string label = HangSampler.OnlyDuring != null ? HangSampler.Label : null;
                if (label != null) HangSampler.Beat("piece read");
                try { copy = ReadAndCopy(scene, group, _packDir != null ? _dataModule : null, null, w); }
                finally { _copyingCell = null; if (label != null) HangSampler.Beat(label); }
                double t0 = _lastRead;
                if (t0 >= BattleSettings.StreamStallReadMs && BattleSettings.StreamStallBackoffMs > 0)
                {
                    _stallUntil = unchecked(Environment.TickCount + (int)BattleSettings.StreamStallBackoffMs);
                    StallBackoffs++;
                    Log.Info($"settlement {s.Id}: {scene} read took {t0:F0} ms: far settlements wait {BattleSettings.StreamStallBackoffMs:F0} ms ({StallBackoffs} so far)");
                }
                if (copy != null)
                {
                    if (StreamOption("physlater"))
                    {
                        // Test: bodies switched off until the whole settlement is in, then switched on in one frame.
                        var tree = new List<GameEntity>();
                        copy.GetChildrenRecursive(ref tree);
                        tree.Add(copy);
                        s.PhysicsLater ??= new List<GameEntity>();
                        foreach (GameEntity e in tree)
                        {
                            if (!e.HasPhysicsBody() || !e.GetPhysicsState()) continue;
                            e.SetPhysicsState(false, false);
                            s.PhysicsLater.Add(e);
                        }
                    }
                    // The source stays in the scratch scene until the whole scene is dropped (every ScratchBatch
                    // pieces): a removed entity's slot keeps its stale pointer, and the next Read's script pass
                    // (0x1aa010) walks it once that memory is reused. Each Read also walks every entity already in
                    // the scratch scene, so a small one keeps reads fast.
                    s.Groups.Add(copy);
                    uint addFlags = s.FloraRow != null ? BattleSettings.FloraCellsEntityFlags : BattleSettings.PiecesEntityFlags;
                    if (addFlags != 0) FloraCellFlags(copy, addFlags);
                    Gameplay.World.TickGate.Track(copy);   // its children stop ticking while it is far from the camera
                    if (BattleSettings.CityClutterM > 0f) Gameplay.World.CityClutter.Scan(copy);   // its clutter hides by distance
                    Gameplay.World.CropCalendar.Scan(copy);   // its crop strips show the season's stage (crop_calendar)
                    if (Gameplay.World.StreamFade.Pieces) Gameplay.World.StreamFade.In(copy);   // fades in, no pop
                    if (Gameplay.PopIn.PopLog.On) Gameplay.PopIn.PopLog.Entity(s.FloraRow != null ? "flora cell" : "piece", true, copy, 10f, Gameplay.World.StreamFade.Pieces ? BattleSettings.FadeSeconds : 0f);   // (the pop-in gate)
                    Gameplay.World.FlickerAb.PieceIn(copy);   // flicker A/B: no occlusion culling while that is off
                    double t1 = w.Elapsed.TotalMilliseconds;
                    AdoptChildren(s, copy.GetChildren().ToList(), false);
                    PiecesLoaded++;
                    PieceReadsTotal++;
                    s.ReadMs += t0;
                    s.CopyMs += t1 - t0;
                    s.AdoptMs += w.Elapsed.TotalMilliseconds - t1;
                    if (w.ElapsedMilliseconds > 30)
                    {
                        // Slow pieces: what is in them (the stutter while settlements stream in).
                        var tree = new List<GameEntity>();
                        copy.GetChildrenRecursive(ref tree);
                        Log.Info($"settlement {s.Id}: slow piece {scene} {w.ElapsedMilliseconds} ms (read {t0:F0}, copy {t1 - t0:F0} [{_copySplit}], adopt {w.Elapsed.TotalMilliseconds - t1:F0}; " +
                                 $"{_inScratch} in scratch) -- {tree.Count} entities, {tree.Count(e => e.HasPhysicsBody())} bodies, " +
                                 $"{tree.Count(e => e.GetScriptComponents().Any(c => c != null))} scripted ({string.Join(",", tree.SelectMany(e => e.GetScriptComponents()).Where(c => c != null).Select(c => c.GetType().Name).Distinct().Take(4))}), " +
                                 $"top {string.Join(",", copy.GetChildren().Select(e => e.Name).Take(4))}");
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"settlement {s.Id}: piece {scene} failed: {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")} (step {Step})");
            }
            long ms = w.ElapsedMilliseconds;
            s.LoadMs += ms;
            if (ms > s.WorstPieceMs) s.WorstPiece = $"{scene} ({_lastRead:F0} ms read, {ms - _lastRead:F0} ms copy+adopt)";
            s.WorstPieceMs = Math.Max(s.WorstPieceMs, ms);
            WorstPieceMs = Math.Max(WorstPieceMs, ms);
        }

        /// <summary>Reads one piece scene into the scratch scene and copies its group entity into the world: at the
        /// group's own frame, or at place * that frame (interiors: a piece cut around a local origin, put in a pocket).
        /// module: read the scene by module name (pieces written at runtime). Pieces without scripts are copied without
        /// physics and get their bodies on a later frame within the stream budget (PhysicsLaterStep); scripted ones
        /// (gates: their door bodies are swung at once) keep the one-step copy. Null if the scene holds no such group.
        /// Sets _lastRead (ms of w spent reading). indoor: the piece belongs to an indoor scene (interiors) -- both
        /// scenes carry the atmosphere's indoor flag while it is read and copied, so its LightCycle torches and candles
        /// keep their fire (LightCycle.OnInit deletes them by day unless Scene.IsAtmosphereIndoor).</summary>
        internal GameEntity ReadAndCopy(string scene, string group, string module, MatrixFrame? place, System.Diagnostics.Stopwatch w, bool indoor = false)
        {
            LastInlineDropMs = 0;
            if (_pieceScratch != null && _inScratch >= ScratchFullAt)
            {
                long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
                DropScratch();
                LastInlineDropMs = (System.Diagnostics.Stopwatch.GetTimestamp() - d0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            }
            if (_pieceScratch == null) _pieceScratch = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_piece_scratch");   // no physics world: pieces get theirs in the world (CopyFrom createPhysics)
            // (stream_piece_merge: a merged piece counts as the pieces it holds, so the scratch scene -- which every read
            // walks -- is dropped after as many entities as before.)
            _inScratch += _shellCopy ? BattleSettings.FarShellScratchWeight : MergedWeight.TryGetValue(scene, out int weight) ? weight : 1;   // (far_shell_scratch_weight: a shell chunk counts as k pieces)
            if (!indoor) return ReadAndCopyPiece(scene, group, module, place, w);
            // An interior's torches and candles keep their fire: LightCycle.OnInit (run in the scratch scene's read and
            // again in the world copy) removes them by day unless they always burn -- a Harmony prefix
            // (Gameplay/Interiors/InteriorLighting) marks them so while this flag is up. (Writing the scenes' atmosphere
            // indoor flag instead -- a raw byte of the live world scene, flipped per piece while the render threads read
            // it -- coincided with two crashes that left no trace, 2026-10-14.)
            CopyingIndoorPiece = true;
            try
            {
                return ReadAndCopyPiece(scene, group, module, place, w);
            }
            finally
            {
                CopyingIndoorPiece = false;
            }
        }

        /// <summary>The scratch drop the last ReadAndCopy made before its read, ms (0 = none): FarShells' chunk log.</summary>
        internal double LastInlineDropMs;
        /// <summary>FarShells (far_shells_drop_own_frame): whether a scratch scene exists, its reads and the drop mark.</summary>
        internal bool ScratchFull(out int inScratch, out int fullAt) { inScratch = _inScratch; fullAt = ScratchFullAt; return _pieceScratch != null; }
        /// <summary>FarShells (far_shells_drop_own_frame): drops the scratch scene now, on a frame without a read; ms.</summary>
        internal double DropScratchNow()
        {
            long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_pieceScratch != null) DropScratch();
            return (System.Diagnostics.Stopwatch.GetTimestamp() - d0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>True while an interior's piece is read and copied (see ReadAndCopy).</summary>
        internal static bool CopyingIndoorPiece;

        /// <summary>The loader of the open world now (FarShells).</summary>
        internal static NativeSettlementLoader CurrentLoader => _current;

        private bool _shellCopy;
        private Settlement _copyingCell;
        private Vec2 _player;
        private readonly HashSet<Settlement> _farBodyCells = new HashSet<Settlement>();

        /// <summary>A unit's stream-in radius: city cells city_cell_in_m, battle tiles stream_in_tiles_m (0 = as settlements),
        /// settlements StreamIn.</summary>
        /// <summary>A near-props unit (tile_k*: the rock pilot's rocks): small things on the ground, streamed like flora.</summary>
        private static bool Near(Settlement s) =>
            s.Kind == "tile" && s.Id != null && s.Id.StartsWith("tile_k", StringComparison.Ordinal);

        /// <summary>A streamed flora cell (tile_flora.cells_xml, FLORA_ENTITY_STREAMING.md): 1 = near kinds (tile_fn, 128 m cells),
        /// 2 = shrubs and trees (tile_ff, 256 m cells), 0 = not one.</summary>
        private static int FloraCell(Settlement s) =>
            s.Kind != "tile" || s.Id == null ? 0 : s.Id.StartsWith("tile_fn", StringComparison.Ordinal) ? 1 : s.Id.StartsWith("tile_ff", StringComparison.Ordinal) ? 2 : 0;

        private static float InOf(Settlement s) =>
            s.Cell ? BattleSettings.CityCellInM : Near(s) ? BattleSettings.NearPropsInM :
            FloraCell(s) == 1 ? BattleSettings.FloraCellsNearInM : FloraCell(s) == 2 ? BattleSettings.FloraCellsFarInM :
            s.Kind == "tile" && BattleSettings.StreamInTilesM > 0f ? BattleSettings.StreamInTilesM : StreamIn;

        /// <summary>Its removal radius: the stream-in radius plus the same margin as settlements (city cells: city_cell_out_m).</summary>
        private static float OutOf(Settlement s) =>
            s.Cell ? Math.Max(BattleSettings.CityCellOutM, BattleSettings.CityCellInM + 50f) :
            Near(s) ? Math.Max(BattleSettings.NearPropsOutM, BattleSettings.NearPropsInM + 50f) :
            FloraCell(s) == 1 ? Math.Max(BattleSettings.FloraCellsNearOutM, BattleSettings.FloraCellsNearInM + 50f) :
            FloraCell(s) == 2 ? Math.Max(BattleSettings.FloraCellsFarOutM, BattleSettings.FloraCellsFarInM + 50f) : InOf(s) + (StreamOut - StreamIn);

        /// <summary>How near a unit's pieces are unpacked: InOf + UnpackAhead, but always inside its removal radius. A near-props unit
        /// (tile_k: in 450 m, out 600 m) unpacked within 1,050 m while the unpacked-but-never-loaded pass deleted it beyond 600 m, so
        /// between the two it unpacked and was deleted again every frame (build 46 playtest: tile_k49_51 8,001 times, ~35 ms apart).
        /// City cells (in 300 m, out 400 m) had the same gap; settlements (2,500 + 600 against 3,200) never did.</summary>
        private static float UnpackWithin(Settlement s) => Math.Min(InOf(s) + UnpackAhead, OutOf(s) - 50f);

        /// <summary>The scene.xscene a shipped scene name is read from (the world data's SceneObj, else the running module's),
        /// or null when neither folder exists.</summary>
        internal static string SceneFile(string scene)
        {
            foreach (string root in new[] { WorldData.Root, ModulePaths.Own })
            {
                string f = Path.Combine(root, "SceneObj", scene, "scene.xscene");
                if (File.Exists(f)) return f;
            }
            return null;
        }

        /// <summary>A far shell's chunk (Gameplay/World/FarShells): read and copied like a piece, without physics bodies
        /// or script callbacks (it is only ever seen from kilometres away).</summary>
        internal GameEntity ReadShellChunk(string scene, string group, System.Diagnostics.Stopwatch w)
        {
            // A chunk scene whose folder is gone is never opened: the engine's xml loader writes through the failed open's
            // handle and crashes (Native+0x71D3A0; far shells deleted by the start-up cleanup, 2026-10-26). FarShells skips it.
            if (!Directory.Exists(Path.Combine(WorldData.Root, "SceneObj", scene)) && !Directory.Exists(Path.Combine(ModulePaths.Own, "SceneObj", scene)))
                return null;
            _shellCopy = true;
            try { return ReadAndCopy(scene, group, null, null, w); }
            finally { _shellCopy = false; }
        }

        /// <summary>FarShells: the settlement's stand-in becomes the far shell (shell != null) or goes back to the baked map
        /// model (null). Everything the loader does with its stand-in (shown while the pieces are not all in, faded out
        /// when they are, back as they go) then happens to the shell. The new stand-in takes the old one's state.</summary>
        internal bool SwapStandIn(string id, GameEntity shell)
        {
            if (_settlements == null || !_settlements.TryGetValue(id, out Settlement s)) return false;
            GameEntity old = s.Far;
            // Whether a shell stands in is its own flag, not "BakedFar is set": a port has no map model (no cwe_far_ group;
            // Far starts null), so the swap back returned early and left Far on the shell's holder, which FarShells then
            // removed. The next swap-in hid that removed holder, and the loader's stand-in fade wrote to it as the port's
            // pieces came in: Native+0x331C00 / 0x32939A on a worker's frame-move task, town_V7_port, 5 of 5 (perf lane,
            // build 49b, 2026-10-27).
            if (shell != null)
            {
                if (!s.ShellIn) s.BakedFar = old;
                Gameplay.World.StreamFade.Forget(old);
                old?.SetVisibilityExcludeParents(false);
                s.Far = shell;
                s.ShellIn = true;
            }
            else
            {
                if (!s.ShellIn) return false;
                Gameplay.World.StreamFade.Forget(old);
                s.Far = s.BakedFar;   // (null for a port: no stand-in, as before the shell came)
                s.BakedFar = null;
                s.ShellIn = false;
            }
            s.Far?.SetAlpha(1f);
            s.Far?.SetVisibilityExcludeParents(!s.Shown);
            return true;
        }

        /// <summary>FarShells: removes a far shell's holder (the stand-in must have been swapped back first).</summary>
        internal void RemoveShell(GameEntity holder)
        {
            if (holder == null) return;
            RemoveTree(holder);
            if (!StreamOption("forcegc")) holder.ManualInvalidate();
        }

        private GameEntity ReadAndCopyPiece(string scene, string group, string module, MatrixFrame? place, System.Diagnostics.Stopwatch w)
        {
            var init = new SceneInitializationData(false) { DoNotUseLoadingScreen = true, InitSkyboxFromStart = false };
            long tq0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var before = MissionObjectCounts();
            PieceTimes[0] += System.Diagnostics.Stopwatch.GetTimestamp() - tq0;
            PieceTimeCalls++;
            if (StreamOption("tracepieces")) Log.Info($"piece {scene}: read ({_inScratch} in scratch{(_shellCopy ? ", far shell chunk" : "")})");
            long tq1 = System.Diagnostics.Stopwatch.GetTimestamp();
            // scratch_skip_oninit: no script OnInit in the scratch scene when the world copy runs its own (createScripts); a far
            // shell's chunk is copied without scripts, so its scratch OnInit (the only one it gets) stays as it was.
            if (!_shellCopy && !StreamOption("noscripts")) Gameplay.Patches.ScratchOnInit.Begin();
            try
            {
                if (module != null) _pieceScratch.Read(scene, module, ref init);   // written at runtime: read by module
                else _pieceScratch.Read(scene, ref init);
            }
            finally { Gameplay.Patches.ScratchOnInit.End(); }
            PieceTimes[1] += System.Diagnostics.Stopwatch.GetTimestamp() - tq1;
            long tq2 = System.Diagnostics.Stopwatch.GetTimestamp();
            PurgeMissionObjects(_pieceScratch, before.All, before.Active);
            PieceTimes[2] += System.Diagnostics.Stopwatch.GetTimestamp() - tq2;
            if (StreamOption("tracepieces")) Log.Info($"piece {scene}: copy");
            double t0 = w.Elapsed.TotalMilliseconds;
            _lastRead = t0;
            GameEntity src = _pieceScratch.FindEntityWithName(group);
            if (src == null) return null;
            // Stream option "physnow": every piece in one step (A/B tests). A far shell's chunk: no bodies, no scripts.
            bool shell = _shellCopy;
            long tq3 = System.Diagnostics.Stopwatch.GetTimestamp();
            bool later = !shell && !StreamOption("physnow") && !StreamOption("nophysics") && !HasScripts(src);
            PieceTimes[3] += System.Diagnostics.Stopwatch.GetTimestamp() - tq3;
            long tq4 = System.Diagnostics.Stopwatch.GetTimestamp();
            GameEntity copy = GameEntity.CopyFrom(Mission.Scene, src, !shell && !StreamOption("nophysics") && !later, !shell && !StreamOption("noscripts"));
            if (!shell && !later && !StreamOption("nophysics")) OneStepCopies++;
            PieceTimes[4] += System.Diagnostics.Stopwatch.GetTimestamp() - tq4;
            double tCopied = w.Elapsed.TotalMilliseconds;
            if (StreamOption("flagcheck")) FlagCheck(scene, src, copy);   // flicker suspects: do copies keep every entity and visibility flag?
            if (StreamOption("prewarmcheck")) PrewarmCheck(scene, copy);  // ... and did the prewarm scene load their meshes and materials?
            long tq5 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!shell && !CopyingIndoorPiece) Gameplay.World.LightSwitcher.Scan(copy);   // its torches, lit by the night (LightSwitcher)
            if (!shell && !CopyingIndoorPiece) Gameplay.World.VineLook.Apply(copy);   // our vine bays without the native shine (vine_leaf_matte)
            PieceTimes[5] += System.Diagnostics.Stopwatch.GetTimestamp() - tq5;
            MatrixFrame frame = src.GetGlobalFrame();
            copy.SetGlobalFrame(place.HasValue ? place.Value.TransformToParent(frame) : frame);
            double tFramed = w.Elapsed.TotalMilliseconds;
            // Agents (and the scene's ordinary ray casts) collide only with variable-rate physics bodies: a scene's own
            // entities get theirs when it loads, but a copy made at runtime has only the fixed-rate body, and people
            // and horses walked through every streamed wall, house and rock.
            if (shell) { }
            else if (later)
            {
                Settlement cell = _copyingCell;
                if (cell != null && (cell.Centre - _player).Length > BattleSettings.CityCellPhysicsM)
                {
                    // A city cell beyond city_cell_physics_m: no bodies until the player comes near (StreamStep).
                    (cell.BodiesFar ??= new List<GameEntity>()).Add(copy);
                    _farBodyCells.Add(cell);
                }
                else
                {
                    _bodiesLater.Enqueue(copy);
                    if (WorkingOnSettlement()) _settlementBodiesLater.Add(copy);
                }
                _bodiesPending.Add(copy);
            }
            else if (!StreamOption("novarphys")) copy.CreateVariableRatePhysics(true);
            _copySplit = $"copyfrom {tCopied - t0:F0}, frame {tFramed - tCopied:F0}, var-rate physics {w.Elapsed.TotalMilliseconds - tFramed:F0}";
            // The source stays in the scratch scene until the whole scene is dropped (every ScratchBatch pieces): a
            // removed entity's slot keeps its stale pointer, and the next Read's script pass (0x1aa010) walks it once
            // that memory is reused. Each Read also walks every entity already in the scratch scene, so a small one
            // keeps reads fast.
            if (!StreamOption("forcegc")) src.ManualInvalidate();
            // An entity removed from the scratch scene (a script removing its own helpers in OnInit) keeps its slot until a
            // tick that never comes, with a null scene, and the next Read's script pass walks it (crash at 0x3BE6E9).
            // Seen: LightCycle's torch children by day (now kept, InteriorLighting.LightCyclePrefix). Whatever else does
            // it: the scratch scene goes before the next Read.
            long tq6 = System.Diagnostics.Stopwatch.GetTimestamp();
            int dead = DeadScratchSlots(_pieceScratch);
            PieceTimes[6] += System.Diagnostics.Stopwatch.GetTimestamp() - tq6;
            if (dead > 0)
            {
                Log.Info($"piece {scene}: {dead} removed entities left in the scratch scene -- dropped before the next read");
                DropScratch();
            }
            return copy;
        }

        /// <summary>Live slots of a scene's entity table whose entity no longer names that scene: entities removed from a
        /// scene that has not been ticked since. The table is the one the Read script pass walks (0x1AA083): scene+0x99118
        /// data, +0x99120 count, 16-byte entries (live when the high dword of the first qword is set, entity at +8); an
        /// entity's scene is at +0x20 (null once removed). Read with ReadProcessMemory, which fails instead of faulting
        /// on a stale pointer.</summary>
        private static int DeadScratchSlots(Scene scene)
        {
            try
            {
                // Two scene offsets of one engine build: read only when the build is the one they were found in
                // (TerrainLod's stamp check), not after a game update (engine review 2026-10-22, finding 2).
                if (scene == null || !TerrainLod.Ready) return 0;
                IntPtr sp = TerrainLod.ScenePointer(scene);
                if (sp == IntPtr.Zero) return 0;
                IntPtr table = Marshal.ReadIntPtr(sp + 0x99118);
                long n = Marshal.ReadInt64(sp + 0x99120);
                if (table == IntPtr.Zero || n <= 0 || n > 0x100000) return 0;
                IntPtr self = GetCurrentProcess();
                var buf = new byte[8];
                int dead = 0;
                for (long i = 0; i < n; i++)
                {
                    IntPtr entry = table + (int)(i * 16);
                    if ((Marshal.ReadInt64(entry) & unchecked((long)0xFFFFFFFF00000000)) == 0) continue;
                    IntPtr entity = Marshal.ReadIntPtr(entry + 8);
                    if (entity == IntPtr.Zero) continue;
                    if (!ReadProcessMemory(self, entity + 0x20, buf, (IntPtr)8, out _) || BitConverter.ToInt64(buf, 0) != sp.ToInt64()) dead++;
                }
                return dead;
            }
            catch (Exception) { return 0; }
        }

        /// <summary>Stream option "prewarmcheck" (flicker lane, S2): every mesh and material name of the prewarm scene, so
        /// each copied piece can be checked for a resource the prewarm did not cover (a first-time load at its first
        /// appearance). The names of the prewarm scene's entities' meshes (MetaMesh -> Mesh name and material name).</summary>
        private static HashSet<string> _prewarmNames;
        private static int _prewarmMisses, _prewarmChecked;

        private static void RecordPrewarm(Scene scratch)
        {
            try
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                var all = new List<GameEntity>();
                scratch.GetEntities(ref all);
                foreach (GameEntity e in all) CollectNames(e, names, null);
                _prewarmNames = names;
                Log.Info($"prewarmcheck: {names.Count} distinct mesh and material names in the prewarm scene ({all.Count} entities)");
            }
            catch (Exception e) { Log.Info($"prewarmcheck: record failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Mesh and material names under an entity (its own components only; children are walked by the caller
        /// through the tree) into names; misses (names not in have) collected when have is given.</summary>
        private static void CollectNames(GameEntity e, HashSet<string> names, HashSet<string> have, List<string> misses = null)
        {
            int n = e.GetComponentCount(GameEntity.ComponentType.MetaMesh);
            for (int i = 0; i < n; i++)
            {
                MetaMesh mm = e.GetMetaMesh(i);
                if (mm == null) continue;
                int k = mm.MeshCount;
                for (int j = 0; j < k; j++)
                {
                    Mesh m = mm.GetMeshAtIndex(j);
                    if (m == null) continue;
                    string mn = "mesh:" + System.Text.RegularExpressions.Regex.Replace(m.Name ?? "", @"(\.lod\d+)?\.\d+$", "");   // duplicate meshes in one entity carry ".N" suffixes
                    string mat = null;
                    try { mat = "mat:" + m.GetMaterial()?.Name; } catch (Exception) { }
                    foreach (string s in new[] { mn, mat })
                    {
                        if (s == null) continue;
                        if (have == null) names.Add(s);
                        else if (!have.Contains(s) && names.Add(s)) misses?.Add(s);
                    }
                }
            }
        }

        /// <summary>After a copy, with "prewarmcheck": the piece's mesh and material names the prewarm scene lacked.</summary>
        private static void PrewarmCheck(string piece, GameEntity copy)
        {
            if (_prewarmNames == null) return;
            try
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var misses = new List<string>();
                var stack = new Stack<GameEntity>();
                stack.Push(copy);
                int entities = 0;
                while (stack.Count > 0)
                {
                    GameEntity x = stack.Pop();
                    entities++;
                    CollectNames(x, seen, _prewarmNames, misses);
                    int c = x.ChildCount;
                    for (int i = 0; i < c; i++) stack.Push(x.GetChild(i));
                }
                _prewarmChecked++;
                _prewarmMisses += misses.Count;
                Log.Info($"prewarmcheck {piece}: {entities} entities, {misses.Count} names not in the prewarm scene{(misses.Count > 0 ? ": " + string.Join(", ", misses.Take(12)) : "")} (total {_prewarmMisses} misses in {_prewarmChecked} pieces)");
            }
            catch (Exception e) { Log.Info($"prewarmcheck {piece}: failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Stream option "flagcheck" (flicker lane, S2): the copied tree against its source, entity by entity in
        /// child order -- EntityFlags (LOD, occlusion, tick), EntityVisibilityFlags, child count, mesh count -- the first
        /// mismatches logged per piece. A copy that lost a flag is a flicker suspect (plan section 2 (d)).</summary>
        private static void FlagCheck(string piece, GameEntity src, GameEntity copy)
        {
            try
            {
                int checkedCount = 0, bad = 0;
                var lines = new List<string>();
                void Walk(GameEntity a, GameEntity b, int depth)
                {
                    checkedCount++;
                    string why = null;
                    if (a.EntityFlags != b.EntityFlags) why = $"flags {a.EntityFlags} -> {b.EntityFlags}";
                    else if (a.EntityVisibilityFlags != b.EntityVisibilityFlags) why = $"visibility {a.EntityVisibilityFlags} -> {b.EntityVisibilityFlags}";
                    else if (a.ChildCount != b.ChildCount) why = $"children {a.ChildCount} -> {b.ChildCount}";
                    else if (a.GetComponentCount(GameEntity.ComponentType.MetaMesh) != b.GetComponentCount(GameEntity.ComponentType.MetaMesh)) why = $"meshes {a.GetComponentCount(GameEntity.ComponentType.MetaMesh)} -> {b.GetComponentCount(GameEntity.ComponentType.MetaMesh)}";
                    if (why != null)
                    {
                        bad++;
                        if (lines.Count < 8) lines.Add($"{new string(' ', depth)}{a.Name}: {why}");
                        if (a.ChildCount != b.ChildCount) return;
                    }
                    int n = Math.Min(a.ChildCount, b.ChildCount);
                    for (int i = 0; i < n; i++) Walk(a.GetChild(i), b.GetChild(i), depth + 1);
                }
                Walk(src, copy, 0);
                Log.Info($"flagcheck {piece}: {checkedCount} entities compared, {bad} differ{(bad > 0 ? ": " + string.Join("; ", lines) : "")}");
            }
            catch (Exception e) { Log.Info($"flagcheck {piece}: failed: {e.GetType().Name}: {e.Message}"); }
        }

        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);

        /// <summary>A copy whose physics bodies are still waiting for PhysicsLaterStep.</summary>
        internal bool BodiesPending(GameEntity copy) => _bodiesPending.Contains(copy);

        /// <summary>Takes a copy out of the deferred-bodies queue (it is being removed).</summary>
        internal void ForgetBodies(GameEntity copy) => _bodiesPending.Remove(copy);

        /// <summary>Removes a copied piece (one Remove on its root; see RemoveTree).</summary>
        internal void RemovePiece(GameEntity root)
        {
            _bodiesPending.Remove(root);
            RemoveTree(root);
            if (!StreamOption("forcegc")) root.ManualInvalidate();
        }

        /// <summary>Drops the scratch scene (after a batch of pieces from elsewhere, e.g. a settlement's interiors).</summary>
        internal void ReleaseScratch() => DropScratch();

        /// <summary>Milliseconds the settlement streaming spent this frame, and the per-frame streaming budget: other
        /// streamed content (interiors) spends only what is left.</summary>
        public double StreamSpentMs { get; private set; }
        /// <summary>Every frame's StreamSpentMs added up: ridetour puts the loader's own time beside each frame's wall time.</summary>
        public static double StreamMsTotal;
        public static double BudgetMs => StreamBudgetMs;

        /// <summary>stream_piece_merge: a settlement pack written out with k consecutive manifest pieces (the builder's grid
        /// order: neighbours) in one scene -- the first piece's scene, named "&lt;first&gt;_m", its group holding the children of
        /// all k groups (stream_settlements.py writes every piece's group with the settlement's own transform; a piece whose
        /// group transform differs, or whose text is not in the builder's form, starts a new merge). Returns the pieces to
        /// load (scene, group, mean centre); written = folders written.</summary>
        /// <summary>stream_piece_merge: how many built pieces a merged scene holds (by its scene name).</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> MergedWeight =
            new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        internal static List<(string Scene, string Group, Vec2 At)> UnpackMerged(string pack, string obj, List<(string Scene, string Group, Vec2 At)> manifest, int k, out int written)
        {
            byte[] data = File.ReadAllBytes(pack);
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            int o = 0;
            while (o < data.Length)
            {
                int nl1 = Array.IndexOf(data, (byte)'\n', o);
                string name = System.Text.Encoding.UTF8.GetString(data, o, nl1 - o);
                int nl2 = Array.IndexOf(data, (byte)'\n', nl1 + 1);
                int len = int.Parse(System.Text.Encoding.UTF8.GetString(data, nl1 + 1, nl2 - nl1 - 1), CultureInfo.InvariantCulture);
                texts[name] = System.Text.Encoding.UTF8.GetString(data, nl2 + 1, len);
                o = nl2 + 1 + len;
            }
            var result = new List<(string Scene, string Group, Vec2 At)>();
            int count = 0;
            var utf8 = new System.Text.UTF8Encoding(false);
            void Write(string scene, string text)
            {
                string dir = Path.Combine(obj, scene);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "scene.xscene"), text, utf8);
                count++;
            }
            // The builder's form: <game_entity name="{group}" mobility="0">{transform}<children>{body}</children></game_entity>
            bool Parts(string text, string group, out int bodyStart, out int bodyEnd, out string head)
            {
                bodyStart = bodyEnd = -1; head = null;
                int g = text.IndexOf("<game_entity name=\"" + group + "\"", StringComparison.Ordinal);
                if (g < 0) return false;
                int c = text.IndexOf("<children>", g, StringComparison.Ordinal);
                int e = text.LastIndexOf("</children></game_entity>", StringComparison.Ordinal);
                if (c < 0 || e < c) return false;
                head = text.Substring(text.IndexOf('>', g) + 1, c - text.IndexOf('>', g) - 1);   // the group's transform
                bodyStart = c + "<children>".Length;
                bodyEnd = e;
                return true;
            }
            var chunk = new List<(string Scene, string Group, Vec2 At, string Text)>();
            void Flush()
            {
                if (chunk.Count == 0) return;
                if (chunk.Count == 1)
                {
                    Write(chunk[0].Scene, chunk[0].Text);
                    result.Add((chunk[0].Scene, chunk[0].Group, chunk[0].At));
                }
                else
                {
                    var first = chunk[0];
                    Parts(first.Text, first.Group, out int bs, out int be, out string _);
                    var body = new System.Text.StringBuilder(first.Text.Length * chunk.Count);
                    foreach (var p in chunk)
                    {
                        Parts(p.Text, p.Group, out int s0, out int e0, out string _);
                        body.Append(p.Text, s0, e0 - s0);
                    }
                    string merged = first.Scene + "_m";
                    MergedWeight[merged] = chunk.Count;
                    string text = first.Text.Substring(0, bs) + body + first.Text.Substring(be);
                    text = text.Replace("<scene name=\"" + first.Scene + "\"", "<scene name=\"" + merged + "\"");
                    Write(merged, text);
                    Vec2 sum = Vec2.Zero;
                    foreach (var p in chunk) sum += p.At;
                    result.Add((merged, first.Group, sum * (1f / chunk.Count)));
                }
                chunk.Clear();
            }
            string chunkHead = null;
            foreach ((string scene, string group, Vec2 at) in manifest)
            {
                if (!texts.TryGetValue(scene, out string text)) continue;
                if (!Parts(text, group, out int _, out int _, out string head))
                {
                    Flush();
                    chunk.Add((scene, group, at, text));
                    Flush();
                    chunkHead = null;
                    continue;
                }
                if (chunk.Count > 0 && (head != chunkHead || chunk.Count >= k)) Flush();
                if (chunk.Count == 0) chunkHead = head;
                chunk.Add((scene, group, at, text));
            }
            Flush();
            written = count;
            return result;
        }

        /// <summary>A pack file (stream_settlements.py / stream_interiors.py: "name\nlength\n" + scene.xscene bytes per
        /// piece) written out as SceneObj/&lt;name&gt;/scene.xscene folders under obj; returns the piece count.</summary>
        internal static int UnpackTo(string pack, string obj)
        {
            int n = 0;
            byte[] data = File.ReadAllBytes(pack);
            int o = 0;
            while (o < data.Length)
            {
                int nl1 = Array.IndexOf(data, (byte)'\n', o);
                string name = System.Text.Encoding.UTF8.GetString(data, o, nl1 - o);
                int nl2 = Array.IndexOf(data, (byte)'\n', nl1 + 1);
                int len = int.Parse(System.Text.Encoding.UTF8.GetString(data, nl1 + 1, nl2 - nl1 - 1), CultureInfo.InvariantCulture);
                string dir = Path.Combine(obj, name);
                Directory.CreateDirectory(dir);
                using (var fs = new FileStream(Path.Combine(dir, "scene.xscene"), FileMode.Create, FileAccess.Write)) fs.Write(data, nl2 + 1, len);
                o = nl2 + 1 + len;
                n++;
            }
            return n;
        }

        private bool _navFirst;
        private readonly Queue<GameEntity> _bodiesLater = new Queue<GameEntity>();
        /// <summary>Those of settlements and city cells: flora_bodies_hold waits for these, not for a flora cell's or a tile's.</summary>
        private readonly HashSet<GameEntity> _settlementBodiesLater = new HashSet<GameEntity>();
        private readonly HashSet<GameEntity> _bodiesPending = new HashSet<GameEntity>();
        private long _bodyTicks, _bodyWorst;
        private int _bodies;

        private static bool HasScripts(GameEntity root)
        {
            var tree = new List<GameEntity>();
            root.GetChildrenRecursive(ref tree);
            tree.Add(root);
            foreach (GameEntity e in tree)
            {
                foreach (ScriptComponentBehavior c in e.GetScriptComponents())
                {
                    if (c != null) return true;
                }
            }
            return false;
        }

        /// <summary>Physics bodies of pieces copied without them (static and variable-rate), at least one piece a frame
        /// while any wait, then within the stream budget. Agents meet them only hundreds of metres later.</summary>
        private void PhysicsLaterStep()
        {
            _bodiesMsThisFrame = 0;
            long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { PhysicsLaterBodies(); }
            finally
            {
                _bodiesMsThisFrame = (System.Diagnostics.Stopwatch.GetTimestamp() - s0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                BodiesMsTotal += _bodiesMsThisFrame;
            }
        }

        /// <summary>TEST ONLY (diag_static_ceiling, Gameplay/Battle/StaticCeiling): the loader's mission tick does nothing while set.</summary>
        internal static bool DiagHold;
        /// <summary>Entities whose deferred bodies were switched on, since start-up (the physxchurn report's per-window count).</summary>
        internal static int DeferredBodyEntities;
        /// <summary>Flora trunk and rock bodies made, since start-up (the same).</summary>
        internal static int FloraBodiesMade;
        private int _addsWait;
        /// <summary>Frames that switched deferred bodies on, frames physics_adds_window held them, the pieces switched on and
        /// the worst add frame's time (ms) -- the add-frame census for the pairs.</summary>
        public static int AddFrames, AddFramesHeld, AddPieces;
        /// <summary>Pieces read and copied (a scripted piece gets its bodies in the copy) and settlements whose held bodies
        /// were switched on at their end, since start-up: with AddFrames, every way the loader makes static bodies.</summary>
        public static int PieceReadsTotal, SettlementBodyBursts;
        /// <summary>Pieces copied with their bodies in the copy itself (scripted ones: CopyFrom createPhysics), since start-up.</summary>
        public static int OneStepCopies;
        public static int BodyEvents => AddFrames + PieceReadsTotal + SettlementBodyBursts;
        public static double AddFrameWorstMs;

        internal static string AddsReport() =>
            $"deferred-body add frames {AddFrames} ({AddPieces} pieces, worst {AddFrameWorstMs:F1} ms), held {AddFramesHeld} " +
            $"(physics_adds_window {BattleSettings.PhysicsAddsWindow}; released early by the reach guard {EarlyReleases}, " +
            $"of which the reach unread {ReachUnread}; closest held piece to anything {(ClosestHeldM == float.MaxValue ? "-" : ClosestHeldM.ToString("F0") + " m")})";

        /// <summary>physics_adds_window's reach guard: releases forced because something could touch a waiting piece (or the
        /// reach couldn't be read), and the closest anything came to a piece that stayed held.</summary>
        public static int EarlyReleases, ReachUnread;
        public static float ClosestHeldM = float.MaxValue;
        private readonly List<Vec3> _reach = new List<Vec3>();
        private bool _reachOk;
        private long _reachAt;
        private int _reachQueued = -1, _earlyLogs;

        /// <summary>True when any waiting piece's box is within physics_adds_reach_m of an agent, a missile, a siege weapon or a
        /// stepped-world PhysX dynamic (Gameplay.World.PhysicsReach, G3's parking set), or when that can't be read. The reach is
        /// gathered every 0.25 s and whenever pieces joined the queue; nothing covers 30 m in that time.</summary>
        private bool PieceInReach()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            bool fresh = _reachQueued != _bodiesLater.Count ||
                         (now - _reachAt) * 4 >= System.Diagnostics.Stopwatch.Frequency;
            if (!fresh) return false;   // the same pieces against the same reach: held, as last checked
            _reachAt = now; _reachQueued = _bodiesLater.Count;
            _reachOk = Gameplay.World.PhysicsReach.Gather(Mission, _reach);
            if (!_reachOk) { ReachUnread++; EarlyLog("the reach could not be read (PhysX dynamics)"); return true; }
            float r = BattleSettings.PhysicsAddsReachM, r2 = r * r, best2 = float.MaxValue;
            foreach (GameEntity e in _bodiesLater)
            {
                if (e == null || !_bodiesPending.Contains(e) || e.Scene == null) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                if (lo.x > hi.x) { lo = hi = e.GlobalPosition; }
                foreach (Vec3 q in _reach)
                {
                    float d2 = Gameplay.World.PhysicsReach.BoxDistanceSquared(q, lo, hi);
                    if (d2 < best2) best2 = d2;
                    if (d2 < r2)
                    {
                        EarlyLog($"{e.Name} has something {Math.Sqrt(d2):F0} m from its box (reach {r:F0} m)");
                        return true;
                    }
                }
            }
            if (best2 < float.MaxValue) ClosestHeldM = Math.Min(ClosestHeldM, (float)Math.Sqrt(best2));
            return false;
        }

        private void EarlyLog(string why)
        {
            if (_earlyLogs++ < 40) Log.Info($"settlements: physics_adds_window released {_bodiesLater.Count} waiting pieces early: {why}");
            else if (_earlyLogs == 41) Log.Info("settlements: physics_adds_window early releases: further ones only counted");
        }

        private void PhysicsLaterBodies()
        {
            if (_bodiesLater.Count == 0) { _addsWait = 0; return; }
            // physics_adds_window=F: the bodies wait F-1 frames, then all that wait go on one frame (one static merge).
            int window = BattleSettings.PhysicsAddsWindow;
            double budget = _budget;
            if (window > 1)
            {
                // the reach guard: held only while nothing that can touch a stepped-world body is within physics_adds_reach_m of
                // any waiting piece (or the reach can't be read); else everything waiting goes now, as with the switch off
                bool early = _addsWait + 1 < window && PieceInReach();
                if (early) EarlyReleases++;
                if (!early && ++_addsWait < window) { AddFramesHeld++; return; }
                budget = Math.Max(_budget, BattleSettings.PhysicsAddsCapMs);
            }
            AddFrames++;
            long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { PhysicsLaterDrain(budget); }
            finally
            {
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - f0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (ms > AddFrameWorstMs) AddFrameWorstMs = ms;
                if (_bodiesLater.Count == 0) _addsWait = 0;   // else the rest go next frame
            }
        }

        private void PhysicsLaterDrain(double budget)
        {
            while (_bodiesLater.Count > 0)
            {
                GameEntity e = _bodiesLater.Dequeue();
                _settlementBodiesLater.Remove(e);
                if (!_bodiesPending.Remove(e)) continue;   // its settlement was unloaded first
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    e.SetPhysicsState(true, true);
                    if (!StreamOption("novarphys")) e.CreateVariableRatePhysics(true);
                }
                catch (Exception ex)
                {
                    Log.Info($"settlements: deferred bodies failed: {ex.GetType().Name}: {ex.Message}");
                }
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                _bodyTicks += took;
                _bodies++;
                DeferredBodyEntities++;
                AddPieces++;
                if (took > _bodyWorst) _bodyWorst = took;
                double ms = took * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (ms > 30) Log.Info($"settlements: deferred bodies of {e.Name} took {ms:F0} ms");
                if (_streamClock.Elapsed.TotalMilliseconds >= budget) break;
            }
        }
        private string _copySplit = "";
        private const int RemovePerFrame = 3;
        private const float IdleMove = 25f, IdleRecheck = 2f;
        private bool _idle;
        private Vec2 _idleAt;
        private float _idleFor, _lastFrameMs;
        private int _skipped, _skipRun;
        private bool _farFrame;
        /// <summary>This frame's deferred-body time (PhysicsLaterStep), every frame's added up (ridetour's split), and the frames
        /// stream_bodies_own_frame kept free of a read.</summary>
        private double _bodiesMsThisFrame;
        private bool _bodiesSkipped;
        public static double BodiesMsTotal;
        public static int BodyFramesSkipped;
        private readonly System.Diagnostics.Stopwatch _frameClock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>Imports the settlement's next navmesh piece (settlement_nav.py) and attaches it: interior
        /// unconnected, footprint ring + bridge connected (joins the static countryside navmesh), scripted faces
        /// (gates, ladders) connected.</summary>
        private void ImportNavPiece(Settlement s)
        {
            string prefab = s.NavPrefabs[s.NavNext++];
            Step = "navmesh import " + prefab;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int idStart = Mission.GetNextDynamicNavMeshIdStart();
            Mission.Scene.ImportNavigationMeshPrefab(prefab, idStart);
            long tImport = clock.ElapsedMilliseconds;
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            MatrixFrame identity = MatrixFrame.Identity;
            e.SetFrame(ref identity);
            if (Mission.Scene.IsAnyFaceWithId(idStart + 1)) e.AttachNavigationMeshFaces(idStart + 1, isConnected: false);
            long tAttach1 = clock.ElapsedMilliseconds;
            if (Mission.Scene.IsAnyFaceWithId(idStart + 2)) e.AttachNavigationMeshFaces(idStart + 2, isConnected: true);
            long tAttach2 = clock.ElapsedMilliseconds;
            if (s.PieceSpecials.TryGetValue(prefab, out Dictionary<int, int> specials))
            {
                foreach (KeyValuePair<int, int> kv in specials)
                {
                    int id = idStart + kv.Key;
                    if (!Mission.Scene.IsAnyFaceWithId(id)) continue;
                    e.AttachNavigationMeshFaces(id, isConnected: true);
                    if (!s.SpecialFaces.TryGetValue(kv.Value, out List<int> ids)) s.SpecialFaces[kv.Value] = ids = new List<int>();
                    ids.Add(id);
                }
                ApplyNavState(s);
            }
            // Dynamic faces are validated for the pathfinder when their entity's frame changes (the Naval DLC's ship
            // bridges switch this on); ours never move, so validate them once now -- without it agents only reach
            // the settlement by walking straight at their target.
            for (int local = 1; local < 50; local++)
            {
                if (Mission.Scene.IsAnyFaceWithId(idStart + local)) e.SetUpdateValidtyOnFrameChangedOfFacesWithId(idStart + local, true);
            }
            long tSpecials = clock.ElapsedMilliseconds;
            e.SetFrame(ref identity);
            long tFrame = clock.ElapsedMilliseconds;
            e.UpdateAttachedNavigationMeshFaces();
            if (s.HasBridge && s.NavNext == s.NavPrefabs.Count) s.BridgeFaceId = idStart + 2;
            s.NavLive.Add(e);
            if (clock.ElapsedMilliseconds > 30)
                Log.Info($"settlement {s.Id}: navmesh piece {prefab} took {clock.ElapsedMilliseconds} ms (import {tImport}, attach interior {tAttach1 - tImport}, " +
                         $"attach ring {tAttach2 - tAttach1}, specials+validity {tSpecials - tAttach2}, set frame {tFrame - tSpecials}, update {clock.ElapsedMilliseconds - tFrame})");
            if (s.NavNext == s.NavPrefabs.Count)
            {
                Log.Info($"settlement {s.Id}: navmesh loaded ({s.NavPrefabs.Count} pieces, last took {clock.ElapsedMilliseconds} ms, " +
                         $"scripted face ids {string.Join(",", s.SpecialFaces.Keys.OrderBy(k => k))}), scene faces now {Mission.Scene.GetNavMeshFaceCount()}");
            }
        }

        private static string RowKey(string prefab, float x, float y) =>
            prefab + "@" + Math.Round(x * 4f) + "," + Math.Round(y * 4f);

        private GameEntity Spawn(Settlement s, string[] f)
        {
            try
            {
                var inv = CultureInfo.InvariantCulture;
                float F(int i) => float.Parse(f[i], inv);
                var frame = new MatrixFrame(new Mat3(new Vec3(F(5), F(6), F(7)), new Vec3(F(8), F(9), F(10)), new Vec3(F(11), F(12), F(13))),
                                            new Vec3(F(2), F(3), F(4)));
                if (f[0] == "mesh")
                {
                    return CreateMeshEntity(Mission.Scene, f[1], f[14], frame);
                }
                GameEntity e = GameEntity.Instantiate(Mission.Scene, f[1], frame, false);
                e?.CreateVariableRatePhysics(true);   // agent collision (see LoadPiece)
                if (e != null && e.HasScriptComponent("CastleGate"))
                {
                    InitGate(s, e);
                }
                return e;
            }
            catch (Exception ex)
            {
                if (Failed < 5)
                {
                    Log.Info($"settlement entity {f[1]} failed: {ex.Message}");
                }
                return null;
            }
        }

        /// <summary>A non-prefab scene entity: its meta meshes by name plus its static collision body.</summary>
        internal static GameEntity CreateMeshEntity(Scene scene, string meshes, string body, MatrixFrame frame)
        {
            GameEntity entity = GameEntity.CreateEmpty(scene, false);
            int added = 0;
            foreach (string name in meshes.Split(';'))
            {
                MetaMesh mm = MetaMesh.GetCopy(name, false, true);
                if (mm != null)
                {
                    entity.AddMultiMesh(mm);
                    added++;
                }
            }
            entity.SetFrame(ref frame);
            if (!string.IsNullOrEmpty(body))
            {
                PhysicsShape shape = PhysicsShape.GetFromResource(body, true);
                if (shape != null)
                {
                    entity.AddPhysics(1f, Vec3.Zero, shape, Vec3.Zero, Vec3.Zero, PhysicsMaterial.GetFromIndex(0), true, 0);
                    entity.CreateVariableRatePhysics(false);   // agent collision (see LoadPiece)
                }
            }
            if (added == 0)
            {
                entity.Remove(0);
                return null;
            }
            return entity;
        }

        /// <summary>The town of a city cell's unit id: city_&lt;town&gt;_c&lt;ix&gt;_&lt;iy&gt; (city_build.py) -> &lt;town&gt;.</summary>
        static string CityOfCell(string unit)
        {
            string rest = unit.Substring("city_".Length);
            int b = rest.LastIndexOf('_');
            int a = b > 0 ? rest.LastIndexOf('_', b - 1) : -1;
            return a > 0 ? rest.Substring(0, a) : rest;
        }
    }
}
