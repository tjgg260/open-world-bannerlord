using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// People in the streamed settlements. When a settlement's props have spawned, townsfolk appear at its own idle /
    /// stall / customer points and stroll between them at walking pace. When the settlement goes under siege
    /// (NativeSettlementLoader.SetSiege) they run for the nearest house or shop door and go inside (fade out). They are
    /// removed when the settlement unloads.
    /// </summary>
    public class Townsfolk : MissionBehavior
    {
        private const float WalkSpeed = 1.3f;
        private static readonly Random Rng = new Random(7);

        private sealed class Person
        {
            public Agent Agent;
            public Vec3 Target;
            public float LingerUntil;
            public bool Fleeing;
            public float FleeStart;
            public float Since;          // when it set off for its target
        }

        private sealed class Place
        {
            public string Id;
            public string Kind;
            public int Base;            // the settlement's crowd at scale 1
            public float NextAdjust;
            public List<Vec3> Spots, Doors;
            public List<Person> People = new List<Person>();
            public bool Siege;
            public Queue<Vec3> Pending;   // townsfolk_near: the opening crowd's spots still to fill, a few a tick
        }

        // townsfolk_near (default 0; relay audit 11-12 item 6): a settlement's strollers come only once the player is within
        // NearIn and go beyond NearOut (hysteresis: no fade-and-respawn at one line), and the opening crowd fills FillPerTick
        // a tick instead of all at once (a town's 30-36 in one 0.5 s tick was a 23-80 ms frame, at 900 m where they are a
        // pixel tall). Off: as before (populated as soon as the loader has it live, within its 900 m).
        private const float NearIn = 400f, NearOut = 600f;
        private const int FillPerTick = 3;

        /// <summary>Routines and festivals (Gameplay/Routines/RoutineDirector): the crowd of a settlement (id, kind) as a
        /// share of its usual size -- busy mornings, a few at night, more on market and feast days. The crowd moves
        /// towards it one person every few seconds: newcomers step out of a house door, leavers go home through one.</summary>
        public static Func<string, string, float> CrowdScale;

        /// <summary>The occasions' share of a settlement's crowd alone (market day, a feast, a tournament; 1: none), for the visited
        /// town whose native cast already fills it: its strollers are the occasion's extra people.</summary>
        public static Func<string, float> OccasionScale;

        private const float AdjustEvery = 4f;

        public int Arrived { get; private set; }
        public int WentHome { get; private set; }

        /// <summary>The crowd a settlement is heading for now (tests).</summary>
        public int TargetCount(string id) => _places.TryGetValue(id, out Place p) ? Target(p) : 0;

        private int Target(Place p)
        {
            // R-163 B3 shown_crowd_wealth: a rich place busier, a poor or looted one thinner, read live (ShownInWorld, every 30 s).
            float scale = (CrowdScale?.Invoke(p.Id, p.Kind) ?? 1f) * Gameplay.Alive.ShownInWorld.CrowdFactor(p.Id);
            // The visited settlement's own cast walks natively there (native_behaviours): our strollers thin out.
            if (BattleSettings.NativeBehaviours && Gameplay.People.SettlementPeople.VisitedId == p.Id && Gameplay.People.SettlementPeople.Instance?.Points?.Complete == true)
                scale = scale * BattleSettings.TownsfolkWithCast + Math.Max(0f, (OccasionScale?.Invoke(p.Id) ?? 1f) - 1f);
            return Math.Min(p.Spots.Count, Math.Max(0, (int)Math.Round(p.Base * Math.Max(0f, Math.Min(2.5f, scale)))));
        }

        private readonly Dictionary<string, Place> _places = new Dictionary<string, Place>();
        private List<BasicCharacterObject> _civilians;
        private TaleWorlds.CampaignSystem.CultureObject _culture;   // the settlement being populated (its townsfolk)
        private float _t, _tick;

        public int Alive => _places.Values.Sum(p => p.People.Count);
        public int Fled { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Whether the agent is one of the townsfolk (tests clear the battle's own soldiers, not these).</summary>
        public bool Owns(Agent a) => _places.Values.Any(p => p.People.Any(x => x.Agent == a));

        public int Count(string id) => _places.TryGetValue(id, out Place p) ? p.People.Count : 0;

        public IEnumerable<Agent> People(string id) =>
            _places.TryGetValue(id, out Place p) ? p.People.Select(x => x.Agent) : Enumerable.Empty<Agent>();

        /// <summary>The place's walkers (tests): each agent, its target, and whether it is lingering there now.</summary>
        internal IEnumerable<(Agent agent, Vec3 target, bool lingering, bool fleeing)> Walkers(string id) =>
            _places.TryGetValue(id, out Place p) ? p.People.Select(x => (x.Agent, x.Target, _t < x.LingerUntil, x.Fleeing))
                : Enumerable.Empty<(Agent, Vec3, bool, bool)>();

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void MissionTickBody(float dt)
        {
            _t += dt;
            if ((_tick -= dt) > 0f || Mission.MainAgent == null)
            {
                return;
            }
            _tick = 0.5f;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null)
            {
                return;
            }
            var live = loader.LiveSettlements.ToList();
            // Settlements that unloaded: their people go too.
            foreach (string gone in _places.Keys.Where(id => live.All(l => l.Id != id)).ToList())
            {
                foreach (Person p in _places[gone].People)
                {
                    if (p.Agent.IsActive()) p.Agent.FadeOut(true, true);
                }
                _places.Remove(gone);
            }
            bool near = BattleSettings.TownsfolkNear;
            Vec2 me = Mission.MainAgent.Position.AsVec2;
            foreach (var l in live)
            {
                if (near)
                {
                    float d = (l.Centre - me).Length;
                    if (_places.TryGetValue(l.Id, out Place far) && d > NearOut)
                    {
                        foreach (Person p in far.People)
                        {
                            if (p.Agent.IsActive()) p.Agent.FadeOut(true, true);
                        }
                        _places.Remove(l.Id);
                        continue;
                    }
                    if (far == null && d > NearIn) continue;
                }
                if (!_places.TryGetValue(l.Id, out Place place))
                {
                    // (Not before the player is in: a battle side to belong to comes from the main agent -- SideOrigin.)
                    if (!l.Assembled || loader.IsUnderSiege(l.Id) || Gameplay.Raids.RaidPresence.Emptied(l.Id) || Mission.MainAgent == null)
                    {
                        continue;
                    }
                    if (Gameplay.People.SettlementPeople.VisitedId == l.Id) continue;
                    place = Populate(loader, l.Id, l.Kind);
                    _places[l.Id] = place;
                }
                // The native cast of a visited settlement (Gameplay/People) is its people: these step aside, unseen.
                if (Gameplay.People.SettlementPeople.VisitedId == l.Id)
                {
                    StepAside(place);
                    continue;
                }
                bool raided = Gameplay.Raids.RaidPresence.Emptied(l.Id);   // a village raided, forced or threatened (VC2)
                bool siege = loader.IsUnderSiege(l.Id) || raided;
                if (siege && !place.Siege)
                {
                    place.Siege = true;
                    foreach (Person p in place.People) Flee(place, p);
                    Log.Info($"townsfolk {l.Id}: {(raided ? "raid" : "siege")} -- {place.People.Count} people running for {place.Doors.Count} doors");
                }
                place.Siege = siege;
                if (place.Pending != null && place.Pending.Count > 0 && !siege) Fill(place);
                Update(place);
                if (!siege && (place.Pending == null || place.Pending.Count == 0) && _t >= place.NextAdjust)
                {
                    place.NextAdjust = _t + AdjustEvery;
                    Adjust(place);
                }
            }
        }

        /// <summary>One step towards the hour's crowd: someone comes out of a door, or someone goes home.</summary>
        private void Adjust(Place place)
        {
            if (place.Spots.Count == 0) return;
            int target = Target(place);
            int walking = place.People.Count(p => !p.Fleeing && p.Agent.IsActive());
            if (walking < target)
            {
                var pp = Gameplay.Party.PartyPresence.Instance;
                Vec3 from = place.Doors.Count > 0 ? place.Doors[Rng.Next(place.Doors.Count)] : Vec3.Invalid;
                if (!from.IsValid)
                {
                    // No doors: a spot nobody sees.
                    int unseen = place.Spots.FindIndex(s => pp == null || pp.Hidden(s));
                    if (unseen < 0) return;
                    from = place.Spots[unseen];
                }
                _culture = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(place.Id)?.Culture;
                Agent a = SpawnCivilian(from);
                if (a == null) return;
                var p = new Person { Agent = a, Target = place.Spots[Rng.Next(place.Spots.Count)], LingerUntil = _t + 10f, Since = _t };
                place.People.Add(p);
                Go(a, p.Target, WalkSpeed);
                Arrived++;
            }
            else if (walking > target)
            {
                // Home at a walk: through the nearest door, or (no doors: most villages) out past the houses -- never
                // faded where the player stands watching (Flee's no-door way came with VC2's raids). None wanted (the
                // visited town's own cast walks natively): all of them go now, not one every few seconds.
                foreach (Person p in place.People.Where(x => !x.Fleeing && x.Agent.IsActive()).Take(target == 0 ? int.MaxValue : 1).ToList())
                {
                    Flee(place, p, run: false);
                    WentHome++;
                }
            }
        }

        /// <summary>The settlement's native cast is there: these go as soon as nobody sees them go.</summary>
        private void StepAside(Place place)
        {
            var pp = Gameplay.Party.PartyPresence.Instance;
            for (int i = place.People.Count - 1; i >= 0; i--)
            {
                Person p = place.People[i];
                Agent a = p.Agent;
                if (a.IsActive() && pp != null && !pp.Hidden(a.Position))
                {
                    // In view: not left standing (they were frozen where the visit began, 25 of them at Epicrotea's market on top of the native cast:
                    // performance census 2026-10-25) but walking home, to the nearest door at a walk, to go in there (Update fades them).
                    if (!p.Fleeing && place.Spots.Count > 0) Flee(place, p, run: false);
                    continue;
                }
                if (a.IsActive()) a.FadeOut(true, true);
                place.People.RemoveAt(i);
            }
            Update(place);   // (the ones going home reach their doors)
        }

        /// <summary>A spot someone can stand on: on the navmesh at its own height (spawn props on a roof or a stall's
        /// canopy, or inside a cart, left people there or walking into it: playtest 2), put on that navmesh.</summary>
        private Vec3 OnNavmesh(Vec3 p)
        {
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 probe = p + new Vec3(0f, 0f, 0.5f);
            Mission.Scene.GetNavMeshFaceIndex(ref face, probe, true);
            if (!face.IsValid()) return Vec3.Invalid;
            float nz = new WorldPosition(Mission.Scene, probe).GetNavMeshZ();
            return float.IsNaN(nz) || Math.Abs(nz - p.z) > 1.2f ? Vec3.Invalid : new Vec3(p.x, p.y, nz);
        }

        private Place Populate(NativeSettlementLoader loader, string id, string kind)
        {
            NativeSettlementLoader.Step = "townsfolk " + id;
            var place = new Place
            {
                Id = id,
                Kind = kind,
                Spots = loader.PropPositions(id, n => n.StartsWith("sp_npc_") || n == "sp_customer" || n == "sp_merchant" || n == "sp_shop_seller")
                    .Select(OnNavmesh).Where(p => p.IsValid).ToList(),
                Doors = loader.PropPositions(id, n => n.Contains("door") && !n.Contains("gate")),
            };
            _culture = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(id)?.Culture;
            if (place.Spots.Count == 0)
            {
                return place;
            }
            place.Base = Math.Min(place.Spots.Count, kind == "town" ? 30 : kind == "castle" ? 10 : 15);
            place.NextAdjust = _t + AdjustEvery;
            int n = Target(place);
            if (BattleSettings.TownsfolkNear)
            {
                place.Pending = new Queue<Vec3>(place.Spots.OrderBy(_ => Rng.Next()).Take(n));
                Fill(place);
                Log.Info($"townsfolk {id}: {n} people to come at {place.Spots.Count} spots ({FillPerTick} a tick, townsfolk_near), {place.Doors.Count} doors to flee into");
                return place;
            }
            foreach (Vec3 spot in place.Spots.OrderBy(_ => Rng.Next()).Take(n))
            {
                Agent a = SpawnCivilian(spot);
                if (a == null) continue;
                var p = new Person { Agent = a, Target = spot, LingerUntil = _t + (float)Rng.NextDouble() * 20f, Since = _t };
                place.People.Add(p);
            }
            Log.Info($"townsfolk {id}: {place.People.Count} people at {place.Spots.Count} spots, {place.Doors.Count} doors to flee into");
            return place;
        }

        /// <summary>townsfolk_near: up to FillPerTick of the opening crowd, at their own spots (as the one-tick spawn did).</summary>
        private void Fill(Place place)
        {
            _culture = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(place.Id)?.Culture;
            for (int k = 0; k < FillPerTick && place.Pending.Count > 0; k++)
            {
                Vec3 spot = place.Pending.Dequeue();
                Agent a = SpawnCivilian(spot);
                if (a == null) continue;
                place.People.Add(new Person { Agent = a, Target = spot, LingerUntil = _t + (float)Rng.NextDouble() * 20f, Since = _t });
            }
        }

        private void Update(Place place)
        {
            for (int i = place.People.Count - 1; i >= 0; i--)
            {
                Person p = place.People[i];
                if (!p.Agent.IsActive())
                {
                    place.People.RemoveAt(i);
                    continue;
                }
                float d = (p.Agent.Position.AsVec2 - p.Target.AsVec2).Length;
                if (p.Fleeing)
                {
                    // Inside (at the door), or given up on the run after a minute: gone indoors.
                    if (d < 2.5f || _t - p.FleeStart > 60f)
                    {
                        p.Agent.FadeOut(true, true);
                        place.People.RemoveAt(i);
                        Fled++;
                    }
                    continue;
                }
                // Walking into a cart or a wall for half a minute: somewhere else.
                bool stuck = d >= 2f && _t - p.Since > 25f;
                if (d < 2f && _t > p.LingerUntil || stuck)
                {
                    p.Since = _t;
                    p.Target = place.Spots[Rng.Next(place.Spots.Count)];
                    p.LingerUntil = _t + 8f + (float)Rng.NextDouble() * 25f;
                    Go(p.Agent, p.Target, WalkSpeed);
                }
            }
        }

        private void Flee(Place place, Person p, bool run = true)
        {
            Vec2 at = p.Agent.Position.AsVec2;
            if (place.Doors.Count == 0)
            {
                // No doors (most villages): away from the settlement, out of the houses' circle.
                if (place.Spots.Count == 0) return;
                Vec2 mid = place.Spots.Aggregate(Vec2.Zero, (s, x) => s + x.AsVec2) * (1f / place.Spots.Count);
                Vec2 away = (at - mid).LengthSquared > 1f ? (at - mid).Normalized() : new Vec2(1f, 0f);
                Vec2 to = at + away * 80f;
                p.Target = new Vec3(to.x, to.y, Mission.Scene.GetTerrainHeight(to, true));
            }
            else
            {
                p.Target = place.Doors.OrderBy(door => (door.AsVec2 - at).LengthSquared).First();
            }
            p.Fleeing = true;
            p.FleeStart = _t;
            Go(p.Agent, p.Target, run ? -1f : WalkSpeed);
        }

        private void Go(Agent a, Vec3 to, float speed)
        {
            a.SetMaximumSpeedLimit(speed, false);
            WorldPosition wp = new WorldPosition(Mission.Scene, to);
            a.SetScriptedPosition(ref wp, false);
        }

        private Agent SpawnCivilian(Vec3 at)
        {
            if (_civilians == null)
            {
                _civilians = MBObjectManager.Instance.GetObjectTypeList<BasicCharacterObject>()
                    .Where(c => !c.IsHero && c.CivilianEquipments != null && c.CivilianEquipments.Any(e => e != null && !e.IsEmpty())).ToList();
                if (_civilians.Count == 0)
                {
                    _civilians = MBObjectManager.Instance.GetObjectTypeList<BasicCharacterObject>().Where(c => !c.IsHero).Take(20).ToList();
                }
                Log.Info($"townsfolk: {_civilians.Count} character types with civilian clothes, e.g. {string.Join(", ", _civilians.Take(6).Select(c => c.StringId))}");
            }
            if (_civilians.Count == 0)
            {
                return null;
            }
            try
            {
                // The settlement's own townsfolk (the culture's townsman / townswoman); with no campaign, any civilian
                // (it once picked bandits and raiders: "... of the Brotherhood" walking the docks).
                BasicCharacterObject c = _culture?.Townsman != null && _culture.Townswoman != null
                    ? (Rng.Next(2) == 0 ? (BasicCharacterObject)_culture.Townsman : _culture.Townswoman)
                    : _civilians[Rng.Next(_civilians.Count)];
                Equipment clothes = c.RandomCivilianEquipment ?? c.FirstBattleEquipment;
                clothes = clothes.Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                {
                    clothes[i] = EquipmentElement.Invalid;   // townsfolk carry no weapons
                }
                clothes[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                Vec2 dir = new Vec2((float)Rng.NextDouble() - 0.5f, (float)Rng.NextDouble() - 0.5f).Normalized();
                Vec3 pos = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at.AsVec2, true) > at.z + 3f ? Mission.Scene.GetTerrainHeight(at.AsVec2, true) : at.z + 0.1f);
                var data = new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SideOrigin(c)).Equipment(clothes)
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true);
                Agent a = Mission.SpawnAgent(data);
                a.SetMaximumSpeedLimit(WalkSpeed, false);
                return a;
            }
            catch (Exception ex)
            {
                Log.Info($"townsfolk spawn failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
