using System;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One Water Field S1, the managed half (WATER_SYSTEM_REPORT.md 2.5): SpawnPathData.GetSpawnFrame with
    /// SnapMethod.SnapToWaterLevel sets the frame's height to Scene.GetWaterLevel() -- the one global sea level -- wherever it
    /// lies (TaleWorlds.MountAndBlade SpawnPathData, the ship formations' spawn paths). While the water field is published
    /// (water_field_query, <see cref="WaterField.Active"/>), a postfix puts the frame at the field's level there instead: a
    /// local water's own level, the sea's elsewhere. Over DRY ground (no water) the native height stays, so nothing spawns at
    /// -10000. Patched only with water_field_query=1, so the default Harmony count is unchanged.
    /// </summary>
    internal static class WaterFieldSpawnPatch
    {
        private static bool _applied;
        public static int Snapped { get; private set; }

        public static void Apply(Harmony h)
        {
            if (_applied || h == null || !BattleSettings.WaterFieldQuery) return;
            _applied = true;
            var target = AccessTools.Method(typeof(SpawnPathData), nameof(SpawnPathData.GetSpawnFrame));
            if (target == null) { Log.Info("water field: SpawnPathData.GetSpawnFrame not found; spawn paths keep the global level"); return; }
            try { h.Patch(target, postfix: new HarmonyMethod(typeof(WaterFieldSpawnPatch), nameof(GetSpawnFramePostfix))); }
            catch (Exception e) { Log.Info("water field: patching SpawnPathData.GetSpawnFrame failed: " + e.Message); }
        }

        private static void GetSpawnFramePostfix(SpawnPathData __instance, ref MatrixFrame __result)
        {
            try
            {
                if (!WaterField.Active || __instance.SnapType != SpawnPathData.SnapMethod.SnapToWaterLevel || __instance.Scene == null) return;
                float z = WaterField.WorldLevelAt(__instance.Scene, __result.origin.AsVec2);
                if (float.IsNaN(z) || z <= -1000f) return;   // DRY: no water there; the native height stays
                __result.origin.z = z;
                Snapped++;
            }
            catch (Exception)
            {
                // a spawn frame is never lost to our lookup: the native one stands
            }
        }
    }
}
