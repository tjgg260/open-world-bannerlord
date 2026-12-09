using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// What a running assault's engines are doing, for tests (SiegeSpike, SiegeCampaignTest): enough to say where
    /// climbing breaks. Per ladder: its state, its face group (present, attached), the wall-top barriers it removes, its
    /// attackers' queue, the attackers at its foot / on its faces / on the wall top above it, and the navmesh along it (face,
    /// id, island at the foot and the wall top; a path from foot to top). Per tower: arrival, gate standing point, path to
    /// it. Who each engine is a detachment of, the attackers' formations and behaviours, lanes, the outer gate, tactics, the
    /// navmesh walks the ladder queues had cut short (NavWalkDepthPatch) and the A* cap in force.
    /// </summary>
    public static class SiegeDiagnostics
    {
        private static int _cutShortBefore;

        // Each IsAnyFaceWithId is a ~40 ms whole-map face scan (2 per ladder a report: ~350 ms report frames, run 20261021_141243).
        // Imported faces never leave the scene, so an id found once stays found; misses are asked again.
        private static readonly HashSet<int> _present = new HashSet<int>();
        private static Mission _presentMission;
        internal static readonly bool WorldStatePresentMission = WorldStatics.Register("SiegeDiagnostics._presentMission", () => _presentMission = null, () => _presentMission != null ? 1 : 0);

        private static readonly FieldInfo NavStart = typeof(MissionObject).GetField("DynamicNavmeshIdStart", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static int TowerNavStart(MissionObject m) { try { return NavStart?.GetValue(m) is int v ? v : -1; } catch (Exception) { return -1; } }

        private static bool HasFaces(Mission mission, int id)
        {
            if (_presentMission != mission) { _present.Clear(); _presentMission = mission; }
            if (_present.Contains(id)) return true;
            if (!mission.Scene.IsAnyFaceWithId(id)) return false;
            _present.Add(id);
            return true;
        }

        public static List<string> Report(Mission mission, SiegeLayer layer, SiegeAssault assault, IEnumerable<Agent> attackerAgents)
        {
            if (SiegeCallProfile.Active) SiegeCallProfile.Report("the assault's first report", true);   // the first seconds of the fight
            var lines = new List<string>();
            var att = attackerAgents.Where(x => x.IsActive()).ToList();
            var machines = layer.Objects.OfType<UsableMachine>().Where(m => m is SiegeLadder || m is SiegeTower || m is BatteringRam).ToList();
            int cut = NavWalkDepthPatch.CutShort;
            lines.Add($"engines: {string.Join("; ", machines.Select(m => $"{m.GetType().Name}{(m.IsDisabled ? " disabled" : "")} {Prop(m, "State")} " + (m is SiegeTower tw ? "arrived " + tw.HasArrivedAtTarget : m is BatteringRam br ? "arrived " + br.HasArrivedAtTarget : "") + $" users {m.UserCountNotInStruckAction} at ({m.GameEntity.GlobalPosition.x:F0},{m.GameEntity.GlobalPosition.y:F0})"))}" +
                      $"; ladder-queue walks cut short {(cut < 0 ? "?" : (cut - _cutShortBefore).ToString())} (total {cut}); A* cap {(AStarCapPatch.Installed ? (AStarCapPatch.CurrentCap == int.MaxValue ? "none" : AStarCapPatch.CurrentCap.ToString()) : "not installed")}");
            _cutShortBefore = Math.Max(0, cut);
            // Round 3 (not yet run): the ladder face gate (switches, drifts, each ladder's hold), the island patch, the
            // outcome rules' foothold.
            if (assault.Ladders != null) lines.Add(assault.Ladders.Report());
            lines.Add(SiegeNavFaces.Status);
            lines.Add($"outcome: {assault.Outcome}{(assault.Outcome != SiegeAssault.Result.Undecided ? " -- " + assault.DecidedBecause : "")}; foothold {(assault.Rules.Foothold ? "held" : "none")}");
            // The attackers counted inside the castle (SiegeAssault.IsInside): where, on which face, at what navmesh height --
            // for checking the world's "inside" face ids at those spots.
            var activeAtt = mission.Agents.Where(a => a.IsActive() && a.Team == assault.Attackers).ToList();
            var byLookup = activeAtt.Where(SiegeAssault.IsInside).ToList();
            int staleOnly = activeAtt.Count(a => a.GetCurrentNavigationFaceId() % 10 == 1 && !SiegeAssault.IsInside(a));
            lines.Add($"inside by lookup {byLookup.Count} (face ids: {string.Join(", ", byLookup.GroupBy(SiegeAssault.FaceIdAt).OrderByDescending(g => g.Count()).Take(4).Select(g => g.Key + " x" + g.Count()))}); " +
                      $"cached id 1 only (stale) {staleOnly}");
            var inside = byLookup;
            if (inside.Count > 0)
                lines.Add($"inside attackers {inside.Count}: " + string.Join("; ", inside.Take(6).Select(a =>
                    $"({a.Position.x:F1},{a.Position.y:F1},{a.Position.z:F1}) face {SiegeAssault.FaceIdAt(a)}{(layer != null && layer.NavIds.ContainsValue(SiegeAssault.FaceIdAt(a)) ? " (LAYER id)" : " (world id)")} (agent's cached {a.GetCurrentNavigationFaceId()}) navmesh z {a.GetWorldPosition().GetNavMeshZ():F1} terrain {mission.Scene.GetTerrainHeight(a.Position.AsVec2, true):F1}")));
            var bf = BindingFlags.Instance | BindingFlags.NonPublic;
            object F(object o, Type ty, string name) { try { return ty.GetField(name, bf)?.GetValue(o); } catch (Exception) { return null; } }
            float Ground(Vec3 p) => mission.Scene.GetTerrainHeight(p.AsVec2, true);
            foreach (SiegeLadder l in machines.OfType<SiegeLadder>().Where(l => !l.IsDisabled))
            {
                var barriers = F(l, typeof(SiegeLadder), "_aiBarriers") as List<GameEntity>;
                var queue = F(l, typeof(SiegeLadder), "_queueManagerForAttackers");
                var queued = queue != null ? F(queue, queue.GetType(), "_queuedAgents") as List<Agent> : null;
                Vec3 foot = l.GameEntity.GlobalPosition;
                Vec3 top = l.TargetCastlePosition is ICastleKeyPosition key ? key.MiddleFrame.Origin.GetGroundVec3() : foot;
                int id = l.OnWallNavMeshId;
                int atFoot = att.Count(a => (a.Position.AsVec2 - foot.AsVec2).Length < 12f && a.Position.z - Ground(a.Position) < 3f);
                int onFaces = att.Count(a => a.GetCurrentNavigationFaceId() == id);
                int onTop = att.Count(a => (a.Position.AsVec2 - top.AsVec2).Length < 20f && Math.Abs(a.Position.z - top.z) < 3f);
                lines.Add($"ladder {l.State} at ({foot.x:F0},{foot.y:F0}) -> wall {(l.TargetCastlePosition as MissionObject)?.GameEntity.Name ?? "NONE"}: face id {id} " +
                          $"{(HasFaces(mission, id) ? "present" : "MISSING")}, wall barriers {barriers?.Count.ToString() ?? "?"} " +
                          $"({barriers?.Count(b => b.IsVisibleIncludeParents()).ToString() ?? "?"} visible), queued {queued?.Count(a => a != null).ToString() ?? "?"}, " +
                          $"standing points {l.StandingPoints.Count(sp => sp.HasUser)}/{l.StandingPoints.Count}; attackers at the foot {atFoot}, on its faces {onFaces}, on the wall top {onTop}");
                lines.Add("  " + LadderFaces(mission, id, foot, top));
                // Who may push it up: native costs an agent for a slot by the path from the standing point's own position
                // (UsableMachine.GetExactCostOfAgentAtSlot); no path = never chosen. The face each point resolves to (any /
                // enabled only) and the path from the nearest attacker (round 3, town_V1: ladders OnLand all assault, 0/4 used).
                Agent near = att.OrderBy(a => (a.Position - foot).LengthSquared).FirstOrDefault();
                lines.Add("  standing points: " + string.Join("; ", l.StandingPoints.Select((sp, k) =>
                {
                    Vec3 p = sp.GameEntity.GlobalPosition;
                    var any = PathFaceRecord.NullFaceRecord;
                    var on = PathFaceRecord.NullFaceRecord;
                    mission.Scene.GetNavMeshFaceIndex(ref any, p, false);
                    mission.Scene.GetNavMeshFaceIndex(ref on, p, true);
                    string path = "-";
                    if (near != null)
                    {
                        var a = new WorldPosition(mission.Scene, p);
                        var b = near.GetWorldPosition();
                        path = mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.37f, out float d) && d < 1e20f ? $"{d:F0} m" : "NO PATH";
                    }
                    return $"{k} {(sp.IsDeactivated ? "off" : "on")}{(sp.HasUser ? " used" : "")} at z {p.z:F1}: face id {any.FaceGroupIndex}" +
                           $"{(any.FaceIndex != on.FaceIndex ? $" (DISABLED; enabled one below: id {on.FaceGroupIndex})" : "")}, from the nearest attacker {path}";
                })));
                // The queue's users: those released onto the ladder. Native releases the next only while fewer than
                // _maxRunnerCount of them are off the ladder face, and drops one only once he is _zDifferenceToStopUsing up
                // or farther than _distanceToStopUsing2d away (LadderQueueManager.OnTickParallelAux).
                if (queue != null && F(queue, queue.GetType(), "_userAgents") is List<Agent> users && users.Count > 0)
                    lines.Add("  queue users: " + string.Join("; ", users.Where(u => u != null).Take(4).Select(u =>
                        $"({u.Position.x:F1},{u.Position.y:F1},{u.Position.z:F1}) {u.Position.z - foot.z:F1} m up, {(u.Position.AsVec2 - foot.AsVec2).Length:F1} m off, " +
                        $"face {u.GetCurrentNavigationFaceId()}, speed {u.Velocity.Length:F1}, action {u.GetCurrentAction(0).Index}/{u.GetCurrentAction(1).Index}, " +
                        $"movement {u.MovementLockedState}, scripted {u.GetScriptedFlags()}")));
                // The men on the ladder itself: where they are, how high above the ground, moving or not, and in what action
                // (a climb that stalls shows here).
                var climbers = att.Where(a => a.GetCurrentNavigationFaceId() == id).Take(3).ToList();
                if (climbers.Count > 0)
                    lines.Add("  on the ladder: " + string.Join("; ", climbers.Select(a =>
                        $"({a.Position.x:F1},{a.Position.y:F1},{a.Position.z:F1}) {a.Position.z - Ground(a.Position):F1} m up, speed {a.Velocity.Length:F1}, " +
                        $"action {a.GetCurrentAction(0).Index}, {(a.IsUsingGameObject ? "using " + a.CurrentlyUsedGameObject?.GetType().Name : "")}")));
                if (l.State == SiegeLadder.LadderState.OnWall)
                    lines.Add($"  navmesh: foot {Face(mission, foot)} | wall top {Face(mission, top)} | path foot->top {PathLen(mission, foot, top)}");
            }
            // The ram's frame (user's town_EN1 siege, 2026-10-21: the ram stuck at the stone bridge's outer end, turned across
            // it): where it stands, its height over the terrain, its heading, who pushes it.
            foreach (BatteringRam ram in machines.OfType<BatteringRam>().Where(x => !x.IsDisabled))
            {
                MatrixFrame rf = ram.GameEntity.GetGlobalFrame();
                float yaw = (float)(Math.Atan2(rf.rotation.f.y, rf.rotation.f.x) * 180.0 / Math.PI);
                lines.Add($"ram: at ({rf.origin.x:F1},{rf.origin.y:F1},{rf.origin.z:F1}), {rf.origin.z - Ground(rf.origin):F1} m over the terrain, heading {yaw:F0} deg, " +
                          $"pitch {Math.Asin(Math.Max(-1f, Math.Min(1f, rf.rotation.f.z))) * 180.0 / Math.PI:F0} deg; arrived {ram.HasArrivedAtTarget}, state {ram.State}; " +
                          $"standing points {ram.StandingPoints.Count(sp => sp.HasUser)}/{ram.StandingPoints.Count}, users {ram.UserCountNotInStruckAction}");
            }
            foreach (SiegeTower tw in machines.OfType<SiegeTower>().Where(x => !x.IsDisabled))
            {
                var barriers = F(tw, typeof(SiegeTower), "_aiBarriers") as List<GameEntity>;
                var gateSp = F(tw, typeof(SiegeTower), "_gateStandingPoint") as StandingPoint;
                lines.Add($"tower {tw.State} arrived {tw.HasArrivedAtTarget}: wall barriers {barriers?.Count.ToString() ?? "?"}, gate standing point " +
                          $"{(gateSp == null ? "NONE" : $"deactivated {gateSp.IsDeactivated}, user {(gateSp.HasUser ? "yes" : "no")}, at z {gateSp.GameEntity.GlobalPosition.z:F1}")}, " +
                          $"dynamic navmesh from {TowerNavStart(tw)}");
                // Who can reach the tower (user, build 32: "men climb the ladders but not the siege towers"): its own face ids,
                // and each standing point's face and path from the nearest attacker (native costs a slot by that path).
                int start = TowerNavStart(tw);
                if (start > 0)
                    lines.Add($"  tower faces: " + string.Join(", ", Enumerable.Range(1, 7).Select(k => $"+{k} {(HasFaces(mission, start + k) ? "present" : "none")}")));
                Agent nearT = att.OrderBy(a => (a.Position - tw.GameEntity.GlobalPosition).LengthSquared).FirstOrDefault();
                lines.Add("  tower standing points: " + string.Join("; ", tw.StandingPoints.Select((sp, k) =>
                {
                    Vec3 p = sp.GameEntity.GlobalPosition;
                    var any = PathFaceRecord.NullFaceRecord;
                    var on = PathFaceRecord.NullFaceRecord;
                    mission.Scene.GetNavMeshFaceIndex(ref any, p, false);
                    mission.Scene.GetNavMeshFaceIndex(ref on, p, true);
                    string path = "-";
                    if (nearT != null)
                    {
                        var a = new WorldPosition(mission.Scene, p);
                        var b = nearT.GetWorldPosition();
                        path = mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.37f, out float d) && d < 1e20f ? $"{d:F0} m" : "NO PATH";
                    }
                    return $"{k} {(sp.IsDeactivated ? "off" : "on")}{(sp.HasUser ? " used" : "")} at z {p.z:F1}: face id {any.FaceGroupIndex}" +
                           $"{(any.FaceIndex != on.FaceIndex ? $" (DISABLED; enabled one: id {on.FaceGroupIndex})" : "")}, from the nearest attacker {path}";
                })));
                if (tw.HasArrivedAtTarget && gateSp != null)
                {
                    Vec3 foot = tw.GameEntity.GlobalPosition, gp = gateSp.GameEntity.GlobalPosition;
                    lines.Add($"  navmesh: foot {Face(mission, foot)} | gate standing point {Face(mission, gp)} | path foot->gate {PathLen(mission, foot, gp)}");
                }
            }
            lines.Add("detachments: " + string.Join("; ", machines.Where(m => !m.IsDisabled).Select(m =>
                $"{m.GetType().Name} at ({m.GameEntity.GlobalPosition.x:F0},{m.GameEntity.GlobalPosition.y:F0}) formations [{string.Join(",", m.UserFormations.Select(f => f.FormationIndex + ":" + f.CountOfUnits))}] " +
                $"standing points {m.StandingPoints.Count(sp => sp.HasUser)}/{m.StandingPoints.Count} used" +
                (m is IPrimarySiegeWeapon psw && psw.GetNavmeshFaceIds(out List<int> ids) ? $", faces {string.Join(",", ids.Select(i => i + (HasFaces(mission, i) ? "" : "(none)")))}" : ""))));
            if (TeamAISiegeComponent.SiegeLanes != null)
                lines.Add("lanes: " + string.Join("; ", TeamAISiegeComponent.SiegeLanes.Select(l =>
                    $"{l.LaneSide} {l.LaneState} open {l.IsOpen} breach {l.IsBreach} weapons [{string.Join(",", l.PrimarySiegeWeapons.Select(w => w.GetType().Name))}]")));
            var gate = (assault.Attackers.TeamAI as TeamAISiegeComponent)?.OuterGate;
            lines.Add($"outer gate: {(gate != null ? $"{gate.State} destroyed {gate.IsDestroyed} at ({gate.GameEntity.GlobalPosition.x:F0},{gate.GameEntity.GlobalPosition.y:F0})" : "none")}");
            CastleGate inner = (assault.Attackers.TeamAI as TeamAISiegeComponent)?.InnerGate;
            if (inner != null)
            {
                Vec3 ip = inner.GameEntity.GlobalPosition;
                DestructableComponent hp = inner.GameEntity.GetFirstScriptOfType<DestructableComponent>();
                int near = mission.Agents.Count(a => a.IsActive() && a.Team == assault.Attackers && a.Position.DistanceSquared(ip) < 15f * 15f);
                lines.Add($"inner gate blows: {SiegePatches.GateHitReport(hp)}");
                lines.Add($"inner gate: {inner.State} destroyed {inner.IsDestroyed} hp {(hp != null ? $"{hp.HitPoint:F0}/{hp.MaxHitPoint:F0}{(hp.IsDisabled ? " DISABLED" : "")}{(hp.DestroyedByStoneOnly ? " stone-only" : "")}" : "?")} at ({ip.x:F0},{ip.y:F0}); attackers within 15 m {near}");
                // Run 20261020_022458: 105 attackers within 15 m of the inner gate for minutes, not one blow on it. Do the
                // nearest swing at all (upper-body action, scripted target), and does a ray from one reach the door's body?
                var close = mission.Agents.Where(x => x.IsActive() && x.Team == assault.Attackers && x.Position.DistanceSquared(ip) < 6f * 6f)
                    .OrderBy(x => x.Position.DistanceSquared(ip)).Take(4).ToList();
                if (close.Count > 0)
                {
                    lines.Add("  at the inner gate: " + string.Join("; ", close.Select(x =>
                        $"({x.Position.x:F1},{x.Position.y:F1},{x.Position.z:F1}) {x.Position.Distance(ip):F1} m, action {x.GetCurrentAction(0).Index}/{x.GetCurrentAction(1).Index} (type {x.GetCurrentActionType(1)}), " +
                        $"scripted {x.GetScriptedFlags()}, combat flags {x.GetScriptedCombatFlags()}, ai state {x.AIStateFlags}, weapon {x.WieldedWeapon.Item?.StringId ?? "none"}, " +
                        $"formation {x.Formation?.FormationIndex.ToString() ?? "-"} {x.Formation?.GetReadonlyMovementOrderReference().OrderType.ToString() ?? ""}")));
                    Agent r = close[0];
                    Vec3 eye = r.Position + new Vec3(0f, 0f, 1.5f);
                    Vec3 aim = ip + new Vec3(0f, 0f, 1.5f);
                    bool hit = mission.Scene.RayCastForClosestEntityOrTerrain(eye, aim, out float rd, out WeakGameEntity what, 0.05f);
                    string bodies = string.Join(",", inner.GameEntity.GetChildren().Concat(new[] { inner.GameEntity }).Where(c => c.HasPhysicsBody()).Take(6)
                        .Select(c => $"{c.Name}[{c.BodyFlag}]"));
                    bool fhit = mission.Scene.RayCastForClosestEntityOrTerrainFixedPhysics(eye, aim, out float fd, out WeakGameEntity fwhat, 0.05f);
                    lines.Add($"  ray from the nearest to the gate: {(hit ? $"hit {(what.IsValid ? what.Name : "terrain")} at {rd:F1} of {eye.Distance(aim):F1} m" : "nothing")}, " +
                              $"fixed physics {(fhit ? $"hit {(fwhat.IsValid ? fwhat.Name : "terrain")} at {fd:F1} m" : "nothing")}; " +
                              $"gate bodies: {(bodies.Length > 0 ? bodies : "none")}");
                }
            }
            foreach (Team team in new[] { assault.Attackers, assault.Defenders })
            {
                object tactic = typeof(TeamAIComponent).GetField("_currentTactic", bf)?.GetValue(team.TeamAI);
                lines.Add($"{(team == assault.Attackers ? "attackers" : "defenders")}: tactic {tactic?.GetType().Name ?? "none"}; " + string.Join(", ",
                    team.FormationsIncludingSpecialAndEmpty.Where(f => f.CountOfUnits > 0).Select(f =>
                        $"{f.FormationIndex} {f.CountOfUnits} {f.AI?.ActiveBehavior?.GetType().Name ?? "-"}{(f.AI?.ActiveBehavior is BehaviorAssaultWalls aw ? "/" + typeof(BehaviorAssaultWalls).GetField("_behaviorState", bf)?.GetValue(aw) : "")} detached {f.CountOfDetachedUnits} [{string.Join(",", f.Detachments.Select(d => d.GetType().Name))}] at ({f.CachedMedianPosition.AsVec2.x:F0},{f.CachedMedianPosition.AsVec2.y:F0})" +
                        // What native's lane split (TacticComponent.SplitFormationClassIntoGivenNumber) needs of a formation:
                        // AI-owned, and for siege attackers no unit on an "inside the castle" face (id % 10 == 1).
                        $" (ai {f.IsAIControlled}, owned {f.IsAIOwned}, transfer {f.IsConvenientForTransfer}, inside {f.QuerySystem.InsideCastleUnitCountIncludingUnpositioned}, ticked {f.IsAITickedAfterSplit})")));
                lines.Add($"  {(team == assault.Attackers ? "attackers" : "defenders")} team: player general {team.IsPlayerGeneral}, sergeant {team.IsPlayerSergeant}, team AI type {mission.MissionTeamAIType}");
            }
            // An attacker near the walls: his own path to the wall top behind a raised ladder (the agent's path query honours
            // what he may cross), and to the town centre.
            Agent probe = att.OrderBy(x => (x.Position.AsVec2 - layer.Centre).Length).FirstOrDefault();
            if (probe != null)
            {
                Vec2 c = layer.Centre;
                Vec3 centre = new Vec3(c.x, c.y, mission.Scene.GetGroundHeightAtPosition(new Vec3(c.x, c.y, 200f)));
                float d = probe.GetPathDistanceToPoint(ref centre);
                SiegeLadder ladder = machines.OfType<SiegeLadder>().FirstOrDefault(l => !l.IsDisabled && l.State == SiegeLadder.LadderState.OnWall && l.TargetCastlePosition != null);
                if (ladder != null)
                {
                    Vec3 top = ((ICastleKeyPosition)ladder.TargetCastlePosition).MiddleFrame.Origin.GetGroundVec3();
                    float dl = probe.GetPathDistanceToPoint(ref top);
                    lines.Add($"path probe: -> wall top behind the raised ladder ({top.x:F0},{top.y:F0},{top.z:F1}): {(dl > 1e20f ? "NO PATH" : dl.ToString("F0") + " m")}");
                }
                lines.Add($"path probe: attacker at ({probe.Position.x:F0},{probe.Position.y:F0},{probe.Position.z:F1}) face {probe.GetCurrentNavigationFaceId()} -> centre: {(d > 1e20f ? "NO PATH" : d.ToString("F0") + " m")}");
            }
            return lines;
        }

        /// <summary>A ladder's own face group against the world around it: how many faces carry its id, their islands, how many
        /// have an edge joined to nothing (a ladder quad joined at the ground and the wall top has only its two sides
        /// unjoined -- all four means the import never stitched it), and whether the navmesh links the ground face at its
        /// foot to its faces, and its faces to the wall top (DoesPathExistBetweenFaces, disabled faces honoured).</summary>
        public static string LadderFaces(Mission mission, int id, Vec3 foot, Vec3 top)
        {
            try
            {
                Scene scene = mission.Scene;
                int n = scene.GetNavmeshFaceCountBetweenTwoIds(id, id);
                if (n <= 0) return $"ladder faces {id}: none";
                var recs = new PathFaceRecord[n];
                scene.GetNavmeshFaceRecordsBetweenTwoIds(id, id, recs);
                var footRec = PathFaceRecord.NullFaceRecord;
                var topRec = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref footRec, foot, false);
                scene.GetNavMeshFaceIndex(ref topRec, top, false);
                int unjoined = recs.Count(r => scene.HasNavmeshFaceUnsharedEdges(in r));
                string islands = string.Join(",", recs.Select(r => r.FaceIslandIndex).Distinct());
                int first = recs[0].FaceIndex, last = recs[n - 1].FaceIndex;
                bool footToLadder = footRec.IsValid() && scene.DoesPathExistBetweenFaces(footRec.FaceIndex, first, false);
                bool ladderToTop = topRec.IsValid() && scene.DoesPathExistBetweenFaces(last, topRec.FaceIndex, false);
                bool footToTop = footRec.IsValid() && topRec.IsValid() && scene.DoesPathExistBetweenFaces(footRec.FaceIndex, topRec.FaceIndex, false);
                return $"ladder faces {id}: {n} faces (index {first}..{last}), islands {islands}, {unjoined} with an unjoined edge; foot island {footRec.FaceIslandIndex} " +
                       $"(id {footRec.FaceGroupIndex}), wall-top island {topRec.FaceIslandIndex} (id {topRec.FaceGroupIndex}); path foot->ladder {footToLadder}, " +
                       $"ladder->top {ladderToTop}, foot->top {footToTop}";
            }
            catch (Exception e)
            {
                return $"ladder faces {id}: {e.GetType().Name}: {e.Message}";
            }
        }

        /// <summary>The navmesh face at a point: index, id (group) and island, ignoring and then honouring disabled faces.</summary>
        public static string Face(Mission mission, Vec3 p)
        {
            var any = PathFaceRecord.NullFaceRecord;
            var enabled = PathFaceRecord.NullFaceRecord;
            mission.Scene.GetNavMeshFaceIndex(ref any, p, false);
            mission.Scene.GetNavMeshFaceIndex(ref enabled, p, true);
            return $"({p.x:F0},{p.y:F0},{p.z:F1}) face {any.FaceIndex} id {any.FaceGroupIndex} island {any.FaceIslandIndex}" +
                   (enabled.FaceIndex == any.FaceIndex ? "" : $" [enabled: {enabled.FaceIndex}]");
        }

        public static string PathLen(Mission mission, Vec3 a, Vec3 b)
        {
            var wa = new WorldPosition(mission.Scene, a);
            var wb = new WorldPosition(mission.Scene, b);
            bool ok = mission.Scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.3f, out float d);
            return ok && d < 1e20f ? d.ToString("F0") + " m" : "NO PATH";
        }

        private static string Prop(object o, string name)
        {
            try { return o.GetType().GetProperty(name)?.GetValue(o)?.ToString() ?? ""; }
            catch (Exception) { return "?"; }
        }
    }
}
