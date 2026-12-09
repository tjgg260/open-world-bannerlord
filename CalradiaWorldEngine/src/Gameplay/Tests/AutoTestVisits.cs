using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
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
        // ---------------------------------------------------------------- play:visitcamps

        /// <summary>
        /// play:visitcamps (party_visit_camps, ARMY_MOVEMENT 5.2b; not in "all", written 2026-11-04, not yet run). A lord's party at peace with
        /// the nearest town, 50 m out from its gate, sent in by native's own move, the player 110 m out watching (everything counts as seen
        /// from the moment it arrives, so nobody may leave the world). Read from the world: the party is in the town on the campaign; its
        /// heroes walk in to the keep; its men stay outside, in a rest by the road (a short stay); the stay run long, the rest becomes a camp
        /// with tents; then it leaves by native's move: the camp is struck, its heroes are with it again (the same agents, or out of the
        /// gate), nobody vanished in view. The frames: 15 s with the party at the gate before it goes in, 15 s with its camp up, at
        /// most +3 ms (party_camp's budget), and the camp within party_camp's prop budget (tents, fires, at most six camps).
        /// play:visitcamps_off: the switch held off, must fail (the party goes in whole, nothing camps).
        /// </summary>
        private IEnumerable<float> VisitCampsTest()
        {
            bool? pacing = RealTimePacing.Override;
            string before = BattleSettings.Raw("party_visit_camps"), arrivals = BattleSettings.Raw("party_arrivals"), witnesses = BattleSettings.Raw("party_witnesses");
            RealTimePacing.Override = true;
            Gameplay.Routines.CurfewGates.ForcedNight = false;
            BattleSettings.Override("party_visit_camps", TurnOn("party_visit_camps"));
            BattleSettings.Override("party_arrivals", "1");   // (recruits and heroes come out by the gate's way)
            BattleSettings.Override("party_witnesses", "0");
            MobileParty lord = null;
            try
            {
                foreach (float w in VisitCampsSteps(p => lord = p)) yield return w;
            }
            finally
            {
                RealTimePacing.Override = pacing;
                Gameplay.Routines.CurfewGates.ForcedNight = null;
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = false;
                if (lord != null && lord.IsActive) lord.Ai.SetDoNotMakeNewDecisions(false);
                BattleSettings.Override("party_visit_camps", before);
                BattleSettings.Override("party_arrivals", arrivals);
                BattleSettings.Override("party_witnesses", witnesses);
            }
        }

        private IEnumerable<float> VisitCampsSteps(Action<MobileParty> held)
        {
            PartyPresence pp = PartyPresence.Instance;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            AiCamps camps = AiCamps.Instance;
            if (pp == null || presence == null || camps == null) { Fail($"presence {pp != null}, settlements {presence != null}, camps {camps != null}"); yield break; }
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            Vec2 home = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - home).LengthSquared).First();
            if (!presence.GateOf(town, out Vec2 centre, out Vec2 gate)) { Fail($"{town.Name} has no gate"); yield break; }
            Vec2 outward = (gate - centre).Normalized();
            MobileParty lord = MobileParty.All
                .Where(p => p.IsActive && p.IsLordParty && p.LeaderHero != null && !p.LeaderHero.IsWounded && p != MobileParty.MainParty && p.Army == null && p.MapEvent == null &&
                            !p.IsCurrentlyAtSea && p.MemberRoster.TotalHealthyCount >= 10 && p.MapFaction != null && !p.MapFaction.IsAtWarWith(town.MapFaction) &&
                            !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(p => p.CurrentSettlement == null ? 0 : 1).ThenBy(p => (p.Position.ToVec2() - home).LengthSquared).FirstOrDefault();   // (one out on the map first: run 20261105_152632's off twin took one from inside and never saw it shown)
            if (lord == null) { Fail($"no lord's party at peace with {town.Name} and the player"); yield break; }
            held(lord);
            Hero hero = lord.LeaderHero;
            if (lord.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(lord);
            lord.Ai.SetDoNotMakeNewDecisions(true);
            lord.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            Agent me = _world.MainAgent;
            me.TeleportToPosition(Ground(gate + outward * 110f));
            yield return 6f;
            lord.Position = new CampaignVec2(LivingWorld.SceneToMap(gate + outward * 50f), true);
            lord.SetMoveModeHold();
            PartyPresence.TestIgnoreView = true;   // (shown only out of the player's view: brought in for the test)
            for (int i = 0; i < 80 && pp.ShownOf(lord) < Math.Min(8, lord.MemberRoster.TotalHealthyCount); i++) yield return 0.5f;
            Agent heroAgent = pp.MenOf(lord).FirstOrDefault(a => a.Character == hero.CharacterObject);
            Record($"  {lord.Name} ({lord.MemberRoster.TotalHealthyCount} men) at {town.Name}'s gate: {pp.ShownOf(lord)} shown, {hero.Name} {(heroAgent != null ? "among them" : "NOT shown")}");
            if (pp.ShownOf(lord) == 0 || heroAgent == null) { Fail("its men or its lord not shown"); yield break; }
            List<Agent> men = pp.MenOf(lord).Where(a => a != heroAgent).ToList();
            // The frames before: the party at the gate, its men walking.
            PartyPresence.TestIgnoreView = false;
            foreach (float w in MeasureFrames(15f)) yield return w;
            float framesBefore = _frameAvg;
            Record($"  frames, the party at the gate: {_frameStats}");

            // In, by native's own move; from here all is watched.
            PartyPresence.TestIgnoreView = false;
            PartyPresence.TestAllInView = true;
            int inView0 = pp.InViewEvents, heroesIn0 = pp.VisitHeroesIn, pitched0 = AiCamps.VisitsPitched;
            lord.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false);
            for (int i = 0; i < 60 && lord.CurrentSettlement != town; i++) yield return 0.5f;
            if (lord.CurrentSettlement != town)
            {
                // (Run 20261105_102125: 50 m from the world's gate it had not reached the campaign's gate point in 60 s. The entry is setup:
                // what the world shows of the stay is the test.)
                float off = (LivingWorld.MapToScene(town.GatePosition.ToVec2()) - gate).Length;
                Record($"  native's move did not take it in within 30 s (the campaign's gate point is {off:F0} m from the world's gate): entered by EnterSettlementAction");
                EnterSettlementAction.ApplyForParty(lord, town);
                yield return 1f;
            }
            Check(lord.CurrentSettlement == town, $"{lord.Name} is in {town.Name} on the campaign");
            yield return 20f;
            // (He walks to the keep at a walk: run 20261105_124801 had him 10 m short of the gate at 20 s. Up to 40 s more for him to pass it.)
            for (int i = 0; i < 80 && heroAgent.IsActive() && (heroAgent.Position.AsVec2 - centre).Length >= (gate - centre).Length; i++) yield return 0.5f;
            AiCamps.Site site = camps.VisitSiteRaw(lord);
            List<Agent> up = men.Where(a => a.IsActive()).ToList();
            float fromGate = heroAgent.IsActive() ? (heroAgent.Position.AsVec2 - gate).Length : -1f;
            bool heroInside = heroAgent.IsActive() && (heroAgent.Position.AsVec2 - centre).Length < (gate - centre).Length;
            Vec2 campMiddle = site != null ? site.Centre : Vec2.Invalid;
            float spread = site != null && up.Count > 0 ? up.Average(a => (a.Position.AsVec2 - campMiddle).Length) : -1f;
            Record($"  20 s in: {(site == null ? "no camp" : site.Rest ? "a rest by the road" : $"a camp, {site.Tents} tents")} ({AiCamps.VisitsPitched - pitched0} pitched); {hero.Name} {(heroInside ? "inside the gate" : "outside")}, " +
                   $"{fromGate:F0} m from the gate; {pp.VisitHeroesIn - heroesIn0} heroes sent in; {up.Count} of {men.Count} men still here, {spread:F0} m from the camp's middle on average; {pp.ShownOf(lord)} shown");
            Check(site != null && site.Visit && site.Rest, "a short stay: the men rest by the road outside the gate (no tents)");
            Check(pp.VisitHeroesIn > heroesIn0 && heroInside, $"{hero.Name} walked in through the gate");
            Check(up.Count * 10 >= men.Count * 8 && spread >= 0f && spread < 40f, $"the men stay outside, in the camp ({up.Count} of {men.Count}, {spread:F0} m from its middle)");

            // The stay runs long: tents.
            int upgraded0 = AiCamps.VisitsUpgraded;
            AiCamps.TestAgeStay(lord, BattleSettings.PartyVisitRestHours + 0.5);
            for (int i = 0; i < 20 && AiCamps.VisitsUpgraded == upgraded0; i++) yield return 0.5f;
            AiCamps.Site camp = camps.VisitSiteRaw(lord);
            Check(AiCamps.VisitsUpgraded > upgraded0 && camp != null && !camp.Rest && camp.Tents > 0, $"the stay run long, the rest becomes a camp ({camp?.Tents ?? 0} tents planned, {camp?.Fires.Count ?? 0} fires)");
            // (The props go in only where the camera does not see: for this stretch nothing counts as seen.)
            PartyPresence.TestAllInView = false;
            PartyPresence.TestIgnoreView = true;
            yield return 15f;
            PartyPresence.TestIgnoreView = false;
            PartyPresence.TestAllInView = true;
            Record($"  the camp: {(camp == null ? "none" : $"{camp.Placed.Count} props up, {camp.ToPlace.Count} to come, {camp.Posed.Count} men sitting or on watch")}");
            Check(camp != null && camp.Placed.Count > 0, "its tents and fires went up");
            Check(camp != null && camp.Tents <= BattleSettings.PartyCampTents && camp.Fires.Count <= BattleSettings.PartyCampFires && camps.Standing <= AiCampsBehavior.MaxHeld,
                  $"within party_camp's prop budget: {camp?.Tents ?? 0} of at most {BattleSettings.PartyCampTents} tents, {camp?.Fires.Count ?? 0} of {BattleSettings.PartyCampFires} fires, {camps.Standing} of {AiCampsBehavior.MaxHeld} camps standing");
            // The frames with its camp up.
            foreach (float w in MeasureFrames(15f)) yield return w;
            Record($"  frames, its camp up: {_frameStats}");
            Check(_frameAvg - framesBefore <= 3f, $"the camp costs at most 3 ms a frame ({framesBefore:F1} -> {_frameAvg:F1} ms)");
            // Where the cost goes (the user, 2026-11-07: "Fix the frame cost"; 5.1-5.5 ms in runs 20261106_220110 and 220940): 10 s
            // each with the camp's fires hidden, then every prop it placed hidden, against the whole camp, with its men as they are.
            if (camp != null)
            {
                float whole = _frameAvg;
                int shown = pp.ShownOf(lord);
                var fireEnts = camp.Placed.Where(p => p.Entity != null && camp.Fires.Any(f => (f - p.At.AsVec2).Length < 1f)).Select(p => p.Entity).ToList();
                var propEnts = camp.Placed.Where(p => p.Entity != null && !fireEnts.Contains(p.Entity)).Select(p => p.Entity).ToList();
                foreach (GameEntity e in fireEnts) e.SetVisibilityExcludeParents(false);
                foreach (float w in MeasureFrames(10f)) yield return w;
                float noFires = _frameAvg;
                foreach (GameEntity e in propEnts) e.SetVisibilityExcludeParents(false);
                foreach (float w in MeasureFrames(10f)) yield return w;
                float noProps = _frameAvg;
                foreach (GameEntity e in fireEnts.Concat(propEnts)) e.SetVisibilityExcludeParents(true);
                Record($"  the camp's cost by part: before {framesBefore:F1} ms ({lord.MemberRoster.TotalHealthyCount} men then), the whole camp {whole:F1} ({shown} shown); " +
                       $"its {fireEnts.Count} fires hidden {noFires:F1}; its other {propEnts.Count} props hidden too {noProps:F1}");
            }

            // Out, by native's own move: the camp struck, the lord with his men again.
            int struck0 = AiCamps.SitesStruck;
            if (lord.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(lord);
            lord.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(gate + outward * 500f), true), MobileParty.NavigationType.Default);
            for (int i = 0; i < 40 && camps.VisitSiteOf(lord) != null; i++) yield return 0.5f;
            // Everything still counts as seen: he can only come back by the gate's way (party_arrivals). Up to 30 s.
            int departures0 = pp.DeparturesFromGate;
            for (int i = 0; i < 60 && !pp.MenOf(lord).Any(a => a.Character == hero.CharacterObject); i++) yield return 0.5f;
            bool outByGate = pp.MenOf(lord).Any(a => a.Character == hero.CharacterObject);
            // (He comes back either as he was, still about inside in view -- his own again -- or, gone unseen, out of the gate's way: both are right.)
            Record($"  {hero.Name} {(outByGate ? "back with his men" : "not back")} while all was seen; {pp.DeparturesFromGate - departures0} out by the gate's way");
            Check(outByGate, $"{hero.Name} came back to his men while all was seen (his own again, or by the gate)");
            if (!outByGate)
            {
                // (Not by the gate: let him come unseen, so the rest is still read.)
                PartyPresence.TestAllInView = false;
                PartyPresence.TestIgnoreView = true;
                for (int i = 0; i < 20 && !pp.MenOf(lord).Any(a => a.Character == hero.CharacterObject); i++) yield return 0.5f;
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = true;
            }
            yield return 2f;
            bool heroBack = pp.MenOf(lord).Any(a => a.Character == hero.CharacterObject);
            Record($"  leaving: camp {(camps.VisitSiteOf(lord) == null ? "being struck" : "STILL UP")}, {hero.Name} {(heroBack ? "with his men" : "not shown")}, " +
                   $"{pp.MenOf(lord).Count(a => a.Character == hero.CharacterObject)} of him shown; {pp.DeparturesFromGate} out by the gate in all; {pp.InViewEvents - inView0} vanished in view");
            Check(camps.VisitSiteOf(lord) == null, "leaving, the camp is struck (its men to the column)");
            Check(heroBack && pp.MenOf(lord).Count(a => a.Character == hero.CharacterObject) == 1, $"{hero.Name} is with his men again, once");
            Check(pp.InViewEvents == inView0, $"nobody vanished in view ({pp.InViewEvents - inView0})");
            // Its props go once unseen.
            PartyPresence.TestAllInView = false;
            PartyPresence.TestIgnoreView = true;
            for (int i = 0; i < 40 && camps.VisitSiteRaw(lord) != null; i++) yield return 0.5f;
            PartyPresence.TestIgnoreView = false;
            Check(camps.VisitSiteRaw(lord) == null, $"its tents and fires are gone, unseen ({AiCamps.SitesStruck - struck0} struck)");
            Check(WorldRunning(), "world running");
        }
    }
}
