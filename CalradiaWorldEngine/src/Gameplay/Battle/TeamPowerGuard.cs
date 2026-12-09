using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// D165 (switch battle_power_side_guard, owner: battle lane). Native's BattlePowerCalculationLogic.GetTotalTeamPower reads
    /// <c>_sidePowerData[(int)team.Side][team]</c>. That throws IndexOutOfRangeException for a team on side None (-1), such as
    /// the side-None teams we and other mods add (CombatTier2's yield team, CiviliansTeam, ArenaPocket; AIInfluence references
    /// it too). It throws KeyNotFoundException for a team added after the powers were counted. The formation AI asks for it
    /// (BehaviorCharge.CalculateAIWeight -> TeamQuerySystem). In a custom battle our FieldTeamAI finalizer rethrows, and the
    /// game went down (run 20261202_170227, CustomSpawns + CalradiaAtWar + AIInfluence).
    /// The guard answers such a team with its own power (its active agents' characters' GetPower, as WorldBattlePower does)
    /// and leaves every other call to native unchanged.
    /// </summary>
    internal static class TeamPowerGuard
    {
        private static readonly AccessTools.FieldRef<BattlePowerCalculationLogic, Dictionary<Team, float>[]> SidePower =
            AccessTools.FieldRefAccess<BattlePowerCalculationLogic, Dictionary<Team, float>[]>("_sidePowerData");
        private static int _guarded;

        /// <summary>GameplayHost.ApplyPatches. Off in a player's game, nothing is patched; in a test run the patches go in and read
        /// the switch on each call, so a set: word turns the guard on or off (SettingsLoadTime: TestPrepared).</summary>
        public static void Apply(Harmony h)
        {
            if (h == null || (!BattleSettings.BattlePowerSideGuard && !AutoTest.Enabled)) return;
            h.Patch(AccessTools.Method(typeof(BattlePowerCalculationLogic), nameof(BattlePowerCalculationLogic.GetTotalTeamPower)),
                    prefix: new HarmonyMethod(typeof(TeamPowerGuard), nameof(Prefix)));
            h.Patch(AccessTools.Method(typeof(BattlePowerCalculationLogic), "CalculateTeamPowers"),
                    prefix: new HarmonyMethod(typeof(TeamPowerGuard), nameof(CountPrefix)));
        }

        private static readonly System.Action<BattlePowerCalculationLogic, bool> SetCounted =
            AccessTools.MethodDelegate<System.Action<BattlePowerCalculationLogic, bool>>(
                AccessTools.PropertySetter(typeof(BattlePowerCalculationLogic), nameof(BattlePowerCalculationLogic.IsTeamPowersCalculated)));

        /// <summary>Native's count adds every team to <c>_sidePowerData[(int)team.Side]</c>, so one team on side None makes it throw
        /// for every team. With such a team: native's own sum, with the no-side teams left out (the guard above answers them).</summary>
        private static bool CountPrefix(BattlePowerCalculationLogic __instance)
        {
            if (!BattleSettings.BattlePowerSideGuard) return true;
            Mission m = __instance.Mission;
            if (m == null) return true;
            bool odd = false;
            foreach (Team t in m.Teams) if ((int)t.Side < 0 || (int)t.Side > 1) { odd = true; break; }
            if (!odd) return true;
            Dictionary<Team, float>[] data = SidePower(__instance);
            foreach (Team t in m.Teams)
            {
                int s = (int)t.Side;
                if (s >= 0 && s <= 1 && !data[s].ContainsKey(t)) data[s].Add(t, 0f);
            }
            IMissionAgentSpawnLogic spawn = m.GetMissionBehavior<IMissionAgentSpawnLogic>();
            for (int i = 0; i < 2 && spawn != null; i++)
            {
                var side = (BattleSideEnum)i;
                bool playerSide = m.PlayerTeam != null && m.PlayerTeam.Side == side;
                foreach (IAgentOriginBase o in spawn.GetAllTroopsForSide(side))
                {
                    Team t = Mission.GetAgentTeam(o, playerSide);
                    if (t != null && o.Troop != null && data[i].TryGetValue(t, out float v)) data[i][t] = v + o.Troop.GetPower();
                }
            }
            foreach (Team t in m.Teams) t.QuerySystem.Expire();
            SetCounted(__instance, true);
            Log.Info("battle power guard: native's count made with the teams on no side left out (D165)");
            return false;
        }

        private static bool Prefix(BattlePowerCalculationLogic __instance, Team team, ref float __result)
        {
            if (!BattleSettings.BattlePowerSideGuard) return true;
            if (team == null) { __result = 0f; return false; }
            int side = (int)team.Side;
            bool known = side >= 0 && side <= 1;
            if (known && __instance.IsTeamPowersCalculated)
            {
                Dictionary<Team, float>[] data = SidePower(__instance);
                known = data != null && side < data.Length && data[side] != null && data[side].ContainsKey(team);
            }
            if (known) return true;   // native's own answer (not yet counted: native counts and then knows it)
            __result = OwnPower(team);
            if (_guarded++ < 4)
                Log.Info($"battle power guard: team {team.TeamIndex} on side {team.Side} not in native's count; its own power {__result:F0} (D165)");
            return false;
        }

        private static float OwnPower(Team team)
        {
            float sum = 0f;
            var agents = team.ActiveAgents;
            for (int i = 0; i < agents.Count; i++)
            {
                BasicCharacterObject c = agents[i].Character;
                if (c != null) sum += c.GetPower();
            }
            return sum;
        }
    }
}
