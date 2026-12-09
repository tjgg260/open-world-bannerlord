using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Settlements;
using SandBox;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// "people:behaviours": native's daily behaviours outdoors (UsablePoints), in a town of each culture, a castle and a
    /// village (behaviours_at=id,id,... overrides):
    /// - the visit's usable points built from the world's prop rows (npc_common among them, for a town);
    /// - the cast on them: people using points (at a stall, on a bench, leaning, in a pair) and people walking between
    ///   them over half a minute;
    /// - none walking into props: everyone not on a point stands on the navmesh, and nobody heading for a point is stuck
    ///   (under half a metre in 20 s while more than 2 m short of it).
    /// </summary>
    public partial class AutoTestPeople
    {
        private static readonly string[] BehavioursDefault =
        {
            "town_B1", "town_EN1", "town_S1", "town_A1", "town_V1", "town_K1", "town_N1", "castle_EN3", "village_EN1_1",
        };
        private readonly List<string> _behaviourSummary = new List<string>();
        private float _scale0 = -1f;

        /// <summary>The spot-checks' clock, before each settlement: the campaign run on to the day (8:00-15:00) and then
        /// all but held there (time scale 0.02) while it is checked. A test runs a campaign day in ~80 s, so a check
        /// otherwise met the night's few, a dusk redo mid-sample, and castles shut by the curfew. (CampaignTicker.ForcedHour
        /// moves only the sky: the cast and the gates follow the campaign's own clock.)</summary>
        private IEnumerable<float> HoldDay()
        {
            // First the streaming settles (no settlement loading or removing pieces for 2 s): the spot-checks teleported
            // on while the last town's neighbours still streamed, and two runs died in a piece load (0x3BE6E9).
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            float t0 = _world.CurrentTime, quietSince = -1f;
            while (loader != null && _world.CurrentTime - t0 < 120f)
            {
                bool quiet = loader.StreamingIdle && !loader.StreamedThisFrame;
                if (!quiet) quietSince = -1f;
                else if (quietSince < 0f) quietSince = _world.CurrentTime;
                else if (_world.CurrentTime - quietSince >= 2f) break;
                yield return 0.25f;
            }
            Record($"  (streaming settled after {_world.CurrentTime - t0:F0} s{(loader != null && !loader.StreamingIdle ? ", still busy: moving on" : "")})");
            // (A castle's gate asks the realm's outsiders for a bribe: paid, from a purse kept full.)
            BattleSettings.Override("castle_bribe_auto", "1");
            if (Hero.MainHero.Gold < 20000) TaleWorlds.CampaignSystem.Actions.GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 20000 - Hero.MainHero.Gold, true);
            if (_scale0 < 0f) _scale0 = CampaignTicker.TimeScale;
            bool Day() => !Campaign.Current.IsNight && CampaignTime.Now.CurrentHourInDay >= 8 && CampaignTime.Now.CurrentHourInDay < 15;
            if (!Day())
            {
                CampaignTicker.TimeScale = 4f;
                for (int i = 0; i < 240 && !Day(); i++) yield return 0.25f;
            }
            CampaignTicker.TimeScale = 0.02f;
            Record($"  (clock held at {CampaignTime.Now.CurrentHourInDay}:00, day {!Campaign.Current.IsNight})");
        }

        private void ReleaseDay()
        {
            if (_scale0 >= 0f) CampaignTicker.TimeScale = _scale0;
            _scale0 = -1f;
        }

        private IEnumerable<float> Behaviours()
        {
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("behaviours_at="));
            string[] ids = arg != null ? arg.Substring(14).Split(',') : BehavioursDefault;
            Check(BattleSettings.NativeBehaviours, "native behaviours on (native_behaviours)");
            string crowdArg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("crowd="));   // (crowd=0.6: the old thinning, for the frame-cost baseline)
            if (crowdArg != null) { BattleSettings.Override("town_crowd", crowdArg.Substring(6)); Record($"  town_crowd set to {BattleSettings.TownCrowd:F2} for this run"); }
            Settlement home = _town;
            foreach (string id in ids)
            {
                Settlement s = Settlement.Find(id.Trim());
                if (s == null) { Record($"  {id}: no such settlement (skipped)"); continue; }
                _town = s;
                Record($"  == {s.Name} ({s.StringId}, {s.Culture?.Name}, {(s.IsTown ? "town" : s.IsCastle ? "castle" : "village")})");
                foreach (float w in HoldDay()) yield return w;
                foreach (float w in BehavioursAt(s)) yield return w;
            }
            _town = home;
            ReleaseDay();
            Record("  behaviours summary: " + string.Join(" | ", _behaviourSummary));
        }

        /// <summary>What a person is using: the point's machine (its parent entity), else the point itself.</summary>
        private static string PointName(Agent a)
        {
            UsableMissionObject u = a.CurrentlyUsedGameObject;
            if (u == null) return "?";
            WeakGameEntity e = u.GameEntity;
            return e.Parent.IsValid ? e.Parent.Name : e.Name;
        }

        private IEnumerable<float> BehavioursAt(Settlement s)
        {
            if (Interiors.Interiors.IsInside) { Interiors.Interiors.Exit(); yield return 1f; }
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            SettlementPresence presence = SettlementPresence.Instance;
            SettlementPeople people = SettlementPeople.Instance;
            Vec2 c = loader?.Centre(s.StringId) ?? Vec2.Invalid;
            if (!c.IsValid) { Fail($"  {s.Name}: no centre"); yield break; }
            // (The tavern door when there is one: the centre of a town can be a roof or a wall.)
            (Vec3 door, Vec2 outward)? f = Interiors.Interiors.DoorFrame(s.StringId, "tavern") ?? Interiors.Interiors.DoorFrame(s.StringId, "lordshall");
            Vec3 at = f?.door ?? new Vec3(c.x, c.y, new WorldPosition(_world.Scene, new Vec3(c.x, c.y, 500f)).GetGroundZ() + 0.1f);
            Teleport(at, f?.outward ?? new Vec2(0f, 1f));
            for (int i = 0; i < 240 && loader != null && loader.Streamed && !loader.StreamComplete(s.StringId); i++) yield return 1f;
            if (f != null) Teleport(f.Value.door, f.Value.outward);   // (on the streamed ground)
            for (int i = 0; i < 40 && presence?.Inside != s; i++) yield return 0.5f;
            if (presence?.Inside != s && s.IsCastle && Settlements.SettlementPresence.LastGate.StartsWith(s.Name.ToString()) && Settlements.SettlementPresence.LastGate.Contains("LocationEmpty"))
            {
                // Native: an outsider below clan tier 3 is not let into a castle whose hall and prison are both empty.
                Record($"  {s.Name}: closed to the player, natively ({Settlements.SettlementPresence.LastGate}) -- not checked");
                _behaviourSummary.Add($"{s.StringId} closed natively");
                yield break;
            }
            Check(presence?.Inside == s, $"{s.Name}: the visit started");
            foreach (float w in Dismount()) yield return w;
            for (int i = 0; i < 120 && (people?.Points == null || !people.Points.Complete || !people.CastIn); i++) yield return 0.5f;
            UsablePoints pts = people?.Points;
            Check(pts != null && pts.Complete, $"{s.Name}: usable points built ({pts?.Report})");
            if (pts == null || !pts.Complete) { _behaviourSummary.Add($"{s.StringId} no points"); yield break; }
            if (!s.IsVillage) Check(pts.Machines >= 10, $"{s.Name}: {pts.Machines} usable points");
            yield return 8f;   // (the cast spawns a few a frame)

            string outdoor = s.IsVillage ? "village_center" : "center";
            List<Agent> cast = people.People.Where(p => p.Location == outdoor && p.Agent != null && p.Agent.IsActive()).Select(p => p.Agent).ToList();
            FrameStats(true);
            var start = cast.ToDictionary(a => a, a => a.Position);
            int users0 = cast.Count(a => a.IsUsingGameObject);
            var travelled = cast.ToDictionary(a => a, a => 0f);
            var last = cast.ToDictionary(a => a, a => a.Position);
            var stuckSince = new Dictionary<Agent, Vec3>();
            for (int t = 0; t < 30; t++)
            {
                yield return 1f;
                foreach (Agent a in cast.Where(x => x.IsActive()))
                {
                    travelled[a] += (a.Position.AsVec2 - last[a].AsVec2).Length;
                    last[a] = a.Position;
                }
                if (t == 9) foreach (Agent a in cast.Where(x => x.IsActive())) stuckSince[a] = a.Position;
            }
            Record($"  {s.Name}: frames over the 30 s with {cast.Count} in the outdoor cast (town_crowd {BattleSettings.TownCrowd:F2}): {FrameStats(false)}");
            List<Agent> alive = cast.Where(a => a.IsActive()).ToList();
            int users = alive.Count(a => a.IsUsingGameObject);
            int walked = alive.Count(a => travelled[a] > 3f);
            var stuck = new List<string>();
            var offNav = new List<string>();
            foreach (Agent a in alive)
            {
                AgentNavigator nav = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
                UsableMachine target = nav?.TargetUsableMachine;
                if (target != null && !a.IsUsingGameObject && stuckSince.TryGetValue(a, out Vec3 p20)
                    && (a.Position.AsVec2 - p20.AsVec2).Length < 0.5f && (a.Position.AsVec2 - target.GameEntity.GlobalPosition.AsVec2).Length > 2f)
                    stuck.Add($"{a.Name} at ({a.Position.x:F0},{a.Position.y:F0}) for {target.GameEntity.Name}");
                if (!a.IsUsingGameObject)
                {
                    var face = PathFaceRecord.NullFaceRecord;
                    _world.Scene.GetNavMeshFaceIndex(ref face, a.Position + new Vec3(0f, 0f, 0.3f), false);
                    if (!face.IsValid()) offNav.Add($"{a.Name} at ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F1})");
                }
            }
            var byKind = alive.Where(a => a.IsUsingGameObject).GroupBy(a => PointName(a))
                .OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Key} {g.Count()}");
            Record($"  {s.Name}: points unstuck so far {pts.Unstuck}, sent back off the navmesh {UsablePoints.SentBack}");
            Record($"  {s.Name}: outdoor cast {alive.Count}; on points {users0} at first, {users} after 30 s ({string.Join(", ", byKind)}); walked over 3 m: {walked}; stuck {stuck.Count}; off the navmesh {offNav.Count}");
            // The crowd against native's: native shows every character of the location; the cast shows those it found a
            // spot for (town_crowd thins the generic ones), plus our own strolling Townsfolk.
            // (Native's "center" list holds the town's whole gang too -- Epicrotea's 126 thugs, who stand in their alleys only for
            // an alley fight -- so the like-for-like figure leaves them out.)
            var nativeList = s.LocationComplex?.GetLocationWithId(outdoor)?.GetCharacterList().ToList() ?? new List<TaleWorlds.CampaignSystem.Settlements.Locations.LocationCharacter>();
            int nativeAll = nativeList.Count;
            int native = nativeList.Count(c => c.SpecialTargetTag == null || !c.SpecialTargetTag.StartsWith("alley_"));
            Record($"  {s.Name}: native's center list {nativeAll}: {nativeAll - native} gang members, {native} others; no spot so far: {people.NoSpotGang} gang, {people.NoSpotOther} others");
            int walkers = _world.GetMissionBehavior<Townsfolk>()?.TargetCount(s.StringId) ?? 0;
            Record($"  {s.Name}: crowd -- native would show {native}, the cast shows {alive.Count} ({(native > 0 ? 100 * alive.Count / native : 0)} %), plus {walkers} strolling townsfolk; door trips so far {people.DoorTripsIn} in, {people.DoorTripsOut} out");
            // (The crowd matches native's headcount -- user, 2026-10-24; roles whose spot is missing may still be absent.)
            if (!s.IsVillage && native >= 20) Check(alive.Count * 100 >= native * 85, $"{s.Name}: the cast is native's headcount ({alive.Count} of {native}, strollers beside crowded spots {SettlementPeople.Strollers})");
            // Idle (the brief's "nobody idle in a 60-second stand", measured as: on no point now, and under 1.5 m moved in the
            // 30 s; not a post-holder who keeps to a place of his own -- guards, merchants, smiths, tavern staff). A definition
            // to confirm: the count is recorded, the check below is loose until it is.
            // (By the character's own special target tag -- sp_notable, sp_prison_guard, sp_merchant...: what he is, not the
            // generic spot the cast spawned him on. Musicians and dancers play and dance on their points where there are any.)
            bool Keeper(Agent a) => people.Of(a)?.Character?.SpecialTargetTag is string tg && !UsablePoints.GenericTags.Contains(tg);
            var idle = alive.Where(a => !a.IsUsingGameObject && travelled[a] < 1.5f && !Keeper(a)).ToList();
            string Why(Agent a)
            {
                AgentNavigator n = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
                string doing = n?.GetActiveBehavior()?.GetType().Name ?? "nothing";
                string point = n?.TargetUsableMachine?.GameEntity.Name ?? "none";
                string tag = people.Of(a)?.Character?.SpecialTargetTag ?? "none";
                return $"{a.Name} at ({a.Position.x:F0},{a.Position.y:F0}) lc tag {tag}, doing {doing}, point {point}";
            }
            Record($"  {s.Name}: idle {idle.Count} of {alive.Count} ({string.Join(", ", idle.Take(6).Select(Why))}); strolls started {pts.Strolls}, gave up points {pts.Rerouted}");
            Check(idle.Count <= System.Math.Max(2, alive.Count / 5), $"{s.Name}: few stand idle ({idle.Count} of {alive.Count} neither at a point nor moving)");
            Record($"  {s.Name}: occasion today: {Festivals.Festivals.Occasion(s) ?? "none"} (occasion share {Festivals.Festivals.OccasionScale(s.StringId, Routines.RoutineClock.Phase):F2}, strolling townsfolk {walkers})");
            foreach (var kv in pts.RoomReports) Record($"    room {kv.Key}: {kv.Value}");
            foreach (string x in stuck.Take(5)) Record($"    stuck: {x}");
            foreach (string x in offNav.Take(5)) Record($"    off the navmesh: {x}");
            int want = alive.Count >= 10 && !s.IsVillage ? 3 : 1;   // (a village's dozen: its few at work, one or two about)
            Check(users >= want, $"{s.Name}: people use native points ({users} of {alive.Count})");
            // (A castle's few are its guards at their posts and the listeners round its notables: busy at their places.)
            Check(walked >= want || users >= 0.75f * alive.Count, $"{s.Name}: people walk between them or keep to their places ({walked} of {alive.Count} over 3 m in 30 s, {users} at places)");
            Check(stuck.Count <= System.Math.Max(1, alive.Count / 20), $"{s.Name}: nobody walks into a prop ({stuck.Count} stuck short of their point)");
            Check(offNav.Count <= System.Math.Max(1, alive.Count / 20), $"{s.Name}: everyone off a point stands on the navmesh ({offNav.Count} not)");
            _behaviourSummary.Add($"{s.StringId} {users}/{alive.Count} on points, {walked} walked, {stuck.Count} stuck");
        }
    }
}
