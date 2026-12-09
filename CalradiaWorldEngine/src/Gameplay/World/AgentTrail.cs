using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// crash_trail's agent lines (HOTFIX row 45, a diagnostic: no behaviour changes). Row 45 is an access violation at
    /// Native+0x32978B on an engine worker, in the parallel agent tick (0x5CDF13 -> 0x5E04F0 -> 0x5F6E40 -> 0x329780), on an
    /// agent still in the mission's native agent array but in no Mission.AllAgents: its team slot's sub-object is gone
    /// (rcx = [[agent+0xAB8] + [agent+0x55C] x 0xC60 + 0x35D0] + 0x8B8 = 0). The crash report names the agent's native pointer;
    /// these lines name, by the same pointer, what our code and native did to agents before it: each spawn (character, team,
    /// mount), each Agent.FadeOut (its arguments, rider and mount), each managed removal and deletion, each SetTeam.
    /// Patched only with crash_trail on (read once, at the first open world's start).
    /// </summary>
    internal static class AgentTrail
    {
        private static FieldInfo _ptr;
        public static int Patched { get; private set; }

        internal static string P(Agent a)
        {
            if (a == null) return "-";
            try { return "0x" + ((ulong)(UIntPtr)_ptr.GetValue(a)).ToString("X"); }
            catch { return "?"; }
        }

        private static string Who(Agent a)
        {
            if (a == null) return "-";
            return $"{P(a)} {(a.IsMount ? "mount" : a.Character?.StringId ?? "?")} team {a.Team?.TeamIndex.ToString() ?? "-"}";
        }

        public static void Apply(Harmony h)
        {
            if (h == null || _ptr != null) return;
            foreach (FieldInfo f in typeof(Agent).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                if (f.FieldType == typeof(UIntPtr)) { _ptr = f; break; }
            if (_ptr == null) { Log.Info("crash trail: Agent's native pointer field not found: no agent lines"); return; }
            Try(h, AccessTools.Method(typeof(Agent), nameof(Agent.FadeOut), new[] { typeof(bool), typeof(bool) }), nameof(FadeOutPrefix));
            Try(h, AccessTools.Method(typeof(Agent), nameof(Agent.SetTeam), new[] { typeof(Team), typeof(bool) }), nameof(SetTeamPrefix));
            Try(h, AccessTools.Method(typeof(Mission), "OnAgentRemoved"), nameof(RemovedPrefix));
            Try(h, AccessTools.Method(typeof(Mission), "OnAgentDeleted"), nameof(DeletedPrefix));
            Log.Info($"crash trail: {Patched} agent hooks (spawn pointer, FadeOut, SetTeam, removed, deleted)");
        }

        private static void Try(Harmony h, MethodBase target, string prefix)
        {
            if (target == null) { Log.Info($"crash trail: agent hook {prefix}: target not found"); return; }
            try
            {
                h.Patch(target, prefix: new HarmonyMethod(typeof(AgentTrail), prefix));
                Patched++;
            }
            catch (Exception e) { Log.Info($"crash trail: agent hook {prefix} failed: {e.Message}"); }
        }

        internal static void Spawned(Agent a)
        {
            if (_ptr == null || a == null) return;
            CrashTrail.Step($"agent+ {Who(a)} mount {P(a.MountAgent)}");
        }

        private static void FadeOutPrefix(Agent __instance, bool hideInstantly, bool hideMount)
        {
            CrashTrail.Step($"fade {Who(__instance)} instant {hideInstantly} mount {hideMount}: rider {P(__instance.RiderAgent)} mount {P(__instance.MountAgent)} " +
                            $"active {__instance.IsActive()} thread {System.Threading.Thread.CurrentThread.ManagedThreadId}");
        }

        private static void SetTeamPrefix(Agent __instance, Team team) =>
            CrashTrail.Step($"setteam {Who(__instance)} -> {team?.TeamIndex.ToString() ?? "-"}");

        private static void RemovedPrefix(Agent __0) =>
            CrashTrail.Step($"removed {Who(__0)} rider {P(__0?.RiderAgent)} mount {P(__0?.MountAgent)} thread {System.Threading.Thread.CurrentThread.ManagedThreadId}");

        private static void DeletedPrefix(Agent __0) =>
            CrashTrail.Step($"deleted {P(__0)} thread {System.Threading.Thread.CurrentThread.ManagedThreadId}");
    }
}
