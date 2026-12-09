using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "agenttest &lt;scene&gt; &lt;count&gt;": how many agents the engine takes. Soldiers are spawned in batches of 100
    /// (250 above 5000) on a grid near the player (one batch a second), logging the live agent count, the reported cap
    /// (Agent max, which NativePatcher's agent_cap raises) and the frame time after each batch, until the count is
    /// reached or a spawn fails. At 0/1000/2000/5000/10000/... agents spawning pauses 5 s and memory (private bytes,
    /// working set, managed heap) and the settled frame time are logged ("budget at"). Then the count is held for 10 s (frame time logged each second), 500 agents with pool
    /// index >= 2040 are removed (faded out / killed) and respawned into the freed slots, and held 5 s more.
    /// A crash shows as the log ending; a hang is sampled by HangSampler.
    /// </summary>
    public class AutoTestAgents : MissionBehavior
    {
        private const int Churn = 500;
        private const float Hold = 10f, Settle = 5f;
        private static readonly int[] Milestones = { 0, 1000, 2000, 5000, 10000, 15000, 20000, 25000, 30000 };

        private readonly List<string> _results = new List<string>();
        private float _t, _next = 15f, _frameSum, _holdEnd;
        private int _frames, _target, _spawned, _phase, _batch = 100, _columns = 60, _milestone;
        private float _settleUntil = -1f;
        private bool _endCheckDisabled, _deployFinishRequested;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            HangSampler.Arm();
            HangSampler.Beat("mission tick");
            _t += dt;
            _frameSum += dt;
            _frames++;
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
            if (_phase == 999 || player == null || _t < _next)
            {
                return;
            }
            if (_phase == 0)
            {
                Mission.Boundaries.Clear();
                _target = AutoTest.Arguments.Length > 1 && int.TryParse(AutoTest.Arguments[1], out int n) ? n : 2500;
                // "at:x,y": the battle happens there (an open world's spawn point can be off the navmesh -- under the
                // sea on the War Sails map -- where every agent spawned costs a full nearest-face search).
                foreach (string arg in AutoTest.Arguments)
                {
                    if (!arg.StartsWith("at:")) continue;
                    string[] xy = arg.Substring(3).Split(',');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var at = new Vec2(float.Parse(xy[0], inv), float.Parse(xy[1], inv));
                    player.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 1f));
                    Record($"agent test: battle at ({at.x:F0}, {at.y:F0})");
                }
                if (_target > 5000)
                {
                    _batch = 250;     // big counts: faster ramp, squarer grid so the block stays near the player
                    _columns = 200;
                }
                int reportedCap = ReportedCap();
                Record($"agent test: target {_target}, reported cap {reportedCap}, live agents {Mission.AllAgents.Count}, batch {_batch}");
                if (reportedCap == 2040 && _target + Mission.AllAgents.Count > reportedCap)
                {
                    // Vanilla cap: the native pool patch is not active, and spawning past the 2040-slot pools overflows
                    // them (the engine has no bounds check). Stop instead of crashing.
                    Finish($"[FAIL] target {_target} exceeds the reported agent cap {reportedCap}: native agent patch not active");
                    return;
                }
                _phase = 1;
            }
            _next = _t + 1f;
            float ms = 1000f * _frameSum / Math.Max(1, _frames);
            _frameSum = 0f; _frames = 0;
            if (_phase == 1)
            {
                // Memory/frame budget: at each milestone stop spawning, let things settle, then measure.
                if (_milestone < Milestones.Length && Milestones[_milestone] <= _target && _spawned >= Milestones[_milestone])
                {
                    if (_settleUntil < 0f)
                    {
                        _settleUntil = _t + Settle;
                    }
                    if (_t < _settleUntil)
                    {
                        return;
                    }
                    Record($"budget at {_spawned} spawned: live agents {Mission.Agents.Count}, frame {ms:F1} ms, {Memory()}");
                    _settleUntil = -1f;
                    _milestone++;
                }
                int ok = 0;
                string error = null;
                for (int i = 0; i < _batch && _spawned < _target && error == null; i++)
                {
                    error = SpawnOne(player);
                    ok += error == null ? 1 : 0;
                }
                HangSampler.Beat("after batch");
                Record($"spawned {_spawned} (+{ok}), live agents {Mission.Agents.Count}, all agents {Mission.AllAgents.Count}, frame {ms:F1} ms, {Memory()}" +
                       (error != null ? $", STOPPED: {error}" : ""));
                if (error != null)
                {
                    Finish($"[FAIL] {_spawned} agents spawned of {_target}");
                }
                else if (_spawned >= _target)
                {
                    Record($"[PASS] {_spawned} agents spawned of {_target}; holding {Hold} s");
                    _phase = 2;
                    _holdEnd = _t + Hold;
                }
                return;
            }
            Record($"{(_phase == 2 ? "hold" : "after churn")}: live agents {Mission.Agents.Count}, all agents {Mission.AllAgents.Count}, " +
                   $"max index {MaxIndex()}, frame {ms:F1} ms");
            if (_t < _holdEnd)
            {
                return;
            }
            if (_phase == 2)
            {
                // Churn: remove the highest-index agents (pool slots above vanilla 2040 when patched), kill some more,
                // then refill the freed slots.
                List<Agent> high = Mission.Agents.Where(a => a != player).OrderByDescending(a => a.Index).Take(Churn).ToList();
                int faded = 0, killed = 0;
                foreach (Agent a in high)
                {
                    HangSampler.Beat($"removing agent index {a.Index}");
                    if (faded < Churn * 4 / 5)
                    {
                        a.FadeOut(true, false);
                        faded++;
                    }
                    else
                    {
                        Mission.KillAgentCheat(a);
                        killed++;
                    }
                }
                HangSampler.Beat("after removal");
                Record($"churn: faded out {faded} and killed {killed} agents, indices {(high.Count > 0 ? high.Last().Index : -1)}..{(high.Count > 0 ? high[0].Index : -1)}; live agents {Mission.Agents.Count}, all agents {Mission.AllAgents.Count}");
                string error = null;
                int ok = 0;
                // Faded-out agents keep their pool slots for a while, so respawn only into real headroom: the engine
                // has no bounds check past the pool capacity (the game's own spawn logic respects the reported cap).
                int cap = ReportedCap(), respawn = cap > 0 ? Math.Min(Churn, cap - Mission.AllAgents.Count) : Churn;
                for (int i = 0; i < respawn && error == null; i++)
                {
                    error = SpawnOne(player);
                    ok += error == null ? 1 : 0;
                }
                HangSampler.Beat("after respawn");
                Record($"churn: respawned {ok} (headroom under cap {cap}: {respawn}){(error != null ? $", STOPPED: {error}" : "")}; live agents {Mission.Agents.Count}, all agents {Mission.AllAgents.Count}, max index {MaxIndex()}");
                if (error != null)
                {
                    Finish($"[FAIL] respawn after churn: {error}");
                    return;
                }
                _phase = 3;
                _holdEnd = _t + 5f;
                return;
            }
            Finish($"[PASS] {_target} agents held for {Hold} s, {Churn} high-index agents removed and respawned; live agents {Mission.Agents.Count}");
        }

        private string SpawnOne(Agent player)
        {
            int k = _spawned;
            Vec2 at = player.Position.AsVec2 + new Vec2(20f + (k % _columns) * 1.6f, (k / _columns) * 1.6f);
            try
            {
                BasicCharacterObject c = player.Character;
                Vec3 pos = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f);
                Vec2 dir = new Vec2(0f, 1f);
                HangSampler.Beat($"spawning agent #{k + 1}");
                var data = new AgentBuildData(c).Team(Mission.PlayerTeam).TroopOrigin(new SideOrigin(c)).Equipment(c.Equipment)
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                if (Mission.SpawnAgent(data) == null)
                {
                    return "SpawnAgent returned null";
                }
                _spawned++;
                return null;
            }
            catch (Exception ex)
            {
                return $"{ex.GetType().Name}: {ex.Message}";
            }
        }

        private static string Memory()
        {
            using (var p = System.Diagnostics.Process.GetCurrentProcess())
            {
                return $"private {p.PrivateMemorySize64 >> 20} MB, working set {p.WorkingSet64 >> 20} MB, managed {GC.GetTotalMemory(false) >> 20} MB";
            }
        }

        private int MaxIndex() => Mission.AllAgents.Count == 0 ? -1 : Mission.AllAgents.Max(a => a.Index);

        private void Finish(string verdict)
        {
            Record(verdict);
            Record("AUTOTEST DONE");
            _phase = 999;
            Utilities.QuitGame();
        }

        /// <summary>The engine's reported agent cap (internal MBAPI.IMBAgent.GetMaximumNumberOfAgents), or -1.</summary>
        private static int ReportedCap()
        {
            try
            {
                var bf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                Type api = typeof(Mission).Assembly.GetType("TaleWorlds.MountAndBlade.MBAPI");
                object agentApi = api?.GetField("IMBAgent", bf)?.GetValue(null) ?? api?.GetProperty("IMBAgent", bf)?.GetValue(null);
                return agentApi == null ? -1 : (int)agentApi.GetType().GetMethod("GetMaximumNumberOfAgents").Invoke(agentApi, null);
            }
            catch (Exception)
            {
                return -1;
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
            catch (IOException)
            {
            }
        }
    }
}
