using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Native siege code assumes the scene holds one settlement. In the open world every settlement in stream range
    /// has live gates and wall segments, and many share tags (battle_set, outer_gate, archer_position ...). Two scopes:
    ///
    /// * <see cref="Narrow"/> -- while the siege is being set up (team AI constructors, deployment points and engines
    ///   starting, the engine auto-deployer), the mission's object lists hold only this settlement's objects, and
    ///   scene-wide tag queries (Scene.Find*WithTag) return only entities within its reach. Everything native
    ///   captures at setup is then this settlement's. Lists are restored exactly afterwards.
    /// * <see cref="Inside"/> -- for the whole assault: "inside the castle" is navmesh face id % 10 == 1 to native AI,
    ///   but the world navmesh holds every settlement's faces under id 0. An agent standing on an id-0 face within the
    ///   besieged settlement's walled interior reads as id 1 (Agent.GetCurrentNavigationFaceId and
    ///   Formation.CountUnitsOnNavMeshIDMod10). Proper fix: bake the authored interior ids (GAMEPLAY_PLAN, Phase 2).
    /// </summary>
    public static class SiegeScope
    {
        private static Harmony _harmony;
        internal static Harmony Harmony => _harmony;
        private static bool _narrow;
        private static Vec2 _centre;
        private static float _reach;
        public static int TagQueriesFiltered { get; private set; }
        public static int TagResultsDropped { get; private set; }
        /// <summary>Time spent in scene-wide tag queries while narrowed (native query + filter).</summary>
        public static double TagQueryMs { get; private set; }
        [ThreadStatic] private static long _tagStart;

        private static readonly HashSet<UIntPtr> _hidden = new HashSet<UIntPtr>();

        /// <summary>A peacetime root a siege layer replaces: neither its mission objects nor its tags answer while narrowed.</summary>
        public static void Hide(GameEntity root) => _hidden.Add(root.Pointer);

        public static void ClearHidden() => _hidden.Clear();

        private static bool IsHidden(WeakGameEntity e)
        {
            if (_hidden.Count == 0) return false;
            for (WeakGameEntity p = e; p.IsValid; p = p.Parent)
            {
                if (_hidden.Contains(p.Pointer)) return true;
            }
            return false;
        }

        /// <summary>The castle-interior override is on -- for the open-world mission that set it, only.</summary>
        public static bool InsideActive { get; private set; }
        private static Mission _insideMission;
        internal static readonly bool WorldStateInsideMission = WorldStatics.Register("SiegeScope._insideMission", () => _insideMission = null, () => _insideMission != null ? 1 : 0);
        private static Vec2 _insideCentre;
        private static float _insideRadius;
        public static int InsideOverrides;

        public static void Patch()
        {
            if (_harmony != null) return;
            try
            {
                _harmony = new Harmony("calradiaworldengine.sieges");
                Patch(typeof(Scene), "FindEntitiesWithTag", nameof(PostEntities), nameof(PreTag));
                Patch(typeof(Scene), "FindWeakEntitiesWithTag", nameof(PostWeakEntities), nameof(PreTag));
                Patch(typeof(Scene), "FindEntityWithTag", nameof(PostEntity));
                Patch(typeof(Scene), "FindWeakEntityWithTag", nameof(PostWeakEntity));
                Patch(typeof(Agent), "GetCurrentNavigationFaceId", nameof(PostFaceId));
                Patch(typeof(Formation), "CountUnitsOnNavMeshIDMod10", nameof(PostCountMod10));
                Log.Info("sieges: Harmony patches applied (tag queries, inside-castle face id)");
            }
            catch (Exception e)
            {
                Log.Info($"sieges: Harmony patching failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Patch(Type type, string method, string postfix, string prefix = null)
        {
            MethodInfo target = type.GetMethods(BindingFlags.Instance | BindingFlags.Public).First(m => m.Name == method && m.GetParameters().Length ==
                (method == "CountUnitsOnNavMeshIDMod10" ? 2 : method == "GetCurrentNavigationFaceId" ? 0 : 1) &&
                (method == "GetCurrentNavigationFaceId" || method == "CountUnitsOnNavMeshIDMod10" || m.GetParameters()[0].ParameterType == typeof(string)));
            _harmony.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(SiegeScope).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)),
                           postfix: new HarmonyMethod(typeof(SiegeScope).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ---- Narrow ------------------------------------------------------------------------------------------------

        /// <summary>For the duration of the returned scope, the mission's object lists and tag queries see only
        /// objects within reach of centre.</summary>
        public static IDisposable Narrow(Mission mission, Vec2 centre, float reach) => new NarrowScope(mission, centre, reach);

        private sealed class NarrowScope : IDisposable
        {
            private readonly List<MissionObject> _all, _active;
            private readonly List<MissionObject> _allSaved, _activeSaved;

            public NarrowScope(Mission mission, Vec2 centre, float reach)
            {
                var bf = BindingFlags.Instance | BindingFlags.NonPublic;
                _all = (List<MissionObject>)typeof(Mission).GetField("_missionObjects", bf).GetValue(mission);
                _active = (List<MissionObject>)typeof(Mission).GetField("_activeMissionObjects", bf).GetValue(mission);
                _allSaved = _all.ToList();
                _activeSaved = _active.ToList();
                bool Keep(MissionObject o)
                {
                    try { return o.GameEntity.IsValid && (o.GameEntity.GlobalPosition.AsVec2 - centre).Length <= reach && !IsHidden(o.GameEntity); }
                    catch (Exception) { return false; }
                }
                _all.RemoveAll(o => !Keep(o));
                _active.RemoveAll(o => !Keep(o));
                _centre = centre;
                _reach = reach;
                _narrow = true;
                Log.Info($"sieges: narrowed to ({centre.x:F0},{centre.y:F0}) r {reach:F0} m -- mission objects {_allSaved.Count} -> {_all.Count}, active {_activeSaved.Count} -> {_active.Count}");
            }

            public void Dispose()
            {
                _narrow = false;
                // Objects created inside the scope (spawned engines, ...) are kept, after the restored ones.
                var savedAll = new HashSet<MissionObject>(_allSaved);
                var savedActive = new HashSet<MissionObject>(_activeSaved);
                var nowActive = new HashSet<MissionObject>(_active);
                var addedAll = _all.Where(o => !savedAll.Contains(o)).ToList();
                var addedActive = _active.Where(o => !savedActive.Contains(o)).ToList();
                var removedActive = new HashSet<MissionObject>(_activeSaved.Where(o => !nowActive.Contains(o) && InReach(o)));
                _all.Clear();
                _all.AddRange(_allSaved);
                _all.AddRange(addedAll);
                _active.Clear();
                _active.AddRange(_activeSaved.Where(o => !removedActive.Contains(o)));   // deactivated in scope stay so
                _active.AddRange(addedActive);
            }

            private static bool InReach(MissionObject o)
            {
                try { return o.GameEntity.IsValid && (o.GameEntity.GlobalPosition.AsVec2 - _centre).Length <= _reach; }
                catch (Exception) { return false; }
            }
        }

        private static bool InScope(Vec3 p) => (p.AsVec2 - _centre).Length <= _reach;

        private static void PreTag()
        {
            if (_narrow) _tagStart = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        private static void TagDone() => TagQueryMs += (System.Diagnostics.Stopwatch.GetTimestamp() - _tagStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        private static void PostEntities(ref IEnumerable<GameEntity> __result)
        {
            if (!_narrow || __result == null) return;
            var all = __result.ToList();
            var kept = all.Where(e => e != null && InScope(e.GlobalPosition) && !IsHidden(e.WeakEntity)).ToList();
            TagQueriesFiltered++;
            TagResultsDropped += all.Count - kept.Count;
            __result = kept;
            TagDone();
        }

        private static void PostWeakEntities(ref IEnumerable<WeakGameEntity> __result)
        {
            if (!_narrow || __result == null) return;
            var all = __result.ToList();
            var kept = all.Where(e => e.IsValid && InScope(e.GlobalPosition) && !IsHidden(e)).ToList();
            TagQueriesFiltered++;
            TagResultsDropped += all.Count - kept.Count;
            __result = kept;
            TagDone();
        }

        private static void PostEntity(Scene __instance, string tag, ref GameEntity __result)
        {
            if (!_narrow || (__result != null && InScope(__result.GlobalPosition))) return;
            __result = __instance.FindEntitiesWithTag(tag).FirstOrDefault();   // already filtered (patched)
        }

        private static void PostWeakEntity(Scene __instance, string tag, ref WeakGameEntity __result)
        {
            if (!_narrow || (__result.IsValid && InScope(__result.GlobalPosition))) return;
            __result = __instance.FindWeakEntitiesWithTag(tag).FirstOrDefault();
        }

        // ---- Inside the castle -------------------------------------------------------------------------------------

        /// <summary>The circle stands in for "inside" ids only where the world has none near the settlement (worlds before the
        /// bake kept the authored interior ids: every settlement face was id 0). Builds 24-29 keep them, and the circle then
        /// counted men at town_V1's wall foot as inside -- 138-144 per attacking formation, lanes read as taken, the ladders
        /// left for a charge (run 20261021_094039).</summary>
        public static bool RadiusOverride { get; private set; }
        private static int _mainThread;

        public static void SetInside(Vec2 centre, float radius, bool radiusOverride)
        {
            RadiusOverride = radiusOverride;
            _mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            _insideMission = Mission.Current;
            _insideCentre = centre;
            _insideRadius = radius;
            InsideActive = true;
        }

        public static void ClearInside()
        {
            InsideActive = false;
            _insideMission = null;
        }

        /// <summary>Every bit of static siege state back to rest: the castle-interior override, the hidden peacetime
        /// roots, the narrowed scope, the reachability exemption. Called when the open world's mission ends or a
        /// siege behaviour leaves it, so nothing carries into a later mission (a native siege above all).</summary>
        public static void ResetAll()
        {
            ClearInside();
            ClearHidden();
            _narrow = false;
            ReachabilityGuard.Exempt = null;
            LadderFaceGate.LaddersDue = false;
        }

        /// <summary>The override applies in the mission that set it (the open world), never in any other.</summary>
        private static bool InsideHere => InsideActive && _insideMission != null && Mission.Current == _insideMission;

        /// <summary>Whether a point is inside the besieged settlement's walls, by the scope's circle.</summary>
        public static bool IsInside(Vec2 p) => InsideHere && (p - _insideCentre).Length <= _insideRadius;

        /// <summary>Runs on the parallel agent tick (Mission.AgentTickMT > CommonAIComponent.CanPanic), every agent every
        /// tick: no allocation here or in IsInside (static reads, struct maths, one native position read).</summary>
        private static void PostFaceId(Agent __instance, ref int __result)
        {
            if (!InsideHere || !RadiusOverride || __result % 10 == 1 || __result >= 100) return;
            if (IsInside(__instance.Position.AsVec2))
            {
                __result = 1;
                System.Threading.Interlocked.Increment(ref InsideOverrides);   // (the parallel agent tick: AgentTickMT > CanPanic)
            }
        }

        private static void PostCountMod10(Formation __instance, int navMeshID, bool includeOnlyPositionedUnits, ref int __result)
        {
            if (!InsideHere || navMeshID != 1) return;
            if (!RadiusOverride)
            {
                // The world's own ids, each unit's face looked up at its position (its cached face lies at the wall foot:
                // the wall walk above, id 1). Main thread only (the lookup); elsewhere native's count stands.
                if (System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread) return;
                int exact = 0;
                __instance.ApplyActionOnEachUnit(a => { if (SiegeAssault.IsInside(a)) exact++; });
                if (!includeOnlyPositionedUnits) foreach (Agent d in __instance.DetachedUnits) if (SiegeAssault.IsInside(d)) exact++;
                __result = exact;
                return;
            }
            int n = 0;
            __instance.ApplyActionOnEachUnit(a =>
            {
                if (IsInside(a.Position.AsVec2)) n++;
            });
            __result = Math.Max(__result, n);
        }
    }
}
