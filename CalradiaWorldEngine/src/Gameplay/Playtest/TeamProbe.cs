using System;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Playtest
{
    /// <summary>
    /// Test evidence for the stalled fight after an army breaks (fieldmorale run 20261105_170831): broken Forest Bandits still
    /// in the battle's lists stood with no team, so nobody struck them. Logs who takes a battle's man off his team (first
    /// eight, with the stack). Unattended tests only; costs one dictionary lookup per SetTeam(null).
    /// </summary>
    internal static class TeamProbe
    {
        private static int _logged;

        public static void Apply(Harmony h)
        {
            if (!AutoTest.Enabled) return;
            try
            {
                h.Patch(AccessTools.Method(typeof(Agent), nameof(Agent.SetTeam)), prefix: new HarmonyMethod(typeof(TeamProbe), nameof(SetTeamPrefix)));
                Log.Info("team probe: on (a battle's man taken off his team is logged)");
            }
            catch (Exception e) { Log.Info($"team probe: patch failed: {e.Message}"); }
        }

        private static void SetTeamPrefix(Agent __instance, Team team)
        {
            try
            {
                if (team != null || _logged >= 8 || __instance == null || !__instance.IsHuman) return;
                OpenWorldBattles battles = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
                if (battles == null || !battles.IsFighter(__instance)) return;
                _logged++;
                Log.Info($"team probe: battle man #{__instance.Index} {__instance.Character?.StringId} taken off team {__instance.Team?.Side} " +
                         $"(running {__instance.IsRunningAway}, morale {__instance.GetMorale():F0}) by\n{Environment.StackTrace}");
            }
            catch (Exception) { }
        }
    }
}
