using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using RoadNetwork = CalradiaWorldEngine.Gameplay.Roads.RoadNetwork;

namespace CalradiaWorldEngine.Gameplay.Ambush
{
    /// <summary>A place on a road where an ambush can wait (ROADS_DESIGN 7.3).</summary>
    public sealed class AmbushSite
    {
        public int Id;
        /// <summary>World position on the road (scene metres).</summary>
        public Vec2 At;
        /// <summary>The road's direction here, and the side the cover is on (unit vectors).</summary>
        public Vec2 Along, Cover;
        /// <summary>Height of the bank above the road on the cover side (m), and the road's turn here (degrees).</summary>
        public float Relief, Bend;
        public float Score;
        public Settlement Hideout;
        public int Tier;
        /// <summary>Road sites (ambush_parties): banks on both sides of the road.</summary>
        public bool Defile;

        public string Why => $"{(Relief >= AmbushSites.MinRelief ? $"bank {Relief:F1} m" : "")}{(Relief >= AmbushSites.MinRelief && Bend >= AmbushSites.MinBend ? ", " : "")}" +
                             $"{(Bend >= AmbushSites.MinBend ? $"bend {Bend:F0} deg" : "")} on a T{Tier} road, {Hideout?.Name?.ToString() ?? "no hideout"} near";

        /// <summary>A point on the cover side, d metres off the road and s metres along it.</summary>
        public Vec2 Off(float d, float s = 0f) => At + Cover * d + Along * s;
    }

    /// <summary>
    /// Ambush sites (ROADS_DESIGN 7.3), found at the open world's start from the road graph the builder wrote
    /// (native_road_graph_&lt;scene&gt;.tsv) and the scene's terrain, until the builder writes them itself:
    /// road points at least <see cref="SettlementClearance"/> from any town, castle or village and within
    /// <see cref="HideoutReach"/> of a hideout, where the road runs below a bank at least <see cref="MinRelief"/> high
    /// within 20-40 m, or turns at least <see cref="MinBend"/> degrees over 120 m (a blind bend). At most
    /// <see cref="PerHideout"/> per hideout, <see cref="Spacing"/> apart, best first. Forest is not scored yet: the
    /// world's tree data far from the player is the near tier's only (WISHLIST_SOCIETY_WAR 7.7, "thin forests").
    /// </summary>
    public static class AmbushSites
    {
        /// <summary>The road graph's file is in map metres; RoadNetwork takes the window's origin off, and so do we (ambush_sites_frame). The shipped
        /// world's origin is (0, 0), where this is nothing.</summary>
        private static Vec2 GraphShift => BattleSettings.AmbushSitesFrame ? -LivingWorld.MapToScene(Vec2.Zero) : Vec2.Zero;

        public const float SettlementClearance = 1500f, HideoutReach = 6000f, MinRelief = Logic.AmbushPlan.MinRelief, MinBend = Logic.AmbushPlan.MinBend, Spacing = 1000f, Step = 50f;
        public const int PerHideout = 8;

        public static readonly List<AmbushSite> All = new List<AmbushSite>();
        public static bool Ready { get; private set; }
        /// <summary>R-125: the sites are the land's lonely stretches (ambush_lurks), not banks and bends.</summary>
        public static bool FromLurks { get; private set; }
        public static string Report { get; private set; } = "not built";
        private static string _builtFor;
        private static readonly WeakReference<TaleWorlds.CampaignSystem.Campaign> _builtCampaign = new WeakReference<TaleWorlds.CampaignSystem.Campaign>(null);

        /// <summary>Builds the sites for this scene (once per scene and campaign); cheap enough for the mission start.</summary>
        public static void Build(Scene scene, string sceneName)
        {
            // Once per scene and campaign, sites found or not (they hold the campaign's hideouts: after loading another save
            // the old references would match no patrol, and a world with no sites would be rebuilt every half second).
            var campaign = TaleWorlds.CampaignSystem.Campaign.Current;
            if (_builtFor == sceneName && _builtCampaign.TryGetTarget(out var had) && had == campaign) return;
            All.Clear();
            Ready = false;
            FromLurks = false;
            _builtFor = sceneName;
            _builtCampaign.SetTarget(campaign);
            var sw = Stopwatch.StartNew();
            try
            {
                WorldPlaces.Load(sceneName);
                var towns = WorldPlaces.All.Where(p => p.Kind != "hideout").Select(p => p.Centre).ToList();
                var hideouts = WorldPlaces.All.Where(p => p.Kind == "hideout" && p.Settlement != null).ToList();
                string path = System.IO.Path.Combine(WorldData.Root, $"native_road_graph_{sceneName}.tsv");
                if (!File.Exists(path) || hideouts.Count == 0)
                {
                    Report = $"no road graph ({File.Exists(path)}) or no hideouts ({hideouts.Count})";
                    Log.Info("ambush sites: " + Report);
                    return;
                }
                List<AmbushSite> lurks = Lurks(scene, hideouts, out string lurksReport);
                if (lurks != null)
                {
                    foreach (AmbushSite s in lurks) { s.Id = All.Count; All.Add(s); }
                    Ready = All.Count > 0;
                    FromLurks = Ready;
                    Report = lurksReport;
                    Log.Info("ambush sites: " + Report);
                    return;
                }
                var candidates = new List<AmbushSite>();
                int samples = 0, near = 0;
                var inv = CultureInfo.InvariantCulture;
                Vec2 shift = GraphShift;
                foreach (string line in File.ReadLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 8) continue;
                    int tier = f[1].Length > 1 && char.IsDigit(f[1][1]) ? f[1][1] - '0' : 3;
                    var pts = new List<Vec2>();
                    foreach (string tok in f[7].Split(' '))
                    {
                        int c = tok.IndexOf(',');
                        if (c > 0 && float.TryParse(tok.Substring(0, c), NumberStyles.Float, inv, out float x) && float.TryParse(tok.Substring(c + 1), NumberStyles.Float, inv, out float y)) pts.Add(new Vec2(x, y) - shift);
                    }
                    if (pts.Count < 3) continue;
                    var arc = new float[pts.Count];
                    for (int i = 1; i < pts.Count; i++) arc[i] = arc[i - 1] + (pts[i] - pts[i - 1]).Length;
                    for (float s = Step; s < arc[pts.Count - 1] - Step; s += Step)
                    {
                        samples++;
                        Vec2 p = At(pts, arc, s);
                        Place hideout = null;
                        float hd = HideoutReach;
                        foreach (Place h in hideouts)
                        {
                            float d = (h.Centre - p).Length;
                            if (d < hd) { hd = d; hideout = h; }
                        }
                        if (hideout == null || towns.Any(t => (t - p).LengthSquared < SettlementClearance * SettlementClearance)) continue;
                        near++;
                        Vec2 back = At(pts, arc, s - 60f), ahead = At(pts, arc, s + 60f);
                        Vec2 t1 = (p - back).Normalized(), t2 = (ahead - p).Normalized();
                        if (t1.LengthSquared < 0.5f || t2.LengthSquared < 0.5f) continue;
                        float bend = MathF.Acos(MathF.Clamp(Vec2.DotProduct(t1, t2), -1f, 1f)) * 180f / MathF.PI;
                        Vec2 along = (ahead - back).Normalized();
                        Vec2 left = new Vec2(-along.y, along.x);
                        float h0 = scene.GetTerrainHeight(p, true);
                        float bestRelief = 0f;
                        Vec2 cover = left;
                        foreach (Vec2 side in new[] { left, -left })
                        {
                            foreach (float r in new[] { 20f, 30f, 40f })
                            {
                                float dh = scene.GetTerrainHeight(p + side * r, true) - h0;
                                if (dh > bestRelief) { bestRelief = dh; cover = side; }
                            }
                        }
                        if (!Logic.AmbushPlan.SiteQualifies(bestRelief, bend)) continue;
                        // A blind bend with no bank: hide on its inside (the side the road turns toward).
                        if (bestRelief < MinRelief) cover = Vec2.DotProduct(t2 - t1, left) >= 0f ? left : -left;
                        candidates.Add(new AmbushSite
                        {
                            At = p, Along = along, Cover = cover, Relief = bestRelief, Bend = bend, Tier = tier, Hideout = hideout.Settlement,
                            Score = Math.Min(bestRelief, 15f) + Math.Min(bend, 90f) / 15f + (tier >= 2 ? 1f : 0f),
                        });
                    }
                }
                foreach (var g in candidates.GroupBy(c => c.Hideout))
                {
                    var picked = new List<AmbushSite>();
                    foreach (AmbushSite c in g.OrderByDescending(c => c.Score))
                    {
                        if (picked.Count >= PerHideout) break;
                        if (picked.Any(q => (q.At - c.At).LengthSquared < Spacing * Spacing) || All.Any(q => (q.At - c.At).LengthSquared < Spacing * Spacing)) continue;
                        c.Id = All.Count;
                        picked.Add(c);
                        All.Add(c);
                    }
                }
                Ready = All.Count > 0;
                Report = $"{All.Count} sites by {All.Select(s => s.Hideout).Distinct().Count()} of {hideouts.Count} hideouts ({candidates.Count} candidates of {near} road points near hideouts, " +
                         $"{samples} sampled every {Step:F0} m; banks {All.Count(s => s.Relief >= MinRelief)}, bends {All.Count(s => s.Bend >= MinBend)}) in {sw.ElapsedMilliseconds} ms";
                Log.Info("ambush sites: " + Report);
            }
            catch (Exception e)
            {
                Report = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info("ambush sites: " + Report);
            }
        }

        /// <summary>R-125 (ambush_lurks): the lonely stretches the land simulation says robbing pays on, as the sites, busiest first -- no bank, bend, spacing
        /// or number asked of them, since the simulation has said why they are there (traffic worth robbing, out of earshot, in the wood). One that
        /// isn't within <see cref="LurkRoad"/> of a built road is left out: the parties keep to the roads. Null: off, or the world has none, and the
        /// ground decides as before.</summary>
        private static List<AmbushSite> Lurks(Scene scene, List<Place> hideouts, out string report)
        {
            report = null;
            Logic.LandPlaceTable t = BattleSettings.AmbushLurks ? Alive.LandMeetings.Table : null;
            RoadNetwork net = t == null ? null : RoadNetwork.Current;
            if (net == null) return null;
            var sites = new List<AmbushSite>();
            int all = 0, off = 0;
            foreach (Logic.LandPlace l in t.Places)
            {
                if (l.Kind != "lurk") continue;
                all++;
                if (!net.NearestRoad(new Vec2(l.X, l.Y), LurkRoad, out var seg, out int pt, out float _)) { off++; continue; }
                Vec2 p = seg.Points[pt];
                Vec2 back = seg.Points[Math.Max(pt - 2, 0)], ahead = seg.Points[Math.Min(pt + 2, seg.Points.Length - 1)];
                Vec2 along = (ahead - back).LengthSquared > 0.01f ? (ahead - back).Normalized() : new Vec2(1f, 0f);
                var left = new Vec2(-along.y, along.x);
                float h0 = scene.GetTerrainHeight(p, true), bestRelief = 0f, other = 0f;
                // (The side the wood is nearest on, when the row says: facing. Else the higher side; level ground, the place's own side of the road.)
                double wood = l.Facing * Math.PI / 180.0;
                Vec2 to = l.HasFacing ? new Vec2((float)Math.Cos(wood), (float)Math.Sin(wood)) : new Vec2(l.X, l.Y) - p;
                Vec2 cover = Vec2.DotProduct(to, left) >= 0f ? left : -left;
                foreach (Vec2 side in new[] { left, -left })
                {
                    float rise = 0f;
                    foreach (float r in new[] { 20f, 30f, 40f }) rise = Math.Max(rise, scene.GetTerrainHeight(p + side * r, true) - h0);
                    if (rise > bestRelief) { other = bestRelief; bestRelief = rise; if (rise >= 1f && !l.HasFacing) cover = side; }
                    else other = Math.Max(other, rise);
                }
                Place hideout = null;
                float hd = HideoutReach;
                foreach (Place h in hideouts)
                {
                    float d = (h.Centre - p).Length;
                    if (d < hd) { hd = d; hideout = h; }
                }
                sites.Add(new AmbushSite
                {
                    At = p, Along = along, Cover = cover, Relief = bestRelief, Tier = seg.Tier, Hideout = hideout?.Settlement, Defile = Logic.AmbushPlan.IsDefile(other),
                    Score = float.IsNaN(l.Flow) ? 0f : l.Flow,
                });
            }
            if (sites.Count == 0) return null;
            sites.Sort((a, b) => b.Score.CompareTo(a.Score));
            report = $"{sites.Count} of the simulation's {all} lonely stretches ({off} not on a built road, {sites.Count(s => s.Hideout != null)} with a hideout within {HideoutReach:F0} m)";
            return sites;
        }

        public const float LurkRoad = 60f;

        private static Vec2 At(List<Vec2> pts, float[] arc, float s)
        {
            if (s <= 0f) return pts[0];
            for (int i = 1; i < pts.Count; i++)
            {
                if (arc[i] < s) continue;
                float seg = arc[i] - arc[i - 1];
                return seg < 1e-3f ? pts[i] : pts[i - 1] + (pts[i] - pts[i - 1]) * ((s - arc[i - 1]) / seg);
            }
            return pts[pts.Count - 1];
        }

        public static AmbushSite Nearest(Vec2 p, float within)
        {
            AmbushSite best = null;
            float bd = within * within;
            foreach (AmbushSite s in All)
            {
                float d = (s.At - p).LengthSquared;
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        public static List<AmbushSite> OfHideout(Settlement hideout) => All.Where(s => s.Hideout == hideout).ToList();

        // ---------------------------------------------------------------- ambush_parties: sites on every road

        /// <summary>ambush_parties (LOOT_AND_AMBUSH.md 2): sites on every road, not only near hideouts, for parties lying in wait
        /// for each other -- the same ground rules (a bank of <see cref="MinRelief"/> within 20-40 m, or a blind bend of
        /// <see cref="MinBend"/>; banks on both sides make a defile), <see cref="RoadClearance"/> (500 m; the hideout sites keep <see cref="SettlementClearance"/>) from towns, castles and
        /// villages, <see cref="RoadSpacing"/> apart, best first. <see cref="AmbushSite.Hideout"/> is the nearest hideout within
        /// <see cref="HideoutReach"/> or null. Not yet: fords and bridges (the graph's crossings) and forest edges (no far tree
        /// data) -- logged as not scored.</summary>
        public const float RoadSpacing = 600f, RoadClearance = 500f;   // (O6 run 20261116_155849: 9 sites on 788 km of road with the hideout sites' 1,500 m / 1,500 m, and in 58 hours no band had a quarry whose way passed one)
        public static readonly List<AmbushSite> Roads = new List<AmbushSite>();
        public static bool RoadsReady { get; private set; }
        public static string RoadsReport { get; private set; } = "not built";
        private static string _roadsFor;
        private static readonly WeakReference<TaleWorlds.CampaignSystem.Campaign> _roadsCampaign = new WeakReference<TaleWorlds.CampaignSystem.Campaign>(null);

        public static void BuildRoads(Scene scene, string sceneName)
        {
            var campaign = TaleWorlds.CampaignSystem.Campaign.Current;
            if (_roadsFor == sceneName && _roadsCampaign.TryGetTarget(out var had) && had == campaign) return;
            Roads.Clear();
            RoadsReady = false;
            _roadsFor = sceneName;
            _roadsCampaign.SetTarget(campaign);
            var sw = Stopwatch.StartNew();
            try
            {
                WorldPlaces.Load(sceneName);
                var towns = WorldPlaces.All.Where(p => p.Kind != "hideout").Select(p => p.Centre).ToList();
                var hideouts = WorldPlaces.All.Where(p => p.Kind == "hideout" && p.Settlement != null).ToList();
                string path = System.IO.Path.Combine(WorldData.Root, $"native_road_graph_{sceneName}.tsv");
                if (!File.Exists(path)) { RoadsReport = "no road graph"; Log.Info("ambush road sites: " + RoadsReport); return; }
                List<AmbushSite> lurks = Lurks(scene, hideouts, out string lurksReport);
                if (lurks != null)
                {
                    foreach (AmbushSite s in lurks) { s.Id = 10000 + Roads.Count; Roads.Add(s); }
                    RoadsReady = Roads.Count > 0;
                    RoadsReport = lurksReport;
                    Log.Info("ambush road sites: " + RoadsReport);
                    return;
                }
                var candidates = new List<AmbushSite>();
                int samples = 0, clear = 0;
                var inv = CultureInfo.InvariantCulture;
                Vec2 shift = GraphShift;
                foreach (string line in File.ReadLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 8) continue;
                    int tier = f[1].Length > 1 && char.IsDigit(f[1][1]) ? f[1][1] - '0' : 3;
                    var pts = new List<Vec2>();
                    foreach (string tok in f[7].Split(' '))
                    {
                        int c = tok.IndexOf(',');
                        if (c > 0 && float.TryParse(tok.Substring(0, c), NumberStyles.Float, inv, out float x) && float.TryParse(tok.Substring(c + 1), NumberStyles.Float, inv, out float y)) pts.Add(new Vec2(x, y) - shift);
                    }
                    if (pts.Count < 3) continue;
                    var arc = new float[pts.Count];
                    for (int i = 1; i < pts.Count; i++) arc[i] = arc[i - 1] + (pts[i] - pts[i - 1]).Length;
                    for (float s = Step; s < arc[pts.Count - 1] - Step; s += Step)
                    {
                        samples++;
                        Vec2 p = At(pts, arc, s);
                        if (towns.Any(t => (t - p).LengthSquared < RoadClearance * RoadClearance)) continue;
                        clear++;
                        Vec2 back = At(pts, arc, s - 60f), ahead = At(pts, arc, s + 60f);
                        Vec2 t1 = (p - back).Normalized(), t2 = (ahead - p).Normalized();
                        if (t1.LengthSquared < 0.5f || t2.LengthSquared < 0.5f) continue;
                        float bend = MathF.Acos(MathF.Clamp(Vec2.DotProduct(t1, t2), -1f, 1f)) * 180f / MathF.PI;
                        Vec2 along = (ahead - back).Normalized();
                        Vec2 left = new Vec2(-along.y, along.x);
                        float h0 = scene.GetTerrainHeight(p, true);
                        float bestRelief = 0f, otherRelief = 0f;
                        Vec2 cover = left;
                        foreach (Vec2 side in new[] { left, -left })
                        {
                            float sideBest = 0f;
                            foreach (float r in new[] { 20f, 30f, 40f }) sideBest = Math.Max(sideBest, scene.GetTerrainHeight(p + side * r, true) - h0);
                            if (sideBest > bestRelief) { otherRelief = bestRelief; bestRelief = sideBest; cover = side; }
                            else otherRelief = Math.Max(otherRelief, sideBest);
                        }
                        if (!Logic.AmbushPlan.SiteQualifies(bestRelief, bend)) continue;
                        if (bestRelief < MinRelief) cover = Vec2.DotProduct(t2 - t1, left) >= 0f ? left : -left;
                        Place hideout = null;
                        float hd = HideoutReach;
                        foreach (Place h in hideouts)
                        {
                            float d = (h.Centre - p).Length;
                            if (d < hd) { hd = d; hideout = h; }
                        }
                        bool defile = Logic.AmbushPlan.IsDefile(otherRelief);
                        candidates.Add(new AmbushSite
                        {
                            At = p, Along = along, Cover = cover, Relief = bestRelief, Bend = bend, Tier = tier, Hideout = hideout?.Settlement, Defile = defile,
                            Score = Logic.AmbushPlan.SiteScore(bestRelief, bend, tier, defile),
                        });
                    }
                }
                foreach (AmbushSite c in candidates.OrderByDescending(c => c.Score))
                {
                    if (Roads.Any(q => (q.At - c.At).LengthSquared < RoadSpacing * RoadSpacing)) continue;
                    c.Id = 10000 + Roads.Count;
                    Roads.Add(c);
                }
                RoadsReady = Roads.Count > 0;
                RoadsReport = $"{Roads.Count} road sites ({Roads.Count(s => s.Defile)} defiles, {Roads.Count(s => !s.Defile && s.Relief >= MinRelief)} banks, " +
                              $"{Roads.Count(s => s.Relief < MinRelief)} blind bends; fords, bridges and forest edges not scored) from {candidates.Count} candidates of {clear} road points " +
                              $"clear of settlements, {samples} sampled every {Step:F0} m, in {sw.ElapsedMilliseconds} ms";
                Log.Info("ambush road sites: " + RoadsReport);
            }
            catch (Exception e)
            {
                RoadsReport = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info("ambush road sites: " + RoadsReport);
            }
        }
    }
}
