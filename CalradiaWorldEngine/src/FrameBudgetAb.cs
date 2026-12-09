using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "frameab:x,y,heading;x,y,heading;..." (the living test): the frame budget by group. At each spot the player stands
    /// still looking along the heading (degrees from north, clockwise); after 20 s for streaming to settle, a 10 s baseline,
    /// then each group 10 s hidden and 10 s shown again (3 s settle in each before measuring). Per phase: frames, mean,
    /// p50 and p90 ms, render objects a frame (the engine's 160-byte render pool cursor, the highest seen), the renderer's
    /// fps and flora instances. The groups: road patches, flora, settlement pieces, custom assets, water, agents, shadows.
    /// Nothing is changed for good: every group comes back on after its phase.
    /// </summary>
    internal sealed class FrameBudgetAb
    {
        private sealed class Group
        {
            public string Name;
            public Action<Mission, bool> Show;   // (mission, shown)
            public Func<Mission, string> Count;   // what there is of it, for the log
        }

        private readonly float[][] _spots;
        private readonly Action<string> _record;
        private List<Group> _groups;
        private int _spot = -1;
        private float _at;            // time at the current spot
        private int _phase = -2;      // -1 settle, 0 baseline, then 2 per group (hidden, shown)
        private readonly List<float> _dt = new List<float>();
        private int _objects, _floraWait;
        private bool _resolved;
        private string _why = "";
        private float _fpsSum;
        private int _fpsN;
        public bool Done { get; private set; }

        private const float Phase = 10f, PhaseSettle = 3f;
        /// <summary>Seconds at a spot before the baseline ("frameab_settle:N"; 20 by default).</summary>
        private readonly float Settle = 20f;

        public FrameBudgetAb(float[][] spots, Action<string> record)
        {
            _spots = spots;
            _record = record;
            _groups = new List<Group>
            {
                new Group { Name = "road patches", Show = (m, on) => { RoadStreamer.Enabled = on; ShowNamed(m, on, "cwe_road_decals", "cwe_roadside"); },
                            Count = m => $"{m.GetMissionBehavior<RoadStreamer>()?.Live ?? 0} live patches" },
                new Group { Name = "flora", Show = (m, on) => { if (!FloraStream.SetHidden(!on)) _record("    frameab: FloraStream.SetHidden refused (the flora stream is off here)"); },
                            Count = m => $"{m.Scene.GetFloraInstanceCount():N0} flora instances" },
                new Group { Name = "settlement pieces", Show = (m, on) => ShowSettlements(m, on), Count = m => $"{_settlementRoots} roots" },
                new Group { Name = "custom assets", Show = (m, on) => ShowCustomAssets(m, on), Count = m => $"{_assetCount} assets" },
                new Group { Name = "water", Show = (m, on) => { ShowNamed(m, on, "cwe_water", "cwe_rivers"); ShowRoots(m, on, "water", n => n.StartsWith("cwe_water_plane")); },
                            Count = m => "cwe_water, cwe_rivers, " + RootCount("water") },
                // The cut world (2026-10-20): what streams now, by root name.
                new Group { Name = "streamed settlement pieces", Show = (m, on) => ShowRoots(m, on, "pieces", n => n.StartsWith("cwe_piece_") && !n.StartsWith("cwe_piece_tile_")),
                            Count = m => RootCount("pieces") },
                new Group { Name = "streamed battle tiles", Show = (m, on) => ShowRoots(m, on, "tiles", n => n.StartsWith("cwe_piece_tile_")), Count = m => RootCount("tiles") },
                // The whole-map stock trees and shrubs (view 5000 m; the flora group hides them with the grass): off, or seen
                // to 1500 m only. Grass and the streamed near trees stay.
                // The campaign ticked every other frame (CampaignTicker.TickEvery 2) against every frame.
                // Render prep's per-view entity pass in chunks of 16 (ParallelGrainPatch) against the setting's (native 64).
                new Group { Name = "render grain 16", Show = (m, on) => ParallelGrainPatch.Set(on ? BattleSettings.RenderPrepGrain : 16), Count = m => $"chunk {ParallelGrainPatch.Current}" },
                new Group { Name = "campaign every 2nd frame", Show = (m, on) => CampaignTicker.TickEvery = on ? 1 : 2, Count = m => "campaign ticks" },
                new Group { Name = "far trees off", Show = (m, on) => _farTreeKinds = FloraStream.SetKindView("far trees", on ? (float?)null : 1f), Count = m => $"{_farTreeKinds} kinds" },
                new Group { Name = "far trees 1500", Show = (m, on) => _farTreeKinds = FloraStream.SetKindView("far trees", on ? (float?)null : 1500f), Count = m => $"{_farTreeKinds} kinds" },
                new Group { Name = "far trees 3000", Show = (m, on) => _farTreeKinds = FloraStream.SetKindView("far trees", on ? (float?)null : 3000f), Count = m => $"{_farTreeKinds} kinds" },
                // The streamed flora split: the near tree and shrub clones (cwe_near_, 800 m) and the grass kinds, each off.
                // The streamed records emptied by sort (as the flora group does for all of them), and the stream's radius.
                new Group { Name = "streamed grass emptied", Show = (m, on) => FloraStream.EmptyStreamed(on ? null : "grass"), Count = m => "grass records" },
                new Group { Name = "streamed near trees emptied", Show = (m, on) => FloraStream.EmptyStreamed(on ? null : "near trees"), Count = m => "near tree records" },
                new Group { Name = "flora radius 150", Show = (m, on) => FloraStream.SetRadius(on ? (float?)null : 150f), Count = m => "150 m instead of the scene's radius" },
                new Group { Name = "flora radius 200", Show = (m, on) => FloraStream.SetRadius(on ? (float?)null : 200f), Count = m => "200 m instead of the scene's radius" },
                new Group { Name = "near trees off", Show = (m, on) => _farTreeKinds = FloraStream.SetKindView("near trees", on ? (float?)null : 1f), Count = m => $"{_farTreeKinds} kinds" },
                new Group { Name = "grass off", Show = (m, on) => _farTreeKinds = FloraStream.SetKindView("grass", on ? (float?)null : 1f), Count = m => $"{_farTreeKinds} kinds" },
                new Group { Name = "far stand-ins", Show = (m, on) => ShowRoots(m, on, "far", n => n.StartsWith("cwe_far_")), Count = m => RootCount("far") },
                // The far shells (Gameplay/World/FarShells: a settlement's own biggest pieces as its stand-in, cwe_shell_<id>).
                new Group { Name = "far shells", Show = (m, on) => ShowRoots(m, on, "shells", n => n.StartsWith("cwe_shell_")), Count = m => RootCount("shells") },
                new Group { Name = "agents", Show = (m, on) => Utilities.SetRenderAgents(on), Count = m => $"{m.Agents.Count(a => a.IsActive())} agents" },
                // The town's own (region one's near-town hunt, 2026-11-08): every agent but the player and its mount with its
                // AI and physics paused, as "room people" does above the town (townsfolk and the parties' men; their render
                // is the "agents" group); the entities with a light, and those with particles (smoke, fire, sparks), within
                // 400 m of the camera hidden; the light window's probe swaps (PrtWindow) paused.
                new Group { Name = "town agents ai", Show = (m, on) => TownAgents(m, on), Count = m => _townAgentCount },
                new Group { Name = "town lights", Show = (m, on) => NearComponents(m, on, "lights", GameEntity.ComponentType.Light), Count = m => RootCount("lights") },
                new Group { Name = "town particles", Show = (m, on) => NearComponents(m, on, "particles", GameEntity.ComponentType.ParticleSystemInstanced), Count = m => RootCount("particles") },
                new Group { Name = "light window", Show = (m, on) => Gameplay.World.PrtWindow.Paused = !on, Count = m => $"PrtWindow active {Gameplay.World.PrtWindow.Active}" },
                // Fable's market A/Bs (2026-10-25), all invisible to the player: the interiors' people parked above the town
                // with AI and physics paused; the streamed pieces within 150 m of the camera without their agent-collision
                // (variable-rate) bodies; the same pieces' children not ticked.
                new Group { Name = "room people", Show = (m, on) => RoomPeople(m, on), Count = m => _roomCount },
                new Group { Name = "near varphysics", Show = (m, on) => NearPieces(m, on, physics: true), Count = m => _nearCount },
                new Group { Name = "near tick", Show = (m, on) => NearPieces(m, on, physics: false), Count = m => _nearCount },
                // The occlusion spike (CITIES_1200 5.1): does the engine's culler work in our mission with the pieces' own
                // occlusion bodies (bo_occ_*, kept by the builder)? "Hidden" = the scene's occlusion mode off, "shown" = on
                // (and on from then: the mode is never read back, so the baseline before is whatever the mission had).
                new Group { Name = "occlusion mode", Show = (m, on) => m.Scene.SetOcclusionMode(on), Count = m => "Scene.SetOcclusionMode" },
                // The pieces themselves exempt from it (EntityFlags.NoOcclusionCulling) while "hidden".
                new Group { Name = "pieces occlusion culling", Show = (m, on) => _occFlagged = Gameplay.World.FlickerAb.PiecesNoOcclusion(!on), Count = m => $"{_occFlagged:N0} entities flagged" },
                new Group { Name = "shadows", Show = (m, on) => m.Scene.SetShadow(on), Count = m => "sun shadows" },
                // The Looks lane's sky levers (Gameplay/World/SkyLevers), each at full strength when "shown", off when
                // "hidden", whatever the roll, weather or sun at the spot (the director applies them at 4 Hz).
                new Group { Name = "cloud shadows full", Show = (m, on) => Gameplay.World.CloudShadows.Force = on, Count = m => Gameplay.World.CloudShadows.Report },
                new Group { Name = "storm wind", Show = (m, on) => Gameplay.World.WeatherWind.Force = on, Count = m => Gameplay.World.WeatherWind.Report },
                new Group { Name = "sun shafts boosted", Show = (m, on) => Gameplay.World.SunShafts.Force = on, Count = m => Gameplay.World.SunShafts.Report },
                // The countryside's aerial haze (Sargot countryside pairs): scene_fog_falloff_offset held at -100 / -200 m
                // while "hidden", the places' own (0 on the battle tiles) when shown. Take with frameab_shots.
                // Native's day ambient (atmo_day_environment, 0.5) against ours before (1) while "hidden". Take with frameab_shots.
                // The town's environment multiplier at 0.4 while "hidden" (atmo_town_environment's setting when shown).
                new Group { Name = "town ambient", Show = (m, on) => Gameplay.World.AtmosphereDirector.ForceTownEnvironment = on ? (float?)null : 0.4f, Count = m => $"town environment {BattleSettings.AtmoTownEnvironment:F2} (hidden: 0.4)" },
                new Group { Name = "native day ambient", Show = (m, on) => Gameplay.World.AtmosphereDirector.ForceDayEnvironment = on ? (float?)null : 1f, Count = m => $"day environment {BattleSettings.AtmoDayEnvironment:F2} (hidden: 1)" },
                new Group { Name = "fog falloff -100", Show = (m, on) => Gameplay.World.SceneLook.ForceFalloff = on ? (float?)null : -100f, Count = m => Gameplay.World.SceneLook.Report },
                new Group { Name = "fog falloff -200", Show = (m, on) => Gameplay.World.SceneLook.ForceFalloff = on ? (float?)null : -200f, Count = m => Gameplay.World.SceneLook.Report },
                // Not hidden: the per-frame entity tick (scene tick 0x1A00E0 -> parallel_for 0x370810, body 0x1A0A20 ->
                // 0x32EAF0, which recurses through every child of a ticked root). "Hidden" = EntityFlags.DontTickChildren
                // on every top-level entity with 4+ children and no skeleton of its own (the engine then skips the
                // recursion, 0x32EC02 / 0x27A640); "shown" = the flags taken off again.
                new Group { Name = "tick children", Show = (m, on) => TickChildren(m, on), Count = m => _tickCount },
                // Gameplay/World/TickGate: "hidden" = the gate on (far static roots don't tick their children), "shown" =
                // native. The gate is off for the rest of the run (baseline included) when this group is measured.
                new Group { Name = "tick gate", Show = (m, on) => Gameplay.World.TickGate.Active = !on, Count = m => Gameplay.World.TickGate.Report },
                // The physics step (the main thread's 0x5B1036 join): its PhysX work is the ABP broadphase and the static
                // scene-query tree, both sized by the static bodies in the whole-map scene. "Hidden" = physics off
                // (SetPhysicsState(false, true)) on the baked far stand-ins and battle-tile props more than 1 km away.
                new Group { Name = "far physics", Show = (m, on) => FarPhysics(m, on), Count = m => _farPhysCount },
                // The same roots' variable-rate bodies (the second PhysX world at scene+0x590, the one agents collide with).
                new Group { Name = "far varphysics", Show = (m, on) => FarVarPhysics(m, on), Count = m => _farVarCount },
                // The PhysX step rate (PhysicsTickRate): "hidden" = native's default 30 Hz, "shown" = the user's config.
                // Our own sky shader (OWN_SKY.md route A): "hidden" = native's sky, "shown" = sky_own=5 (frameab_only:own_sky).
                new Group { Name = "own sky", Show = (m, on) => BattleSettings.Override("sky_own", on ? "5" : "0"),
                            Count = m => Gameplay.World.OwnSky.Report },
                // R-137 Route A's frame probe (FloraTreesProbe.cs; needs flora_trees_probe=N): "hidden" = no probe trees, "shown" =
                // the probe's trees in one manager ("few") or over its N managers by block ("many"). many minus few = the cost of
                // the extra managers. Then the cells' own trees out to 5 km against today's reach. Each group sets all three
                // levers, so none carries into the next (frameab_only:tree_probe,trees_reach).
                new Group { Name = "tree probe few", Show = (m, on) => TreeProbe(on ? 1 : 0, null), Count = m => $"flora_trees_probe={BattleSettings.FloraTreesProbe}, arm {NativeSettlementLoader.TreeProbeArm}" },
                new Group { Name = "tree probe many", Show = (m, on) => TreeProbe(on ? 2 : 0, null), Count = m => $"flora_trees_probe={BattleSettings.FloraTreesProbe}, arm {NativeSettlementLoader.TreeProbeArm}" },
                new Group { Name = "trees reach 5000", Show = (m, on) => TreeProbe(0, on ? "5000" : _reachPrior), Count = m => $"flora_trees_out_m={BattleSettings.FloraTreesOutM:F0} (0 = the far cells')" },
                new Group { Name = "physics 30 Hz", Show = (m, on) => { if (!PhysicsTickRate.Set(on ? (float?)null : 30f)) _record("    frameab: physics tick rate not settable here"); },
                            Count = m => $"configured {PhysicsTickRate.Configured?.ToString("F2") ?? "?"} = {(PhysicsTickRate.Configured is float c ? PhysicsTickRate.Hz(c).ToString("F1") : "?")} Hz" },
            };
            // "frameab_only:<word>,<word>": only the groups whose names contain one of the words.
            string only = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("frameab_only:"));
            if (only != null)
            {
                string[] words = only.Substring(13).Replace('_', ' ').Split(',');   // ("far_varphysics": "_" for a space)
                _groups = _groups.Where(g => words.Any(w => g.Name.Contains(w))).ToList();
            }
            // "frameab_remove:<kind>,<kind>": after the other groups, each kind's roots (EntityCensus's kinds: cwe_far,
            // cwe_piece_tile, ...) REMOVED from the scene, not hidden -- the per-frame slot walk (0x1CC4A0 -> 0x329960) visits
            // every entity drawn or not, so only fewer entities show what it costs. Irreversible: "hidden" = removed, "shown"
            // = still removed (a second sample); the streamers are frozen (Frozen) from the first removal to the end. Use
            // with one spot, last in a run. Price = the phase before minus the removed phase, over the entities removed.
            string remove = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("frameab_remove:"));
            if (remove != null)
                foreach (string kind in remove.Substring(15).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string k = kind;
                    _groups.Add(new Group { Name = "remove " + k, Show = (m, on) => { if (!on) RemoveKind(m, k); }, Count = m => (_removed.TryGetValue(k, out string r) ? r : "") + "; " + EntitySlots(m.Scene) });
                }
            // "frameab_reps:N": the groups measured N times over at each spot (hidden / shown pairs against drift).
            string reps = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("frameab_reps:"));
            if (reps != null && int.TryParse(reps.Substring(13), out int n) && n > 1)
                _groups = Enumerable.Range(0, n).SelectMany(_ => _groups).ToList();
            string settle = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("frameab_settle:"));
            if (settle != null && float.TryParse(settle.Substring(15), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float st))
                Settle = Math.Max(5f, st);
            if (_groups.Any(g => g.Name == "tick gate")) Gameplay.World.TickGate.Active = false;
            // "frameab_hour:H": the sky held at hour H for the run (the sun-shaft pair wants a low sun in view, 7).
            string hour = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("frameab_hour:"));
            if (hour != null && float.TryParse(hour.Substring(13), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hr))
                CampaignTicker.ForcedHour = ((hr % 24f) + 24f) % 24f;
        }

        /// <summary>frameab_remove: the streamers (settlement loader, far shells, roads, fades, tick gate) stop for the rest of
        /// the mission once a removal group has run -- entities they hold may be gone.</summary>
        public static bool Frozen;
        private readonly Dictionary<string, string> _removed = new Dictionary<string, string>();

        private void RemoveKind(Mission m, string kind)
        {
            Frozen = true;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            int before = all.Count, roots = 0, entities = 0;
            string key = kind;
            if (kind == "auto")
            {
                // The largest kind still in the scene by entities under its roots -- never the settlement pieces (people,
                // doors and usable points stand on them) nor a root with an agent's entity under it.
                var size = new Dictionary<string, int>();
                foreach (GameEntity e in all)
                {
                    if (e == null || e.Parent != null) continue;
                    string k = Kind(e.Name);
                    if (k == "cwe_piece" || _removedKinds.Contains(k)) continue;
                    size[k] = (size.TryGetValue(k, out int n) ? n : 0) + 1 + e.ChildCount;
                }
                key = size.Count == 0 ? "" : size.OrderByDescending(x => x.Value).First().Key;
                if (key == "") { _removed[kind] = "nothing left to remove"; return; }
            }
            _removedKinds.Add(key);
            var agentEntities = new HashSet<UIntPtr>(m.Agents.Where(a => a?.AgentVisuals != null).Select(a => a.AgentVisuals.GetEntity()).Where(x => x != null).Select(x => x.Pointer));
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null || !Kind(e.Name).StartsWith(key) || agentEntities.Contains(e.Pointer)) continue;
                var sub = new List<GameEntity>();
                e.GetChildrenRecursive(ref sub);
                entities += sub.Count + 1;
                roots++;
                try { NativeSettlementLoader.RemoveTree(e); } catch (Exception ex) { _record($"    frameab: removing {e.Name} failed: {ex.GetType().Name}: {ex.Message}"); }
            }
            all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            _removed[kind] = $"{key}: {roots:N0} roots, {entities:N0} entities removed; {before:N0} -> {all.Count:N0} listed ({clock.ElapsedMilliseconds} ms)";
            _record($"    frameab: removed {_removed[kind]}");
        }

        private readonly HashSet<string> _removedKinds = new HashSet<string>();

        private int _farTreeKinds, _occFlagged;
        private readonly List<GameEntity> _farVar = new List<GameEntity>();
        private string _farVarCount = "";

        private readonly List<(Agent A, TaleWorlds.Core.AgentControllerType Was)> _roomPaused = new List<(Agent, TaleWorlds.Core.AgentControllerType)>();
        private string _roomCount = "";
        private static readonly System.Reflection.MethodInfo ForceClosePhysics = typeof(Agent).GetMethod("SetIsPhysicsForceClosed", new[] { typeof(bool) });

        /// <summary>"Hidden": every active agent more than 150 m above the camera (the interior pockets) with no controller and,
        /// where the API exists, its physics force-closed; "shown": put back.</summary>
        private readonly List<(Agent, TaleWorlds.Core.AgentControllerType)> _townPaused = new List<(Agent, TaleWorlds.Core.AgentControllerType)>();
        private string _townAgentCount = "";

        /// <summary>"town agents ai": every active agent but the player and its mount, AI off (controller None) and physics
        /// force-closed while "hidden"; back as they were when "shown".</summary>
        private void TownAgents(Mission m, bool on)
        {
            if (on)
            {
                foreach ((Agent a, TaleWorlds.Core.AgentControllerType was) in _townPaused)
                {
                    if (a == null || !a.IsActive()) continue;
                    a.Controller = was;
                    ForceClosePhysics?.Invoke(a, new object[] { false });
                }
                _townPaused.Clear();
                return;
            }
            Agent mount = Agent.Main?.MountAgent;
            int humans = 0;
            foreach (Agent a in m.Agents)
            {
                if (a == null || !a.IsActive() || a == Agent.Main || a == mount) continue;
                _townPaused.Add((a, a.Controller));
                if (a.IsHuman) humans++;
                a.Controller = TaleWorlds.Core.AgentControllerType.None;
                ForceClosePhysics?.Invoke(a, new object[] { true });
            }
            _townAgentCount = $"{_townPaused.Count} agents paused ({humans} people)";
        }

        /// <summary>"town lights" / "town particles": the entities within 400 m of the camera holding that component, hidden.</summary>
        private void NearComponents(Mission m, bool on, string key, GameEntity.ComponentType type)
        {
            if (on)
            {
                if (_hiddenRoots.TryGetValue(key, out List<GameEntity> hidden))
                {
                    foreach (GameEntity e in hidden) { try { if (e.Scene != null) e.SetVisibilityExcludeParents(true); } catch (Exception) { } }
                    hidden.Clear();
                }
                return;
            }
            Vec3 cam = m.Scene.LastFinalRenderCameraPosition;
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            var list = new List<GameEntity>();
            int components = 0;
            foreach (GameEntity e in all)
            {
                if (e == null || (e.GlobalPosition - cam).LengthSquared > 400f * 400f) continue;
                int n = e.GetComponentCount(type);
                if (n == 0 || !e.GetVisibilityExcludeParents()) continue;
                e.SetVisibilityExcludeParents(false);
                list.Add(e);
                components += n;
            }
            _hiddenRoots[key] = list;
            _rootCounts[key] = $"{list.Count} entities ({components} components) within 400 m";
        }

        private void RoomPeople(Mission m, bool on)
        {
            if (on)
            {
                foreach ((Agent a, TaleWorlds.Core.AgentControllerType was) in _roomPaused)
                {
                    if (a == null || !a.IsActive()) continue;
                    a.Controller = was;
                    ForceClosePhysics?.Invoke(a, new object[] { false });
                }
                _roomPaused.Clear();
                return;
            }
            float camZ = m.Scene.LastFinalRenderCameraPosition.z;
            foreach (Agent a in m.Agents)
            {
                if (a == null || !a.IsActive() || a == Agent.Main || a.Position.z < camZ + 150f) continue;
                _roomPaused.Add((a, a.Controller));
                a.Controller = TaleWorlds.Core.AgentControllerType.None;
                ForceClosePhysics?.Invoke(a, new object[] { true });
            }
            _roomCount = $"{_roomPaused.Count} agents in the rooms above (physics force-close {(ForceClosePhysics != null ? "used" : "not in this API")})";
        }

        private readonly List<GameEntity> _nearPieces = new List<GameEntity>();
        private string _nearCount = "";

        /// <summary>The streamed settlement pieces within 150 m of the camera: "hidden" = their variable-rate bodies off
        /// (physics) or DontTickChildren on their roots (tick); "shown" = back.</summary>
        private void NearPieces(Mission m, bool on, bool physics)
        {
            if (on)
            {
                foreach (GameEntity e in _nearPieces)
                {
                    if (e.Scene == null) continue;
                    if (physics) e.SetPhysicsStateOnlyVariable(true, true);
                    else e.EntityFlags &= ~EntityFlags.DontTickChildren;
                }
                _nearPieces.Clear();
                return;
            }
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            Vec2 cam = m.Scene.LastFinalRenderCameraPosition.AsVec2;
            int children = 0;
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null) continue;
                string n = e.Name ?? "";
                if (!n.StartsWith("cwe_piece_") || n.StartsWith("cwe_piece_tile_")) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                float dx = Math.Max(0f, Math.Max(lo.x - cam.x, cam.x - hi.x)), dy = Math.Max(0f, Math.Max(lo.y - cam.y, cam.y - hi.y));
                if (dx * dx + dy * dy > 150f * 150f) continue;
                if (!physics && (e.EntityFlags & EntityFlags.DontTickChildren) != 0) continue;
                _nearPieces.Add(e);
                children += e.ChildCount;
            }
            foreach (GameEntity e in _nearPieces)
            {
                if (physics) e.SetPhysicsStateOnlyVariable(false, true);
                else e.EntityFlags |= EntityFlags.DontTickChildren;
            }
            _nearCount = $"{_nearPieces.Count} piece roots within 150 m ({children:N0} direct children)";
        }

        private readonly List<GameEntity> _rayProbe = new List<GameEntity>();

        /// <summary>Does the scene's ray (agents' world: variable-rate bodies) still hit the probe pieces? For each, rays
        /// straight down at 9 points over its box: hits above the terrain (the piece's own bodies) out of rays cast.</summary>
        private string RayProbe(Mission m)
        {
            int rays = 0, hits = 0;
            foreach (GameEntity e in _rayProbe)
            {
                if (e.Scene == null) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                for (int i = 1; i <= 3; i++)
                    for (int k = 1; k <= 3; k++)
                    {
                        float x = lo.x + (hi.x - lo.x) * i / 4f, y = lo.y + (hi.y - lo.y) * k / 4f;
                        float ground = m.Scene.GetTerrainHeight(new Vec2(x, y), true);
                        var from = new Vec3(x, y, hi.z + 20f);
                        rays++;
                        if (m.Scene.RayCastForClosestEntityOrTerrain(from, new Vec3(x, y, ground - 1f), out float dist, 0.05f, BodyFlags.None)
                            && from.z - dist > ground + 0.3f) hits++;
                    }
            }
            return $"{hits}/{rays} on {_rayProbe.Count} pieces";
        }

        private void FarVarPhysics(Mission m, bool on)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (on)
            {
                foreach (GameEntity e in _farVar) e.SetPhysicsStateOnlyVariable(true, true);
                _farVarCount += $"; back on in {clock.ElapsedMilliseconds} ms; rays after: {RayProbe(m)}";
                _farVar.Clear();
                return;
            }
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            Vec2 cam = m.Scene.LastFinalRenderCameraPosition.AsVec2;
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null) continue;
                string n = e.Name ?? "";
                if (!n.StartsWith("cwe_far_") && !n.StartsWith("cwe_tile_") && !n.StartsWith("cwe_piece_")) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                float dx = Math.Max(0f, Math.Max(lo.x - cam.x, cam.x - hi.x)), dy = Math.Max(0f, Math.Max(lo.y - cam.y, cam.y - hi.y));
                if (dx * dx + dy * dy < 1000f * 1000f) continue;
                _farVar.Add(e);
            }
            _rayProbe.Clear();
            foreach (GameEntity e in _farVar)
                if (_rayProbe.Count < 12 && (e.Name ?? "").StartsWith("cwe_piece_") && !(e.Name ?? "").StartsWith("cwe_piece_tile_") && e.ChildCount > 8) _rayProbe.Add(e);
            string before = RayProbe(m);
            clock.Restart();
            foreach (GameEntity e in _farVar) e.SetPhysicsStateOnlyVariable(false, true);
            long offMs = clock.ElapsedMilliseconds;
            _farVarCount = $"{_farVar.Count} far roots (stand-ins, tiles, streamed pieces beyond 1 km): variable-rate bodies off in {offMs} ms; rays before: {before}, while off: {RayProbe(m)}";
        }

        private readonly List<GameEntity> _farPhys = new List<GameEntity>();
        private string _farPhysCount = "";

        private void FarPhysics(Mission m, bool on)
        {
            if (on)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                foreach (GameEntity e in _farPhys) e.SetPhysicsState(true, true);
                _farPhysCount += $"; back on in {clock.ElapsedMilliseconds} ms";
                _farPhys.Clear();
                return;
            }
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            Vec2 cam = m.Scene.LastFinalRenderCameraPosition.AsVec2;
            int roots = 0, entities = 0, bodies = 0, far = 0, tile = 0;
            int allBodies = all.Count(e => e != null && e.HasPhysicsBody());
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null) continue;
                string n = e.Name ?? "";
                bool isFar = n.StartsWith("cwe_far_"), isTile = n.StartsWith("cwe_tile_");
                if (!isFar && !isTile) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                float dx = Math.Max(0f, Math.Max(lo.x - cam.x, cam.x - hi.x)), dy = Math.Max(0f, Math.Max(lo.y - cam.y, cam.y - hi.y));
                if (dx * dx + dy * dy < 1000f * 1000f) continue;
                var tree = new List<GameEntity>();
                e.GetChildrenRecursive(ref tree);
                tree.Add(e);
                roots++;
                entities += tree.Count;
                int b = tree.Count(x => x.HasPhysicsBody());
                bodies += b;
                if (isFar) far += b; else tile += b;
                _farPhys.Add(e);
            }
            var clk = System.Diagnostics.Stopwatch.StartNew();
            foreach (GameEntity e in _farPhys) e.SetPhysicsState(false, true);
            _farPhysCount = $"{roots} far roots (stand-ins + tiles beyond 1 km): {entities:N0} entities, {bodies:N0} with physics bodies " +
                            $"(stand-ins {far:N0}, tiles {tile:N0}) of {allBodies:N0} bodies in the scene; switched off in {clk.ElapsedMilliseconds} ms";
        }

        private readonly List<GameEntity> _tickFlagged = new List<GameEntity>();
        private string _tickCount = "";

        private void TickChildren(Mission m, bool on)
        {
            if (on)
            {
                foreach (GameEntity e in _tickFlagged) e.EntityFlags &= ~EntityFlags.DontTickChildren;
                _tickFlagged.Clear();
                return;
            }
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            var roots = new List<(GameEntity E, int Children)>();
            int already = 0, total = all.Count;
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null) continue;
                int c = e.ChildCount;
                if (c < 4 || e.Skeleton != null) continue;
                if ((e.EntityFlags & EntityFlags.DontTickChildren) != 0) { already++; continue; }
                e.EntityFlags |= EntityFlags.DontTickChildren;
                _tickFlagged.Add(e);
                roots.Add((e, c));
            }
            _tickCount = $"{_tickFlagged.Count} roots flagged ({already} had it already), {roots.Sum(r => r.Children):N0} direct children, {total:N0} entities listed; " +
                         "biggest: " + string.Join(", ", roots.OrderByDescending(r => r.Children).Take(6).Select(r => $"{r.E.Name} {r.Children}"));
        }

        public static FrameBudgetAb FromArguments(string[] args, Action<string> record)
        {
            string a = args.FirstOrDefault(x => x.StartsWith("frameab:"));
            if (a == null) return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            // A spot is "x,y,heading", or "country[,heading]" / "forest[,heading]": chosen when the test gets there; or
            // "<pair id>:<spot>[,heading]" (a pairs.tsv eye, e.g. town_V1:walls_out, at its own yaw), or
            // "gate:<settlement>[,heading]" (the settlement's campaign gate, facing its centre).
            var spots = new List<float[]>();
            foreach (string p in a.Substring(8).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = p.Split(',');
                float? heading = f.Length > 1 ? float.Parse(f[f.Length - 1], inv) : (float?)null;
                if (f[0] == "country" || f[0] == "forest")
                    spots.Add(new[] { f[0] == "country" ? -1f : -2f, 0f, heading ?? 0f });
                else if (f[0].StartsWith("gate:"))
                {
                    Settlement st = Settlement.Find(f[0].Substring(5));
                    if (st == null) { record($"  frameab: no settlement {f[0].Substring(5)}"); continue; }
                    Vec2 g = LivingWorld.MapToScene(st.GatePosition.ToVec2()), c = LivingWorld.MapToScene(st.Position.ToVec2());
                    float toCentre = (float)(Math.Atan2(c.x - g.x, c.y - g.y) * 180.0 / Math.PI);
                    spots.Add(new[] { g.x, g.y, heading ?? (toCentre + 360f) % 360f });
                }
                else if (f[0].Contains(":"))
                {
                    string[] q = f[0].Split(':');
                    AutoTestPair.Spot spot = AutoTestPair.Spots().FirstOrDefault(s => s.Id == q[0] && s.Name == q[1]);
                    if (spot.Name == null || !AutoTestPair.Frames().TryGetValue(q[0], out AutoTestPair.Frame frame)) { record($"  frameab: no pair spot {f[0]}"); continue; }
                    Vec3 w = frame.ToWorld(spot.Scene);
                    spots.Add(new[] { w.x, w.y, heading ?? (frame.YawToWorld(spot.Yaw) + 360f) % 360f });
                }
                else spots.Add(f.Select(v => float.Parse(v, inv)).ToArray());
            }
            return new FrameBudgetAb(spots.ToArray(), record);
        }

        public float Seconds => _spots.Length * (Settle + Phase * (1 + 2 * _groups.Count)) + 5f;

        public void Tick(Mission mission, float dt, float t)
        {
            if (Done || t < 20f) return;
            Agent me = mission.MainAgent;
            if (me == null) return;
            if (_spot < 0 || _at > Settle + Phase * (1 + 2 * _groups.Count))
            {
                Flush(mission);
                _spot++;
                _at = 0f;
                _phase = -1;
                _shotPhase = -1;
                if (_spot >= _spots.Length)
                {
                    // The sky levers' groups leave them forced (each pair ends "shown"): back to the weather's own.
                    Gameplay.World.CloudShadows.Force = null;
                    Gameplay.World.WeatherWind.Force = null;
                    Gameplay.World.SunShafts.Force = null;
                    Gameplay.World.SceneLook.ForceFalloff = null;
                    Gameplay.World.AtmosphereDirector.ForceDayEnvironment = null;
                    Gameplay.World.AtmosphereDirector.ForceTownEnvironment = null;
                    TreeProbe(0, null);   // (the tree probe's groups end "shown": no probe trees, the run's own reach)
                    Done = true; _record("  frameab: done"); return;
                }
                _resolved = _spots[_spot][0] >= 0f;
                if (_resolved) _record($"  frameab spot {_spot + 1}/{_spots.Length} at ({_spots[_spot][0]:F0},{_spots[_spot][1]:F0}) heading {_spots[_spot][2]:F0}");
            }
            if (!_resolved)
            {
                if (!Resolve(mission, me, dt)) return;
                _resolved = true;
                _at = 0f;
                _record($"  frameab spot {_spot + 1}/{_spots.Length} at ({_spots[_spot][0]:F0},{_spots[_spot][1]:F0}) heading {_spots[_spot][2]:F0} ({_why})");
            }
            _at += dt;
            if (AutoTest.Arguments.Contains("frameab_hold")) Gameplay.Context.OpenWorldCampaignContext.TestHold = true;   // (the ring crash: does the pair's hold matter?)
            float[] s = _spots[_spot];
            var at = new Vec2(s[0], s[1]);
            if ((me.Position.AsVec2 - at).Length > 1.5f)
            {
                var wp = new WorldPosition(mission.Scene, new Vec3(at.x, at.y, mission.Scene.GetTerrainHeight(at, true) + 2f));
                me.TeleportToPosition(new Vec3(at.x, at.y, wp.GetGroundZ() + 0.1f));
            }
            float h = s[2] * (float)Math.PI / 180f;
            me.LookDirection = new Vec3((float)Math.Sin(h), (float)Math.Cos(h), -0.1f).NormalizedCopy();
            // The camera too (MissionScreen.CameraBearing / CameraElevation, as the snaps do): the player's look direction
            // alone left it where it was -- every heading at a spot measured and shot the same view (S5 woods runs, 53).
            try
            {
                object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                if (top != null && top.GetType().Name == "MissionScreen")
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3((float)Math.Sin(h), (float)Math.Cos(h), 0f).RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.12f });
                }
            }
            catch (Exception)
            {
            }
            me.MovementInputVector = Vec2.Zero;
            int phase = _at < Settle ? -1 : (int)((_at - Settle) / Phase);
            if (phase != _phase)
            {
                Flush(mission);
                _phase = phase;
                if (phase >= 1 && phase <= 2 * _groups.Count)
                {
                    Group g = _groups[(phase - 1) / 2];
                    bool shown = phase % 2 == 0;
                    try { g.Show(mission, shown); } catch (Exception e) { _record($"    frameab: {g.Name} {(shown ? "show" : "hide")} failed: {e.GetType().Name}: {e.Message}"); }
                }
            }
            int pending = mission.GetMissionBehavior<FloraStream>()?.Pending ?? 0;
            if (phase >= 0 && (_at - Settle) % Phase > PhaseSettle && pending > 0) _floraWait++;
            // "frameab_shots": one screenshot per phase, 2 s after its settle (screens/frameab_s<spot>_<phase>.png): for
            // the groups whose difference is a look (the fog, the sky levers), not a frame time.
            if (_shots && phase >= 0 && phase != _shotPhase && (_at - Settle) % Phase > PhaseSettle + 2f)
            {
                _shotPhase = phase;
                string what = phase == 0 ? "baseline" : $"{_groups[(phase - 1) / 2].Name.Replace(' ', '_')}_{(phase % 2 == 0 ? "shown" : "hidden")}";
                try
                {
                    string dir = System.IO.Path.Combine(WorldData.Root, "screens");
                    System.IO.Directory.CreateDirectory(dir);
                    string f = System.IO.Path.Combine(dir, $"frameab_s{_spot + 1}_{phase:00}_{what}.png");
                    Utilities.TakeScreenshotAsPng(f);
                    _record($"    frameab shot {f}");
                }
                catch (Exception e) { _record($"    frameab shot failed: {e.GetType().Name}: {e.Message}"); }
            }
            // "frameab_walk": the main thread sampled through each phase's measured window (SpawnProfiler), its joins per phase.
            if (_walk && phase >= 0 && !_walking && (_at - Settle) % Phase > PhaseSettle)
            {
                _walking = true;
                Gameplay.Naval.SpawnProfiler.Begin();
            }
            if (phase >= 0 && (_at - Settle) % Phase > PhaseSettle && pending == 0)
            {
                _dt.Add(dt);
                _objects = Math.Max(_objects, RenderObjects());
                _fpsSum += Utilities.GetRendererFps();
                _fpsN++;
            }
        }

        private readonly bool _walk = AutoTest.Arguments.Contains("frameab_walk");
        private readonly bool _shots = AutoTest.Arguments.Contains("frameab_shots");
        // the tree probe groups: the cells' trees' reach as the run had it, put back by every group but "trees reach 5000"
        private readonly string _reachPrior = BattleSettings.Raw("flora_trees_out_m");

        private void TreeProbe(int arm, string reach)
        {
            NativeSettlementLoader.TreeProbeArm = arm;
            string want = reach ?? _reachPrior;
            if (BattleSettings.Raw("flora_trees_out_m") == want) return;
            BattleSettings.Override("flora_trees_out_m", want);
            NativeSettlementLoader.TreeReachRescan = true;
        }
        private int _shotPhase = -1;
        private bool _walking;

        private void Flush(Mission mission)
        {
            string walk = "";
            if (_walking)
            {
                _walking = false;
                // "frameab_walkfull": the baseline's whole profile (inclusive functions and kernel-wait callers) as well.
                if (_phase == 0 && AutoTest.Arguments.Contains("frameab_walkfull"))
                    foreach (string line in Gameplay.Naval.SpawnProfiler.End($"the main thread at this spot's baseline")) _record("      " + line);
                else walk = "; " + Gameplay.Naval.SpawnProfiler.EndSummary();
            }
            if (_dt.Count == 0 || _phase < 0) { _dt.Clear(); return; }
            var s = _dt.OrderBy(x => x).ToList();
            string what = _phase == 0 ? "baseline (all on)" : $"{_groups[(_phase - 1) / 2].Name} {(_phase % 2 == 1 ? "HIDDEN" : "shown")}";
            string count = _phase == 0 ? "; " + EntitySlots(mission.Scene) : $"; {_groups[(_phase - 1) / 2].Count(mission)}";
            _record($"    {what}: {s.Count} frames, mean {s.Average() * 1000f:F1} ms, p50 {s[s.Count / 2] * 1000f:F1}, p90 {s[(int)(s.Count * 0.9f)] * 1000f:F1}; " +
                    $"render objects {_objects:N0}, renderer fps {(_fpsN > 0 ? _fpsSum / _fpsN : 0f):F0}, flora {mission.Scene.GetFloraInstanceCount():N0}{count}" +
                    (_floraWait > 0 ? $" ({_floraWait} frames not timed: flora rebuilding)" : "") + walk);
            if (_phase == 0) { _record("      " + EntityCensus(mission.Scene)); foreach (string l in LooseRoots(mission)) _record("      " + l); }
            if (_phase == 0) _record("      " + AgentCensus(mission));
            if (_phase == 0) _record("      " + RoomAgents(mission));
            _floraWait = 0;
            _dt.Clear();
            _objects = 0;
            _fpsSum = 0f;
            _fpsN = 0;
        }

        /// <summary>The scene's entities by the kind of their top-level root (with the baseline): what the per-frame slot walk
        /// (0x1CC4A0 -> 0x329960 per entity) is made of. Kind = the root name's first tokens (cwe_far, cwe_piece_tile,
        /// cwe_piece, cwe_road..., else the name without digits). Roots and all entities under them, largest first.</summary>
        internal static string EntityCensus(Scene scene)
        {
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var all = new List<GameEntity>();
                scene.GetEntities(ref all);
                var kindOf = new Dictionary<UIntPtr, string>();
                var roots = new Dictionary<string, int>();
                var ents = new Dictionary<string, int>();
                foreach (GameEntity e in all)
                {
                    if (e == null) continue;
                    var chain = new List<UIntPtr>();
                    GameEntity r = e;
                    string kind = null;
                    while (true)
                    {
                        if (kindOf.TryGetValue(r.Pointer, out kind)) break;
                        chain.Add(r.Pointer);
                        GameEntity p = r.Parent;
                        if (p == null) { kind = Kind(r.Name); roots[kind] = roots.TryGetValue(kind, out int n) ? n + 1 : 1; break; }
                        r = p;
                    }
                    foreach (UIntPtr c in chain) kindOf[c] = kind;
                    ents[kind] = ents.TryGetValue(kind, out int m) ? m + 1 : 1;
                }
                return $"entity census: {all.Count:N0} entities in {roots.Values.Sum():N0} roots ({clock.ElapsedMilliseconds} ms): " +
                       string.Join(", ", ents.OrderByDescending(k => k.Value).Take(16).Select(k => $"{k.Key} {k.Value:N0} ({(roots.TryGetValue(k.Key, out int rr) ? rr : 0):N0} roots)"));
            }
            catch (Exception ex) { return "entity census failed: " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// <summary>The scene's top-level roots that are not ours (no cwe_ name): where they stand and what they are (the
        /// coordinator, 2026-11-08: the whole map runs 44.8k roots against the twin's 2.7k, but the world file has 467, so they
        /// are made at runtime -- or the census reads Parent null inside pieces). Buckets: under a piece (reached from a
        /// cwe_piece root's children: a census artefact), an agent's entity, height over the ground (interior pockets), distance
        /// from the camera, distance to the nearest settlement's gate; tagged / scripted / with children; per settlement; samples.</summary>
        internal static List<string> LooseRoots(Mission m)
        {
            var lines = new List<string>();
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Scene scene = m.Scene;
                var all = new List<GameEntity>();
                scene.GetEntities(ref all);
                var underPiece = new HashSet<UIntPtr>();
                var loose = new List<GameEntity>();
                int ourRoots = 0;
                foreach (GameEntity e in all)
                {
                    if (e == null || e.Parent != null) continue;
                    string n = e.Name ?? "";
                    if (!n.StartsWith("cwe_")) { loose.Add(e); continue; }
                    ourRoots++;
                    if (!n.StartsWith("cwe_piece")) continue;
                    var sub = new List<GameEntity>();
                    e.GetChildrenRecursive(ref sub);
                    foreach (GameEntity c in sub) if (c != null) underPiece.Add(c.Pointer);
                }
                var agentEntities = new HashSet<UIntPtr>(m.Agents.Where(a => a?.AgentVisuals != null).Select(a => a.AgentVisuals.GetEntity()).Where(x => x != null).Select(x => x.Pointer));
                var gates = Settlement.All.Select(s => (s.StringId, At: LivingWorld.MapToScene(s.GatePosition.ToVec2()))).ToList();
                Vec3 cam = scene.LastFinalRenderCameraPosition;
                int inPiece = 0, agent = 0, high = 0, tagged = 0, scripted = 0, withKids = 0, visible = 0, bare = 0;
                int[] camB = new int[5];      // < 300 m, < 1 km, < 3 km, < 10 km, farther
                int[] setB = new int[4];      // nearest gate < 300 m, < 1 km, < 3 km, farther
                var perSettlement = new Dictionary<string, int>();
                var bareKinds = new Dictionary<string, int>();
                var samples = new List<string>();
                int step = Math.Max(1, loose.Count / 16), seen = 0;   // 16 spread over the list
                foreach (GameEntity e in loose)
                {
                    if (underPiece.Contains(e.Pointer)) inPiece++;
                    if (agentEntities.Contains(e.Pointer)) { agent++; continue; }
                    Vec3 p = e.GlobalPosition;
                    float over = p.z - scene.GetTerrainHeight(p.AsVec2, true);
                    if (over > 100f) high++;
                    float dc = (p - cam).Length;
                    camB[dc < 300f ? 0 : dc < 1000f ? 1 : dc < 3000f ? 2 : dc < 10000f ? 3 : 4]++;
                    string near = "?"; float best = float.MaxValue;
                    foreach (var g in gates) { float d = (g.At - p.AsVec2).LengthSquared; if (d < best) { best = d; near = g.StringId; } }
                    best = (float)Math.Sqrt(best);
                    setB[best < 300f ? 0 : best < 1000f ? 1 : best < 3000f ? 2 : 3]++;
                    if (best < 1000f) perSettlement[near] = perSettlement.TryGetValue(near, out int ps) ? ps + 1 : 1;
                    string[] tags = (e.Tags ?? new string[0]).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();   // (Tags reads [""] for none)
                    var scripts = e.GetScriptComponents().Select(s => s?.GetType().Name ?? "?").ToList();
                    bool kids = e.ChildCount > 0;
                    if (tags.Length > 0) tagged++;
                    if (scripts.Count > 0) scripted++;
                    if (kids) withKids++;
                    if (e.GetVisibilityExcludeParents()) visible++;
                    if (tags.Length == 0 && scripts.Count == 0 && !kids)
                    {
                        bare++;
                        string k = Kind(e.Name);
                        bareKinds[k] = bareKinds.TryGetValue(k, out int bk) ? bk + 1 : 1;
                    }
                    if (samples.Count < 16 && seen++ % step == 0)
                        samples.Add($"{e.Name} ({p.x:F0},{p.y:F0},{p.z:F0}) {over:F0} m over the ground, {dc:F0} m from the camera, {best:F0} m from {near}'s gate; " +
                                    $"tags [{string.Join(",", tags.Take(4))}] scripts [{string.Join(",", scripts.Take(3))}] children {e.ChildCount}");
                }
                lines.Add($"loose roots ({clock.ElapsedMilliseconds} ms): {loose.Count:N0} roots without a cwe_ name, {ourRoots:N0} of ours; " +
                          $"also under a piece's children (census artefact) {inPiece:N0}; agents' entities {agent:N0}; over 100 m above the ground {high:N0}; " +
                          $"tagged {tagged:N0}, scripted {scripted:N0}, with children {withKids:N0}, visible {visible:N0}, bare (no tag, script or child) {bare:N0}; siege rows skipped as in pieces {NativeSettlementLoader.RowsSkippedInPieces:N0}");
                lines.Add($"  from the camera: <300 m {camB[0]:N0}, <1 km {camB[1]:N0}, <3 km {camB[2]:N0}, <10 km {camB[3]:N0}, farther {camB[4]:N0}; " +
                          $"to the nearest gate: <300 m {setB[0]:N0}, <1 km {setB[1]:N0}, <3 km {setB[2]:N0}, farther {setB[3]:N0}");
                lines.Add("  by settlement (gate within 1 km): " + string.Join(", ", perSettlement.OrderByDescending(x => x.Value).Take(14).Select(x => $"{x.Key} {x.Value:N0}")) +
                          $" ({perSettlement.Count} settlements)");
                lines.Add("  bare kinds: " + string.Join(", ", bareKinds.OrderByDescending(x => x.Value).Take(14).Select(x => $"{x.Key} {x.Value:N0}")));
                foreach (string s in samples) lines.Add("    " + s);
            }
            catch (Exception ex) { lines.Add("loose roots failed: " + ex.GetType().Name + ": " + ex.Message); }
            return lines;
        }

        private static string Kind(string name)
        {
            if (string.IsNullOrEmpty(name)) return "(unnamed)";
            if (name.StartsWith("cwe_piece_tile_")) return "cwe_piece_tile";
            string[] t = name.Split('_');
            if (name.StartsWith("cwe_") && t.Length >= 2) return t.Length >= 3 && t[1] == "piece" ? "cwe_piece" : "cwe_" + t[1];
            var sb = new System.Text.StringBuilder();
            foreach (char ch in name) if (!char.IsDigit(ch)) sb.Append(ch);
            string k = sb.ToString().TrimEnd('_', '.', ' ');
            return k.Length > 28 ? k.Substring(0, 28) : k;
        }

        /// <summary>Who is near the camera (with the baseline): the active agents within 100 m and 250 m by kind -- mounts,
        /// then humans by their origin type and occupation -- for the towns lane's crowd budget (town_crowd_budget).</summary>
        private static string AgentCensus(Mission mission)
        {
            try
            {
                Vec3 cam = mission.Scene.LastFinalRenderCameraPosition;
                var near = new Dictionary<string, int>();
                var mid = new Dictionary<string, int>();
                int n100 = 0, n250 = 0;
                foreach (Agent a in mission.Agents)
                {
                    if (a == null || !a.IsActive()) continue;
                    float d = (a.Position - cam).Length;
                    if (d > 250f) continue;
                    string kind = !a.IsHuman ? "mount" : a == Agent.Main ? "player"
                        : $"{a.Origin?.GetType().Name ?? "no origin"}/{(a.Character as TaleWorlds.CampaignSystem.CharacterObject)?.Occupation.ToString() ?? "?"}" +
                          (a.IsAIControlled ? "" : " (not AI)");
                    var into = d <= 100f ? near : mid;
                    into[kind] = into.TryGetValue(kind, out int c) ? c + 1 : 1;
                    if (d <= 100f) n100++; else n250++;
                }
                string Fmt(Dictionary<string, int> m) => string.Join(", ", m.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"));
                return $"agents near the camera: {n100} within 100 m ({Fmt(near)}); {n250} more within 250 m ({Fmt(mid)})";
            }
            catch (Exception e) { return "agent census failed: " + e.Message; }
        }

        /// <summary>The people in the interior rooms parked above (150 m+ above the camera) against their floors (Fable,
        /// 2026-10-25: is the market's PhysX step a stuck physics state up there?): height over the navmesh under each,
        /// vertical speed, and how many are below the floor, floating or falling.</summary>
        private static string RoomAgents(Mission mission)
        {
            try
            {
                float camZ = mission.Scene.LastFinalRenderCameraPosition.z;
                int n = 0, below = 0, above = 0, falling = 0, noNav = 0;
                var rows = new List<string>();
                foreach (Agent a in mission.Agents)
                {
                    if (a == null || !a.IsActive() || !a.IsHuman || a.Position.z < camZ + 150f) continue;
                    n++;
                    Vec3 p = a.Position;
                    float nav = new WorldPosition(mission.Scene, new Vec3(p.x, p.y, p.z + 0.5f)).GetNavMeshZ();
                    float vz = a.Velocity.z;
                    float over = float.IsNaN(nav) ? float.NaN : p.z - nav;
                    if (float.IsNaN(nav)) noNav++;
                    else if (over < -0.5f) below++;
                    else if (over > 1.0f) above++;
                    if (vz < -2f) falling++;
                    if (rows.Count < 40) rows.Add($"{a.Name} ({p.x:F0},{p.y:F0},{p.z:F1}) floor {(float.IsNaN(nav) ? "none" : nav.ToString("F1"))} vz {vz:F1}{(a.Controller != TaleWorlds.Core.AgentControllerType.AI ? " ctrl " + a.Controller : "")}");
                }
                return $"room agents (150 m+ above): {n}; below the floor {below}, over 1 m above it {above}, no navmesh under {noNav}, falling {falling}" +
                       (rows.Count > 0 ? "\n        " + string.Join("\n        ", rows) : "");
            }
            catch (Exception e) { return "room agents failed: " + e.Message; }
        }

        /// <summary>The scene's entity slot table (scene+0x99118: base, then the high-water count at +0x99120; 16-byte
        /// entries, live when the high dword of the first qword is set -- 0x32D851): what the per-frame list clear
        /// 0x1CC4A0 walks.</summary>
        private static string EntitySlots(Scene scene)
        {
            try
            {
                IntPtr sp = TerrainLod.ScenePointer(scene);
                if (sp == IntPtr.Zero) return "entity slots: no scene pointer";
                IntPtr table = Marshal.ReadIntPtr(sp + 0x99118);
                long n = Marshal.ReadInt64(sp + 0x99120);
                if (table == IntPtr.Zero || n <= 0 || n > 0x400000) return $"entity slots: table {table}, count {n}";
                long live = 0;
                for (long i = 0; i < n; i++) if ((Marshal.ReadInt64(table + (int)(i * 16)) & unchecked((long)0xFFFFFFFF00000000)) != 0) live++;
                return $"entity slots: {n:N0} walked a frame, {live:N0} live";
            }
            catch (Exception ex) { return "entity slots: " + ex.GetType().Name; }
        }

        // ---------------------------------------------------------------- spots chosen at run time

        private List<Vec2> _probes;
        private int _probe;
        private float _probeAt;
        private int _bestFlora = -1;
        private Vec2 _bestAt;

        /// <summary>"country": on rings 1.5-3 km round the player, the first point 1.4 km or more from every settlement's
        /// gate (scene = map x 50), its ground within 2 m of level over +-10 m. "forest": eight candidates 0.6-2.5 km round
        /// the player, each stood on until the flora stream has rebuilt there (and 2 s), the one with the most flora
        /// instances. True once chosen (written into the spot).</summary>
        private bool Resolve(Mission m, Agent me, float dt)
        {
            float[] s = _spots[_spot];
            Scene scene = m.Scene;
            if (s[0] == -1f)
            {
                var gates = Settlement.All.Select(x => LivingWorld.MapToScene(x.GatePosition.ToVec2())).ToList();
                Vec2 from = me.Position.AsVec2;
                for (float r = 1500f; r <= 3000f; r += 250f)
                {
                    for (int k = 0; k < 16; k++)
                    {
                        double a = k * Math.PI / 8.0;
                        Vec2 c = from + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                        if (gates.Any(g => (g - c).Length < 1400f)) continue;
                        float z = scene.GetTerrainHeight(c, true);
                        float lo = z, hi = z;
                        foreach (Vec2 d in new[] { new Vec2(10, 0), new Vec2(-10, 0), new Vec2(0, 10), new Vec2(0, -10) })
                        {
                            float zz = scene.GetTerrainHeight(c + d, true);
                            lo = Math.Min(lo, zz); hi = Math.Max(hi, zz);
                        }
                        if (hi - lo > 2f || z < 5f) continue;
                        s[0] = c.x; s[1] = c.y;
                        _why = $"open countryside, {gates.Min(g => (g - c).Length):F0} m from the nearest gate";
                        return true;
                    }
                }
                s[0] = from.x + 1500f; s[1] = from.y;
                _why = "open countryside not found; 1.5 km east";
                return true;
            }
            // forest
            if (_probes == null)
            {
                Vec2 from = me.Position.AsVec2;
                _probes = new List<Vec2>();
                for (int k = 0; k < 8; k++)
                {
                    double a = k * Math.PI / 4.0;
                    float r = 600f + 270f * k;
                    _probes.Add(from + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r);
                }
                _probe = 0;
                _probeAt = 0f;
            }
            Vec2 at = _probes[_probe];
            if ((me.Position.AsVec2 - at).Length > 1.5f)
            {
                var wp = new WorldPosition(scene, new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true) + 2f));
                me.TeleportToPosition(new Vec3(at.x, at.y, wp.GetGroundZ() + 0.1f));
                _probeAt = 0f;
            }
            _probeAt += dt;
            int pending = m.GetMissionBehavior<FloraStream>()?.Pending ?? 0;
            if (_probeAt < 2f || (pending > 0 && _probeAt < 12f)) return false;
            int flora = scene.GetFloraInstanceCount();
            _record($"    frameab forest probe ({at.x:F0},{at.y:F0}): {flora:N0} flora instances");
            if (flora > _bestFlora) { _bestFlora = flora; _bestAt = at; }
            if (++_probe < _probes.Count) return false;
            s[0] = _bestAt.x; s[1] = _bestAt.y;
            _why = $"forest: the most flora of {_probes.Count} probes, {_bestFlora:N0} instances";
            _probes = null;
            return true;
        }

        // ---------------------------------------------------------------- the groups

        private readonly Dictionary<string, List<GameEntity>> _hiddenRoots = new Dictionary<string, List<GameEntity>>();
        private readonly Dictionary<string, string> _rootCounts = new Dictionary<string, string>();

        private string RootCount(string key) => _rootCounts.TryGetValue(key, out string c) ? c : "";

        /// <summary>Hides the top-level entities whose names match (SetVisibilityExcludeParents), and shows exactly those
        /// again; an entity removed meanwhile (streamed out) is skipped. One already hidden (a loaded town's stand-in) is
        /// left alone, so it is not shown again for the rest of the run.</summary>
        private void ShowRoots(Mission m, bool on, string key, Func<string, bool> match)
        {
            if (on)
            {
                if (_hiddenRoots.TryGetValue(key, out List<GameEntity> hidden))
                {
                    foreach (GameEntity e in hidden) { try { if (e.Scene != null) e.SetVisibilityExcludeParents(true); } catch (Exception) { } }
                    hidden.Clear();
                }
                return;
            }
            var all = new List<GameEntity>();
            m.Scene.GetEntities(ref all);
            var list = new List<GameEntity>();
            int children = 0;
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null || !match(e.Name ?? "") || !e.GetVisibilityExcludeParents()) continue;
                e.SetVisibilityExcludeParents(false);
                list.Add(e);
                children += e.ChildCount;
            }
            if (_hiddenRoots.TryGetValue(key, out List<GameEntity> still)) list.AddRange(still);   // hidden twice: keep the first's
            _hiddenRoots[key] = list;
            _rootCounts[key] = $"{list.Count} roots ({children:N0} direct children)";
        }

        private static void ShowNamed(Mission m, bool on, params string[] names)
        {
            foreach (string n in names) m.Scene.FindEntityWithName(n)?.SetVisibilityExcludeParents(on);
        }

        private int _settlementRoots;
        private readonly List<GameEntity> _hiddenSettlements = new List<GameEntity>();

        /// <summary>Hides the settlement roots and stand-ins that are shown, and shows exactly those again (before
        /// 2026-10-24 every stand-in was shown afterwards, a loaded town's drawn over its own pieces for the rest of the run).</summary>
        private void ShowSettlements(Mission m, bool on)
        {
            if (on)
            {
                foreach (GameEntity e in _hiddenSettlements) { try { if (e.Scene != null) e.SetVisibilityExcludeParents(true); } catch (Exception) { } }
                _hiddenSettlements.Clear();
                return;
            }
            int n = 0;
            foreach (Settlement st in Settlement.All)
            {
                foreach (string name in new[] { "cwe_set_" + st.StringId, "cwe_setx_" + st.StringId, "cwe_far_" + st.StringId })
                {
                    GameEntity e = m.Scene.FindEntityWithName(name);
                    if (e == null || !e.GetVisibilityExcludeParents()) continue;
                    e.SetVisibilityExcludeParents(false);
                    _hiddenSettlements.Add(e);
                    n++;
                }
            }
            _settlementRoots = n;
        }

        private int _assetCount;

        /// <summary>CustomAssets' placed entities (its public Placed list: the entities it has spawned near the player).</summary>
        private void ShowCustomAssets(Mission m, bool on)
        {
            var b = m.GetMissionBehavior<Gameplay.World.CustomAssets>();
            if (b == null) { _assetCount = -1; return; }
            int n = 0;
            foreach (GameEntity e in b.Placed)
            {
                if (e == null) continue;
                e.SetVisibilityExcludeParents(on);
                n++;
            }
            _assetCount = n;
        }

        // ---------------------------------------------------------------- render objects

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        private static IntPtr _image;

        /// <summary>The render objects in the engine's per-frame 160-byte pool (its two buffers' cursors, the higher):
        /// tools/re/render_alloc_notes.md.</summary>
        private static int RenderObjects()
        {
            try
            {
                if (_image == IntPtr.Zero) _image = GetModuleHandle("TaleWorlds.Native.dll");
                IntPtr engineAt = EngineMap.At(0xD9E160);   // canon engine global (EngineMap)
                IntPtr engine = engineAt == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(engineAt);
                if (engine == IntPtr.Zero) return 0;
                return Math.Max(Marshal.ReadInt32(engine + 0x23C8), Marshal.ReadInt32(engine + 0x23C8 + 0x248));
            }
            catch (Exception) { return 0; }
        }
    }
}
