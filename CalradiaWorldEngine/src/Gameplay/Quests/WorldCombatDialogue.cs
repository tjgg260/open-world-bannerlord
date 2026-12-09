using SandBox.Missions.MissionLogics;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// Rival Gang Moving In's talk before its fight: the quest's answers look the native controller up
    /// (GetMissionBehavior&lt;CombatMissionWithDialogueController&gt;()?.StartFight(changedSide)). This stand-in is that
    /// type and does nothing itself -- the fight is OpenWorldBattles' (QuestScenes.StartFightPrefix sends StartFight to
    /// <see cref="OpenWorldBattles.ReleaseHeld"/>). Added to the world for the length of the quest's fight only.
    /// </summary>
    internal sealed class WorldCombatDialogue : CombatMissionWithDialogueController
    {
        public readonly OpenWorldBattles Battles;

        public WorldCombatDialogue(OpenWorldBattles battles, BasicCharacterObject talker) : base(null, talker)
        {
            Battles = battles;
        }

        public override void OnCreated() { }               // (native marks the whole mission as needing civilian equipment)
        public override void OnBehaviorInitialize() { }
        public override void AfterStart() { }
        public override void OnMissionTick(float dt) { }   // (native spawns from its suppliers, here null)

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData) { }
    }
}
