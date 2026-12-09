using System;
using HarmonyLib;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// scratch_skip_oninit (BattleSettings.ScratchSkipOnInit, default 0): while the settlement loader reads a piece into its
    /// scratch scene, the engine's OnInit callbacks for that scene's script components are skipped. The scratch instances
    /// are only a source for GameEntity.CopyFrom: the copy in the world gets its own script components and its own OnInit
    /// (createScripts), the one OnInit each entity gets, as native does for a scene it loads; the scratch ones are purged
    /// from the mission and dropped with the scratch scene. Before, every script's OnInit ran twice per piece (scratch,
    /// then world): 27 % of R1H's piece-read samples, DestructableComponent's destroyed-state physics preload among it
    /// (tools/re/ENGINE_PIECE_LOADS.md, step 2A).
    ///
    /// The cut is the engine's generated callback ManagedCallbacks.EngineCallbacksGenerated.ScriptComponentBehavior_OnInit
    /// (delegate 74), the single way native reaches any script's OnInit, and only while <see cref="Active"/> is up on the
    /// thread that raised it: NativeSettlementLoader.ReadAndCopyPiece raises it around the scratch Read alone, so CopyFrom's
    /// OnInit in the world, interiors, far shells' chunks (they copy without scripts anyway) and every other scene are untouched.
    /// (InteriorLighting.LightCyclePrefix already skipped LightCycle.OnInit in scratch scenes, for a crash: 0x3BE6E9.)
    /// </summary>
    internal static class ScratchOnInit
    {
        [ThreadStatic] private static bool _active;
        private static bool _patched;
        public static long Skipped;

        /// <summary>True while this thread reads a piece into the loader's scratch scene with the switch on.</summary>
        public static bool Active => _active;

        /// <summary>The prefix is in place (start-up log).</summary>
        public static bool Patched => _patched;

        public static void Begin() { if (BattleSettings.ScratchSkipOnInit && _patched) _active = true; }

        public static void End() => _active = false;

        public static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            try
            {
                var m = AccessTools.Method(AccessTools.TypeByName("ManagedCallbacks.EngineCallbacksGenerated"), "ScriptComponentBehavior_OnInit");
                if (m == null) { GameplayHost.PatchFailures.Add("EngineCallbacksGenerated.ScriptComponentBehavior_OnInit: not found"); return; }
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(ScratchOnInit), nameof(Prefix)));
                GameplayHost.Patched.Add("EngineCallbacksGenerated.ScriptComponentBehavior_OnInit (prefix, scratch_skip_oninit)");
                _patched = true;
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("EngineCallbacksGenerated.ScriptComponentBehavior_OnInit: " + e.Message);
                Log.Info("settlements: patching the OnInit callback failed: " + e.Message);
            }
        }

        private static bool Prefix()
        {
            if (!_active) return true;
            Skipped++;
            return false;
        }
    }
}
