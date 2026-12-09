using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The quay of a port town (battle_settings naval_port_life; the quay side only -- the taverns' casts are the towns
    /// lane's): within <see cref="ShowRadius"/> of a port town's quay (PortQuays), a few sailors loaf by the moored ships
    /// by day and night, and after dark (19:30-05:30) dockers with torches carry between the berth's edge and the quay,
    /// back and forth (scripted walks, a crate's weight in each pace: they walk, not run). They go with the light at dawn
    /// or when the player is gone. By day the yard's own (naval_port_workers; the culture's Shipwright and ShipyardWorker, as
    /// native's PortCharactersCampaignBehavior casts them) stand up the quay: no dialogue yet, the harbourmaster has the port.
    /// </summary>
    public class PortLife : MissionLogic
    {
        public const float ShowRadius = 450f, HideRadius = 600f;

        private sealed class Hand
        {
            public Agent Agent;
            public Vec3 A, B;
            public bool ToB;
            public float Turn;
        }

        private sealed class Quay
        {
            public Settlement Town;
            public List<Hand> Sailors = new List<Hand>();
            public List<Hand> Dockers = new List<Hand>();
            public List<Hand> Yard = new List<Hand>();
        }

        private readonly Dictionary<Settlement, Quay> _quays = new Dictionary<Settlement, Quay>();
        private List<Settlement> _ports;
        private float _next;

        public int People => _quays.Values.Sum(q => q.Sailors.Count + q.Dockers.Count + q.Yard.Count);
        public int YardHands => _quays.Values.Sum(q => q.Yard.Count);
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalPortLife || Campaign.Current == null || Mission.CurrentTime < _next) return;
            _next = Mission.CurrentTime + 1f;
            try { Tick(); }
            catch (Exception e)
            {
                Log.Info($"port life: {e.GetType().Name}: {e.Message}");
                _next = Mission.CurrentTime + 15f;
            }
        }

        protected override void OnEndMission()
        {
            foreach (Quay q in _quays.Values) Clear(q.Sailors.Concat(q.Dockers).Concat(q.Yard));
            _quays.Clear();
        }

        private static bool Night()
        {
            float h = CampaignTicker.Hour;
            return h > 19.5f || h < 5.5f;
        }

        private void Tick()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || Mission.Mode == MissionMode.Battle) return;
            if (_ports == null) _ports = Settlement.All.Where(s => s.IsTown && s.HasPort && PortQuays.HasScene(s, out _, out _)).ToList();
            Vec2 here = me.Position.AsVec2;
            bool night = Night();
            foreach (Settlement s in _ports)
            {
                float d = (PortQuays.Quay(s) - here).Length;
                _quays.TryGetValue(s, out Quay q);
                if (q != null && (d > HideRadius || s.IsUnderSiege))
                {
                    Clear(q.Sailors.Concat(q.Dockers).Concat(q.Yard));
                    _quays.Remove(s);
                    continue;
                }
                if (d > ShowRadius || s.IsUnderSiege) continue;
                if (q == null) _quays[s] = q = new Quay { Town = s };
                if (q.Sailors.Count == 0) Fill(q, false);
                if (night && q.Dockers.Count == 0) Fill(q, true);
                if (!night && q.Dockers.Count > 0) { Clear(q.Dockers); q.Dockers.Clear(); }
                if (BattleSettings.NavalPortWorkers && !night && q.Yard.Count == 0) FillYard(q);
                if (night && q.Yard.Count > 0) { Clear(q.Yard); q.Yard.Clear(); }
                Walk(q.Dockers);
            }
        }

        private void Fill(Quay q, bool dockers)
        {
            Settlement s = q.Town;
            Scene scene = Mission.Scene;
            Vec2 quay = PortQuays.Quay(s);
            Vec2 gate = LivingWorld.MapToScene(s.GatePosition.ToVec2());
            if (!PortQuays.Berth(scene, s, out Vec2 berth, out _, out _)) berth = quay;
            Vec3 edge = Ferry.Land(berth, gate);            // the quay's edge nearest the berth
            if (!edge.IsValid) return;
            Vec2 inland = (gate - edge.AsVec2).LengthSquared > 1f ? (gate - edge.AsVec2).Normalized() : new Vec2(1f, 0f);
            Vec3 yard = Ferry.Land(edge.AsVec2 + inland * 30f, gate);   // a few paces up the quay
            if (!yard.IsValid) yard = edge;
            CharacterObject c = s.Culture?.Townsman ?? s.Culture?.Villager;
            if (c == null) return;
            ItemObject torch = MBObjectManager.Instance.GetObject<ItemObject>("torch");
            int n = dockers ? 3 : 2;
            for (int i = 0; i < n; i++)
            {
                Vec2 side = inland.LeftVec() * (4f * (i - n / 2f));
                Vec3 a = new Vec3(edge.x + side.x, edge.y + side.y, edge.z);
                Vec3 b = new Vec3(yard.x + side.x, yard.y + side.y, yard.z);
                Equipment clothes = (c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone();
                for (EquipmentIndex k = EquipmentIndex.WeaponItemBeginSlot; k < EquipmentIndex.NumAllWeaponSlots; k++) clothes[k] = EquipmentElement.Invalid;
                if (dockers && torch != null) clothes[EquipmentIndex.WeaponItemBeginSlot] = new EquipmentElement(torch);
                Vec3 at = dockers ? (i % 2 == 0 ? a : b) : a + new Vec3(inland.x * 2f, inland.y * 2f, 0f);
                Vec2 face = dockers ? inland : -inland;   // sailors look out at the ships
                Agent ag = Mission.SpawnAgent(new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SimpleAgentOrigin(c, -1, null, default)).Equipment(clothes)
                    .InitialPosition(in at).InitialDirection(in face).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(!dockers));
                if (ag == null) continue;
                if (dockers && torch != null) ag.WieldInitialWeapons();
                if (!dockers) ag.SetMaximumSpeedLimit(0.01f, false);
                var h = new Hand { Agent = ag, A = a, B = b, ToB = i % 2 == 0, Turn = Mission.CurrentTime + 2f + i * 3f };
                (dockers ? q.Dockers : q.Sailors).Add(h);
            }
            Log.Info($"port life: {(dockers ? "dockers with torches" : "sailors")} on the quay of {s.Name} ({n})");
        }

        /// <summary>The shipwright and two yard workers, a few paces up the quay from the berth's edge, looking out at the ships.</summary>
        private void FillYard(Quay q)
        {
            Settlement s = q.Town;
            Scene scene = Mission.Scene;
            Vec2 gate = LivingWorld.MapToScene(s.GatePosition.ToVec2());
            if (!PortQuays.Berth(scene, s, out Vec2 berth, out _, out _)) berth = PortQuays.Quay(s);
            Vec3 edge = Ferry.Land(berth, gate);
            if (!edge.IsValid) return;
            Vec2 inland = (gate - edge.AsVec2).LengthSquared > 1f ? (gate - edge.AsVec2).Normalized() : new Vec2(1f, 0f);
            CharacterObject[] cast = { s.Culture?.Shipwright, s.Culture?.ShipyardWorker, s.Culture?.ShipyardWorker };
            for (int i = 0; i < cast.Length; i++)
            {
                CharacterObject c = cast[i];
                if (c == null) continue;
                Vec3 at = Ferry.Land(edge.AsVec2 + inland * 12f + inland.LeftVec() * (10f * (i - 1)), gate);
                if (!at.IsValid) continue;
                Vec2 face = -inland;
                Agent ag = Mission.SpawnAgent(new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SimpleAgentOrigin(c, -1, null, default))
                    .Equipment((c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone()).InitialPosition(in at).InitialDirection(in face)
                    .Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true));
                if (ag == null) continue;
                ag.SetMaximumSpeedLimit(0.01f, false);
                q.Yard.Add(new Hand { Agent = ag, A = at, B = at });
            }
            Log.Info($"port life: the yard's people on the quay of {s.Name} ({q.Yard.Count})");
        }

        /// <summary>The dockers' round: to the other end every ~25 s, at a walk.</summary>
        private void Walk(List<Hand> hands)
        {
            foreach (Hand h in hands)
            {
                if (h.Agent == null || !h.Agent.IsActive() || Mission.CurrentTime < h.Turn) continue;
                Vec3 to = h.ToB ? h.B : h.A;
                h.ToB = !h.ToB;
                h.Turn = Mission.CurrentTime + 22f + MBRandom.RandomFloat * 8f;
                var wp = new WorldPosition(Mission.Scene, to);
                h.Agent.SetMaximumSpeedLimit(1.1f, false);
                h.Agent.SetScriptedPosition(ref wp, false);
            }
        }

        private static void Clear(IEnumerable<Hand> hands)
        {
            foreach (Hand h in hands.ToList())
            {
                if (h.Agent != null && h.Agent.IsActive()) h.Agent.FadeOut(true, true);
            }
        }
    }
}
