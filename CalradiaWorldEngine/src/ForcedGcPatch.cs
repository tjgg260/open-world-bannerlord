using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Native calls Common.MemoryCleanupGC -- a blocking full GC.Collect() -- on every game state push and pop
    /// (GameStateManager) and every ScreenManager.CleanScreens: each party, loot or inventory screen over the world, and
    /// each menu that pushes a state. On the campaign map that is cheap; in the open world (a ~430 MB managed heap and
    /// hundreds of thousands of native wrappers) each one was a 2.35 s frame, and the town's-fate menu after a siege
    /// took three (6.1 s; sieges run 20261020_224653). While the open-world mission runs they are skipped (battle_settings
    /// forced_gc 0, the default; 1 = native): the ordinary generational GCs collect the same garbage a little later,
    /// spread over frames. Leaving the mission (states and screens cleaned on the way out) collects as before.
    /// </summary>
    internal static class ForcedGcPatch
    {
        public static int Skipped;

        public static void Apply(Harmony h)
        {
            if (h == null) return;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(TaleWorlds.Library.Common), "MemoryCleanupGC");
                if (m == null) { Log.Info("forced gc: Common.MemoryCleanupGC not found"); return; }
                h.Patch(m, prefix: new HarmonyMethod(typeof(ForcedGcPatch), nameof(Prefix)));
                Log.Info($"forced gc: Common.MemoryCleanupGC {(BattleSettings.ForcedGc ? "as native" : "skipped while the open world runs")}");
            }
            catch (Exception e)
            {
                Log.Info($"forced gc: patch failed: {e.Message}");
            }
        }

        private static bool Prefix()
        {
            if (BattleSettings.ForcedGc) return true;
            Mission m = Mission.Current;
            if (m == null || m.MissionEnded || !Gameplay.GameplayHost.IsOpenWorld(m)) return true;
            if (Skipped++ % 20 == 0) Log.Info($"forced gc: a blocking GC.Collect skipped in the open world ({Skipped} so far)");
            return false;
        }
    }
}
