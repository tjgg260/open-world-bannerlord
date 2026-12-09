using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using TaleWorlds.Engine.Screens;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Leaving the world (the "exit stall", 7 s to over 45 s). There are two routes, and only the first ends the mission:
    /// <list type="bullet">
    /// <item><b>To the main menu</b> (Esc > Exit to Main Menu, a load from inside the world): MBGameManager.EndGame > Mission.EndMission >
    /// EndMissionInternal, which runs the behaviours' OnEndMissionInternal and native FinalizeMission, then MissionState.OnFinalize. 7-8 s in
    /// run after run, nearly all of it before the first SceneLayer.OnFinalize, which then takes 3 ms (run 20261101_123554).</item>
    /// <item><b>To the desktop with the world up</b> (Utilities.QuitGame, as the tests leave): no more ticks, so no EndMission. Module.FinalizeModule >
    /// CleanStates > MissionState.OnFinalize > OnRemoveBehavior only; FinalizeMission never runs, the native mission and all its agents stay up.
    /// Then ScreenManager.CleanScreens > SceneLayer.OnFinalize > SceneView.ClearAll clears the scene with them there. 14 to over 45 s.
    /// The world's Esc menu has no exit to the desktop: the player leaves by the main menu's, with the world gone, or by closing the window.</item>
    /// </list>
    /// RE of TaleWorlds.Native.dll stamp 0x6ac88eb2, from the second route's stalls:
    /// <list type="bullet">
    /// <item>SceneView.ClearAll 0x34B900 > 0x1AEF60 > 0x3E39A0 removes every entity through the virtual +0x90 of the objects at
    /// scene+0x588 and +0x590 (0x36BC60). Each removal calls the functor at object+0xA8 (manager) / +0xB0 (invoker), set by the
    /// mission's set-up at scene+0x991C8 / +0x991D0 (0x5ACF8C): invoker 0x5CD400 > 0x5C0860, the mission's "entity removed",
    /// which walks every live agent's slots looking for that entity (10 slots, then 2 x 32 in 0x63E000). Native's missions have few
    /// entities and end with few agents. Ours has the whole world, so this cost is entities x live agents. Same 4,263 m ride, men
    /// walking at the quit against seconds to shut down: 17 = 21, 81 = 27, 125 = 32, 163 = 26 and 34, 260 = 43; 1,400+ in a big
    /// battle = over the runner's 45 s.</item>
    /// <item>The rest, 0x34B900 > 0x1AF3B0 > 0x1AEADA > 0x32DF7E (recursive), frees the scene's trees.</item>
    /// </list>
    /// <c>exit_skip_agent_notify</c>: when the world ends, by either route, the functor's manager is cleared (data, no code; native's own test at
    /// 0x36BD4D then skips the call; invoker checked first). <c>quit_skip_scene_clear</c>: the second route only, the layer does not clear the
    /// scene (its own ClearSceneOnFinalize flag): the process is going. Whatever the switches, every stage is logged with its time.
    /// </summary>
    public class WorldExit : MissionLogic
    {
        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x5cd400 };
        private const int PhysicsA = 0x588, PhysicsB = 0x590, ManagerAt = 0xA8, InvokerAt = 0xB0, EntityRemovedInvoker = 0x5CD400;

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        private static bool _worldEnded, _finalizingModule, _leaving, _endedByQuit;
        private static UIntPtr _worldScene;   // the world's scene when it ended by the quit (it stays up until the process ends)
        /// <summary>The world has ended and the game is going back to the main menu (not closing).</summary>
        internal static bool EndingToMenu => _worldEnded && !_finalizingModule;
        /// <summary>The world is on its way out, by either route (from EndGame or Module.FinalizeModule on).</summary>
        internal static bool Leaving => _leaving;
        private static readonly System.Diagnostics.Stopwatch Clock = new System.Diagnostics.Stopwatch();
        private static readonly MethodInfo ClearFlagSetter = AccessTools.PropertySetter(typeof(SceneLayer), nameof(SceneLayer.ClearSceneOnFinalize));

        /// <summary>One for each world (made with its other behaviours): the last one's end is forgotten.</summary>
        public WorldExit()
        {
            _worldEnded = _finalizingModule = _leaving = _endedByQuit = false;
            _worldScene = UIntPtr.Zero;
        }

        internal static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(SceneLayer), "OnFinalize"), prefix: new HarmonyMethod(typeof(WorldExit), nameof(LayerFinalizePrefix)));
                GameplayHost.Patched.Add("SceneLayer.OnFinalize (quit_skip_scene_clear)");
                MethodInfo module = AccessTools.Method(typeof(TaleWorlds.MountAndBlade.Module), "FinalizeModule");
                h.Patch(module, prefix: new HarmonyMethod(typeof(WorldExit), nameof(ModuleFinalizePrefix)), postfix: new HarmonyMethod(typeof(WorldExit), nameof(ModuleFinalizePostfix)));
                MethodInfo endGame = AccessTools.Method(typeof(MBGameManager), nameof(MBGameManager.EndGame));
                h.Patch(endGame, prefix: new HarmonyMethod(typeof(WorldExit), nameof(EndGamePrefix)));
                PatchStages(h);
                ExitRegistrySkip.Patch(h);   // logs the registry's sizes round FinalizeMission; skips its look-ups with exit_registry_skip
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"WorldExit: {e.Message}");
                Log.Info($"world exit: patch failed: {e.Message}");
            }
        }

        /// <summary>Each stage of both routes, logged only once the world is on its way out.</summary>
        private static void PatchStages(Harmony h)
        {
            var pre = new HarmonyMethod(typeof(WorldExit), nameof(StagePrefix));
            var post = new HarmonyMethod(typeof(WorldExit), nameof(StagePostfix));
            void P(string type, params string[] names)
            {
                Type t = AccessTools.TypeByName(type);
                foreach (string name in names)
                {
                    try
                    {
                        MethodInfo m = t == null ? null : AccessTools.Method(t, name);
                        if (m == null) { Log.Info($"world exit: no stage {type}.{name}"); continue; }
                        h.Patch(m, prefix: pre, postfix: post);
                    }
                    catch (Exception e) { Log.Info($"world exit: stage {type}.{name} not patched: {e.Message}"); }
                }
            }
            P("TaleWorlds.MountAndBlade.Mission", "EndMissionInternal", "FreeResources", "FinalizeMission", "OnMissionStateFinalize", "ClearUnreferencedResources");
            P("TaleWorlds.MountAndBlade.MissionState", "OnFinalize");
            P("TaleWorlds.Core.GameStateManager", "OnCleanStates");
            P("TaleWorlds.Core.Game", "Destroy", "OnFinalize");
            P("TaleWorlds.ScreenSystem.ScreenManager", "CleanScreens", "OnFinalize");
            P("TaleWorlds.MountAndBlade.View.Screens.MissionScreen", "OnFinalize");
            P("SandBox.View.Map.MapScreen", "OnFinalize");
            P("TaleWorlds.Engine.Screens.SceneLayer", "OnFinalize");
            P("TaleWorlds.Engine.SceneView", "ClearAll");
            P("TaleWorlds.Engine.Scene", "ClearAll");
            P("TaleWorlds.MountAndBlade.BannerlordConfig", "Save");
            P("TaleWorlds.MountAndBlade.Module", "FinalizeSubModulesBases");
        }

        private static void Begin(string why)
        {
            if (_leaving) return;
            _leaving = true;
            Clock.Restart();
            HangSampler.Beat("leaving the world");
            Log.Info($"world exit: leaving -- {why}");
        }

        private static void StagePrefix(MethodBase __originalMethod, out long __state)
        {
            __state = 0;
            if (!_leaving) return;
            __state = Clock.ElapsedMilliseconds + 1;
            HangSampler.Beat("leaving the world");
            Log.Info($"world exit: +{Clock.Elapsed.TotalSeconds:F1} s {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} begins");
        }

        private static void StagePostfix(MethodBase __originalMethod, long __state)
        {
            if (__state == 0) return;
            Log.Info($"world exit: +{Clock.Elapsed.TotalSeconds:F1} s {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} took {Clock.ElapsedMilliseconds + 1 - __state} ms");
            HangSampler.Beat();
        }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            NavFaceWindowPatch.WorldOpened();   // nav_face_above_m / _below_m: the agents' face window, in the world only
        }

        public override void OnEndMissionInternal()
        {
            base.OnEndMissionInternal();
            WorldEnds("OnEndMissionInternal");
        }

        public override void OnRemoveBehavior()
        {
            WorldEnds("OnRemoveBehavior");   // the only one of the two a quit with the world up calls
            base.OnRemoveBehavior();
        }

        private void WorldEnds(string by)
        {
            if (_worldEnded) return;
            _worldEnded = true;
            _endedByQuit = _finalizingModule;
            if (_endedByQuit) _worldScene = Mission.Scene?.Pointer ?? UIntPtr.Zero;
            NavFaceWindowPatch.WorldClosed();
            WorldStatics.WorldEnded();   // (world_statics_clear: the per-world statics let go of this world)
            Begin(by);
            Log.Info($"world exit: the world ends by {by} ({(_finalizingModule ? "quitting to the desktop, the native mission stays up" : "to the main menu")}) with {Mission.Agents.Count} live agents, {Mission.AllAgents.Count} in all; " +
                     $"exit_skip_agent_notify {BattleSettings.ExitSkipAgentNotify}, quit_skip_scene_clear {BattleSettings.QuitSkipSceneClear}");
            if (BattleSettings.ExitSkipAgentNotify) SkipAgentNotify(Mission.Scene?.Pointer ?? UIntPtr.Zero);
        }

        private static void SkipAgentNotify(UIntPtr scenePointer)
        {
            IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
            if (image == IntPtr.Zero || scenePointer == UIntPtr.Zero)
            {
                Log.Info("world exit: no scene, the agents are still told of each entity");
                return;
            }
            int pe = Marshal.ReadInt32(image + 0x3C);
            if (!EngineMap.All(out string engineWhy, CanonSites))
            {
                Log.Info("world exit: not this build of the engine, the agents are still told of each entity");
                return;
            }
            long invoker = EngineMap.Must(EntityRemovedInvoker).ToInt64();
            var scene = new IntPtr((long)scenePointer.ToUInt64());
            int cleared = 0;
            string found = "";
            foreach (int at in new[] { PhysicsA, PhysicsB })
            {
                IntPtr obj = Marshal.ReadIntPtr(scene + at);
                if (obj == IntPtr.Zero) continue;
                long have = Marshal.ReadInt64(obj + InvokerAt);
                found += $" +0x{at:X} invoker {(have == invoker ? "as expected" : $"0x{have:X}")}";
                if (have != invoker) continue;
                Marshal.WriteInt64(obj + ManagerAt, 0L);
                cleared++;
            }
            Log.Info($"world exit: entity-removed callback off on {cleared} scene objects{found}");
        }

        /// <summary>The last managed step of a quit with the world up: the engine clears the world's scene after this, at the process
        /// end (FRZX r2/r3: the registry look-ups again, 0x407DF5 under 0x1AF537 > 0x1AE9FA, quit watch past +7 s). quit_registry_skip.</summary>
        private static void ModuleFinalizePostfix()
        {
            if (!_endedByQuit || _worldScene == UIntPtr.Zero) return;
            ExitRegistrySkip.ArmForProcessEnd(new IntPtr((long)_worldScene.ToUInt64()));
        }

        private static void ModuleFinalizePrefix()
        {
            _finalizingModule = true;
            Begin("Module.FinalizeModule (the game is closing)");
        }

        private static void EndGamePrefix()
        {
            if (Context.OpenWorldCampaignContext.Current != null) Begin("MBGameManager.EndGame (to the main menu)");
        }

        private static void LayerFinalizePrefix(SceneLayer __instance)
        {
            if (!_worldEnded || !_finalizingModule || !BattleSettings.QuitSkipSceneClear || !__instance.ClearSceneOnFinalize || ClearFlagSetter == null) return;
            ClearFlagSetter.Invoke(__instance, new object[] { false });
            Log.Info("world exit: quitting to the desktop, this scene is left for the process's end");
            if (!BattleSettings.QuitSceneViewOff) return;
            // The scene left up is still drawn while the engine's final clean-up deletes its render globals: with mod batches 1 and 2
            // the render thread read a deleted one 1.3 s after the engine's last log line (Native+0x25F8A6, runs 20261207_131522
            // and 20261207_185101). A view that is off is not drawn.
            try
            {
                __instance.SceneView?.SetEnable(false);
                Log.Info("world exit: the left scene's view is off, so the render thread stops drawing it (quit_scene_view_off)");
            }
            catch (Exception e) { Log.Info($"world exit: the scene view could not be turned off: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
