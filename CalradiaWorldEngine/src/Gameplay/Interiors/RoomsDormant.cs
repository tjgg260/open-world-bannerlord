using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// Rooms the player is not in go dormant (CITIES_1200 phase 0, the market A/B of run 20261025_120753): the people in
    /// the interior pockets parked above the town (RoomLife's and the rooms' own) cost ~4-5 ms of main-thread physics
    /// at Epicrotea's market while nobody could see them. An agent inside a loaded pocket the player is not in (more than
    /// <see cref="Away"/> m from him) gets no controller and its physics force-closed; it wakes, controller and physics
    /// as they were, once the player is within <see cref="Near"/> m -- in the room, or at its door's picture. Only
    /// settled agents are touched (AgentLodGuard: 5 s after spawn, mounting or a visuals rebuild). battle_settings
    /// rooms_dormant (1; 0 = rooms always awake).
    /// </summary>
    public sealed class RoomsDormant : MissionLogic
    {
        // (PocketReach / PocketDepth: an interior scene's rooms may lie well off its pocket frame's origin; the pockets stand
        // 400 m+ above the town's ground, so nothing at street level falls inside this band.)
        private const float Every = 0.5f, Away = 120f, Near = 90f, PocketReach = 300f, PocketDepth = 100f;
        private static readonly System.Reflection.MethodInfo ForceClose = typeof(Agent).GetMethod("SetIsPhysicsForceClosed", new[] { typeof(bool) });
        private readonly Dictionary<Agent, AgentControllerType> _asleep = new Dictionary<Agent, AgentControllerType>();
        private InteriorLoader _loader;
        private float _next, _report;
        private int _lastAsleep = -1, _lastIn = -1;
        public int Asleep => _asleep.Count;
        public int Slept, Woken;

        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            if (!BattleSettings.RoomsDormant || mission == null || mission.GetMissionBehavior<RoomsDormant>() != null) return;
            mission.AddMissionBehavior(new RoomsDormant());
        }

        public override void OnMissionTick(float dt)
        {
            if ((_next -= dt) > 0f) return;
            _next = Every;
            Agent me = Agent.Main;
            if (me == null || !me.IsActive()) return;
            if (_loader == null) _loader = Mission.GetMissionBehavior<InteriorLoader>();
            if (_loader == null) return;
            Vec3 at = me.Position;
            try
            {
                var pockets = new List<Vec3>();
                foreach (InteriorLoader.Pocket pk in _loader.Pockets) if (pk.Wanted && !pk.InBuilding) pockets.Add(pk.Frame.origin);   // (a room in its building is at street level: no height test)
                int inRooms = 0, high = 0;
                foreach (Agent a in Mission.Agents)
                {
                    if (a == null || !a.IsActive() || a == me || !a.IsHuman) continue;
                    if (a.Position.z > at.z + 150f) high++;
                    if (InPocket(a.Position, pockets)) inRooms++;
                    bool asleep = _asleep.ContainsKey(a);
                    float d = (a.Position - at).Length;
                    if (asleep)
                    {
                        if (d < Near || !InPocket(a.Position, pockets)) Wake(a);
                        continue;
                    }
                    if (d > Away && InPocket(a.Position, pockets) && Combat.AgentLodGuard.CanTouch(a)) Sleep(a);
                }
                // (Every 30 s on change: whether it engages -- the market test of run 20261025_121851 could not tell.)
                if ((_report -= Every) <= 0f && (_asleep.Count != _lastAsleep || inRooms != _lastIn))
                {
                    _report = 30f;
                    _lastAsleep = _asleep.Count;
                    _lastIn = inRooms;
                    Log.Info($"rooms dormant: {_asleep.Count} asleep of {inRooms} people in {pockets.Count} loaded rooms ({high} agents 150 m+ above the player); {Slept} slept, {Woken} woken so far");
                }
            }
            catch (Exception e)
            {
                Log.Info($"rooms dormant: tick failed: {e.GetType().Name}: {e.Message}");
                _next = 5f;
            }
        }

        private static bool InPocket(Vec3 p, List<Vec3> pockets)
        {
            foreach (Vec3 o in pockets)
                if (Math.Abs(p.z - o.z) < PocketDepth && (p.AsVec2 - o.AsVec2).Length < PocketReach) return true;
            return false;
        }

        private void Sleep(Agent a)
        {
            _asleep[a] = a.Controller;
            a.Controller = AgentControllerType.None;
            ForceClose?.Invoke(a, new object[] { true });
            Slept++;
        }

        private void Wake(Agent a)
        {
            if (!_asleep.TryGetValue(a, out AgentControllerType was)) return;
            _asleep.Remove(a);
            if (!a.IsActive()) return;
            ForceClose?.Invoke(a, new object[] { false });
            a.Controller = was;
            Woken++;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent != null) _asleep.Remove(affectedAgent);
        }

        protected override void OnEndMission()
        {
            foreach (Agent a in new List<Agent>(_asleep.Keys)) Wake(a);
            Log.Info($"rooms dormant: {Slept} slept, {Woken} woken over the mission");
            base.OnEndMission();
        }
    }
}
