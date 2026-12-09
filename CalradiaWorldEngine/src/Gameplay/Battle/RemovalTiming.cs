using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// battle_open_parts (diagnostic, G3 11-12): what the agents' removals cost in the seconds after the player fight's end. In 4 of
    /// 5 end-pair arms a 125-166 ms frame came ~0.6 s after the end with no system of ours in it: the ~985 faded men's removals, as
    /// far as the timings say. Timing patches (a first prefix and a last postfix) on native's managed Mission.OnAgentRemoved (the
    /// whole callback: every behaviour's own, the mission's lists) and on every MissionBehavior's declared OnAgentRemoved override,
    /// summed per tick of OpenWorldBattles for 3 s from the end (<see cref="Open"/>), on the main thread. The log line gives the
    /// window's removals, the slowest tick's removals and its time by behaviour. Patched at the mission's start (OpenWorldBattles.AfterStart),
    /// only with the switch on -- never at the main menu: there the compile of a patched method ran MovementOrder's type initializer before
    /// the game was up, and it threw for the whole process (G3 11-12, the (B) runs). Nothing is changed, only timed.
    /// </summary>
    internal static class RemovalTiming
    {
        public static string Status = "not patched";
        private static bool _tried, _on;
        private static int _main = -1;
        private static float _left;
        private static MethodBase _missionCallback;
        private static readonly Dictionary<MethodBase, string> Owner = new Dictionary<MethodBase, string>();
        private static readonly Dictionary<string, double> Tick = new Dictionary<string, double>();
        private static Dictionary<string, double> _worst = new Dictionary<string, double>();
        private static double _tickMs, _worstMs, _allMs;
        private static int _tickN, _worstN, _allN, _ticks;
        private static string _label;

        public static void Apply()
        {
            if (_tried || !BattleSettings.BattleOpenParts) return;
            _tried = true;
            _main = Thread.CurrentThread.ManagedThreadId;
            var sw = Stopwatch.StartNew();
            int patched = 0;
            var failed = new List<string>();
            try
            {
                var h = new Harmony("calradiaworldengine.removaltiming");
                var pre = new HarmonyMethod(typeof(RemovalTiming).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.First };
                var post = new HarmonyMethod(typeof(RemovalTiming).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last };
                var sig = new[] { typeof(Agent), typeof(Agent), typeof(AgentState), typeof(KillingBlow) };
                _missionCallback = typeof(Mission).GetMethod("OnAgentRemoved", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, sig, null);
                var targets = new List<(string, MethodBase)>();
                if (_missionCallback != null) targets.Add(("(the mission's whole callback)", _missionCallback));
                else failed.Add("Mission.OnAgentRemoved (not found)");
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;
                    try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); } catch (Exception) { continue; }
                    foreach (Type t in types)
                    {
                        if (t == null || t.IsAbstract || t.ContainsGenericParameters || !typeof(MissionBehavior).IsAssignableFrom(t)) continue;
                        MethodInfo m = t.GetMethod("OnAgentRemoved", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, sig, null);
                        if (m != null && !m.IsAbstract) targets.Add((t.Name, m));
                    }
                }
                foreach ((string name, MethodBase m) in targets)
                {
                    try
                    {
                        Owner[m] = name;
                        h.Patch(m, prefix: pre, postfix: post);
                        patched++;
                    }
                    catch (Exception e)
                    {
                        failed.Add($"{name}: {e.GetType().Name}");
                    }
                }
                Status = $"{patched} OnAgentRemoved methods patched in {sw.Elapsed.TotalMilliseconds:F0} ms" + (failed.Count > 0 ? $"; not: {string.Join(", ", failed.Take(8))}" : "");
            }
            catch (Exception e)
            {
                Status = $"failed: {e.GetType().Name}: {e.Message}";
            }
            Log.Info($"removal timing (battle_open_parts): {Status}");
        }

        /// <summary>The window opens (OpenWorldBattles.EndPlayerFight, under battle_open_parts).</summary>
        public static void Open(string label, float seconds)
        {
            if (Owner.Count == 0) return;
            _on = true; _left = seconds; _label = label;
            Tick.Clear(); _worst = new Dictionary<string, double>();
            _tickMs = _worstMs = _allMs = 0.0; _tickN = _worstN = _allN = _ticks = 0;
        }

        /// <summary>Once a tick of OpenWorldBattles: the tick's sums kept if it is the window's slowest; the line at the window's end.</summary>
        public static void OnTick(float dt)
        {
            if (!_on) return;
            _ticks++;
            _allMs += _tickMs; _allN += _tickN;
            if (_tickMs > _worstMs) { _worstMs = _tickMs; _worstN = _tickN; _worst = new Dictionary<string, double>(Tick); }
            Tick.Clear(); _tickMs = 0.0; _tickN = 0;
            if ((_left -= dt) > 0f) return;
            _on = false;
            string by = string.Join(", ", _worst.Where(kv => kv.Key != "(the mission's whole callback)").OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} {kv.Value:F1}"));
            Log.Info($"removal timing: {_label} -- {_allN} agents removed in {_ticks} ticks, the managed callbacks {_allMs:F1} ms in all; " +
                     $"the slowest tick: {_worstN} removals, {_worstMs:F1} ms (by behaviour, the top: {(by.Length > 0 ? by : "none")})");
        }

        private static void Pre(out long __state)
        {
            __state = _on ? Stopwatch.GetTimestamp() : 0L;
        }

        private static void Post(long __state, MethodBase __originalMethod)
        {
            if (__state == 0L || !_on || Thread.CurrentThread.ManagedThreadId != _main) return;
            double ms = (Stopwatch.GetTimestamp() - __state) * 1000.0 / Stopwatch.Frequency;
            if (!Owner.TryGetValue(__originalMethod, out string name)) return;
            if (ReferenceEquals(__originalMethod, _missionCallback)) { _tickMs += ms; _tickN++; }
            Tick.TryGetValue(name, out double v);
            Tick[name] = v + ms;
        }
    }
}
