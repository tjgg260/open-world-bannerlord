using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Roads;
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
        /// <summary>A lord's party near the player brought up to size, of riders, foot and archers of its culture (the march tests' subject).</summary>
        private MobileParty BringHost(int riders, int foot, int archers)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty host = MobileParty.All
                .Where(p => p.IsActive && p.IsLordParty && p.LeaderHero != null && p != MobileParty.MainParty && p.Army == null && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.SiegeEvent == null)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (host == null) return null;
            CultureObject culture = host.LeaderHero.Culture;
            CharacterObject Pick(Func<CharacterObject, bool> what) =>
                CharacterObject.All.Where(c => !c.IsHero && c.Tier >= 2 && c.Tier <= 4 && what(c)).OrderBy(c => c.Culture == culture ? 0 : 1).ThenBy(c => c.Tier).FirstOrDefault();
            CharacterObject rider = Pick(c => c.IsMounted && !c.IsRanged), man = Pick(c => !c.IsMounted && !c.IsRanged), bow = Pick(c => !c.IsMounted && c.IsRanged);
            if (rider != null) host.MemberRoster.AddToCounts(rider, riders);
            if (man != null) host.MemberRoster.AddToCounts(man, foot);
            if (bow != null) host.MemberRoster.AddToCounts(bow, archers);
            host.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            return host;
        }

        // ---------------------------------------------------------------- play:marchcolumn

        /// <summary>
        /// play:marchcolumn (PartyPresence.Column; not in "all", sets party_column for its run; written 2026-11-01, not yet run). A host of 90 on a
        /// road with a far town to go to (roads_ai_slack raised, party_road_snap on, for the run), the player beside it. With the switch off: the frame
        /// cost and agents. On: vanguard, command, foot, archers, train, rearguard in that order going back from the head; scouts ahead and on
        /// the flanks, and they are the party's own men; the column on the road; men in their places at a walk. Then a bandit band: no road route, no ranks.
        /// </summary>
        private IEnumerable<float> MarchColumnTest()
        {
            bool? pacing = RealTimePacing.Override;
            string column = BattleSettings.Raw("party_column"), snap = BattleSettings.Raw("party_road_snap"), slack = BattleSettings.Raw("roads_ai_slack");
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            MobileParty host = null;
            try
            {
                BattleSettings.Override("party_column", "0");
                BattleSettings.Override("party_road_snap", "0");
                BattleSettings.Override("roads_ai_slack", "3");
                yield return 1f;
                PartyPresence pp = PartyPresence.Instance;
                RoadNetwork net = RoadNetwork.Current;
                if (pp == null || net == null) { Fail($"presence {pp != null}, roads {net != null}"); yield break; }
                host = BringHost(24, 46, 20);
                if (host == null) { Fail("no lord's party free to march"); yield break; }
                host.Ai.SetDoNotMakeNewDecisions(true);
                // On a road near the start, heading for a far town along it.
                Vec2 home = _world.MainAgent.Position.AsVec2;
                if (!net.NearestRoad(home, 3000f, out RoadNetwork.Segment seg, out int pt, out float off)) { Fail("no road within 3 km"); yield break; }
                Vec2 onRoad = seg.Points[pt];
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(onRoad), true);
                Settlement far = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(host.MapFaction))
                    .OrderByDescending(s => Math.Min(15000f, (LivingWorld.MapToScene(s.Position.ToVec2()) - onRoad).Length)).First();
                host.SetMoveGoToSettlement(far, MobileParty.NavigationType.Default, false);
                for (int i = 0; i < 16 && !RoadRouting.OnRoadRoute.Contains(host); i++)
                {
                    yield return 0.5f;
                    if (i % 4 == 3) host.RecalculateLongTermPath();
                }
                _world.MainAgent.TeleportToPosition(Ground(onRoad + (host.Bearing.LengthSquared > 0.01f ? host.Bearing.Normalized().RightVec() : new Vec2(1f, 0f)) * 50f));
                Record($"  {host.Name}: {host.MemberRoster.TotalHealthyCount} healthy, to {far.Name}, {off:F0} m road from the start, {(RoadRouting.OnRoadRoute.Contains(host) ? "on a road route" : "NO road route: the column follows its own track")}");
                for (int i = 0; i < 80 && pp.ShownOf(host) < Math.Min(60, host.MemberRoster.TotalHealthyCount - 2); i++) yield return 0.5f;
                int agentsOff = _world.AllAgents.Count, shownOff = pp.ShownOf(host);
                foreach (float w in MeasureFrames(12f)) yield return w;
                Record($"  party_column=0: {shownOff} men shown, {_world.AllAgents.Count} agents in the world; {_frameStats}");
                float frameOff = _frameAvg;

                BattleSettings.Override("party_column", TurnOn("party_column"));   // (marchcolumn_off holds it off)
                BattleSettings.Override("party_road_snap", "1");
                int layouts0 = PartyPresence.ColumnLayouts;
                foreach (float w in MeasureFrames(30f)) yield return w;   // (the men sort themselves out)
                Record($"  party_column=1, the men finding their places: {_frameStats}");
                foreach (float w in MeasureFrames(15f)) yield return w;
                float frameOn = _frameAvg;
                Record($"  party_column=1, on the march: {_frameStats} (off {frameOff:F1} ms avg); {PartyPresence.ColumnLayouts - layouts0} lay-outs");

                if (!pp.ColumnShape(host, out Vec2 head, out Vec2 heading, out float length, out float trainAt, out float trainM, out bool road)) { Fail("no column for the host"); yield break; }
                var men = pp.ColumnReport(host);
                string Mean(PartyPresence.MarchRole r, out float mean)
                {
                    var part = men.Where(m => m.Role == r && m.Agent.IsActive()).ToList();
                    Vec2 h = head;
                    mean = part.Count > 0 ? part.Average(m => (m.Agent.Position.AsVec2 - h).Length) : -1f;
                    return part.Count > 0 ? $"{r} {part.Count} men {mean:F0} m back" : $"{r} none";
                }
                string text = string.Join(", ", new[] { Mean(PartyPresence.MarchRole.Van, out float van), Mean(PartyPresence.MarchRole.Command, out float com), Mean(PartyPresence.MarchRole.Foot, out float foot),
                    Mean(PartyPresence.MarchRole.Ranged, out float ranged), Mean(PartyPresence.MarchRole.Rear, out float rear) });
                Record($"  the order, a {length:F0} m column {(road ? "on the road" : "off road")}: {text}");
                Check(van >= 0f && foot >= 0f && rear >= 0f && van < foot && foot < rear, "vanguard, foot and rearguard stand in that order going back");
                Check(com < 0f || com < foot, "the lord and his banners ahead of the foot");
                Check(ranged < 0f || (ranged > foot - 5f && ranged < rear), "the archers behind the foot, ahead of the rearguard");

                var inPlace = men.Where(m => m.Role != PartyPresence.MarchRole.Scout).ToList();
                int close = inPlace.Count(m => m.Off <= 12f);
                Check(inPlace.Count > 0 && close * 10 >= inPlace.Count * 7, $"men in their places, within 12 m: {close} of {inPlace.Count}");
                int running = inPlace.Count(m => MenSpeed(m.Agent) > 3.5f);
                Check(running * 4 <= inPlace.Count, $"on the march at a walk: {running} of {inPlace.Count} going over 3.5 m/s; party {host.Speed:F2} campaign speed");
                if (RoadRouting.OnRoadRoute.Contains(host) && road)
                {
                    int onIt = inPlace.Count(m => OffRoad(net, m.Agent.Position.AsVec2) <= 8f);
                    Check(onIt * 10 >= inPlace.Count * 7, $"on the road, within 8 m: {onIt} of {inPlace.Count}");
                }

                var scouts = men.Where(m => m.Role == PartyPresence.MarchRole.Scout).ToList();
                Record("  scouts: " + string.Join("; ", scouts.Select(s =>
                {
                    Vec2 d = s.Agent.Position.AsVec2 - head;
                    return $"lane {s.Lane} {Vec2.DotProduct(d, heading):F0} m ahead, {Vec2.DotProduct(d, heading.RightVec()):F0} m right, {s.Off:F0} m off his place";
                })));
                Check(scouts.Count >= 2, $"the host sends out scouts ({scouts.Count})");
                Check(scouts.All(s => s.Agent.HasMount), "they ride");
                int ahead = scouts.Count(s => Vec2.DotProduct(s.Agent.Position.AsVec2 - head, heading) > 30f);
                Check(ahead * 10 >= scouts.Count * 7, $"ahead of the head: {ahead} of {scouts.Count}");
                Check(scouts.Any(s => Math.Abs(Vec2.DotProduct(s.Agent.Position.AsVec2 - head, heading.RightVec())) > 30f), "someone on a flank");

                List<Agent> train = PartyPacks.Instance?.AnimalsOf(host) ?? new List<Agent>();
                float trainMean = train.Count > 0 ? train.Average(a => (a.Position.AsVec2 - head).Length) : -1f;
                Record($"  the train: {train.Count} beasts of {PartyPacks.TrainFor(host)} wanted, {trainMean:F0} m back; its stretch {trainAt:F0}-{trainAt + trainM:F0} m");
                Check(train.Count > 0, "the host has a train");
                Check(train.Count == 0 || (trainMean > foot && (rear < 0f || trainMean < rear + 8f)), "the train walks behind the main body, ahead of the rearguard");
                Check(_world.AllAgents.Count <= agentsOff + PartyPacks.Cap, $"no new men: {_world.AllAgents.Count} agents against {agentsOff} (the train at most {PartyPacks.Cap} more)");
                Check(frameOn <= frameOff + 3f, $"the frame cost is within 3 ms: {frameOn:F1} against {frameOff:F1} ms");

                // A bandit band keeps off the road and in no order.
                foreach (float w in BandSteps(net, pp)) yield return w;
                Check(WorldRunning(), "world running");
            }
            finally
            {
                RealTimePacing.Override = pacing;
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("party_column", column);
                BattleSettings.Override("party_road_snap", snap);
                BattleSettings.Override("roads_ai_slack", slack);
                if (host != null && host.IsActive) host.Ai.SetDoNotMakeNewDecisions(false);
            }
        }

        private IEnumerable<float> BandSteps(RoadNetwork net, PartyPresence pp)
        {
            Agent me = _world.MainAgent;
            MobileParty band = BringBandits(14);
            if (band == null) { Fail("no bandits"); yield break; }
            Vec2 at = me.Position.AsVec2 + new Vec2(70f, 0f);
            band.Position = new CampaignVec2(LivingWorld.SceneToMap(at), true);
            Settlement far = Settlement.All.Where(s => s.IsTown).OrderByDescending(s => Math.Min(8000f, (LivingWorld.MapToScene(s.Position.ToVec2()) - at).Length)).First();
            band.SetMoveGoToPoint(far.GatePosition, MobileParty.NavigationType.Default);
            for (int i = 0; i < 8; i++)
            {
                yield return 0.5f;
                band.RecalculateLongTermPath();
            }
            for (int i = 0; i < 40 && pp.ShownOf(band) < 8; i++) yield return 0.5f;
            Check(!RoadRouting.OnRoadRoute.Contains(band), $"{band.Name} has no road route with the switch on");
            yield return 10f;
            List<Agent> men = pp.MenOf(band).ToList();
            float spread = men.Count > 1 ? men.Average(a => NearestOf(a, men)) : 0f;
            Record($"  {band.Name}: {men.Count} men, nearest neighbour {spread:F1} m on average");
            Check(men.Count > 0, "the band is shown");
        }

        // ---------------------------------------------------------------- play:marchcamp

        /// <summary>
        /// play:marchcamp (R-111 step 1, camp_march_day; not in "all"; marchcamp_off holds the switch off: must fail). A lord's host
        /// on a journey near the player, the hour forced by the sun's own times today: two hours before dark it marches; half an hour
        /// before dark it is in camp (the old rule waited for dark or the evening phase); on a rest day it stays in camp at noon;
        /// an hour after sunrise on an ordinary day it is let go. Each decision is AiCampsBehavior's own hour, run at once.
        /// </summary>
        private IEnumerable<float> MarchCampTest()
        {
            bool? pacing = RealTimePacing.Override;
            float hour = CampaignTicker.ForcedHour;
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            MobileParty host = null;
            try
            {
                Pin("camp_ai", "1");
                Pin("party_camp", "1");
                Pin("camp_march_day", TurnOn("camp_march_day"));
                CampaignTicker.ForcedHour = 11f;
                yield return 3f;
                GoHome();
                yield return 2f;
                Agent me = _world.MainAgent;
                host = BringHost(10, 30, 10);
                if (host == null) { Fail("no lord's party free to march"); yield break; }
                Vec2 place = me.Position.AsVec2 + new Vec2(110f, 60f);
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(place), true);
                host.Ai.SetDoNotMakeNewDecisions(false);
                void Send() => host.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(LivingWorld.MapToScene(host.Position.ToVec2()) + new Vec2(1500f, 0f)), true), MobileParty.NavigationType.Default);
                float day = MarchDay.DayHours(World.WorldClock.Latitude, Weather.Darkness.Sky.Declination);
                float sunset = 12f + day / 2f, sunrise = 12f - day / 2f;
                Record($"  {host.Name} ({host.MemberRoster.TotalHealthyCount} men); today the sun is up {sunrise:F2}-{sunset:F2} h (sky hour {Weather.Darkness.Sky.Hour:F2})");
                IEnumerable<float> At(float h)
                {
                    CampaignTicker.ForcedHour = h;
                    yield return 2f;
                    Send();
                    AiCampsBehavior.RunNow();
                    yield return 1f;
                }
                foreach (float w in At(sunset - 2f)) yield return w;
                Check(!AiCampsBehavior.IsHeld(host), $"two hours before dark ({sunset - 2f:F2} h) it marches");
                foreach (float w in At(sunset - 0.5f)) yield return w;
                bool pitched = AiCampsBehavior.IsHeld(host);
                Check(pitched, $"half an hour before dark ({sunset - 0.5f:F2} h, dark {Weather.Darkness.IsDark}) it is in camp ({AiCampsBehavior.LastEvent})");
                if (!pitched) yield break;
                MarchCampaign.States[host] = new MarchCampaign.State { Resting = true };
                foreach (float w in At(12f)) yield return w;
                Check(AiCampsBehavior.IsHeld(host), "on a rest day it stays in camp at noon");
                MarchCampaign.States.Remove(host);
                foreach (float w in At(sunrise + 1f)) yield return w;
                Check(!AiCampsBehavior.IsHeld(host), $"an hour after sunrise ({sunrise + 1f:F2} h), an ordinary day, it is let go");
                Check(WorldRunning(), "world running");
            }
            finally
            {
                RealTimePacing.Override = pacing;
                CampaignTicker.ForcedHour = hour;
                PartyPresence.TestIgnoreView = false;
                if (host != null) MarchCampaign.States.Remove(host);
                if (host != null && host.IsActive) host.Ai.SetDoNotMakeNewDecisions(false);
            }
        }

        // ---------------------------------------------------------------- play:aicamp

        /// <summary>
        /// play:aicamp (AiCamps.Sites; not in "all", sets party_camp for its run; written 2026-11-01, not yet run). A host of 70 near the player at 22 h: it
        /// halts, its camp goes up off the road a few props a frame, with its tents, fires and sentries, its men at the fires. Watched, nothing new appears; at dawn it
        /// marches off and, still watched, nothing vanishes; unwatched the camp goes. Frames with the camp up against before.
        /// </summary>
        private IEnumerable<float> AiCampTest()
        {
            bool? pacing = RealTimePacing.Override;
            string camp = BattleSettings.Raw("party_camp");
            float hour = CampaignTicker.ForcedHour;
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            MobileParty host = null;
            try
            {
                BattleSettings.Override("party_camp", "1");
                CampaignTicker.ForcedHour = 11f;
                yield return 3f;
                PartyPresence pp = PartyPresence.Instance;
                AiCamps camps = AiCamps.Instance;
                if (pp == null || camps == null || !BattleSettings.CampAi) { Fail($"presence {pp != null}, camps {camps != null}, camp_ai {BattleSettings.CampAi}"); yield break; }
                GoHome();
                yield return 2f;
                Agent me = _world.MainAgent;
                host = BringHost(14, 36, 20);
                if (host == null) { Fail("no lord's party free to march"); yield break; }
                Vec2 place = me.Position.AsVec2 + new Vec2(110f, 60f);
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(place), true);
                host.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(place + new Vec2(1500f, 0f)), true), MobileParty.NavigationType.Default);
                host.Ai.SetDoNotMakeNewDecisions(false);
                for (int i = 0; i < 60 && pp.ShownOf(host) < 40; i++) yield return 0.5f;
                Record($"  {host.Name}: {host.MemberRoster.TotalHealthyCount} healthy, {pp.ShownOf(host)} shown, by day: held {AiCampsBehavior.IsHeld(host)}");
                Check(!AiCampsBehavior.IsHeld(host), "marching by day, no halt");
                foreach (float w in MeasureFrames(10f)) yield return w;
                float frameBefore = _frameAvg;
                Record($"  before the camp: {_frameStats}");

                // Night.
                CampaignTicker.ForcedHour = 22f;
                for (int i = 0; i < 30 && !Weather.Darkness.IsDark; i++) yield return 0.5f;
                host.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(LivingWorld.MapToScene(host.Position.ToVec2()) + new Vec2(1500f, 0f)), true), MobileParty.NavigationType.Default);
                AiCampsBehavior.RunNow();
                Check(Weather.Darkness.IsDark && AiCampsBehavior.IsHeld(host), $"at 22 h it halts (dark {Weather.Darkness.IsDark}; {AiCampsBehavior.LastEvent})");
                if (!AiCampsBehavior.IsHeld(host)) yield break;
                AiCamps.Site site = null;
                for (int i = 0; i < 40 && site == null; i++)
                {
                    yield return 0.5f;
                    site = camps.SiteOf(host);
                }
                if (site == null) { Fail("no camp pitched in 20 s"); yield break; }
                for (int i = 0; i < 40 && site.ToPlace.Count > 0; i++) yield return 0.5f;
                Record($"  the camp: {site.Tents} tents, {site.Refused} spots refused, {site.Fires.Count} fires, {site.Bedrolls} bedrolls, {site.Placed.Count} props up, chosen in {site.ChosenMs:F1} ms");
                Check(site.Placed.Count > 0 && site.ToPlace.Count == 0, "its props are up");
                Check(site.Tents >= 3 || PlayerCamp.TentsOf(host.LeaderHero?.Culture?.StringId).Length == 0, $"at least 3 tents ({site.Tents})");
                Check(site.Fires.Count >= 1, "fires");
                RoadNetwork net = RoadNetwork.Current;
                Check(net == null || !net.NearestRoad(site.Centre, 4f, out _, out _, out _), $"not on the road ({(net != null ? OffRoad(net, site.Centre) : 999f):F0} m off it)");
                yield return 25f;
                var men = pp.MenWithPlaces(host);
                int sentries = men.Count(m => m.Index < AiCamps.Site.SentriesOf(m.Count));
                int onWatch = men.Count(m => m.Index < AiCamps.Site.SentriesOf(m.Count) && (m.Agent.Position.AsVec2 - site.Slot(m.Index, m.Count)).Length < 12f);
                int atFires = men.Count(m => m.Index >= AiCamps.Site.SentriesOf(m.Count) && site.Fires.Any(f => (m.Agent.Position.AsVec2 - f).Length < 10f));
                Record($"  the men: {men.Count} shown, {site.Posed.Count} settled; {onWatch} of {sentries} sentries on the ring ({site.Reach:F0} m out), {atFires} at the fires");
                Check(sentries >= 2 && onWatch * 2 >= sentries, "sentries on the ring");
                Check(atFires * 2 >= men.Count - sentries, "at least half the rest at the fires");
                Check(pp.ShownOf(host) <= host.MemberRoster.TotalHealthyCount, "no men added");
                foreach (float w in MeasureFrames(15f)) yield return w;
                Record($"  the camp up: {_frameStats} (before {frameBefore:F1} ms avg); {_world.AllAgents.Count} agents, {camps.Props} props in all");
                Check(_frameAvg <= frameBefore + 3f, $"the frame cost is within 3 ms: {_frameAvg:F1} against {frameBefore:F1} ms");

                // Dawn, with all of it counted as seen.
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = true;
                int props = site.Placed.Count, struck0 = AiCamps.SitesStruck;
                CampaignTicker.ForcedHour = 8f;
                for (int i = 0; i < 40 && Weather.Darkness.IsDark; i++) yield return 0.5f;
                AiCampsBehavior.RunNow();
                Check(!AiCampsBehavior.IsHeld(host), "at dawn it is let go");
                host.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(LivingWorld.MapToScene(host.Position.ToVec2()) + new Vec2(1500f, 0f)), true), MobileParty.NavigationType.Default);
                yield return 10f;
                Check(site.Striking && site.Placed.Count == props, $"watched, nothing vanishes: {site.Placed.Count} of {props} props after 10 s");
                Check(camps.SiteOf(host) == null, "its men have left their camp places");
                PartyPresence.TestAllInView = false;
                PartyPresence.TestIgnoreView = true;
                for (int i = 0; i < 40 && site.Placed.Count > 0; i++) yield return 0.5f;
                Check(site.Placed.Count == 0 && AiCamps.SitesStruck > struck0, $"unwatched, it is struck ({site.Placed.Count} left)");
                Check(WorldRunning(), "world running");
            }
            finally
            {
                RealTimePacing.Override = pacing;
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = false;
                CampaignTicker.ForcedHour = hour;
                BattleSettings.Override("party_camp", camp);
            }
        }
    }
}
