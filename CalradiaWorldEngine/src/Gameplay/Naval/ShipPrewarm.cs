using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using NavalDLC;
using NavalDLC.Missions.Objects;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// A ship spawn split over frames, so none of them is long. NavalShipsLogic.SpawnShip does all of it in one call
    /// (MissionShipFactory.CreateMissionShip -> Mission.CreateMissionObjectFromPrefab): instantiate the hull prefab,
    /// remove the upgrade pieces the ship doesn't have (CleanNonExistingUpgrades), then OnInit of every script (the deck
    /// navmesh import and attach among them), then InitForMission. Ahead of the spawn, one step a frame:
    /// 1. the prefab instantiated at the spawn frame without its scripts' callbacks (GameEntity.InstantiateWithRestOffset,
    ///    as CreateMissionObjectFromPrefab does it);
    /// 2. CleanNonExistingUpgrades for the ship's own upgrades;
    /// 3. its deck navmesh imported into ShipNavmeshPool (taken by the ship's AttachDynamicNavmeshToEntity).
    /// Then the spawn itself (NavalWorldLogic.Spawn): a Harmony prefix on CreateMissionObjectFromPrefab hands the prepared
    /// entity to the DLC instead of instantiating one -- the DLC's own pre-init action runs on it (the clean again, which
    /// finds nothing left to remove, and the ShipVisual) and then the script callbacks, exactly as the original.
    /// </summary>
    public static class ShipPrewarm
    {
        public sealed class Prepared
        {
            public IShipOrigin Origin;
            public string Prefab;
            public MatrixFrame Frame;
            public GameEntity Entity;
            public int Step;
            public List<WeakGameEntity> Slots;     // step 1: upgrade slots still to clean
            public List<ShipVisualSlotInfo> Upgrades;
            public readonly List<double> StepMs = new List<double>();
            public int Steps = 3;
            public bool LaterPhysics;
            public bool Ready => Step >= Steps;
            public int ReadyFrame = int.MaxValue;
            /// <summary>Prepared, and not in the frame of its last step (that frame already had its share).</summary>
            public bool CanSpawn => Ready && _frame > ReadyFrame;
            public bool Used;
            public double CleanMs;
            public int CleanFrames;
        }

        private static readonly List<Prepared> Pending = new List<Prepared>();
        private static readonly AccessTools.FieldRef<MissionObject, string> NavMeshPrefabName = AccessTools.FieldRefAccess<MissionObject, string>("NavMeshPrefabName");
        private static Prepared _spawning;
        private static int _frame;
        private static bool _applied;
        public static int Taken;
        /// <summary>Diagnostics: each step sampled (SpawnProfiler), its report handed here.</summary>
        public static Action<List<string>> StepProfile;
        private static readonly string[] StepNames = { "instantiate", "clean upgrades", "deck navmesh", "physics bodies" };
        /// <summary>Experiment: instantiate without physics bodies and switch them on in a 4th step (what
        /// NativeSettlementLoader does for streamed pieces).</summary>
        public static bool LaterPhysics;
        private const double CleanBudgetMs = 8;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            h.Patch(AccessTools.Method(typeof(Mission), nameof(Mission.CreateMissionObjectFromPrefab)),
                prefix: new HarmonyMethod(typeof(ShipPrewarm), nameof(CreatePrefix)));
        }

        public static void Reset()
        {
            Pending.Clear();
            _spawning = null;
        }

        /// <summary>Starts preparing a spawn of <paramref name="origin"/> at <paramref name="frame"/>; one step per
        /// <see cref="Tick"/>.</summary>
        public static Prepared Prepare(IShipOrigin origin, MatrixFrame frame)
        {
            string prefab = MBObjectManager.Instance.GetObject<MissionShipObject>(origin.OriginShipId)?.Prefab;
            var p = new Prepared { Origin = origin, Prefab = prefab, Frame = frame, LaterPhysics = LaterPhysics };
            if (p.LaterPhysics) p.Steps = 4;
            p.Step = prefab == null ? p.Steps : 0;
            if (p.Ready) p.ReadyFrame = _frame;
            Pending.Add(p);
            return p;
        }

        /// <summary>One preparation step (the oldest unfinished request), once a frame from NavalWorldLogic.</summary>
        public static void Tick(Mission mission)
        {
            _frame++;
            Prepared p = Pending.Find(x => !x.Ready);
            if (p == null) return;
            var sw = Stopwatch.StartNew();
            if (StepProfile != null) SpawnProfiler.Begin();
            try
            {
                switch (p.Step)
                {
                    case 0:
                        p.Entity = GameEntity.InstantiateWithRestOffset(mission.Scene, p.Prefab, !p.LaterPhysics, p.Frame, -0.1f, false);
                        break;
                    case 1:
                        // MissionShipFactory.CleanNonExistingUpgrades, a few slots a frame (removing pieces is the cost).
                        if (p.Slots == null)
                        {
                            p.Slots = p.Entity.WeakEntity.CollectChildrenEntitiesWithTag("upgrade_slot");
                            p.Upgrades = p.Origin.GetShipVisualSlotInfos();
                        }
                        while (p.Slots.Count > 0)
                        {
                            CleanSlot(p.Slots[p.Slots.Count - 1], p.Upgrades);
                            p.Slots.RemoveAt(p.Slots.Count - 1);
                            if (sw.Elapsed.TotalMilliseconds > CleanBudgetMs) break;
                        }
                        if (p.Slots.Count > 0)
                        {
                            p.CleanMs += sw.Elapsed.TotalMilliseconds;
                            p.CleanFrames++;
                            if (StepProfile != null) SpawnProfiler.End("");   // (only the last frame of a step is reported)
                            return;   // the rest next frame
                        }
                        break;
                    case 2:
                        // The deck navmesh, as the ship's AttachDynamicNavmeshToEntity would import it (ShipNavmeshPool).
                        MissionShip script = p.Entity.GetFirstScriptOfType<MissionShip>();
                        string nav = script != null ? NavMeshPrefabName(script) : null;
                        if (!string.IsNullOrEmpty(nav) && ShipNavmeshPool.Active) ShipNavmeshPool.Preload(mission, nav);
                        break;
                    case 3:
                        p.Entity.SetPhysicsState(true, true);
                        break;
                }
            }
            catch (Exception e)
            {
                if (StepProfile != null) SpawnProfiler.End("");
                Log.Info($"naval: preparing {p.Prefab} step {p.Step} failed ({e.GetType().Name}: {e.Message}); it spawns the usual way");
                if (p.Entity != null) mission.Scene.RemoveEntity(p.Entity, 0);
                p.Entity = null;
                p.Step = p.Steps;
                p.ReadyFrame = _frame;
                return;
            }
            p.StepMs.Add(sw.Elapsed.TotalMilliseconds);
            if (StepProfile != null) StepProfile(SpawnProfiler.End($"{p.Prefab} preparation: {StepNames[p.Step]} ({sw.Elapsed.TotalMilliseconds:F0} ms)"));
            if (++p.Step == p.Steps) p.ReadyFrame = _frame;
        }

        /// <summary>One upgrade slot of MissionShipFactory.CleanNonExistingUpgrades (NavalDLC 1.5.5), unchanged: the pieces
        /// of the ship's upgrade in that slot stay, the others go; a slot with no upgrade keeps only its "base".</summary>
        private static void CleanSlot(WeakGameEntity slot, List<ShipVisualSlotInfo> upgrades)
        {
            var platforms = new List<WeakGameEntity>();
            bool has = false;
            foreach (ShipVisualSlotInfo upgrade in upgrades)
            {
                if (!slot.HasTag(upgrade.VisualSlotTag)) continue;
                for (int i = slot.ChildCount - 1; i >= 0; i--)
                {
                    WeakGameEntity child = slot.GetChild(i);
                    if (!child.HasTag(upgrade.VisualPieceId))
                    {
                        if (!child.HasTag("base"))
                        {
                            if (child.HasTag("platform")) platforms.Add(child);
                            else child.Remove(77);
                        }
                    }
                    else has = true;
                }
            }
            bool hasBase = false;
            for (int i = slot.ChildCount - 1; i >= 0; i--)
            {
                WeakGameEntity child = slot.GetChild(i);
                if (!child.HasTag("base")) continue;
                if (has) child.Remove(77);
                hasBase = true;
            }
            if (has) return;
            foreach (WeakGameEntity platform in platforms) platform.Remove(77);
            if (hasBase)
            {
                for (int i = slot.ChildCount - 1; i >= 0; i--)
                {
                    WeakGameEntity child = slot.GetChild(i);
                    if (!child.HasTag("base")) child.Remove(77);
                }
            }
            else slot.Remove(77);
        }

        /// <summary>Around NavalShipsLogic.SpawnShip: the prepared entity for this spawn, if it is ready.</summary>
        public static void BeginSpawn(Prepared p) => _spawning = p != null && p.Ready && p.Entity != null && !p.Used ? p : null;

        public static void EndSpawn(Prepared p)
        {
            _spawning = null;
            if (p == null) return;
            Pending.Remove(p);
            if (!p.Used && p.Entity != null)
            {
                // Not taken (another prefab was spawned): it never got its scripts' callbacks, so it can simply go.
                Mission.Current?.Scene.RemoveEntity(p.Entity, 0);
                p.Entity = null;
            }
        }

        private static bool CreatePrefix(Mission __instance, string prefab, MatrixFrame frame, Action<GameEntity> actionAppliedBeforeScriptInitialization,
            ref MissionObject __result)
        {
            Prepared p = _spawning;
            if (p == null || p.Prefab != prefab || GameNetwork.IsClientOrReplay || GameNetwork.IsServerOrRecorder) return true;
            _spawning = null;
            p.Used = true;
            GameEntity entity = p.Entity;
            MatrixFrame at = entity.GetGlobalFrame();
            if (!at.NearlyEquals(frame)) entity.SetGlobalFrame(in frame);
            actionAppliedBeforeScriptInitialization(entity);
            entity.CallScriptCallbacks(true);
            __result = entity.GetFirstScriptOfType<MissionObject>();
            Taken++;
            return false;
        }
    }
}
