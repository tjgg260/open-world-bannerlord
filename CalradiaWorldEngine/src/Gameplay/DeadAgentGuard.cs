using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// Our code never re-arms an agent the mission has let go (battle_settings dead_agent_guard). The crash in native's
    /// parallel AI movement update with the agent's mission pointer null (2026-10-25 20:04, the marshal battle; once before
    /// without it) is an agent detached from the mission whose AI was ticked: something gave it AI work back. Between a
    /// removal and its replay (WorkerMarshal: a frame) our ticks and replayed handlers still hold removed agents in their
    /// collections. So the native mutators that hand an agent AI, movement, team, controller, formation or equipment
    /// (<see cref="Mutators"/>) refuse, from our code on the main thread, an agent that is no longer active (removed,
    /// killed, deleted): skipped, logged once per method and caller. Native's own calls (its removal and deletion steps
    /// call some on the dying agent) and calls on worker threads pass untouched; an active agent costs one state compare.
    /// </summary>
    public static class DeadAgentGuard
    {
        private static readonly string[] Mutators =
        {
            "SetScriptedPosition", "SetScriptedPositionAndDirection", "SetScriptedTargetEntity", "SetScriptedFlags", "SetScriptedCombatFlags",
            "DisableScriptedMovement", "DisableScriptedCombatMovement", "ClearTargetFrame", "SetTargetPosition", "SetTargetPositionAndDirection",
            "SetTargetPositionSynched", "SetTargetPositionAndDirectionSynched", "SetMovementDirection", "SetMaximumSpeedLimit", "SetTargetAgent",
            "SetLookAgent", "SetWatchState", "SetAutomaticTargetSelection", "ForceAiBehaviorSelection", "SetAIBehaviorParams", "SetFiringOrder",
            "SetIsAIPaused", "ResetEnemyCaches", "SetAgentFlags", "SetTeam", "TeleportToPosition", "set_Controller", "set_Formation", "UseGameObject",
            "Mount", "EquipItemsFromSpawnEquipment", "EquipWeaponWithNewEntity", "UpdateSpawnEquipmentAndRefreshVisuals", "WieldInitialWeapons",
            "TryToWieldWeaponInSlot", "SetFormationBanner",
        };

        private static readonly ConcurrentDictionary<string, bool> Logged = new ConcurrentDictionary<string, bool>();
        private static Assembly _own;
        public static int Refused, Patched;

        /// <summary>GameplayHost.ApplyPatches.</summary>
        public static void Apply(Harmony h)
        {
            if (!BattleSettings.DeadAgentGuard || h == null) return;
            _own = typeof(DeadAgentGuard).Assembly;
            var prefix = new HarmonyMethod(typeof(DeadAgentGuard), nameof(Prefix)) { priority = Priority.First };
            foreach (MethodInfo m in typeof(Agent).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (Array.IndexOf(Mutators, m.Name) < 0 || m.ReturnType != typeof(void) || m.IsAbstract || m.ContainsGenericParameters) continue;
                try { h.Patch(m, prefix: prefix); Patched++; }
                catch (Exception e) { Log.Info($"dead agent guard: Agent.{m.Name} not guarded: {e.Message}"); }
            }
            Log.Info($"dead agent guard: {Patched} Agent mutators refuse removed agents from our code");
        }

        private static bool Prefix(Agent __instance)
        {
            if (__instance == null || __instance.IsActive() || !WorkerMarshal.OnMainThread) return true;
            // An agent the mission let go, on the main thread: ours or native's?
            StackFrame[] frames = new StackTrace(1, false).GetFrames();
            if (frames == null) return true;
            string target = null;
            foreach (StackFrame f in frames)
            {
                MethodBase m = f.GetMethod();
                if (m == null || m.DeclaringType == null) { if (target == null) target = m?.Name; continue; }   // Harmony's replacement
                if (m.DeclaringType == typeof(DeadAgentGuard)) continue;
                if (m.DeclaringType.Assembly != _own) return true;   // native's own step (its removal, its deletion)
                Refused++;
                string key = $"{target}|{m.DeclaringType.FullName}.{m.Name}";
                if (Logged.TryAdd(key, true))
                    Log.Info($"dead agent guard: refused {target ?? "an Agent mutator"} on {(__instance.State)} agent {__instance.Index} from {m.DeclaringType.Name}.{m.Name}" +
                             $"{(WorkerMarshal.Replaying ? " (a replayed callback)" : "")}");
                return false;
            }
            return true;
        }
    }
}
