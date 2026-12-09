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
    /// "town &lt;settlement id&gt;" autotest: starts 300 m outside the settlement on the line through its gate, walks up to the
    /// gate and on into the centre, checking ground, collision and props, whether the settlement's own navmesh loaded,
    /// and whether an AI path leads from the countryside in through the gate. Screenshots the approach.
    /// </summary>
    public class AutoTestTown : MissionBehavior
    {
        private const float Step = 25f;

        private readonly List<string> _results = new List<string>();
        private CellStreamer _streamer;
        private CellStreamer.SettlementInfo _target;
        private float _t, _wait;
        private int _phase, _step, _shots;
        private bool _deployFinishRequested;
        private Vec2 _startWorld, _dir;
        private float _totalToGate;
        private int _standOk, _standFail, _rayOk, _rayFail;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                _deployFinishRequested = true;
                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
            }
            Agent agent = Mission.MainAgent;
            if (agent == null || !agent.IsActive() || _phase >= 9)
            {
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
                        if (_t > 6f) Begin(agent);
                        break;
                    case 1:
                        Approach(agent);
                        break;
                    case 2:
                        Finish();
                        break;
                }
            }
            catch (Exception e)
            {
                Record("EXCEPTION: " + e);
                Finish();
            }
        }

        private void Begin(Agent agent)
        {
            string id = AutoTest.Arguments.FirstOrDefault() ?? "town_EN1";
            _target = CellStreamer.LoadSettlements().FirstOrDefault(s => s.Id == id);
            if (_target == null)
            {
                Record($"FAIL: settlement {id} not in settlements.tsv");
                Finish();
                return;
            }
            _dir = (_target.World - _target.Gate).Normalized();            // outside -> gate -> centre
            _startWorld = _target.Gate - _dir * 300f;
            _totalToGate = 300f;
            _streamer = Mission.GetMissionBehavior<CellStreamer>();
            _streamer.StartWorldPoint = _startWorld;
            _streamer.StartStreaming(150f);
            Vec3 p = agent.Position + new Vec3(0f, 0f, 150.5f);
            agent.TeleportToPosition(p);
            Record($"target {_target.Id} '{_target.Name}' ({_target.Kind}, scene {_target.Scene}) centre=({_target.World.x:F0},{_target.World.y:F0}) gate=({_target.Gate.x:F0},{_target.Gate.y:F0}) radius={_target.Radius:F0} rot={_target.RotationDeg:F0}");
            _phase = 1;
            _wait = 3f;
        }

        private void Approach(Agent agent)
        {
            Scene scene = Mission.Scene;
            float along = _step * Step;                                   // metres travelled from the start
            float total = _totalToGate + _target.Radius * 0.6f;           // through the gate, well inside
            Vec2 world = _startWorld + _dir * Math.Min(along, total);
            Vec2 sp = _streamer.WorldToScene(world);
            if (!_streamer.HasCell(sp))
            {
                _wait = 0.3f;
                return;
            }
            float ground = _streamer.ExpectedGroundZ(sp);
            bool hit = scene.RayCastForClosestEntityOrTerrain(new Vec3(sp.x, sp.y, ground + 80f), new Vec3(sp.x, sp.y, ground - 80f), out float dist, 0.01f, BodyFlags.None);
            float hitZ = ground + 80f - dist;
            if (hit) _rayOk++; else _rayFail++;
            agent.TeleportToPosition(new Vec3(sp.x, sp.y, Math.Max(hitZ, ground) + 0.5f));
            _wait = 1.6f;
            if (_step > 0)
            {
                Vec3 p = agent.Position;
                float dz = p.z - Math.Max(hitZ, ground);
                if (Math.Abs(dz) < 2.5f) _standOk++; else _standFail++;
            }
            float toGate = (world - _target.Gate).Length;
            bool inside = (world - _target.World).Length < (_target.Gate - _target.World).Length - 5f;
            if (_step % 2 == 0 || toGate < 30f)
            {
                Record($"step {_step}: {along:F0} m, {toGate:F0} m to gate, inside={inside} ground={ground:F1} hitZ={hitZ:F1} hit={hit} " +
                       $"cells={_streamer.CellCount} props live={_streamer.PropsLive} spawned={_streamer.PropsSpawned} meshBodies={_streamer.MeshBodies} navFaces={scene.GetNavMeshFaceCount()}");
            }
            if (_step % 3 == 0 || toGate < 30f)
            {
                Shot($"town_{_shots++:00}_{(int)along}m");
            }
            if (along >= total)
            {
                _phase = 2;
                return;
            }
            _step++;
        }

        private void Finish()
        {
            if (_phase == 9)
            {
                return;
            }
            if (_target != null && _streamer != null)
            {
                Scene scene = Mission.Scene;
                CellStreamer.SettlementInfo s = _streamer.Settlements.FirstOrDefault(x => x.Id == _target.Id);
                Record($"[{(s?.NavGroupId >= 0 ? "PASS" : "FAIL")}] settlement navmesh loaded: group={s?.NavGroupId}");
                Vec2 outside = _streamer.WorldToScene(_target.Gate - _dir * 40f), centre = _streamer.WorldToScene(_target.World);
                var a = new Vec3(outside.x, outside.y, _streamer.ExpectedGroundZ(outside) + 0.3f);
                var b = new Vec3(centre.x, centre.y, _streamer.ExpectedGroundZ(centre) + 0.3f);
                scene.GetNavigationMeshForPosition(a, out int ga, 3f, false);
                scene.GetNavigationMeshForPosition(b, out int gb, 4f, false);
                bool path = scene.DoesPathExistBetweenPositions(new WorldPosition(scene, a), new WorldPosition(scene, b));
                Record($"[{(path ? "PASS" : "FAIL")}] AI path countryside -> gate -> town centre: outsideGroup={ga} centreGroup={gb} path={path}");
                Record($"[{(_standFail == 0 ? "PASS" : "FAIL")}] player stands on ground all the way in: {_standOk} ok, {_standFail} fail; raycasts {_rayOk} hit, {_rayFail} miss");
                Record($"props spawned={_streamer.PropsSpawned} live={_streamer.PropsLive} failed={_streamer.PropFailures} meshBodies={_streamer.MeshBodies}");
            }
            Record("AUTOTEST DONE");
            _phase = 9;
            Utilities.QuitGame();
        }

        private void Shot(string name)
        {
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, name + ".png"));
            }
            catch (Exception e)
            {
                Record("screenshot failed: " + e.Message);
            }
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
