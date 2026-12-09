using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// play:controls' remount, done as the keys do it and traced (playtest 3, 2026-10-18: the player could never get back
    /// on their horse). An action queued here runs inside the native controller's own frame -- right after
    /// MissionMainAgentInteractionComponent.FocusStateCheckTick, where the use key on a focused horse calls
    /// Mission.OnAgentInteraction -> Agent.Mount -- and for the frames after it every change of the player's Mount /
    /// Dismount event flags is logged with the frame and its C# caller, as is what the flags hold just before the
    /// engine's agent tick (Mission.TickAgentsAndTeamsImp).
    /// </summary>
    internal static class MountTrace
    {
        private static Harmony _h;
        private static Action _atFocusCheck, _beforeAgentTick;
        private static int _frame, _traceUntil = -1;
        private static Agent.EventControlFlag _last;
        public static readonly List<string> Lines = new List<string>();

        public static int Frame => _frame;

        public static void Install()
        {
            if (_h != null) return;
            _h = new Harmony("calradiaworldengine.mounttrace");
            try
            {
                _h.Patch(AccessTools.Method(typeof(MissionMainAgentInteractionComponent), nameof(MissionMainAgentInteractionComponent.FocusStateCheckTick)),
                         postfix: new HarmonyMethod(typeof(MountTrace), nameof(FocusCheckPostfix)));
                _h.Patch(AccessTools.PropertySetter(typeof(Agent), nameof(Agent.EventControlFlags)),
                         prefix: new HarmonyMethod(typeof(MountTrace), nameof(FlagsSetPrefix)));
                _h.Patch(AccessTools.Method(typeof(Mission), nameof(Mission.TickAgentsAndTeamsImp)),
                         prefix: new HarmonyMethod(typeof(MountTrace), nameof(AgentTickPrefix)));
                _h.Patch(AccessTools.Method(typeof(Mission), "OnPreTick"),
                         prefix: new HarmonyMethod(typeof(MountTrace), nameof(PreTickPrefix)),
                         postfix: new HarmonyMethod(typeof(MountTrace), nameof(PreTickPostfix)));
                Note("installed");
            }
            catch (Exception e) { Note($"install failed: {e.GetType().Name}: {e.Message}"); }
        }

        public static void Uninstall()
        {
            try { _h?.UnpatchAll("calradiaworldengine.mounttrace"); } catch (Exception) { }
            _h = null;
            _atFocusCheck = _beforeAgentTick = null;
            _traceUntil = -1;
        }

        /// <summary>Runs once inside the native controller's frame, where the use key's interaction runs.</summary>
        public static void AtFocusCheck(Action a) { _atFocusCheck = a; }

        /// <summary>Runs once just before the engine's agent tick.</summary>
        public static void BeforeAgentTick(Action a) { _beforeAgentTick = a; }

        public static void Trace(int frames) { _traceUntil = _frame + frames; }

        /// <summary>Whether a queued action still waits for the controller's frame.</summary>
        public static bool Pending => _atFocusCheck != null || Interaction.MountToggle.Pending;

        /// <summary>Asks for the real dismount once (tests driven per frame): the Mount toggle on the player's own horse,
        /// inside the controller's frame as the use key's own call. A test must never fade the horse out from under the
        /// player instead: the player stays "mounted" on a deleted horse (HasMount, no animation state), and the next
        /// conversation or object use reads the mount's action unchecked (Native+0x6E217E) and crashes (2026-10-19).</summary>
        public static void RequestDismount()
        {
            Install();
            Interaction.MountToggle.RequestDismount();
        }

        /// <summary>Off the horse the real way (coroutine tests): settled in the saddle first (a toggle during the mount
        /// animation is ignored), the toggle asked up to three times, then settled on foot. <see cref="LastDismountOk"/>
        /// says whether it worked; nothing is faded.</summary>
        public static IEnumerable<float> Dismount(Agent me, Action<string> record = null)
        {
            LastDismountOk = me != null && !me.HasMount;
            if (me == null || !me.HasMount) yield break;
            for (int attempt = 0; attempt < 3 && me.HasMount; attempt++)
            {
                for (int i = 0; i < 20 && (me.GetCurrentAction(0).GetName() != "act_none" || me.MountAgent?.Velocity.Length > 0.5f); i++) yield return 0.25f;
                RequestDismount();
                for (int i = 0; i < 16 && me.HasMount; i++) yield return 0.25f;
            }
            for (int i = 0; i < 20 && me.GetCurrentAction(0).GetName() != "act_none"; i++) yield return 0.25f;   // (the dismount animation done)
            LastDismountOk = !me.HasMount;
            record?.Invoke(LastDismountOk ? "  (off the horse the real way)" : "  (the dismount toggle did not take after 3 tries -- still mounted)");
        }

        public static bool LastDismountOk { get; private set; }

        private static void Note(string s)
        {
            string line = $"mount trace f{_frame}: {s}";
            Lines.Add(line);
            Log.Info(line);
        }

        private static string Caller()
        {
            try
            {
                var st = new StackTrace(2, false);
                return string.Join(" < ", st.GetFrames()?.Take(5).Select(f => $"{f.GetMethod()?.DeclaringType?.Name}.{f.GetMethod()?.Name}") ?? Enumerable.Empty<string>());
            }
            catch (Exception) { return "?"; }
        }

        private static void PreTickPrefix()
        {
            _frame++;
            if (_frame <= _traceUntil && Agent.Main != null) Note($"pre-tick start: flags {Agent.Main.EventControlFlags}");
        }

        private static void PreTickPostfix()
        {
            if (_frame <= _traceUntil && Agent.Main != null) Note($"pre-tick end: flags {Agent.Main.EventControlFlags}");
        }

        private static void FocusCheckPostfix()
        {
            Action a = _atFocusCheck;
            if (a == null) return;
            _atFocusCheck = null;
            try { a(); Note($"action at the focus check done: flags {Agent.Main?.EventControlFlags}"); }
            catch (Exception e) { Note($"action at the focus check threw {e.GetType().Name}: {e.Message}"); }
        }

        private static void AgentTickPrefix()
        {
            Action a = _beforeAgentTick;
            if (a != null)
            {
                _beforeAgentTick = null;
                try { a(); Note($"action before the agent tick done: flags {Agent.Main?.EventControlFlags}"); }
                catch (Exception e) { Note($"action before the agent tick threw {e.GetType().Name}: {e.Message}"); }
            }
            if (_frame <= _traceUntil && Agent.Main != null)
                Note($"before the agent tick: flags {Agent.Main.EventControlFlags}, mount {Agent.Main.MountAgent?.Name.ToString() ?? "none"}, action0 {Agent.Main.GetCurrentAction(0).GetName()}");
        }

        private static void FlagsSetPrefix(Agent __instance, Agent.EventControlFlag value)
        {
            if (_frame > _traceUntil || __instance == null || __instance != Agent.Main) return;
            const Agent.EventControlFlag mask = Agent.EventControlFlag.Mount | Agent.EventControlFlag.Dismount;
            Agent.EventControlFlag before;
            try { before = __instance.EventControlFlags; } catch (Exception) { before = _last; }
            if ((before & mask) != (value & mask)) Note($"flags {before} -> {value} by {Caller()}");
            _last = value;
        }
    }
}
