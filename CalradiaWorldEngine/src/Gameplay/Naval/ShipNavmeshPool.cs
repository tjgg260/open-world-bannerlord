using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// A ship's deck navmesh import (Scene.ImportNavigationMeshPrefab -> native load_nav_mesh_prefab 0x4c6710) costs
    /// 0.7-0.85 s on the War Sails world: after merging the prefab's ~100 faces it recomputes every face of the scene
    /// (0x3fd850 walks all 3.5M faces) and its merge (0x3fea30) does more scene-wide work. That cannot be split across
    /// frames, so it is done ahead: Preload imports a deck navmesh at a dynamic id block of its own
    /// (Mission.GetNextDynamicNavMeshIdStart) and switches its faces off; a ship spawned later with that navmesh takes
    /// the block (Harmony prefix on MissionShip.AttachDynamicNavmeshToEntity: DynamicNavmeshIdStart = the block, then the
    /// method's own attaching -- AttachDynamicNavmeshFromMachines -- without the import). The faces wait unattached at
    /// the prefab's local coordinates (the world's corner), switched off, until a ship attaches them.
    /// </summary>
    internal static class ShipNavmeshPool
    {
        private static readonly Dictionary<string, Queue<int>> Blocks = new Dictionary<string, Queue<int>>();
        /// <summary>The mission the blocks were imported into: a block's id range means nothing in another mission
        /// (dynamic ids restart), so blocks left over (a prewarmed hull never spawned) are dropped, never taken there.</summary>
        private static readonly WeakReference<Mission> BlocksFor = new WeakReference<Mission>(null);
        private static AccessTools.FieldRef<MissionObject, int> _idStart;
        private static AccessTools.FieldRef<MissionObject, string> _prefabName;
        private static FieldInfo _machines, _points;
        private static MethodInfo _attachFromMachines;
        private static bool _applied;

        /// <summary>Deck navmesh prefab names of the ships spawned so far (the hulls a pool is worth keeping for).</summary>
        public static readonly HashSet<string> Seen = new HashSet<string>();
        public static int Taken, Missed;
        public static bool Active => _applied;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            Type ship = AccessTools.TypeByName("NavalDLC.Missions.Objects.MissionShip");
            _idStart = AccessTools.FieldRefAccess<MissionObject, int>("DynamicNavmeshIdStart");
            _prefabName = AccessTools.FieldRefAccess<MissionObject, string>("NavMeshPrefabName");
            _machines = AccessTools.Field(ship, "_attachmentMachines");
            _points = AccessTools.Field(ship, "_attachmentPointMachines");
            _attachFromMachines = AccessTools.Method(ship, "AttachDynamicNavmeshFromMachines");
            if (_machines == null || _points == null || _attachFromMachines == null) { Log.Info("navmesh pool: MissionShip members not found; off"); return; }
            h.Patch(AccessTools.Method(ship, "AttachDynamicNavmeshToEntity"), prefix: new HarmonyMethod(typeof(ShipNavmeshPool), nameof(AttachPrefix)));
            _applied = true;
        }

        public static int Pooled(string name) => Blocks.TryGetValue(name, out Queue<int> q) ? q.Count : 0;

        /// <summary>Imports one block of <paramref name="navMeshPrefabName"/> for a later ship; returns the time it took.</summary>
        public static double Preload(Mission mission, string navMeshPrefabName)
        {
            var sw = Stopwatch.StartNew();
            if (!BlocksFor.TryGetTarget(out Mission had) || had != mission)
            {
                Blocks.Clear();
                BlocksFor.SetTarget(mission);
            }
            int start = mission.GetNextDynamicNavMeshIdStart();
            ShipNavmeshFaces.Tracking = true;
            try
            {
                mission.Scene.ImportNavigationMeshPrefab(navMeshPrefabName, start);
            }
            finally
            {
                ShipNavmeshFaces.Tracking = false;
            }
            for (int id = start; id < start + 50; id++) mission.Scene.SetAbilityOfFacesWithId(id, false);   // by index: the block is recorded
            if (!Blocks.TryGetValue(navMeshPrefabName, out Queue<int> q)) Blocks[navMeshPrefabName] = q = new Queue<int>();
            q.Enqueue(start);
            return sw.Elapsed.TotalMilliseconds;
        }

        private static bool AttachPrefix(MissionObject __instance)
        {
            if (Mission.Current == null || Mission.Current.MissionTeamAIType == Mission.MissionTeamAITypeEnum.NavalRaid) return true;
            string name = _prefabName(__instance);
            if (string.IsNullOrEmpty(name)) return true;
            Seen.Add(name);
            if (!BlocksFor.TryGetTarget(out Mission had) || had != Mission.Current || !Blocks.TryGetValue(name, out Queue<int> q) || q.Count == 0)
            {
                Missed++;
                return true;
            }
            _idStart(__instance) = q.Dequeue();
            _attachFromMachines.Invoke(__instance, new[] { _machines.GetValue(__instance), _points.GetValue(__instance) });
            Taken++;
            return false;
        }
    }
}
