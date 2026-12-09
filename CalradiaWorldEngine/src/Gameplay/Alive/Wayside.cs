using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Roads;
using CalradiaWorldEngine.Gameplay.Survival;
using CalradiaWorldEngine.Gameplay.Wilderness;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Wayside finds (tools/design/THINGS_TO_DO_STATUS.md; battle_settings alive_wayside): something beside the road a rider can
    /// see and stop for, at least every 3 minutes at a canter, with no world build. Worked out from the road graph when the
    /// world starts (<see cref="Plan"/>; tools/design/things_to_do/route_density.py has the same rule and measures it):
    /// <list type="number">
    /// <item>the roads sampled every <see cref="Step"/> m; a built stop (custom_assets: an inn, a relay, a trading post, a tower,
    /// a shrine...) within <see cref="Reach"/> m of a sample, or a settlement within <see cref="SettlementReach"/> m, makes
    /// it distance 0; farthest first, a find goes at the sample farthest along the roads from any stop, until none is
    /// farther than <see cref="Radius"/>;</item>
    /// <item>then each town's road to its two nearest towns is walked, and where <see cref="GapMax"/> m pass with nothing in
    /// reach (a stop down a side road doesn't show from this one), another find goes there. With alive_wayside_told_cover
    /// (default 1) only what a rider is told of counts there (a find or a builder's shrine he passes, not a village or an
    /// inn), the gap is <see cref="GapTold"/> m and no find goes on a settlement's ground.</item>
    /// </list>
    /// A find is native props 14 m off the road (the other side, or a little along, on water or a steep bank; none, and it is
    /// logged, if nothing fits), streamed within <see cref="ShowMetres"/> m: a broken cart to search, a traveller's stop to
    /// look through, a trough to drink at, berry bushes to pick. Finds keep clear of road junctions, of what the builder
    /// placed and of settlements (S5: tools/design/COUNTRYSIDE_STATUS.md). The builder's own wayside crosses, idols, standing
    /// stones, chapels and the like get no new props: they become places to pause at, where Places doesn't have them already.
    /// A rider is told of one he nears; on foot beside it the use key does it, once in <see cref="RefillDays"/> days (saved:
    /// <see cref="WaysideBehavior"/>). It reads the world's own tables when the world starts, so a rebuilt world needs nothing.
    /// </summary>
    public sealed class Wayside : MissionLogic
    {
        public const float Step = 50f, Reach = 150f, SettlementReach = 400f, Radius = 800f, GapMax = 1000f, Side = 14f;
        /// <summary>alive_wayside_told_cover: on the town roads, the gap between things a rider is told of (a find, a builder's
        /// shrine within <see cref="TellReach"/> of the road), a town's gate counting as half of one; no find on a settlement's
        /// ground (<see cref="SettlementClear"/>), where <see cref="PlaceFind"/> would drop it.</summary>
        public const float GapTold = 700f, TellReach = 20f, SettlementClear = 260f;
        public const float ClearOfNode = 20f, ClearOfBuilt = 30f, ShrineUseMetres = 6f;
        public const float ShowMetres = 320f, KeepMetres = 380f, UseMetres = 2.8f, HintMetres = 30f, RefillDays = 10f;
        private const int PerTick = 3, ShareEvery = 8;
        private const float GridCell = 512f;

        public static Wayside Instance => Mission.Current?.GetMissionBehavior<Wayside>();

        public sealed class Find
        {
            public string Id, Kind, Culture, Tale;   // Tale: the wayside tale the plan gave it (Tales.cs)
            public string TaleNow;   // what it's telling while it's in sight: Tale, or another that can be told now
            public string Town, Town2, Village, Village2, LandCulture;   // the settlements round it (TalesBehavior.Locate)
            public List<string> TownsNear, VillagesNear;   // nearest first: a tale begun here takes the first that are open
            public bool Located;
            public Vec2 Road, Normal, Along;
            public bool Tried, Dropped, Hinted, Announced, Standing;   // Standing: the builder's own, no props of ours
            public Vec3 At;
            public LandPlace Land;   // R-125: a place the land simulation says exists (LandMeetings); Stand: where someone of its event stands
            public Vec2 Stand;
            public Robbery Rob;   // a real robbery's own place, while it is fresh (Live)
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public bool Placed => Props.Count > 0;
        }

        private static List<Find> _plan;
        private static string _planFor;
        private static bool _planTold, _planLand, _planFromState;
        private static readonly Dictionary<long, List<Find>> Grid = new Dictionary<long, List<Find>>();

        private float _t, _next, _liveAt;
        private static readonly Dictionary<string, Find> LiveFinds = new Dictionary<string, Find>();   // by robbery; null: no road near it, not asked again
        private readonly List<Robbery> _fresh = new List<Robbery>();
        private Find _prompted;
        private readonly List<Find> _shown = new List<Find>();

        public static int PlanCount => _plan?.Count ?? 0;
        public static IReadOnlyList<Find> Planned => _plan;
        public static int TaleFinds { get; private set; }
        /// <summary>The share of finds given a tale in the plan.</summary>
        public const float TaleShare = 0.3f;
        /// <summary>How many finds a land's own tale is sure of.</summary>
        public const int LandFinds = 3;
        public static int Pass1 { get; private set; }
        public static int Pass2 { get; private set; }
        public int Placed { get; private set; }
        public int Dropped { get; private set; }
        public int Hints { get; private set; }
        /// <summary>Of the hints, how many were a tale; and how many finds with a tale planned had nothing to tell just then.</summary>
        public int TaleHints { get; private set; }
        public int PlainPlanned { get; private set; }
        public string LastHint { get; private set; } = "";
        public int Used { get; private set; }
        public string LastUse { get; private set; } = "";
        public Find Prompted => _prompted;
        public IEnumerable<Find> Shown => _shown;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveWayside || me == null || !me.IsActive() || Campaign.Current == null)
                {
                    if (_shown.Count > 0 && !BattleSettings.AliveWayside) Clear();
                    return;
                }
                if (_prompted != null) Use(me);
                if (_t < _next) return;
                _next = _t + 0.5f;
                if (_plan != null && (_planTold != BattleSettings.AliveWaysideToldCover || _planLand != LandMeetings.On || _planFromState != BattleSettings.LandFindsFromState)) { Clear(); _plan = null; }   // (the switches read live: planned again)
                if (_plan == null || _planFor != LivingWorld.Scene) Plan();
                if (_plan == null) { _next = _t + 10f; return; }
                if (Interiors.Interiors.IsInside || MobileParty.MainParty?.IsCurrentlyAtSea == true) return;
                Stream(me);
            }
            catch (Exception e)
            {
                Log.Info($"wayside: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 20f;
            }
        }

        protected override void OnEndMission()
        {
            Clear();
            // (The plan is the world's and outlives a campaign; a campaign's robberies don't.)
            foreach (Find f in LiveFinds.Values.Where(x => x != null).ToList()) DropLive(f);
            LiveFinds.Clear();
        }

        private void Clear()
        {
            foreach (Find f in _shown)
            {
                foreach (GameEntity e in f.Props) { try { e?.Remove(0); } catch (Exception) { } }
                f.Props.Clear();
                f.TaleNow = null;
                f.Tried = false;
            }
            _shown.Clear();
            _prompted = null;
        }

        // ---------------------------------------------------------------- the plan

        /// <summary>What the builder placed (custom_assets) that is a stop, by name less its culture. Fences, milestones, tents and
        /// the workings (mines, clamps, presses, mills) are scenery: kept clear of, not stops. Wilderness rows aren't read:
        /// only 90 of the 134 ruins, shielings and hermitages were built (S5).</summary>
        private static readonly string[] Covers = { "cwe_inn", "cwe_alehouse", "cwe_relay", "cwe_trading_post", "cwe_toll_booth", "cwe_well_station", "cwe_watchtower", "cwe_timber_keep", "cwe_motte" };
        private static readonly string[] Shrines = { "cwe_wayside_cross", "cwe_idol", "cwe_runestone", "cwe_ovoo", "cwe_standing_stone", "cwe_chapel", "cwe_zawiya" };

        private static bool Named(string name, string[] list)
        {
            foreach (string l in list) if (name == l || name.StartsWith(l + "_")) return true;
            return false;
        }

        /// <summary>Where the finds go, from the road graph and the world's stops. Nothing in the campaign changes it, so it
        /// is the same every time for a world.</summary>
        private static void Plan()
        {
            RoadNetwork net = RoadNetwork.Current;
            if (net == null || net.Segments.Count == 0) return;
            string scene = LivingWorld.Scene;
            Stopwatch sw = Stopwatch.StartNew();

            // The stops, and what to keep clear of.
            CultureInfo inv = CultureInfo.InvariantCulture;
            var stops = new Dictionary<long, List<Vec2>>();
            var towns = new Dictionary<long, List<Vec2>>();
            var built = new Dictionary<long, List<Vec2>>();
            var shrines = new List<Vec2>();
            void Add(Dictionary<long, List<Vec2>> grid, Vec2 p)
            {
                long k = Key(p, 400f);
                if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<Vec2>();
                list.Add(p);
            }
            bool Within(Dictionary<long, List<Vec2>> grid, Vec2 p, float range)
            {
                int cx = (int)Math.Floor(p.x / 400f), cy = (int)Math.Floor(p.y / 400f);
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (!grid.TryGetValue(KeyOf(cx + dx, cy + dy), out var list)) continue;
                        foreach (Vec2 o in list) if ((o - p).Length <= range) return true;
                    }
                }
                return false;
            }
            IEnumerable<string[]> Rows(string table)
            {
                string file = Path.Combine(WorldData.Root, $"{table}_{scene}.tsv");
                if (!File.Exists(file)) yield break;
                foreach (string line in File.ReadAllLines(file))
                    if (line.Length > 0 && line[0] != '#') yield return line.Split('\t');
            }
            bool Coord(string[] f, int at, out Vec2 p)
            {
                p = Vec2.Zero;
                if (f.Length <= at + 1 || !float.TryParse(f[at], NumberStyles.Float, inv, out float x) || !float.TryParse(f[at + 1], NumberStyles.Float, inv, out float y)) return false;
                p = new Vec2(x, y);
                return true;
            }
            foreach (string[] f in Rows("custom_assets"))
            {
                if (!Coord(f, 1, out Vec2 p)) continue;
                Add(built, p);
                if (Named(f[0], Covers)) Add(stops, p);
                else if (Named(f[0], Shrines)) { Add(stops, p); shrines.Add(p); }
            }
            foreach (string[] f in Rows("native_worksites")) if (f.Length > 0 && f[0] != "field" && f[0] != "pasture" && Coord(f, 1, out Vec2 p)) Add(built, p);   // (R-122's furlong rows are land, not buildings: S5, 2026-11-22)
            foreach (string[] f in Rows("native_settlements"))
                if ((f[1] == "village" || f[1] == "castle" || f[1] == "town") && Coord(f, 2, out Vec2 p)) Add(towns, p);
            bool InReach(Vec2 p) => Within(stops, p, Reach) || Within(towns, p, SettlementReach);
            var junctions = new Dictionary<long, List<Vec2>>();
            foreach (RoadNetwork.Node n in net.Nodes) Add(junctions, n.Pos);
            bool Clear(Vec2 p) => !Within(junctions, p, ClearOfNode) && !Within(built, p, ClearOfBuilt);

            // The roads as a graph of samples.
            var index = new Dictionary<long, int>();
            var pos = new List<Vec2>();
            var normal = new List<Vec2>();
            var culture = new List<string>();
            var links = new List<List<(int To, float Len)>>();
            int NodeAt(Vec2 p, Vec2 n, string c)
            {
                long k = ((long)Math.Round(p.x * 10f) << 32) ^ (uint)Math.Round(p.y * 10f);
                if (index.TryGetValue(k, out int id)) return id;
                id = pos.Count;
                index[k] = id;
                pos.Add(p);
                normal.Add(n);
                culture.Add(c);
                links.Add(new List<(int, float)>());
                return id;
            }
            foreach (RoadNetwork.Segment s in net.Segments)
            {
                Vec2[] pts = s.Points;
                if (pts == null || pts.Length < 2) continue;
                int prev = -1;
                float since = 0f;
                for (int i = 0; i < pts.Length; i++)
                {
                    if (i > 0) since += (pts[i] - pts[i - 1]).Length;
                    if (i != 0 && i != pts.Length - 1 && since < Step) continue;
                    Vec2 d = pts[Math.Min(i + 1, pts.Length - 1)] - pts[Math.Max(i - 1, 0)];
                    float len = d.Length;
                    Vec2 n = len > 0.001f ? new Vec2(d.y / len, -d.x / len) : new Vec2(1f, 0f);
                    int node = NodeAt(pts[i], n, s.Culture);
                    if (prev >= 0 && prev != node)
                    {
                        links[node].Add((prev, since));
                        links[prev].Add((node, since));
                    }
                    prev = node;
                    since = 0f;
                }
            }

            // Pass 1: farthest first, until no sample is farther than Radius along the roads from a stop.
            int count = pos.Count;
            var dist = new float[count];
            var heap = new SortedSet<(float D, int N)>();
            for (int i = 0; i < count; i++)
            {
                dist[i] = float.MaxValue;
                if (!InReach(pos[i])) continue;
                dist[i] = 0f;
                heap.Add((0f, i));
            }
            void Relax()
            {
                while (heap.Count > 0)
                {
                    var top = heap.Min;
                    heap.Remove(top);
                    if (top.D > dist[top.N]) continue;
                    foreach ((int To, float Len) l in links[top.N])
                    {
                        float d = top.D + l.Len;
                        if (d >= dist[l.To]) continue;
                        if (dist[l.To] != float.MaxValue) heap.Remove((dist[l.To], l.To));
                        dist[l.To] = d;
                        heap.Add((d, l.To));
                    }
                }
            }
            Relax();
            var chosen = new List<int>();
            void Choose(int node)
            {
                chosen.Add(node);
                dist[node] = 0f;
                heap.Add((0f, node));
                Relax();
            }
            var clear = new bool[count];
            for (int i = 0; i < count; i++) clear[i] = Clear(pos[i]);
            // R-125 (land_finds_from_state): where the land simulation says what stands here, nothing is put by the road to fill a gap.
            bool fromState = BattleSettings.LandFindsFromState && LandMeetings.Table != null;
            while (!fromState)
            {
                int far = -1;
                float best = Radius;
                for (int i = 0; i < count; i++)
                {
                    if (clear[i] && dist[i] != float.MaxValue && dist[i] > best) { best = dist[i]; far = i; }
                }
                if (far < 0) break;
                Choose(far);
            }
            for (int i = 0; i < count && !fromState; i++) if (clear[i] && dist[i] == float.MaxValue) Choose(i);   // (a road with no stop on its part of the graph)
            Pass1 = chosen.Count;

            // Pass 2: each town's road to its two nearest towns.
            var found = new Dictionary<long, List<Vec2>>();
            void AddFound(Vec2 p)
            {
                long k = Key(p, 400f);
                if (!found.TryGetValue(k, out var list)) found[k] = list = new List<Vec2>();
                list.Add(p);
            }
            foreach (int c in chosen) AddFound(pos[c]);
            bool FoundInReach(Vec2 p, float range = Reach)
            {
                int cx = (int)Math.Floor(p.x / 400f), cy = (int)Math.Floor(p.y / 400f);
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (!found.TryGetValue(KeyOf(cx + dx, cy + dy), out var list)) continue;
                        foreach (Vec2 o in list) if ((o - p).Length <= range) return true;
                    }
                }
                return false;
            }
            // alive_wayside_told_cover: a rider is told of a find or a shrine he passes (Tend, within HintMetres), never of a
            // village, an inn or a find down another road; run 20261107_220948 rode 11 min of Sargot's roads past 1 find.
            bool toldCover = BattleSettings.AliveWaysideToldCover;
            float gapMax = toldCover ? GapTold : GapMax;
            var shrineGrid = new Dictionary<long, List<Vec2>>();
            foreach (Vec2 p in shrines) Add(shrineGrid, p);
            bool Covered(Vec2 p) => toldCover ? FoundInReach(p, TellReach) || Within(shrineGrid, p, TellReach) : InReach(p) || FoundInReach(p);
            bool Fits(Vec2 p) => Clear(p) && (!toldCover || !Within(towns, p, SettlementClear));
            var gates = net.Nodes.Where(n => n.Settlement != null && n.Settlement.StartsWith("town_") && !n.Settlement.EndsWith("_port")).ToList();
            var pairs = new SortedSet<string>(StringComparer.Ordinal);
            var byName = gates.ToDictionary(g => g.Settlement);
            foreach (RoadNetwork.Node g in gates)
            {
                foreach (RoadNetwork.Node o in gates.Where(x => x != g).OrderBy(x => (x.Pos - g.Pos).LengthSquared).Take(2))
                    pairs.Add(string.CompareOrdinal(g.Settlement, o.Settlement) < 0 ? g.Settlement + "|" + o.Settlement : o.Settlement + "|" + g.Settlement);
            }
            if (fromState) pairs.Clear();
            foreach (string pair in pairs)
            {
                string[] two = pair.Split('|');
                int from = byName[two[0]].Id, to = byName[two[1]].Id;
                List<int> route = net.Route(from, to);
                if (route == null) continue;
                List<Vec2> pts = net.RoutePoints(from, route);
                void Put(int i)
                {
                    long k = ((long)Math.Round(pts[i].x * 10f) << 32) ^ (uint)Math.Round(pts[i].y * 10f);
                    int node;
                    if (!index.TryGetValue(k, out node))
                    {
                        Vec2 d = pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)];
                        float len = d.Length;
                        node = NodeAt(pts[i], len > 0.001f ? new Vec2(d.y / len, -d.x / len) : new Vec2(1f, 0f), null);
                    }
                    chosen.Add(node);
                    AddFound(pts[i]);
                }
                float gap = toldCover ? gapMax / 2f : 0f;   // (told cover: the gate half a gap, so a ride on through the next town's road keeps the bar)
                int lastFit = -1;   // (told cover: the last point a find fits, and the road since it)
                float sinceFit = 0f;
                for (int i = 1; i < pts.Count; i++)
                {
                    float step = (pts[i] - pts[i - 1]).Length;
                    gap += step;
                    sinceFit += step;
                    if (Covered(pts[i])) { gap = 0f; lastFit = -1; continue; }
                    if (toldCover && Within(towns, pts[i], SettlementClear))
                    {
                        // A settlement's ground ahead: a find at its edge if the gap is half gone, or the ground would add to it.
                        if (gap >= gapMax / 2f && lastFit >= 0) { Put(lastFit); gap = sinceFit; lastFit = -1; }
                        continue;
                    }
                    bool fits = Fits(pts[i]);
                    if (gap >= gapMax && fits) { Put(i); gap = 0f; lastFit = -1; continue; }
                    if (fits) { lastFit = i; sinceFit = 0f; }
                }
            }
            Pass2 = chosen.Count - Pass1;

            // The finds.
            Grid.Clear();
            var plan = new List<Find>(chosen.Count);
            foreach (int node in chosen)
            {
                Vec2 p = pos[node];
                int h = unchecked((int)p.x * 73856093 ^ (int)p.y * 19349663);
                string[] kinds = { "berries", "camp", "cart", "trough", "berries", "camp" };
                var f = new Find
                {
                    Id = $"w_{(int)p.x}_{(int)p.y}", Kind = kinds[(h & 0x7fffffff) % kinds.Length], Culture = culture[node],
                    Road = p, Normal = normal[node], Along = normal[node].RightVec(),
                };
                plan.Add(f);
                long k = Key(p, GridCell);
                if (!Grid.TryGetValue(k, out var list)) Grid[k] = list = new List<Find>();
                list.Add(f);
            }
            // The builder's shrines: no props, a place to pause, unless Places already has one there.
            int standing = 0;
            foreach (Vec2 p in shrines)
            {
                if (Places.All.Any(o => (o.At - p).Length < 30f)) continue;
                var f = new Find { Id = $"w_{(int)p.x}_{(int)p.y}", Kind = "shrine", Road = p, Normal = new Vec2(1f, 0f), Along = new Vec2(0f, 1f), Standing = true };
                plan.Add(f);
                long k = Key(p, GridCell);
                if (!Grid.TryGetValue(k, out var list)) Grid[k] = list = new List<Find>();
                list.Add(f);
                standing++;
            }
            // R-125: the places the land simulation says exist, where an event could be about one (land_meetings).
            List<Find> land = LandMeetings.Finds(net);
            foreach (Find f in land)
            {
                long k = Key(f.Road, GridCell);
                if (!Grid.TryGetValue(k, out var list)) Grid[k] = list = new List<Find>();
                list.Add(f);
            }
            // The tales: at least one find in four leads somewhere (alive_wayside_tales). Assigned whether the switch is on or not:
            // the plan is the world's. A land's own tales get their finds first, or a kind that's rare there would never carry one;
            // then the share is held as it goes, the tales spread evenly. (route_density.py counts the same.)
            var given = new Dictionary<string, int>();
            foreach (Find f in plan) TalesBehavior.Locate(f);
            foreach (TaleDef own in TaleBook.All.Values.Where(t => t.Cultures != null && t.Place == null).OrderBy(t => t.Id, StringComparer.Ordinal))
            {
                foreach (Find f in plan.Where(x => x.Tale == null && own.Finds.Contains(x.Kind) && own.Cultures.Contains(x.LandCulture ?? "")).OrderBy(x => TaleBook.Hash(WorldStory.QuestSalt.Prefix + x.Id + own.Id)).Take(LandFinds))
                {
                    f.Tale = own.Id;
                    given[own.Id] = (given.TryGetValue(own.Id, out int had) ? had : 0) + 1;
                }
            }
            int tales = 0, seen = 0;
            foreach (Find f in plan)
            {
                seen++;
                if (f.Tale != null) { tales++; continue; }
                if (tales >= seen * TaleShare) continue;
                f.Tale = TaleBook.Pick(f.Kind, f.Id, f.LandCulture, given);
                if (f.Tale == null) continue;
                given[f.Tale] = (given.TryGetValue(f.Tale, out int had) ? had : 0) + 1;
                tales++;
            }
            TaleFinds = tales;
            foreach (Find f in land) TalesBehavior.Locate(f);
            plan.AddRange(land);
            _plan = plan;
            _planFor = scene;
            _planTold = toldCover;
            _planLand = LandMeetings.On;
            _planFromState = BattleSettings.LandFindsFromState;
            Log.Info($"wayside: {plan.Count} finds in {scene} ({Pass1} by road distance, {Pass2} on the town roads {(toldCover ? $"(told cover, a gap of {GapTold:F0} m)" : $"(a gap of {GapMax:F0} m)")}, {standing} of the builder's shrines, {land.Count} places of the land's{(fromState ? ", no finds put to fill a gap" : "")};{string.Join(", ", plan.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}"))}) {tales} with a tale; from {count} road samples in {sw.ElapsedMilliseconds} ms");
        }

        private static long KeyOf(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

        private static long Key(Vec2 p, float cell) => KeyOf((int)Math.Floor(p.x / cell), (int)Math.Floor(p.y / cell));

        // ---------------------------------------------------------------- streaming

        private void Stream(Agent me)
        {
            Vec2 here = me.Position.AsVec2;
            for (int i = _shown.Count - 1; i >= 0; i--)
            {
                Find s = _shown[i];
                if ((s.Road - here).Length <= KeepMetres) continue;
                foreach (GameEntity e in s.Props) { try { e?.Remove(0); } catch (Exception) { } }
                s.Props.Clear();
                Tales.Instance?.Hidden(s);
                s.TaleNow = null;
                s.Tried = false;
                s.Hinted = false;
                s.Announced = false;
                if (_prompted == s) _prompted = null;
                _shown.RemoveAt(i);
            }
            Live(here);
            int made = 0;
            int r = (int)Math.Ceiling(ShowMetres / GridCell);
            int cx = (int)Math.Floor(here.x / GridCell), cy = (int)Math.Floor(here.y / GridCell);
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (!Grid.TryGetValue(KeyOf(cx + dx, cy + dy), out var list)) continue;
                    foreach (Find f in list)
                    {
                        if (f.Tried || made >= PerTick || (f.Road - here).Length > ShowMetres) continue;
                        f.Tried = true;
                        made++;
                        f.TaleNow = Tales.Instance?.TaleFor(f);
                        if (PlaceFind(f))
                        {
                            _shown.Add(f);
                            Tales.Instance?.Shown(f);
                        }
                    }
                }
            }
            Tend(me, here);
        }

        /// <summary>R-125: a real robbery near the player has its own place by the nearest road while it is fresh; gone again when it is stale. The finds are
        /// remade from the saved robberies, the same ids, after a load.</summary>
        private void Live(Vec2 here)
        {
            if (!LandMeetings.On || _t < _liveAt) return;
            _liveAt = _t + 5f;
            RobberyLog book = LandRobberies.Instance?.Book;
            RoadNetwork net = RoadNetwork.Current;
            if (book == null || net == null) return;
            double now = CampaignTime.Now.ToDays;
            book.Fresh(here.x, here.y, LandMeetings.RobberyReach, LandMeetings.RobberyDays, now, _fresh);
            foreach (Robbery r in _fresh)
            {
                string id = r.Id;
                if (LiveFinds.ContainsKey(id)) continue;
                Find f = LandMeetings.RobberyFind(r, net);
                LiveFinds[id] = f;
                if (f == null) continue;
                TalesBehavior.Locate(f);
                _plan.Add(f);
                long k = Key(f.Road, GridCell);
                if (!Grid.TryGetValue(k, out var list)) Grid[k] = list = new List<Find>();
                list.Add(f);
                Log.Info($"wayside: a robbery's place {id} by the road at ({f.Road.x:F0},{f.Road.y:F0}), {(f.Road - new Vec2(r.X, r.Y)).Length:F0} m from where it was");
            }
            foreach (Find f in LiveFinds.Values.Where(x => x != null && now - x.Rob.Day > LandMeetings.RobberyDays && !_shown.Contains(x)).ToList()) { DropLive(f); LiveFinds[f.Id] = null; }
        }

        private static void DropLive(Find f)
        {
            _plan?.Remove(f);
            if (Grid.TryGetValue(Key(f.Road, GridCell), out var list)) list.Remove(f);
        }

        private void Tend(Agent me, Vec2 here)
        {
            bool busy = Busy();
            Find near = null;
            float best = float.MaxValue;
            foreach (Find f in _shown)
            {
                float d = (f.At.AsVec2 - here).Length;
                if (f.Land != null && (d > HintMetres || Tales.Instance?.HookFor(f) == null)) continue;   // (a place of the land's is told of for its event only)
                if (me.MountAgent != null)
                {
                    if (f.Hinted || d > HintMetres || busy) continue;
                    string meeting = MeetingDirector.On ? (f.TaleNow != null ? (f.Land != null ? "tale:" + f.Kind : "tale") : "wayside:" + f.Kind) : null;
                    if (!MeetingDirector.May(meeting)) continue;
                    MeetingDirector.Told(meeting);
                    f.Hinted = true;
                    Hints++;
                    string hook = Tales.Instance?.HookFor(f);
                    if (hook != null) TaleHints++;
                    else if (f.Tale != null) PlainPlanned++;
                    LastHint = hook ?? RiderLine(f);
                    Say(LastHint);
                    Log.Info($"wayside: a rider told of {f.Id} ({f.Kind}){(hook != null ? ", a tale: " + f.TaleNow : "")}");
                    WaysideBehavior.Instance?.Told(hook != null);
                    if (Hints % ShareEvery == 0) LogShare();
                }
                else if (!busy && f.Land == null && d < best && d < (f.Standing ? ShrineUseMetres : UseMetres)) { best = d; near = f; }
            }
            if (near == _prompted) return;
            _prompted = near;
            if (near != null && !near.Announced)
            {
                near.Announced = true;
                Say($"[{GameTexts.FindText("str_ui_agent_interaction_use")}] {UseLine(near)}");
            }
        }

        /// <summary>The share that really led somewhere on rides: this session, then the whole game (the book's bar: at least one in four).</summary>
        public void LogShare()
        {
            WaysideBehavior saved = WaysideBehavior.Instance;
            Log.Info($"wayside: share on rides: {TaleHints} of {Hints} finds told of led somewhere ({TaleHints * 100f / Math.Max(1, Hints):F0} %), {PlainPlanned} plain though a tale was planned; this game {saved?.RideTales ?? 0} of {saved?.RideHints ?? 0} ({(saved?.RideTales ?? 0) * 100f / Math.Max(1, saved?.RideHints ?? 0):F0} %); {TalesBehavior.Instance?.Runs.Count ?? 0} under way");
        }

        private static bool Busy() =>
            Mission.Current.Mode == MissionMode.Battle || Mission.Current.Mode == MissionMode.Conversation || Campaign.Current.CurrentMenuContext != null
            || Campaign.Current.ConversationManager.IsConversationInProgress || Context.OpenWorldCampaignContext.InPlayerFight;

        /// <summary>Beside the road on firm dry ground: the other side, or 30 m along, if this one won't do.</summary>
        private bool PlaceFind(Find f)
        {
            Scene scene = Mission.Scene;
            if (f.Land != null) return PlaceLand(f, scene);
            if (f.Standing)
            {
                f.At = new Vec3(f.Road.x, f.Road.y, scene.GetTerrainHeight(f.Road, true));
                return true;
            }
            TaleDef told = null;
            string outcome = TalesBehavior.Instance != null && BattleSettings.AliveWaysideTales ? TalesBehavior.Instance.OutcomeAt(f.Id, out told) : null;
            if (outcome != null && told != null && told.Leave.TryGetValue(outcome, out string after))
            {
                // What the tale left here.
                f.At = new Vec3(f.Road.x + f.Normal.x * Side, f.Road.y + f.Normal.y * Side, scene.GetTerrainHeight(f.Road + f.Normal * Side, true));
                foreach (string prefab in after.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) Prop(f, prefab, f.Props.Count * 2.2f, 0f, 0f);
                if (f.Props.Count == 0) return false;   // (nothing stands here now)
                Placed++;
                return true;
            }
            foreach (float along in new[] { 0f, 30f, -30f })
            {
                foreach (int side in new[] { 1, -1 })
                {
                    Vec2 at = f.Road + f.Along * along + f.Normal * (Side * side);
                    float ground = scene.GetTerrainHeight(at, true);
                    float water = scene.GetWaterLevelAtPosition(at, true, true);
                    if (water > -1000f && water > ground - 0.5f) continue;
                    if (scene.GetNormalAt(at).z < 0.86f) continue;
                    if (Society.LawLogic.SettlementHere(at) != null) continue;
                    f.At = new Vec3(at.x, at.y, ground);
                    Lay(f, -f.Normal * side);
                    if (!f.Placed) continue;
                    Placed++;
                    return true;
                }
            }
            f.Dropped = true;
            Dropped++;
            Log.Info($"wayside: {f.Id} ({f.Kind}) has no firm dry ground beside the road at ({f.Road.x:F0},{f.Road.y:F0})");
            return false;
        }

        /// <summary>R-125: a place of the land's. The place itself is the builder's; only where its people stand is found here, on firm dry ground, with
        /// the things of the event that is on, if it has any.</summary>
        private bool PlaceLand(Find f, Scene scene)
        {
            Vec2 here = Mission.MainAgent?.Position.AsVec2 ?? f.Road;
            Vec2 stand = LandMeetings.StandFor(f, here);
            float back = Math.Max(0f, Vec2.DotProduct(stand - f.Road, f.Normal) - 3.5f);   // (as far as the road's edge on this side, then the other side)
            foreach ((float along, float across) in new[] { (0f, 0f), (6f, 0f), (-6f, 0f), (0f, -back), (8f, -back), (-8f, -back), (14f, 0f), (-14f, 0f), (0f, -back - 7f), (10f, -back - 7f), (-10f, -back - 7f) })
            {
                Vec2 at = stand + f.Along * along + f.Normal * across;
                float ground = scene.GetTerrainHeight(at, true);
                float water = scene.GetWaterLevelAtPosition(at, true, true);
                if (water > -1000f && water > ground - 0.5f) continue;
                if (scene.GetNormalAt(at).z < 0.82f) continue;
                f.At = new Vec3(at.x, at.y, ground);
                if (f.TaleNow != null && TaleBook.All.TryGetValue(f.TaleNow, out TaleDef def) && !string.IsNullOrEmpty(def.Props))
                {
                    int i = 0;
                    float yaw = (float)Math.Atan2(f.Along.y, f.Along.x);
                    foreach (string prefab in def.Props.Split(',')) { Prop(f, prefab, f.Normal.x * 2.4f + f.Along.x * i * 1.8f, f.Normal.y * 2.4f + f.Along.y * i * 1.8f, yaw); i++; }
                }
                Placed++;
                return true;
            }
            f.Dropped = true;
            Dropped++;
            Log.Info($"wayside: {f.Id} ({f.Kind}) has no firm dry ground to stand on at ({stand.x:F0},{stand.y:F0})");
            return false;
        }

        private void Lay(Find f, Vec2 toRoad)
        {
            var rng = new Random(f.Id.GetHashCode());
            float yaw = (float)Math.Atan2(toRoad.y, toRoad.x) - (float)Math.PI / 2f;
            if (f.TaleNow != null && TaleBook.All.TryGetValue(f.TaleNow, out TaleDef def) && !string.IsNullOrEmpty(def.Props))
            {
                // A tale's own look: a dead rider rather than a traveller's stop.
                int i = 0;
                foreach (string prefab in def.Props.Split(',')) Prop(f, prefab, (i++) * 1.8f, 0f, yaw);
                return;
            }
            switch (f.Kind)
            {
                case "cart":
                    Prop(f, new[] { "bd_cartbroken_a", "bd_cartbroken_b", "bd_cartbroken_c", "bd_cartbroken_d" }[rng.Next(4)], 0f, 0f, yaw);
                    Prop(f, "bd_sack_a", 2.2f, 1.2f, yaw + 1.1f);
                    Prop(f, "bd_sack_b", 2.6f, -0.8f, yaw + 2.4f);
                    break;
                case "camp":
                    Prop(f, "bd_sack_heap_a", 0f, 0f, yaw);
                    Prop(f, "bd_log_and_axe", 2.4f, 0.6f, yaw + 0.7f);
                    Prop(f, "bd_barrel_a", -1.8f, 1.0f, yaw);
                    break;
                case "trough":
                    Prop(f, "bd_trough_a", 0f, 0f, yaw);
                    Prop(f, "bd_barrel_a", 2.0f, 0.4f, yaw);
                    break;
                default:
                    Prop(f, "shrub_b", 0f, 0f, yaw);
                    for (int i = 0; i < 3; i++)
                    {
                        double a = rng.NextDouble() * Math.PI * 2, d = 1.4 + rng.NextDouble() * 1.8;
                        Prop(f, "shrub_b", (float)(Math.Cos(a) * d), (float)(Math.Sin(a) * d), (float)a);
                    }
                    break;
            }
        }

        private void Prop(Find f, string prefab, float x, float y, float yaw)
        {
            if (!GameEntity.PrefabExists(prefab)) return;
            Scene scene = Mission.Scene;
            Vec2 at = f.At.AsVec2 + new Vec2(x, y);
            MatrixFrame m = MatrixFrame.Identity;
            m.rotation.RotateAboutUp(yaw);
            m.origin = new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true));
            GameEntity e = GameEntity.Instantiate(scene, prefab, m);
            if (e != null) f.Props.Add(e);
        }

        // ---------------------------------------------------------------- using one

        private static string RiderLine(Find f)
        {
            switch (f.Kind)
            {
                case "cart": return "A broken cart beside the road. Get down to search it.";
                case "camp": return "Someone's left a stop by the road. Get down to look through it.";
                case "shrine": return "A wayside shrine. Get down to pause at it.";
                case "trough": return "A trough by the road. Get down to drink.";
                default: return "Berry bushes by the road. Get down to pick them.";
            }
        }

        private static string UseLine(Find f)
        {
            switch (f.Kind)
            {
                case "cart": return "Search the cart";
                case "camp": return "Look through the stop";
                case "shrine": return "Pause at the shrine";
                case "trough": return "Drink";
                default: return "Pick the berries";
            }
        }

        private void Use(Agent me)
        {
            if (_prompted == null || me.MountAgent != null || Busy() || (_prompted.At.AsVec2 - me.Position.AsVec2).Length > (_prompted.Standing ? ShrineUseMetres : UseMetres) + 0.5f) return;
            if (!(InteractionHub.Instance?.Focused == null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13))) return;
            Act(_prompted);
        }

        private void Act(Find f)
        {
            if (Tales.Instance?.ActAt(f) == true) { _prompted = null; return; }
            WaysideBehavior saved = WaysideBehavior.Instance;
            _prompted = null;
            if (saved == null) return;
            MobileParty party = MobileParty.MainParty;
            Hero hero = Hero.MainHero;
            string told;
            if (!saved.Ready(f.Id, f.Kind == "trough" ? 0.2f : RefillDays))
                told = f.Kind == "cart" || f.Kind == "camp" ? "Someone has been through this before you. Nothing left." : f.Kind == "berries" ? "They've been picked bare." : f.Kind == "shrine" ? "You've paused here not long since." : "The trough is dry for now.";
            else
            {
                saved.Done(f.Id);
                var rnd = new Random(f.Id.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
                switch (f.Kind)
                {
                    case "cart":
                    {
                        int coins = 8 + rnd.Next(38);
                        GiveGoldAction.ApplyBetweenCharacters(null, hero, coins, true);
                        hero.AddSkillXp(DefaultSkills.Scouting, 8f);
                        told = $"Under the cart's boards, a dropped purse: {coins} denars.";
                        break;
                    }
                    case "camp":
                    {
                        ItemObject food = MBObjectManager.Instance.GetObject<ItemObject>("grain");
                        int n = 2 + rnd.Next(3);
                        if (food != null) party.ItemRoster.AddToCounts(food, n);
                        hero.AddSkillXp(DefaultSkills.Scouting, 6f);
                        told = $"Whoever left it meant to come back and hasn't: {n} measures of grain.";
                        break;
                    }
                    case "shrine":
                    {
                        party.RecentEventsMorale += 1f;
                        TalesBehavior.Instance?.Prayed(f.Id);
                        told = "You pause a moment, as travellers do. The men march easier for it.";
                        break;
                    }
                    case "trough":
                    {
                        SurvivalBehavior.Instance?.Drink("a wayside trough");
                        HorseWind.Instance?.Watered();
                        told = "Cold water. Men and horses drink their fill.";
                        break;
                    }
                    default:
                    {
                        if (CampaignTime.Now.GetSeasonOfYear == CampaignTime.Seasons.Winter) { told = "Bare at this time of year."; break; }
                        ItemObject food = MBObjectManager.Instance.GetObject<ItemObject>("grape") ?? DefaultItems.Grain;
                        int n = 1 + rnd.Next(3);
                        party.ItemRoster.AddToCounts(food, n);
                        hero.AddSkillXp(DefaultSkills.Scouting, 4f);
                        told = $"You strip the bushes: {n} portions for the stores.";
                        break;
                    }
                }
                Used++;
            }
            LastUse = told;
            Say(told);
            Log.Info($"wayside: {f.Id} ({f.Kind}): {told}");
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }

    /// <summary>The wayside finds used, and when (plain rows, so the save needs no types of ours).</summary>
    public class WaysideBehavior : CampaignBehaviorBase
    {
        public static WaysideBehavior Instance { get; private set; }
        private List<string> _rows = new List<string>();
        private readonly Dictionary<string, double> _days = new Dictionary<string, double>();
        private int _rideHints, _rideTales;
        public int RideHints => _rideHints;
        public int RideTales => _rideTales;

        public void Told(bool tale)
        {
            _rideHints++;
            if (tale) _rideTales++;
        }

        public WaysideBehavior() { Instance = this; }

        public override void RegisterEvents() { Instance = this; }

        public override void SyncData(IDataStore dataStore)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (dataStore.IsSaving) _rows = _days.Select(kv => kv.Key + "|" + kv.Value.ToString("F1", inv)).ToList();
            dataStore.SyncData("cwe_wayside_used", ref _rows);
            dataStore.SyncData("cwe_wayside_ride_hints", ref _rideHints);
            dataStore.SyncData("cwe_wayside_ride_tales", ref _rideTales);
            if (!dataStore.IsLoading) return;
            _days.Clear();
            foreach (string row in _rows ?? new List<string>())
            {
                int bar = row.LastIndexOf('|');
                if (bar > 0 && double.TryParse(row.Substring(bar + 1), NumberStyles.Float, inv, out double d)) _days[row.Substring(0, bar)] = d;
            }
        }

        public bool Ready(string id, float days) => !_days.TryGetValue(id, out double d) || CampaignTime.Now.ToDays - d >= days;

        public void Done(string id) => _days[id] = CampaignTime.Now.ToDays;
    }
}
