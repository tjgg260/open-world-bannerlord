using System;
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
    /// "siegetest &lt;scene&gt; &lt;settlement id&gt;": the peace -> siege transition in the open world. The player stands
    /// in the settlement until its townsfolk are about (checks they actually walk), then the settlement goes under
    /// siege: gates close, siege props replace peacetime ones, and the townsfolk must run indoors. PASS if at least 80%
    /// of them are inside within 70 s.
    /// </summary>
    public class AutoTestSiege : MissionBehavior
    {
        private readonly List<string> _results = new List<string>();
        private float _t, _logTimer, _siegeAt = -1f, _peaceCheckAt = -1f;
        private int _phase, _startCount;
        private bool _endCheckDisabled, _deployFinishRequested;
        private string _id;
        private Vec2 _centre;
        private Dictionary<Agent, Vec3> _startPos;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!_endCheckDisabled && Mission.GetMissionBehavior<BattleEndLogic>() is BattleEndLogic end)
            {
                end.ChangeCanCheckForEndCondition(false);
                _endCheckDisabled = true;
            }
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                _deployFinishRequested = true;
                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
            }
            Agent player = Mission.MainAgent;
            if (_phase == 999 || player == null || !player.IsActive())
            {
                return;
            }
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Townsfolk folk = Mission.GetMissionBehavior<Townsfolk>();
            if (_phase == 0 && _t > 12f)
            {
                Mission.Boundaries.Clear();
                foreach (Agent other in Mission.Agents.ToList())
                {
                    if (other != player && other != player.MountAgent && other.IsActive() && Mission.GetMissionBehavior<Townsfolk>()?.Owns(other) != true) other.FadeOut(true, true);
                }
                _id = AutoTest.Arguments.Length > 1 ? AutoTest.Arguments[1] : "town_EN1";
                string[] row = File.ReadAllLines(Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv"))
                    .Select(l => l.Split('\t')).FirstOrDefault(f => f[0] == _id);
                if (row == null)
                {
                    Finish($"settlement {_id} not found");
                    return;
                }
                var inv = CultureInfo.InvariantCulture;
                _centre = new Vec2(float.Parse(row[2], inv), float.Parse(row[3], inv));
                player.TeleportToPosition(new Vec3(_centre.x, _centre.y, Mission.Scene.GetTerrainHeight(_centre, true) + 1f));
                Record($"siege test {_id}: player at the centre ({_centre.x:F0},{_centre.y:F0})");
                _phase = 1;
                return;
            }
            if (_phase == 1)
            {
                int n = folk?.Count(_id) ?? 0;
                if (n > 0 && _peaceCheckAt < 0f)
                {
                    _peaceCheckAt = _t + 30f;
                    _startPos = folk.People(_id).ToDictionary(a => a, a => a.Position);
                    Record($"peace: {n} townsfolk about; gates {loader.GateCount(_id)} live, open");
                    Shot("peace");
                }
                else if (_peaceCheckAt > 0f && _t > _peaceCheckAt)
                {
                    int moved = _startPos.Count(kv => kv.Key.IsActive() && (kv.Key.Position.AsVec2 - kv.Value.AsVec2).Length > 3f);
                    Record($"peace: {moved} of {_startPos.Count} townsfolk walked > 3 m in 30 s");
                    _startCount = folk.Count(_id);
                    Mission.GetMissionBehavior<SiegeTransition>().Declare(_id);
                    _siegeAt = _t;
                    Record($"SIEGE declared on {_id}: {_startCount} townsfolk in the streets, gate passage faces now off: " +
                           $"{string.Join(",", loader.GatePassageFaceIds(_id))}");
                    _phase = 2;
                }
                else if (_t > 150f)
                {
                    Finish($"[FAIL] no townsfolk appeared in {_id}");
                }
                return;
            }
            if (_phase == 2)
            {
                int left = folk.Count(_id);
                if ((_logTimer -= dt) <= 0f)
                {
                    _logTimer = 5f;
                    SiegeTransition st = Mission.GetMissionBehavior<SiegeTransition>();
                    Record($"siege t+{_t - _siegeAt:F0}s: {left} of {_startCount} townsfolk still outside, {folk.Fled} gone indoors; " +
                           $"{st.GuardCount(_id)} gate guards, gates {(st.GatesShutAfter(_id) >= 0f ? $"shut after {st.GatesShutAfter(_id):F0} s" : "still open")} | {st.GuardReport(_id)}");
                    if (_t - _siegeAt > 8f && _t - _siegeAt < 13f) Shot("siege_running");
                }
                if ((left == 0 && Mission.GetMissionBehavior<SiegeTransition>().GatesShutAfter(_id) >= 0f) || _t - _siegeAt > 70f)
                {
                    int inside = _startCount - left;
                    bool pass = _startCount > 0 && inside >= 0.8f * _startCount;
                    Shot("siege_after");
                    float shut = Mission.GetMissionBehavior<SiegeTransition>().GatesShutAfter(_id);
                    pass &= shut >= 0f;
                    Finish($"[{(pass ? "PASS" : "FAIL")}] siege: {inside} of {_startCount} townsfolk ran indoors in {_t - _siegeAt:F0} s; " +
                           $"gate guards shut the gates {(shut >= 0f ? $"after {shut:F0} s" : "-- NOT shut")}");
                }
            }
        }

        private void Shot(string tag)
        {
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, $"siege_{_id}_{tag}.png"));
            }
            catch (Exception)
            {
            }
        }

        private void Finish(string verdict)
        {
            Record(verdict);
            Record("AUTOTEST DONE");
            _phase = 999;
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
            catch (IOException)
            {
            }
        }
    }
}
