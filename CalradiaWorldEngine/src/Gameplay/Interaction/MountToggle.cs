using System;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Interaction
{
    /// <summary>
    /// Getting the player off (or on) a horse from our code, the way the use key does it. The native controller
    /// (MissionMainAgentController.ControlTick) clears the player's event flags at the start of every frame and the use
    /// key's call (MissionMainAgentInteractionComponent.FocusStateCheckTick -> Agent.Mount) sets them right after, so the
    /// engine reads them in that frame's agent tick. A Dismount flag set from a mission tick is wiped before the engine
    /// sees it. Requests made here run once, inside that frame (a postfix on FocusStateCheckTick).
    /// <para>Never fade the horse out from under the player instead: the player stays "mounted" on a deleted horse
    /// (HasMount, no animation state), and the next conversation or object use reads the mount's action unchecked
    /// (Native+0x6E217E) and crashes (naval session, 2026-10-19).</para>
    /// </summary>
    public static class MountToggle
    {
        private static Harmony _h;
        private static Action _next;

        /// <summary>Whether a request still waits for the controller's frame.</summary>
        public static bool Pending => _next != null;

        public static void Install()
        {
            if (_h != null) return;
            _h = new Harmony("calradiaworldengine.mounttoggle");
            try
            {
                _h.Patch(AccessTools.Method(typeof(MissionMainAgentInteractionComponent), nameof(MissionMainAgentInteractionComponent.FocusStateCheckTick)),
                         postfix: new HarmonyMethod(typeof(MountToggle), nameof(Postfix)));
            }
            catch (Exception e) { Log.Info($"mount toggle: patch failed: {e.Message}"); }
        }

        /// <summary>Runs an action once inside the controller's frame (tests; anything that must act as the use key).</summary>
        public static void AtUseKey(Action a)
        {
            Install();
            _next = a;
        }

        /// <summary>The player off their horse, as the use key on it would (a toggle while an action plays is ignored by
        /// the engine: ask again once the player is settled).</summary>
        public static void RequestDismount()
        {
            Agent me = Agent.Main;
            if (me == null || !me.HasMount || Pending) return;
            if (me.Controller != AgentControllerType.Player) me.Controller = AgentControllerType.Player;   // (the controller's frame runs for the player only)
            AtUseKey(() =>
            {
                Agent m = Agent.Main;
                if (m?.MountAgent != null && m.GetCurrentAction(0).GetName() == "act_none") m.Mount(m.MountAgent);
            });
        }

        private static void Postfix()
        {
            Action a = _next;
            if (a == null) return;
            _next = null;
            try { a(); }
            catch (Exception e) { Log.Info($"mount toggle: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
