using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// The siege works as the player sees them (R-136, BRIEF_SIEGE_WORKS parts 1, 3, 5 and 6): what stands in the engine yard for
    /// each engine and stage, where the men work at it and with which native work spot, who does which job, what is raised along
    /// the front at each stage of the preparations, and what each man's work sounds like. Game-free (no TaleWorlds types), so
    /// the tests compile this file as it is; SiegeCampVisible places what it says.
    ///
    /// Frames: an engine's pieces and spots are in the engine's frame (F metres towards the walls, R metres to the right, seen
    /// from the camp looking at the walls). The front's pieces are in the works line's frame (S metres along the line, the
    /// camp's Side; O metres back towards the camp, the camp's Out). Yaws are radians added to the engine's or the line's
    /// facing (the walls).
    ///
    /// Every prefab and action named here is native (Native, SandBox, NavalDLC prefabs; Native action_sets; Native
    /// sound_event_data): checked offline by tools/check_data.py and SiegeWorksPlanTests.
    /// </summary>
    public static class SiegeWorksPlan
    {
        // ------------------------------------------------------------------ engines

        /// <summary>The shape an engine is built in.</summary>
        public enum Shape { Ram, Tower, Trebuchet, Mangonel, Ballista, Other }

        /// <summary>A native SiegeEngineType's StringId (DefaultSiegeEngineTypes) to the shape it is built in.</summary>
        public static Shape ShapeOf(string engineId)
        {
            switch (engineId)
            {
                case "ram": case "improved_ram": return Shape.Ram;
                case "siege_tower_level1": case "siege_tower_level2": return Shape.Tower;
                case "trebuchet": case "fire_trebuchet": case "bricole": return Shape.Trebuchet;
                case "onager": case "fire_onager": case "catapult": case "fire_catapult": return Shape.Mangonel;
                case "ballista": case "fire_ballista": return Shape.Ballista;
                default: return Shape.Other;
            }
        }

        /// <summary>The native engine prefab an engine is at its last stage and when finished (null: none, the scaffold stays).
        /// Placed bare (no script callbacks), as NativeSettlementLoader.SetSiege places the scene's siege spawners: an inert
        /// prop, its broken parts hidden (they are visible="false" in the prefab) and their bodies switched off.</summary>
        public static string FinishedPrefab(string engineId)
        {
            switch (engineId)
            {
                case "ram": case "improved_ram": return "batteringram_a";
                case "siege_tower_level1": return "siege_tower_9m";
                case "siege_tower_level2": return "siege_tower_12m";
                case "trebuchet": case "bricole": return "trebuchet_a";
                case "fire_trebuchet": return "trebuchet_a_fire";
                case "onager": case "catapult": return "mangonel_a";
                case "fire_onager": case "fire_catapult": return "mangonel_a_fire";
                case "ballista": return "ballista_a";
                case "fire_ballista": return "ballista_a_fire";
                default: return null;
            }
        }

        /// <summary>Children of a bare engine prefab to hide: native's editor markers (the men's standing marks, targeting and
        /// collider volumes) that its scripts would hide at init.</summary>
        public static readonly string[] MarkerMeshes = { "icon_man", "barrier_sphere", "editor_cube", "barrier" };

        /// <summary>Of the markers, those whose bodies go too (the men's marks, the targeting volume); the agent collider and
        /// barrier keep theirs, so no one walks into the engine.</summary>
        public static readonly string[] MarkerNoBody = { "icon_man", "barrier_sphere" };

        /// <summary>Added to the yard's facing for a native engine prefab: the yard's frame props face the walls along their
        /// local x (SiegeCampVisible's convention), a native engine along its local y (its frame's f, the way it rolls and
        /// shoots). Unproven in a game: the test words ask that the engines face the walls.</summary>
        public const float EngineYaw = -(float)Math.PI / 2f;

        /// <summary>The child entity that holds an engine's broken parts (hidden, but with dynamic bodies: switched off).</summary>
        public const string BrokenChild = "destroyed";

        /// <summary>The hidden broken states whose bodies a bare prefab switches off: native's and Persistent Bannerlord's
        /// "destroyed", and the PB watchtower's "state2" (both visible="false" in their prefabs).</summary>
        public static readonly string[] BrokenChildren = { BrokenChild, "state2" };

        /// <summary>An engine's half length (along F) and half width (along R), metres. The ram and the towers are their native
        /// prefabs' visible meshes, measured offline (tools/baker/native_geom.py's tpac reader, 2026-11-29: the old 2.0 m half
        /// width put the ram's hammer man inside it); the trebuchet and mangonel are skinned (their bodies are not meta meshes)
        /// and stay estimates; the ballista (x -0.60..0.61, y -1.24..1.28) is kept roomy.</summary>
        public static (float HalfLength, float HalfWidth) Footprint(Shape s)
        {
            switch (s)
            {
                case Shape.Ram: return (4.1f, 3.3f);      // batteringram_a's meshes: x -3.00..3.27, y -4.07..4.03 (forward +y)
                case Shape.Tower: return (4.1f, 3.5f);    // siege_tower_9m y -2.67..3.17, 12m x -3.44..3.40, y -2.67..4.08
                case Shape.Trebuchet: return (4.5f, 3.5f);
                case Shape.Mangonel: return (2.5f, 2.0f);
                case Shape.Ballista: return (1.5f, 1.4f);
                default: return (3.0f, 3.0f);
            }
        }

        /// <summary>The room an engine's place takes along the yard's row: its width with the planks on one side and the bench on
        /// the other (EnginePieces), and a gap for the men between two places.</summary>
        public static float YardWidth(Shape s) => 2f * Footprint(s).HalfWidth + 2.5f + 1.6f + 3f + 1.3f + 4f;

        /// <summary>Each engine's place along the yard's row (metres along the camp's Side, the row centred on 0), side by side by
        /// their widths.</summary>
        public static float[] YardOffsets(IReadOnlyList<Shape> shapes)
        {
            int n = shapes?.Count ?? 0;
            var at = new float[n];
            float total = 0f;
            for (int i = 0; i < n; i++) total += YardWidth(shapes[i]);
            float x = -total / 2f;
            for (int i = 0; i < n; i++)
            {
                float w = YardWidth(shapes[i]);
                at[i] = x + w / 2f;
                x += w;
            }
            return at;
        }

        /// <summary>The last stage: the engine is built (native IsConstructed).</summary>
        public const int Built = 4;

        /// <summary>An engine's stage: 0 to 3 from its construction progress (SiegeCrew.EngineStage), 4 when built.</summary>
        public static int StageOf(bool constructed, float progress) => constructed ? Built : SiegeCrew.EngineStage(progress);

        public enum PieceKind { Frame, Timber, Bench, Engine, Front, Kit, Cover }

        /// <summary>A prop to place: the prefab, where (in its frame: see the class), its yaw, and the radius it covers on the
        /// ground (for the layout checks: two pieces closer than their radii overlap). <see cref="Stage"/>: for native's
        /// scaffold, the building stage to show (its stage children above it hidden); -1 for any other prefab.</summary>
        public struct Piece
        {
            public string Prefab;
            public float A, B, Yaw, Radius;
            public PieceKind Kind;
            public int Stage;
            public override string ToString() => Stage >= 0 ? $"{Prefab}[{Stage}]@({A:F1},{B:F1})" : $"{Prefab}@({A:F1},{B:F1})";
        }

        private static Piece P(string prefab, float a, float b, float yaw, float radius, PieceKind kind, int stage = -1) =>
            new Piece { Prefab = prefab, A = a, B = b, Yaw = yaw, Radius = radius, Kind = kind, Stage = stage };

        /// <summary>Native's scaffold: one prefab, its four building stages its children (castle_scaffold_a_00..03, not prefabs
        /// of their own: tools/check_data.py indexes root prefabs only, and these sit inside props_siege.xml's castle_scaffold_a).</summary>
        public const string Scaffold = "castle_scaffold_a";

        /// <summary>The ground native's scaffold is taken to cover (one prefab, one size, whatever the engine). Measured offline
        /// (2026-11-29): x -2.24..1.23, y -2.79..2.83, only 1.1 m tall; its stage children are separate sides (01, 02, 03 at
        /// y -2.4, x +1.0, y +2.4), so they add up, and child 00 lies 3 m under its origin (stage 0 shows nothing). A low
        /// scaffold, not a tall frame: siege_works_pb_yard raises a tower in Persistent Bannerlord's watchtower frame instead.</summary>
        public const float ScaffoldRadius = 2.2f;

        /// <summary>The wood pile's distance behind an engine's middle (towards the camp): past its footprint and past stage 0's
        /// planks for the smallest engine.</summary>
        public static float PileBack(Shape s) => Math.Max(Footprint(s).HalfLength, 1.7f) + 3.5f;

        /// <summary>The name of the scaffold's stage child <paramref name="stage"/> (0 to 3).</summary>
        public static string ScaffoldChild(int stage) => "castle_scaffold_a_0" + stage;

        /// <summary>Whether the scaffold's stage children add up (stage 2 shows children 00, 01 and 02) or replace each other
        /// (only 02). Added up: their meshes, measured offline, are four separate sides of one frame (see ScaffoldRadius).</summary>
        public const bool ScaffoldCumulative = true;

        /// <summary>Whether the scaffold's stage child <paramref name="child"/> shows at building stage <paramref name="stage"/>.</summary>
        public static bool ScaffoldShows(int child, int stage) => ScaffoldCumulative ? child <= stage : child == stage;

        /// <summary>The frames an engine is raised in, by its shape and stage (1 or 2): native's scaffold at a building stage, a
        /// long low pair for a ram, one tall frame for a tower or a trebuchet's uprights, a low one for a mangonel or a ballista.</summary>
        private static IEnumerable<Piece> Frames(Shape s, int stage)
        {
            switch (s)
            {
                case Shape.Ram:
                    yield return P(Scaffold, -ScaffoldRadius, 0f, 0f, ScaffoldRadius, PieceKind.Frame, Math.Min(3, stage - 1));
                    yield return P(Scaffold, ScaffoldRadius, 0f, 0f, ScaffoldRadius, PieceKind.Frame, Math.Min(3, stage - 1));
                    break;
                case Shape.Tower:
                    yield return P(Scaffold, 0f, 0f, 0f, ScaffoldRadius, PieceKind.Frame, Math.Min(3, stage + 1));
                    break;
                case Shape.Trebuchet:
                    yield return P(Scaffold, 0f, 0f, 0f, ScaffoldRadius, PieceKind.Frame, Math.Min(3, stage));
                    break;
                case Shape.Mangonel:
                    yield return P(Scaffold, 0f, 0f, 0f, ScaffoldRadius, PieceKind.Frame, Math.Min(3, stage - 1));
                    break;
                case Shape.Ballista:
                    yield return P(Scaffold, 0f, 0f, 0f, ScaffoldRadius, PieceKind.Frame, 0);
                    break;
                default:
                    yield return P(Scaffold, 0f, 0f, 0f, ScaffoldRadius, PieceKind.Frame, Math.Min(3, stage));
                    break;
            }
        }

        /// <summary>What stands for an engine at a stage, in the engine's frame (A = F, B = R):
        /// <list type="bullet">
        /// <item>0: the timber laid out where it will stand (planks), the saw bench and the wood pile;</item>
        /// <item>1, 2: its frames (<see cref="Frames"/>), with the planks, bench and pile;</item>
        /// <item>3: the engine itself (<paramref name="finishedPrefab"/>), the men finishing it, with the bench and pile; native's
        ///   last scaffold stage where there is no engine prefab;</item>
        /// <item>4 (built): the engine and the timber left over (a wood heap); the heap alone without a prefab.</item>
        /// </list>
        /// The planks lie on the right, the bench (a log trestle) on the left and the wood pile behind (towards the camp), clear
        /// of the footprint. All native (the old yard's lumberjack_* pieces are an outside mod's: check_data KNOWN).</summary>
        public static List<Piece> EnginePieces(Shape s, int stage, string finishedPrefab) => EnginePieces(s, stage, finishedPrefab, false);

        /// <summary>Persistent Bannerlord's pieces (the team's permission, 2026-11-29; native meshes rearranged, no .tpac), copied
        /// into CalradiaWorldEngine/Prefabs/pb_siege_works.xml with their names kept.</summary>
        public const string PbTowerFrame = "pb_wood_watch_tower_destroyable", PbKit = "pb_buildable_constructor", PbPavise = "pb_deployed_pavise";
        public static readonly string[] PbGabions = { "pb_buildable_earth_baskets", "pb_buildable_earth_sack" };

        /// <summary>Whether a piece is placed bare (no script callbacks, markers hidden, broken states' bodies off): the finished
        /// engines and every Persistent Bannerlord piece (their DestructableComponent and SynchedMissionObject scripts are native,
        /// but a prop must not take hits or sync).</summary>
        public static bool PlaceBare(Piece p) => p.Kind == PieceKind.Engine || IsPb(p.Prefab);
        public static bool IsPb(string prefab) => prefab != null && prefab.StartsWith("pb_", StringComparison.Ordinal);

        /// <summary>The builder's kit's place (pb_buildable_constructor: x -1.12..1.26, y -0.52..1.05): at the engine's front
        /// right corner, past the hammer man and clear of the pavises.</summary>
        public static (float A, float B) KitAt(Shape s) => (Footprint(s).HalfLength + 1.8f, Footprint(s).HalfWidth + 2.2f);

        /// <summary>An engine's pieces with Persistent Bannerlord's (<paramref name="pb"/>, siege_works_pb_yard): a tower is raised
        /// in the watchtower's frame at stages 1 and 2 (posts and a 5 m platform: x -1.47..1.57, y -2.66..3.29, 8.5 m high), not
        /// native's 1.1 m scaffold; every engine has the builder's kit (timber, rope, cloth, a stake) by it while it is raised;
        /// an engine that shoots (trebuchet, mangonel, ballista) has two pavises before it from stage 3 (its crew's cover).</summary>
        public static List<Piece> EnginePieces(Shape s, int stage, string finishedPrefab, bool pb)
        {
            var (hl, hw) = Footprint(s);
            var list = new List<Piece>();
            Piece planks = P("bd_planks_a", 0f, hw + 2.5f, 0f, 1.6f, PieceKind.Timber);
            Piece bench = P("log_bench_pine_a_unsittable", 0.5f, -(hw + 3f), (float)Math.PI / 2f, 1.3f, PieceKind.Bench);
            Piece pile = P("bd_wood_heap_c", -PileBack(s), 0f, 0f, 1.8f, PieceKind.Timber);
            if (stage >= Built)
            {
                if (finishedPrefab != null) list.Add(P(finishedPrefab, 0f, 0f, 0f, Math.Max(hl, hw), PieceKind.Engine));
                list.Add(P("bd_wood_heap_f", -(hl + 2.5f), hw + 2f, 0f, 1.8f, PieceKind.Timber));
                if (pb && finishedPrefab != null) AddCover(list, s);
                return list;
            }
            if (stage <= 0)
            {
                list.Add(P("bd_planks_a", -1.7f, 0f, 0f, 1.6f, PieceKind.Timber));
                list.Add(P("bd_planks_a", 1.7f, 0f, 0f, 1.6f, PieceKind.Timber));
            }
            else if (stage == 3)
                list.AddRange(finishedPrefab != null ? new[] { P(finishedPrefab, 0f, 0f, 0f, Math.Max(hl, hw), PieceKind.Engine) } : Frames(s, 3));
            else if (pb && s == Shape.Tower)
                list.Add(P(PbTowerFrame, 0f, 0f, 0f, 3.7f, PieceKind.Frame));   // its corner: (1.57, 3.29)
            else
                list.AddRange(Frames(s, stage));
            if (pb)
            {
                var (ka, kb) = KitAt(s);
                list.Add(P(PbKit, ka, kb, 0f, 1.3f, PieceKind.Kit));
                if (stage >= 3) AddCover(list, s);
            }
            list.Add(planks);
            list.Add(bench);
            list.Add(pile);
            return list;
        }

        /// <summary>Whether an engine shoots (its crew stands behind pavises).</summary>
        public static bool Shoots(Shape s) => s == Shape.Trebuchet || s == Shape.Mangonel || s == Shape.Ballista;

        /// <summary>The pavise's front (its kite shield, the prop stick behind on -y) faces local +y; yaw -pi/2 turns it to the
        /// walls (the frame's local +x).</summary>
        public const float PaviseYaw = -(float)Math.PI / 2f;

        private static void AddCover(List<Piece> list, Shape s)
        {
            if (!Shoots(s)) return;
            var (hl, _) = Footprint(s);
            list.Add(P(PbPavise, hl + 2f, -1.3f, PaviseYaw, 0.9f, PieceKind.Cover));
            list.Add(P(PbPavise, hl + 2f, 1.3f, PaviseYaw, 0.9f, PieceKind.Cover));
        }

        // ------------------------------------------------------------------ jobs and their native work spots

        /// <summary>What a man does at the works.</summary>
        public enum Job
        {
            /// <summary>Digging the trench along the works (sp_npc_villager_shoveling / sp_npc_farmer_digging).</summary>
            Digger,
            /// <summary>Cutting timber in the yard (sp_villager_woodcutter).</summary>
            Woodcutter,
            /// <summary>Hammering at the engine's side (the shipyard carpenter: sp_villager_shipyard_repair).</summary>
            Hammer,
            /// <summary>Hammering overhead, fitting the beams (sp_npc_repair_upside_set's hammering point).</summary>
            HammerHigh,
            /// <summary>Sawing planks at the bench (sp_villager_sawing).</summary>
            Sawyer,
            /// <summary>Lifting timber off the pile (sp_npc_pick_up_from_ground_set).</summary>
            Carrier,
            /// <summary>Driving stakes along the front with a mallet (sp_npc_repair_set's hammering point).</summary>
            StakeDriver,
        }

        /// <summary>A native work spot: its prefab and the AnimationPoint loop to take in it (a set's other points stand idle).</summary>
        public struct Spot
        {
            public string Prefab, Loop;
        }

        /// <summary>The native work spot of a job (the <paramref name="i"/>th man at it, for the two digging spots).</summary>
        public static Spot SpotOf(Job job, int i = 0)
        {
            switch (job)
            {
                case Job.Digger: return i % 2 == 0 ? new Spot { Prefab = "sp_npc_villager_shoveling", Loop = "act_npc_villager_shoveling" }
                                                   : new Spot { Prefab = "sp_npc_farmer_digging", Loop = "act_npc_farmer_digging" };
                case Job.Woodcutter: return new Spot { Prefab = "sp_villager_woodcutter", Loop = "act_villager_sawing" };
                case Job.Hammer: return new Spot { Prefab = "sp_villager_shipyard_repair", Loop = "act_shipyard_worker_repair_loop" };
                case Job.HammerHigh: return new Spot { Prefab = "sp_npc_repair_upside_set", Loop = "act_repair_upside" };
                case Job.Sawyer: return new Spot { Prefab = "sp_villager_sawing", Loop = "act_villager_sawing" };
                case Job.Carrier: return new Spot { Prefab = "sp_npc_pick_up_from_ground_set", Loop = "act_pick_up_from_ground" };
                case Job.StakeDriver: return new Spot { Prefab = "sp_npc_repair_set", Loop = "act_repair" };
                default: throw new ArgumentOutOfRangeException(nameof(job));
            }
        }

        /// <summary>Where a man stands to work (in its frame) and the point he faces.</summary>
        public struct Place
        {
            public Job Job;
            public float A, B, FaceA, FaceB;
        }

        /// <summary>The places of the men at an engine at a stage, in order of need (the first men go to the first places):
        /// a hammerer at its right side, the sawyer at the bench, a carrier at the pile, a second hammerer overhead at its
        /// left (once there is a frame). None once it is built. Each stands clear of the footprint and faces his work.</summary>
        public static List<Place> EnginePlaces(Shape s, int stage)
        {
            var list = new List<Place>();
            if (stage >= Built) return list;
            var (hl, hw) = Footprint(s);
            list.Add(new Place { Job = Job.Hammer, A = 0.6f, B = hw + 0.9f, FaceA = 0.6f, FaceB = 0f });
            list.Add(new Place { Job = Job.Sawyer, A = 0.5f + 1.6f, B = -(hw + 3f), FaceA = 0.5f, FaceB = -(hw + 3f) });
            list.Add(new Place { Job = Job.Carrier, A = -PileBack(s) + 2f, B = 0.4f, FaceA = -PileBack(s), FaceB = 0f });
            if (stage >= 1) list.Add(new Place { Job = Job.HammerHigh, A = -0.8f, B = -(hw + 0.9f), FaceA = -0.8f, FaceB = 0f });
            return list;
        }

        /// <summary>Where a man works: an engine (its index in the yard), the works, or the yard's timber.</summary>
        public const int AtWorks = -1, AtTimber = -2;

        /// <summary>A man's work: his job, the engine he works at (or <see cref="AtWorks"/>, <see cref="AtTimber"/>) and his
        /// place's index there (at the works or the timber, his index among the men there).</summary>
        public struct Task
        {
            public Job Job;
            public int Engine, Slot;
            /// <summary>A stable name: the same task keeps the same man across scans.</summary>
            public string Key => Engine >= 0 ? $"e{Engine}.{Slot}:{Job}" : Engine == AtWorks ? $"w{Slot}:{Job}" : $"t{Slot}";
            public override string ToString() => Key;
        }

        /// <summary>Who does what (siege_works_engines, siege_works_barricades): every third man cuts timber (as SiegeCrew.JobOf);
        /// of the rest, turn about to the engines and to the works, the engines taking their places in order across the engines
        /// (every engine's first hammerer before any second man). With no engine place left the rest go to the works, with the
        /// works done to the engines; with neither, to the timber. At the works the men dig, and with the barricades on every
        /// second one drives stakes.</summary>
        /// <param name="men">The workers the camp keeps (SiegeCrew.WorkersWanted).</param>
        /// <param name="engines">For each engine in the yard, its places now (EnginePlaces); null or empty: no engine work.</param>
        public static List<Task> Assign(int men, IReadOnlyList<List<Place>> engines, bool worksOpen, bool barricades)
        {
            var tasks = new List<Task>(Math.Max(0, men));
            int engineCount = engines?.Count ?? 0, maxPlaces = 0;
            for (int e = 0; e < engineCount; e++) maxPlaces = Math.Max(maxPlaces, engines[e]?.Count ?? 0);
            int slot = 0, engine = 0, works = 0, timber = 0, turn = 0;
            for (int i = 0; i < men; i++)
            {
                if (i % 3 == 2) { tasks.Add(new Task { Job = Job.Woodcutter, Engine = AtTimber, Slot = timber++ }); continue; }
                bool engineFree = NextEnginePlace(engines, maxPlaces, ref slot, ref engine);
                bool toEngine = engineFree && (!worksOpen || turn % 2 == 0);
                turn++;
                if (toEngine)
                {
                    tasks.Add(new Task { Job = engines[engine][slot].Job, Engine = engine, Slot = slot });
                    if (++engine >= engineCount) { engine = 0; slot++; }
                }
                else if (worksOpen)
                {
                    tasks.Add(new Task { Job = barricades && works % 2 == 1 ? Job.StakeDriver : Job.Digger, Engine = AtWorks, Slot = works });
                    works++;
                }
                else tasks.Add(new Task { Job = Job.Woodcutter, Engine = AtTimber, Slot = timber++ });
            }
            return tasks;
        }

        /// <summary>The next engine place (slot, engine) at or after the given one, round the engines slot by slot; false when
        /// every place is taken.</summary>
        private static bool NextEnginePlace(IReadOnlyList<List<Place>> engines, int maxPlaces, ref int slot, ref int engine)
        {
            int n = engines?.Count ?? 0;
            while (slot < maxPlaces)
            {
                for (; engine < n; engine++)
                    if (slot < (engines[engine]?.Count ?? 0)) return true;
                engine = 0;
                slot++;
            }
            return false;
        }

        // ------------------------------------------------------------------ the front (siege_works_barricades)

        /// <summary>The works line's pieces (SiegeCampVisible): a barricade every <see cref="Spacing"/> m, <see cref="SiegeCrew.Works"/> of them.</summary>
        public const float Spacing = 9f;

        /// <summary>The works line's half length: from its middle to its last barricade.</summary>
        public static float HalfLine => (SiegeCrew.Works - 1) / 2f * Spacing;

        /// <summary>The flanks' palisade sections: per side, raised two at stage 3 and two at stage 4.</summary>
        public const int FlankSections = 4;
        public const float FlankStep = 4.5f;
        private static readonly string[] Palisade = { "battania_castle_keep_wood_stake_a", "battania_castle_keep_wood_stake_b", "battania_castle_keep_wood_stake_c", "battania_castle_keep_wood_stake_d", "battania_castle_keep_wood_stake_e" };

        /// <summary>What the barricades switch adds along the front as the works go from stage <paramref name="fromStage"/>
        /// (-1: none) to <paramref name="toStage"/>, in the line's frame (A = S along the line, B = O back towards the camp):
        /// a row of stakes 6 m before each barricade raised in that range (towards the walls: the stakes break a sally's
        /// charge; sturgia_arena_stakes_a), and from stage 3 the palisade on the flanks, running back from the line's ends
        /// towards the camp (Battanian keep stakes), two sections a side per stage.</summary>
        public static List<Piece> FrontPieces(int fromStage, int toStage) => FrontPieces(fromStage, toStage, false);

        /// <summary>The front with Persistent Bannerlord's earth baskets and sacks (<paramref name="pb"/>, siege_works_pb_front):
        /// native's barricades are about 3 m wide on a 9 m spacing, so the line read as posts with 6 m holes; each gap gets a
        /// gabion row (baskets of earth, x -1.70..1.72) or a sack wall (x -1.82..1.93), turned along the line, half way between
        /// the two barricades' alternating depths (B 0 and 2), as the barricade closing it is raised.</summary>
        public static List<Piece> FrontPieces(int fromStage, int toStage, bool pb)
        {
            var list = new List<Piece>();
            var (first, end) = SiegeCrew.Barricades(fromStage, toStage);
            for (int i = first; i < end; i++)
                list.Add(P("sturgia_arena_stakes_a", (i - (SiegeCrew.Works - 1) / 2f) * Spacing, -6f, 0f, 2.5f, PieceKind.Front));
            if (pb)
                for (int i = Math.Max(first, 1); i < end; i++)
                    list.Add(P(PbGabions[i % 2], (i - 0.5f - (SiegeCrew.Works - 1) / 2f) * Spacing, 1f, (float)Math.PI / 2f, 1.9f, PieceKind.Front));
            for (int stage = Math.Max(fromStage + 1, 3); stage <= toStage; stage++)
                for (int k = (stage - 3) * 2; k < (stage - 2) * 2 && k < FlankSections; k++)
                    for (int side = -1; side <= 1; side += 2)
                        list.Add(P(Palisade[(k + (side > 0 ? 2 : 0)) % Palisade.Length], side * (HalfLine + 5f), k * FlankStep, (float)Math.PI / 2f, 2.2f, PieceKind.Front));
            return list;
        }

        /// <summary>The stake drivers' places at the works stage being raised now (<paramref name="stage"/> 0 to 3: the next
        /// quarter's barricades), in the line's frame: 1.3 m behind each new stake row's place, facing it. Empty when the works are
        /// done.</summary>
        public static List<Place> StakePlaces(int stage)
        {
            var list = new List<Place>();
            if (stage >= 4) return list;
            var (first, end) = SiegeCrew.Barricades(stage, stage + 1);
            for (int i = first; i < end; i++)
            {
                float s = (i - (SiegeCrew.Works - 1) / 2f) * Spacing;
                list.Add(new Place { Job = Job.StakeDriver, A = s, B = -4.7f, FaceA = s, FaceB = -6f });
            }
            return list;
        }

        // ------------------------------------------------------------------ sound (siege_works_sound)

        /// <summary>The native foley loop of a man's work (sound_event_data: 20 m reach; the long ones are the work animations'
        /// own lengths, restarted when they end), null where his work has none.</summary>
        public static string FoleyOf(Job job, int i = 0)
        {
            switch (job)
            {
                case Job.Digger: return i % 2 == 0 ? "event:/mission/movement/foley/villager/villager_shoveling" : "event:/mission/movement/foley/villager/villager_digging_01";
                case Job.Woodcutter: case Job.Sawyer: return "event:/mission/movement/foley/shipyard_worker/villager_sawing";
                case Job.Hammer: return "event:/mission/movement/foley/shipyard_worker_repair_loop";
                case Job.HammerHigh: case Job.StakeDriver: return "event:/mission/movement/foley/shipyard_worker/shipyard_worker_repair_loop_2";
                default: return null;
            }
        }

        /// <summary>A man's foley starts within this of the player and stops beyond <see cref="FoleyStop"/> (the events reach 20 m;
        /// a margin so they do not start and stop on a walker at the edge).</summary>
        public const float FoleyReach = 35f, FoleyStop = 45f;

        /// <summary>The foreman's shout (VoiceType.Yell, as the market keepers and town criers call), seconds between two: a
        /// value in [min, max] drawn from <paramref name="u"/> in [0, 1). Only while men work and the player is within
        /// <see cref="ShoutReach"/> of the yard.</summary>
        public static float ShoutGap(double u) => 25f + (float)(Math.Max(0.0, Math.Min(1.0, u)) * 35.0);
        public const float ShoutReach = 90f;
    }
}
