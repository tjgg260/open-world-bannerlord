using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Where a panicking or retreating agent runs to, in an open world. The game's choice (Mission.GetClosestFleePosition)
    /// measures a full navmesh path from the agent to every flee point of its side; on the 52 km map (3.5 million
    /// navmesh faces) each of those searches can cover the whole map, and a few hundred routing men froze the game for
    /// over a minute. Here an agent flees straight away from the enemy: the point 200 m off along that line, or where
    /// the navmesh ends before it (a walk along the line through the faces it crosses -- local, no path search).
    /// </summary>
    public class OpenWorldFlee : MissionLogic
    {
        private const float FleeDistance = 200f;
        /// <summary>battle_morale: a way back shorter than this is tried again turned (the angles in order: nearest back first).</summary>
        private const float MinFleeReach = 60f;
        private static readonly float[] Turns = { 0.7854f, -0.7854f, 1.5708f, -1.5708f, 2.3562f, -2.3562f };
        private int _calls;

        /// <summary>Flights whose way straight back was short and was turned (tests and logs).</summary>
        public static int Turned;

        public override void AfterStart()
        {
            Mission.GetOverriddenFleePositionForAgent += FleePosition;
        }

        public override void OnRemoveBehavior()
        {
            Mission.GetOverriddenFleePositionForAgent -= FleePosition;
            base.OnRemoveBehavior();
        }

        private WorldPosition? FleePosition(Agent agent)
        {
            try
            {
                _calls++;
                Vec2 me = agent.Position.AsVec2;
                // The enemy's weight centre from its formations (cheap: medians the formations keep anyway).
                Vec2 sum = Vec2.Zero;
                float weight = 0f;
                foreach (Team team in Mission.Teams)
                {
                    if (agent.Team == null || !team.IsEnemyOf(agent.Team)) continue;
                    foreach (Formation f in team.FormationsIncludingEmpty)
                    {
                        if (f.CountOfUnits == 0) continue;
                        Gameplay.Battle.FormationRecache.FreshMedian(f);   // formation_recache_once: a formation mid-batch has its centre worked out first (one flag read otherwise)
                        Vec2 at = f.CachedMedianPosition.AsVec2;
                        float w = f.CountOfUnits / Math.Max(25f, (at - me).Length);   // near and big formations count most
                        sum += at * w;
                        weight += w;
                    }
                }
                // (No enemy formations, as for the player's men with enemy_formations off: their men's weight centre, a sample of them.)
                if (weight <= 0f && OpenWorldBattles.HoldRouters)
                {
                    foreach (Team team in Mission.Teams)
                    {
                        if (agent.Team == null || !team.IsEnemyOf(agent.Team)) continue;
                        int n = team.ActiveAgents.Count;
                        for (int i = 0, step = Math.Max(1, n / 24); i < n; i += step)
                        {
                            Vec2 at = team.ActiveAgents[i].Position.AsVec2;
                            float w = 1f / Math.Max(25f, (at - me).Length);
                            sum += at * w;
                            weight += w;
                        }
                    }
                }
                Vec2 away = weight > 0f ? me - sum / weight : -agent.LookDirection.AsVec2;
                if (away.LengthSquared < 0.01f) away = -agent.LookDirection.AsVec2;
                away = away.Normalized();
                WorldPosition start = agent.GetWorldPosition();
                Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref start, me + away * FleeDistance);
                // battle_morale: straight back ends at a wall or a drop a few metres off, and the man reached it at once and stood there at
                // morale 0, two metres from the enemy (fieldmorale run 20261105_003834). The way most nearly back that goes farthest.
                if (BattleSettings.BattleMorale && (end.AsVec2 - me).Length < MinFleeReach)
                {
                    foreach (float turn in Turns)
                    {
                        float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn);
                        Vec2 dir = new Vec2(away.x * c - away.y * s, away.x * s + away.y * c);
                        WorldPosition from = agent.GetWorldPosition();
                        Vec3 e = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, me + dir * FleeDistance);
                        if ((e.AsVec2 - me).Length > (end.AsVec2 - me).Length + 5f) end = e;
                        if ((end.AsVec2 - me).Length >= MinFleeReach) break;
                    }
                    Turned++;
                }
                return new WorldPosition(Mission.Scene, UIntPtr.Zero, end, false);
            }
            catch (Exception e)
            {
                if (_calls < 5) Log.Info($"open world flee: {e.GetType().Name}: {e.Message}");
                return null;   // the game's own choice
            }
        }
    }
}
