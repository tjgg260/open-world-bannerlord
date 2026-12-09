using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// "livingnew town_EN1 1 12 navalspawn [navalorig] [navalpool]": seven ships (five hulls, then two of them again)
    /// spawned one after another in deep water near the player, 8 s apart. Per spawn: total time, the navmesh work inside
    /// it (face switches and how many by index, imports and how many incremental, their times), the worst frame in the
    /// 3 s from the spawn, private memory before and 7 s after. Then 8 crew board ship 6 and should walk its deck to the
    /// oars (the deck navmesh works). naval_spawn_result.txt; the last spawn is profiled into naval_spawn_profile.txt.
    /// navalorig: ships 1-2 spawn with the engine's own navmesh paths (scene-wide face switching, whole-navmesh import
    /// recompute) -- the freeze as it was. navalpool: a deck navmesh per seen hull imported ahead (ShipNavmeshPool).
    /// </summary>
    public class NavalSpawnTest : MissionLogic
    {
        // Ships 1-2: the original scene-wide face switching (the profile of the freeze); ships 3-7: five hulls with the
        // by-index switching (ShipNavmeshFaces), in one run.
        private static readonly string[] Hulls = { "empire_medium_ship", "nord_mediumballista_ship",
            "northern_medium_ship", "sturgia_heavy_ship", "western_light_ship", "empire_medium_ship", "nord_mediumballista_ship" };
        private static int ProfileSpawns => AutoTest.Arguments.Contains("navalorig") ? 2 : 0;
        private readonly List<string> _results = new List<string>();
        private readonly Stopwatch _frame = new Stopwatch();
        private readonly List<MissionShip> _spawned = new List<MissionShip>();
        private float _t, _next = 12f;
        private int _step, _failures;
        private NavalShipsLogic _ships;
        private NavalAgentsLogic _agents;
        private Vec2 _sea, _heading;
        private float _windowEnd = -1f, _worst;
        private string _pending;
        private long _memBefore;
        private float _memAt = -1f;
        private readonly List<float> _worsts = new List<float>();
        private readonly List<long> _spawnMs = new List<long>();
        private readonly List<double> _memDeltas = new List<double>();
        private readonly List<float> _quiet = new List<float>();
        private readonly List<Agent> _crew = new List<Agent>();
        private float _crewCheck = -1f;
        private bool _preloaded;
        private ShipPrewarm.Prepared _prep;
        /// <summary>Spawns prepared over the frames before them (ShipPrewarm); "navalstaged0": all in the spawn frame.</summary>
        private static bool Staged => !AutoTest.Arguments.Contains("navalstaged0");

        public override void OnMissionTick(float dt)
        {
            if (_frame.IsRunning)
            {
                float ms = (float)_frame.Elapsed.TotalMilliseconds;
                if (_windowEnd > 0f)
                {
                    _worst = Math.Max(_worst, ms);
                    if (_t > _windowEnd)
                    {
                        Record($"{_pending}; worst frame from the spawn on {_worst:F0} ms");
                        _worsts.Add(_worst);
                        _windowEnd = -1f;
                    }
                }
                else if (_prep != null) _worst = Math.Max(_worst, ms);   // the preparation frames count for the spawn
                else if (_step == 1 && _t > 8f) _quiet.Add(ms);
            }
            _frame.Restart();
            _t += dt;
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Record($"t={_t:F1} step {_step} FAILED: {e}");
                if (_spawned.Count == 0) _step = 99;
            }
        }

        private void Tick()
        {
            Agent me = Mission.MainAgent;
            if (_step == 0 && _t > 5f && me != null)
            {
                _step = 1;
                _ships = Mission.GetMissionBehavior<NavalShipsLogic>();
                _agents = Mission.GetMissionBehavior<NavalAgentsLogic>();
                _agents.UpdateTeamAgentsData();
                File.Delete(Path.Combine(ModulePaths.Own, "naval_spawn_profile.txt"));
                // "navalprofprep": every preparation step sampled too (slows them down).
                if (AutoTest.Arguments.Contains("navalprofprep")) ShipPrewarm.StepProfile = Profile;
                bool found = NavalSpikeTest.FindSea(Mission.Scene, me.Position.AsVec2, out _sea, out _heading);
                Record($"naval spawn test: face fast path {(ShipNavmeshFaces.FastPath ? "ON" : "OFF (original scene-wide switching)")}; navmesh faces in the scene {Mission.Scene.GetNavMeshFaceCount()}; " +
                       (found ? $"deep water at ({_sea.x:F0},{_sea.y:F0}), heading {_heading}" : "NO deep water"));
                if (!found) _step = 99;
            }
            if (_memAt > 0f && _t > _memAt)
            {
                _memAt = -1f;
                double d = (Mem() - _memBefore) / 1048576.0;
                _memDeltas.Add(d);
                Record($"  memory 7 s after: private {d:+0;-0} MB");
            }
            if (_step == 1 && _spawned.Count == 2 && !_preloaded && _windowEnd < 0f && AutoTest.Arguments.Contains("navalpool"))
            {
                // What a world load would do ahead of time: one deck navmesh block for each hull seen so far (ships 1-2's
                // hulls; ships 6-7 are the same hulls and take them, ships 3-5 import as usual).
                _preloaded = true;
                ShipNavmeshFaces.FastPath = true;   // the pool switches its faces off by index (ships 1-2 had it off)
                foreach (string name in ShipNavmeshPool.Seen.ToList())
                {
                    double ms = ShipNavmeshPool.Preload(Mission, name);
                    Record($"t={_t:F0} navmesh pool: {name} imported ahead in {ms:F0} ms (outside any spawn)");
                }
                _next = Math.Max(_next, _t + 4f);
            }
            else if (_step == 1 && _t > _next && _spawned.Count < Hulls.Length && _windowEnd < 0f)
            {
                int i = _spawned.Count;
                if (Staged && i >= ProfileSpawns && _prep == null)
                {
                    _worst = 0f;
                    _memBefore = Mem();
                    // "navallaterphys": ships 3-4 get their physics bodies in a step of their own (experiment).
                    ShipPrewarm.LaterPhysics = AutoTest.Arguments.Contains("navallaterphys") && (i == 2 || i == 3);
                    _prep = ShipPrewarm.Prepare(new Ship(HullOf(i)), FrameOf(i));
                    return;
                }
                if (_prep != null && !_prep.CanSpawn) return;
                _next = _t + 8f;
                SpawnOne(i);
                if (_spawned.Count == Hulls.Length) _step = 2;
            }
            else if (_step == 2 && _t > _next)
            {
                _step = 3;
                Crew();
                _crewCheck = _t + 12f;
            }
            else if (_step == 3 && _t > _crewCheck)
            {
                _step = 4;
                MissionShip s = _spawned[Math.Min(5, _spawned.Count - 1)];   // ship 6: a pooled deck navmesh, attached from its block
                int onShip = _crew.Count(a => a.IsActive() && s.GetIsAgentOnShip(a));
                int rowing = s.ShipOarMachines.Count(o => o.PilotAgent != null);
                float moved = _crew.Where(a => a.IsActive()).Select(a => a.Position.AsVec2).ToList() is var p && p.Count > 1 ? p.Max(x => (x - p[0]).Length) : 0f;
                Record($"crew check 12 s after boarding ship 6: {onShip} of {_crew.Count} on the ship, {rowing} oars manned, crew spread {moved:F1} m " +
                       $"(the deck navmesh {(rowing > 0 ? "works: they walked to the oars" : "-- nobody reached an oar")})");
                Summary();
            }
        }

        private static ShipHull HullOf(int i) => MBObjectManager.Instance.GetObject<ShipHull>(Hulls[i]) ??
                                                 MBObjectManager.Instance.GetObjectTypeList<ShipHull>().First(h => !string.IsNullOrEmpty(h.MissionShipObjectId));

        private MatrixFrame FrameOf(int i)
        {
            Vec2 at = _sea + _heading * (90f * i) + _heading.RightVec() * (i % 2 == 0 ? 0f : 50f);
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = new Vec3(at.x, at.y, Mission.Scene.GetWaterLevelAtPosition(at, true, false));
            frame.rotation.f = new Vec3(_heading.x, _heading.y, 0f);
            frame.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return frame;
        }

        private void SpawnOne(int i)
        {
            ShipPrewarm.Prepared prep = _prep;
            _prep = null;
            ShipHull hull = prep != null ? prep.Origin.Hull : HullOf(i);
            MatrixFrame frame = prep?.Frame ?? FrameOf(i);
            if (prep == null)
            {
                _memBefore = Mem();
                _worst = 0f;
            }
            ShipNavmeshFaces.FastPath = i >= ProfileSpawns;
            NavmeshImportPatch.Enabled = i >= ProfileSpawns;
            int inc0 = NavmeshImportPatch.Incremental;
            // The sampler slows a spawn down (it suspends the main thread every few ms): only the last ship is profiled.
            bool profiled = i == 0 || i == Hulls.Length - 1 || AutoTest.Arguments.Contains("navalprof");
            if (profiled) SpawnProfiler.Begin();
            MissionShip s = NavalWorldLogic.Spawn(_ships, prep?.Origin ?? new Ship(hull), frame, Mission.PlayerTeam, true, out long ms, prep);
            List<string> profile = profiled ? SpawnProfiler.End($"ship {i + 1} {hull.StringId} ({(ShipNavmeshFaces.FastPath ? "faces by index" : "original faces")})") : null;
            _spawned.Add(s);
            _spawnMs.Add(ms);
            _pending = $"t={_t:F0} ship {i + 1} {hull.StringId} ({(ShipNavmeshFaces.FastPath ? "by index" : "ORIGINAL")}): spawn {ms} ms; face switches {NavalWorldLogic.LastFaceCalls} ({NavalWorldLogic.LastFastFaceCalls} by index) " +
                       $"{NavalWorldLogic.LastFaceMs:F0} ms; navmesh imports {NavalWorldLogic.LastImports} {NavalWorldLogic.LastImportMs:F0} ms; " +
                       $"the rest {ms - NavalWorldLogic.LastFaceMs - NavalWorldLogic.LastImportMs:F0} ms; floating {s.Physics.NavalSinkingState}; " +
                       $"incremental imports {NavmeshImportPatch.Incremental - inc0} (islands {NavmeshImportPatch.LastMs:F1} ms{(NavmeshImportPatch.Fallbacks > 0 ? ", last whole recompute: " + NavmeshImportPatch.LastFallback : "")}); " +
                       $"face attaches so far {NavmeshScanPatch.Calls} ({NavmeshScanPatch.HintedCalls} from the ship's block); navmesh pool taken {ShipNavmeshPool.Taken}, missed {ShipNavmeshPool.Missed}";
            if (ShipNavmeshFaces.SlowIds.Count > 0)
            {
                _pending += $"; scene-wide face switches for ids {string.Join(",", ShipNavmeshFaces.SlowIds)}";
                ShipNavmeshFaces.SlowIds.Clear();
            }
            if (prep != null)
                _pending += $"; prepared over the frames before ({string.Join(" / ", prep.StepMs.Select(v => v.ToString("F0")))} ms: instantiate{(prep.LaterPhysics ? " without bodies" : "")} / clean upgrades " +
                            $"(last of {prep.CleanFrames + 1} frames; the others {prep.CleanMs:F0} ms in all) / deck navmesh{(prep.LaterPhysics ? " / bodies" : "")}), {(prep.Used ? "taken by the spawn" : "NOT TAKEN")}";
            if (profile != null) Profile(profile);
            _windowEnd = _t + 3f;
            _memAt = _t + 7f;
        }

        private void Crew()
        {
            MissionShip s = _spawned[Math.Min(5, _spawned.Count - 1)];   // ship 6: a pooled deck navmesh, attached from its block
            CharacterObject troop = CharacterObject.PlayerCharacter.Culture.BasicTroop;
            for (int i = 0; i < 8; i++)
            {
                if (!s.GetNextCrewSpawnGlobalFrame(out MatrixFrame at)) at = s.GetNextOuterInnerSpawnGlobalFrame();
                Vec2 dir = at.rotation.f.AsVec2.Normalized();
                Vec3 pos = at.origin;
                var data = new AgentBuildData(troop).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(troop, -1, null, default))
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                Agent a = Mission.SpawnAgent(data);
                if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                a.Formation = s.Formation;
                _agents.AddAgentToShip(a, s);
                _crew.Add(a);
            }
            s.ShipOrder.FormationJoinShip(s.Formation);
            s.SetShipOrderActive(true);
            s.ShipOrder.SetOrderOarsmenLevel(2);
            Record($"t={_t:F0} 8 x {troop.Name} boarded ship 6 ({s.ShipOarMachines.Count} oars), ship orders on");
        }

        private void Summary()
        {
            Record("SUMMARY");
            List<float> q = _quiet.OrderBy(v => v).ToList();
            if (q.Count > 0) Record($"  frames before any spawn: median {q[q.Count / 2]:F1} ms, worst {q.Max():F0} ms");
            Record(ProfileSpawns > 0 ? $"  ships 1-{ProfileSpawns} with the engine's own navmesh paths, the rest patched" : "  all ships with the navmesh patches");
            Record($"  navmesh import patch {(NavmeshImportPatch.Active ? "on" : "NOT APPLIED")}: {NavmeshImportPatch.Imports} imports, {NavmeshImportPatch.Incremental} incremental, {NavmeshImportPatch.Fallbacks} whole; " +
                   $"face switches by id started at an imported block natively: {NavmeshImportPatch.BlockWalks} ({NavmeshImportPatch.BlockCount} blocks)");
            Record($"  spawn time: {string.Join(", ", _spawnMs)} ms; worst frame per spawn: {string.Join(", ", _worsts.Select(w => w.ToString("F0")))} ms " +
                   $"({_worsts.Skip(ProfileSpawns).Count(w => w > 50f)} patched spawns over 50 ms)");
            Record($"  memory per ship (7 s after): {string.Join(", ", _memDeltas.Select(m => m.ToString("+0;-0")))} MB");
            Record($"  face switches in all {ShipNavmeshFaces.Calls} ({ShipNavmeshFaces.FastCalls} by index) {ShipNavmeshFaces.Ms:F0} ms; ships alive {_ships.AllShips.Count}");
        }

        private void Profile(List<string> lines)
        {
            Log.Info("naval spawn: " + string.Join(Environment.NewLine, lines));
            try
            {
                File.AppendAllLines(Path.Combine(ModulePaths.Own, "naval_spawn_profile.txt"), lines);
            }
            catch (IOException)
            {
            }
        }

        private static long Mem()
        {
            Process p = Process.GetCurrentProcess();
            p.Refresh();
            return p.PrivateMemorySize64;
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("naval spawn: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "naval_spawn_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
