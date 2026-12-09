using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// The siege's IBattlePowerCalculationLogic: native's BattlePowerCalculationLogic sums the troops of the mission's
    /// IMissionAgentSpawnLogic, which the open world does not have, and the siege tactics (TacticBreachWalls,
    /// TacticDefendCastle) read team power ratios from it. Here each side's power is the sum of the troops the
    /// assault puts on the field (native also counts every troop of the side, reinforcements included).
    /// </summary>
    public class SiegePower : MissionLogic, IBattlePowerCalculationLogic
    {
        private readonly Dictionary<Team, float> _power = new Dictionary<Team, float>();

        public void Add(Team team, BasicCharacterObject troop)
        {
            _power.TryGetValue(team, out float p);
            _power[team] = p + troop.GetPower();
        }

        public float GetTotalTeamPower(Team team) => _power.TryGetValue(team, out float p) ? p : 0f;

        /// <summary>A new assault: the sums start again. (The logic stays in the mission between assaults: a team's
        /// query system that outlives the siege AI may still ask.)</summary>
        public void Reset() => _power.Clear();
    }
}
