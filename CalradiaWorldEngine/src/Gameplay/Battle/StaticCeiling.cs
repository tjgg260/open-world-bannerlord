using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// TEST ONLY, never a lever (battle_settings diag_static_ceiling=1; G3's big-battle lane, 2026-11-08): prices the whole
    /// static-churn win before any real lever is built. For the measured fight window it stops everything that moves or adds a
    /// static PhysX body every frame, as named by the tracers (runs 20261108_205146 / _213752): the native WindMill and
    /// WaveFloater scripts' ticks (map-wide windmill fans and floating buckets with static bodies) and the settlement loader's
    /// mission tick (streaming and its deferred bodies). Released when the window ends. Run with physx_static_pose_skip=1 for
    /// the no-op poses; the frames against the plain run are the ceiling.
    /// </summary>
    internal static class StaticCeiling
    {
        private static Harmony _harmony;
        private static readonly List<MethodBase> _patched = new List<MethodBase>();
        private static int _skipped;

        public static bool On { get; private set; }

        public static string Start()
        {
            if (On) return "static ceiling: already on";
            On = true;
            _skipped = 0;
            NativeSettlementLoader.DiagHold = true;
            try
            {
                _harmony ??= new Harmony("cwe.diag.static_ceiling");
                var prefix = new HarmonyMethod(typeof(StaticCeiling), nameof(Prefix));
                foreach (string name in new[] { "TaleWorlds.MountAndBlade.WindMill", "TaleWorlds.MountAndBlade.WaveFloater" })
                {
                    Type t = AccessTools.TypeByName(name);
                    if (t == null) continue;
                    foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                                              .Where(m => m.Name.StartsWith("OnTick") && !m.IsAbstract))
                    {
                        _harmony.Patch(m, prefix);
                        _patched.Add(m);
                    }
                }
            }
            catch (Exception e) { return $"static ceiling: patching failed: {e.GetType().Name}: {e.Message} (loader held)"; }
            return $"static ceiling: loader tick held; {_patched.Count} tick methods frozen ({string.Join(", ", _patched.Select(m => m.DeclaringType.Name + "." + m.Name))})";
        }

        public static string Stop()
        {
            if (!On) return null;
            On = false;
            NativeSettlementLoader.DiagHold = false;
            foreach (MethodBase m in _patched)
                try { _harmony.Unpatch(m, HarmonyPatchType.Prefix, _harmony.Id); } catch { }
            _patched.Clear();
            return $"static ceiling: released; {_skipped} mill/floater ticks skipped";
        }

        private static bool Prefix()
        {
            if (!On) return true;
            _skipped++;
            return false;
        }
    }
}
