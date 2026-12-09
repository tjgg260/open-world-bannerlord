using System;
using System.Threading;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// roads_move (R-125, tools/design/ROAD_PARTIES.md): the road choice for short trips and for trips that leave the graph, joined and
    /// left at the nearest road POINT. The rest is RoadRouting's: the campaign path is what is written, its guards and slack the same.
    /// Runs on the campaign's worker threads as TryRoad does: it allocates nothing, takes no lock, and reads only the graph (prepared
    /// on the main thread, <see cref="RoadNetwork.PrepareJoins"/>) and the published legs. A pair not built yet is asked for.
    /// </summary>
    public static partial class RoadRouting
    {
        private static bool _move;
        private static int _moved, _movedShort, _movedOut, _tooMany, _spliced;
        /// <summary>Trips whose walk onto or off the road follows native's own path (ai_road_warmstart).</summary>
        public static int Spliced => _spliced;

        // (One path a worker thread for each splice, made once; the excluded terrain the main thread reads once: ReadSwitches.)
        [ThreadStatic] private static NavigationPath _ontoWay, _offWay;
        private static int[] _excludedLand;

        /// <summary>A worker, as native's own ComputePath does on the same thread: native's land path between two scene points (the same
        /// call and arguments as WayRound's), and its length in metres. False when there is none.</summary>
        private static bool NativeWay(Vec2 from, Vec2 to, ref NavigationPath into, out float metres)
        {
            metres = 0f;
            int[] excluded = Volatile.Read(ref _excludedLand);
            if (excluded == null) return false;
            var a = new CampaignVec2(LivingWorld.SceneToMap(from), true);
            var b = new CampaignVec2(LivingWorld.SceneToMap(to), true);
            if (!a.IsValid() || !b.IsValid() || a.Face.FaceIslandIndex != b.Face.FaceIslandIndex) return false;
            if (into == null) into = new NavigationPath();
            if (!Campaign.Current.MapSceneWrapper.GetPathBetweenAIFaces(a.Face, b.Face, a.ToVec2(), b.ToVec2(), 0.3f, into, excluded, 2f, 0, 0) || into.Size == 0) return false;
            Vec2 prev = from;
            for (int k = 0; k < into.Size; k++)
            {
                Vec2 w = LivingWorld.MapToScene(into.PathPoints[k]);
                metres += (w - prev).Length;
                prev = w;
            }
            return true;
        }
        /// <summary>Trips written by the roads_move rule; those under 1.5 km; those that ride out of the graph (tests and the minute line).</summary>
        public static int Moved => _moved;
        public static int MovedShort => _movedShort;
        public static int MovedOut => _movedOut;

        private enum Answer { NotMine, Native, Written }

        /// <summary>The chosen way through one node pair (a value type on the worker's stack).</summary>
        private struct Way
        {
            public bool SameRoad, SameNode;
            public int A, B;
            public RoadLeg Leg;
            public float Time;
        }

        private static Answer TryMove(MobileParty party, CampaignVec2 target, RoadNetwork net, bool main)
        {
            if (!_move || !net.JoinsReady) return Answer.NotMine;
            NavigationPath path = party.Path;
            Vec2 startMap = party.Position.ToVec2(), endMap = target.ToVec2();
            Vec2 start = LivingWorld.MapToScene(startMap), end = LivingWorld.MapToScene(endMap);
            float trip = (end - start).Length;
            if (trip < RoadJoin.MinTrip) return Answer.NotMine;
            float limit = RoadJoin.JoinLimit(trip);
            if (!net.NearestJoin(start, limit, out RoadNetwork.Segment s, out int si, out float sd)) return Answer.NotMine;
            int tail = path.Size;   // (the first native point kept: all of the path is the road's)
            Vec2 exit = end;
            if (!net.NearestJoin(end, limit, out RoadNetwork.Segment e, out int ei, out float ed))
            {
                // The target has no road: ride as far as the graph goes, then native's own way from there.
                if (trip < RoadJoin.LongTrip) return Answer.NotMine;
                bool found = false;
                int tries = 0;
                for (int k = path.Size - 1; k >= 0 && tries < 3 && !found; k--)
                {
                    Vec2 p = LivingWorld.MapToScene(path.PathPoints[k]);
                    if (!net.InBounds(p)) continue;
                    tries++;
                    if (!net.NearestJoin(p, RoadJoin.FarJoin, out e, out ei, out ed)) continue;
                    found = true;
                    tail = k;
                    exit = p;
                }
                if (!found || (exit - start).Length < RoadJoin.MinTrip) return Answer.NotMine;
            }
            Count(ref _considered);
            float sf = RoadNetwork.SpeedFactor(s.Tier), ef = RoadNetwork.SpeedFactor(e.Tier);
            Way best = default;
            best.Time = float.MaxValue;
            if (ReferenceEquals(s, e))
            {
                best.SameRoad = true;
                best.Time = sd + RoadJoin.BetweenTime(s.Cum, si, ei, sf) + ed;
            }
            long missing = 0;
            float missingTime = float.MaxValue;
            for (int u = 0; u < 2; u++)
            {
                int a = u == 0 ? s.From : s.To;
                float ts = sd + RoadJoin.StretchTime(s.Cum, si, u == 0, sf);
                for (int v = 0; v < 2; v++)
                {
                    int b = v == 0 ? e.From : e.To;
                    float te = RoadJoin.StretchTime(e.Cum, ei, v == 0, ef) + ed;
                    if (a == b)
                    {
                        if (ts + te < best.Time) best = new Way { A = a, B = b, SameNode = true, Time = ts + te };
                        continue;
                    }
                    long key = ((long)a << 32) | (uint)b;
                    if (_legs.TryGetValue(key, out RoadLeg leg))
                    {
                        if (leg == null || !leg.Valid) continue;
                        float t = ts + leg.Time + te;
                        if (t < best.Time) best = new Way { A = a, B = b, Leg = leg, Time = t };
                        continue;
                    }
                    float floor = ts + (net.Nodes[a].Pos - net.Nodes[b].Pos).Length / RoadNetwork.SpeedFactor(1) + te;
                    if (floor < missingTime) { missingTime = floor; missing = key; }
                }
            }
            if (missing != 0 && missingTime < best.Time)
            {
                int a = (int)(missing >> 32), b = (int)(uint)missing;
                RoadLeg leg = Leg(net, a, b, main, party);   // (a worker: asked for, and the native path or the best one known this time)
                if (leg != null && leg.Valid)
                {
                    float ts = sd + RoadJoin.StretchTime(s.Cum, si, a == s.From, sf), te = RoadJoin.StretchTime(e.Cum, ei, b == e.From, ef) + ed;
                    if (ts + leg.Time + te < best.Time) best = new Way { A = a, B = b, Leg = leg, Time = ts + leg.Time + te };
                }
                if (best.Time == float.MaxValue) return Answer.Native;
            }
            if (best.Time == float.MaxValue) { Count(ref _noRoute); return Answer.NotMine; }

            // The same slack as ever, against native's way up to where the road is left for good.
            float scale = LivingWorld.Scale, native = 0f;
            bool going = CalradiaWorldEngine.Gameplay.Party.MarchCampaign.RouteOn;
            Vec2 prev = startMap;
            int upTo = Math.Min(tail + 1, path.Size);
            for (int i = 0; i < upTo; i++)
            {
                native += going ? CalradiaWorldEngine.Gameplay.Party.MarchCampaign.OffRoadTime(LivingWorld.MapToScene(prev), LivingWorld.MapToScene(path.PathPoints[i]), party)
                                : (path.PathPoints[i] - prev).Length * scale;
                prev = path.PathPoints[i];
            }
            float slack = going ? CalradiaWorldEngine.Gameplay.Party.MarchCampaign.RoadSlack(party) : _slack;
            if (!RoadJoin.Takes(best.Time, native, slack)) { Count(ref _longer); return Answer.Native; }

            // The points: the join, the stretch to the node, the leg, the stretch to the exit, the exit join, then the target (or native's rest).
            int sEnd = best.A == s.From ? 0 : s.Points.Length - 1, eEnd = best.B == e.From ? 0 : e.Points.Length - 1;
            int c1 = best.SameRoad ? RoadJoin.CountBetween(s.Keep, si, ei) : RoadJoin.CountBetween(s.Keep, si, sEnd);
            int cl = best.SameRoad ? 0 : best.SameNode ? 1 : best.Leg.Corners.Count;
            int c2 = best.SameRoad ? 0 : RoadJoin.CountBetween(e.Keep, ei, eEnd);
            int rest = tail < path.Size ? path.Size - tail : 1;
            int road = 1 + c1 + cl + c2 + 1, total = road + rest;
            if (total > RoadJoin.MaxPoints) { Count(ref _tooMany); return Answer.NotMine; }

            // The walk onto it, along its stretches and off it: ground the campaign lets a land party walk. (The leg's own was checked when built.)
            // ai_road_warmstart: a walk onto or off the road that is not one straight walkable line follows native's own path there
            // instead of refusing the road (the user's session: 17 of 46 first trips refused so).
            Vec2 join = s.Points[si], leave = e.Points[ei];
            NavigationPath onto = null, off = null;
            int nOnto = 0, nOff = 0;
            float ontoMetres = sd, offMetres = ed;
            if (!Walkable(start, join))
            {
                if (!_warm || !NativeWay(start, join, ref _ontoWay, out ontoMetres)) { Count(ref _invalid); Count(ref _badOnto); return Answer.NotMine; }
                onto = _ontoWay;
                nOnto = RoadWarmRules.SplicePoints(onto.Size);
            }
            Vec2 at = join;
            for (int i = 0; i < c1; i++)
            {
                Vec2 p = s.Points[best.SameRoad ? RoadJoin.Between(s.Keep, si, ei, i) : RoadJoin.Between(s.Keep, si, sEnd, i)];
                if (!Walkable(at, p)) { Count(ref _invalid); Count(ref _badOnto); return Answer.NotMine; }
                at = p;
            }
            if (!best.SameRoad)
            {
                Vec2 first = best.SameNode ? net.Nodes[best.A].Pos : best.Leg.Corners[0];
                if (!Walkable(at, first)) { Count(ref _invalid); Count(ref _badOnto); return Answer.NotMine; }
                at = best.SameNode ? first : best.Leg.Corners[best.Leg.Corners.Count - 1];
                for (int i = 0; i < c2; i++)
                {
                    Vec2 p = e.Points[RoadJoin.Between(e.Keep, eEnd, ei, i)];
                    if (!Walkable(at, p)) { Count(ref _invalid); Count(ref _badOff); return Answer.NotMine; }
                    at = p;
                }
            }
            if (!Walkable(at, leave)) { Count(ref _invalid); Count(ref _badOff); return Answer.NotMine; }
            if (!Walkable(leave, exit))
            {
                if (!_warm || !NativeWay(leave, exit, ref _offWay, out offMetres)) { Count(ref _invalid); Count(ref _badOff); return Answer.NotMine; }
                off = _offWay;
                nOff = RoadWarmRules.SplicePoints(off.Size);
            }
            if (onto != null || off != null)
            {
                // Native's way onto or off the road: its points before and after the road's, its length in the time against native's way.
                if (!RoadWarmRules.Fits(road, nOnto, nOff, rest, RoadJoin.MaxPoints)) { Count(ref _tooMany); return Answer.NotMine; }
                if (!RoadJoin.Takes(RoadWarmRules.SplicedTime(best.Time, sd, ontoMetres, ed, offMetres), native, slack)) { Count(ref _longer); return Answer.Native; }
                road += nOnto + nOff;
                total = road + rest;
                Count(ref _spliced);
            }

            // Native's kept points move to their place first (either way round), then the road goes before them.
            if (tail < path.Size)
            {
                if (road < tail) for (int i = 0; i < rest; i++) path.OverridePathPointAtIndex(road + i, path.PathPoints[tail + i]);
                else if (road > tail) for (int i = rest - 1; i >= 0; i--) path.OverridePathPointAtIndex(road + i, path.PathPoints[tail + i]);
            }
            else path.OverridePathPointAtIndex(total - 1, endMap);   // exactly the native target
            int n = 0;
            for (int i = 0; i < nOnto; i++) path.OverridePathPointAtIndex(n++, onto.PathPoints[i]);   // (native's way onto the road; its last point is the join)
            path.OverridePathPointAtIndex(n++, LivingWorld.SceneToMap(join));
            for (int i = 0; i < c1; i++)
                path.OverridePathPointAtIndex(n++, LivingWorld.SceneToMap(s.Points[best.SameRoad ? RoadJoin.Between(s.Keep, si, ei, i) : RoadJoin.Between(s.Keep, si, sEnd, i)]));
            if (!best.SameRoad)
            {
                if (best.SameNode) path.OverridePathPointAtIndex(n++, LivingWorld.SceneToMap(net.Nodes[best.A].Pos));
                else for (int i = 0; i < cl; i++) path.OverridePathPointAtIndex(n++, LivingWorld.SceneToMap(best.Leg.Corners[i]));
                for (int i = 0; i < c2; i++) path.OverridePathPointAtIndex(n++, LivingWorld.SceneToMap(e.Points[RoadJoin.Between(e.Keep, eEnd, ei, i)]));
            }
            path.OverridePathPointAtIndex(n++, LivingWorld.SceneToMap(leave));
            for (int i = 0; i < nOff; i++) path.OverridePathPointAtIndex(n++, off.PathPoints[i]);   // (native's way off it; its last point is the exit, written above)
            path.Size = total;
            party.NextLongTermPathPoint = new CampaignVec2(path.PathPoints[0], true);
            Count(ref _routed);
            Count(ref _moved);
            if (trip < RoadJoin.LongTrip) Count(ref _movedShort);
            if (exit != end) Count(ref _movedOut);
            OnRoadRoute.Add(party);
            return Answer.Written;
        }
    }
}
