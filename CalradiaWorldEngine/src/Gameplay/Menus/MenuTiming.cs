using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// battle_open_parts (diagnostic, G3 11-12): what a menu's first showing over the world spends. Every big-fight run has the
    /// encounter menu at the fight's end costing OpenWorldMenuView 180-215 ms in one frame the first time, ~1 ms the second time
    /// (run 20261111_221944: 215 ms, then 1 ms 2.4 min later; the one-view encounter_meeting 38 ms): a first-time cost.
    /// Timing patches (a first prefix and a last postfix) on the menu views' own steps (every MenuView subclass's declared
    /// OnInitialize / OnActivate / OnFrameTick / OnResume), native's movie load (GauntletLayer.LoadMovie), its sprite category
    /// loads (SpriteCategory.Load) and its prefab loads (WidgetFactory.GetCustomType), summed only while OpenWorldMenuView shows a
    /// menu and ticks it the first time (On), on the main thread. Patched at the mission screen's start, only with the switch on --
    /// never at the main menu (see RemovalTiming); nothing is changed, only timed.
    /// </summary>
    internal static class MenuTiming
    {
        public static bool On;
        public static string Status = "not patched";
        private static bool _tried;
        private static int _main = -1;
        private static readonly Dictionary<MethodBase, int> Bucket = new Dictionary<MethodBase, int>();
        private static readonly List<string> Names = new List<string>();
        private static double[] _ms = new double[0];
        private static int[] _calls = new int[0];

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
                var h = new Harmony("calradiaworldengine.menutiming");
                var pre = new HarmonyMethod(typeof(MenuTiming).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.First };
                var post = new HarmonyMethod(typeof(MenuTiming).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last };
                var targets = new List<(string Name, MethodInfo M)>();
                void Add(string typeName, string method, string label)
                {
                    Type t = AccessTools.TypeByName(typeName);
                    if (t == null) { failed.Add(label + " (no type)"); return; }
                    var ms = AccessTools.GetDeclaredMethods(t).Where(m => m.Name == method && !m.IsAbstract && !m.ContainsGenericParameters).ToList();
                    if (ms.Count == 0) { failed.Add(label + " (no method)"); return; }
                    foreach (MethodInfo m in ms) targets.Add((ms.Count > 1 ? $"{label} ({m.GetParameters().Length} args)" : label, m));
                }
                Add("TaleWorlds.Engine.GauntletUI.GauntletLayer", "LoadMovie", "GauntletLayer.LoadMovie");
                Add("TaleWorlds.TwoDimension.SpriteCategory", "Load", "SpriteCategory.Load");
                Add("TaleWorlds.GauntletUI.PrefabSystem.WidgetFactory", "GetCustomType", "WidgetFactory.GetCustomType (a prefab)");
                Type menuView = AccessTools.TypeByName("SandBox.View.Menu.MenuView");
                if (menuView == null) failed.Add("MenuView (no type)");
                // G3 11-12 (the end frame's 115 ms): what GauntletMenuBaseView.OnActivate's 19.5 ms is -- the menu's view model refreshed, each
                // option's conditions (the encounter menu's own callbacks and every other menu behaviour's), the menu's init.
                int menuCallbacks = 0;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string an = a.GetName().Name;
                    bool campaign = an == "TaleWorlds.CampaignSystem" || an == "TaleWorlds.CampaignSystem.ViewModelCollection" || an == "SandBox";
                    if (menuView == null && !campaign) continue;
                    Type[] types;
                    try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); } catch (Exception) { continue; }
                    foreach (Type t in types)
                    {
                        if (t == null || t.IsAbstract || t.ContainsGenericParameters) continue;
                        if (menuView != null && menuView.IsAssignableFrom(t))
                        {
                            foreach (string method in new[] { "OnInitialize", "OnActivate", "OnFrameTick", "OnResume" })
                                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => x.Name == method && !x.IsAbstract))
                                    targets.Add(($"{t.Name}.{method}", m));
                        }
                        if (!campaign) continue;
                        if (t.Name == "GameMenuVM")
                            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => x.Name.StartsWith("Refresh") && !x.IsAbstract && !x.ContainsGenericParameters))
                                targets.Add(($"GameMenuVM.{m.Name}", m));
                        else if (t.Name == "GameMenuItemVM")
                            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => x.Name.StartsWith("Refresh") && !x.IsAbstract && !x.ContainsGenericParameters))
                                targets.Add(($"GameMenuItemVM.{m.Name}", m));
                        else if (t.Name == "GameMenuOption")
                            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => x.Name == "GetConditionsHold" && !x.IsAbstract))
                                targets.Add(("GameMenuOption.GetConditionsHold (each option's conditions)", m));
                        else if (t.Name == "EncounterGameMenuBehavior")
                            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => !x.IsAbstract && !x.ContainsGenericParameters &&
                                     (x.Name.Contains("condition") || x.Name.Contains("on_init"))))
                            {
                                targets.Add((m.Name.Contains("on_init") ? "EncounterGameMenuBehavior's menu inits" : "EncounterGameMenuBehavior's option conditions", m));
                                menuCallbacks++;
                            }
                        foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t).Where(x => x.Name == "RefreshMenuOptions" && !x.IsAbstract && !x.ContainsGenericParameters))
                            targets.Add(($"{t.Name}.RefreshMenuOptions", m));
                    }
                }
                if (menuCallbacks == 0) failed.Add("EncounterGameMenuBehavior's callbacks (none found)");
                foreach ((string name, MethodInfo m) in targets)
                {
                    try
                    {
                        int index = Names.IndexOf(name);
                        if (index < 0) { index = Names.Count; Names.Add(name); }
                        Bucket[m] = index;
                        h.Patch(m, prefix: pre, postfix: post);
                        patched++;
                    }
                    catch (Exception e)
                    {
                        failed.Add($"{name}: {e.GetType().Name}");
                    }
                }
                _ms = new double[Names.Count];
                _calls = new int[Names.Count];
                Status = $"{patched} methods in {Names.Count} groups patched in {sw.Elapsed.TotalMilliseconds:F0} ms" +
                         (failed.Count > 0 ? $"; not: {string.Join(", ", failed)}" : "");
            }
            catch (Exception e)
            {
                Status = $"failed: {e.GetType().Name}: {e.Message}";
            }
            Log.Info($"menu timing (battle_open_parts): {Status}");
        }

        private static void Pre(out long __state)
        {
            __state = On ? Stopwatch.GetTimestamp() : 0L;
        }

        private static void Post(long __state, MethodBase __originalMethod)
        {
            if (__state == 0L || !On || Thread.CurrentThread.ManagedThreadId != _main) return;
            if (!Bucket.TryGetValue(__originalMethod, out int i) || i >= _ms.Length) return;
            _ms[i] += (Stopwatch.GetTimestamp() - __state) * 1000.0 / Stopwatch.Frequency;
            _calls[i]++;
        }

        /// <summary>The sums since the last take, as "name ms (calls)" (nested calls inside their callers'); then cleared.</summary>
        public static string Take()
        {
            if (_ms.Length == 0) return "";
            var parts = new List<string>();
            for (int i = 0; i < _ms.Length; i++)
            {
                if (_calls[i] > 0) parts.Add($"{Names[i]} {_ms[i]:F1} ms ({_calls[i]})");
                _ms[i] = 0.0;
                _calls[i] = 0;
            }
            return parts.Count == 0 ? "" : " [inside: " + string.Join(", ", parts) + "]";
        }
    }
}
