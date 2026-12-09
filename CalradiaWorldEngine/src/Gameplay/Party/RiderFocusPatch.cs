using System;
using CalradiaWorldEngine.Gameplay.Interaction;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// A ridden horse in the player's sights gives its rider's prompt (finish list 18, battle_settings party_hail_riders). Native's
    /// focus ray drops a horse with a rider altogether (MissionMainAgentInteractionComponent.FocusTick, 1.5.6: an agent hit counts
    /// only if it is no mount or a riderless one), so the player had to put the crosshair on the man himself, and most of a
    /// caravan's guards and a lord's men are on horseback.
    /// <list type="bullet">
    /// <item>A postfix on FocusTick: when nothing is focused (or only the player's own horse, native's fallback), the same ray is
    /// cast; a ridden horse within <see cref="Reach"/> whose rider one of our handlers takes (Hail, Confront, Call to help)
    /// focuses the rider. Native's own choice always stands when it made one.</item>
    /// <item>Prefixes on ClearFocus and SetCurrentFocusedObject: native's next FocusTick finds the horse again, drops it and
    /// clears the focus (or, the player mounted, falls back on his own horse); while that rider is still in the sights the focus
    /// is kept, so the prompt does not flicker off and on every frame.</item>
    /// </list>
    /// </summary>
    public static class RiderFocusPatch
    {
        /// <summary>Times the rider of a horse in the sights was focused (tests and logs).</summary>
        public static int Taken { get; private set; }

        /// <summary>Metres from the player to a rider who can be met this way (a horse's length past native's reach).</summary>
        private const float Reach = 6f;

        private static Agent _rider;
        internal static readonly bool WorldStateRider = WorldStatics.Register("RiderFocusPatch._rider", () => _rider = null, () => _rider != null ? 1 : 0);

        public static void Apply(Harmony h)
        {
            try
            {
                Type c = typeof(MissionMainAgentInteractionComponent);
                h.Patch(AccessTools.Method(c, nameof(MissionMainAgentInteractionComponent.FocusTick)), postfix: new HarmonyMethod(typeof(RiderFocusPatch), nameof(TickPostfix)));
                h.Patch(AccessTools.Method(c, nameof(MissionMainAgentInteractionComponent.ClearFocus)), prefix: new HarmonyMethod(typeof(RiderFocusPatch), nameof(ClearPrefix)));
                h.Patch(AccessTools.Method(c, nameof(MissionMainAgentInteractionComponent.SetCurrentFocusedObject)), prefix: new HarmonyMethod(typeof(RiderFocusPatch), nameof(SetPrefix)));
                GameplayHost.Patched.Add("MissionMainAgentInteractionComponent.FocusTick (postfix), ClearFocus, SetCurrentFocusedObject (prefixes) (party_hail_riders)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"party_hail_riders: {e.Message}");
                Log.Info($"rider focus: FAILED to patch the focus tick: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The rider of the ridden horse in the player's sights, within reach, whom one of our handlers takes; else null.</summary>
        internal static Agent RiderInSights()
        {
            Mission m = Mission.Current;
            Agent main = m?.MainAgent;
            if (main == null || !main.IsActive() || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Deployment) return null;
            if (!(ScreenManager.TopScreen is MissionScreen ms) || ms.CombatCamera == null) return null;
            Vec3 from = ms.CombatCamera.Position, dir = ms.CombatCamera.Direction;
            Agent hit = m.RayCastForClosestAgent(from, from + dir * 14f, main.Index, 0.3f, out float _);
            Agent rider = hit == null ? null : hit.IsMount ? hit.RiderAgent : hit.MountAgent != null ? hit : null;
            if (rider == null || !rider.IsActive() || rider == main || (rider.Position - main.Position).Length > Reach) return null;
            InteractionHub hub = InteractionHub.Instance;
            return hub != null && hub.HandlerFor(rider, out _) != null ? rider : null;
        }

        private static void TickPostfix(MissionMainAgentInteractionComponent __instance)
        {
            if (!BattleSettings.PartyHailRiders) return;
            try
            {
                Agent main = Mission.Current?.MainAgent;
                IFocusable now = __instance.CurrentFocusedObject;
                if (now != null && now != main?.MountAgent) return;   // (native focused something: its choice stands)
                Agent rider = RiderInSights();
                if (rider == null) return;
                __instance.SetCurrentFocusedObject(rider, null, -1, true);
                if (_rider != rider) Taken++;
                _rider = rider;
            }
            catch (Exception) { }
        }

        /// <summary>A mounted player: native falls back on his own horse (the dismount prompt) every frame nothing else is focused; while
        /// the rider is still in the sights he keeps the focus.</summary>
        private static bool SetPrefix(MissionMainAgentInteractionComponent __instance, IFocusable focusedObject)
        {
            if (_rider == null || __instance.CurrentFocusedObject != _rider) return true;
            Agent main = Mission.Current?.MainAgent;
            if (focusedObject == null || main == null || focusedObject != main.MountAgent) return true;   // (native chose something real)
            try
            {
                if (BattleSettings.PartyHailRiders && RiderInSights() == _rider) return false;
            }
            catch (Exception) { }
            return true;
        }

        private static bool ClearPrefix(MissionMainAgentInteractionComponent __instance)
        {
            if (_rider == null) return true;
            try
            {
                if (BattleSettings.PartyHailRiders && __instance.CurrentFocusedObject == _rider && RiderInSights() == _rider) return false;   // (still in the sights: kept)
            }
            catch (Exception) { }
            _rider = null;
            return true;
        }
    }
}
