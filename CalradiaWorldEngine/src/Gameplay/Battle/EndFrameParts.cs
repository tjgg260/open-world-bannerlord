using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// battle_open_parts (diagnostic, G3 11-12): the player fight's end's frame and the three after it, each split into the frame's big
    /// managed calls. endtailc (20261112_160606) had the end's frame at 111.6 ms and the next at 84.8, and the long-frame line names only
    /// our systems. Timing patches on native's MissionState.OnTick (the frame's mission tick; its start is the frame's edge here), inside it
    /// Mission.Tick (native's own tick: agents, physics) and Mission.OnTick (the behaviours), and ScreenManager.Tick and LateTick (the
    /// screens and their layers; the late tick is the UI's render tick). The rest of the frame is the engine outside those calls. Each
    /// line also gives the GCs in the frame. LivingWorld writes its world-systems line for the same frames (<see cref="TakeWorldLine"/>).
    /// Patched at the mission's start (OpenWorldBattles.AfterStart), only with the switch on; never at the main menu. Nothing is changed,
    /// only timed.
    /// </summary>
    internal static class EndFrameParts
    {
        public static string Status = "not patched";
        private static bool _tried;
        private static long _frameStart;
        private static double _stateMs, _missionTickMs, _missionOnTickMs, _screensMs, _screensLateMs;
        private static bool _inState, _screensInside;
        private static int _gc0, _gc1, _gc2;
        private static int _left, _k, _worldLines;
        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        public static void Apply()
        {
            if (_tried || !BattleSettings.BattleOpenParts) return;
            _tried = true;
            var h = new Harmony("calradiaworldengine.endframeparts");
            var failed = new List<string>();
            int patched = 0;
            void Patch(MethodBase m, string name, string pre, string post)
            {
                if (m == null) { failed.Add(name + " (not found)"); return; }
                try
                {
                    h.Patch(m, prefix: new HarmonyMethod(typeof(EndFrameParts).GetMethod(pre, BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.First },
                               postfix: new HarmonyMethod(typeof(EndFrameParts).GetMethod(post, BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last });
                    patched++;
                }
                catch (Exception e) { failed.Add($"{name}: {e.GetType().Name}"); }
            }
            Patch(AccessTools.Method(typeof(MissionState), "OnTick", new[] { typeof(float) }), "MissionState.OnTick", nameof(PreState), nameof(PostState));
            Patch(AccessTools.Method(typeof(Mission), "Tick", new[] { typeof(float) }), "Mission.Tick", nameof(Pre), nameof(PostMissionTick));
            Patch(AccessTools.Method(typeof(Mission), "OnTick", new[] { typeof(float), typeof(float), typeof(bool), typeof(bool) }), "Mission.OnTick", nameof(Pre), nameof(PostMissionOnTick));
            Patch(AccessTools.Method(typeof(ScreenManager), "Tick", new[] { typeof(float) }), "ScreenManager.Tick", nameof(PreScreens), nameof(PostScreens));
            Patch(AccessTools.Method(typeof(ScreenManager), "LateTick", new[] { typeof(float) }), "ScreenManager.LateTick", nameof(PreScreens), nameof(PostScreensLate));
            Status = $"{patched} of 5 frame calls patched" + (failed.Count > 0 ? "; not: " + string.Join(", ", failed) : "");
            Log.Info("end frame parts (battle_open_parts): " + Status);
        }

        /// <summary>OpenWorldBattles.EndPlayerFight, in the end's tick: this frame and the three after it are written out.</summary>
        public static void Arm()
        {
            if (!_tried) return;
            _left = 4;
            _k = 0;
            _worldLines = 4;
            _label = "the end's frame";
        }

        /// <summary>play:screenframes (D120): a screen closed over the world. The next <paramref name="frames"/> frames are written out,
        /// the first measured from now (the close's key press: the frames the screen still showed and the pop are in it, as the
        /// mission state does not tick under a screen) to the world's first tick back.</summary>
        public static void Arm(int frames, string label)
        {
            if (!_tried) return;
            _left = frames;
            _k = 0;
            _worldLines = frames;
            _label = label;
            _frameStart = Stopwatch.GetTimestamp();
            _stateMs = _missionTickMs = _missionOnTickMs = _screensMs = _screensLateMs = 0.0;
            _screensInside = false;
            _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
            _ticks0 = GameplayHost.Ticks;
        }

        private static string _label = "the end's frame";
        private static long _ticks0;

        /// <summary>LivingWorld's frame line: true for its four frames from the end (its world systems written whatever the frame's length).</summary>
        public static bool TakeWorldLine()
        {
            if (_worldLines <= 0) return false;
            _worldLines--;
            return true;
        }

        private static void PreState(out long __state)
        {
            long now = Stopwatch.GetTimestamp();
            if (_frameStart != 0 && _left > 0)
            {
                double wall = (now - _frameStart) * MsPerTick;
                double outside = _screensInside ? 0.0 : _screensMs + _screensLateMs;
                Log.Info($"end frame parts: {(_k == 0 ? _label : "+" + _k)} (application tick {GameplayHost.Ticks}{(_k == 0 && _ticks0 != 0 ? $", {GameplayHost.Ticks - _ticks0} application ticks since armed" : "")}) {wall:F1} ms = " +
                         $"the mission state's tick {_stateMs:F1} [Mission.Tick {_missionTickMs:F1} (native's own: agents, physics), Mission.OnTick {_missionOnTickMs:F1} (the behaviours)] + " +
                         $"ScreenManager.Tick {_screensMs:F1} + its LateTick (the UI's render tick) {_screensLateMs:F1}{(_screensInside ? " (both inside the mission state's tick)" : "")} + " +
                         $"the rest {wall - _stateMs - outside:F1} (the engine outside these); GCs in it gen0 +{GC.CollectionCount(0) - _gc0}, gen1 +{GC.CollectionCount(1) - _gc1}, gen2 +{GC.CollectionCount(2) - _gc2}");
                _left--;
                _k++;
            }
            _frameStart = now;
            _stateMs = _missionTickMs = _missionOnTickMs = _screensMs = _screensLateMs = 0.0;
            _screensInside = false;
            _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
            _inState = true;
            __state = Stopwatch.GetTimestamp();
        }

        private static void PostState(long __state)
        {
            _stateMs += (Stopwatch.GetTimestamp() - __state) * MsPerTick;
            _inState = false;
        }

        private static void Pre(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void PostMissionTick(long __state) => _missionTickMs += (Stopwatch.GetTimestamp() - __state) * MsPerTick;

        private static void PostMissionOnTick(long __state) => _missionOnTickMs += (Stopwatch.GetTimestamp() - __state) * MsPerTick;

        private static void PreScreens(out long __state)
        {
            if (_inState) _screensInside = true;
            __state = Stopwatch.GetTimestamp();
        }

        private static void PostScreens(long __state) => _screensMs += (Stopwatch.GetTimestamp() - __state) * MsPerTick;

        private static void PostScreensLate(long __state) => _screensLateMs += (Stopwatch.GetTimestamp() - __state) * MsPerTick;
    }
}
