using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---- play:keyreal: J and N through the operating system's keyboard, not SimInput. The screens close on their key's release
        // if their layer saw it pressed, so this tells whether a real press does what the simulated one now does.

        [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32")] private static extern uint MapVirtualKey(uint code, uint type);
        private const uint KeyUp = 2;

        private static bool GameIsForeground()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        private IEnumerable<float> KeyRealTest()
        {
            GameStateManager gsm = Game.Current.GameStateManager;
            foreach (var sc in MapBarScreens(gsm).Where(s => s.Name == "quests" || s.Name == "encyclopedia"))
            {
                if (!GameIsForeground())
                {
                    Fail($"  {sc.Name}: the game's window is not in front, no key sent (a real key must not go to another program)");
                    continue;
                }
                InputKey key = Bound(Panels, sc.Id, false);
                byte scan = (byte)(int)key;    // (InputKey's keyboard values are scan codes)
                byte vk = (byte)MapVirtualKey(scan, 1);
                keybd_event(vk, scan, 0, UIntPtr.Zero);
                string frames = "";
                // Held about as long as a finger does, several frames.
                for (int i = 0; i < 6; i++)
                {
                    yield return 0.01f;
                    frames += (sc.IsOpen() ? "O" : "-");
                }
                keybd_event(vk, scan, KeyUp, UIntPtr.Zero);
                frames += " up ";
                for (int i = 0; i < 12; i++)
                {
                    yield return 0.01f;
                    frames += (sc.IsOpen() ? "O" : "-");
                }
                yield return 1f;
                bool open = sc.IsOpen();
                Check(open, $"{sc.Name} by the real key ({key}): open 1 s after the release {open}; per frame {frames}");
                if (open) CloseMapBarScreen(gsm);
                yield return 2f;
            }
            Check(WorldRunning(), "world running");
        }

        // ---- play:screenframes: each map-bar screen opened twice by its key. The frames over 50 ms (true frames, application tick to
        // application tick: the mission does not tick under a screen), open and close, and the calls that take the time. First open
        // against second: JIT, prefabs and first-time resources against what every open costs.

        private static readonly Dictionary<string, (double Ms, int Calls, double Max)> _timedCalls = new Dictionary<string, (double, int, double)>();
        private static bool _timedPatched;

        private static void TimedPrefix(out long __state) => __state = System.Diagnostics.Stopwatch.GetTimestamp();

        private static void TimedPostfix(MethodBase __originalMethod, long __state)
        {
            string name = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - __state) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _timedCalls.TryGetValue(name, out var had);
            _timedCalls[name] = (had.Ms + ms, had.Calls + 1, Math.Max(had.Max, ms));
        }

        private void PatchTimedCalls()
        {
            if (_timedPatched) return;
            _timedPatched = true;
            var h = new Harmony("calradiaworldengine.screenframes");
            var pre = new HarmonyMethod(typeof(AutoTestPlay), nameof(TimedPrefix));
            var post = new HarmonyMethod(typeof(AutoTestPlay), nameof(TimedPostfix));
            int patched = 0;
            void P(MethodBase m)
            {
                if (m == null) return;
                try { h.Patch(m, prefix: pre, postfix: post); patched++; }
                catch (Exception e) { Record($"  (timing {m.DeclaringType?.Name}.{m.Name} not patched: {e.Message})"); }
            }
            void Ctors(string type) { Type t = AccessTools.TypeByName(type); if (t != null) foreach (ConstructorInfo c in AccessTools.GetDeclaredConstructors(t)) P(c); }
            void Named(string type, params string[] names)
            {
                Type t = AccessTools.TypeByName(type);
                if (t == null) { Record($"  (timing: no type {type})"); return; }
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => names.Contains(x.Name) && !x.IsAbstract && !x.ContainsGenericParameters)) P(m);
            }
            Named("TaleWorlds.Engine.GauntletUI.UIResourceManager", "LoadSpriteCategory");
            Named("TaleWorlds.Engine.GauntletUI.GauntletLayer", "LoadMovie");
            Named("TaleWorlds.Core.GameStateManager", "OnPushState", "OnPopState");
            Named("SandBox.GauntletUI.GauntletInventoryScreen", "OnReady", "OnFinalize", "OnDeactivate");
            Named("SandBox.GauntletUI.GauntletPartyScreen", "OnReady", "OnFinalize");
            Named("SandBox.GauntletUI.GauntletClanScreen", "TaleWorlds.Core.IGameStateListener.OnActivate");
            Named("SandBox.GauntletUI.GauntletCharacterDeveloperScreen", "TaleWorlds.Core.IGameStateListener.OnActivate");
            Named("SandBox.GauntletUI.GauntletQuestsScreen", "TaleWorlds.Core.IGameStateListener.OnActivate");
            Named("Helpers.InventoryScreenHelper", "OpenScreenAsInventory", "CloseScreen");
            Named("TaleWorlds.CampaignSystem.Inventory.InventoryLogic", "DoneLogic", "Initialize");
            Named("SandBox.View.Missions.MissionSingleplayerViewHandler", "OnInventoryScreenDone");
            Named("TaleWorlds.MountAndBlade.MissionState", "OnActivate", "OnDeactivate");
            // D120 (12-01): the world's way back after a close -- the screen stack, the mission screen's own activation and first ticks.
            Named("TaleWorlds.ScreenSystem.ScreenManager", "PopScreen", "PushScreen", "CleanAndPushScreen", "ReplaceTopScreen");
            Named("TaleWorlds.MountAndBlade.View.Screens.MissionScreen", "OnActivate", "OnDeactivate", "OnResume", "OnPause", "OnFrameTick");
            Named("TaleWorlds.Core.GameStateManager", "PopState", "CleanAndPushState");
            Named("TaleWorlds.MountAndBlade.View.Screens.MissionScreen", "ActivateLoadingScreen", "ActivateMissionView");
            Named("TaleWorlds.Engine.Scene", "PreloadForRendering");
            Named("TaleWorlds.MountAndBlade.Mission", "OnRenderingStarted");
            Named("SandBox.GauntletUI.Encyclopedia.EncyclopediaData", "SetEncyclopediaPage");
            Ctors("TaleWorlds.CampaignSystem.ViewModelCollection.Inventory.SPInventoryVM");
            Ctors("TaleWorlds.CampaignSystem.ViewModelCollection.Party.PartyVM");
            Ctors("SandBox.GauntletUI.Encyclopedia.EncyclopediaData");
            Record($"  {patched} calls timed");
            Record(Gameplay.Battle.JitWarm.ScreensRan ? $"  screen_jit_warm: {Gameplay.Battle.JitWarm.ScreenMethods} methods of {Gameplay.Battle.JitWarm.ScreenTypes} types compiled in the load in {Gameplay.Battle.JitWarm.ScreenMs:F0} ms ({Gameplay.Battle.JitWarm.ScreenFailed} failed)" : "  screen_jit_warm off: pass 1 is the screens' cold first open");
        }

        private static string TakeTimedCalls()
        {
            string s = string.Join(", ", _timedCalls.OrderByDescending(kv => kv.Value.Ms).Where(kv => kv.Value.Ms >= 1).Select(kv => $"{kv.Key} {kv.Value.Ms:F0} ms" + (kv.Value.Calls > 1 ? $" x{kv.Value.Calls} (worst {kv.Value.Max:F0})" : "")));
            _timedCalls.Clear();
            return s;
        }

        private IEnumerable<float> ScreenFramesTest()
        {
            SimInput sim = SimInput.Install();
            if (sim == null) { Fail("simulated input not installed"); yield break; }
            sim.Gamepad = false; sim.KeyboardMouse = true;
            PatchTimedCalls();
            GameStateManager gsm = Game.Current.GameStateManager;
            // Pass 1: first opens (JIT, first-time resources); pass 2: every open as shipped; pass 3 (D120): the same with
            // screen_return_no_preload on, against pass 2 in the same load.
            for (int pass = 1; pass <= 3; pass++)
            {
                if (pass == 3) Pin("screen_return_no_preload", "1");
                Record($"  pass {pass}{(pass == 3 ? " (screen_return_no_preload=1)" : "")}: world preloads so far {Gameplay.World.ScreenReturnPreload.Ran} ({Gameplay.World.ScreenReturnPreload.LastMs:F0} ms the last), skipped {Gameplay.World.ScreenReturnPreload.Skipped}");
                foreach (var sc in MapBarScreens(gsm))
                {
                    yield return 2f;
                    InputKey key = Bound(Panels, sc.Id, false);
                    _timedCalls.Clear();
                    string Long(List<int> l) => l.Count == 0 ? "none" : string.Join(" ", l);
                    var opening = new List<int>();
                    CampaignTicker.TestWorstWallMs = 0;
                    sim.Press(key, 2);
                    // A second of frames, by wall clock: dt is clamped, so the wait below is more than a second if frames are long.
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 1500)
                    {
                        yield return 0.01f;
                        if (GameplayHost.LastAppFrameMs >= 50) opening.Add((int)GameplayHost.LastAppFrameMs);
                    }
                    bool open = sc.IsOpen();
                    double worstOpen = CampaignTicker.TestWorstWallMs;
                    string openCalls = TakeTimedCalls();
                    var closing = new List<int>();
                    CampaignTicker.TestWorstWallMs = 0;
                    if (open) sim.Press(InputKey.Escape, 2);
                    CalradiaWorldEngine.Gameplay.Battle.EndFrameParts.Arm(8, $"{sc.Name} closed (open {pass})");   // set:battle_open_parts=1: the close's frames split into their big calls
                    clock.Restart();
                    while (clock.ElapsedMilliseconds < 1500)
                    {
                        yield return 0.01f;
                        if (GameplayHost.LastAppFrameMs >= 50) closing.Add((int)GameplayHost.LastAppFrameMs);
                    }
                    bool shut = !sc.IsOpen() && gsm.ActiveState is TaleWorlds.MountAndBlade.MissionState;
                    if (!shut) { CloseMapBarScreen(gsm); yield return 2f; }
                    Check(open && shut, $"{sc.Name} ({key}), open {pass}: opened {open}, Esc shut it {shut}; worst frame opening {worstOpen:F0} ms, closing {CampaignTicker.TestWorstWallMs:F0} ms");
                    Record($"    frames over 50 ms opening: {Long(opening)}; closing: {Long(closing)}");
                    Record($"    opening calls: {openCalls}");
                    Record($"    closing calls: {TakeTimedCalls()}");
                }
            }
            sim.ReleaseAll();
            yield return 0.5f;
            SimInput.Uninstall();
            Check(WorldRunning(), "world running");
        }
    }
}
