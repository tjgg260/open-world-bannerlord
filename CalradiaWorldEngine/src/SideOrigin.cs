using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// BasicBattleAgentOrigin that belongs to the player's battle side (the main agent's combatant). A plain
    /// BasicBattleAgentOrigin has no combatant, and a custom battle's scoreboard (BattleObserverMissionLogic ->
    /// CustomBattleScoreboardVM) throws on such an agent inside Mission.SpawnAgent -- the spawn was cut short, and once
    /// one was on the board every later spawn threw too (townsfolk, the agent tests). Missions without a scoreboard
    /// (the campaign open world) never ask.
    /// </summary>
    public class SideOrigin : BasicBattleAgentOrigin, IAgentOriginBase
    {
        private readonly IBattleCombatant _combatant;

        public SideOrigin(BasicCharacterObject troop) : base(troop)
        {
            _combatant = Mission.Current?.MainAgent?.Origin?.BattleCombatant;
            if (_combatant == null && Mission.Current?.PlayerTeam != null)
            {
                foreach (Agent a in Mission.Current.PlayerTeam.ActiveAgents)
                {
                    if ((_combatant = a.Origin?.BattleCombatant) != null) break;
                }
            }
        }

        IBattleCombatant IAgentOriginBase.BattleCombatant => _combatant;
    }
}
