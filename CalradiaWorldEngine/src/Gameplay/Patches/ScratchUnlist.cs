using System;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// scratch_drop_skip_unlist (BattleSettings.ScratchDropSkipUnlist, default 0): while the settlement loader drops its scratch
    /// scene (NativeSettlementLoader.DropScratch's ClearAll), Mission.OnMissionObjectRemoved returns false at once for a
    /// mission object of that scene, without its two List.Remove scans.
    /// <list type="bullet">
    /// <item>Why: ClearAll calls each scratch script's OnRemoved; MissionObject.OnRemoved calls Mission.OnMissionObjectRemoved,
    /// which runs _activeMissionObjects.Remove and _missionObjects.Remove -- linear scans of every mission object of the world.
    /// R1H_so1 (2026-11-09): 44 of 134 stalled piece-read samples in ClearAll, 28 of them in mscorlib's IndexOf under the
    /// per-script callback; R1_slt: ClearAll 5.7 s over the ride's 424 drops (worst 113 ms), of which the scripts' tick-list
    /// removals only 48 ms.</item>
    /// <item>Exactness: DropScratch purges the scratch scene's mission objects from both lists just before ClearAll
    /// (PurgeMissionObjects: every object whose scene is the scratch scene), and marks their ids (-1, not created at runtime).
    /// So for those objects the native body finds nothing in either list, returns false, and its runtime-id branch is skipped
    /// (CreatedAtRuntime is false): the prefix returns that false. Objects of any other scene, and any removal outside the
    /// drop, run the native body.</item>
    /// </list>
    /// </summary>
    internal static class ScratchUnlist
    {
        private static bool _patched;
        /// <summary>The scratch scene being dropped (its native pointer), zero outside the drop.</summary>
        public static UIntPtr Dropping;
        public static long Skipped;
        /// <summary>Drops checked so far: in the first <see cref="CheckDrops"/> drops the native body runs for every object the
        /// prefix would skip, and must return false (the object was in neither list). A true turns skipping off for good.</summary>
        public const int CheckDrops = 8;
        public static int DropsChecked, Checked, CheckFailures;
        public static bool Checking;
        public static bool Off;
        public static string FirstFailure;

        public static bool Patched => _patched;

        public static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            try
            {
                var m = AccessTools.Method(typeof(Mission), nameof(Mission.OnMissionObjectRemoved));
                if (m == null) { GameplayHost.PatchFailures.Add("Mission.OnMissionObjectRemoved (scratch_drop_skip_unlist): not found"); return; }
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(ScratchUnlist), nameof(Prefix)), postfix: new HarmonyMethod(typeof(ScratchUnlist), nameof(Postfix)));
                GameplayHost.Patched.Add("Mission.OnMissionObjectRemoved (prefix, scratch_drop_skip_unlist)");
                _patched = true;
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("Mission.OnMissionObjectRemoved (scratch_drop_skip_unlist): " + e.Message);
            }
        }

        /// <summary>Provably out of both lists: an object of the scratch scene being dropped whose id the purge set to (-1, not
        /// created at runtime).</summary>
        private static bool Purged(MissionObject mo)
        {
            if (Dropping == UIntPtr.Zero || mo == null) return false;
            var scene = mo.Scene;
            return scene != null && scene.Pointer == Dropping && mo.Id.Id == -1 && !mo.Id.CreatedAtRuntime;
        }

        private static bool Prefix(MissionObject missionObject, ref bool __result, out bool __state)
        {
            __state = false;
            if (Off || !Purged(missionObject)) return true;
            if (Checking) { __state = true; return true; }   // the self-check: the native body runs, the postfix reads its result
            Skipped++;
            __result = false;
            return false;
        }

        private static void Postfix(MissionObject missionObject, bool __result, bool __state)
        {
            if (!__state) return;
            Checked++;
            if (!__result) return;
            CheckFailures++;
            Off = true;
            if (FirstFailure == null)
            {
                FirstFailure = missionObject.GetType().Name;
                Log.Info($"scratch_drop_skip_unlist: the self-check found a purged scratch object still listed ({FirstFailure}) -- skipping off");
            }
        }

        /// <summary>Around each scratch drop's ClearAll: the first <see cref="CheckDrops"/> drops check instead of skipping.</summary>
        public static void BeginDrop(UIntPtr scratch)
        {
            Dropping = scratch;
            Checking = DropsChecked < CheckDrops;
            if (Checking) DropsChecked++;
        }

        public static void EndDrop() { Dropping = UIntPtr.Zero; Checking = false; }

        public static string Report() =>
            Off ? $"scratch drop unlists: OFF after the self-check found a listed object ({FirstFailure}); {Skipped} skipped before"
                : $"scratch drop unlists skipped {Skipped} (self-check: {Checked} objects in {DropsChecked} drops, all unlisted)";
    }
}
