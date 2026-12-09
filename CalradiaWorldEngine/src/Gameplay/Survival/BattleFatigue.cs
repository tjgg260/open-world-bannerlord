using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Survival
{
    /// <summary>
    /// Tired men in battle (WISHLIST_WORLD 7f; battle_settings fatigue_battle, needs fatigue): the party's march fatigue
    /// (<see cref="SurvivalBehavior.Fatigue"/>) takes a share off the strength of the men it puts in the field. A postfix on the
    /// mission's AgentStatCalculateModel.UpdateAgentStats (the runtime type, as the combat and movement mechanics do) scales,
    /// for a man of the player's side whose party is the player's, his run (MaxSpeedMultiplier, CombatMaxSpeedMultiplier) by up
    /// to -15 % and his swing, thrust and ranged readiness by up to -12 % at full fatigue. Stats are worked out when a man is
    /// spawned (and whenever the engine updates them), so it is the men who come onto the field tired who fight tired.
    /// </summary>
    public class BattleFatigue : MissionLogic
    {
        public const float RunShare = 0.15f, BlowShare = 0.12f;
        private static bool _patched;
        public static int Applied { get; private set; }

        private bool _wasFight;

        /// <summary>The player's side is refreshed (the stat model re-run) as a fight begins and as it ends: the value is read at
        /// the stat update, so the tiredness of the march is what the battle opens with, and the stride is full again after it.</summary>
        public override void OnMissionTick(float dt)
        {
            bool fight = Context.OpenWorldCampaignContext.InPlayerFight;
            if (!_patched || fight == _wasFight) return;
            _wasFight = fight;
            try
            {
                Team t = Mission.PlayerTeam;
                if (t != null) foreach (Agent a in t.ActiveAgents.ToList()) if (a.IsActive() && a.IsHuman) a.UpdateAgentProperties();
            }
            catch (Exception) { }
        }

        public override void AfterStart()
        {
            if (!BattleSettings.FatigueBattle || _patched || GameplayHost.Harmony == null) return;
            _patched = true;
            try
            {
                AgentStatCalculateModel stats = MissionGameModels.Current?.AgentStatCalculateModel;
                MethodInfo m = stats?.GetType().GetMethod("UpdateAgentStats", new[] { typeof(Agent), typeof(AgentDrivenProperties) });
                if (m == null) throw new MissingMethodException("UpdateAgentStats");
                GameplayHost.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(BattleFatigue).GetMethod(nameof(StatsPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                GameplayHost.Patched.Add($"{m.DeclaringType?.Name}.UpdateAgentStats (postfix, fatigue_battle)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"fatigue_battle: {e.Message}");
                Log.Info($"fatigue: FAILED to patch the stat model: {e.Message}");
            }
        }

        private static void StatsPostfix(Agent __0, AgentDrivenProperties __1)
        {
            try
            {
                if (!BattleSettings.FatigueBattle || !SurvivalBehavior.Enabled || __0 == null || __1 == null || !__0.IsHuman) return;
                Mission m = Mission.Current;
                if (m == null || __0.Team == null || __0.Team != m.PlayerTeam) return;
                if (!Context.OpenWorldCampaignContext.InPlayerFight) return;   // in battle only: the march leaves a man's stride alone
                if (!(__0.Origin?.BattleCombatant is PartyBase pb) || pb != PartyBase.MainParty) return;   // the player's party's men only
                SurvivalBehavior s = SurvivalBehavior.Instance;
                if (s == null || s.Fatigue < 5f) return;
                float tired = s.Fatigue / 100f;
                float run = 1f - RunShare * tired, blow = 1f - BlowShare * tired;
                Scale(__1, DrivenProperty.MaxSpeedMultiplier, run);
                Scale(__1, DrivenProperty.CombatMaxSpeedMultiplier, run);
                Scale(__1, DrivenProperty.SwingSpeedMultiplier, blow);
                Scale(__1, DrivenProperty.ThrustOrRangedReadySpeedMultiplier, blow);
                Applied++;
            }
            catch (Exception)
            {
                // the native values stand
            }
        }

        private static void Scale(AgentDrivenProperties p, DrivenProperty what, float f) => p.SetStat(what, p.GetStat(what) * f);
    }
}
