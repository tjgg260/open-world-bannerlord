using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// What a native siege mission's campaign behaviours report back, for the fights held in place (the walls assault,
    /// the lord's hall): BattleAgentLogic's falls and hits through the men's origins, CampaignMissionComponent's and
    /// CampaignSiegeStateHandler's result, and the encounter menu that applies it (as OpenWorldBattles hands back a
    /// field battle).
    /// </summary>
    internal static class SiegeAftermath
    {
        public sealed class Tally
        {
            public int Killed, Wounded, Routed;
        }

        /// <summary>BattleAgentLogic.OnAgentRemoved: killed, wounded (unconscious) or routed, through the man's origin
        /// (the MapEvent's rosters change at once; loot, prisoners and XP come from them). A fallen hero is left with 1 hp.</summary>
        public static void ReportRemoved(Agent affected, AgentState state, Tally tally)
        {
            try
            {
                var troop = affected.Character as CharacterObject;
                bool hero = troop != null && troop.IsHero && troop.HeroObject != null;
                switch (state)
                {
                    case AgentState.Routed:
                        tally.Routed++;
                        affected.Origin?.SetRouted(false);
                        break;
                    case AgentState.Killed:
                        tally.Killed++;
                        if (hero) troop.HeroObject.HitPoints = 1;
                        affected.Origin?.SetKilled();
                        break;
                    case AgentState.Unconscious:
                        tally.Wounded++;
                        if (hero) troop.HeroObject.HitPoints = 1;
                        affected.Origin?.SetWounded();
                        break;
                }
            }
            catch (Exception e)
            {
                Log.Info($"siege: reporting {affected.Name}'s fall failed: {e.Message}");
            }
        }

        /// <summary>BattleAgentLogic.OnAgentHit: every hit scores for the hitter's troop (upgrade XP). A hero's skill XP is
        /// Combat/HeroCombatXp's, from the mission's OnScoreHit.</summary>
        public static void ScoreHit(Agent affected, Agent affector, MissionWeapon weapon, Blow blow)
        {
            if (affector == null || affected.Character == null || affector.Character == null || affected.State != AgentState.Active) return;
            if (!(affector.Origin is PartyGroupAgentOrigin)) return;
            try
            {
                bool fatal = affected.Health - blow.InflictedDamage < 1f;
                bool teamKill = affected.Team != null && affector.Team != null && affected.Team.Side == affector.Team.Side;
                affector.Origin.OnScoreHit(affected.Character, affector.Formation?.Captain?.Character, blow.InflictedDamage, fatal, teamKill, weapon.CurrentUsageItem);
            }
            catch (Exception e)
            {
                Log.Info($"siege: scoring a hit failed: {e.Message}");
            }
        }

        /// <summary>CampaignMissionComponent.OnMissionResultReady (+ OnEndMission's engine states when there were
        /// engines) and CampaignSiegeStateHandler.OnEndMission: the player's victory, or the defenders' pull-back, the
        /// battle result for the encounter, and the siege moving on when the player's side took the walls / the hall.</summary>
        public static void HandResult(MapEvent ev, BattleSideEnum playerSide, BattleState state, bool enemyRetreated, MissionSiegeEnginesLogic engines)
        {
            bool playerWon = state == BattleState.AttackerVictory && playerSide == BattleSideEnum.Attacker ||
                             state == BattleState.DefenderVictory && playerSide == BattleSideEnum.Defender;
            if (playerWon) PlayerEncounter.SetPlayerVictorious();
            else if (state == BattleState.DefenderPullBack) PlayerEncounter.SetPlayerSiegeContinueWithDefenderPullBack();
            PlayerEncounter.CampaignBattleResult = CampaignBattleResult.GetResult(state, enemyRetreated);
            if (engines != null)
            {
                try
                {
                    engines.GetMissionSiegeWeapons(out IEnumerable<IMissionSiegeWeapon> defenderWeapons, out IEnumerable<IMissionSiegeWeapon> attackerWeapons);
                    ev.GetLeaderParty(BattleSideEnum.Defender)?.SiegeEvent?.SetSiegeEngineStatesAfterSiegeMission(attackerWeapons, defenderWeapons);
                }
                catch (Exception e)
                {
                    Log.Info($"siege: engine states after the assault failed: {e.Message}");
                }
            }
            if (ev.IsSiegeAssault && ev.PlayerSide == BattleSideEnum.Attacker && state != BattleState.DefenderVictory)
            {
                ev.MapEventSettlement?.SetNextSiegeState();
            }
            Log.Info($"siege: result {state}{(enemyRetreated ? " (enemy retreated)" : "")} to the encounter; siege state now {ev.MapEventSettlement?.CurrentSiegeState}");
        }

        /// <summary>As OpenWorldBattles hands a battle back: the encounter steps out of Begin if the fight started there,
        /// and the encounter menu runs PlayerEncounter.Update (loot, prisoners, the town taken, captivity...).</summary>
        public static void ShowEncounter(bool resultHanded)
        {
            try
            {
                if (PlayerEncounter.Current == null) return;
                Gameplay.Battle.BattleSummary.Begin("siege assault");   // battle_summary_in_world: the result applied unseen
                if (resultHanded && PlayerEncounter.Current.EncounterState == PlayerEncounterState.Begin) PlayerEncounter.Update();
                var menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == "encounter") menu.Refresh();
                else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu("encounter");
                Log.Info($"siege: encounter menu -- {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {(PlayerEncounter.Current != null ? PlayerEncounter.Current.EncounterState.ToString() : "closed")}");
            }
            catch (Exception e)
            {
                Log.Info($"siege: showing the encounter failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        /// <summary>Heroes still standing keep the health they ended with (a native mission hands it back).</summary>
        public static void KeepHeroHealth(IEnumerable<Agent> agents, Agent player, bool playerDown)
        {
            foreach (Agent a in agents)
            {
                if (a.IsActive() && a.Character is CharacterObject c && c.IsHero && c.HeroObject != null) c.HeroObject.HitPoints = Math.Max(1, (int)a.Health);
            }
            if (player != null && player.IsActive() && !playerDown) Hero.MainHero.HitPoints = Math.Max(1, (int)player.Health);
        }

        private static int _agentCap;

        /// <summary>The engine's agent cap (MBAPI.IMBAgent.GetMaximumNumberOfAgents: 2040, or NativePatcher's agent_cap).</summary>
        public static int AgentCap
        {
            get
            {
                if (_agentCap > 0) return _agentCap;
                try
                {
                    var bf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    Type api = typeof(Mission).Assembly.GetType("TaleWorlds.MountAndBlade.MBAPI");
                    object agentApi = api?.GetField("IMBAgent", bf)?.GetValue(null) ?? api?.GetProperty("IMBAgent", bf)?.GetValue(null);
                    _agentCap = agentApi == null ? 2040 : (int)agentApi.GetType().GetMethod("GetMaximumNumberOfAgents").Invoke(agentApi, null);
                }
                catch (Exception)
                {
                    _agentCap = 2040;
                }
                return _agentCap;
            }
        }

        public static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
