using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The open world's peace -> siege transition for a settlement: the alarm goes up (townsfolk run indoors, siege
    /// props replace the market -- NativeSettlementLoader.SetSiege / Townsfolk), and gate guards run from inside the
    /// walls to each gate; when they get there the gates swing shut and the gateway navmesh is switched off, so no one
    /// paths in. F10 declares a siege on the nearest settlement, or lifts it.
    /// </summary>
    public class SiegeTransition : MissionBehavior
    {
        private const float GuardTimeout = 25f;

        private sealed class Siege
        {
            public string Id;
            public List<(Agent Guard, Vec3 Post)> Guards = new List<(Agent, Vec3)>();
            public float Declared;
            public bool GatesShut;
        }

        private readonly Dictionary<string, Siege> _sieges = new Dictionary<string, Siege>();
        private float _t;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Seconds the guards took to shut the gates of a besieged settlement, or -1 while still open.</summary>
        public float GatesShutAfter(string id) => _sieges.TryGetValue(id, out Siege s) && s.GatesShut ? _shutAt[id] - s.Declared : -1f;

        public int GuardCount(string id) => _sieges.TryGetValue(id, out Siege s) ? s.Guards.Count : 0;

        public string GuardReport(string id) => !_sieges.TryGetValue(id, out Siege s) ? "" : string.Join("; ", s.Guards.Select(g =>
        {
            Vec3 post = g.Post;
            return g.Guard.IsActive()
                ? $"guard at ({g.Guard.Position.x:F0},{g.Guard.Position.y:F0},{g.Guard.Position.z:F1}) {(g.Guard.Position.AsVec2 - post.AsVec2).Length:F1} m from post " +
                  $"({post.x:F0},{post.y:F0},{post.z:F1}), path {g.Guard.GetPathDistanceToPoint(ref post):F0} m, speed {g.Guard.Velocity.Length:F1}"
                : "guard gone";
        }));

        private readonly Dictionary<string, float> _shutAt = new Dictionary<string, float>();

        public void Declare(string id)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || _sieges.ContainsKey(id))
            {
                return;
            }
            loader.SetSiege(id, true, gatesNow: false);
            var siege = new Siege { Id = id, Declared = _t };
            _sieges[id] = siege;
            Vec2 centre = loader.Centre(id);
            // Guards post just inside the innermost gate, side by side, one per gate leaf pair (the space between an
            // outer and an inner gate only connects to the town through the inner gate's passage).
            List<Vec3> gates = loader.GatePositions(id);
            Vec3 inner = gates.OrderBy(g => (g.AsVec2 - centre).Length).FirstOrDefault();
            for (int i = 0; i < gates.Count; i++)
            {
                Vec2 inward = (centre - inner.AsVec2).Normalized();
                Vec2 side = new Vec2(-inward.y, inward.x) * (i % 2 == 0 ? 1.5f : -1.5f);
                Vec3 from = Ground(inner.AsVec2 + inward * 16f + side), post = Ground(inner.AsVec2 + inward * 4f + side);
                Agent guard = SpawnGuard(from, -inward, id);
                if (guard == null) continue;
                Mission.GetMissionBehavior<ReachabilityGuard>()?.MoveTo(guard, post);
                siege.Guards.Add((guard, post));
            }
            if (siege.Guards.Count == 0)
            {
                loader.SetGates(id, false);
                Shut(siege);
            }
            Say($"{id} is under siege! The alarm sounds, the townsfolk run for cover and the guards make for the gates.");
            Log.Info($"siege {id}: declared, {siege.Guards.Count} gate guards running to the gates");
        }

        public void Lift(string id)
        {
            if (!_sieges.TryGetValue(id, out Siege siege))
            {
                return;
            }
            Mission.GetMissionBehavior<NativeSettlementLoader>()?.SetSiege(id, false);
            foreach ((Agent g, Vec3 _) in siege.Guards)
            {
                if (g.IsActive()) g.FadeOut(true, true);
            }
            _sieges.Remove(id);
            _shutAt.Remove(id);
            Say($"The siege of {id} is lifted; the gates open.");
            Log.Info($"siege {id}: lifted");
        }

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void MissionTickBody(float dt)
        {
            _t += dt;
            // Free-play siege toggle (explore.ps1). Not with a campaign: its sieges come from the campaign
            // (LivingWorld's CampaignSiegeSync), and a toggle here got out of step with them for good.
            if (TaleWorlds.CampaignSystem.Campaign.Current == null && Input.IsKeyPressed(InputKey.F10) && Mission.MainAgent != null)
            {
                ToggleNearest();
            }
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            foreach (Siege s in _sieges.Values)
            {
                if (s.GatesShut)
                {
                    continue;
                }
                bool arrived = s.Guards.All(g => !g.Guard.IsActive() || (g.Guard.Position.AsVec2 - g.Post.AsVec2).Length < 3f);
                if (arrived || _t - s.Declared > GuardTimeout)
                {
                    loader?.SetGates(s.Id, false);
                    Shut(s);
                    Say($"The gates of {s.Id} are shut.");
                    Log.Info($"siege {s.Id}: gates shut by the guards after {_t - s.Declared:F0} s ({(arrived ? "guards at their posts" : "timeout")})");
                }
            }
        }

        private void Shut(Siege s)
        {
            s.GatesShut = true;
            _shutAt[s.Id] = _t;
        }

        private void ToggleNearest()
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null)
            {
                return;
            }
            Vec2 me = Mission.MainAgent.Position.AsVec2;
            var nearest = loader.LiveSettlements.OrderBy(l => (l.Centre - me).Length).FirstOrDefault();
            if (nearest.Id == null)
            {
                Say("No settlement nearby.");
                return;
            }
            if (_sieges.ContainsKey(nearest.Id)) Lift(nearest.Id); else Declare(nearest.Id);
        }

        private Agent SpawnGuard(Vec3 at, Vec2 facing, string settlementId)
        {
            try
            {
                BasicCharacterObject c = MBObjectManager.Instance.GetObject<BasicCharacterObject>("guard") ?? Mission.MainAgent.Character;
                var data = new AgentBuildData(c).Team(Mission.PlayerTeam).TroopOrigin(new SideOrigin(c))
                    .Equipment(c.FirstBattleEquipment ?? c.Equipment).InitialPosition(in at).InitialDirection(in facing)
                    .Controller(AgentControllerType.AI).NoHorses(true);
                // troop_livery (R-102): the town's guards in its owner's colours, his banner on their shields.
                if (TaleWorlds.CampaignSystem.Campaign.Current != null)
                {
                    var town = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(settlementId);
                    if (town?.Party != null) global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, town.Party);
                }
                return Mission.SpawnAgent(data);
            }
            catch (Exception ex)
            {
                Log.Info($"siege: guard spawn failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private Vec3 Ground(Vec2 p) => new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 0.3f);

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
