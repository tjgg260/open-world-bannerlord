using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Map;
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
        /// <summary>
        /// play:pursuit (Gameplay/Party/PartyPursuit; not in "all", switches party_pursuit on for the run; written 2026-10-31,
        /// not yet run). The rule's numbers; the player's wind (Survival.RunWind); then 60 riders of a hostile party set after the
        /// player in open country: frames with the party marching (switch off), native's engage decision for a walker and a
        /// rider (PursuitAi), frames with it riding while the player moves off at 8 m/s, its measured speed against the
        /// rule's, its men with it; then the player stands and the riders' arrival must open native's encounter.
        /// The log's "world systems" lines give PartyPursuit and PartyPresence per frame, the A* cap lines its scope.
        /// </summary>
        private IEnumerable<float> PursuitTest()
        {
            RealTimePacing.Override = true;
            Pin("party_column", "0"); Pin("party_camp", "0");   // (the march order and camps, live: the test reads one column's men)
            // The play tests shield the player from every party's AI for 60 days (AutoTestPlay's start): no party would ever choose to come
            // for him (run 20261105_111836: native's decision scored 0, walking or galloping). Lifted for this word, put back after.
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Now);
            try
            {
                foreach (float w in PursuitSteps()) yield return w;
            }
            finally
            {
                RealTimePacing.Override = null;
                PartyPursuit.TestPlayerSpeed = -1f;
                BattleSettings.Override("party_pursuit", null);
                MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
                foreach (MobileParty p in _pursuitHeld) if (p.IsActive) p.Ai.SetDoNotMakeNewDecisions(false);
                _pursuitHeld.Clear();
            }
        }

        private readonly List<MobileParty> _pursuitHeld = new List<MobileParty>();

        /// <summary>Holds every other party within <paramref name="metres"/> of the player for the test's length: bandits, lords,
        /// caravans, villagers -- none comes for him, none draws the riders off. Sargot's country is busy: another Looters party
        /// 110 m off ran him down during the wind steps (run 20261106_173220), the riders fled to a lord passing by (165651).
        /// Parties in a settlement are kept in it. Idempotent; the riders are let go by the caller.</summary>
        private int HoldOthersNear(float metres)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            float reach = metres / RealTimePacing.MetersPerMapUnit;
            int n = 0;
            foreach (MobileParty p in MobileParty.All.ToList())
            {
                if (p == MobileParty.MainParty || !p.IsActive || p.IsGarrison || p.IsMilitia || _pursuitHeld.Contains(p)) continue;
                if (p.Army != null && p.Army == MobileParty.MainParty.Army) continue;
                if ((p.Position.ToVec2() - here).Length > reach) continue;
                try
                {
                    p.Ai.SetDoNotMakeNewDecisions(true);
                    if (p.CurrentSettlement != null) p.SetMoveGoToSettlement(p.CurrentSettlement, MobileParty.NavigationType.Default, false);
                    else p.SetMoveModeHold();
                    _pursuitHeld.Add(p);
                    n++;
                }
                catch (Exception e) { Record($"  (holding {p.Name} failed: {e.GetType().Name})"); }
            }
            return n;
        }

        /// <summary>The player's encounter, if any, is with these riders (not some other party that came by).</summary>
        private static bool MetBy(MobileParty riders) =>
            (PlayerEncounter.Current != null && PlayerEncounter.EncounteredParty == riders.Party)
            || (riders.MapEvent != null && riders.MapEvent == MobileParty.MainParty.MapEvent);

        /// <summary>The player's wind: the numbers, then a real run (his agent sent ahead at full stretch: an agent under no controller
        /// ignores the forward key on 1.5.6, run 20261105_111836 stood still), held to the jog once winded (the wind pre-spent to shorten
        /// the test), and back at a stand.</summary>
        private IEnumerable<float> RunWindSteps(Vec2 fwd)
        {
            Survival.RunWind wind = Survival.RunWind.Instance;
            if (wind == null) { Fail("RunWind MISSING"); yield break; }
            float at0 = Survival.RunWind.SecondsToWind(0f, 0f, 0f), at100 = Survival.RunWind.SecondsToWind(100f, 0f, 0f), armoured = Survival.RunWind.SecondsToWind(100f, 45f, 0f), tired = Survival.RunWind.SecondsToWind(100f, 0f, 100f);
            Record($"  a full run lasts {at0:F0} s at Athletics 0, {at100:F0} s at 100, {armoured:F0} s at 100 in the heaviest armour, {tired:F0} s at 100 worn out");
            Check(at100 > at0 && armoured < at100 && tired < at100, "Athletics extends the run, armour and the march shorten it");
            Agent me = _world.MainAgent;
            // (On foot: run 20261105_155516 had him on his horse -- 8.4 m/s "winded", the wind resting as at a walk, no jog held.)
            if (me.HasMount) { foreach (float w in MountTrace.Dismount(me, Record)) yield return w; me = _world.MainAgent; }
            Check(me != null && !me.HasMount, "the player is on foot for the run");
            if (me == null) yield break;
            me.Controller = AgentControllerType.AI;
            me.SetWatchState(Agent.WatchState.Alarmed);   // (an alarmed man runs to where he is sent)
            me.SetMaximumSpeedLimit(-1f, false);
            var ahead = new WorldPosition(_world.Scene, Ground(me.Position.AsVec2 + fwd * 450f));
            me.SetScriptedPosition(ref ahead, false);
            yield return 4f;
            float running = me.MovementVelocity.Length;
            for (int i = 0; i < 60 && !wind.Winded; i++)
            {
                wind.Exert(1f, Survival.RunWind.FullRun, 40f);   // (the wind spent at once; the key holds a real run)
                yield return 0.1f;
            }
            yield return 2f;
            float jogging = me.MovementVelocity.Length;
            Record($"  the player ran {running:F1} m/s, winded {jogging:F1} m/s (limit held: {World.MountLimit.Has(me, Survival.RunWind.Reason)}); wind left {Survival.RunWind.Share:F2}");
            Check(wind.Winded && World.MountLimit.Has(me, Survival.RunWind.Reason) && jogging <= BattleSettings.PartyPursuitJogSpeed + 0.4f && running > jogging, "winded, the player is held to the jog");
            me.DisableScriptedMovement();
            me.SetWatchState(Agent.WatchState.Patrolling);   // (he stands: his breath comes back)
            for (int i = 0; i < 70 && wind.Winded; i++) yield return 0.5f;
            Check(!wind.Winded && !World.MountLimit.Has(me, Survival.RunWind.Reason), $"standing, the breath comes back ({Survival.RunWind.Share:F2} left)");
            me.Controller = AgentControllerType.Player;
        }

        /// <summary>Native's own decision (the model's GetBestInitiativeBehavior, patched by PursuitAi) with the riders out of
        /// its "this close" reach: a walker is engaged, a faster rider is not, and native's value is what the rest reads.</summary>
        private void RealSpeedSteps(MobileParty riders)
        {
            Check(PursuitAi.Patched, "native's engage decision patched");
            float Score(float metres, out AiBehavior what, out MobileParty whom)
            {
                PartyPursuit.TestPlayerSpeed = metres;
                _world.GetMissionBehavior<PartyPursuit>()?.PublishForTest();
                MainPartyMoving.TestMoving = true;
                float score;
                try { Campaign.Current.Models.MobilePartyAIModel.GetBestInitiativeBehavior(riders, out what, out whom, out score, out _); }
                finally { MainPartyMoving.TestMoving = false; }
                return score;
            }
            float own = riders.LastCalculatedBaseSpeed;
            float walk = Score(1.5f, out AiBehavior walkWhat, out MobileParty walkWhom);
            float walkSeen = PursuitAi.TestSeenBase(riders);
            float gallop = Score(13f, out AiBehavior gallopWhat, out MobileParty gallopWhom);
            float gallopSeen = PursuitAi.TestSeenBase(riders);
            float model = MobileParty.MainParty.LastCalculatedBaseSpeed;
            Record($"  native's decision, riders base speed {own:F2}, the player's model speed {model:F2}: walking he reads {walkSeen:F2}: {walkWhat} (score {walk:F1}); galloping 13 m/s he reads {gallopSeen:F2}: {gallopWhat} (score {gallop:F1})");
            Check(walkSeen < own && gallopSeen > own, "the player reads slower walking, faster galloping, than the riders");
            Check(walkWhat == AiBehavior.EngageParty && walkWhom == MobileParty.MainParty, "a walker is catchable: native engages");
            // Native engages whatever the speeds inside its close radius (CalculateInitiativeScoresForEnemy: under 5 encounter distances,
            // 10 for sea-going bandits, the score is 100); speed decides only beyond it. Inside it, the galloping player simply outruns the
            // chase (PartyPursuit), so the check holds only out there (run 20261106_162022: Sea Raiders at 300 m engaged, as vanilla does).
            float apart = (riders.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length;
            float close = Campaign.Current.Models.EncounterModel.NeededMaximumLandDistanceForEncounteringMobileParty * (riders.IsBandit && riders.HasNavalNavigationCapability ? 10f : 5f);
            if (apart < close) Record($"  {apart * RealTimePacing.MetersPerMapUnit:F0} m apart, inside native's always-engage radius ({close * RealTimePacing.MetersPerMapUnit:F0} m): the speeds don't enter its decision here");
            else Check(!(gallopWhat == AiBehavior.EngageParty && gallopWhom == MobileParty.MainParty && gallop > 1f), "a galloping rider is not: native lets him be");
            Check(Math.Abs(MobileParty.MainParty.LastCalculatedBaseSpeed - model) < 1e-4f, "the model speed itself is untouched");
            PartyPursuit.TestPlayerSpeed = -1f;
        }

        /// <summary>Waits (the player standing) for native's own AI to have this party engaging the player, and says whether it did.</summary>
        private IEnumerable<float> NativeEngages(MobileParty p, int seconds)
        {
            bool Engaged() => p.IsActive && p.ShortTermBehavior == AiBehavior.EngageParty && p.ShortTermTargetParty == MobileParty.MainParty;
            for (int i = 0; i < seconds * 2 && !Engaged() && PlayerEncounter.Current == null; i++) yield return 0.5f;
            Check(Engaged(), $"native's AI has {p.Name} engaging the player of its own ({p.ShortTermBehavior}, at {p.ShortTermTargetParty?.Name.ToString() ?? "nobody"})");
        }

        private IEnumerable<float> PursuitSteps()
        {
            float foot = BattleSettings.PartyPursuitFootSpeed, horse = BattleSettings.PartyPursuitHorseSpeed, reference = RealTimePacing.ReferenceSpeed;
            float Rule(int men, float riders, bool blown = false) =>
                PartyPursuit.ChaseSpeed(4.6f * (float)Math.Pow(200.0 / (200.0 + men), 0.4) * (1f + 0.3f * riders), riders, blown, foot, horse, reference);
            Record($"  the rule by day: 20 horse archers {Rule(20, 1f):F1} m/s (blown {Rule(20, 1f, true):F1}), 100 cavalry {Rule(100, 1f):F1}, 20 looters {Rule(20, 0f):F1}, 100 infantry {Rule(100, 0f):F1}, " +
                   $"300 infantry {Rule(300, 0f):F1}, 100 half riders {Rule(100, 0.5f):F1}");
            Check(Rule(20, 1f) > Survival.HorseWind.BlownSpeed && Rule(20, 1f) > foot, "horse archers run down a walker, a runner and a blown horse");
            Check(Rule(300, 0f) < Survival.HorseWind.BlownSpeed && Rule(300, 0f) > 2.1f, "an infantry army cannot catch even a blown horse, and does catch a walker");
            Check(Rule(300, 0f) > BattleSettings.PartyPursuitJogSpeed && Rule(300, 0f) < Survival.RunWind.FullRun, "it does not catch a fresh runner, and does catch a winded one");

            PartyPresence pp = PartyPresence.Instance;
            if (pp == null || !PartyPresence.Enabled) { Fail("party presence MISSING (party_presence=0?)"); yield break; }
            GoHome();
            yield return 2f;
            Agent me = _world.MainAgent;
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
            // Well out of the town: a garrison within native's look round (3 encounter radii, 450 m here) is a party bandits flee from
            // (run 20261105_155516: the riders 300 m behind a player 400 m out of the gate fled to the town's garrison).
            Vec2 outward = Vec2.Invalid;
            if (Settlements.SettlementPresence.Instance != null && Settlements.SettlementPresence.Instance.GateOf(town, out Vec2 centre, out Vec2 gate))
            {
                outward = (gate - centre).Normalized();
                // The spot farthest from any lord, army or garrison on the road: at Sargot the Looters fled to Derthert's, Berican's
                // and Morcon's parties instead of engaging (runs 20261106_141011, 145121). Bearings round the gate's way, 1.2-2.4 km out.
                Vec2 spot = gate + outward * 1200f;
                float clearest = -1f;
                var others = MobileParty.All.Where(p => p != MobileParty.MainParty && p.IsActive && !p.IsBandit && p.CurrentSettlement == null).Select(p => p.Position.ToVec2())
                    .Concat(Settlement.All.Where(s => (s.IsCastle || s.IsTown) && s != town).Select(s => s.Position.ToVec2())).ToList();   // (garrisons too: Looters fled to Ab Comer Castle's, run 20261106_163134)
                foreach (float dist in new[] { 1200f, 1800f, 2400f })
                    for (int k = -2; k <= 2; k++)
                    {
                        float ang = (float)Math.Atan2(outward.y, outward.x) + k * (float)Math.PI / 6f;
                        Vec2 at = gate + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * dist;
                        Vec2 map = LivingWorld.SceneToMap(at);
                        float near = others.Count == 0 ? 1e9f : others.Min(o => (o - map).Length) * RealTimePacing.MetersPerMapUnit;
                        if (near > clearest) { clearest = near; spot = at; }
                    }
                Record($"  standing {(spot - gate).Length:F0} m out of {town.Name}'s gate, the nearest other party {clearest:F0} m away");
                me.TeleportToPosition(Ground(spot));
                outward = (spot - gate).Normalized();
                yield return 1f;
                Record($"  {HoldOthersNear(3000f)} other parties within 3 km held for the test");
                yield return 24f;
            }
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            Vec2 fwd = new Vec2(0f, 1f);
            float best = -1f;
            for (int k = 0; k < 8; k++)
            {
                float ang = k * (float)Math.PI / 4f;
                Vec2 dir = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang));
                if (outward.IsValid && dir.DotProduct(outward) < -0.1f) continue;   // (the riders come from behind: never between him and the town)
                var probe = new WorldPosition(_world.Scene, me.Position);
                float reach = (_world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref probe, me.Position.AsVec2 + dir * 600f).AsVec2 - me.Position.AsVec2).Length;
                if (reach > best) { best = reach; fwd = dir; }
            }
            Record($"  open country ahead: {best:F0} m clear");

            // The player's wind, before anyone comes (it needs the switch; off again for the marching frames).
            BattleSettings.Override("party_pursuit", TurnOn("party_pursuit"));
            yield return 1f;
            foreach (float w in RunWindSteps(fwd)) yield return w;

            // The riders, 300 m behind the player. Anyone who came within 3 km meanwhile is held too; and nobody may have met him yet
            // (run 20261106_173220 began the riders' phase in another party's encounter and "caught" passed on it).
            int late = HoldOthersNear(3000f);
            Record($"  before the riders: {_pursuitHeld.Count} parties held ({late} more came near), {(PlayerEncounter.Current != null ? $"an encounter with {PlayerEncounter.EncounteredParty?.Name}" : "no encounter")}");
            Check(PlayerEncounter.Current == null && MobileParty.MainParty.MapEvent == null, "nobody else has met the player before the riders come");
            MobileParty riders = BringBandits(1);
            CharacterObject rider = CharacterObject.All.Where(c => !c.IsHero && c.IsMounted && c.Tier >= 2 && c.Tier <= 4).OrderBy(c => c.Culture == Hero.MainHero.Culture ? 0 : 1).ThenBy(c => c.Tier).FirstOrDefault();
            if (riders == null || rider == null) { Fail($"bandits {riders != null}, a riding troop {rider != null}"); yield break; }
            riders.MemberRoster.AddToCounts(rider, 60);
            riders.MemberRoster.RemoveIf(e => e.Character != rider);
            float scale = RealTimePacing.MetersPerMapUnit;
            // 300 m behind him where the campaign's own navmesh has a short way to him: at one spot the riders engaged, moving, and
            // made 0.3 m/s straight south of him (run 20261106_172035) -- the scene's open country is not the campaign's.
            Vec2 behind = me.Position.AsVec2 - fwd * 300f;
            try
            {
                var wrapper = Campaign.Current.MapSceneWrapper;
                CampaignVec2 playerAt = MobileParty.MainParty.Position;
                PathFaceRecord playerFace = wrapper.GetFaceIndex(in playerAt);
                float bestWay = float.MaxValue;
                foreach (float deg in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f })
                {
                    float r = deg * (float)Math.PI / 180f;
                    Vec2 back = new Vec2(-fwd.x * (float)Math.Cos(r) + fwd.y * (float)Math.Sin(r), -fwd.y * (float)Math.Cos(r) - fwd.x * (float)Math.Sin(r));
                    Vec2 at = me.Position.AsVec2 + back * 300f;
                    var map = new CampaignVec2(LivingWorld.SceneToMap(at), true);
                    PathFaceRecord face = wrapper.GetFaceIndex(in map);
                    if (!face.IsValid() || !playerFace.IsValid()) continue;
                    if (!wrapper.GetPathDistanceBetweenAIFaces(face, playerFace, map.ToVec2(), playerAt.ToVec2(), 0.1f, 40f, out float way, new int[0], 0, 0)) continue;
                    float metres = way * scale;
                    if (metres < bestWay) { bestWay = metres; behind = at; }
                    if (metres < 400f) break;
                }
                Record($"  the riders start 300 m behind him, {(bestWay < float.MaxValue ? $"{bestWay:F0} m from him by the campaign's way" : "no campaign way found (placed straight behind)")}");
            }
            catch (Exception e) { Record($"  (the campaign way for the riders failed: {e.GetType().Name})"); }
            riders.Position = new CampaignVec2(LivingWorld.SceneToMap(behind), true);
            // (A bandit's own default, as native gives it: held with the rest, its default was Hold, and native let go of the chase 1 s
            // in -- "the AI let go (Hold, target none)" -- then took 20 s to engage again, run of 11-06 17:38.)
            riders.SetMovePatrolAroundPoint(riders.Position, MobileParty.NavigationType.Default);
            // Nothing tells them to come: native's own AI decides (BringBandits held its decisions). Only a party native has
            // engaging the player is a chase; one the test sent would prove the move, not the pursuit.
            riders.Ai.SetDoNotMakeNewDecisions(false);
            Settlement held = Settlement.All.Where(s => s.IsFortification).OrderBy(s => (s.Position.ToVec2() - riders.Position.ToVec2()).LengthSquared).FirstOrDefault();
            Record($"  the riders: {riders.MemberRoster.TotalHealthyCount} men, strength {riders.Party.EstimatedStrength:F0} against the player's {PartyBase.MainParty.EstimatedStrength:F0}; " +
                   $"the nearest town or castle ({held?.Name}) {(held != null ? ((held.Position.ToVec2() - riders.Position.ToVec2()).Length * scale).ToString("F0") : "?")} m from them");
            foreach (float w in NativeEngages(riders, 40)) yield return w;

            // Off: its march, with its men coming into the world.
            BattleSettings.Override("party_pursuit", "0");
            foreach (float w in MeasureFrames(20f)) yield return w;
            Record($"  party_pursuit=0, the riders marching: {_frameStats}; {pp.ShownOf(riders)} of its men shown");
            Check(PartyPursuit.SpeedOf(riders) == 0f && PartyPursuit.RealSpeedForAi < 0f && Survival.RunWind.Share >= 1f, "switch off: no chase, native's model speed, no wind");

            // On: native's own decision with the player's real speed (the riders held off, 300 m away).
            BattleSettings.Override("party_pursuit", TurnOn("party_pursuit"));
            yield return 1f;
            RealSpeedSteps(riders);
            foreach (float w in NativeEngages(riders, 30)) yield return w;
            if (!(riders.ShortTermBehavior == AiBehavior.EngageParty && riders.ShortTermTargetParty == MobileParty.MainParty)) { riders.Ai.SetDoNotMakeNewDecisions(false); yield break; }

            // The player moves off at 60 % of the riders' chase pace (run 20261105_172759 moved him at 8 m/s against their 4.6: he outran
            // them and every chase ended ~1 s in); frames and the riders' real speed.
            float pace = PartyPursuit.SpeedOf(riders);
            float step = Math.Max(0.25f, (pace > 0f ? pace : 4f) * 0.6f * 0.25f);
            Record($"  the player moves off at {step * 4f:F1} m/s (the riders' chase pace {pace:F1})");
            Vec2 from = riders.Position.ToVec2();
            float started = _world.CurrentTime;
            _frames.Clear();
            _collectFrames = true;
            for (int i = 0; i < 160 && riders.IsActive && riders.MapEvent == null && PlayerEncounter.Current == null; i++)
            {
                me.TeleportToPosition(Ground(me.Position.AsVec2 + fwd * step));
                // (Every 5 s, how the riders' campaign party stands: runs 20261106_172035 and 184159 had it engaging, "moving",
                // and making 0.1-0.3 m/s with a short campaign way to him.)
                if (i % 20 == 0)
                {
                    string Trace()
                    {
                        try
                        {
                            return $"    t+{i / 4} s: riders ({riders.Position.ToVec2().x:F2}, {riders.Position.ToVec2().y:F2}) -> target ({riders.TargetPosition.ToVec2().x:F2}, {riders.TargetPosition.ToVec2().y:F2}), " +
                                   $"next ({riders.NextTargetPosition.ToVec2().x:F2}, {riders.NextTargetPosition.ToVec2().y:F2}), path {riders.Path?.Size ?? -1} points, speed {riders.Speed:F2}, " +
                                   $"moving {riders.IsMoving}, {riders.ShortTermBehavior}, raft {riders.IsInRaftState}, face {riders.CurrentNavigationFace.FaceIndex}, chase {PartyPursuit.SpeedOf(riders):F1} m/s; " +
                                   $"the player's party ({MobileParty.MainParty.Position.ToVec2().x:F2}, {MobileParty.MainParty.Position.ToVec2().y:F2})";
                        }
                        catch (Exception e) { return $"    (trace failed: {e.GetType().Name})"; }
                    }
                    Record(Trace());
                }
                yield return 0.25f;
            }
            _collectFrames = false;
            Record($"  the last chase end so far: {(PartyPursuit.LastEnd.Length > 0 ? PartyPursuit.LastEnd : "none")}");
            float took = Math.Max(0.1f, _world.CurrentTime - started);
            List<float> f = _frames.OrderBy(x => x).ToList();
            Record($"  party_pursuit=1, the riders in a chase: {(f.Count > 0 ? $"{f.Count} frames, avg {f.Average():F1} ms, p50 {f[f.Count / 2]:F1}, p95 {f[f.Count * 95 / 100]:F1}, worst {f[f.Count - 1]:F1}" : "no frames")}");
            float measured = (riders.Position.ToVec2() - from).Length * scale / took;
            float rule = PartyPursuit.SpeedOf(riders);
            Record($"  {took:F0} s: the party moved {measured:F1} m/s, the rule says {rule:F1}; campaign speed {riders.Speed:F2}, chases started {PartyPursuit.Started}");
            Record($"  the riders: {riders.ShortTermBehavior} at {riders.ShortTermTargetParty?.Name.ToString() ?? "nobody"} (default {riders.DefaultBehavior}), moving {riders.IsMoving}, map ({riders.Position.ToVec2().x:F2}, {riders.Position.ToVec2().y:F2}), the player's party ({MobileParty.MainParty.Position.ToVec2().x:F2}, {MobileParty.MainParty.Position.ToVec2().y:F2})");
            Check(PartyPursuit.Started > 0 && rule > 0f && Math.Abs(measured - rule) < rule * 0.3f, "the party moves at the rule's speed");
            foreach (string line in pp.Report().Where(l => l.Contains(riders.Name.ToString()))) Record($"  {line}");
            Vec2 anchor = LivingWorld.MapToScene(riders.Position.ToVec2());
            List<Agent> men = pp.MenOf(riders).ToList();
            float trailing = men.Count > 0 ? men.Average(a => (a.Position.AsVec2 - anchor).Length) : -1f;
            float riding = men.Count > 0 ? men.Average(a => a.Velocity.AsVec2.Length) : 0f;
            Record($"  its men: {men.Count} shown, {trailing:F0} m from the party on average, moving {riding:F1} m/s");
            Check(men.Count > 0 && trailing < 80f && rule > 0f && riding > rule * 0.5f, "its men ride with it");   // (no chase, no rule: pursuit_off passed it at 0.0 m/s)

            // The player stands: native's encounter when they arrive.
            for (int i = 0; i < 180 && PlayerEncounter.Current == null && riders.MapEvent == null; i++) yield return 0.5f;
            Record($"  {(riders.IsActive ? ((riders.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length * scale).ToString("F0") : "?")} m apart; {PartyPursuit.LastEnd}; " +
                   $"{(PlayerEncounter.Current != null ? $"the player's encounter is with {PlayerEncounter.EncounteredParty?.Name}" : "no player encounter")}, the riders' map event {(riders.MapEvent != null ? riders.MapEvent.EventType.ToString() : "none")}");
            Check(MetBy(riders), "the riders caught the player: native's encounter, with the riders");
        }
    }
}
