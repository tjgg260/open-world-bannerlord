using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    public partial class PartyPresence
    {
        /// <summary>A leg's end at most this far from the man: a path search stays local (OpenWorldFlee, AStarCapPatch).</summary>
        private const float ChaseLegMax = 60f;
        /// <summary>How far ahead of his place a man aims. A scripted move slows down as it arrives: at a gallop a target at his
        /// place would have riders pulling up every second.</summary>
        private const float ChaseLeadSeconds = 3f, ChaseLeadMax = 40f;

        private int _chaseBudget;

        /// <summary>One man of a party in a chase (PartyPursuit), one update: he rides or runs at the party's chase speed, a
        /// little more to regain his place, never unlimited (a party's blown horses stay blown). His next target is a short
        /// leg ahead of his place in the column, as far as the navmesh runs straight that way (a walk through the faces the
        /// line crosses, no search, so the path to it is trivial). Stopped by a wall or a bank he paths to his place, under the
        /// chase's A* cap, if it is on his island at all; a man left far behind is caught up where nobody sees, as ever.</summary>
        private void ChaseLeg(Group g, Man m, Vec2 slot)
        {
            Agent a = m.Agent;
            Vec2 at = a.Position.AsVec2;
            float behind = (at - slot).Length;
            a.SetMaximumSpeedLimit(Math.Max(1.2f, g.Chase * (behind > 8f ? 1.35f : 1.05f)), false);
            if (behind > CatchUpDistance && _now - m.CaughtUpAt > 10f && Hidden(a.Position) && OnNavmesh(slot, out Vec3 there) && Hidden(there))
            {
                a.TeleportToPosition(there);
                m.LastTarget = Vec2.Invalid;
                m.CaughtUpAt = _now;
                g.CatchUps++;
                CatchUps++;
                return;
            }
            Vec2 aim = slot + g.Heading * Math.Min(ChaseLeadMax, g.Chase * ChaseLeadSeconds);
            float reach = (aim - at).Length;
            if (reach > ChaseLegMax) aim = at + (aim - at) * (ChaseLegMax / reach);
            // Still on a leg that points the right way, and not yet near its end.
            if (m.LastTarget.IsValid && (at - m.LastTarget).Length > g.Chase * 1.2f + 3f && (m.LastTarget - aim).Length < 12f) return;
            if (_chaseBudget-- <= 0) return;
            WorldPosition from = a.GetWorldPosition();
            Vec3 target = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, aim);
            if ((target.AsVec2 - at).LengthSquared < 16f && !SameIsland(a, slot, out target)) return;
            m.LastTarget = target.AsVec2;
            WorldPosition wp = new WorldPosition(Mission.Scene, target);
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>A point on the navmesh at or near p, on the man's own island (ReachabilityGuard's face lookups: no search).</summary>
        private static bool SameIsland(Agent a, Vec2 p, out Vec3 pos)
        {
            if (!OnNavmesh(p, out pos)) return false;
            var from = PathFaceRecord.NullFaceRecord;
            var to = PathFaceRecord.NullFaceRecord;
            Mission.Current.Scene.GetNavMeshFaceIndex(ref from, a.Position, true);
            Mission.Current.Scene.GetNavMeshFaceIndex(ref to, pos, true);
            return from.IsValid() && to.IsValid() && from.FaceIslandIndex == to.FaceIslandIndex;
        }
    }
}
