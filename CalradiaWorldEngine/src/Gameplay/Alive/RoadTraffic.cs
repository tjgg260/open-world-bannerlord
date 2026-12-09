using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Roads;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-159 B2, LAND_MODEL step 9 (road_traffic; tools/design/ROAD_TRAFFIC.md): ordinary people on the roads. The runtime of SARGOT_PEOPLE.md P3
    /// (<see cref="RoadLifeRules"/>: how many groups a stretch shows, of what kind, the caps), fed by the land simulation's run trips
    /// (<c>land_trips_&lt;world&gt;.tsv</c>, read by no code before): which road edges carry kin, home, castle and firewood trips this hour,
    /// and which way each group goes. A group is spawned 400-700 m from the player along its trip's road, where it can't be seen; it
    /// walks the trip's road edges by scripted moves, and is dropped beyond 700 m or past its way's end, once out of sight.
    /// Not campaign parties: they cost the campaign nothing, and PartyPresence keeps showing the real villagers and caravans.
    /// <para>Cost: the wanted count every 10 s (the graph's points near the player), the walk every second, at most one spawn every
    /// 2 s; nothing allocated in steady state but a spawn's agents.</para>
    /// </summary>
    public sealed class RoadTraffic : MissionLogic
    {
        public static int Spawned { get; private set; }
        public static int Dropped { get; private set; }
        public static int DroppedInView { get; private set; }
        public static int Showing => _live;
        public static string Last { get; private set; } = "";
        public static int TripsRead { get; private set; } = -1;

        private static int _live;

        /// <summary>A way of the ledger (or a road graph edge) that some trip walks: its polyline, P3 rank, and this hour's trips a day.</summary>
        private sealed class Road
        {
            public string Id;
            public Vec2[] Points;
            public int Rank;
            public float Active;
            public readonly List<int> Trips = new List<int>(4);
        }

        /// <summary>A trip with its whole way (scene metres), chained once at load.</summary>
        private sealed class Way
        {
            public TrafficTrip Trip;
            public int[] Roads;
            public List<float> Xs = new List<float>(), Ys = new List<float>();
            public float[] Cum;
            public float Length => Cum.Length > 0 ? Cum[Cum.Length - 1] : 0f;
        }

        private sealed class Group
        {
            public Way Way;
            public LocalKind Kind;
            public readonly List<Agent> People = new List<Agent>(4);
            public Agent Beast;
            public float Goal;        // metres along the way the leader is walking to
            public float AtEnd = -1f; // mission seconds it reached its way's end (or was due to go), -1 not yet
        }

        private readonly List<Way> _ways = new List<Way>();
        private readonly List<Road> _roads = new List<Road>();
        private readonly List<Group> _groups = new List<Group>(RoadTrafficRules.MaxGroups);
        private string _source = "";
        private readonly Dictionary<Agent, Group> _of = new Dictionary<Agent, Group>();
        private RoadNetwork _net;
        private string _scene;
        private float _t, _nextWalk, _nextDirect, _nextWanted, _nextLog = 60f;
        private int _wanted, _hourSeen = -1, _spawnedThisHour, _agents;
        // The wanted count's working lists, kept between calls (no allocation in steady state).
        private readonly List<int> _nearEdges = new List<int>(64);
        private readonly List<float> _edgeWeights = new List<float>(64);
        private readonly List<float> _tripWeights = new List<float>(64);
        private readonly List<int> _tripIndex = new List<int>(64);
        private readonly List<Vec2> _towns = new List<Vec2>();
        private readonly List<Settlement> _townOf = new List<Settlement>();

        public override void AfterStart()
        {
            base.AfterStart();
            _live = 0;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.RoadTraffic) { if (_groups.Count > 0) DropAll(); return; }
            if (_t < _nextWalk) return;
            _nextWalk = _t + 1f;
            try
            {
                if (!Ready()) return;
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive()) return;
                Vec2 at = me.Position.AsVec2;
                Walk(at);
                if (_t >= _nextWanted) { _nextWanted = _t + 10f; Wanted(at); }
                if (_t >= _nextDirect) { _nextDirect = _t + 2f; Direct(at); }
                if (_t >= _nextLog) { _nextLog = _t + 60f; Log.Info(Report() + $"; wanted near you {_wanted}"); }
            }
            catch (Exception e)
            {
                _nextWalk = _t + 30f;
                Log.Info($"road traffic: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The trips and their ways, once a world: read and chained under the first tick after the load.</summary>
        private bool Ready()
        {
            RoadNetwork net = RoadNetwork.Current;
            if (net == null) return false;
            if (ReferenceEquals(net, _net)) return _ways.Count > 0;
            _net = net;
            _scene = LivingWorld.Scene;
            _ways.Clear(); _roads.Clear(); _towns.Clear(); _townOf.Clear();
            var segs = new Dictionary<int, RoadNetwork.Segment>();
            // The roads' own bounds for the towns below: RoadNetwork.InBounds holds nothing until PrepareJoins, which ran 1 s after this
            // in run 20261202_193334 (0 towns, so every stretch counted as far from a town).
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (RoadNetwork.Segment s in net.Segments)
            {
                if (s == null || s.Points == null || s.Points.Length < 2) continue;
                segs[s.Index] = s;
                foreach (Vec2 p in s.Points)
                {
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }
            }
            // The settlement ledger's trips and ways (LAND_MODEL 2.3), else the older land_trips with the road graph's edges.
            var problems = new List<string>();
            List<TrafficTrip> trips;
            Dictionary<string, TrafficWay> ledgerWays = null;
            string dir = System.IO.Path.Combine(WorldData.Root, "ModuleData", "cwe", $"ledger_{_scene}");
            string ledgerTrips = System.IO.Path.Combine(dir, "trips.tsv"), ledgerWaysFile = System.IO.Path.Combine(dir, "ways.tsv");
            string old = System.IO.Path.Combine(WorldData.Root, $"land_trips_{_scene}.tsv");
            if (System.IO.File.Exists(ledgerTrips))
            {
                _source = $"ledger_{_scene}/trips.tsv";
                trips = TrafficTrips.ReadLedger(System.IO.File.ReadAllLines(ledgerTrips), problems);
                if (System.IO.File.Exists(ledgerWaysFile)) ledgerWays = TrafficTrips.ReadWays(System.IO.File.ReadAllLines(ledgerWaysFile), problems);
            }
            else if (System.IO.File.Exists(old))
            {
                _source = System.IO.Path.GetFileName(old);
                trips = TrafficTrips.ReadLandTrips(System.IO.File.ReadAllLines(old), problems);
            }
            else { TripsRead = 0; Log.Info($"road traffic: neither the ledger's trips nor {System.IO.Path.GetFileName(old)}: no walkers in this world"); return false; }
            var roadOf = new Dictionary<string, int>(StringComparer.Ordinal);
            var xs = new List<float[]>(); var ys = new List<float[]>();
            var kept = new List<int>(8);
            int ours = 0, noWay = 0;
            foreach (TrafficTrip t in trips)
            {
                if (!t.Ours) continue;
                ours++;
                xs.Clear(); ys.Clear(); kept.Clear();
                foreach (string wid in t.Ways)
                {
                    int ri = RoadFor(wid, ledgerWays, segs, roadOf);
                    if (ri < 0) continue;
                    Road r = _roads[ri];
                    var ex = new float[r.Points.Length]; var ey = new float[r.Points.Length];
                    for (int i = 0; i < ex.Length; i++) { ex[i] = r.Points[i].x; ey[i] = r.Points[i].y; }
                    xs.Add(ex); ys.Add(ey);
                    if (!kept.Contains(ri)) kept.Add(ri);
                }
                if (kept.Count == 0) { noWay++; continue; }
                var w = new Way { Trip = t, Roads = kept.ToArray() };
                RoadTrafficRules.Chain(xs, ys, w.Xs, w.Ys);
                w.Cum = RoadTrafficRules.Cumulative(w.Xs, w.Ys);
                if (w.Length < RoadTrafficRules.SpawnFrom * 1.5f) continue;   // too short to be met walking
                int id = _ways.Count;
                _ways.Add(w);
                foreach (int ri in kept) _roads[ri].Trips.Add(id);
            }
            foreach (Settlement s in Settlement.All)
            {
                if (!s.IsTown) continue;
                Vec2 g = LivingWorld.MapToScene(s.GatePosition.ToVec2());
                if (g.x < minX || g.x > maxX || g.y < minY || g.y > maxY) continue;
                _towns.Add(g); _townOf.Add(s);
            }
            TripsRead = _ways.Count;
            Log.Info($"road traffic: {ours} trips to show in {_source}, {_ways.Count} walkable over {_roads.Count} ways ({noWay} with no way that has a line, " +
                     $"the rest too short), {_towns.Count} towns" + (_towns.Count == 0 ? " (NONE: every stretch counts as far from a town)" : "") + (problems.Count > 0 ? $"; {problems.Count} problems, first: {problems[0]}" : ""));
            return _ways.Count > 0;
        }

        /// <summary>The road a way id walks, made once: the ledger's own polyline for it, else (r/g ids) the road graph's edge.</summary>
        private int RoadFor(string wid, Dictionary<string, TrafficWay> ledgerWays, Dictionary<int, RoadNetwork.Segment> segs, Dictionary<string, int> roadOf)
        {
            if (roadOf.TryGetValue(wid, out int ri)) return ri;
            Road r = null;
            if (ledgerWays != null && ledgerWays.TryGetValue(wid, out TrafficWay lw))
            {
                var pts = new Vec2[lw.Xs.Length];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vec2(lw.Xs[i], lw.Ys[i]);
                int tier = 0;
                int e = TrafficTrips.GraphEdge(wid);
                if (e >= 0 && segs.TryGetValue(e, out RoadNetwork.Segment gs)) tier = gs.Tier;
                r = new Road { Id = wid, Points = pts, Rank = TrafficTrips.Rank(lw.Rank, tier) };
            }
            else
            {
                int e = TrafficTrips.GraphEdge(wid);
                if (e >= 0 && segs.TryGetValue(e, out RoadNetwork.Segment s))
                    r = new Road { Id = wid, Points = s.Points, Rank = TrafficTrips.Rank("", s.Tier) };
            }
            ri = -1;
            if (r != null) { ri = _roads.Count; _roads.Add(r); }
            roadOf[wid] = ri;
            return ri;
        }

        /// <summary>The groups the roads round the player hold now (RoadLifeRules.GroupsWanted over each edge's metres within 600 m that carries
        /// a trip this hour), capped; and each such edge's weight for the pick.</summary>
        private void Wanted(Vec2 me)
        {
            float hour = CampaignTime.Now.CurrentHourInDay;
            int h = (int)hour;
            int season = (int)CampaignTime.Now.GetSeasonOfYear + 1;
            if (h != _hourSeen)
            {
                _hourSeen = h;
                _spawnedThisHour = 0;
                foreach (Road r in _roads) r.Active = 0f;
                foreach (Way w in _ways)
                    if (RoadTrafficRules.Active(w.Trip, season, hour))
                        foreach (int ri in w.Roads) _roads[ri].Active += w.Trip.PerDay;
            }
            int phase = (int)Routines.RoutineClock.Phase;
            _nearEdges.Clear(); _edgeWeights.Clear();
            float wanted = 0f;
            float near2 = RoadTrafficRules.Near * RoadTrafficRules.Near;
            for (int ri = 0; ri < _roads.Count; ri++)
            {
                Road s = _roads[ri];
                if (s.Active <= 0f) continue;
                float metres = 0f;
                Vec2 nearest = Vec2.Invalid;
                float best = float.MaxValue;
                for (int i = 1; i < s.Points.Length; i++)
                {
                    Vec2 p = s.Points[i];
                    float d2 = (p - me).LengthSquared;
                    if (d2 > near2) continue;
                    metres += (p - s.Points[i - 1]).Length;
                    if (d2 < best) { best = d2; nearest = p; }
                }
                if (metres <= 0f) continue;
                float town = float.MaxValue;
                bool market = false;
                for (int k = 0; k < _towns.Count; k++)
                {
                    float d = (_towns[k] - nearest).Length;
                    if (d < town) { town = d; market = Festivals.Festivals.IsMarketDay(_townOf[k]); }
                }
                float g = RoadLifeRules.ExpectedGroups(metres, s.Rank, town, phase, market);
                if (g <= 0f) continue;
                wanted += g;
                _nearEdges.Add(ri);
                _edgeWeights.Add(g);
            }
            _wanted = RoadTrafficRules.WantedOf(wanted);
        }

        /// <summary>One group spawned if the roads near the player want more than they show.</summary>
        private void Direct(Vec2 me)
        {
            if (_groups.Count >= _wanted || _nearEdges.Count == 0) return;
            int day = (int)CampaignTime.Now.ToDays, hour = (int)CampaignTime.Now.CurrentHourInDay;
            uint seed = RoadLifeRules.Seed(_nearEdges.Count, _spawnedThisHour, day, hour);
            int ei = RoadTrafficRules.Pick(_edgeWeights, seed);
            if (ei < 0) return;
            int edge = _nearEdges[ei];
            seed = RoadLifeRules.Seed(edge, _spawnedThisHour, day, hour);
            _spawnedThisHour++;   // (the next try draws afresh, found or not)
            List<int> ways = _roads[edge].Trips;
            float h = CampaignTime.Now.CurrentHourInDay;
            int season = (int)CampaignTime.Now.GetSeasonOfYear + 1;
            _tripWeights.Clear(); _tripIndex.Clear();
            foreach (int wi in ways)
            {
                if (!RoadTrafficRules.Active(_ways[wi].Trip, season, h)) continue;
                _tripIndex.Add(wi); _tripWeights.Add(_ways[wi].Trip.PerDay);
            }
            int ti = RoadTrafficRules.Pick(_tripWeights, seed * 2654435761u + 1u);
            if (ti < 0) return;
            Way way = _ways[_tripIndex[ti]];
            int phase = (int)Routines.RoutineClock.Phase;
            LocalKind kind = RoadTrafficRules.Kind(way.Trip.Purpose, seed, phase);
            int size = RoadLifeRules.SizeFor(seed, kind);
            bool beast = RoadTrafficRules.Beast(kind, way.Trip.Beasts);
            if (!RoadTrafficRules.Fits(_groups.Count, _agents, size + (beast ? 1 : 0), RoadTrafficRules.MaxGroups, RoadTrafficRules.MaxAgents)) return;
            Spawn(way, kind, size, beast, me);
        }

        private void Spawn(Way way, LocalKind kind, int size, bool beast, Vec2 me)
        {
            List<float> spots = RoadTrafficRules.SpawnSpots(way.Xs, way.Ys, way.Cum, me.x, me.y);
            for (int k = 0; k < spots.Count && k < 8; k++)
            {
                float s = spots[k];
                RoadTrafficRules.At(way.Xs, way.Ys, way.Cum, s, out float x, out float y);
                RoadTrafficRules.At(way.Xs, way.Ys, way.Cum, s + 5f, out float x2, out float y2);
                var dir = new Vec2(x2 - x, y2 - y);
                if (dir.LengthSquared < 1e-4f) continue;
                dir.Normalize();
                Vec3 at = OnNavmesh(new Vec2(x, y));
                if (!at.IsValid || !AlivePeople.Hidden(at)) continue;
                Settlement from = Settlement.Find(way.Trip.From) ?? NearestTown(new Vec2(x, y));
                var g = new Group { Way = way, Kind = kind, Goal = Math.Min(way.Length, s + RoadTrafficRules.Lead) };
                for (int i = 0; i < size; i++)
                {
                    Vec3 p = OnNavmesh(new Vec2(x, y) - dir * (1.8f * i) + dir.LeftVec() * (i % 2 == 0 ? 0.6f : -0.6f));
                    if (!p.IsValid) p = at;
                    AlivePeople.Kind look = kind == LocalKind.Basket || kind == LocalKind.Pedlar ? AlivePeople.Kind.Carrier : AlivePeople.Kind.Adult;
                    Agent a = AlivePeople.Spawn(Mission, from, i == 0 ? look : AlivePeople.Kind.Adult, p, dir, male: kind == LocalKind.Messenger || kind == LocalKind.Carter && i == 0, country: true);
                    if (a == null) continue;
                    g.People.Add(a);
                    _of[a] = g;
                }
                if (g.People.Count == 0) return;
                if (beast)
                {
                    ItemObject mule = MBObjectManager.Instance.GetObject<ItemObject>("mule");
                    Vec3 behind = OnNavmesh(new Vec2(x, y) - dir * (1.8f * size + 1.5f));
                    if (mule != null && behind.IsValid)
                    {
                        g.Beast = Mission.SpawnMonster(new ItemRosterElement(mule, 1), default(ItemRosterElement), in behind, in dir);
                        if (g.Beast != null) { g.Beast.SetAgentFlags(g.Beast.GetAgentFlags() & ~AgentFlag.CanWander); _of[g.Beast] = g; }
                    }
                }
                _groups.Add(g);
                _agents += g.People.Count + (g.Beast != null ? 1 : 0);
                _live = _groups.Count;
                Spawned++;
                Last = $"{kind} x{g.People.Count}{(g.Beast != null ? " and a mule" : "")} on the way {way.Trip.From} to {way.Trip.To} ({way.Trip.Purpose}), {(new Vec2(x, y) - me).Length:F0} m off";
                if (Spawned <= 40) Log.Info("road traffic: " + Last);
                return;
            }
        }

        /// <summary>Each group's leader walks on to a point 20 m ahead along its way; the others and the mule follow behind. A group far
        /// off or past its way's end goes once out of sight.</summary>
        private void Walk(Vec2 me)
        {
            for (int gi = _groups.Count - 1; gi >= 0; gi--)
            {
                Group g = _groups[gi];
                Agent lead = null;
                foreach (Agent a in g.People) if (a != null && a.IsActive()) { lead = a; break; }
                if (lead == null) { Drop(gi, false); continue; }
                Vec2 pos = lead.Position.AsVec2;
                bool far = (pos - me).Length > RoadTrafficRules.DropBeyond;
                RoadTrafficRules.At(g.Way.Xs, g.Way.Ys, g.Way.Cum, g.Goal, out float gx, out float gy);
                var goal = new Vec2(gx, gy);
                if ((pos - goal).Length < 8f)
                {
                    if (g.Goal >= g.Way.Length - 0.5f) { if (g.AtEnd < 0f) g.AtEnd = _t; }
                    else g.Goal = Math.Min(g.Way.Length, g.Goal + RoadTrafficRules.Lead);
                }
                if (far && g.AtEnd < 0f) g.AtEnd = _t;
                if (g.AtEnd >= 0f)
                {
                    bool hidden = AlivePeople.Hidden(lead.Position);
                    if (hidden || _t - g.AtEnd > RoadTrafficRules.InViewMaxSeconds) { Drop(gi, !hidden); continue; }
                }
                float speed = g.Beast != null ? RoadTrafficRules.BeastSpeed : RoadTrafficRules.WalkSpeed;
                Move(lead, goal, speed);
                Vec2 back = (pos - goal).LengthSquared > 1e-4f ? (pos - goal).Normalized() : Vec2.Zero;
                int k = 1;
                foreach (Agent a in g.People)
                {
                    if (a == lead || a == null || !a.IsActive()) continue;
                    Move(a, pos + back * (1.8f * k) + back.LeftVec() * (k % 2 == 0 ? 0.6f : -0.6f), speed * 1.15f);
                    k++;
                }
                if (g.Beast != null && g.Beast.IsActive()) Move(g.Beast, pos + back * (1.8f * k + 1f), speed * 1.15f);
            }
        }

        private void Move(Agent a, Vec2 to, float speed)
        {
            Vec3 at = OnNavmesh(to);
            if (!at.IsValid) return;
            var wp = new WorldPosition(Mission.Scene, at);
            a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        private Vec3 OnNavmesh(Vec2 p)
        {
            if (!Ambush.Hiding.OnNavmesh(Mission.Scene, p, out Vec3 g)) return Vec3.Invalid;
            return g;
        }

        private Settlement NearestTown(Vec2 p)
        {
            Settlement best = null;
            float d = float.MaxValue;
            for (int k = 0; k < _towns.Count; k++) { float e = (_towns[k] - p).LengthSquared; if (e < d) { d = e; best = _townOf[k]; } }
            return best;
        }

        private void Drop(int gi, bool inView)
        {
            Group g = _groups[gi];
            foreach (Agent a in g.People) Remove(a);
            Remove(g.Beast);
            _agents -= g.People.Count + (g.Beast != null ? 1 : 0);
            _groups.RemoveAt(gi);
            _live = _groups.Count;
            Dropped++;
            if (inView)
            {
                DroppedInView++;
                if (DroppedInView <= 10) Log.Info($"road traffic: a {g.Kind} group dropped still in view after {RoadTrafficRules.InViewMaxSeconds:F0} s (way {g.Way.Trip.From} to {g.Way.Trip.To})");
            }
        }

        private void Remove(Agent a)
        {
            if (a == null) return;
            _of.Remove(a);
            try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { }
        }

        private void DropAll()
        {
            for (int i = _groups.Count - 1; i >= 0; i--) Drop(i, false);
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected == null || !_of.TryGetValue(affected, out Group g)) return;
            _of.Remove(affected);
            if (affected == g.Beast) { g.Beast = null; _agents--; return; }
            if (g.People.Remove(affected)) _agents--;
        }

        protected override void OnEndMission()
        {
            _groups.Clear();
            _of.Clear();
            _agents = 0;
            _live = 0;
            base.OnEndMission();
        }

        /// <summary>For the log and the tests: what the roads show now.</summary>
        public static string Report() =>
            $"road traffic: {Showing} groups showing, {Spawned} spawned, {Dropped} dropped ({DroppedInView} still in view), trips walkable {TripsRead}; last: {Last}";
    }
}
