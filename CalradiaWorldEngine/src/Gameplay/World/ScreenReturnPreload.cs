using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// screen_return_no_preload (D120, S2, 2026-12-01; 0 until its pair). Every screen closed over the world (inventory, party,
    /// character, clan, quests, a loot or trade screen) stalled ~340 ms (run 20261201_203652, no fight: inventory 338, party 344,
    /// character 369 ms), all of it in the frame that pops the screen, between two world ticks. Native's MissionScreen.OnActivate
    /// (1.5.6, decompiled) runs ActivateLoadingScreen every time the mission screen comes back on top: Scene.PreloadForRendering
    /// over the whole scene, so that a mission's first frame has its resources. A battle scene is small; the open world holds
    /// ~85,000 entities, and it was rendering a moment before the screen went over it. So in the open world, once the scene has
    /// started rendering (the screen's _onSceneRenderingStartedCalled, set once after the load and never reset), the preload is
    /// skipped; the mission's first activation under the loading screen keeps it. 0 = native. Every preload that does run in
    /// the open world is timed in the log either way, so the pair reads the cost it removes.
    /// </summary>
    internal static class ScreenReturnPreload
    {
        public static int Skipped, Ran;
        public static double LastMs;
        private static AccessTools.FieldRef<MissionScreen, bool> _started;

        public static void Apply(Harmony h)
        {
            if (h == null) return;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(MissionScreen), "ActivateLoadingScreen");
                if (m == null) { Log.Info("screen return preload: MissionScreen.ActivateLoadingScreen not found"); return; }
                _started = AccessTools.FieldRefAccess<MissionScreen, bool>("_onSceneRenderingStartedCalled");
                h.Patch(m, prefix: new HarmonyMethod(typeof(ScreenReturnPreload), nameof(Prefix)), postfix: new HarmonyMethod(typeof(ScreenReturnPreload), nameof(Postfix)));
                Log.Info($"screen return preload: patched ({(BattleSettings.ScreenReturnNoPreload ? "skipped in the open world after its first render" : "native, timed")})");
            }
            catch (Exception e)
            {
                Log.Info($"screen return preload: patch failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool Prefix(MissionScreen __instance, out long __state)
        {
            __state = 0;
            Mission m = __instance?.Mission;
            if (m == null || !GameplayHost.IsOpenWorld(m)) return true;
            bool rendered = _started != null && _started(__instance);
            if (ScreenReturnRules.SkipPreload(BattleSettings.ScreenReturnNoPreload, true, m.MissionEnded, rendered))
            {
                if (Skipped++ % 20 == 0) Log.Info($"screen return preload: the whole-world preload skipped on the world's return from a screen ({Skipped} so far)");
                return false;
            }
            __state = Stopwatch.GetTimestamp();
            return true;
        }

        private static void Postfix(long __state)
        {
            if (__state == 0) return;
            LastMs = (Stopwatch.GetTimestamp() - __state) * 1000.0 / Stopwatch.Frequency;
            Ran++;
            if (Ran <= 3 || LastMs > 50.0) Log.Info($"screen return preload: the world's Scene.PreloadForRendering took {LastMs:F0} ms ({Ran} so far)");
        }
    }
}
