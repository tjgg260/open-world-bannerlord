using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "walktest &lt;scene&gt; &lt;settlement id&gt;": ground truth for "can AI walk into a settlement". The player is put 150 m
    /// outside the settlement's gate (so its navmesh streams in), an AI soldier is spawned there and ordered to walk to
    /// the settlement centre, and its progress is logged every 5 s until it arrives (PASS) or stalls / times out (FAIL).
    /// "walktest &lt;scene&gt; line:x0,y0,x1,y1[:rx,ry,r]" (nav_obstacles, 2026-11-07): the same walker from (x0, y0) to (x1, y1),
    /// scene coordinates, past a rock at (rx, ry) of radius r (nav_obstacles_&lt;scene&gt;.tsv). PASS: it arrives on a planned path,
    /// stuck (under 0.3 m/s) less than 3 s, its centre never inside the rock's radius + 0.3 m.
    /// </summary>
    public class AutoTestWalk : MissionBehavior
    {
        private const float Timeout = 240f;

        private readonly List<string> _results = new List<string>();
        private float _t, _logTimer, _orderTime = -1f, _bestDist = float.MaxValue, _bestTime;
        private bool _line;
        private Vec2 _rock;
        private float _rockR = -1f, _minRock = float.MaxValue, _stuck;
        private int _phase;
        private bool _endCheckDisabled, _deployFinishRequested;
        private Vec2 _centre, _gate, _approach;
        private Agent _walker, _probe;
        private bool _probed;
        private float _plannedPath = -1f, _lookAt = -1f;
        private bool _stallVerdict;
        private string _id;
        private bool _closed;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!_endCheckDisabled && Mission.GetMissionBehavior<BattleEndLogic>() is BattleEndLogic end)
            {
                end.ChangeCanCheckForEndCondition(false);
                _endCheckDisabled = true;
            }
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                _deployFinishRequested = true;
                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
            }
            Agent player = Mission.MainAgent;
            if (_phase == 999 || player == null || !player.IsActive())
            {
                return;
            }
            if (_phase == 0 && _t > 12f)
            {
                Mission.Boundaries.Clear();
                foreach (Agent other in System.Linq.Enumerable.ToList(Mission.Agents))
                {
                    if (other != player && other != player.MountAgent && other.IsActive() && Mission.GetMissionBehavior<Townsfolk>()?.Owns(other) != true)
                    {
                        other.FadeOut(true, true);
                    }
                }
                string id = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("line:")) ?? (AutoTest.Arguments.Length > 1 ? AutoTest.Arguments[1] : "town_EN1");
                if (id.StartsWith("line:rock"))
                {
                    // "line:rock[@<scene>]": the cut rock (nav_obstacles_<scene>.tsv: src rocks, cut 1, reach >= 1.4 m) nearest
                    // town_V1, walked 25 m either side along the line to the town -- the same line in a twin built without the
                    // list (the rocks are the same flora plans).
                    string from = id.Contains("@") ? id.Substring(id.IndexOf('@') + 1) : Mission.SceneName;
                    var invr = CultureInfo.InvariantCulture;
                    Vec2 town = Vec2.Zero;
                    string setTsv = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
                    foreach (string line in File.Exists(setTsv) ? File.ReadAllLines(setTsv) : new string[0])
                    {
                        string[] c = line.Split('\t');
                        if (c.Length > 3 && (c[0] == "town_V1" || town == Vec2.Zero)) town = new Vec2(float.Parse(c[2], invr), float.Parse(c[3], invr));
                    }
                    string obsTsv = Path.Combine(WorldData.Root, $"nav_obstacles_{from}.tsv");
                    Vec2 best = Vec2.Zero;
                    float bestR = 0f, bestD = float.MaxValue;
                    foreach (string line in File.Exists(obsTsv) ? File.ReadAllLines(obsTsv) : new string[0])
                    {
                        string[] c = line.Split('\t');
                        if (line.StartsWith("#") || c.Length < 6 || c[0] != "rocks" || c[5] != "1") continue;
                        float r = float.Parse(c[4], invr);
                        Vec2 p = new Vec2(float.Parse(c[2], invr), float.Parse(c[3], invr));
                        if (r >= 1.4f && (p - town).Length < bestD)
                        {
                            bestD = (p - town).Length;
                            best = p;
                            bestR = r;
                        }
                    }
                    if (bestR <= 0f)
                    {
                        Finish($"[FAIL] no cut rock in {obsTsv}");
                        return;
                    }
                    Vec2 dirr = (town - best).Length > 1f ? (town - best).Normalized() : new Vec2(1f, 0f);
                    Vec2 a0 = best - dirr * 25f, a1 = best + dirr * 25f;
                    id = string.Format(invr, "line:{0:F2},{1:F2},{2:F2},{3:F2}:{4:F2},{5:F2},{6:F2}", a0.x, a0.y, a1.x, a1.y, best.x, best.y, bestR);
                    Record($"rock picked from {obsTsv}: ({best.x:F1},{best.y:F1}) reach {bestR:F2} m, {bestD:F0} m from town_V1");
                }
                if (id.StartsWith("line:"))
                {
                    var invl = CultureInfo.InvariantCulture;
                    string[] parts = id.Substring(5).Split(':');
                    string[] v = parts[0].Split(',');
                    _approach = new Vec2(float.Parse(v[0], invl), float.Parse(v[1], invl));
                    _centre = _gate = new Vec2(float.Parse(v[2], invl), float.Parse(v[3], invl));
                    if (parts.Length > 1)
                    {
                        string[] r = parts[1].Split(',');
                        _rock = new Vec2(float.Parse(r[0], invl), float.Parse(r[1], invl));
                        _rockR = float.Parse(r[2], invl);
                    }
                    _line = true;
                    _id = "line";
                    player.TeleportToPosition(Ground(_approach + new Vec2(4f, 4f)));
                    Record($"walk test along a line: ({_approach.x:F1},{_approach.y:F1}) -> ({_centre.x:F1},{_centre.y:F1}), {(_centre - _approach).Length:F0} m straight" +
                           (_rockR > 0f ? $"; rock at ({_rock.x:F1},{_rock.y:F1}) r {_rockR:F2} m, {DistToSegment(_rock, _approach, _centre):F1} m off the line" : ""));
                    _phase = 1;
                    return;
                }
                string tsv = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
                string[] row = null;
                foreach (string line in File.ReadAllLines(tsv))
                {
                    if (line.StartsWith(id + "\t")) row = line.Split('\t');
                }
                if (row == null)
                {
                    Finish($"settlement {id} not in {tsv}");
                    return;
                }
                var inv = CultureInfo.InvariantCulture;
                _centre = new Vec2(float.Parse(row[2], inv), float.Parse(row[3], inv));
                _gate = new Vec2(float.Parse(row[4], inv), float.Parse(row[5], inv));
                _approach = _gate + (_gate - _centre).Normalized() * 150f;
                string mode = AutoTest.Arguments.Length > 2 ? AutoTest.Arguments[2] : "open";
                if (mode.Contains("offaxis"))
                {
                    // 60 degrees off the gate axis: walking straight at the centre runs into the wall; only a real
                    // navmesh path finds the gate.
                    Vec2 axis = (_gate - _centre).Normalized();
                    float c = MathF.Cos(MathF.PI / 3f), sn = MathF.Sin(MathF.PI / 3f);
                    Vec2 dir = new Vec2(axis.x * c - axis.y * sn, axis.x * sn + axis.y * c);
                    _approach = _centre + dir * ((_gate - _centre).Length + 150f);
                }
                player.TeleportToPosition(Ground(_approach + new Vec2(4f, 4f)));
                Record($"walk test {id}: centre ({_centre.x:F0},{_centre.y:F0}) gate ({_gate.x:F0},{_gate.y:F0}) start ({_approach.x:F0},{_approach.y:F0}), " +
                       $"{(_centre - _approach).Length:F0} m straight line");
                _phase = 1;
                return;
            }
            // Give the settlement's props and navmesh time to stream in around the player, then spawn the walker.
            if (_phase == 1 && _t > 40f)
            {
                NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                if (!_line)
                {
                    _id = AutoTest.Arguments.Length > 1 ? AutoTest.Arguments[1] : "town_EN1";
                    // "siege": the settlement goes to war -- siege props, gates closed, gate passage faces off.
                    string mode = AutoTest.Arguments.Length > 2 ? AutoTest.Arguments[2] : "open";
                    _closed = mode.Contains("closed") || mode.Contains("siege");
                    if (mode.Contains("siege")) loader?.SetSiege(_id, true);
                    else loader?.SetGates(_id, !_closed);
                    Record($"gates of {_id}: {loader?.GateCount(_id)} live, now {(_closed ? "CLOSED" : "open")} (gate scripts initialised: {loader?.GatesInitialised}); " +
                           $"gate passage face ids: {string.Join(",", loader?.GatePassageFaceIds(_id) ?? new int[0])}");
                    foreach (string g in loader?.GateReport(_id) ?? Enumerable.Empty<string>()) Record(g);
                }
                if (AutoTest.Arguments.Length > 3 && int.TryParse(AutoTest.Arguments[3], out int blockId))
                {
                    // Experiment: switch off a whole navmesh id (e.g. the tile around the gate) -- does the walker avoid it?
                    Record($"experiment: face id {blockId} disabled ({Mission.Scene.SetAbilityOfFacesWithId(blockId, false)} faces)");
                }
                PathFaceRecord rec = PathFaceRecord.NullFaceRecord;
                Vec3 gp = new Vec3(_gate.x, _gate.y, Mission.Scene.GetTerrainHeight(_gate, true) + 0.5f);
                Mission.Scene.GetNavMeshFaceIndex(ref rec, gp, true);
                Record($"navmesh at the gate: face {rec.FaceIndex} id {(rec.IsValid() ? Mission.Scene.GetIdOfNavMeshFace(rec.FaceIndex) : -1)}");
                Record("spawning walker");
                Vec3 start = Ground(_approach);
                Vec2 dir = (_centre - _approach).Normalized();
                var data = new AgentBuildData(player.Character).Team(player.Team).TroopOrigin(new SideOrigin(player.Character))
                    .Equipment(player.Character.Equipment).InitialPosition(in start).InitialDirection(in dir)
                    .Controller(AgentControllerType.AI).NoHorses(true);
                _walker = Mission.SpawnAgent(data);
                Record("walker spawned; ordering");
                Mission.GetMissionBehavior<ReachabilityGuard>().MoveTo(_walker, Ground(_centre));
                _orderTime = _t;
                // Probes: is the town's own (runtime) navmesh routable at all, and is the countryside?
                var pdata = new AgentBuildData(player.Character).Team(player.Team).TroopOrigin(new SideOrigin(player.Character))
                    .Equipment(player.Character.Equipment).InitialPosition(Ground(_centre)).InitialDirection(in dir)
                    .Controller(AgentControllerType.AI).NoHorses(true);
                Agent probe = Mission.SpawnAgent(pdata);
                _probe = probe;
                Vec3 goal3 = Ground(_centre);
                Record($"walker's own path to the centre: {_walker.GetPathDistanceToPoint(ref goal3):F0} m (straight {(_centre - _walker.Position.AsVec2).Length:F0} m), " +
                       $"on navmesh face id {_walker.GetCurrentNavigationFaceId()}");
                Record($"walker spawned at ({_walker.Position.x:F0},{_walker.Position.y:F0}) onNavmesh={Mission.Scene.GetNavigationMeshForPosition(_walker.Position + new Vec3(0f, 0f, 0.5f)) != UIntPtr.Zero}, " +
                       $"ordered to the centre; scene faces {Mission.Scene.GetNavMeshFaceCount()}");
                _phase = 2;
                return;
            }
            if (_phase == 2 && !_probed && _t - _orderTime > 3f)
            {
                _probed = true;
                Vec3 inTown = Ground(_centre + (_gate - _centre).Normalized() * 20f), toGate = Ground(_gate + (_centre - _gate).Normalized() * 5f);
                Vec3 outside = Ground(_gate + (_gate - _centre).Normalized() * 30f), countryside = Ground(_walker.Position.AsVec2 + new Vec2(40f, 0f));
                Vec3 goal = Ground(_centre);
                Record($"probe at the centre (face id {_probe.GetCurrentNavigationFaceId()}): 20 m inside town {_probe.GetPathDistanceToPoint(ref inTown):F0} m, " +
                       $"to just inside the gate {_probe.GetPathDistanceToPoint(ref toGate):F0} m, to 30 m outside the gate {_probe.GetPathDistanceToPoint(ref outside):F0} m");
                _plannedPath = _walker.GetPathDistanceToPoint(ref goal);
                Record($"walker (face id {_walker.GetCurrentNavigationFaceId()}): 40 m across the countryside {_walker.GetPathDistanceToPoint(ref countryside):F0} m, " +
                       $"to the centre {_plannedPath:F0} m (straight {(_centre - _walker.Position.AsVec2).Length:F0} m)");
                _probe.FadeOut(true, true);
                if (_closed && !(AutoTest.Arguments.Length > 2 && AutoTest.Arguments[2].Contains("hold")))
                {
                    // Gates shut: the pathfinder must find no way in (an agent given an unreachable target walks
                    // straight at it, through walls -- that is for our AI orders to avoid, not a gate failure).
                    bool sealedOff = _plannedPath <= 0f || _plannedPath > 1e6f;
                    Finish($"[{(sealedOff ? "PASS" : "FAIL")}] gates shut: the pathfinder {(sealedOff ? "finds no way into the settlement" : $"still routes in ({_plannedPath:F0} m)")}");
                    return;
                }
            }
            if (_phase == 2 && _stallVerdict)
            {
                if (_t - _lookAt > 1.5f)
                {
                    bool held = Mission.GetMissionBehavior<ReachabilityGuard>()?.IsHeld(_walker) == true;
                    Finish($"[{(_closed ? "PASS" : "FAIL")}] walker stalled {_bestDist:F0} m from the centre, {(_walker.Position.AsVec2 - _gate).Length:F0} m from the gate " +
                           $"(no progress for 45 s) at ({_walker.Position.x:F0},{_walker.Position.y:F0}){(_closed ? " -- kept outside the shut gates" : "")}" +
                           $"{(held ? ", held by the reachability guard" : "")}");
                }
                return;
            }
            if (_phase == 2)
            {
                if (_walker == null || !_walker.IsActive())
                {
                    Finish("[FAIL] walker lost");
                    return;
                }
                Vec3 w = _walker.Position;
                float d = (w.AsVec2 - _centre).Length;
                if (_rockR > 0f)
                {
                    _minRock = Math.Min(_minRock, (w.AsVec2 - _rock).Length);
                }
                if (_line && d > 3f && _walker.Velocity.Length < 0.3f && _t - _orderTime > 2f)
                {
                    _stuck += dt;
                }
                if (d < _bestDist - 1f)
                {
                    _bestDist = d;
                    _bestTime = _t;
                }
                // Keep the player beside the walker so the settlement stays loaded and the walker in the AI LOD range.
                if ((player.Position.AsVec2 - w.AsVec2).Length > 30f)
                {
                    player.TeleportToPosition(Ground(w.AsVec2 + new Vec2(6f, 0f)));
                }
                if ((_logTimer -= dt) <= 0f)
                {
                    // (line mode: every 0.5 s with the walker's faces and path -- the hillside jitter past the cut rock, hy0n/hy4 2026-11-08)
                    _logTimer = _line ? 0.5f : (_walker.Position.AsVec2 - _gate).Length < 25f ? 1f : 5f;
                    float gateDist = (w.AsVec2 - _gate).Length;
                    PathFaceRecord wr = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref wr, w + new Vec3(0f, 0f, 0.3f), true);
                    string gates = gateDist < 25f ? " gates: " + string.Join("; ", Mission.GetMissionBehavior<NativeSettlementLoader>()?.GateReport(_id) ?? Enumerable.Empty<string>())
                        .Replace("gate european_castle_gate_outer_l2 ", "") : "";
                    string fmt = _line ? "F1" : "F0";
                    Record($"t+{(_t - _orderTime).ToString(fmt)}s walker at ({w.x.ToString(fmt)},{w.y.ToString(fmt)},{w.z:F1}) {d:F0} m from centre, {gateDist:F0} m from gate, " +
                           $"speed {_walker.Velocity.Length:F1} m/s, agent face id {_walker.GetCurrentNavigationFaceId()}{gates}{(_line ? NavDiag(w) : "")}");
                }
                if (_line && d < 2.5f)
                {
                    float straight = (_centre - _approach).Length;
                    bool planned = _plannedPath > 0f && _plannedPath < 3f * straight + 50f;
                    bool clear = _rockR <= 0f || _minRock >= _rockR + 0.3f;
                    Finish($"[{(planned && _stuck < 3f && clear ? "PASS" : "FAIL")}] AI walked the line in {_t - _orderTime:F0} s; planned path " +
                           $"{(planned ? $"{_plannedPath:F1} m" : "NONE")} against {straight:F1} m straight; stuck {_stuck:F1} s" +
                           (_rockR > 0f ? $"; closest to the rock's centre {_minRock:F2} m (rock radius {_rockR:F2})" : ""));
                }
                else if (!_line && d < 6f)
                {
                    // Arriving is not enough: with no path an agent walks straight at its target, through walls. PASS
                    // needs the agent's own pathfinder to have planned a real route.
                    bool planned = _plannedPath > 0f && _plannedPath < 3f * 260f;
                    Finish($"[{(!_closed && planned ? "PASS" : "FAIL")}] AI walked into the settlement centre in {_t - _orderTime:F0} s; " +
                           $"its planned path was {(planned ? $"{_plannedPath:F0} m" : "NONE (straight-line fallback)")}" +
                           (_closed ? " -- through a CLOSED gate" : ""));
                }
                else if (_t - _bestTime > 45f)
                {
                    Vec3 goalNow = Ground(_centre);
                    Record($"at the stall: planned path to the centre {_walker.GetPathDistanceToPoint(ref goalNow):F0} m, agent face id {_walker.GetCurrentNavigationFaceId()}");
                    foreach (string g in Mission.GetMissionBehavior<NativeSettlementLoader>()?.GateReport(_id) ?? Enumerable.Empty<string>()) Record(g);
                    // Look at what holds it up: player 7 m behind the walker, facing it; the verdict and screenshot
                    // follow 1.5 s later.
                    Vec2 back = (_walker.Position.AsVec2 - _approach).Normalized();
                    player.TeleportToPosition(Ground(_walker.Position.AsVec2 - back * 7f));
                    player.LookDirection = new Vec3(back.x, back.y, -0.15f).NormalizedCopy();
                    _lookAt = _t;
                    _stallVerdict = true;
                }
                else if (_t - _orderTime > Timeout)
                {
                    Finish($"[FAIL] timeout: walker {d:F0} m from the centre after {Timeout:F0} s");
                }
            }
        }

        private Vec3 Ground(Vec2 p) => new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 0.5f);

        private int _goalFace = -2;

        /// <summary>Line mode's per-log diagnosis (the hillside jitter 4-5 m past a cut rock's corner, hy0n/hy4 runs 2026-11-08 08:17
        /// and 08:20): the face the engine has the walker on (his WorldPosition) and its navmesh z, the face a 3D lookup at his feet
        /// finds, his heading, the path from his engine face to the line's end (first corners), and where the player stands.</summary>
        private string NavDiag(Vec3 w)
        {
            var sb = new System.Text.StringBuilder();
            PathFaceRecord eng = PathFaceRecord.NullFaceRecord, raw = PathFaceRecord.NullFaceRecord;
            float navZ = float.NaN;
            try
            {
                WorldPosition wp = _walker.GetWorldPosition();
                UIntPtr f = wp.GetNavMesh();
                if (f != UIntPtr.Zero) eng = Mission.Scene.GetPathFaceRecordFromNavMeshFacePointer(f);
                // (the face the engine tracks, whether or not he stands in it: GetNavMesh is null off its window or outside it in 2D)
                UIntPtr n = wp.GetNearestNavMesh();
                if (n != UIntPtr.Zero) raw = Mission.Scene.GetPathFaceRecordFromNavMeshFacePointer(n);
                navZ = wp.GetNavMeshZ();
            }
            catch (Exception)
            {
            }
            PathFaceRecord look = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref look, w + new Vec3(0f, 0f, 0.3f), true);
            sb.Append($"; engine face {(eng.IsValid() ? eng.FaceIndex : -1)} (tracked {(raw.IsValid() ? raw.FaceIndex : -1)}, navmesh z {navZ:F1}), 3D lookup face {(look.IsValid() ? look.FaceIndex : -1)}");
            Vec3 v = _walker.Velocity;
            sb.Append($", heading ({v.x:F1},{v.y:F1})");
            if (_goalFace == -2)
            {
                _goalFace = -1;
                Vec3 g = Ground(_centre);
                foreach (float dz in new[] { 0f, 2f, -2f, 5f, -5f, 10f, -10f })
                {
                    PathFaceRecord r = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref r, g + new Vec3(0f, 0f, dz), true);
                    if (r.IsValid())
                    {
                        _goalFace = r.FaceIndex;
                        break;
                    }
                }
                Record($"line's end on navmesh face {_goalFace}");
            }
            int from = eng.IsValid() ? eng.FaceIndex : look.IsValid() ? look.FaceIndex : -1;
            if (from >= 0 && _goalFace >= 0)
            {
                var route = new NavigationPath();
                bool ok = Mission.Scene.GetPathBetweenAIFaces(from, _goalFace, w.AsVec2, _centre, 0.3f, route, new int[0], 1f);
                sb.Append(ok ? $", path {route.Size} corners:" : ", no path");
                for (int k = 0; ok && k < Math.Min(route.Size, 4); k++) sb.Append($" ({route[k].x:F1},{route[k].y:F1})");
            }
            Vec3 pp = Mission.MainAgent != null ? Mission.MainAgent.Position : Vec3.Zero;
            sb.Append($"; player at ({pp.x:F0},{pp.y:F0})");
            return sb.ToString();
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent == _walker && _walker != null && _phase != 999)
            {
                Vec3 p = affectedAgent.Position;
                Record($"walker removed at ({p.x:F1},{p.y:F1},{p.z:F1}): state {agentState}, by {(affectorAgent == null ? "nobody" : $"{affectorAgent.Name} (team {(affectorAgent.Team == affectedAgent.Team ? "his own" : "another")})")}");
            }
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
        }

        private static float DistToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float t = Math.Max(0f, Math.Min(1f, (p - a).DotProduct(ab) / Math.Max(ab.LengthSquared, 1e-6f)));
            return (p - (a + ab * t)).Length;
        }

        private void Finish(string verdict)
        {
            Record(verdict);
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, $"walk_{_id}_{(_closed ? "closed" : "open")}.png"));
            }
            catch (Exception)
            {
            }
            Record("AUTOTEST DONE");
            _phase = 999;
            Utilities.QuitGame();
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
