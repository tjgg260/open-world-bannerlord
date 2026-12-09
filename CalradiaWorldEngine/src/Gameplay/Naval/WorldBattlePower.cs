using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The battle power the team AI asks for (TeamQuerySystem.TotalPowerRatio -> IBattlePowerCalculationLogic), for the
    /// world's in-place fights. Native missions have BattlePowerCalculationLogic, which sums the troops of an
    /// IMissionAgentSpawnLogic the world does not have; without either, the naval tactics' first decision
    /// (TacticNavalBalancedOffense.GetTacticWeight) threw a NullReferenceException in Team.AddTeamAI and the sea battle
    /// fell back to a fight on foot (run 20261021_152541). Here a team's power is that of its active agents (their
    /// characters' GetPower), recounted at most once a second.
    /// </summary>
    public class WorldBattlePower : MissionLogic, IBattlePowerCalculationLogic
    {
        private readonly Dictionary<Team, float> _power = new Dictionary<Team, float>();
        private float _at = -1f;

        public bool IsTeamPowersCalculated => true;

        public float GetTotalTeamPower(Team team)
        {
            float now = Mission.CurrentTime;
            if (now - _at > 1f || !_power.ContainsKey(team))
            {
                _at = now;
                _power.Clear();
                foreach (Team t in Mission.Teams)
                {
                    float p = 0f;
                    foreach (Agent a in t.ActiveAgents) p += a.Character?.GetPower() ?? 1f;
                    _power[t] = p;
                }
            }
            return _power.TryGetValue(team, out float v) ? v : 0f;
        }

        /// <summary>Into the running mission if it has no battle power logic yet.</summary>
        public static void Ensure(Mission mission)
        {
            if (mission == null || mission.GetMissionBehavior<IBattlePowerCalculationLogic>() != null) return;
            var b = new WorldBattlePower();
            mission.AddMissionBehavior(b);
            b.OnBehaviorInitialize();
            Log.Info("naval fight: battle power logic added to the world (team AI tactics need it)");
        }
    }
}
