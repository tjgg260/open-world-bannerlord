using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Sieges;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:siegealarm (R-146 Phase 1)

        /// <summary>
        /// play:siegealarm (R-146 Phase 1; pins siege_alarm, _hands and _walls on for the word; not in "all"). Unforced:
        /// a hostile lord's host, brought up to 90 men and set down 2.8 km from the nearest town or castle (just out of the
        /// walls' sight), marches on it as an AI host does (SetMoveGoToSettlement); nothing calls the alarm. The player watches
        /// from 120 m outside the gate. Checks: the alarm by itself, naming the host; the bell; the gates shut (doors only, no
        /// face switch); men on the walls, if the siege layer has wall-walk posts; then the host turned away (as a host that
        /// gives up does): the stand-down once two game hours pass, the gates open by day. Shot "alarm_gate" with thingshots.
        /// play:siegealarm_off: the same with siege_alarm held off: no alarm, must fail.
        /// </summary>
        private IEnumerable<float> SiegeAlarmTest() => SiegeAlarmTest(false);

        /// <summary>
        /// play:siegenews (R-146 siege_alarm_news; pins it on with the alarm's switches). As play:siegealarm, but the host starts
        /// 9 km out, beyond the walls' sight: the town must hear of it by word -- refugees from a village or a rider of its
        /// realm (SiegeNews, a Sighting fact) -- or see it from the walls if it outpaces the word. Records which came first, the
        /// fact's travel time and the host's distance then; checks the alarm came by itself within 15 min.
        /// </summary>
        private IEnumerable<float> SiegeNewsTest() => SiegeAlarmTest(true);

        private IEnumerable<float> SiegeAlarmTest(bool far)
        {
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            SiegeAlarm alarm = SiegeAlarm.Instance;
            if (loader == null || alarm == null) { Fail($"  FAIL loader {loader != null}, SiegeAlarm {alarm != null}"); yield break; }
            foreach (string key in new[] { "siege_alarm", "siege_alarm_hands", "siege_alarm_walls" }) Pin(key, TurnOn(key));
            Pin("siege_alarm_news", far ? TurnOn("siege_alarm_news") : "0");
            Settlement town = null;
            foreach (float w in AlarmTown(loader, t => town = t)) yield return w;
            if (town == null) yield break;
            Vec2 centre = loader.Centre(town.StringId);
            List<Vec3> gates = loader.GatePositions(town.StringId);
            Vec2 gate = gates.Count > 0 ? gates.OrderByDescending(g => (g.AsVec2 - centre).LengthSquared).First().AsVec2 : centre + new Vec2(0f, 150f);
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(0f, 1f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 120f));
            yield return 3f;
            // Test setup: the word proves a host raises the alarm, so it starts from a calm town (vc16 20261202_143732: corsairs
            // off Sargot's coast had raised it 69 s before, and the word counted only the strokes and shuts after that).
            // A watch (ships at sea, a small band) is allowed: the host must still raise it to an alarm, with the bell and the gates.
            if (alarm.StateOf(town.StringId) == SiegeAlarmRules.State.Alarm)
            {
                string why0 = alarm.WhyOf(town.StringId);
                int sent = ClearField(town, centre);
                alarm.ForgetForTest(town.StringId, loader);
                Record($"  (test setup: {town.Name} was already in Alarm ({why0}); {sent} hostile parties on land moved 8 km off, the alarm forgotten)");
                yield return 3f;
                if (alarm.StateOf(town.StringId) == SiegeAlarmRules.State.Alarm)
                { Fail($"  FAIL precondition: {town.Name} still {alarm.StateOf(town.StringId)} ({alarm.WhyOf(town.StringId)}) after the field was cleared"); yield break; }
            }

            MobileParty host = HostileHost(town, 90);
            if (host == null) { Fail($"  FAIL no lord's host to set against {town.Name}"); yield break; }
            // Set down on land a party can walk, on the town's own navmesh island (vc16 20261202_164253: 9 km straight out from
            // Sargot's gate the host never moved, 414 s at 9000 m). The outward line first, then turned 30 degrees at a time.
            Vec2 start = LandStart(town, centre, outward, far ? 9000f : 2800f, out float turned);
            if (!start.IsValid) { Fail($"  FAIL precondition: no walkable land on {town.Name}'s island {(far ? 9000 : 2800)} m out"); yield break; }
            int sent0 = SiegeNews.Instance?.Sent ?? 0;
            // The 9 km march at the game's own map pace: at the player's real pace (a "realpace" launch) a host walks it in
            // about two hours, and the word's 15 minutes saw 2 m of it (vc17 20261202_202214). The host still marches as an
            // AI host does; the launch's pace is back at the next word.
            if (far && Pacing.RealTimePacing.Enabled)
            {
                Pacing.RealTimePacing.Override = false;
                Record("  (real pace off for this word: the 9 km march at the game's own map pace)");
            }
            host.Position = new CampaignVec2(LivingWorld.SceneToMap(start), true);
            host.Ai.SetDoNotMakeNewDecisions(true);
            host.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false);
            int bells0 = alarm.Bells, shuts0 = alarm.Shuts, posted0 = alarm.SentriesPosted, walked0 = alarm.SentriesWalked, placed0 = alarm.SentriesPlaced;
            string hostName = host.Name.ToString();
            Record($"  {host.Name} ({host.MapFaction?.Name}, {host.MemberRoster.TotalHealthyCount} men) marches on {town.Name} ({town.MapFaction?.Name}, garrison " +
                   $"{town.Town?.GarrisonParty?.MemberRoster.TotalHealthyCount ?? 0}) from {(start - centre).Length:F0} m ({turned:F0} degrees off the gate's line); " +
                   $"state now {alarm.StateOf(town.StringId)}");

            // Until the host itself has raised the alarm: another party may raise it first (vc16: 40 deserters), and the town
            // names the biggest host it knows of.
            float waited = 0f;
            float startOff = (start - centre).Length;
            while (!(alarm.StateOf(town.StringId) == SiegeAlarmRules.State.Alarm && alarm.WhyOf(town.StringId).Contains(hostName)) && waited < (far ? 900f : 300f))
            {
                waited += 2f;
                yield return 2f;
                float off = (LivingWorld.MapToScene(host.Position.ToVec2()) - centre).Length;
                if (waited % 30f < 2f) Record($"    t+{waited:F0}s: {host.Name} {off:F0} m off, state {alarm.StateOf(town.StringId)}");
                // Not moved: by the ground covered from its start, whichever way its path first leads (not by the distance
                // to the town alone: a path may begin along the coast).
                float covered = (LivingWorld.MapToScene(host.Position.ToVec2()) - start).Length;
                if (waited >= 30f && waited < 32f)
                    Record($"    t+{waited:F0}s: {covered:F0} m covered; speed {host.Speed:F1}, moving {host.IsMoving}, behaviour {host.DefaultBehavior}, target {host.TargetSettlement?.Name}, map event {host.MapEvent != null}, army {host.Army != null}");
                if (waited >= 30f && covered < 15f && startOff - off < 15f)
                { Fail($"  FAIL precondition: {host.Name} has not moved in {waited:F0} s ({off:F0} m off, {covered:F0} m covered; test cannot trigger)"); host.Ai.SetDoNotMakeNewDecisions(false); yield break; }
            }
            float d = (LivingWorld.MapToScene(host.Position.ToVec2()) - centre).Length;
            Check(alarm.StateOf(town.StringId) == SiegeAlarmRules.State.Alarm, $"the alarm by itself after {waited:F0} s, the host {d:F0} m off ({alarm.WhyOf(town.StringId)})");
            Check(alarm.WhyOf(town.StringId).Contains(host.Name.ToString()), "the alarm names the host");
            if (far)
                Record($"  word: {(alarm.WhyOf(town.StringId).Contains("word from") ? "the news came first" : "the walls saw the host first (it outpaced the word)")}; " +
                       $"news sent {(SiegeNews.Instance?.Sent ?? 0) - sent0}, last: {SiegeNews.Instance?.Last}");
            yield return 20f;
            Check(alarm.Bells - bells0 >= 1, $"the bell rang ({alarm.Bells - bells0} strokes)");
            for (float g = 0f; g < SiegeAlarmRules.GateGrace + 10f && gates.Count > 0 && alarm.Shuts == shuts0; g += 2f) yield return 2f;
            if (gates.Count > 0)
                Check(alarm.Shuts > shuts0 && !loader.GatesOpen(town.StringId) && loader.FacesOpen(town.StringId),
                      $"the gates shut, doors only ({alarm.Shuts - shuts0} swings; doors {(loader.GatesOpen(town.StringId) ? "open" : "shut")}, passage faces {(loader.FacesOpen(town.StringId) ? "on" : "OFF")})");
            else Record($"  ({town.Name} has no gates in the world)");
            if (BattleSettings.SiegeAlarmWalls)
            {
                // Men come on out of view and walk up to posts in view (or are put on them once both are unseen): up to 90 s
                // for the first to stand on his post.
                for (int i = 0; i < 90 && alarm.OnPostsOf(town.StringId) == 0; i++) yield return 1f;
                int sent = alarm.SentriesOf(town.StringId), on = alarm.OnPostsOf(town.StringId);
                if (SiegeLayer.LayerDir(_world.SceneName) == null) Record("  (no siege layers for this world: no men on the walls)");
                else
                {
                    Check(sent > 0, $"men sent to the walls ({sent}; {alarm.PostsOf(town.StringId)} posts, {alarm.SentriesPosted - posted0} posted, " +
                                    $"{alarm.SentriesWalked - walked0} walking up from out of view)");
                    Check(on > 0, $"men on their posts ({on} of {sent}; {alarm.SentriesPlaced - placed0} put on a post unseen)");
                }
            }
            Record($"  field hands: WorkLife idles {town.Name}'s and its villages' hands ({(BattleSettings.SiegeAlarmHands ? "siege_alarm_hands on" : "siege_alarm_hands OFF")})");
            foreach (float s in ThingsShots.Take("alarm_gate", gate, Record)) yield return s;

            // The host gives up and goes; the town stands down two game hours after it is out of sight.
            Vec2 away = centre + outward * 15000f;
            host.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(away), true), MobileParty.NavigationType.Default);
            CampaignTime t0 = CampaignTime.Now;
            int opens0 = alarm.Opens, downs0 = alarm.StandDowns;
            waited = 0f;
            while (alarm.StateOf(town.StringId) == SiegeAlarmRules.State.Alarm && waited < 420f) { waited += 3f; yield return 3f; }
            double hours = (CampaignTime.Now - t0).ToHours;
            if (alarm.StateOf(town.StringId) == SiegeAlarmRules.State.Alarm)
                Record($"  stand-down not reached in {waited:F0} s ({hours:F2} game hours; the host {(LivingWorld.MapToScene(host.Position.ToVec2()) - centre).Length:F0} m off): not checked");
            else
            {
                Check(alarm.StandDowns > downs0, $"stood down after {waited:F0} s ({hours:F2} game hours), state {alarm.StateOf(town.StringId)}");
                for (float g = 0f; g < 40f && gates.Count > 0 && alarm.Opens == opens0 && !CalradiaWorldEngine.Gameplay.Routines.CurfewGates.Night; g += 2f) yield return 2f;
                if (gates.Count > 0 && !CalradiaWorldEngine.Gameplay.Routines.CurfewGates.Night) Check(alarm.Opens > opens0 && loader.GatesOpen(town.StringId), "the gates open again by day");
                else Record("  (night: the gates stay shut for the curfew)");
            }
            host.Ai.SetDoNotMakeNewDecisions(false);
        }

        /// <summary>
        /// play:siegealarm_gate (R-146 Phase 1, the relay's 12-01 check; pins the alarm switches on; not in "all"). The shut gate
        /// and a host of the town's own realm that comes home to it (SetMoveGoToSettlement, as a lord going to his town does):
        /// where its men stand at the shut doors. A host hostile to the town raises the alarm first (as in play:siegealarm). Shot
        /// "alarm_bunch" at the gate (thingshots); recorded: how many of the friendly host's men are within 40 m of the gate,
        /// and whether the campaign took the host in while its men stood outside.
        /// </summary>
        private IEnumerable<float> SiegeAlarmGateTest()
        {
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            SiegeAlarm alarm = SiegeAlarm.Instance;
            if (loader == null || alarm == null) { Fail($"  FAIL loader {loader != null}, SiegeAlarm {alarm != null}"); yield break; }
            foreach (string key in new[] { "siege_alarm", "siege_alarm_hands", "siege_alarm_walls" }) Pin(key, TurnOn(key));
            Settlement town = null;
            foreach (float w in AlarmTown(loader, t => town = t)) yield return w;
            if (town == null) yield break;
            Vec2 centre = loader.Centre(town.StringId);
            List<Vec3> gates = loader.GatePositions(town.StringId);
            if (gates.Count == 0) { Fail($"  FAIL {town.Name} has no gates in the world"); yield break; }
            Vec2 gate = gates.OrderByDescending(g => (g.AsVec2 - centre).LengthSquared).First().AsVec2;
            Vec2 outward = (gate - centre).Normalized();
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 60f + outward.RightVec() * 25f));

            MobileParty enemy = HostileHost(town, 90);
            if (enemy == null) { Fail($"  FAIL no hostile host for {town.Name}"); yield break; }
            enemy.Position = new CampaignVec2(LivingWorld.SceneToMap(centre - outward * 2000f), true);   // (the far side: it never reaches the gate)
            enemy.Ai.SetDoNotMakeNewDecisions(true);
            enemy.SetMoveGoToPoint(enemy.Position, MobileParty.NavigationType.Default);   // (stands where it was put)
            float waited = 0f;
            while ((alarm.StateOf(town.StringId) != SiegeAlarmRules.State.Alarm || loader.GatesOpen(town.StringId)) && waited < 120f) { waited += 2f; yield return 2f; }
            Check(!loader.GatesOpen(town.StringId), $"the alarm shut the gates ({alarm.StateOf(town.StringId)}, {waited:F0} s; {alarm.WhyOf(town.StringId)})");

            MobileParty friend = MobileParty.All
                .Where(p => p.IsActive && p.IsLordParty && p.LeaderHero != null && p.MapFaction == town.MapFaction && p.Army == null && p.MapEvent == null && p.SiegeEvent == null && !p.IsCurrentlyAtSea)
                .OrderBy(p => (p.Position.ToVec2() - town.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (friend == null) { Fail($"  FAIL no lord's party of {town.MapFaction?.Name} to come home"); yield break; }
            if (friend.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(friend);
            friend.Position = new CampaignVec2(LivingWorld.SceneToMap(gate + outward * 700f), true);
            friend.Ai.SetDoNotMakeNewDecisions(true);
            friend.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false);
            Record($"  {friend.Name} ({friend.MemberRoster.TotalHealthyCount} men) comes home to {town.Name} from 700 m, the gates shut");
            int most = 0;
            bool entered = false;
            for (float t = 0f; t < 240f; t += 3f)
            {
                yield return 3f;
                int atGate = 0;
                foreach (Agent a in _world.Agents)
                    if (a.IsActive() && a.IsHuman && a != _world.MainAgent && (a.Position.AsVec2 - gate).LengthSquared < 40f * 40f) atGate++;
                most = Math.Max(most, atGate);
                if (friend.CurrentSettlement == town && !entered)
                {
                    entered = true;
                    Record($"    t+{t:F0}s: the campaign took {friend.Name} into {town.Name}; {atGate} men within 40 m of the gate");
                }
                if (t % 30f < 3f) Record($"    t+{t:F0}s: {atGate} men within 40 m of the shut gate, {friend.Name} {(LivingWorld.MapToScene(friend.Position.ToVec2()) - gate).Length:F0} m off");
                if (entered && t > 60f) break;
            }
            Record($"  most at the shut gate at once: {most}; the campaign took the host in: {entered}");
            foreach (float s in ThingsShots.Take("alarm_bunch", gate, Record)) yield return s;
            enemy.Ai.SetDoNotMakeNewDecisions(false);
            friend.Ai.SetDoNotMakeNewDecisions(false);
        }

        /// <summary>The town or castle nearest the player, streamed in and assembled (the player is set down by the nearest one
        /// first if none is within 2 km).</summary>
        private IEnumerable<float> AlarmTown(NativeSettlementLoader loader, Action<Settlement> found)
        {
            Vec2 me = _world.MainAgent.Position.AsVec2;
            Settlement best = Settlement.All.Where(s => s.IsFortification && !s.IsUnderSiege)
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - me).LengthSquared).FirstOrDefault();
            if (best == null) { Fail("  FAIL no town or castle"); yield break; }
            Vec2 at = LivingWorld.MapToScene(best.Position.ToVec2());
            if ((at - me).Length > 2000f) _world.MainAgent.TeleportToPosition(Ground(at + new Vec2(0f, 400f)));
            for (float w = 0f; w < 180f; w += 2f)
            {
                if (loader.LiveSettlements.Any(l => l.Id == best.StringId && l.Assembled) && loader.StreamComplete(best.StringId)) break;
                yield return 2f;
            }
            if (!loader.LiveSettlements.Any(l => l.Id == best.StringId && l.Assembled)) { Fail($"  FAIL {best.Name} never streamed in"); yield break; }
            Record($"  {best.Name} ({best.StringId}), {loader.GateCount(best.StringId)} gates; switches: siege_alarm {BattleSettings.SiegeAlarm}, " +
                   $"_hands {BattleSettings.SiegeAlarmHands}, _walls {BattleSettings.SiegeAlarmWalls}");
            found(best);
        }

        /// <summary>A point the given distance from the town on campaign land a party may walk, on the same navmesh island as
        /// the town's gate (native moves a party only within one island): the outward line, then turned 30 degrees at a time
        /// either way. Vec2.Invalid if none.</summary>
        private static Vec2 LandStart(Settlement town, Vec2 centre, Vec2 outward, float metres, out float turned)
        {
            turned = 0f;
            var model = Campaign.Current.Models.PartyNavigationModel;
            var wrapper = Campaign.Current.MapSceneWrapper;
            int island = town.GatePosition.IsValid() ? town.GatePosition.Face.FaceIslandIndex : -1;
            foreach (float deg in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 120f, -120f, 150f, -150f, 180f })
            {
                double r = deg * Math.PI / 180.0;
                float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
                Vec2 p = centre + new Vec2(outward.x * c - outward.y * s, outward.x * s + outward.y * c) * metres;
                var cv = new CampaignVec2(LivingWorld.SceneToMap(p), true);
                if (!cv.IsValid() || !model.IsTerrainTypeValidForNavigationType(wrapper.GetFaceTerrainType(cv.Face), MobileParty.NavigationType.Default)) continue;
                if (island >= 0 && cv.Face.FaceIslandIndex != island) continue;
                turned = deg;
                return p;
            }
            return Vec2.Invalid;
        }

        /// <summary>Test setup: every hostile party (10 or more men) within the alarm's hold reach of the town (plus a margin) is
        /// sent 8 km off and told to stay. Returns how many.</summary>
        private int ClearField(Settlement town, Vec2 centre)
        {
            float reach = SiegeAlarmRules.ScoutReach + SiegeAlarmRules.DaySight * SiegeAlarmRules.HoldFactor * 1.2f;
            int n = 0;
            foreach (MobileParty p in MobileParty.All.ToList())
            {
                if (p == null || !p.IsActive || p == MobileParty.MainParty || p.CurrentSettlement != null || p.MapFaction == null || town.MapFaction == null) continue;
                if (p.IsCurrentlyAtSea || p.MapEvent != null) continue;   // (at sea: a watch at most, which the word allows)
                if (p.MemberRoster.TotalHealthyCount < SiegeAlarmRules.WatchMen || !FactionManager.IsAtWarAgainstFaction(p.MapFaction, town.MapFaction)) continue;
                Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
                Vec2 off = at - centre;
                if (off.Length > reach) continue;
                Vec2 dir = off.LengthSquared > 1f ? off.Normalized() : new Vec2(1f, 0f);
                var far = new CampaignVec2(LivingWorld.SceneToMap(centre + dir * (reach + 8000f)), true);
                p.Position = far;
                p.Ai.SetDoNotMakeNewDecisions(true);
                p.SetMoveGoToPoint(far, MobileParty.NavigationType.Default);   // (stays out there)
                Record($"    sent off: {p.Name}, {p.MemberRoster.TotalHealthyCount} men, {off.Length:F0} m");
                n++;
            }
            return n;
        }

        /// <summary>A lord's host at war with the town (the nearest, its realm set at war with the town's if none is), topped
        /// up to <paramref name="men"/>.</summary>
        private MobileParty HostileHost(Settlement town, int men)
        {
            Vec2 at = town.Position.ToVec2();
            bool Free(MobileParty p) => p.IsActive && p.IsLordParty && p.LeaderHero != null && p != MobileParty.MainParty && p.Army == null &&
                                        p.MapEvent == null && p.SiegeEvent == null && !p.IsCurrentlyAtSea && p.MapFaction != null;
            MobileParty host = MobileParty.All.Where(p => Free(p) && p.MapFaction.IsAtWarWith(town.MapFaction))
                .OrderBy(p => (p.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
            if (host == null)
            {
                host = MobileParty.All.Where(p => Free(p) && p.MapFaction != town.MapFaction && p.MapFaction != MobileParty.MainParty.MapFaction)
                    .OrderBy(p => (p.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
                if (host == null) return null;
                DeclareWarAction.ApplyByDefault(host.MapFaction, town.MapFaction);
                Record($"  (test setup: {host.MapFaction.Name} declares war on {town.MapFaction.Name})");
            }
            if (host.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(host);
            int need = men - host.MemberRoster.TotalHealthyCount;
            if (need > 0)
            {
                CharacterObject troop = CharacterObject.All.Where(c => !c.IsHero && c.Tier >= 2 && c.Tier <= 4 && !c.IsMounted)
                    .OrderBy(c => c.Culture == host.LeaderHero.Culture ? 0 : 1).ThenBy(c => c.Tier).FirstOrDefault();
                if (troop != null) host.MemberRoster.AddToCounts(troop, need);
            }
            host.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(1f));
            return host;
        }

        // ---------------------------------------------------------------- play:siegeword (R-146 Phase 2)

        /// <summary>
        /// play:siegeword (R-146 Phase 2; pins siege_alarm and siege_by_dialogue on for the word; not in "all"). Unforced: the
        /// player's own host (topped up to 150, at war with the nearest town or castle: test setup) stands 300 m from its gate.
        /// The alarm shuts the gates, and the captain must come to talk by himself. Then, all by talk, as a player would pick:
        /// "Make camp" (the siege starts through native's own town_besiege), "Build rams and ladders" (the attacker side's
        /// strategy, D151), and, with "assault" in the arguments, "Sound the horn" (native's lead_assault: the relay's first risk,
        /// the unseen wait and assault menus); otherwise "Strike camp" and "Yes" (lifted). Checked throughout: no menu view
        /// shown (OpenWorldMenuView.Created unchanged). play:siegeword_off: the same with siege_by_dialogue held off: must fail.
        /// </summary>
        private IEnumerable<float> SiegeWordTest()
        {
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            SiegeByWord word = SiegeByWord.Instance;
            if (loader == null || word == null || SiegeAlarm.Instance == null) { Fail($"  FAIL loader {loader != null}, SiegeByWord {word != null}, SiegeAlarm {SiegeAlarm.Instance != null}"); yield break; }
            foreach (string key in new[] { "siege_alarm", "siege_by_dialogue" }) Pin(key, TurnOn(key));
            Settlement town = null;
            foreach (float w in AlarmTown(loader, t => town = t)) yield return w;
            if (town == null) yield break;
            Vec2 centre = loader.Centre(town.StringId);
            List<Vec3> gates = loader.GatePositions(town.StringId);
            Vec2 gate = gates.Count > 0 ? gates.OrderByDescending(g => (g.AsVec2 - centre).LengthSquared).First().AsVec2 : centre;
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(0f, 1f);
            if (!MobileParty.MainParty.MapFaction.IsAtWarWith(town.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, town.MapFaction);
                Record($"  (test setup: {MobileParty.MainParty.MapFaction.Name} at war with {town.MapFaction.Name})");
            }
            int need = 150 - MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            CharacterObject foot = CharacterObject.All.Where(c => !c.IsHero && c.Tier == 3 && !c.IsMounted).OrderBy(c => c.Culture == Hero.MainHero.Culture ? 0 : 1).FirstOrDefault();
            if (need > 0 && foot != null) MobileParty.MainParty.MemberRoster.AddToCounts(foot, need);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 300f));
            int menus0 = Menus.OpenWorldMenuView.Instance?.Created ?? 0;
            Record($"  the player's host, {MobileParty.MainParty.MemberRoster.TotalHealthyCount} men, 300 m from {town.Name}'s gate; menu views so far {menus0}");

            // The captain comes by himself.
            ConversationManager cm = Campaign.Current.ConversationManager;
            float waited = 0f;
            while (!cm.IsConversationInProgress && waited < 150f) { waited += 1f; yield return 1f; }
            Check(cm.IsConversationInProgress && word.Captain != null && cm.OneToOneConversationAgent == word.Captain,
                  $"the captain came to talk by himself after {waited:F0} s ({word.Captain?.Name}; offers {word.Offers}; alarm {SiegeAlarm.Instance.StateOf(town.StringId)}, gates {(loader.GatesOpen(town.StringId) ? "open" : "shut")})");
            foreach (float w in Say("cwe_sw_besiege")) yield return w;
            for (int i = 0; i < 10 && !town.IsUnderSiege; i++) yield return 1f;
            Check(town.IsUnderSiege && PlayerSiege.BesiegedSettlement == town, $"{town.Name} under siege by word ({word.LastWhy}); menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");

            // The camp's orders: the captain brings them (the hidden siege menu waits on the player).
            waited = 0f;
            while (!cm.IsConversationInProgress && waited < 30f) { waited += 1f; yield return 1f; }
            if (!cm.IsConversationInProgress && word.Captain != null)
            {
                Record("  (the captain did not come in 30 s: the player goes to him)");
                Conversation.OpenWorldConversations.Instance?.StartTalk(word.Captain);
                yield return 1.5f;
            }
            foreach (float w in Say("cwe_sw_build_storm")) yield return w;
            ISiegeEventSide side = PlayerSiege.PlayerSiegeEvent?.GetSiegeEventSide(BattleSideEnum.Attacker);
            Check(side?.SiegeStrategy == DefaultSiegeStrategies.PrepareAssault, $"the camp builds for an assault ({side?.SiegeStrategy?.StringId ?? "no siege"})");
            // Test setup: native builds no attacker engine until the camp's preparations are done (DefaultSiegeStrategyActionModel:
            // IsPreparationComplete, hours of game time; vc16 saw 0 engines after 1 game hour). The word proves the strategy we
            // set makes native order engines, not how long the camp takes, so the preparations are finished here.
            side?.SiegeEngines.SiegePreparations?.SetProgress(1f);
            CampaignTime t0 = CampaignTime.Now;
            for (int i = 0; i < 60 && side != null && side.SiegeEngines.DeployedSiegeEngines.All(e => e == null); i++) yield return 2f;
            int engines = side?.SiegeEngines.DeployedSiegeEngines.Count(e => e != null) ?? 0;
            Record($"  engines ordered after {(CampaignTime.Now - t0).ToHours:F1} game hours: {engines} " +
                   $"({(side == null ? "" : string.Join(", ", side.SiegeEngines.DeployedSiegeEngines.Where(e => e != null).Select(e => e.SiegeEngine.StringId)))})");
            if (side != null) Check(engines > 0, "native's strategy ordered engines (D151)");

            if (AutoTest.Arguments.Contains("assault"))
            {
                side?.SiegeEngines.SiegePreparations?.SetProgress(1f);   // (test setup: the works done, not hours of game time)
                Conversation.OpenWorldConversations.Instance?.StartTalk(word.Captain);
                yield return 1.5f;
                foreach (float w in Say("cwe_sw_assault")) yield return w;
                for (int i = 0; i < 30 && !CampaignAssault.Running; i++) yield return 1f;
                Check(CampaignAssault.Running || PlayerEncounter.Battle != null, $"the assault began by word ({word.LastWhy}; running {CampaignAssault.Running}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            }
            else
            {
                Conversation.OpenWorldConversations.Instance?.StartTalk(word.Captain);
                yield return 1.5f;
                foreach (float w in Say("cwe_sw_lift")) yield return w;
                waited = 0f;
                while (!cm.IsConversationInProgress && waited < 30f) { waited += 1f; yield return 1f; }   // "are you sure?": the captain brings it
                foreach (float w in Say("cwe_sw_lift_yes")) yield return w;
                for (int i = 0; i < 10 && town.IsUnderSiege; i++) yield return 1f;
                Check(!town.IsUnderSiege && PlayerSiege.PlayerSiegeEvent == null, $"the siege lifted by word ({word.LastWhy})");
            }
            int shown = (Menus.OpenWorldMenuView.Instance?.Created ?? 0) - menus0;
            Check(shown == 0, $"no menu shown over the world ({shown}); lines run: {string.Join(", ", word.Ran)}");
        }

        /// <summary>Picks one of the talk's options by its id, as the player clicks it; then lets the talk run to its end.</summary>
        private IEnumerable<float> Say(string id)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            bool picked = false;
            var seen = new List<string>();
            for (int step = 0; step < 12 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                seen.AddRange(options.Select(o => o.Id));
                int pick = picked ? -1 : options.FindIndex(o => o.Id == id);
                if (pick < 0) break;
                picked = true;
                Record($"  \"{cm.CurrentSentenceText}\" | {string.Join(", ", options.Select(o => o.Id))} -> {id}");
                cm.DoOption(pick);
                yield return 0.8f;
            }
            for (int i = 0; i < 6 && cm.IsConversationInProgress && (cm.CurOptions == null || cm.CurOptions.Count == 0); i++) { cm.ContinueConversation(); yield return 0.7f; }
            if (cm.IsConversationInProgress) cm.EndConversation();
            if (!picked) Fail($"  FAIL \"{id}\" not offered ({string.Join(", ", seen.Distinct())})");
            yield return 1.5f;
        }
    }
}
