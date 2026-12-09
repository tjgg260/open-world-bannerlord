using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Roads;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:marchgait

        /// <summary>
        /// play:marchgait (R-89; PartyPresence.Gait and MarchPaces; not in "all"; turns march_gait_world, then march_paces, on for its
        /// run; marchgait_off holds both off: must fail). One load, a foot host of about 1,250 men by day, sent to a far town as any host
        /// goes, the player beside it:
        /// <list type="number">
        /// <item>off: what its men do today (their speed while moving, the share standing), and the frames;</item>
        /// <item>march_gait_world on, four minutes: its walking men's mean speed (the bar: 1.25-1.35 m/s on the flat), its halts
        /// (45 s or more each), its head's gap to its campaign position every second (50 m at most), the head's ground against the
        /// campaign's, the frames against (1);</item>
        /// <item>march_paces on: the host is told to come for the player (the order is the test's; native's engage decision is not
        /// what is proven here), who walks away past the pursuit radius. Its pace must go walk, quick march, all-out, then
        /// exhausted, by itself, each at its speed, the run lasting 1.5 game hours.</item>
        /// </list>
        /// </summary>
        private IEnumerable<float> MarchGaitTest()
        {
            bool? pacing = RealTimePacing.Override;
            float hour = CampaignTicker.ForcedHour;
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            MobileParty host = null, chaser = null;
            Agent me = _world.MainAgent;
            try
            {
                Pin("march_gait_world", "0");
                Pin("march_paces", "0");
                Pin("party_camp", "0");
                Pin("party_pursuit", "0");
                CampaignTicker.ForcedHour = 11f;   // (by day: native's night takes a quarter of every speed)
                yield return 2f;
                PartyPresence pp = PartyPresence.Instance;
                if (pp == null || !PartyPresence.Enabled) { Fail("party presence MISSING (party_presence=0?)"); yield break; }
                host = BringHost(0, 900, 300);
                if (host == null) { Fail("no lord's party free to march"); yield break; }
                host.Ai.SetDoNotMakeNewDecisions(true);
                Vec2 home = me.Position.AsVec2;
                // To the next town along (the user's road question: "between Sargot and the next town"): the second nearest, the
                // nearest being the one the run starts at. Switches as shipped: nothing here makes it take the road.
                Settlement far = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(host.MapFaction))
                    .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - home).Length).Skip(1).First();
                // On the road nearest the start (as play:marchcolumn), in open country: not inside the town's walls.
                Vec2 start = home + new Vec2(60f, 0f);
                RoadNetwork net = RoadNetwork.Current;
                if (net != null && net.NearestRoad(home, 3000f, out RoadNetwork.Segment seg, out int pt, out _)) start = seg.Points[pt];
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(start), true);
                int routed0 = RoadRouting.Routed, longer0 = RoadRouting.Longer, invalid0 = RoadRouting.Invalid, waiting0 = RoadRouting.Waiting, none0 = RoadRouting.NoRoute, considered0 = RoadRouting.Considered;
                host.SetMoveGoToSettlement(far, MobileParty.NavigationType.Default, false);
                // (A road leg not worked out yet is asked for and built on the main thread: the party is asked to path again while it waits.)
                for (int i = 0; i < 40 && !RoadRouting.OnRoadRoute.Contains(host); i++)
                {
                    yield return 0.5f;
                    if (i % 4 == 0) host.RecalculateLongTermPath();
                }
                bool roadRoute = RoadRouting.OnRoadRoute.Contains(host);
                float straight = (LivingWorld.MapToScene(far.GatePosition.ToVec2()) - start).Length;
                Record($"  roads, as shipped (roads_ai={(BattleSettings.RoadsAi ? 1 : 0)}, slack {BattleSettings.RoadsAiSlack}): {host.Name} to {far.Name} ({straight:F0} m as the crow flies) {(roadRoute ? "takes a road route" : "takes NO road route (native's path)")}; " +
                       $"road routing meanwhile (every party's): {RoadRouting.Considered - considered0} considered, {RoadRouting.Routed - routed0} on roads, {RoadRouting.Longer - longer0} road longer than native x slack, {RoadRouting.Invalid - invalid0} invalid legs, " +
                       $"{RoadRouting.Waiting - waiting0} waiting for a leg, {RoadRouting.NoRoute - none0} no road between; the run so far: {RoadRouting.Report()}");
                // The road choice across the map, as shipped and with the realistic choice; then the host again with that on.
                foreach (float w in RoadChoiceSteps()) yield return w;
                bool roadRouteShipped = roadRoute;
                for (int i = 0; i < 40 && (i < 4 || !RoadRouting.OnRoadRoute.Contains(host)); i++)
                {
                    yield return 0.5f;
                    if (i % 4 == 0) host.RecalculateLongTermPath();
                }
                roadRoute = RoadRouting.OnRoadRoute.Contains(host);
                Record($"  roads, march_route_going and roads_ai_detour on: {host.Name} to {far.Name} {(roadRoute ? "takes a road route" : "takes NO road route")} (as shipped: {(roadRouteShipped ? "a road route" : "none")}); legs with a way round so far {RoadRouting.Detoured}");
                // Why, for this trip (run 20261115_235627: 101 of 160 trips took the road, this host did not, and the log could not say why).
                RoadRouting.TestChoice(LivingWorld.MapToScene(host.Position.ToVec2()), LivingWorld.MapToScene(far.GatePosition.ToVec2()), false,
                    out bool hasRoad, out bool legOk, out bool takeShipped, out bool takeRealistic, out string reason);
                Record($"    this trip's choice: a road between {hasRoad}, the leg walkable {legOk}, taken as shipped {takeShipped}, taken with the realistic choice {takeRealistic}: {reason}; " +
                       $"its native path {host.Path?.Size ?? 0} corners, its behaviour {host.DefaultBehavior}, target {host.TargetSettlement?.Name}");
                int healthy = host.MemberRoster.TotalHealthyCount;
                for (int i = 0; i < 600 && pp.ShownOf(host) < Math.Min(400, healthy - 10); i++)
                {
                    if (i % 40 == 39) Beside(me, host, 60f);
                    yield return 0.5f;
                }
                float Clock() => host.IsMoving ? RealTimePacing.MetersPerSecond(host.Speed, CampaignTicker.TimeScale) : 0f;
                Record($"  {host.Name}: {healthy} healthy men ({pp.ShownOf(host)} shown), to {far.Name}; the campaign moves it at {Clock():F2} m/s (speed {host.Speed:F2})");
                Check(pp.ShownOf(host) >= Math.Min(300, healthy / 2), $"the host is shown ({pp.ShownOf(host)} men)");
                Check(Clock() > 0.3f && Clock() < MarchRules.SpellsBelow(MarchRules.FootGait), $"a big slow host: the campaign's {Clock():F2} m/s is under the {MarchRules.SpellsBelow(MarchRules.FootGait):F2} m/s below which a column halts");

                // (1) Off: today's walk.
                Beside(me, host, 60f);
                yield return 15f;
                var offSpeeds = new List<float>();
                int offStanding = 0, offSeen = 0;
                for (int s = 0; s < 30; s++)
                {
                    foreach (Agent a in pp.MenOf(host))
                    {
                        float v = MenSpeed(a);
                        offSeen++;
                        if (v > 0.3f) offSpeeds.Add(v);
                        else offStanding++;
                    }
                    yield return 1f;
                }
                float offMean = offSpeeds.Count > 0 ? offSpeeds.Average() : 0f;
                Record($"  march_gait_world=0: men on the move go {offMean:F2} m/s on average; {100f * offStanding / Math.Max(1, offSeen):F0} % of the men stand at any moment (stop and go, each man for himself)");
                foreach (float w in MeasureFrames(15f)) yield return w;
                float frameOff = _frameAvg;
                Record($"  march_gait_world=0: {_frameStats}");

                // (2) On.
                BattleSettings.Override("march_gait_world", TurnOn("march_gait_world"));
                int halts0 = PartyPresence.GaitHalts;
                Beside(me, host, 60f);
                yield return 20f;   // (the men find the new places)
                var walkSpeeds = new List<float>();
                var haltLengths = new List<float>();
                float worstGap = 0f, headGround = 0f, campaignGround = 0f, haltFor = 0f, standingInHalt = 0f;
                int haltSamples = 0, seconds = 0, noGait = 0;
                Vec2 hostAt = host.Position.ToVec2();
                int onRoad = 0, roadSamples = 0, menOnRoad = 0, menSeen = 0;
                float worstOff = 0f;
                for (; seconds < 240; seconds++)
                {
                    yield return 1f;
                    if (seconds % 30 == 29) Beside(me, host, 60f);
                    Vec2 now = host.Position.ToVec2();
                    if (net != null)
                    {
                        // Does it keep to the road: its campaign position, and every tenth second its men.
                        float off = OffRoad(net, LivingWorld.MapToScene(now));
                        roadSamples++;
                        if (off <= 15f) onRoad++;
                        worstOff = Math.Max(worstOff, Math.Min(off, 999f));
                        if (seconds % 10 == 5)
                            foreach (Agent a in pp.MenOf(host))
                            {
                                menSeen++;
                                if (OffRoad(net, a.Position.AsVec2) <= 10f) menOnRoad++;
                            }
                    }
                    if (seconds == 75)
                    {
                        // The picture for the user: the column on the road, from beside its head.
                        Beside(me, host, 45f);
                        Vec2 look = LivingWorld.MapToScene(now) - host.Bearing * 40f - me.Position.AsVec2;
                        if (look.LengthSquared > 1f) LookAlong(me, look.Normalized());
                        yield return 1.5f;
                        SaveLoadShot("marchgait_road_" + far.StringId);
                        Record($"    shot marchgait_road_{far.StringId}.png (screens folder of the world data): the host on its way to {far.Name}");
                    }
                    campaignGround += (now - hostAt).Length * RealTimePacing.MetersPerMapUnit;
                    hostAt = now;
                    if (!pp.GaitOf(host, out float lead, out bool walking, out float head, out float campaign, out float walk, out _)) { noGait++; continue; }
                    worstGap = Math.Max(worstGap, -lead);
                    headGround += head;
                    List<Agent> men = pp.MenOf(host).ToList();
                    if (walking)
                    {
                        if (haltFor > 0f) haltLengths.Add(haltFor);
                        haltFor = 0f;
                        foreach (Agent a in men)
                        {
                            float v = MenSpeed(a);
                            if (v > 0.3f) walkSpeeds.Add(v);
                        }
                    }
                    else
                    {
                        haltFor += 1f;
                        if (haltFor > 40f && men.Count > 0)
                        {
                            // (Well into a halt: the front of the column has closed up and stands.)
                            Vec2 headAt = LivingWorld.MapToScene(now);
                            var front = men.OrderBy(a => (a.Position.AsVec2 - headAt).LengthSquared).Take(Math.Max(10, men.Count / 5)).ToList();
                            standingInHalt += front.Count(a => MenSpeed(a) < 0.3f) / (float)front.Count;
                            haltSamples++;
                        }
                    }
                    if (seconds % 60 == 59)
                        Record($"    {seconds + 1} s: head {(walking ? "walking" : "halted")} {head:F2} m/s, {-lead:F0} m behind the campaign position (worst {worstGap:F0}); campaign {campaign:F2} m/s, men's walk {walk:F2}; {PartyPresence.GaitHalts - halts0} halts so far");
                }
                float walkMean = walkSpeeds.Count > 0 ? walkSpeeds.Average() : 0f;
                Record($"  march_gait_world=1, {seconds} s: walking men {walkMean:F2} m/s on average ({walkSpeeds.Count} samples; off: {offMean:F2}); {haltLengths.Count} whole halts of {(haltLengths.Count > 0 ? string.Join(", ", haltLengths.Select(h => h.ToString("F0"))) : "-")} s; " +
                       $"head's ground {headGround:F0} m against the campaign's {campaignGround:F0} m; worst gap {worstGap:F1} m (all parties this run: {PartyPresence.GaitWorstGap:F1} m)");
                Record($"  the road: its campaign position within 15 m of a road {onRoad} of {roadSamples} s (worst {worstOff:F0} m off); its men within 10 m of a road {menOnRoad} of {menSeen} samples; road route {(RoadRouting.OnRoadRoute.Contains(host) ? "yes" : "no")}");
                Check(roadRoute, $"sent to the next town, the host takes a road route with the realistic road choice ({far.Name})");
                Check(roadSamples > 0 && onRoad * 10 >= roadSamples * 8, $"it keeps to the road: {onRoad} of {roadSamples} s within 15 m of one");
                Check(menSeen > 0 && menOnRoad * 10 >= menSeen * 7, $"its men walk on the road: {menOnRoad} of {menSeen} within 10 m of one");
                Check(noGait < 10, $"the host has a march ({noGait} of {seconds} s without)");
                Check(walkMean >= 1.15f && walkMean <= 1.4f, $"its walking men go at a real gait: {walkMean:F2} m/s (the bar on the flat 1.25-1.35; a climb is slower)");
                Check(worstGap <= MarchRules.Leash, $"the head is never more than {MarchRules.Leash:F0} m from the campaign position: worst {worstGap:F1} m");
                Check(haltLengths.Count >= 1 && haltLengths.All(h => h >= MarchRules.MinHalt - 2f), $"it halts, and no halt is under {MarchRules.MinHalt:F0} s");
                Check(Math.Abs(headGround - campaignGround) <= Math.Max(MarchRules.Leash + 10f, campaignGround * 0.15f), "over the four minutes the head covers the campaign's ground (sampled once a second)");
                Check(haltSamples > 0 && standingInHalt / haltSamples >= 0.7f, $"in a halt the front of the column stands: {(haltSamples > 0 ? 100f * standingInHalt / haltSamples : 0f):F0} % of its men");
                foreach (float w in MeasureFrames(15f)) yield return w;
                Record($"  march_gait_world=1: {_frameStats} (off {frameOff:F1} ms avg)");
                Check(_frameAvg <= frameOff + 3f, $"the frame cost is within 3 ms: {_frameAvg:F1} against {frameOff:F1} ms");

                // (3) The paces: a lord's party of ordinary size (the big host is over its size limit: native holds it at its
                // slowest, 0.36 m/s, and a pace's burden with it; run 20261114_234110).
                host.SetMoveModeHold();
                Vec2 hostAt2 = host.Position.ToVec2();
                chaser = MobileParty.All
                    .Where(p => p.IsActive && p.IsLordParty && p.LeaderHero != null && p != MobileParty.MainParty && p != host && p.Army == null && p.MapEvent == null && p.CurrentSettlement == null &&
                                !p.IsCurrentlyAtSea && p.SiegeEvent == null && p.MemberRoster.TotalManCount >= 30 && p.MemberRoster.TotalManCount <= p.Party.PartySizeLimit &&
                                MarchPaces.KindOf(p) == MarchRules.Kind.Foot)
                    .OrderBy(p => (p.Position.ToVec2() - hostAt2).LengthSquared).FirstOrDefault();
                if (chaser == null) { Fail("no lord's party of ordinary size with foot for the chase"); yield break; }
                chaser.Ai.SetDoNotMakeNewDecisions(true);
                chaser.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
                chaser.Position = new CampaignVec2(LivingWorld.SceneToMap(start), true);
                chaser.SetMoveGoToSettlement(far, MobileParty.NavigationType.Default, false);
                yield return 4f;
                Record($"  the chaser: {chaser.Name}, {chaser.MemberRoster.TotalManCount} men of {chaser.Party.PartySizeLimit} allowed, {chaser.Party.NumberOfMenWithHorse} with horses");
                foreach (float w in MarchPaceSteps(pp, chaser, me)) yield return w;
                Check(WorldRunning(), "world running");
            }
            finally
            {
                RealTimePacing.Override = pacing;
                CampaignTicker.ForcedHour = hour;
                PartyPresence.TestIgnoreView = false;
                if (me != null && me.IsActive())
                {
                    me.DisableScriptedMovement();
                    me.SetMaximumSpeedLimit(-1f, false);
                    me.Controller = AgentControllerType.Player;
                }
                if (host != null && host.IsActive)
                {
                    host.SetMoveModeHold();
                    host.Ai.SetDoNotMakeNewDecisions(false);
                }
                if (chaser != null && chaser.IsActive)
                {
                    chaser.SetMoveModeHold();
                    chaser.Ai.SetDoNotMakeNewDecisions(false);
                }
            }
        }

        /// <summary>The road choice for trips between settlements 1.5 to 9 km apart all over the map (up to 160 of them), twice: as
        /// shipped in 0.1 (the road within 1.15 x the straight line; a road stretch off walkable campaign ground voids the route),
        /// and with march_route_going and roads_ai_detour (the road within 1.5 x the straight way's time on the going; a way round
        /// such stretches). The straight line stands for native's path, which is never shorter: a floor for the road. Leaves the
        /// two switches on.</summary>
        private IEnumerable<float> RoadChoiceSteps()
        {
            var gates = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage).Select(s => LivingWorld.MapToScene(s.GatePosition.ToVec2())).ToList();
            var all = new List<(Vec2 A, Vec2 B)>();
            for (int i = 0; i < gates.Count; i++)
                for (int j = i + 1; j < gates.Count; j++)
                {
                    float d = (gates[i] - gates[j]).Length;
                    if (d >= 1500f && d <= 9000f) all.Add((gates[i], gates[j]));
                }
            int stride = Math.Max(1, all.Count / 160);
            var trips = all.Where((t, k) => k % stride == 0).Take(160).ToList();
            if (trips.Count == 0) { Fail("no settlement pairs 1.5-9 km apart"); yield break; }
            int[] roads = new int[2], valid = new int[2], taken = new int[2];
            var faults = new List<string>();
            for (int arm = 0; arm < 2; arm++)
            {
                Pin("march_route_going", arm == 0 ? "0" : TurnOn("march_route_going"));
                Pin("roads_ai_detour", arm == 0 ? "0" : TurnOn("roads_ai_detour"));
                yield return 1.5f;   // (the main tick takes the switches up; the legs are worked out anew)
                RoadRouting.TestForgetLegs();
                for (int k = 0; k < trips.Count; k++)
                {
                    RoadRouting.TestChoice(trips[k].A, trips[k].B, false, out bool road, out bool ok, out bool shipped, out bool realistic, out string why);
                    if (road) roads[arm]++;
                    if (ok) valid[arm]++;
                    if (arm == 0 ? shipped : realistic) taken[arm]++;
                    if (road && !ok && faults.Count < 6 && arm == 1) faults.Add(why);
                    if (k % 8 == 7) yield return 0.05f;
                }
            }
            int n = trips.Count;
            Record($"  the road choice, {n} trips between settlements 1.5-9 km apart ({all.Count} such pairs): " +
                   $"as shipped (x{BattleSettings.RoadsAiSlack} the straight line): a road between them {roads[0]}, walkable {valid[0]}, the road taken {taken[0]} ({100f * taken[0] / n:F0} %); " +
                   $"realistic (x{MarchDay.HostRoadSlack} the straight way on the going{(MarchCampaign.RasterLoaded ? "" : ": NO going raster in this world, so its length x " + MarchGoing.BlindGoing)}, ways round): " +
                   $"walkable {valid[1]}, the road taken {taken[1]} ({100f * taken[1] / n:F0} %); legs with a way round {RoadRouting.Detoured}");
            foreach (string f in faults) Record($"    still no road leg: {f}");
            Check(valid[1] >= valid[0], $"the ways round lose no road leg ({valid[1]} walkable against {valid[0]})");
            Check(taken[1] * 2 >= n, $"with the realistic choice the road is taken on half the trips or more: {taken[1]} of {n} (as shipped {taken[0]})");
        }

        /// <summary>The player and the camera look along a direction (MissionScreen.CameraBearing, as FrameBudgetAb: the look
        /// direction alone leaves the camera where it was; run 20261114_234110's picture showed an empty hillside).</summary>
        private static void LookAlong(Agent me, Vec2 dir)
        {
            me.LookDirection = new Vec3(dir.x, dir.y, -0.05f).NormalizedCopy();
            try
            {
                object top = TaleWorlds.ScreenSystem.ScreenManager.TopScreen;
                if (top != null && top.GetType().Name == "MissionScreen")
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(dir.x, dir.y, 0f).RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.08f });
                }
            }
            catch (Exception) { }
        }

        /// <summary>The player beside a party's shown head (the far side of its way), on the ground.</summary>
        private void Beside(Agent me, MobileParty host, float metres)
        {
            Vec2 at = LivingWorld.MapToScene(host.Position.ToVec2());
            if ((me.Position.AsVec2 - at).Length < metres * 2f) return;
            Vec2 side = host.Bearing.LengthSquared > 0.01f ? host.Bearing.Normalized().RightVec() : new Vec2(1f, 0f);
            me.TeleportToPosition(Ground(at + side * metres));
        }

        private IEnumerable<float> MarchPaceSteps(PartyPresence pp, MobileParty host, Agent me)
        {
            BattleSettings.Override("march_paces", TurnOn("march_paces"));
            float metres = RealTimePacing.MetersPerMapUnit;
            float reach = Campaign.Current.Models.EncounterModel.GetEncounterJoiningRadius * PartyPursuit.RangeFactor * metres;
            float Clock() => host.IsMoving ? RealTimePacing.MetersPerSecond(host.Speed, CampaignTicker.TimeScale) : 0f;
            float walkSpeed = Clock();
            // The player past the pursuit radius, on ground the campaign can walk, then walking away.
            Vec2 from = LivingWorld.MapToScene(host.Position.ToVec2());
            Vec2 dir = host.Bearing.LengthSquared > 0.01f ? host.Bearing.Normalized() : new Vec2(1f, 0f);
            Vec2 spot = Vec2.Invalid;
            for (int k = 0; k < 12 && !spot.IsValid; k++)
            {
                float ang = (float)Math.Atan2(dir.y, dir.x) + ((k + 1) / 2) * (k % 2 == 0 ? 1f : -1f) * (float)Math.PI / 8f;
                Vec2 at = from + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * (reach + 110f);
                var map = new CampaignVec2(LivingWorld.SceneToMap(at), true);
                var face = PathFaceRecord.NullFaceRecord;
                _world.Scene.GetNavMeshFaceIndex(ref face, Ground(at), true);
                if (map.IsValid() && map.Face.IsValid() && face.IsValid()) { spot = at; dir = (at - from).Normalized(); }
            }
            if (!spot.IsValid) { Fail($"no walkable ground {reach + 110f:F0} m from the host for the player"); yield break; }
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            me.TeleportToPosition(Ground(spot));
            yield return 2f;
            me.Controller = AgentControllerType.AI;
            me.SetWatchState(Agent.WatchState.Patrolling);
            me.SetMaximumSpeedLimit(1f, false);
            var ahead = new WorldPosition(_world.Scene, Ground(spot + dir * 400f));
            me.SetScriptedPosition(ref ahead, false);
            int factors0 = MarchPaces.SpeedFactors, changes0 = MarchPaces.Changes;
            host.SetMoveEngageParty(MobileParty.MainParty, MobileParty.NavigationType.Default);
            Record($"  march_paces=1: {host.Name} told to come for the player, {(LivingWorld.MapToScene(host.Position.ToVec2()) - me.Position.AsVec2).Length:F0} m off and walking away at 1 m/s (pursuit radius {reach:F0} m); it walks at {walkSpeed:F2} m/s");
            float quickAt = -1f, allOutAt = -1f, spentAt = -1f, quickSpeed = 0f, allOutSpeed = 0f, runMen = 0f;
            int runSamples = 0;
            MarchRules.Pace last = MarchRules.Pace.Walk;
            for (int s = 0; s < 480 && spentAt < 0f; s++)
            {
                yield return 1f;
                MarchRules.Pace pace = MarchPaces.PaceOf(host);
                float d = (LivingWorld.MapToScene(host.Position.ToVec2()) - me.Position.AsVec2).Length;
                if (pace != last)
                {
                    Record($"    {s} s: {MarchPaces.Name(last)} -> {MarchPaces.Name(pace)}, {d:F0} m from the player, {Clock():F2} m/s on the campaign ({host.ShortTermBehavior}/{host.DefaultBehavior}); {MarchPaces.LastChange}");
                    if (pace == MarchRules.Pace.Quick && quickAt < 0f) quickAt = s;
                    if (pace == MarchRules.Pace.AllOut && allOutAt < 0f) allOutAt = s;
                    if (pace == MarchRules.Pace.Walk && allOutAt >= 0f && MarchRules.IsExhausted(MarchPaces.TiredOf(host))) spentAt = s;
                    last = pace;
                }
                if (pace == MarchRules.Pace.Quick && s > quickAt + 3f) quickSpeed = Math.Max(quickSpeed, Clock());
                if (pace == MarchRules.Pace.AllOut && s > allOutAt + 3f)
                {
                    allOutSpeed = Math.Max(allOutSpeed, Clock());
                    List<Agent> men = pp.MenOf(host).ToList();
                    if (men.Count > 20)
                    {
                        runMen += men.Average(a => MenSpeed(a));
                        runSamples++;
                    }
                }
                if (d < 60f && spentAt < 0f) { Record($"    {s} s: the host is {d:F0} m from the player: stopped there"); break; }
            }
            // The exhausted walk from native's speed model, worked out now (run 20261115_235627: 4 s later the chaser was on the
            // player, in an encounter, and its last speed was still the run's). Native's speed is m/s on the walking clock.
            float after = 0f;
            try
            {
                var model = Campaign.Current.Models.PartySpeedCalculatingModel;
                after = RealTimePacing.MetersPerSecond(model.CalculateFinalSpeed(host, model.CalculateBaseSpeed(host)).ResultNumber, CampaignTicker.TimeScale);
            }
            catch (Exception e) { Record($"  (the exhausted speed not worked out: {e.GetType().Name}: {e.Message})"); }
            MarchRules.Tired tired = MarchPaces.TiredOf(host);
            host.SetMoveModeHold();
            Record($"  quick march from {quickAt:F0} s at {quickSpeed:F2} m/s; all-out from {allOutAt:F0} s at {allOutSpeed:F2} m/s{(runSamples > 0 ? $", its shown men {runMen / runSamples:F1} m/s" : ", not in view")}; " +
                   $"exhausted at {spentAt:F0} s, then {after:F2} m/s (walk before {walkSpeed:F2}); {MarchPaces.Changes - changes0} pace changes, {MarchPaces.SpeedFactors - factors0} speed factors applied");
            Check(quickAt >= 0f, "chasing a party that walks away, the host takes up a quick march by itself");
            Check(quickSpeed >= 1.5f && quickSpeed <= 2.3f, $"the quick march moves it at about 2.0 m/s times its burden: {quickSpeed:F2} m/s");
            Check(allOutAt > quickAt && quickAt >= 0f, "within the pursuit radius it goes all-out");
            Check(allOutSpeed >= 3.3f && allOutSpeed <= BattleSettings.PartyPursuitFootSpeed * 1.16f, $"all-out it runs: {allOutSpeed:F2} m/s on the campaign (a host with foot: {BattleSettings.PartyPursuitFootSpeed:F1} m/s times its burden)");
            float ran = spentAt - allOutAt, expected = MarchRules.FootAllOutHours * RealTimePacing.DaySeconds(CampaignTicker.TimeScale) / 24f;
            Check(spentAt > 0f && Math.Abs(ran - expected) <= expected * 0.15f + 3f, $"the run lasts 1.5 game hours, then exhaustion: {ran:F0} s against {expected:F0} s");
            Check(spentAt > 0f && MarchPaces.PaceOf(host) == MarchRules.Pace.Walk && tired.Exhausted > 0f, "exhausted, it walks");
            Check(spentAt > 0f && after <= walkSpeed * 0.8f && after > 0.1f, $"and slowly: {after:F2} m/s against its {walkSpeed:F2} m/s walk (x 0.7)");
            Check(runSamples == 0 || runMen / runSamples > 2.5f, $"its men in view ran with it ({(runSamples > 0 ? runMen / runSamples : 0f):F1} m/s on average)");
        }
    }
}
