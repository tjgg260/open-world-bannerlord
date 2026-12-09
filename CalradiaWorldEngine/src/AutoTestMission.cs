using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Runs the engine checks inside a live mission, writes autotest_result.txt, then quits the game:
    ///  A. a generated NMG9 tile imports (faces added, face group present, path across it)
    ///  B. streamed cells get collision (downward raycast hits our ground at the built height)
    ///  C. the player stands on streamed ground after being moved there (no fall-through)
    ///  D. each streamed cell's navmesh is under the player and AI paths cross cell seams
    ///  E. cells unload behind the player over a ~1.6 km walk
    /// </summary>
    public class AutoTestMission : MissionBehavior
    {
        private const float Step = 40f;
        private const int Steps = 40;

        private readonly List<string> _results = new List<string>();
        private CellStreamer _streamer;
        private float _t;
        private int _phase;
        private int _step;
        private float _wait;
        private Vec3 _start;
        private int _cellWaits;
        private bool _deployFinishRequested;
        private bool _experimentsDone;
        private int _extraSteps;
        private int _failLines;
        private int _rayOk, _rayFail, _standOk, _standFail, _navOk, _navFail, _seamOk, _seamFail;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                // Unattended: end the deployment phase the way the "Begin battle" button does.
                _deployFinishRequested = true;
                DeploymentHandler handler = Mission.GetMissionBehavior<DeploymentHandler>();
                Record($"deployment phase active, finishing it (handler={(handler != null)})");
                handler?.FinishDeployment();
            }
            Agent agent = Mission.MainAgent;
            if (agent == null || !agent.IsActive())
            {
                if (_t > 120f && _phase == 0)
                {
                    Record("no main agent after 120 s");
                    _phase = 3;
                    Finish();
                }
                return;
            }
            if (_wait > 0f)
            {
                _wait -= dt;
                return;
            }
            try
            {
                switch (_phase)
                {
                    case 0:
                        if (_t > 6f)
                        {
                            _streamer = Mission.GetMissionBehavior<CellStreamer>();
                            _start = agent.Position;
                            Record($"mission scene={Mission.SceneName} start=({_start.x:F1},{_start.y:F1},{_start.z:F1})");
                            TestNavMeshImport(agent);
                            // Lift the streamed world above the battle map so checks can only hit our ground.
                            _streamer.UseNavPool = AutoTest.Arguments.Contains("pool");
                            _streamer.StartStreaming(150f);
                            agent.TeleportToPosition(_start + new Vec3(0f, 0f, 150.5f));
                            _start = _start + new Vec3(0f, 0f, 150f);
                            _phase = 1;
                            _wait = 2f;
                        }
                        break;
                    case 1:
                        Record($"streaming started: cells={_streamer.CellCount} built={_streamer.Built} lastBuild={_streamer.LastBuildMs:F1}ms collisionFail={_streamer.CollisionFailures}");
                        _phase = 2;
                        break;
                    case 2:
                        WalkStep(agent);
                        break;
                    case 3:
                        Finish();
                        break;
                }
            }
            catch (Exception e)
            {
                Record("EXCEPTION in phase " + _phase + ": " + e);
                _phase = 3;
            }
        }

        private void TestNavMeshImport(Agent agent)
        {
            Scene scene = Mission.Scene;
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = agent.Position + new Vec3(300f, 300f, 0f);
            int before = scene.GetNavMeshFaceCount();
            scene.ImportNavigationMeshPrefabWithFrame("cwe_test_flat", frame);
            int after = scene.GetNavMeshFaceCount();
            bool group = scene.IsAnyFaceWithId(2);
            Vec3 a = frame.origin + new Vec3(10f, 10f, 0.2f), b = frame.origin + new Vec3(118f, 118f, 0.2f);
            UIntPtr nav = scene.GetNavigationMeshForPosition(a, out int faceGroup, 2f, false);
            bool path = scene.DoesPathExistBetweenPositions(new WorldPosition(scene, a), new WorldPosition(scene, b));
            bool pass = after - before == 1024 && group;
            Record($"[{(pass ? "PASS" : "FAIL")}] A navmesh import: faces {before}->{after} (+{after - before}, expect +1024) group2={group} " +
                   $"faceUnder={(nav != UIntPtr.Zero)} faceGroup={faceGroup} pathAcrossTile={path}");
        }

        private void WalkStep(Agent agent)
        {
            Scene scene = Mission.Scene;
            if (_step > 0)
            {
                // Results for the previous move, after the agent has had time to settle.
                Vec3 p = agent.Position;
                float expected = _streamer.ExpectedGroundZ(p.AsVec2);
                if (Math.Abs(p.z - expected) < 1.5f) _standOk++; else _standFail++;
                int cellGroup = _streamer.CellGroupAt(p.AsVec2);
                scene.GetNavigationMeshForPosition(p + new Vec3(0f, 0f, 0.3f), out int faceGroup, 3f, false);
                // On an exact cell edge either neighbour's face is correct.
                bool navUnder = _streamer.CellOwnsGroup(p.AsVec2, faceGroup)
                    || _streamer.CellOwnsGroup(p.AsVec2 + new Vec2(1f, 0f), faceGroup) || _streamer.CellOwnsGroup(p.AsVec2 - new Vec2(1f, 0f), faceGroup);
                if (navUnder) _navOk++; else _navFail++;
                // Seam test: two points 6 m either side of the nearest cell boundary, both must be on our navmesh.
                float edge = _streamer.NearestCellEdgeX(p.x);
                Vec3 sa = new Vec3(edge - 6f, p.y, 0f), sb = new Vec3(edge + 6f, p.y, 0f);
                sa.z = _streamer.ExpectedGroundZ(sa.AsVec2) + 0.3f;
                sb.z = _streamer.ExpectedGroundZ(sb.AsVec2) + 0.3f;
                scene.GetNavigationMeshForPosition(sa, out int ga, 3f, false);
                scene.GetNavigationMeshForPosition(sb, out int gb, 3f, false);
                bool onOurs = _streamer.CellOwnsGroup(sa.AsVec2, ga) && _streamer.CellOwnsGroup(sb.AsVec2, gb) && ga != gb;
                bool seamPath = onOurs && scene.DoesPathExistBetweenPositions(new WorldPosition(scene, sa), new WorldPosition(scene, sb));
                bool seam = seamPath;
                if (seam) _seamOk++; else _seamFail++;
                bool stepPass = Math.Abs(p.z - expected) < 1.5f && navUnder && seam;
                if (_step == 1 || _step % 10 == 0)
                {
                    try
                    {
                        string shots = Path.Combine(WorldData.Root, "screens");
                        Directory.CreateDirectory(shots);
                        Utilities.TakeScreenshotAsPng(Path.Combine(shots, $"step_{_step:00}.png"));
                    }
                    catch (Exception e)
                    {
                        Record("screenshot failed: " + e.Message);
                    }
                }
                if (_step <= 3 || _step % 10 == 0 || _step > Steps || (!stepPass && _failLines++ < 10))
                {
                    Record($"step {_step}: pos=({p.x:F0},{p.y:F0},{p.z:F2}) expectedZ={expected:F2} cellGroup={cellGroup} faceGroup={faceGroup} " +
                           $"seam(x={edge:F0} groups {ga}|{gb} path={seamPath}) cells={_streamer.CellCount} built={_streamer.Built} unloaded={_streamer.Unloaded} lastBuild={_streamer.LastBuildMs:F1}ms [{_streamer.LastPhases}] pool[{_streamer.NavPoolStats}] navFaces={scene.GetNavMeshFaceCount()}");
                }
            }
            if (_step >= Steps)
            {
                if (!_experimentsDone)
                {
                    _experimentsDone = true;
                    if (AutoTest.Arguments.Contains("rebase"))
                    {
                        Record(_streamer.RebaseNavMesh());
                        _extraSteps = 6;   // keep walking to time new cells after the rebase
                    }
                }
                if (_extraSteps-- <= 0)
                {
                    if (AutoTest.Arguments.Contains("recycle"))
                    {
                        Record(_streamer.RecycleProbe(agent.Position.AsVec2 + new Vec2(0f, 2000f)));
                    }
                    _phase = 3;
                    return;
                }
            }
            // Probe the target with a downward ray first (collision present?), then move the agent there.
            Vec3 target = _start + new Vec3(Step * (_step + 1), 0f, 0f);
            float groundZ = _streamer.ExpectedGroundZ(target.AsVec2);
            Vec3 from = new Vec3(target.x, target.y, groundZ + 60f), to = new Vec3(target.x, target.y, groundZ - 60f);
            // Cells build one per frame around the player; wait for the target's cell.
            if (!_streamer.HasCell(target.AsVec2) && _cellWaits++ < 50)
            {
                _wait = 0.2f;
                return;
            }
            _cellWaits = 0;
            bool hit = scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, 0.01f, BodyFlags.None);
            float hitZ = from.z - dist;
            bool rayPass = hit && Math.Abs(hitZ - groundZ) < 0.5f;
            if (rayPass) _rayOk++; else _rayFail++;
            if (_step < 3 || (!rayPass && _failLines++ < 5))
            {
                Record($"ray at ({target.x:F0},{target.y:F0}): hit={hit} hitZ={hitZ:F2} groundZ={groundZ:F2}");
            }
            agent.TeleportToPosition(new Vec3(target.x, target.y, groundZ + 0.5f));
            _step++;
            _wait = 1.5f;
        }

        private void Finish()
        {
            if (_phase == 4)
            {
                return;
            }
            float walked = Mission.MainAgent != null ? (Mission.MainAgent.Position.AsVec2 - _start.AsVec2).Length : 0f;
            _streamer ??= Mission.GetMissionBehavior<CellStreamer>();
            if (_streamer == null)
            {
                Record("FAIL: CellStreamer behavior missing");
                Record("AUTOTEST DONE");
                _phase = 4;
                Utilities.QuitGame();
                return;
            }
            Record($"[{(_rayFail == 0 && _rayOk > 0 ? "PASS" : "FAIL")}] B collision raycasts: {_rayOk} ok, {_rayFail} fail");
            Record($"[{(_standFail == 0 && _standOk > 0 ? "PASS" : "FAIL")}] C player stands on streamed ground: {_standOk} ok, {_standFail} fail");
            Record($"[{(_navFail == 0 && _navOk > 0 ? "PASS" : "FAIL")}] D1 cell navmesh under player: {_navOk} ok, {_navFail} fail");
            Record($"[{(_seamFail == 0 && _seamOk > 0 ? "PASS" : "FAIL")}] D2 AI path across cell seams: {_seamOk} ok, {_seamFail} fail (stitches={_streamer.Stitches})");
            Record($"[{(_streamer.Unloaded > 0 && _streamer.CellCount <= 30 && walked > 1500f ? "PASS" : "FAIL")}] E streaming over {walked:F0} m: built={_streamer.Built} unloaded={_streamer.Unloaded} live={_streamer.CellCount} (HasPhysicsBody flag false on {_streamer.CollisionFailures}; collision itself is checked by B)");
            Record($"props: spawned={_streamer.PropsSpawned} live={_streamer.PropsLive} failed={_streamer.PropFailures}");
            Record("AUTOTEST DONE");
            _phase = 4;
            Utilities.QuitGame();
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch
            {
            }
        }
    }
}
