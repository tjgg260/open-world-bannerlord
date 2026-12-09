using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>HOTFIX row 51 (switch defer_anim_patches): the patch groups that touch agents, missions and animations, applied
    /// once at the first OnAfterGameInitializationFinished instead of at OnSubModuleLoad.
    ///
    /// Native ActionIndexCache is a struct whose ~220 static fields (act_inventory_idle among them) are all built in one type
    /// initialiser by MBAnimation.GetActionCodeWithName. If that initialiser runs before the engine has loaded its action
    /// types, every one of them is -1 for the whole session, and the inventory preview and character creation show the raw
    /// bind pose, lying sideways. It is a beforefieldinit type, so it can run when any method that reads one of its fields is
    /// compiled; Harmony compiles each patched method's body at the patch, so patching at load can run it.
    ///
    /// With the switch off every step runs at load, in its place, exactly as 0.1.2 did. Either way the first
    /// OnAfterGameInitializationFinished logs "anim cache": native's cached act_inventory_idle against a live lookup;
    /// cached -1 with a live index >= 0 means the cache was built too early.</summary>
    public static class DeferredPatches
    {
        private static readonly List<KeyValuePair<string, Action>> Steps = new List<KeyValuePair<string, Action>>();
        private static bool _done;

        /// <summary>A start-up step: kept for after the game's initialisation (defer_anim_patches=1), or run now.</summary>
        public static void AtLoad(string name, Action step)
        {
            if (BattleSettings.DeferAnimPatches && !_done) Steps.Add(new KeyValuePair<string, Action>(name, step));
            else SystemGuard.Start(step);
        }

        /// <summary>SubModule.OnAfterGameInitializationFinished: the kept steps, once per process, each in its own try.</summary>
        public static void RunOnce()
        {
            if (_done) return;
            _done = true;
            int ok = 0, failed = 0;
            foreach (KeyValuePair<string, Action> s in Steps)
            {
                try { s.Value(); ok++; }
                catch (Exception e)
                {
                    failed++;
                    TaleWorlds.Library.Debug.Print($"[CWE] deferred patch group {s.Key} failed: {e}");
                    Log.Info($"defer_anim_patches: {s.Key} failed -- {e}");
                }
            }
            if (Steps.Count > 0) Log.Info($"defer_anim_patches: {ok} patch groups applied after the game's initialisation ({failed} failed)");
            Steps.Clear();
            LogAnimCache("first game initialised", withCache: true);
        }

        /// <summary>One log line: the engine's live index for act_inventory_idle (and, after the load, native's cached one).
        /// The live lookup goes through MBAPI.IMBAnimation by reflection: MBAnimation.GetActionCodeWithName reads
        /// ActionIndexCache.act_none, which would itself run the initialiser this is about.</summary>
        public static void LogAnimCache(string when, bool withCache)
        {
            try
            {
                string line = $"anim cache ({when}, defer_anim_patches {(BattleSettings.DeferAnimPatches ? 1 : 0)}): act_inventory_idle live {LiveIndex("act_inventory_idle")}";
                if (withCache) line += $", native cache {CachedInventoryIdle()}";
                Log.Info(line);
            }
            catch (Exception e) { Log.Info($"anim cache ({when}): not read ({e.GetType().Name}: {e.Message})"); }
        }

        private static object _api;
        private static MethodInfo _lookup;

        private static int LiveIndex(string name)
        {
            if (_lookup == null)
            {
                Type mbapi = typeof(Mission).Assembly.GetType("TaleWorlds.MountAndBlade.MBAPI");
                FieldInfo f = mbapi?.GetField("IMBAnimation", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                _api = f?.GetValue(null);
                if (_api == null) return -2;   // the engine's interface isn't set yet
                _lookup = f.FieldType.GetMethod("GetActionCodeWithName");
                if (_lookup == null) return -3;
            }
            return (int)_lookup.Invoke(_api, new object[] { name });
        }

        /// <summary>Its own method, never inlined: only this one reads native ActionIndexCache's fields.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int CachedInventoryIdle() => ActionIndexCache.act_inventory_idle.Index;
    }
}
