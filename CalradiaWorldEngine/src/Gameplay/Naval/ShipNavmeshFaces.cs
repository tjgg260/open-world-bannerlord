using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Ship spawns froze the open world for ~4 s. A MissionShip's deck navmesh is imported as one block of faces with
    /// 50 dynamic face ids (Mission.GetNextDynamicNavMeshIdStart), and MissionShip.SetAbilityOfFaces switches all 49 of
    /// them, twice (AttachDynamicNavmeshFromMachines, then MissionObject.OnInit), plus the conditional id: ~99 calls of
    /// Scene.SetAbilityOfFacesWithId. Each call walks every navmesh face of the scene -- 3.5M on the War Sails world,
    /// 20-40 ms a call -- although the ship's faces are a few hundred, most of the ids have none.
    ///
    /// Here, while a ship is spawned (<see cref="Tracking"/>), the face block an ImportNavigationMeshPrefab call adds is
    /// recorded (faces are appended: the block is [count before, count after)) and indexed by face id. Later calls of
    /// SetAbilityOfFacesWithId for an id of a recorded block switch just those faces by index
    /// (Scene.SetAbilityOfFaceWithIndex, island indices updated once on the last face) and skip the scene-wide walk; an
    /// id with no faces returns 0 at once. A block is checked against the face ids before each use and dropped if the
    /// navmesh moved under it (the original call runs then). A ship's block is released when the ship is removed
    /// (naval_release_ship_navmesh): after MissionShip.OnRemoved, whose MissionObject.OnRemoved switched its 50 ids off
    /// through this fast path -- the last calls that name them (dynamic ids are never handed out twice in a mission,
    /// Mission.GetNextDynamicNavMeshIdStart; the pool takes only fresh imports). Calls are counted and timed either way
    /// (<see cref="Calls"/>, <see cref="Ms"/>); the test argument "navalfacefix0" keeps the original path (profiling).
    /// </summary>
    internal static class ShipNavmeshFaces
    {
        private sealed class Block
        {
            public int Shift, First, End;
            public readonly Dictionary<int, List<int>> FacesById = new Dictionary<int, List<int>>();
        }

        private static readonly List<Block> Blocks = new List<Block>();
        private static bool _applied;
        private static int _countBefore;

        /// <summary>Set around a ship spawn: imports in that window are ship navmeshes.</summary>
        public static bool Tracking;

        public static bool FastPath = true;
        /// <summary>Ids switched scene-wide (not in a recorded block) during ship spawns: what is left of the walks.</summary>
        public static readonly List<int> SlowIds = new List<int>();
        public static int Calls, FastCalls, Imports, Released;
        /// <summary>The calls that walked the navmesh, by settlement (R-121 D039; logged by NativeSettlementLoader).</summary>
        public static readonly FaceWalkTally Walks = new FaceWalkTally();
        public static bool Applied => _applied;
        private static AccessTools.FieldRef<TaleWorlds.MountAndBlade.MissionObject, int> _idStart;
        public static double Ms, ImportMs;
        private static readonly Stopwatch Watch = new Stopwatch();
        private static long _start;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            h.Patch(AccessTools.Method(typeof(Scene), nameof(Scene.ImportNavigationMeshPrefab), new[] { typeof(string), typeof(int) }),
                prefix: new HarmonyMethod(typeof(ShipNavmeshFaces), nameof(ImportPrefix)),
                postfix: new HarmonyMethod(typeof(ShipNavmeshFaces), nameof(ImportPostfix)));
            h.Patch(AccessTools.Method(typeof(Scene), nameof(Scene.SetAbilityOfFacesWithId)),
                prefix: new HarmonyMethod(typeof(ShipNavmeshFaces), nameof(AbilityPrefix)),
                postfix: new HarmonyMethod(typeof(ShipNavmeshFaces), nameof(AbilityPostfix)));
            Type ship = AccessTools.TypeByName("NavalDLC.Missions.Objects.MissionShip");
            MethodInfo removed = ship == null ? null : AccessTools.DeclaredMethod(ship, "OnRemoved", new[] { typeof(int) });
            if (removed != null)
            {
                _idStart = AccessTools.FieldRefAccess<TaleWorlds.MountAndBlade.MissionObject, int>("DynamicNavmeshIdStart");
                h.Patch(removed, postfix: new HarmonyMethod(typeof(ShipNavmeshFaces), nameof(RemovedPostfix)));
            }
            else Log.Info("naval: no MissionShip.OnRemoved; ship navmesh blocks kept to the mission's end");
            Watch.Start();
            Log.Info($"naval: ship navmesh face patch applied (fast path {(FastPath ? "on" : "OFF")})");
        }

        /// <summary>[First, End) face index ranges of the recorded ship blocks (Gameplay/Sieges/NavIslandPatch, sieges
        /// round 3 -- not yet run).</summary>
        public static IEnumerable<(int First, int End)> FaceRanges
        {
            get
            {
                foreach (Block b in Blocks) yield return (b.First, b.End);
            }
        }

        public static void Reset()
        {
            Blocks.Clear();
            Walks.Reset();
            Calls = FastCalls = Imports = Released = 0;
            Ms = ImportMs = 0;
        }

        /// <summary>First face index of the recorded block holding this face id (-1 if none): where
        /// NavmeshScanPatch starts AttachNavigationMeshFaces' walk.</summary>
        public static int FirstFaceOf(int faceGroupId)
        {
            for (int k = Blocks.Count - 1; k >= 0; k--)
            {
                Block b = Blocks[k];
                if (faceGroupId < b.Shift || faceGroupId >= b.Shift + 50 || b.End <= b.First) continue;
                // The native walk starting here must stay inside the array: check the block is still where it was
                // (faces removed below it -- an entity's navmesh going with it -- would leave the index stale).
                Scene scene = TaleWorlds.MountAndBlade.Mission.Current?.Scene;
                if (scene == null || b.End > scene.GetNavMeshFaceCount() || !b.FacesById.ContainsKey(scene.GetIdOfNavMeshFace(b.First)) ||
                    !b.FacesById.ContainsKey(scene.GetIdOfNavMeshFace(b.End - 1)))
                {
                    Log.Info($"naval: navmesh block {b.Shift} moved; attaching walks the whole array again");
                    Blocks.RemoveAt(k);
                    return -1;
                }
                return b.First;
            }
            return -1;
        }

        /// <summary>A ship removed: its block goes (its faces were just switched off; nothing names its ids again).</summary>
        private static void RemovedPostfix(TaleWorlds.MountAndBlade.MissionObject __instance)
        {
            if (!BattleSettings.NavalReleaseShipNavmesh || _idStart == null) return;
            try
            {
                int start = _idStart(__instance);
                int n = start > 0 ? Blocks.RemoveAll(b => b.Shift == start) : 0;
                Released += n;
                if (n > 0) Log.Info($"naval: navmesh block {start} released with its ship ({Blocks.Count} kept, {Released} released this mission)");
            }
            catch (Exception e) { Log.Info($"naval: navmesh block release: {e.GetType().Name}: {e.Message}"); }
        }

        private static void ImportPrefix(Scene __instance, out long __state)
        {
            __state = Watch.ElapsedTicks;
            if (Tracking) _countBefore = __instance.GetNavMeshFaceCount();
        }

        private static void ImportPostfix(Scene __instance, int navMeshGroupShift, long __state)
        {
            Imports++;
            ImportMs += (Watch.ElapsedTicks - __state) * 1000.0 / Stopwatch.Frequency;
            if (!Tracking) return;
            int end = __instance.GetNavMeshFaceCount();
            var b = new Block { Shift = navMeshGroupShift, First = _countBefore, End = end };
            for (int i = b.First; i < b.End; i++)
            {
                int id = __instance.GetIdOfNavMeshFace(i);
                if (!b.FacesById.TryGetValue(id, out List<int> list)) b.FacesById[id] = list = new List<int>();
                list.Add(i);
            }
            Blocks.RemoveAll(o => o.Shift == b.Shift);
            Blocks.Add(b);
            Log.Info($"naval: navmesh block for ids {b.Shift}..{b.Shift + 49}: faces {b.First}..{b.End - 1} ({b.End - b.First}), ids used {string.Join(",", b.FacesById.Keys)}");
        }

        private static bool AbilityPrefix(Scene __instance, int faceGroupId, bool isEnabled, ref int __result, out long __state)
        {
            __state = Watch.ElapsedTicks;
            // A gate of ours and an id no face has (GateFaceRules): 0 faces, as the walk would answer.
            if (GateFaceRules.SkipWalk(BattleSettings.GateNoFaceScan, faceGroupId))
            {
                __result = 0;
                __state = -1;
                Walks.SkippedWalk();
                return false;
            }
            Calls++;
            if (!FastPath) return true;
            for (int k = 0; k < Blocks.Count; k++)
            {
                Block b = Blocks[k];
                if (faceGroupId < b.Shift || faceGroupId >= b.Shift + 50) continue;
                // Still where we left it? (first and last face keep their ids unless faces were removed below them.)
                if (b.End > b.First && (b.End > __instance.GetNavMeshFaceCount() || !b.FacesById.ContainsKey(__instance.GetIdOfNavMeshFace(b.First)) ||
                                        !b.FacesById.ContainsKey(__instance.GetIdOfNavMeshFace(b.End - 1))))
                {
                    Log.Info($"naval: navmesh block {b.Shift} moved; back to the scene-wide call");
                    Blocks.RemoveAt(k);
                    return true;
                }
                FastCalls++;

                if (b.FacesById.TryGetValue(faceGroupId, out List<int> faces))
                {
                    for (int i = 0; i < faces.Count; i++)
                    {
                        __instance.SetAbilityOfFaceWithIndex(faces[i], isEnabled, i == faces.Count - 1);
                    }
                }
                __result = faces?.Count ?? 0;   // as the original: the faces with that id
                return false;
            }
            if (Tracking && SlowIds.Count < 40) SlowIds.Add(faceGroupId);
            return true;
        }

        private static void AbilityPostfix(int faceGroupId, int __result, bool __runOriginal, long __state)
        {
            if (__state < 0) return;
            double ms = (Watch.ElapsedTicks - __state) * 1000.0 / Stopwatch.Frequency;
            Ms += ms;
            if (__runOriginal) Walks.Walked(faceGroupId, __result, ms);
        }
    }
}
