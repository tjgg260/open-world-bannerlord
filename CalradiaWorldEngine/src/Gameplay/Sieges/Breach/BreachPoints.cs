using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Objects.Siege;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>
    /// Player-chosen breach points (tools/re/SIEGE_WISHLIST.md 2; tools/design/SIEGE_WISHLIST_PLAN.md B1-B5): ladders, and
    /// siege towers, at any stretch of a besieged settlement's walls the player chose in the camp (<see cref="BreachPlan"/>).
    /// Each spot is probed (<see cref="WallProbe"/>), then built from the layer's own native pieces:
    /// <list type="bullet">
    /// <item>B2 the ladder: a copy of one of the layer's ladder spawners (the one whose ladder length fits, its authored
    ///   child frames with it), moved to the spot, its up-state lean recomputed for the wall's height, its target a copy
    ///   of one of the layer's wall segments (the defence point the lane holds) at the spot's wall walk, and its climb a
    ///   generated face group (<see cref="BreachNav"/>: ground pad, climb, wall-walk pad) as its OnWallNavMeshId;</item>
    /// <item>B3 the lane: the spot's SideTag is the nearest native lane (*_attacker_origin); the engine and the wall
    ///   segment are mission objects before the siege team AI is made, so TeamAISiegeComponent puts them in that lane
    ///   itself (and they are added to the lanes if the AI exists already);</item>
    /// <item>B5 the tower (siege_breach_towers): a copy of a layer tower spawner whose height matches the wall (within
    ///   0.8 m: the tower's ramp is authored for its wall), its path the template's own moved to the spot with the ground's
    ///   heights (rejected over 10 degrees of slope), and a generated ramp bridge face group switched on when the tower
    ///   arrives. A spot tower stands in for one the camp built: native's deployed towers are disabled one for one, and a
    ///   spot tower beyond the camp's count stays disabled.</item>
    /// </list>
    /// Built in batches: every planned spot's faces in one navmesh import and one connected attach (a connected attach
    /// re-floods the whole-map navmesh's islands for seconds), as the layer finishes loading in the camp phase, and again
    /// at the assault's start for spots marked since. Everything goes with the layer (SiegeLayer.Unload). Switches:
    /// siege_breach_points, siege_breach_towers (default off).
    /// </summary>
    public static class BreachPoints
    {
        public sealed class Built
        {
            public BreachSpot Spot;
            public string Kind;   // "ladder" / "tower"
            public BreachNav Nav;
            public GameEntity Spawner, Marker;
            public SiegeWeapon Engine;
            public WallSegment Wall;
            public string Path;
            public string Note = "";
            public bool BridgeOn;
            /// <summary>Planned, waiting for the batch's navmesh import: its faces, and the rest of the build.</summary>
            public List<Vec3[]> Quads;
            public Action Finish;
        }

        private static readonly Dictionary<SiegeLayer, List<Built>> ByLayer = new Dictionary<SiegeLayer, List<Built>>();
        private static int _serial;

        public static IReadOnlyList<Built> Of(SiegeLayer layer) => layer != null && ByLayer.TryGetValue(layer, out var l) ? l : (IReadOnlyList<Built>)new List<Built>();

        public static bool On => BattleSettings.SiegeBreachPoints;

        // ---- hooks (SiegeLayer, SiegeAssault) ------------------------------------------------------------------------

        /// <summary>SiegeLayer.Finish: the spots planned for this settlement built now (camp phase).</summary>
        public static void OnLayerLoaded(Mission mission, SiegeLayer layer)
        {
            if (!On) return;
            int n = BuildPlanned(mission, layer);
            if (n > 0) Log.Info($"breach: {n} planned breach points of {layer.Id} built as the layer loaded");
        }

        /// <summary>SiegeAssault.Begin, before the siege team AI is made: spots planned since the layer loaded.</summary>
        public static string BeforeAssault(Mission mission, SiegeLayer layer)
        {
            if (!On) return "breach points: off";
            int n = BuildPlanned(mission, layer);
            List<Built> all = ByLayer.TryGetValue(layer, out var l) ? l : new List<Built>();
            // The ladder gate anew with the generated ladders (those built in the camp came after the layer's gate).
            if (all.Any(b => b.Engine is SiegeLadder)) layer.RefreshGate(mission);
            return $"breach points: {all.Count(b => b.Engine != null)} built ({n} now): " +
                   string.Join("; ", all.Select(b => $"{b.Kind} {b.Spot.Side} at ({b.Spot.Foot.x:F0},{b.Spot.Foot.y:F0}) {(b.Engine != null ? "ok" : "FAILED")} {b.Note}"));
        }

        /// <summary>SiegeAssault.Begin, after deployment: spot towers stand in for the camp's built towers; the generated
        /// engines and their walls are in their lanes; ladders' climbs marked as ladder faces.</summary>
        public static string AfterDeploy(Mission mission, SiegeLayer layer)
        {
            if (!ByLayer.TryGetValue(layer, out var all) || all.Count == 0) return "breach points: none";
            var notes = new List<string>();
            var lanes = TeamAISiegeComponent.SiegeLanes;
            foreach (Built b in all.Where(x => x.Engine != null))
            {
                if (b.Kind == "ladder" && b.Nav != null && b.Nav.Id > 0) mission.Scene.MarkFacesWithIdAsLadder(b.Nav.Id, true);
                SiegeLane lane = lanes?.FirstOrDefault(x => x.LaneSide == ((IPrimarySiegeWeapon)b.Engine).WeaponSide);
                if (lane == null) continue;
                bool added = false;
                if (!lane.PrimarySiegeWeapons.Contains((IPrimarySiegeWeapon)b.Engine)) { lane.PrimarySiegeWeapons.Add((IPrimarySiegeWeapon)b.Engine); added = true; }
                if (b.Wall != null && !lane.DefensePoints.Contains(b.Wall)) { lane.DefensePoints.Add(b.Wall); added = true; }
                if (added) notes.Add($"{b.Kind} added to lane {lane.LaneSide}");
            }
            // Towers: one native deployed tower off for each spot tower; spot towers beyond what the camp built stay off.
            var spotTowers = all.Where(x => x.Kind == "tower" && x.Engine != null).Select(x => x.Engine).ToList();
            if (spotTowers.Count > 0)
            {
                var native = mission.ActiveMissionObjects.FindAllWithType<SiegeTower>().Where(t => !t.IsDisabled && !spotTowers.Contains(t)).ToList();
                int built = native.Count;
                int k = 0;
                foreach (SiegeWeapon t in spotTowers)
                {
                    if (k < built)
                    {
                        native[k].SetDisabledSynched();
                        notes.Add($"native tower at ({native[k].GameEntity.GlobalPosition.x:F0},{native[k].GameEntity.GlobalPosition.y:F0}) replaced by the spot tower");
                    }
                    else
                    {
                        t.SetDisabledSynched();
                        notes.Add("a spot tower stays unused: the camp built no tower for it");
                    }
                    k++;
                }
            }
            return "breach points after deployment: " + (notes.Count == 0 ? "lanes had them" : string.Join("; ", notes));
        }

        /// <summary>SiegeAssault.Tick: a spot tower that arrived gets its ramp bridge.</summary>
        public static void Tick(Mission mission, SiegeLayer layer)
        {
            if (!ByLayer.TryGetValue(layer, out var all)) return;
            foreach (Built b in all)
            {
                if (b.Kind != "tower" || b.BridgeOn || !(b.Engine is SiegeTower t) || b.Nav == null || !t.HasArrivedAtTarget) continue;
                b.BridgeOn = true;
                b.Nav.SetEnabled(mission, true);
                Log.Info($"breach: the spot tower at ({b.Spot.Walk.x:F0},{b.Spot.Walk.y:F0}) arrived; its ramp bridge {b.Nav.Id} on -- {BreachNav.Joined(mission, b.Spot.Foot, b.Spot.Walk + new Vec3(b.Spot.Inward.x, b.Spot.Inward.y, 0f))}");
            }
        }

        /// <summary>SiegeLayer.Unload: the generated navmesh and paths go (the entities are the layer's roots).</summary>
        public static void OnUnload(Mission mission, SiegeLayer layer)
        {
            WallProbe.Forget(layer);
            if (!ByLayer.TryGetValue(layer, out var all)) return;
            foreach (Built b in all)
            {
                b.Nav?.Remove(mission);
                if (b.Path != null) { try { mission.Scene.DeletePathWithName(b.Path); } catch (Exception) { } }
            }
            ByLayer.Remove(layer);
        }

        // ---- building ------------------------------------------------------------------------------------------------

        private static int BuildPlanned(Mission mission, SiegeLayer layer)
        {
            List<Built> done = ByLayer.TryGetValue(layer, out var l) ? l : (ByLayer[layer] = new List<Built>());
            var todo = BreachPlan.SpotsOf(layer.Id)
                .Where(p => !done.Any(b => (b.Spot.At - p.At).Length < 1f) && (p.Kind != "tower" || BattleSettings.SiegeBreachTowers))
                .Select(p => (p.At, p.Kind)).ToList();
            if (todo.Count > 0) BuildMany(mission, layer, todo);
            return todo.Count;
        }

        /// <summary>The spots planned for this settlement built now, in one batch (tests call it after planning).</summary>
        public static List<Built> BuildPlannedNow(Mission mission, SiegeLayer layer)
        {
            int before = Of(layer).Count;
            BuildPlanned(mission, layer);
            return Of(layer).Skip(before).ToList();
        }

        /// <summary>One spot (see <see cref="BuildMany"/>).</summary>
        public static Built Build(Mission mission, SiegeLayer layer, Vec2 at, string kind) => BuildMany(mission, layer, new[] { (at, kind) })[0];

        /// <summary>Probes the spots and builds their engines: each planned (template, geometry, faces), then every spot's
        /// faces in one import and one connected attach, then each finished (spawner, engine). Kept with the layer.</summary>
        public static List<Built> BuildMany(Mission mission, SiegeLayer layer, IEnumerable<(Vec2 At, string Kind)> spots)
        {
            List<Built> done = ByLayer.TryGetValue(layer, out var l) ? l : (ByLayer[layer] = new List<Built>());
            var batch = new List<Built>();
            using (SiegeScope.Narrow(mission, layer.Centre, layer.Outer + 120f))
            {
                foreach ((Vec2 at, string kind) in spots)
                {
                    BreachSpot spot = WallProbe.Probe(mission, layer, at, done.Select(x => x.Spot.Foot));
                    var b = new Built { Spot = spot, Kind = kind };
                    done.Add(b);
                    batch.Add(b);
                    if (!spot.Ok)
                    {
                        b.Note = spot.Reason;
                        Log.Info($"breach: {kind} at {spot}");
                        continue;
                    }
                    Try(b, () => { if (kind == "tower") BuildTower(mission, layer, b); else BuildLadder(mission, layer, b); });
                }
                var planned = batch.Where(b => b.Quads != null && b.Finish != null).ToList();
                if (planned.Count > 0)
                {
                    List<BreachNav> navs = BreachNav.ImportGroups(mission, "points", planned.Select(b => (IList<Vec3[]>)b.Quads).ToList());
                    for (int i = 0; i < planned.Count; i++)
                    {
                        Built b = planned[i];
                        b.Nav = i < navs.Count ? navs[i] : null;
                        b.Quads = null;
                        if (b.Nav == null || b.Nav.Id <= 0) { b.Note = $"the {b.Kind}'s navmesh did not import"; continue; }
                        Try(b, b.Finish);
                    }
                }
            }
            return batch;
        }

        private static void Try(Built b, Action a)
        {
            try
            {
                a();
            }
            catch (Exception e)
            {
                b.Note = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info($"breach: {b.Kind} at {b.Spot}: {b.Note} at {SiegeLayer.Short(e, 8)}");
            }
        }

        private sealed class Template
        {
            public GameEntity Spawner;
            public ScriptComponentBehavior Script;
            public WallSegment Wall;
            public int Length;
            public float Height, Lean, Reach, Extra, TopOffset;
            public Vec2 Inward;
        }

        /// <summary>The layer's spawners of a kind with their target wall: geometry learnt from the authored placement.</summary>
        private static List<Template> Templates<T>(SiegeLayer layer, Func<T, string> wallTag) where T : ScriptComponentBehavior
        {
            var list = new List<Template>();
            var walls = layer.Objects.OfType<WallSegment>().ToList();
            foreach (GameEntity root in layer.Roots)
            {
                var tree = new List<GameEntity>();
                root.GetChildrenRecursive(ref tree);
                foreach (GameEntity e in tree)
                {
                    T sp = e.GetFirstScriptOfType<T>();
                    if (sp == null) continue;
                    string tag = wallTag(sp);
                    WallSegment w = walls.FirstOrDefault(x => !string.IsNullOrEmpty(tag) && x.GameEntity.HasTag(tag));
                    if (w == null) continue;
                    Vec3 o = e.GlobalPosition, wp = w.GameEntity.GlobalPosition;
                    Vec2 inward = (wp.AsVec2 - o.AsVec2).LengthSquared > 0.01f ? (wp.AsVec2 - o.AsVec2).Normalized() : (layer.Centre - o.AsVec2).Normalized();
                    list.Add(new Template
                    {
                        Spawner = e, Script = sp, Wall = w, Length = LengthOf(e.Name),
                        Height = wp.z - o.z, Reach = (wp.AsVec2 - o.AsVec2).Length, Inward = inward,
                    });
                }
            }
            return list;
        }

        private static int LengthOf(string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"_(\d+)m");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        /// <summary>A frame like the source's, turned about the vertical by the angle from one inward direction to the
        /// other, at a new origin.</summary>
        private static MatrixFrame Turned(MatrixFrame source, Vec2 fromInward, Vec2 toInward, Vec3 origin)
        {
            float a = (float)(Math.Atan2(toInward.y, toInward.x) - Math.Atan2(fromInward.y, fromInward.x));
            MatrixFrame f = source;
            f.rotation = Mat3.Identity;
            f.rotation.RotateAboutUp(a);
            f.rotation = f.rotation.TransformToParent(source.rotation);
            f.origin = origin;
            return f;
        }

        private static void BuildLadder(Mission mission, SiegeLayer layer, Built b)
        {
            BreachSpot s = b.Spot;
            var templates = Templates<SiegeLadderSpawner>(layer, x => x.TargetWallSegmentTag);
            if (templates.Count == 0) { b.Note = "the layer has no ladder spawner with a target wall to copy"; return; }
            Template t = templates.Where(x => x.Length >= s.Ladder).OrderBy(x => x.Length).ThenBy(x => Math.Abs(x.Height - s.Height)).FirstOrDefault()
                         ?? templates.OrderByDescending(x => x.Length).First();
            var sp = (SiegeLadderSpawner)t.Script;
            int L = t.Length > 0 ? t.Length : s.Ladder;
            // The lean from the wall itself: the top bar rests on the crenel, 0.8 m over the walk, at the outer face. (The
            // template's own wall segment stands at its wall's foot, not on top: a lean learnt from it came out 6 degrees.)
            float lean = 0.4f;
            Vec2 origin2 = s.Edge.AsVec2;
            float ground = s.Foot.z;
            for (int i = 0; i < 3; i++)
            {
                double c = (s.Walk.z + 0.8f - ground) / L;
                lean = (float)Math.Acos(Math.Max(Math.Cos(32 * Math.PI / 180), Math.Min(Math.Cos(10 * Math.PI / 180), c)));
                float reach = L * (float)Math.Sin(lean);
                origin2 = s.Edge.AsVec2 - s.Inward * reach;
                ground = WallProbe.GroundAt(mission.Scene, origin2, s.Foot.z).z;
            }
            var origin = new Vec3(origin2.x, origin2.y, ground);
            // Copies of the template's spawner and wall segment.
            string tag = $"cwe_breach_wall_{++_serial}";
            b.Marker = CopyWall(mission, layer, t, s, tag);
            if (b.Marker == null) { b.Note = "no wall segment to copy for the defence point"; return; }
            // The climb: ground pad, the ladder's run, the wall-walk pad.
            Vec3 baseP = origin, edgeTop = new Vec3(s.Edge.x, s.Edge.y, s.Walk.z);
            var in3 = new Vec3(s.Inward.x, s.Inward.y, 0f);
            var quads = new List<Vec3[]>();
            quads.AddRange(BreachNav.Strip(WallProbe.GroundAt(mission.Scene, (baseP - in3 * 1.4f).AsVec2, baseP.z), baseP, 1.2f, 1.4f));
            quads.AddRange(BreachNav.Strip(baseP, edgeTop, 1.2f, 1.5f));
            quads.AddRange(BreachNav.Strip(edgeTop, new Vec3(s.Walk.x, s.Walk.y, s.Walk.z) + in3 * 0.6f, 1.2f, 1.0f));
            b.Quads = quads;
            b.Finish = () => FinishLadder(mission, layer, b, t, tag, lean, origin, baseP, in3);
        }

        private static void FinishLadder(Mission mission, SiegeLayer layer, Built b, Template t, string tag, float lean, Vec3 origin, Vec3 baseP, Vec3 in3)
        {
            BreachSpot s = b.Spot;
            GameEntity copy = CopySpawner(mission, layer, t.Spawner);
            var csp = copy.GetFirstScriptOfType<SiegeLadderSpawner>();
            csp.SideTag = s.Side;
            csp.TargetWallSegmentTag = tag;
            csp.OnWallNavMeshId = b.Nav.Id;
            csp.UpperStateRotationDegree = -lean * 57.29578f;
            csp.BarrierTagToRemove = string.Empty;
            csp.IndestructibleMerlonsTag = string.Empty;
            csp.AddOnDeployTag = csp.RemoveOnDeployTag = string.Empty;
            if (t.Length != s.Ladder && t.Length > 0 && s.Ladder > 0) csp.ToBeSpawnedOverrideName = $"siege_ladder_{s.Ladder}m";
            MatrixFrame f = Turned(t.Spawner.GetGlobalFrame(), t.Inward, s.Inward, origin);
            copy.SetGlobalFrame(f);
            b.Spawner = copy;
            Initialise(mission, layer, copy);
            b.Engine = Spawned<SiegeLadder>(copy);
            b.Wall = b.Marker.GetFirstScriptOfType<WallSegment>();
            if (b.Engine == null) { b.Note = "the copied spawner spawned no ladder"; return; }
            mission.Scene.MarkFacesWithIdAsLadder(b.Nav.Id, true);
            int under = b.Nav.CoverUnder(mission);   // the pads' world faces go off while the climb is on
            b.Nav.SetEnabled(mission, true);   // on for B0's path check, then off: up only while the ladder stands (LadderFaceGate)
            string joined = BreachNav.Joined(mission, WallProbe.GroundAt(mission.Scene, (baseP - in3 * 2f).AsVec2, baseP.z), s.Walk + in3 * 0.6f);
            b.Nav.SetEnabled(mission, false);
            b.Note = $"{under} world faces under its pads; {s.Ladder} m ladder (template {t.Length} m at {t.Height:F1} m), lean {lean * 57.29578f:F0} deg, faces {b.Nav.Id}; climb {joined}";
            Log.Info($"breach: ladder at {s}: {b.Note}");
        }

        private static void BuildTower(Mission mission, SiegeLayer layer, Built b)
        {
            BreachSpot s = b.Spot;
            var templates = Templates<SiegeTowerSpawner>(layer, x => x.TargetWallSegmentTag);
            Template t = templates.OrderBy(x => Math.Abs(x.Height - s.Height)).FirstOrDefault();
            if (t == null) { b.Note = "the layer has no siege tower spawner to copy"; return; }
            if (Math.Abs(t.Height - s.Height) > 0.8f) { b.Note = $"no tower fits a {s.Height:F1} m wall (nearest {t.Height:F1} m)"; return; }
            var sp = (SiegeTowerSpawner)t.Script;
            string pathName = layer.Paths.FirstOrDefault(p => p == sp.PathEntityName || p.EndsWith("__" + sp.PathEntityName)) ?? sp.PathEntityName;
            Path path = mission.Scene.GetPathWithName(pathName);
            if (path == null) { b.Note = $"the template's path {pathName} is not in the scene"; return; }
            // The template's path moved: its last point keeps its place to the template's wall point.
            int n = path.NumberOfPoints;
            var frames = new List<MatrixFrame>();
            for (int i = 0; i < n; i++) frames.Add(path.GetFrameForDistance(path.GetTotalLength() * i / Math.Max(1, n - 1)));
            if (frames.Count < 2) { b.Note = "the template's path has no points"; return; }
            float a = (float)(Math.Atan2(s.Inward.y, s.Inward.x) - Math.Atan2(t.Inward.y, t.Inward.x));
            Mat3 turn = Mat3.Identity;
            turn.RotateAboutUp(a);
            Vec3 pivotT = t.Wall.GameEntity.GlobalPosition;
            string name = $"cwe_breach_tower_path_{++_serial}";
            mission.Scene.DeletePathWithName(name);
            mission.Scene.AddPath(name);
            float worst = 0f;
            Vec3 last = Vec3.Invalid;
            foreach (MatrixFrame fr in frames)
            {
                Vec3 rel = fr.origin - pivotT;
                Vec3 p = s.Walk + turn.TransformToParent(rel);
                float above = fr.origin.z - mission.Scene.GetTerrainHeight(fr.origin.AsVec2, true);
                p.z = mission.Scene.GetTerrainHeight(p.AsVec2, true) + above;
                if (last.IsValid)
                {
                    float run = (p.AsVec2 - last.AsVec2).Length;
                    if (run > 0.5f) worst = Math.Max(worst, (float)(Math.Atan(Math.Abs(p.z - last.z) / run) * 180.0 / Math.PI));
                }
                last = p;
                var nf = new MatrixFrame(turn.TransformToParent(fr.rotation), p);
                mission.Scene.AddPathPoint(name, nf);
            }
            if (worst > 10f)
            {
                mission.Scene.DeletePathWithName(name);
                b.Note = $"the ground on the tower's way is too rough ({worst:F0} deg)";
                return;
            }
            b.Path = name;
            string tag = $"cwe_breach_wall_{++_serial}";
            b.Marker = CopyWall(mission, layer, t, s, tag);
            if (b.Marker == null) { b.Note = "no wall segment to copy for the defence point"; return; }
            // The ramp bridge: from just outside the wall top onto the walk, on once the tower has arrived.
            var in3 = new Vec3(s.Inward.x, s.Inward.y, 0f);
            Vec3 outer = new Vec3(s.Edge.x, s.Edge.y, s.Walk.z) - in3 * 1.6f;
            b.Quads = BreachNav.Strip(outer, s.Walk + in3 * 0.6f, 2.4f, 1.0f);
            b.Finish = () => FinishTower(mission, layer, b, t, sp, tag, name, path, turn, pivotT, n, worst);
        }

        private static void FinishTower(Mission mission, SiegeLayer layer, Built b, Template t, SiegeTowerSpawner sp, string tag, string name, Path path, Mat3 turn, Vec3 pivotT, int n, float worst)
        {
            BreachSpot s = b.Spot;
            b.Nav?.SetEnabled(mission, false);   // the bridge: on once the tower has arrived
            GameEntity copy = CopySpawner(mission, layer, t.Spawner);
            var csp = copy.GetFirstScriptOfType<SiegeTowerSpawner>();
            csp.SideTag = s.Side;
            csp.TargetWallSegmentTag = tag;
            csp.PathEntityName = name;
            csp.SoilNavMeshID1 = csp.SoilNavMeshID2 = csp.DitchNavMeshID1 = csp.DitchNavMeshID2 = -1;
            csp.GroundToSoilNavMeshID1 = csp.GroundToSoilNavMeshID2 = csp.SoilGenericNavMeshID = csp.GroundGenericNavMeshID = -1;
            csp.BarrierTagToRemove = string.Empty;
            csp.AddOnDeployTag = csp.RemoveOnDeployTag = string.Empty;
            MatrixFrame f0 = path.GetFrameForDistance(0f);
            Vec3 o = s.Walk + turn.TransformToParent(f0.origin - pivotT);
            o.z = mission.Scene.GetTerrainHeight(o.AsVec2, true);
            copy.SetGlobalFrame(Turned(t.Spawner.GetGlobalFrame(), t.Inward, s.Inward, o));
            b.Spawner = copy;
            Initialise(mission, layer, copy);
            b.Engine = Spawned<SiegeTower>(copy);
            b.Wall = b.Marker.GetFirstScriptOfType<WallSegment>();
            b.Note = b.Engine == null ? "the copied spawner spawned no tower" : $"tower (template wall {t.Height:F1} m), path {n} points, worst slope {worst:F0} deg, bridge {b.Nav?.Id}";
            Log.Info($"breach: tower at {s}: {b.Note}");
        }

        private static Vec3 Ground(Mission mission, Vec3 p) => new Vec3(p.x, p.y, mission.Scene.GetTerrainHeight(p.AsVec2, true));

        /// <summary>The layer's spawner copied into the world, without the engine its scratch copy spawned, scripts not
        /// yet run (their fields are set first).</summary>
        private static GameEntity CopySpawner(Mission mission, SiegeLayer layer, GameEntity template)
        {
            GameEntity copy = GameEntity.CopyFrom(mission.Scene, template, true, false);
            foreach (GameEntity c in copy.GetChildren().ToList())
            {
                if ((c.EntityFlags & EntityFlags.DontSaveToScene) != 0) c.Remove(0);
            }
            // A deployment point claims the engines tagged with its SiegeWeaponTag (the spawned engine takes its spawner's
            // tags) and disables those it does not deploy: the copy keeps none of them, so it is nobody's but the spot's.
            var dpTags = new HashSet<string>(layer.Objects.OfType<DeploymentPoint>().Select(dp => dp.SiegeWeaponTag).Where(x => !string.IsNullOrEmpty(x)));
            foreach (string t in copy.Tags.ToList()) if (dpTags.Contains(t) || t.StartsWith("dp") || t.Contains("deployment")) copy.RemoveTag(t);
            layer.Roots.Add(copy);
            return copy;
        }

        /// <summary>A copy of a wall segment for the spot's defence point: the template's own when it is a plain one,
        /// else any plain wall segment of the layer, turned the same way to its wall as it stood to its own.</summary>
        private static GameEntity CopyWall(Mission mission, SiegeLayer layer, Template t, BreachSpot s, string tag)
        {
            bool Plain(WallSegment w) => !w.GameEntity.GetChildren().Any(c => c.HasTag("solid_child") || c.HasTag("broken_child"));
            WallSegment src = Plain(t.Wall) ? t.Wall : layer.Objects.OfType<WallSegment>().FirstOrDefault(Plain);
            if (src == null) return null;
            GameEntity e = GameEntity.CreateFromWeakEntity(src.GameEntity);
            Vec2 srcInward = (layer.Centre - e.GlobalPosition.AsVec2).Normalized();
            GameEntity copy = GameEntity.CopyFrom(mission.Scene, e, true, false);
            foreach (string old in copy.Tags.ToList()) copy.RemoveTag(old);
            copy.AddTag(tag);
            copy.SetGlobalFrame(Turned(e.GetGlobalFrame(), srcInward, s.Inward, s.Walk));
            var ws = copy.GetFirstScriptOfType<WallSegment>();
            if (ws != null) ws.SideTag = s.Side;
            layer.Roots.Add(copy);
            Initialise(mission, layer, copy);
            return copy;
        }

        /// <summary>Script callbacks for a copied root and the engine its spawner made (as SiegeLayer.InitEngines does),
        /// and its mission objects added to the layer's (so the assault starts, gates and later removes them).</summary>
        private static void Initialise(Mission mission, SiegeLayer layer, GameEntity root)
        {
            var before = new HashSet<MissionObject>(mission.MissionObjects);
            root.CallScriptCallbacks(true);
            foreach (GameEntity c in root.GetChildren().ToList())
            {
                MissionObject mo = c.GetFirstScriptOfType<MissionObject>();
                if ((c.EntityFlags & EntityFlags.DontSaveToScene) != 0 && (mo == null || !mission.MissionObjects.Contains(mo))) c.CallScriptCallbacks(true);
            }
            foreach (MissionObject o in mission.MissionObjects.Where(o => !before.Contains(o)).ToList()) layer.Objects.Add(o);
        }

        private static T Spawned<T>(GameEntity spawner) where T : MissionObject
        {
            var tree = new List<GameEntity>();
            spawner.GetChildrenRecursive(ref tree);
            return tree.Select(e => e.GetFirstScriptOfType<T>()).FirstOrDefault(x => x != null);
        }
    }
}
