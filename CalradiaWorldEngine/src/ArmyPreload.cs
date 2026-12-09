using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Loads the equipment of every troop type in the parties approaching the player before any of them is spawned:
    /// a battle loading screen does this for the whole battle at once (MissionCustomBattlePreloadView); here an army
    /// can walk up at any moment, and spawning a man whose armour, weapons and horse are not loaded yet reads the
    /// meshes, shaders and physics shapes from disk on the spot. Every few seconds the parties within PreloadRadius are
    /// checked for troop types not seen yet; their items are loaded a few a frame, within ItemBudgetMs (the meshes,
    /// shaders and bodies the game's PreloadHelper registers for an item -- its own PreloadHelper re-processes every
    /// mesh it has ever loaded on each call, 60-140 ms a troop type by the 50th). What is loaded stays loaded.
    /// </summary>
    public class ArmyPreload : MissionLogic
    {
        private const float PreloadRadius = 2500f;
        private const float ScanInterval = 3f;
        private const double ItemBudgetMs = 2.0;

        private readonly HashSet<CharacterObject> _seen = new HashSet<CharacterObject>();
        private readonly HashSet<ItemObject> _seenItems = new HashSet<ItemObject>();
        private readonly HashSet<(string, bool, bool)> _meshNames = new HashSet<(string, bool, bool)>();
        private readonly HashSet<string> _bodies = new HashSet<string>();
        private readonly List<MetaMesh> _held = new List<MetaMesh>();   // kept referenced: their resources stay loaded
        private readonly Queue<ItemObject> _queue = new Queue<ItemObject>();
        private float _scan;
        private int _items, _types;
        private long _ticks, _worst;

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void MissionTickBody(float dt)
        {
            if (Campaign.Current == null || Mission.MainAgent == null)
            {
                return;
            }
            if ((_scan -= dt) <= 0f)
            {
                _scan = ScanInterval;
                Scan(Mission.MainAgent.Position.AsVec2);
            }
            if (_queue.Count == 0)
            {
                return;
            }
            long start = Stopwatch.GetTimestamp(), until = start + (long)(ItemBudgetMs * Stopwatch.Frequency / 1000.0);
            do
            {
                long t0 = Stopwatch.GetTimestamp();
                Load(_queue.Dequeue());
                long took = Stopwatch.GetTimestamp() - t0;
                _ticks += took;
                if (took > _worst) _worst = took;
                _items++;
            }
            while (_queue.Count > 0 && Stopwatch.GetTimestamp() < until);
            if (_queue.Count == 0)
            {
                double ms = 1000.0 / Stopwatch.Frequency;
                Log.Info($"preload: {_types} troop types, {_items} items loaded so far ({_ticks * ms:F0} ms in all, slowest item {_worst * ms:F1} ms)");
            }
        }

        /// <summary>Queues the items of these troop types (tests: an army known to be on its way).</summary>
        public void Want(IEnumerable<CharacterObject> troops)
        {
            int before = _queue.Count;
            foreach (CharacterObject c in troops) AddTroop(c);
            Log.Info($"preload: {_queue.Count - before} items queued on request ({_types} troop types seen)");
        }

        /// <summary>Queues the items of the main party's troops and of every party within PreloadRadius not loaded yet.</summary>
        private void Scan(Vec2 here)
        {
            int before = _queue.Count;
            Add(MobileParty.MainParty);
            foreach (MobileParty p in MobileParty.All)
            {
                if (p.IsActive && p != MobileParty.MainParty && !p.IsCurrentlyAtSea
                    && (LivingWorld.MapToScene(p.Position.ToVec2()) - here).LengthSquared < PreloadRadius * PreloadRadius)
                {
                    Add(p);
                }
            }
            if (_queue.Count > before)
            {
                Log.Info($"preload: {_queue.Count - before} new items queued from parties within {PreloadRadius:F0} m ({_types} troop types seen)");
            }
        }

        private void Add(MobileParty p)
        {
            foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster())
            {
                AddTroop(e.Character);
            }
        }

        private void AddTroop(CharacterObject c)
        {
            if (c == null || !_seen.Add(c))
            {
                return;
            }
            _types++;
            foreach (Equipment eq in c.BattleEquipments)
            {
                for (int i = 0; i < (int)EquipmentIndex.NumEquipmentSetSlots; i++)
                {
                    ItemObject item = eq.GetEquipmentFromSlot((EquipmentIndex)i).Item;
                    if (item != null && _seenItems.Add(item)) _queue.Enqueue(item);
                }
            }
        }

        /// <summary>What PreloadHelper.AddItemObject registers for an item, loaded straight away.</summary>
        private void Load(ItemObject item)
        {
            bool tableau = item.IsUsingTableau, team = item.IsUsingTeamColor;
            Mesh(item.MultiMeshName, tableau, team);
            Mesh(item.HolsterMeshName, tableau, team);
            if (item.WeaponComponent != null)
            {
                if (item.IsCraftedWeapon)
                {
                    Mesh(item.GetHolsterWithWeaponMeshIfExists(), tableau, team);
                    Mesh(item.GetHolsterMeshIfExists(), tableau, team);
                    Mesh(item.GetFlyingMeshIfExists(), tableau, team);
                }
                else
                {
                    Mesh(item.HolsterWithWeaponMeshName, tableau, team);
                    Mesh(item.FlyingMeshName, tableau, team);
                }
            }
            else if (item.HasHorseComponent)
            {
                foreach (KeyValuePair<string, bool> m in item.HorseComponent.AdditionalMeshesNameList) Mesh(m.Key, tableau, team);
            }
            else if (item.HasArmorComponent && !string.IsNullOrEmpty(item.ArmorComponent.ReinsMesh))
            {
                Mesh(item.ArmorComponent.ReinsMesh, tableau, team);
                Mesh(item.ArmorComponent.ReinsRopeMesh, tableau, team);
            }
            Mesh(item.GetMultiMesh(false, false, true), tableau, team);
            if (item.HasArmorComponent)
            {
                Mesh(item.GetMultiMesh(false, true, true), tableau, team);
                Mesh(item.GetMultiMesh(true, false, true), tableau, team);
                Mesh(item.GetMultiMesh(true, true, true), tableau, team);
            }
            bool bodies = false;
            foreach (string b in new[] { item.CollisionBodyName, item.BodyName, item.HolsterBodyName })
            {
                if (string.IsNullOrWhiteSpace(b) || !_bodies.Add(b)) continue;
                PhysicsShape.AddPreloadQueueWithName(b, new Vec3(1f, 1f, 1f));
                bodies = true;
            }
            if (bodies) PhysicsShape.ProcessPreloadQueue();
        }

        private void Mesh(string name, bool tableau, bool team)
        {
            if (string.IsNullOrEmpty(name) || !_meshNames.Add((name, tableau, team))) return;
            Mesh(MetaMesh.GetCopy(name, false, true), tableau, team);
        }

        private void Mesh(MetaMesh m, bool tableau, bool team)
        {
            if (m == null) return;
            m.PreloadForRendering();
            m.PreloadShaders(tableau, team);
            _held.Add(m);
        }
    }
}
