using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Which navmesh / path API calls the siege set-up and its first seconds spend their time in (integration runs on world
    /// builds 24-29: "defenders' tactic and AddTeamAI" 10-11 s, assault frames 550-750 ms; the HANG sampler ends in native
    /// path code entered from managed code it cannot name). Timed while <see cref="Active"/>: each candidate API's calls and
    /// inclusive time, and for 1 call in 32 the managed callers above it. Patched at the first assault; off by default
    /// (siege_call_profile=1).
    /// </summary>
    internal static class SiegeCallProfile
    {
        public static bool Active;
        private static bool _patched;
        private static readonly Dictionary<string, (long Calls, long Ticks, long Worst)> Stats = new Dictionary<string, (long, long, long)>();
        private static readonly Dictionary<string, Dictionary<string, int>> Callers = new Dictionary<string, Dictionary<string, int>>();
        private static readonly Dictionary<MethodBase, string> Names = new Dictionary<MethodBase, string>();

        private static readonly (Type Type, string[] Methods)[] Targets =
        {
            (typeof(Mission), new[] { "IsFormationUnitPositionAvailable", "GetBestSlopeTowardsDirection", "GetBestSlopeAngleHeightPosForDefending",
                                      "GetAlternatePositionForNavmeshlessOrOutOfBoundsPosition", "GetClosestFleePositionForFormation", "GetStraightPathToTarget",
                                      "IsPositionInsideBoundaries", "GetNavMeshFaceIndex" }),
            (typeof(Scene), new[] { "GetPathDistanceBetweenPositions", "GetPathDistanceBetweenAIFaces", "GetPathBetweenAIFaces", "DoesPathExistBetweenPositions",
                                    "DoesPathExistBetweenFaces", "GetNavMeshFaceIndex", "GetLastPointOnNavigationMeshFromPositionToDestination",
                                    "GetLastPointOnNavigationMeshFromWorldPositionToDestination", "IsLineToPointClear", "GetNavigationMeshForPosition",
                                    "GetNearestNavigationMeshForPosition", "GetLastPositionOnNavMeshFaceForPointAndDirection", "SetAbilityOfFacesWithId",
                                    "IsAnyFaceWithId", "GetGroundHeightAtPosition", "RayCastForClosestEntityOrTerrain" }),
            (typeof(Agent), new[] { "GetPathDistanceToPoint", "HasPathThroughNavigationFaceIdFromDirection", "HasPathThroughNavigationFacesIDFromDirection" }),
            (typeof(WorldPosition), new[] { "GetNavMeshZ", "GetGroundVec3", "GetGroundZ", "GetNavMesh" }),
            (typeof(Formation), new[] { "SetMovementOrder", "SetPositioning", "FormAttackEntityDetachment", "Tick" }),
            // The field AI's own cost (Gameplay/Battle/FieldTeamAI).
            (typeof(Team), new[] { "Tick" }),
            (typeof(TeamAIComponent), new[] { "Tick" }),
            (typeof(FormationAI), new[] { "Tick" }),
        };

        public static void PatchOnce()
        {
            if (_patched || !BattleSettings.SiegeCallProfile) return;   // (the siege patches' Harmony, or its own in a field fight before any siege)
            _patched = true;
            Harmony h = SiegeScope.Harmony ?? new Harmony("calradiaworldengine.callprofile");
            var pre = new HarmonyMethod(typeof(SiegeCallProfile).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic));
            var post = new HarmonyMethod(typeof(SiegeCallProfile).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic));
            int n = 0;
            var failed = new List<string>();
            foreach ((Type type, string[] methods) in Targets)
            {
                foreach (MethodInfo m in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                             .Where(m => methods.Contains(m.Name) && !m.IsAbstract && !m.ContainsGenericParameters))
                {
                    try
                    {
                        h.Patch(m, prefix: pre, postfix: post);
                        Names[m] = $"{type.Name}.{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})";
                        n++;
                    }
                    catch (Exception e)
                    {
                        failed.Add($"{type.Name}.{m.Name}: {e.GetType().Name}");
                    }
                }
            }
            Log.Info($"siege call profile: {n} navmesh / path APIs timed{(failed.Count > 0 ? $" ({failed.Count} not: {string.Join("; ", failed.Take(4))})" : "")}");
        }

        private static void Pre(out long __state) => __state = Active ? Stopwatch.GetTimestamp() : 0;

        private static void Post(long __state, MethodBase __originalMethod)
        {
            if (__state == 0 || !Active) return;
            long t = Stopwatch.GetTimestamp() - __state;
            if (!Names.TryGetValue(__originalMethod, out string name)) name = __originalMethod.Name;
            lock (Stats)
            {
                Stats.TryGetValue(name, out var s);
                Stats[name] = (s.Calls + 1, s.Ticks + t, Math.Max(s.Worst, t));
                if ((s.Calls & 31) == 0 && t * 1000 / Stopwatch.Frequency >= 1)
                {
                    string chain = string.Join(" < ", new StackTrace(2, false).GetFrames()?.Select(f => f.GetMethod())
                        .Where(mb => mb != null && mb.DeclaringType != typeof(SiegeCallProfile) && !mb.Name.StartsWith("DMD<"))
                        .Take(4).Select(mb => $"{mb.DeclaringType?.Name}.{mb.Name}") ?? Enumerable.Empty<string>());
                    if (!Callers.TryGetValue(name, out var c)) Callers[name] = c = new Dictionary<string, int>();
                    c.TryGetValue(chain, out int k);
                    c[chain] = k + 1;
                }
            }
        }

        public static void Start()
        {
            lock (Stats) { Stats.Clear(); Callers.Clear(); }
            Active = _patched;
        }

        /// <summary>The top APIs by total time since <see cref="Start"/>, with their commonest slow callers; then stops.</summary>
        public static void Report(string when, bool stop)
        {
            if (!_patched) return;
            List<string> lines;
            lock (Stats)
            {
                double ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
                lines = Stats.OrderByDescending(kv => kv.Value.Ticks).Take(8).Select(kv =>
                    $"{kv.Key}: {kv.Value.Calls} calls, {ms(kv.Value.Ticks):F0} ms, worst {ms(kv.Value.Worst):F1} ms" +
                    (Callers.TryGetValue(kv.Key, out var c) && c.Count > 0
                        ? " -- from " + string.Join(" | ", c.OrderByDescending(x => x.Value).Take(2).Select(x => $"{x.Value}x {x.Key}"))
                        : "")).ToList();
            }
            Log.Info($"siege call profile ({when}): " + (lines.Count > 0 ? string.Join("; ", lines) : "no timed calls"));
            if (stop) Active = false;
            else Start();
        }
    }
}
