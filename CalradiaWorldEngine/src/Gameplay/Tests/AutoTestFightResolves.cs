using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:fightresolves (2026-10-18: 8 enemies stood spread over 73 m and nobody engaged, so the fight never ended).
        /// A bandit fight starts in place; then every enemy is scattered 70-90 m out in a ring, idle (no target, automatic
        /// target selection off, at ease), and the player's formations hold. OpenWorldBattles' KeepFightGoing must bring
        /// them in (engage within 150 m, or the stall rule's close-in) and the fight must end on its own.
        /// </summary>
        private IEnumerable<float> FightResolves()
        {
            MobileParty bandits = BringBandits(10);
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            Agent me = _world.MainAgent;
            if (bandits == null || battles == null || me == null) { Fail($"no bandits ({bandits != null}) or battles ({battles != null}) or player"); yield break; }
            int engaged0 = OpenWorldBattles.KeepEngaged, closed0 = OpenWorldBattles.KeepCloseIns, routs0 = OpenWorldBattles.KeepRouts, stalls0 = OpenWorldBattles.KeepStallEnds;
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"in-place battle with {bandits.Name} started");
            if (!OpenWorldCampaignContext.InPlayerFight) yield break;
            yield return 4f;   // (the enemy comes up)

            // Everyone idle and apart: the enemy in a ring 70-90 m out, the player's formations holding.
            Team team = _world.PlayerTeam;
            if (team.FormationsIncludingEmpty.Any(f => f.CountOfUnits > 0))
            {
                team.PlayerOrderController.SelectAllFormations();
                team.PlayerOrderController.SetOrder(OrderType.StandYourGround);
            }
            var enemies = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Team == battles.EnemyTeam).ToList();
            int k = 0;
            foreach (Agent a in enemies)
            {
                float angle = k++ * MathF.TwoPI / System.Math.Max(1, enemies.Count);
                Vec2 at = me.Position.AsVec2 + new Vec2(MathF.Cos(angle), MathF.Sin(angle)) * (70f + 20f * (k % 2));
                a.TeleportToPosition(Ground(at));
                a.SetAutomaticTargetSelection(false);
                a.SetTargetAgent(null);
                a.SetWatchState(Agent.WatchState.Patrolling);
            }
            Record($"  {enemies.Count} enemies scattered 70-90 m out and idle; the player's formations hold");
            float t = 0f;
            for (; t < 200f && OpenWorldCampaignContext.InPlayerFight; t += 1f) yield return 1f;
            Record($"  KeepFightGoing: {OpenWorldBattles.KeepEngaged - engaged0} engaged, {OpenWorldBattles.KeepCloseIns - closed0} stall close-ins, " +
                   $"{OpenWorldBattles.KeepRouts - routs0} routs, {OpenWorldBattles.KeepStallEnds - stalls0} stall ends; outcome: {battles.LastOutcome}");
            Check(OpenWorldBattles.KeepEngaged > engaged0 || OpenWorldBattles.KeepCloseIns > closed0, "idle enemies were brought into the fight");
            Check(!OpenWorldCampaignContext.InPlayerFight, $"the fight ended on its own ({t:F0} s after the scatter)");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            if (seen.Count > 0) Record($"  aftermath: {string.Join("; ", seen)}");
            if (_world.MainAgent != null && _world.MainAgent.IsActive())
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }
            Check(WorldRunning(), "world running");
        }
    }
}
