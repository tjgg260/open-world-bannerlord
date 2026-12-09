using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The engine sends an AI agent whose target has no navmesh path straight at it -- through town walls and shut
    /// gates. In an open world with sealed settlements that happens all the time (an army ordered into a besieged
    /// town), so: a few AI agents per tick have their movement target checked with their own pathfinder; one that is
    /// unreachable is held at the reachable point closest to it along the way, and released back to its original
    /// target once that is reachable again (gates opened). Townsfolk are left alone (they walk to doors, then go in).
    /// </summary>
    public class ReachabilityGuard : MissionBehavior
    {
        private const int PerTick = 40;
        private const float Interval = 0.25f;
        private const float Unreachable = 1e6f;

        private sealed class Held
        {
            public Vec3 Target;
            public Vec3 HoldAt;
            public float Since;
        }

        private readonly Dictionary<Agent, Held> _held = new Dictionary<Agent, Held>();
        private readonly Dictionary<Agent, float> _firstSeen = new Dictionary<Agent, float>();
        private readonly Dictionary<Agent, Vec3> _desired = new Dictionary<Agent, Vec3>();
        private float _t, _timer;
        private int _cursor;

        public int HeldCount => _held.Count;
        public int TotalHeld { get; private set; }
        /// <summary>Agents left to their own AI (a siege assault's men: native siege AI plans its own ladder routes).</summary>
        public static System.Func<Agent, bool> Exempt;

        /// <summary>Agents aboard ships and in sea battles (Gameplay/Naval sets it once; kept apart from <see cref="Exempt"/>,
        /// which fights set and clear): a deck's navmesh and the boarding bridges between ships are runtime pieces the
        /// path query does not see joined, so crews crossing to the enemy were held where they stood.</summary>
        public static System.Func<Agent, bool> ShipExempt;

        public bool IsHeld(Agent a) => _held.ContainsKey(a);

        /// <summary>Scripted move through the guard: the agent heads for the position, and is held short of it while
        /// it is unreachable. (A scripted target can't be read back from the engine, so our own moves register it.)</summary>
        public void MoveTo(Agent a, Vec3 position)
        {
            _desired[a] = position;
            _held.Remove(a);
            Vec3 go = position;
            if (!Reachable(a, position))
            {
                // Never hand the engine an unreachable target (it re-runs a failing path search every frame).
                go = ClosestReachable(a, position) ?? a.Position;
                _held[a] = new Held { Target = position, HoldAt = go, Since = _t };
            }
            WorldPosition wp = new WorldPosition(Mission.Scene, go);
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>Forget the agent's scripted move and let its own AI (combat) take over.</summary>
        public void Release(Agent a)
        {
            _desired.Remove(a);
            _held.Remove(a);
            if (a.IsActive()) a.DisableScriptedMovement();
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Forgets a removed agent: _firstSeen took every AI human ever met, and _desired every scripted move,
        /// and kept them (with their characters, equipment, formations) for the whole mission.</summary>
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _held.Remove(affectedAgent);
            _desired.Remove(affectedAgent);
            _firstSeen.Remove(affectedAgent);
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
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
            if ((_timer -= dt) > 0f || Mission.Scene == null)
            {
                return;
            }
            _timer = Interval;
            Townsfolk folk = Mission.GetMissionBehavior<Townsfolk>();
            // Held agents: release when the original target is reachable again, drop dead ones.
            foreach (Agent a in _held.Keys.ToList())
            {
                Held h = _held[a];
                if (!a.IsActive())
                {
                    _held.Remove(a);
                    _desired.Remove(a);
                    continue;
                }
                if (_t - h.Since > 3f)
                {
                    Vec3 target = h.Target;
                    if (Reachable(a, target))
                    {
                        if (_desired.ContainsKey(a))
                        {
                            WorldPosition wp = new WorldPosition(Mission.Scene, target);
                            a.SetScriptedPosition(ref wp, false);
                        }
                        else
                        {
                            a.DisableScriptedMovement();   // a formation's man: back to his formation's orders
                        }
                        _held.Remove(a);
                        Log.Info($"reachability: agent {a.Index} released towards ({target.x:F0},{target.y:F0})");
                    }
                    h.Since = _t;
                }
            }
            List<Agent> agents = Mission.Agents;
            if (agents.Count == 0)
            {
                return;
            }
            for (int n = 0; n < PerTick && n < agents.Count; n++)
            {
                _cursor = (_cursor + 1) % agents.Count;
                Agent a = agents[_cursor];
                if (!a.IsActive() || !a.IsHuman || !a.IsAIControlled || _held.ContainsKey(a) || folk?.Owns(a) == true || Exempt?.Invoke(a) == true || ShipExempt?.Invoke(a) == true)
                {
                    continue;
                }
                if (!_firstSeen.TryGetValue(a, out float seen))
                {
                    _firstSeen[a] = _t;   // path queries are not valid on an agent's first ticks
                    continue;
                }
                if (_t - seen < 2f)
                {
                    continue;
                }
                Vec3 target;
                if (_desired.TryGetValue(a, out Vec3 desired))
                {
                    target = desired;
                }
                else
                {
                    // Formation / order movement; (0, 0) = no target.
                    Vec2 t2 = a.GetTargetPosition();
                    if (!t2.IsValid || t2.LengthSquared < 1f)
                    {
                        continue;
                    }
                    target = Ground(t2);
                }
                if ((target.AsVec2 - a.Position.AsVec2).Length < 6f)
                {
                    continue;
                }
                if (Reachable(a, target))
                {
                    continue;
                }
                string why = _why;   // (ClosestReachable asks again)
                Vec3? hold = ClosestReachable(a, target);
                if (hold == null)
                {
                    continue;
                }
                WorldPosition wp = new WorldPosition(Mission.Scene, hold.Value);
                a.SetScriptedPosition(ref wp, false);
                _held[a] = new Held { Target = target, HoldAt = hold.Value, Since = _t };
                TotalHeld++;
                Log.Info($"reachability: agent {a.Index} had no path to ({target.x:F0},{target.y:F0}); held at ({hold.Value.x:F0},{hold.Value.y:F0}) ({why})");
            }
        }

        /// <summary>Where the agent can get towards the target: the last point on the navmesh along the straight line
        /// from the agent (a walk through the faces the line crosses). It used to step back from the target in 8 m steps
        /// with a path query each (up to 30): every failed query explores all it can reach, which on the whole-map
        /// navmesh (3.5M faces) made frames take 50-80 ms while a mirrored party was out of reach.</summary>
        private Vec3? ClosestReachable(Agent a, Vec3 target)
        {
            WorldPosition start = a.GetWorldPosition();
            Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref start, target.AsVec2);
            return (end.AsVec2 - a.Position.AsVec2).LengthSquared < 1f || !Reachable(a, end) ? a.Position : end;
        }

        /// <summary>Whether the target lies on the agent's navmesh island (its connected part of the navmesh): a face
        /// lookup at each end, no path search. A path query to an unreachable point explores everything it can reach
        /// -- millions of faces on the whole-map navmesh -- and the engine re-tries it every frame for an agent sent
        /// there: mirrored parties near a town took frames to over a second.</summary>
        private bool Reachable(Agent a, Vec3 target)
        {
            // The agent's own end: the face the engine has him on (his WorldPosition), else looked up like the target. (Run
            // 20261108_074706: the hillside walker was still held with the target's face found -- his own 3D lookup, at his feet on
            // the same 21 degree quad, had none of the retries.)
            var from = PathFaceRecord.NullFaceRecord;
            try
            {
                System.UIntPtr mine = a.GetWorldPosition().GetNavMesh();
                if (mine != System.UIntPtr.Zero) from = Mission.Scene.GetPathFaceRecordFromNavMeshFacePointer(mine);
            }
            catch (System.Exception) { from = PathFaceRecord.NullFaceRecord; }
            if (!from.IsValid()) from = FaceAt(a.Position);
            PathFaceRecord to = FaceAt(target);
            // No face at either end: the guard can't judge it and leaves the agent to the engine -- a held walker with a path is the
            // worse fault, and the expensive case, a face on another island, is still caught below.
            if (!from.IsValid() || !to.IsValid())
            {
                if (++_faceless <= 20)
                    Log.Info($"reachability: agent {a.Index}: no navmesh face {(from.IsValid() ? "" : $"at him ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F0})")}" +
                             $"{(from.IsValid() || to.IsValid() ? "" : " or ")}{(to.IsValid() ? "" : $"at his target ({target.x:F0},{target.y:F0},{target.z:F0})")} -- not held");
                return true;
            }
            _why = $"island {from.FaceIslandIndex} against the target's {to.FaceIslandIndex}";
            return from.FaceIslandIndex == to.FaceIslandIndex;
        }

        /// <summary>The navmesh face at a point: the 3D lookup there, then above and below, then under it in plan with height
        /// ignored. (On steep ground the world's flat 32 m grid quads sit metres off the terrain: a target at terrain + 0.5 m found
        /// no face and the agent was held with a valid path, 13 m short of a rock on a ~21 degree hillside, run 20261107_224535;
        /// still with +-8 m, run 20261108_073756, where hy0's quad rises 45.1 -> 55.8 m along one side.)</summary>
        private PathFaceRecord FaceAt(Vec3 p)
        {
            var f = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref f, p, true);
            for (int i = 0; !f.IsValid() && i < LookupDz.Length; i++)
            {
                f = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref f, p + new Vec3(0f, 0f, LookupDz[i]), true);
            }
            // Then the engine's own placement of a position on the navmesh (WorldPosition, as every agent move uses it).
            // NOT the Vec2 GetNavMeshFaceIndex(.., isRegion1, .., ignoreHeight) overload: it reads the scene's navmesh region map
            // (navmesh +0x5a8 -- the navmesh at scene +0x2da0 -- set only by SetNavMeshRegionMap, which our worlds never call) for a face that passes its test, and
            // crashed the game at Native+0x4CB50B reading 0x1 (run 20261108_080822, a quest giver just put back on the navmesh).
            if (!f.IsValid())
            {
                try
                {
                    System.UIntPtr face = new WorldPosition(Mission.Scene, p).GetNavMesh();
                    if (face != System.UIntPtr.Zero) f = Mission.Scene.GetPathFaceRecordFromNavMeshFacePointer(face);
                }
                catch (System.Exception) { f = PathFaceRecord.NullFaceRecord; }
            }
            return f;
        }

        private int _faceless;
        private string _why = "";

        private Vec3 Ground(Vec2 p) => new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 0.5f);

        private static readonly float[] LookupDz = { 2f, -2f, 5f, -5f, 8f, -8f, 12f, -12f };
    }
}
