using System;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Playtest
{
    /// <summary>
    /// Playtest evidence for "the Mount prompt shows but pressing it does nothing" (playtest 2, inside Epicrotea): every
    /// time the player's use key reaches Agent.Mount (native: Mission.OnAgentInteraction on a focused horse), the native
    /// mount conditions are logged, and a second later whether the player is on the horse. Costs nothing otherwise.
    /// </summary>
    internal static class MountProbe
    {
        private static Agent _rider, _horse;
        internal static readonly bool WorldStateRider = WorldStatics.Register("MountProbe._rider", () => _rider = null, () => _rider != null ? 1 : 0);
        internal static readonly bool WorldStateHorse = WorldStatics.Register("MountProbe._horse", () => _horse = null, () => _horse != null ? 1 : 0);
        private static float _checkAt = -1f;

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(Agent), nameof(Agent.Mount)), prefix: new HarmonyMethod(typeof(MountProbe), nameof(MountPrefix)));
                Log.Info("mount probe: on (Agent.Mount logged for the player)");
            }
            catch (Exception e) { Log.Info($"mount probe: patch failed: {e.Message}"); }
        }

        private static void MountPrefix(Agent __instance, Agent mountAgent)
        {
            try
            {
                if (__instance == null || mountAgent == null || __instance != Agent.Main) return;
                bool rearing = mountAgent.GetCurrentActionType(0) == Agent.ActionCodeType.Rear;
                string action0 = __instance.GetCurrentAction(0).GetName();
                Log.Info($"mount probe: the player asks to {(__instance.MountAgent == mountAgent ? "dismount" : "mount")} {mountAgent.Name} -- " +
                         $"riding {__instance.Character?.GetSkillValue(DefaultSkills.Riding)} vs difficulty {mountAgent.GetAgentDrivenPropertyValue(DrivenProperty.MountDifficulty):F0}, " +
                         $"CanRide {(__instance.GetAgentFlags() & AgentFlag.CanRide) != 0}, skill check {__instance.CheckSkillForMounting(mountAgent)}, action0 {action0} (must be act_none), " +
                         $"horse rearing {rearing}, horse rider {mountAgent.RiderAgent?.Name.ToString() ?? "none"}, player mount {__instance.MountAgent?.Name.ToString() ?? "none"}, " +
                         $"distance {(mountAgent.Position - __instance.Position).Length:F1} m, mission mode {Mission.Current?.Mode}, " +
                         $"in {TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement?.Name.ToString() ?? "the open"}");
                _rider = __instance;
                _horse = mountAgent;
                _checkAt = (Mission.Current?.CurrentTime ?? 0f) + 1.5f;
            }
            catch (Exception) { }
        }

        /// <summary>PlaytestSnap's tick: the outcome, 1.5 s later.</summary>
        internal static void Tick()
        {
            if (_checkAt < 0f || Mission.Current == null || Mission.Current.CurrentTime < _checkAt) return;
            _checkAt = -1f;
            try
            {
                Log.Info($"mount probe: 1.5 s later the player is {(_rider != null && _rider.IsActive() && _rider.MountAgent == _horse ? "ON" : "NOT on")} {_horse?.Name}; " +
                         $"action0 {_rider?.GetCurrentAction(0).GetName()}, flags {_rider?.EventControlFlags}");
            }
            catch (Exception) { }
            _rider = _horse = null;
        }
    }
}
