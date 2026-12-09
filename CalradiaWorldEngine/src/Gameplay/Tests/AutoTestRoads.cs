using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Roads;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:roads (ROADS_DESIGN.md R6a/b/d; all three switched on for the run): the road network read; the speed bonus
        /// on a party on a road and none off it; AI paths laid along the roads (re-pathed by the native call, every
        /// corner on a road, the cost per call); the share of their positions on a road over 20 s; a column on a road;
        /// the player's mount held off road and free on it; a signpost at the nearest junction, its script, its lines,
        /// and reading it.
        /// </summary>
        private IEnumerable<float> RoadsTest()
        {
            BattleSettings.RoadsForced = true;
            Pin("map_signpost_fix", TurnOn("map_signpost_fix"));   // R-8: the read of a signpost is a fix on the traveller map (checked after the hub read below)
            RoadNetwork net = RoadNetwork.Current;
            Check(net != null && net.Segments.Count > 0, $"road network of {LivingWorld.Scene}: {net?.Segments.Count ?? 0} segments, {net?.Nodes.Count ?? 0} nodes, raster {net?.HasRaster}");
            if (net == null) { BattleSettings.RoadsForced = false; yield break; }

            // 1. The tier raster agrees with the graph (a segment point reads its own tier or a better one crossing it).
            var rng = new Random(7);
            int agree = 0, samples = 0;
            for (int i = 0; i < 400; i++)
            {
                RoadNetwork.Segment s = net.Segments[rng.Next(net.Segments.Count)];
                Vec2 p = s.Points[rng.Next(s.Points.Length)];
                int t = net.TierAt(p);
                samples++;
                if (t > 0 && t <= s.Tier) agree++;
            }
            Check(agree >= samples * 0.95f, $"tier raster on the graph's points: {agree} of {samples} read a road of their tier or better");

            // 2. Speed: a land party on a road gets the bonus, the same party's number without roads does not.
            var land = MobileParty.All.Where(m => m.IsActive && !m.IsMainParty && !m.IsCurrentlyAtSea && m.CurrentSettlement == null && m.MemberRoster.TotalManCount > 0).ToList();
            MobileParty onRoad = land.FirstOrDefault(m => net.TierAt(LivingWorld.MapToScene(m.Position.ToVec2())) > 0);
            MobileParty offRoad = land.FirstOrDefault(m => net.TierAt(LivingWorld.MapToScene(m.Position.ToVec2())) == 0);
            if (onRoad != null)
            {
                Vec2 w = LivingWorld.MapToScene(onRoad.Position.ToVec2());
                int tier = net.TierAt(w);
                float with = onRoad.SpeedExplained.ResultNumber;
                BattleSettings.RoadsForced = false;
                bool settingOn = BattleSettings.RoadsSpeed;
                float without = onRoad.SpeedExplained.ResultNumber;
                BattleSettings.RoadsForced = true;
                string lines = onRoad.SpeedExplained.GetLines().Where(l => l.name.Contains("Road")).Select(l => $"{l.name} {l.number:+0.00;-0.00}").FirstOrDefault() ?? "no Road line";
                Check(settingOn || with > without * 1.03f, $"{onRoad.Name} on a T{tier} road: speed {with:F2} with roads, {without:F2} without ({lines})");
            }
            else Record("  (no land party on a road to measure)");
            if (offRoad != null)
            {
                bool roadLine = offRoad.SpeedExplained.GetLines().Any(l => l.name.Contains("Road"));
                Check(!roadLine, $"{offRoad.Name} off road: no Road line in its speed");
            }

            // 3. AI routing: land parties heading for a settlement re-path by the native call, and the road is taken
            //    where it is not much longer; their corners lie on the roads.
            var compute = AccessTools.Method(typeof(MobileParty), "ComputePath", new[] { typeof(CampaignVec2), typeof(MobileParty.NavigationType), typeof(bool) });
            int considered0 = RoadRouting.Considered, routed0 = RoadRouting.Routed, longer0 = RoadRouting.Longer, invalid0 = RoadRouting.Invalid;
            double ms0 = RoadRouting.Ms;
            var movers = land.Where(m => m.TargetSettlement != null && (m.IsCaravan || m.IsVillager || m.IsLordParty) &&
                                          (LivingWorld.MapToScene(m.TargetSettlement.GatePosition.ToVec2()) - LivingWorld.MapToScene(m.Position.ToVec2())).Length > 3000f)
                             .OrderBy(m => m.IsCaravan ? 0 : m.IsVillager ? 1 : 2).Take(60).ToList();
            int calls = 0;
            foreach (MobileParty m in movers)
            {
                if (compute == null) break;
                CampaignVec2 target = m.IsTargetingPort ? m.TargetSettlement.PortPosition : m.TargetSettlement.GatePosition;
                compute.Invoke(m, new object[] { target, MobileParty.NavigationType.Default, true });
                calls++;
            }
            int routed = RoadRouting.Routed - routed0;
            double perCall = calls > 0 ? (RoadRouting.Ms - ms0) / calls : 0;
            Record($"  {calls} parties re-pathed: {RoadRouting.Considered - considered0} near roads, {routed} on roads, {RoadRouting.Longer - longer0} road longer, " +
                   $"{RoadRouting.Invalid - invalid0} invalid; {perCall:F2} ms a call (first calls build the node-pair cache)");
            Check(compute != null && calls > 0 && routed > 0, $"AI paths laid along roads: {routed} of {calls}");
            Check(perCall < 25.0, $"routing cost {perCall:F2} ms a call");
            var routedParties = movers.Where(m => RoadRouting.OnRoadRoute.Contains(m)).ToList();
            int cornersOn = 0, cornersAll = 0;
            foreach (MobileParty m in routedParties)
            {
                NavigationPath path = m.Path;
                for (int i = 0; i < path.Size - 1; i++)
                {
                    cornersAll++;
                    if (net.NearestRoad(LivingWorld.MapToScene(path.PathPoints[i]), 25f, out _, out _, out _)) cornersOn++;
                }
            }
            // With roads_ai_detour (on since 11-16) a road over ground the campaign lets no party walk is followed by native's own way
            // round that stretch: those corners are off the road by design (0.1.2 run 20261116_224041: 925 of 956 on a road). They must be
            // the minority and stay near the road (a way round, not a cross-country path); without the switch every corner is on a road.
            int roundCorners = cornersAll - cornersOn, roundFar = 0;
            foreach (MobileParty m in routedParties)
            {
                NavigationPath path = m.Path;
                for (int i = 0; i < path.Size - 1; i++)
                {
                    Vec2 at = LivingWorld.MapToScene(path.PathPoints[i]);
                    if (!net.NearestRoad(at, 25f, out _, out _, out _) && !net.NearestRoad(at, 600f, out _, out _, out _)) roundFar++;
                }
            }
            if (BattleSettings.RoadsAiDetour)
                Check(routedParties.Count == 0 || (roundCorners * 5 <= cornersAll && roundFar == 0),
                      $"road paths' corners on a road: {cornersOn} of {cornersAll}; the {roundCorners} off it are ways round unwalkable stretches (roads_ai_detour), none over 600 m from a road ({roundFar})");
            else Check(routedParties.Count == 0 || cornersOn == cornersAll, $"road paths' corners on a road: {cornersOn} of {cornersAll}");
            Record("  " + RoadRouting.Report());

            // Share of time on a road over 20 s for the routed ones (ROADS_DESIGN: >= 60 % for caravans and villagers once
            // they are on their way; at the start they may still be walking to the road).
            int onSamples = 0, allSamples = 0;
            for (int k = 0; k < 10; k++)
            {
                yield return 2f;
                foreach (MobileParty m in routedParties.Where(m => m.IsActive && m.CurrentSettlement == null))
                {
                    allSamples++;
                    if (net.NearestRoad(LivingWorld.MapToScene(m.Position.ToVec2()), 40f, out _, out _, out _)) onSamples++;
                }
            }
            Record($"  routed parties within 40 m of a road over 20 s: {onSamples} of {allSamples} samples ({(allSamples > 0 ? onSamples * 100 / allSamples : 0)} %)");

            // 4. A column on a road: the player next to a routed party on a road; its men's column follows the road.
            Agent me = _world.MainAgent;
            MobileParty walker = routedParties.FirstOrDefault(m => m.IsActive && m.CurrentSettlement == null &&
                                                                  net.NearestRoad(LivingWorld.MapToScene(m.Position.ToVec2()), 20f, out _, out _, out _));
            if (walker != null && me != null)
            {
                int columns0 = Party.PartyPresence.RoadColumns;
                Vec2 at = LivingWorld.MapToScene(walker.Position.ToVec2());
                me.TeleportToPosition(Ground(at + new Vec2(40f, 0f)));
                for (int i = 0; i < 20 && Party.PartyPresence.RoadColumns == columns0; i++) yield return 1f;
                Check(Party.PartyPresence.RoadColumns > columns0, $"{walker.Name}'s column on the road: {Party.PartyPresence.RoadColumns - columns0} road column refreshes");
            }
            else Record("  (no routed party on a road to stand by)");

            // 5. The player's mount: free on a road, held to 85 % off road on steep or forest ground.
            me = _world.MainAgent;
            if (me != null && me.HasMount)
            {
                RoadNetwork.Segment seg = net.Segments.Where(s => s.Tier <= 2).OrderBy(s => (s.Points[0] - me.Position.AsVec2).LengthSquared).First();
                Vec2 roadPoint = seg.Points[seg.Points.Length / 2];
                me.TeleportToPosition(Ground(roadPoint));
                yield return 1.5f;
                string onState = RoadMountCap.LastState;
                Check(onState != null && !onState.StartsWith("T0"), $"mounted on a T{seg.Tier} road: {onState}");
                Vec2 rough = Vec2.Invalid;
                for (int r = 60; r < 1500 && !rough.IsValid; r += 40)
                {
                    for (int k = 0; k < 16; k++)
                    {
                        float a = k * MathF.PI / 8f;
                        Vec2 q = roadPoint + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                        if (net.TierAt(q) != 0) continue;
                        if (_world.Scene.GetNormalAt(q).z < MathF.Cos(18f * MathF.PI / 180f)) { rough = q; break; }
                    }
                }
                if (rough.IsValid)
                {
                    int caps0 = RoadMountCap.Caps;
                    me.TeleportToPosition(Ground(rough));
                    yield return 1.5f;
                    Check(RoadMountCap.Caps > caps0, $"off road on steep ground: {RoadMountCap.LastState}, caps {RoadMountCap.Caps - caps0}");
                    me.TeleportToPosition(Ground(roadPoint));
                    yield return 1.5f;
                    Check(RoadMountCap.LastState != null && !RoadMountCap.LastState.StartsWith("T0"), $"back on the road: {RoadMountCap.LastState}");
                }
                else Record("  (no steep ground off road within 1.5 km)");
            }
            else Record("  the player is not mounted -- no mount cap test");

            // 6. Signposts: the nearest junction of 3+ roads; the post comes, carries its focus script, lists the right places.
            me = _world.MainAgent;
            Signposts posts = Signposts.Instance;
            RoadNetwork.Node junction = me == null ? null : net.Nodes.Where(n => n.Kind == "junction" && n.Segments.Count >= 3 && n.Pos.IsValid)
                .OrderBy(n => (n.Pos - me.Position.AsVec2).LengthSquared).FirstOrDefault();
            Check(posts != null && junction != null, $"signposts behaviour {(posts != null ? "present" : "MISSING")}; nearest junction {junction?.Id}");
            if (posts != null && junction != null)
            {
                me.TeleportToPosition(Ground(junction.Pos + new Vec2(-12f, 0f)));
                for (int i = 0; i < 10 && !posts.Live.ContainsKey(junction.Id); i++) yield return 1f;
                bool live = posts.Live.TryGetValue(junction.Id, out Signposts.Post post);
                Check(live && post.Entity != null, $"a signpost at junction {junction.Id} ({junction.Segments.Count} roads): {posts.Live.Count} live, {posts.Spawned} spawned");
                if (live)
                {
                    CweSignpost script = post.Entity?.GetFirstScriptOfType<CweSignpost>();
                    Check(script != null && script.NodeId == junction.Id, $"its focus script attached ({(script != null ? "yes" : "NO")})");
                    List<string> lines = Signposts.Lines(post);
                    foreach (string l in lines) Record("    " + l);
                    bool sane = post.Branches.Count > 0 && post.Branches.All(b => Settlement.Find(b.First) != null && b.FirstKm > 0f && b.FirstKm < 60f &&
                                                                                  (b.Fortification == null || b.FortificationKm >= b.FirstKm));
                    Check(sane, $"{post.Branches.Count} branches, each to a real settlement with its road km");
                    int reads = posts.Reads;
                    bool read = script != null ? InteractionHub.Instance != null && InteractionHub.Instance.TryInteract(script) : posts.Read(junction.Id);
                    Check(read && posts.Reads == reads + 1, $"read through the interaction hub: {posts.LastRead}");
                    if (BattleSettings.MapSignpostFix)   // R-8 (map_signpost_fix): the read is a fix on the traveller map, at the post
                    {
                        var fam = WorldMap.TravelFamiliarityBehavior.Instance;
                        Check(fam != null && fam.D.FixKind == "signpost" && (new Vec2(fam.D.FixX, fam.D.FixY) - post.At).Length < 5f,
                            $"the read is a fix on the map: last fix {fam?.D.FixKind} at ({fam?.D.FixX:F0}, {fam?.D.FixY:F0}), the post at ({post.At.x:F0}, {post.At.y:F0})");
                    }
                    // Looking at it from 2 m: does the native focus ray pick it (the prompt)?
                    Vec2 face = (post.At - me.Position.AsVec2);
                    me.TeleportToPosition(Ground(post.At - face.Normalized() * 2f));
                    me.LookDirection = new Vec3(face.Normalized().x, face.Normalized().y, 0.2f).NormalizedCopy();
                    yield return 1f;
                    Record($"  focus from 2 m: {InteractionHub.Instance?.Focused?.GetType().Name ?? "nothing"} (prompt needs an in-game look: the camera, not the agent, aims the ray)");
                }
            }

            // 7. Roads and Paths: a village track's bonus reads its keeper's live level.
            RoadNetwork.Segment track = net.Segments.FirstOrDefault(s => s.Tier == 3 && s.Keeper != null && RoadSpeed.RoadsAndPathsLevel(s.Keeper) > 0);
            if (track != null)
            {
                int level = RoadSpeed.RoadsAndPathsLevel(track.Keeper);
                float bonus = RoadSpeed.Bonus(net, track.Points[track.Points.Length / 2], 3);
                float want = 0.06f + 0.02f * Math.Max(0, level - 1);
                Check(Math.Abs(bonus - want) < 0.005f, $"track kept by {track.Keeper} (Roads and Paths {level}): +{bonus * 100f:F0} % (want +{want * 100f:F0} %)");
            }
            else Record("  (no village track with a keeper's Roads and Paths)");

            BattleSettings.RoadsForced = false;
            Check(WorldRunning(), "world running");
        }
    }
}
