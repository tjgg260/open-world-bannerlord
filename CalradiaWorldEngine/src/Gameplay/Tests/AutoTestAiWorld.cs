using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Roads;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- the _off words

        /// <summary>Switches the running word holds off where its steps turn them on (the _off words: closein_off, arrivals_off,
        /// roadsnap_off, pursuit_off). The same steps and checks run with the system absent, and must fail: a check that passes
        /// with its switch off proves nothing about the switch. Cleared before every word.</summary>
        private static readonly HashSet<string> HeldOff = new HashSet<string>();

        /// <summary>The value a test turns a switch on with: "1", or "0" while the word holds it off (said once in the log).</summary>
        private string TurnOn(string key)
        {
            if (!HeldOff.Contains(key)) return "1";
            Record($"  ({key} HELD OFF for this word: the checks below are meant to fail)");
            return "0";
        }

        /// <summary>Live switches the running word sets for itself (the user's battle_settings.txt has everything on, 2026-11-04): a
        /// system that would spoil the test's premise is set for the word only and put back after it. Never through a run's
        /// battle_settings.txt: run_autotest deletes its run files, and the user's own file with them.</summary>
        private static readonly Dictionary<string, string> Pinned = new Dictionary<string, string>();

        private void Pin(string key, string value)
        {
            if (!Pinned.ContainsKey(key)) Pinned[key] = BattleSettings.Raw(key);
            BattleSettings.Override(key, value);
            Record($"  ({key}={value} for this word; {Pinned[key] ?? "unset"} as launched)");
        }

        /// <summary>Puts back what the word pinned (after every word, and before the next one in case a word died part-way).</summary>
        private void Unpin()
        {
            foreach (KeyValuePair<string, string> kv in Pinned) BattleSettings.Override(kv.Key, kv.Value);
            Pinned.Clear();
        }

        // ---------------------------------------------------------------- play:closein

        /// <summary>
        /// play:closein (OpenWorldBattles.CloseStep; not in "all", sets fight_close_in for its run; written 2026-11-01, not yet run). The
        /// logged case: men of a bandit party without formations 25 m from a player who stands still. Both ways, switch off then on: how
        /// many are in their reach (ReachOf: a thrower's stones count) second by second, and how many stand out of it with a target.
        /// Then a battle between two other parties the world shows: how many of its men are in reach of a foe after 25 s, both ways;
        /// and with the switch on its end: the beaten run, the winners walk on, nobody fades in view.
        /// </summary>
        private IEnumerable<float> CloseInTest()
        {
            bool? pacing = RealTimePacing.Override;
            // (A general would put the enemy in formations, and close-in leaves formation men to their orders: the premise is men without.)
            Pin("enemy_formations", "0"); Pin("party_witnesses", "0");
            string before = BattleSettings.Raw("fight_close_in");
            RealTimePacing.Override = true;
            try
            {
                foreach (float w in CloseInPlayerFight(false)) yield return w;
                foreach (float w in CloseInPlayerFight(true)) yield return w;
                foreach (float w in CloseInShown(false)) yield return w;
                foreach (float w in CloseInShown(true)) yield return w;
            }
            finally
            {
                RealTimePacing.Override = pacing;
                PartyPresence.TestAllInView = false;
                BattleSettings.Override("fight_close_in", before);
            }
        }

        /// <summary>A man's ground speed, a rider's his horse's.</summary>
        private static float MenSpeed(Agent a) => (a.MountAgent ?? a).Velocity.AsVec2.Length;

        /// <summary>Metres to the nearest active man of those (none: a very long way).</summary>
        private static float NearestOf(Agent a, IEnumerable<Agent> others)
        {
            float best = float.MaxValue;
            foreach (Agent o in others)
            {
                if (o == a || !o.IsActive()) continue;
                best = Math.Min(best, (o.Position - a.Position).Length);
            }
            return best;
        }

        private IEnumerable<float> CloseInPlayerFight(bool on)
        {
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            BattleSettings.Override("fight_close_in", on ? TurnOn("fight_close_in") : "0");
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            MobileParty bandits = BringBandits(12);
            Agent me = _world.MainAgent;
            if (battles == null || bandits == null || me == null) { Fail($"battles {battles != null}, bandits {bandits != null}, player {me != null}"); yield break; }
            int starts0 = OpenWorldBattles.CloseStarts, closed0 = OpenWorldBattles.KeepCloseIns, blows0 = OpenWorldBattles.BlowsOnPlayer;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            me.Controller = AgentControllerType.None;   // (he stands: what comes to him is the test)
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"switch {(on ? "on" : "off")}: in-place battle with {bandits.Name} started");
            if (!OpenWorldCampaignContext.InPlayerFight) { me.Controller = AgentControllerType.Player; yield break; }
            yield return 3f;   // (the enemy comes up)
            List<Agent> enemies = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Team == battles.EnemyTeam).ToList();
            int k = 0;
            foreach (Agent a in enemies)
            {
                float angle = k++ * MathF.TwoPI / Math.Max(1, enemies.Count);
                a.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2(MathF.Cos(angle), MathF.Sin(angle)) * 25f));
            }
            float allInReach = -1f;
            string line = "";
            int standing = 0, inReach = 0, live = 0;
            for (int t = 1; t <= 25 && OpenWorldCampaignContext.InPlayerFight; t++)
            {
                yield return 1f;
                List<Agent> up = enemies.Where(a => a.IsActive() && !a.IsRunningAway).ToList();
                List<Agent> ours = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Team == _world.PlayerTeam).ToList();   // (the player, and any men he has)
                live = up.Count;
                inReach = up.Count(a => NearestOf(a, ours) <= OpenWorldBattles.ReachOf(a) + 1f);
                standing = up.Count(a => NearestOf(a, ours) > OpenWorldBattles.ReachOf(a) + 1f && MenSpeed(a) < 0.5f);
                if (allInReach < 0f && live > 0 && inReach * 10 >= live * 7) allInReach = t;
                if (t % 5 == 0) line += $"{t} s: {inReach}/{live} in reach, {standing} standing out of it; ";
            }
            Record($"  switch {(on ? "on" : "off")}, {enemies.Count} men set 25 m out: {line}");
            Record($"  switch {(on ? "on" : "off")}: 70 % in reach at {(allInReach < 0f ? "never in 25 s" : allInReach + " s")}; first blow at {OpenWorldBattles.FirstBlowAt:F1} s of the fight, " +
                   $"{OpenWorldBattles.BlowsOnPlayer - blows0} blows on the player, {OpenWorldBattles.CloseStarts - starts0} walked in, {OpenWorldBattles.CloseLegs} new legs in all, {OpenWorldBattles.KeepCloseIns - closed0} stall close-ins");
            if (on)
            {
                Check(allInReach > 0f && allInReach <= 20f, $"70 % of the men in reach within 20 s ({allInReach:F0} s)");
                Check(live == 0 || standing * 5 <= live, $"at the end at most a fifth stand out of reach ({standing} of {live})");
                Check(OpenWorldBattles.KeepCloseIns == closed0, "the 40 s stall rule was not needed");
            }
            foreach (Agent a in _world.Agents.Where(IsFoeOfPlayer).ToList()) KillSafe(a);
            for (int i = 0; i < 40 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                yield return 0.5f;
                foreach (Agent a in _world.Agents.Where(IsFoeOfPlayer).ToList()) KillSafe(a);
            }
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            me = _world.MainAgent;
            if (me != null && me.IsActive())
            {
                me.Controller = AgentControllerType.Player;
                me.SetMortalityState(Agent.MortalityState.Mortal);
            }
            Check(!OpenWorldCampaignContext.InPlayerFight && WorldRunning(), $"switch {(on ? "on" : "off")}: the fight cleared ({string.Join("; ", seen)})");
        }

        private IEnumerable<float> CloseInShown(bool on)
        {
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            BattleSettings.Override("fight_close_in", on ? TurnOn("fight_close_in") : "0");
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            PartyPresence pp = PartyPresence.Instance;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty raiders = BringBandits(30);
            MobileParty victims = MobileParty.All
                .Where(p => p.IsActive && p != MobileParty.MainParty && (p.IsVillager || p.IsCaravan) && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.Army == null
                            && p.MapFaction != null && !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (battles == null || pp == null || raiders == null || victims == null) { Fail($"battles {battles != null}, presence {pp != null}, raiders {raiders != null}, victims {victims != null}"); yield break; }
            // The victims topped up to the raiders' size, so both rounds fight 30 against 30 (run 20261108_174232: off fell on 15
            // villagers, on on a caravan of ~8, and 30 bandits round 8 guards can't be half in reach whatever the switch does).
            int want = raiders.MemberRoster.TotalManCount;
            if (victims.MemberRoster.TotalManCount < want)
                victims.MemberRoster.AddToCounts(victims.MemberRoster.GetTroopRoster().First().Character, want - victims.MemberRoster.TotalManCount);
            float unit = 1f / RealTimePacing.MetersPerMapUnit;
            Vec2 at = here + new Vec2(60f, 60f) * unit;
            raiders.Position = new CampaignVec2(at, true);
            victims.Position = new CampaignVec2(at + new Vec2(1f, 0f) * unit, true);
            victims.Ai.SetDoNotMakeNewDecisions(true);
            victims.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            StartBattleAction.Apply(raiders.Party, victims.Party);
            MapEvent ev = raiders.MapEvent;
            List<Agent> men = new List<Agent>();
            for (int i = 0; i < 40 && men.Count < 8 && ev != null; i++)
            {
                yield return 0.5f;
                men = _world.Agents.Where(a => a.IsActive() && battles.ShownEventOf(a) == ev).ToList();
            }
            Check(ev != null && men.Count > 0, $"switch {(on ? "on" : "off")}: {raiders.Name} fall on {victims.Name} ~85 m from the player: {men.Count} men shown");
            if (ev == null || men.Count == 0) yield break;
            yield return 25f;
            men = _world.Agents.Where(a => a.IsActive() && battles.ShownEventOf(a) == ev).ToList();
            int contact = men.Count(a => a.Team != null && NearestOf(a, men.Where(o => o.Team != a.Team)) <= OpenWorldBattles.ReachOf(a) + 1f);
            int still = men.Count(a => MenSpeed(a) < 0.5f && a.Team != null && NearestOf(a, men.Where(o => o.Team != a.Team)) > OpenWorldBattles.ReachOf(a) + 1f);
            Record($"  switch {(on ? "on" : "off")}, shown battle after 25 s: {men.Count} men up, {contact} in reach of a foe, {still} standing out of reach; {string.Join("; ", battles.Report())}");
            if (!on)
            {
                // Out of sight, so the next round starts clean; the campaign settles it.
                _world.MainAgent.TeleportToPosition(Ground(_world.MainAgent.Position.AsVec2 + new Vec2(-900f, -900f)));
                for (int i = 0; i < 20 && battles.ShownEventOf(men.FirstOrDefault(a => a.IsActive())) == ev; i++) yield return 0.5f;
                yield break;
            }
            Check(contact * 2 >= men.Count, $"half of the men in reach of a foe after 25 s ({contact} of {men.Count})");
            Check(still * 5 <= men.Count, $"at most a fifth stand out of reach ({still} of {men.Count})");

            // Its end, all of it counted as seen.
            int ran0 = OpenWorldBattles.ShownRan, walked0 = OpenWorldBattles.ShownWalkedOn, faded0 = OpenWorldBattles.ShownFadedInView;
            PartyPresence.TestAllInView = true;
            for (int i = 0; i < 480 && OpenWorldBattles.ShownRan == ran0 && OpenWorldBattles.ShownWalkedOn == walked0 && !ev.IsFinalized; i++) yield return 0.5f;
            yield return 3f;
            int ran = OpenWorldBattles.ShownRan - ran0, walked = OpenWorldBattles.ShownWalkedOn - walked0;
            List<Agent> stayed = men.Where(a => a.IsActive()).ToList();
            Record($"  the end: {ev.BattleState}, {ran} ran, {walked} walked on, {stayed.Count} of the last {men.Count} still in the world 3 s on, {stayed.Count(a => a.IsRunningAway)} running; {battles.LeavingField} leaving the field");
            Check(ran + walked > 0, "the battle ended with men left to run or walk on");
            Check(stayed.Count > 0 && OpenWorldBattles.ShownFadedInView == faded0, "nobody faded in view at its end");
            PartyPresence.TestAllInView = false;
            for (int i = 0; i < 12 && (battles.LeavingField > 0 || pp.LeavingNow > 0); i++) yield return 1f;
            Record($"  unwatched: {battles.LeavingField} leaving the field, {pp.LeavingNow} walking off");
            Check(battles.LeavingField == 0, "the beaten are gone once unseen");
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- play:arrivals

        /// <summary>
        /// play:arrivals (PartyPresence.Arrivals; not in "all", sets party_arrivals for its run; written 2026-11-01, not yet run). A caravan of
        /// a realm at peace with the town, 50 m out from its gate, sent in with the player looking on: its men stop at the gate
        /// with the switch off, walk past it towards the market with it on, and nobody vanishes in view. Then the caravan leaves
        /// while all is in view: its men come out of the gate one at a time and reach their column. By day (curfew forced off).
        /// </summary>
        private IEnumerable<float> ArrivalsTest()
        {
            bool? pacing = RealTimePacing.Override;
            Pin("party_column", "0"); Pin("party_camp", "0"); Pin("party_road_snap", "0");   // (one walk to the gate, as written)
            string before = BattleSettings.Raw("party_arrivals");
            RealTimePacing.Override = true;
            Gameplay.Routines.CurfewGates.ForcedNight = false;
            try
            {
                foreach (float w in ArrivalsSteps()) yield return w;
            }
            finally
            {
                RealTimePacing.Override = pacing;
                Gameplay.Routines.CurfewGates.ForcedNight = null;
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = false;
                BattleSettings.Override("party_arrivals", before);
            }
        }

        private IEnumerable<float> ArrivalsSteps()
        {
            PartyPresence pp = PartyPresence.Instance;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            if (pp == null || presence == null) { Fail("party presence or settlement presence MISSING"); yield break; }
            Vec2 home = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - home).LengthSquared).First();
            if (!presence.GateOf(town, out Vec2 centre, out Vec2 gate)) { Fail($"{town.Name} has no gate"); yield break; }
            Vec2 outward = (gate - centre).Normalized();
            float span = (gate - centre).Length;
            // The campaign enters a party at the town's own gate position, which need not be the world's gate: at Sargot it stands 112 m
            // further out (run 20261108_134050 set the caravan 50 m out from the world's gate, 62 m inside the campaign's, and it never
            // went in). Staged from the campaign's gate, on a face a land party may walk.
            Vec2 campGate = LivingWorld.MapToScene(town.GatePosition.ToVec2());
            Vec2 campOut = (campGate - centre).LengthSquared > 1f ? (campGate - centre).Normalized() : outward;
            Record($"  {town.Name}: gate {span:F0} m from its centre; the campaign's gate {(campGate - gate).Length:F0} m from it, {(campGate - centre).Length:F0} m from the centre");
            Vec2 stage = Vec2.Invalid;
            foreach (float d in new[] { 50f, 70f, 90f, 120f, 160f })
            {
                var at = new CampaignVec2(LivingWorld.SceneToMap(campGate + campOut * d), true);
                if (at.IsValid() && Campaign.Current.Models.PartyNavigationModel.IsTerrainTypeValidForNavigationType(Campaign.Current.MapSceneWrapper.GetFaceTerrainType(at.Face), MobileParty.NavigationType.Default))
                {
                    stage = campGate + campOut * d;
                    break;
                }
            }
            if (!stage.IsValid) { Fail($"no walkable campaign ground 50-160 m out from {town.Name}'s campaign gate"); yield break; }
            Record($"  the party is set down {(stage - campGate).Length:F0} m out from the campaign's gate");
            MobileParty party = MobileParty.All
                .Where(p => p.IsActive && (p.IsCaravan || p.IsVillager) && p.MapEvent == null && p.Army == null && !p.IsCurrentlyAtSea && p.MapFaction != null && !p.MapFaction.IsAtWarWith(town.MapFaction))
                .OrderBy(p => p.IsCaravan ? 0 : 1).ThenBy(p => (p.Position.ToVec2() - home).LengthSquared).FirstOrDefault();
            if (party == null) { Fail("no caravan or villagers at peace with the town"); yield break; }
            if (party.MemberRoster.TotalHealthyCount < 8) party.MemberRoster.AddToCounts(party.MemberRoster.GetTroopRoster().First(e => !e.Character.IsHero).Character, 8);
            party.Ai.SetDoNotMakeNewDecisions(true);
            party.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            Agent me = _world.MainAgent;
            // (Beside the way in, between the campaign's gate and the world's: the men walk past him.)
            Vec2 side = campOut.RightVec();
            me.TeleportToPosition(Ground((gate + campGate) * 0.5f + side * 25f));
            yield return 8f;
            foreach (string mode in new[] { "0", "1" })
            {
                BattleSettings.Override("party_arrivals", mode == "1" ? TurnOn("party_arrivals") : mode);
                if (party.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(party);
                party.Position = new CampaignVec2(LivingWorld.SceneToMap(stage), true);
                party.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false);
                PartyPresence.TestIgnoreView = true;   // (men are shown only out of the player's view: brought in for the test)
                PartyPresence.TestAllInView = false;
                for (int i = 0; i < 40 && pp.ShownOf(party) < Math.Min(5, party.MemberRoster.TotalHealthyCount); i++) yield return 0.5f;
                List<Agent> men = pp.MenOf(party).ToList();
                Record($"  party_arrivals={mode}: {party.Name} (a {(party.IsCaravan ? "caravan" : "village party")}) shown with {men.Count} men, {party.CurrentSettlement?.Name.ToString() ?? "outside"}");
                if (men.Count == 0) { Fail("its men were not shown"); yield break; }
                // From here all of it is watched: nothing may vanish.
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = true;
                int inView0 = pp.InViewEvents, sent0 = pp.ArrivalsSent, there0 = pp.ArrivalsThere;
                for (int i = 0; i < 180 && party.CurrentSettlement != town; i++) yield return 0.5f;
                if (party.CurrentSettlement != town)
                    Record($"  party_arrivals={mode}: on the campaign {(LivingWorld.MapToScene(party.Position.ToVec2()) - campGate).Length:F0} m from the gate, position {(party.Position.IsValid() ? "valid" : "INVALID")}, " +
                           $"moving {party.IsMoving}, {party.DefaultBehavior} to {party.TargetSettlement?.Name.ToString() ?? "none"}, in {party.CurrentSettlement?.Name.ToString() ?? "no settlement"}");
                Check(party.CurrentSettlement == town, $"party_arrivals={mode}: the party is in {town.Name} on the campaign");
                float reached = 0f;
                int past = 0;
                // (From the campaign's gate to the world's is 112 m more at Sargot: up to 150 s.)
                for (int t = 0; t < 150; t += 2)
                {
                    yield return 2f;
                    List<Agent> up = men.Where(a => a.IsActive()).ToList();
                    past = Math.Max(past, up.Count(a => (a.Position.AsVec2 - centre).Length < span - 5f));
                    if (up.Count > 0) reached = Math.Max(reached, span - up.Min(a => (a.Position.AsVec2 - centre).Length));
                    if (mode == "1" && pp.ArrivalsThere - there0 >= Math.Max(1, up.Count / 2)) break;
                }
                List<Agent> still = men.Where(a => a.IsActive()).ToList();
                Record($"  party_arrivals={mode}: {past} of {men.Count} men past the gate at most, deepest {reached:F0} m inside it; {pp.ArrivalsSent - sent0} sent on, {pp.ArrivalsThere - there0} at the middle; " +
                       $"{still.Count} still in the world, {still.Count(a => MenSpeed(a) < 0.5f)} standing; {pp.InViewEvents - inView0} vanished in view");
                Check(pp.InViewEvents == inView0, $"party_arrivals={mode}: nobody vanished in view");
                if (mode == "1")
                {
                    Check(past * 2 >= men.Count, $"at least half of its men went past the gate ({past} of {men.Count})");
                    Check(pp.ArrivalsSent > sent0, "the way through the gate was found");
                }
                else Check(past * 4 <= men.Count, $"with the switch off they stop at the gate ({past} of {men.Count} past it)");
                // Those watched go, for the next round.
                PartyPresence.TestAllInView = false;
                PartyPresence.TestIgnoreView = true;
                for (int i = 0; i < 10 && pp.LeavingNow > 0; i++) yield return 0.5f;
            }

            // Out through the gate, in full view: the party's men appear only by the gate's way.
            int departures0 = pp.DeparturesFromGate;
            PartyPresence.TestIgnoreView = false;
            PartyPresence.TestAllInView = true;
            if (party.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(party);
            party.Position = town.GatePosition;   // (where the campaign lets a party out; the world's gate is not campaign ground at Sargot)
            party.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(campGate + campOut * 400f), true), MobileParty.NavigationType.Default);
            for (int i = 0; i < 60 && pp.DeparturesFromGate - departures0 < 3; i++) yield return 0.5f;
            List<Agent> out0 = pp.MenOf(party).ToList();
            float firstInside = out0.Count > 0 ? out0.Min(a => (a.Position.AsVec2 - centre).Length) : -1f;
            Record($"  coming out: {pp.DeparturesFromGate - departures0} men by the gate's way, nearest the centre {firstInside:F0} m (the gate {span:F0} m), {pp.Deferred} deferred in all");
            Check(pp.DeparturesFromGate > departures0, "its men come out through the gate");
            yield return 40f;
            List<Agent> out1 = pp.MenOf(party).ToList();
            Vec2 head = LivingWorld.MapToScene(party.Position.ToVec2());
            float trailing = out1.Count > 0 ? out1.Average(a => (a.Position.AsVec2 - head).Length) : -1f;
            int outside = out1.Count(a => (a.Position.AsVec2 - centre).Length > span);
            Record($"  40 s on: {out1.Count} men shown, {outside} past the gate on the way out, {trailing:F0} m from the party on average; {pp.CatchUps} catch-ups in all");
            Check(outside > 0, "they walked out of the gate");
            party.Ai.SetDoNotMakeNewDecisions(false);
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- play:roadsnap

        /// <summary>
        /// play:roadsnap (PartyPresence.RoadSnap; not in "all", sets party_road_snap for its run; written 2026-11-01, not yet run). A party
        /// sent to a far town has a road route; it is put on the chord of its path that stands farthest from the road, with the player
        /// beside it. Switch off: how far its men walk from the road. Switch on: they are on the road, with the campaign position still
        /// off it, nobody running or caught up for it. First the census the routing's own numbers give at the shipping
        /// roads_ai_slack: how many AI trips take a road at all. The staged party's own route needs roads_ai_slack raised for the run.
        /// </summary>
        private IEnumerable<float> RoadSnapTest()
        {
            bool? pacing = RealTimePacing.Override;
            Pin("party_column", "0"); Pin("party_camp", "0");   // (the march order lays a column its own way)
            string before = BattleSettings.Raw("party_road_snap"), slackBefore = BattleSettings.Raw("roads_ai_slack");
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in RoadSnapSteps()) yield return w;
            }
            finally
            {
                RealTimePacing.Override = pacing;
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("party_road_snap", before);
                BattleSettings.Override("roads_ai_slack", slackBefore);
            }
        }

        /// <summary>Metres from a scene point to the nearest road (a far value: none near).</summary>
        private static float OffRoad(RoadNetwork net, Vec2 at) => net.NearestRoad(at, 300f, out _, out _, out float d) ? d : 999f;

        private IEnumerable<float> RoadSnapSteps()
        {
            PartyPresence pp = PartyPresence.Instance;
            RoadNetwork net = RoadNetwork.Current;
            if (pp == null || net == null || !RoadRouting.On) { Fail($"presence {pp != null}, roads {net != null}, roads_ai {RoadRouting.On}"); yield break; }
            BattleSettings.Override("party_road_snap", "0");
            Vec2 home = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            // The census, at the slack the game ships with: what the whole map's AI has chosen so far.
            List<MobileParty> movers = MobileParty.All.Where(p => p.IsActive && p != MobileParty.MainParty && p.IsMoving && !p.IsCurrentlyAtSea && p.AttachedTo == null).ToList();
            int routedNow = movers.Count(p => RoadRouting.OnRoadRoute.Contains(p));
            int nearRoad = movers.Count(p => OffRoad(net, LivingWorld.MapToScene(p.Position.ToVec2())) <= 40f);
            Record($"  census at roads_ai_slack={BattleSettings.RoadsAiSlack}, campaign {CampaignTime.Now}: {movers.Count} land parties moving, {routedNow} on a road route, {nearRoad} within 40 m of a road; {RoadRouting.Report()}");
            MobileParty party = null;
            int chord = -1;
            float drift = 0f;
            Vec2 place = Vec2.Invalid;
            // First choice, nothing staged: a party the AI itself has on a road route at the shipping slack, now walking a chord of its
            // path that stands off the road (the player is brought to it, the party is left as it is).
            MobileParty natural = movers.Where(p => RoadRouting.OnRoadRoute.Contains(p) && p.MapEvent == null && p.Army == null && p.Path != null && p.Path.Size >= 2)
                .Select(p => (P: p, Off: OffRoad(net, LivingWorld.MapToScene(p.Position.ToVec2())), D: (LivingWorld.MapToScene(p.Position.ToVec2()) - home).Length))
                .Where(x => x.Off >= 15f && x.Off < 100f && x.D < 30000f).OrderBy(x => x.D).Select(x => x.P).FirstOrDefault();
            if (natural != null)
            {
                party = natural;
                place = LivingWorld.MapToScene(natural.Position.ToVec2());
                drift = OffRoad(net, place);
                chord = Math.Max(0, Math.Min(natural.Path.Size - 2, natural.PathBegin - 1));
                party.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
                Record($"  {party.Name}: on a road route of its own at the shipping slack, {drift:F0} m off the road where it walks now ({(home - place).Length:F0} m from home) -- nothing staged");
            }
            else
            {
                Record("  no party on a road route of its own walks off the road within 30 km: one staged (roads_ai_slack 3 for the run, its path's farthest chord)");
                BattleSettings.Override("roads_ai_slack", "3");
                yield return 1f;
            }
            // Else a far trip: its path has to simplify the road hard. The trips the routing itself says take the road at the run's slack
            // (RoadRouting.Explain, against the straight line), the farthest first, a few parties' towns 4-30 km off; why the others do not
            // is counted. (Run 20261108_134050 sent six parties to the farthest town, Baltakhand: none had a road route, and nothing said why.)
            var trips = new List<(MobileParty P, Settlement To, string Why)>();
            var refused = new Dictionary<string, int>();
            if (natural == null)
            {
                var near = MobileParty.All
                    .Where(p => p.IsActive && (p.IsCaravan || p.IsLordParty) && p != MobileParty.MainParty && p.MapEvent == null && p.Army == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea)
                    .OrderBy(p => (LivingWorld.MapToScene(p.Position.ToVec2()) - home).LengthSquared).Take(6).ToList();
                foreach (MobileParty p in near)
                {
                    Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
                    var towns = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(p.MapFaction))
                        .Select(s => (S: s, D: (LivingWorld.MapToScene(s.GatePosition.ToVec2()) - at).Length)).Where(x => x.D > 4000f && x.D < 30000f)
                        .OrderByDescending(x => x.D).Take(8).ToList();
                    foreach (var t in towns)
                    {
                        if (RoadRouting.Explain(p, t.S.GatePosition.ToVec2(), 3f, out string why)) trips.Add((p, t.S, why));
                        else
                        {
                            string reason = why.Split(':')[0].Trim();
                            refused[reason] = refused.TryGetValue(reason, out int n) ? n + 1 : 1;
                            if (refused[reason] == 1) Record($"    ({p.Name} to {t.S.Name}, {t.D / 1000f:F1} km: {why})");   // (each reason's first case in full)
                        }
                    }
                }
                Record($"  {trips.Count} trips of {trips.Count + refused.Values.Sum()} take the road at x3 by the routing's own reckoning; the others: " +
                       (refused.Count == 0 ? "none" : string.Join(", ", refused.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Value} {kv.Key}"))));
            }
            var tried = new HashSet<MobileParty>();
            foreach (var trip in trips)
            {
                MobileParty p = trip.P;
                Settlement far = trip.To;
                if (!tried.Add(p) || tried.Count > 5) continue;   // (one trip a party, its farthest: five parties at most)
                Record($"  {p.Name} to {far.Name}: {trip.Why}");
                p.Ai.SetDoNotMakeNewDecisions(true);
                p.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
                p.SetMoveGoToSettlement(far, MobileParty.NavigationType.Default, false);
                for (int i = 0; i < 16 && !RoadRouting.OnRoadRoute.Contains(p); i++)
                {
                    yield return 0.5f;
                    if (i % 4 == 3) p.RecalculateLongTermPath();   // (the pair's road leg has been built by now: the road this time)
                }
                if (!RoadRouting.OnRoadRoute.Contains(p) || p.Path == null || p.Path.Size < 4)
                {
                    Record($"  {p.Name} to {far.Name}: no road route ({RoadRouting.Report()})");
                    p.Ai.SetDoNotMakeNewDecisions(false);
                    continue;
                }
                for (int i = 0; i + 1 < p.Path.Size; i++)
                {
                    Vec2 a = LivingWorld.MapToScene(p.Path.PathPoints[i]), b = LivingWorld.MapToScene(p.Path.PathPoints[i + 1]);
                    if ((b - a).Length < 300f) continue;
                    Vec2 third = a + (b - a) * 0.33f;
                    float d = OffRoad(net, third);
                    if (d > drift && d < 100f) { drift = d; chord = i; place = third; party = p; }
                }
                Record($"  {p.Name} to {far.Name}: {p.Path.Size} path corners; farthest chord so far {drift:F0} m off the road");
                if (party != p) p.Ai.SetDoNotMakeNewDecisions(false);
                if (drift >= 25f) break;
            }
            if (party == null || drift < 12f) { Fail($"no path chord stands off a road ({drift:F0} m at best): nothing to test, {RoadRouting.Report()}"); yield break; }
            // Staged: on its chord, heading for that chord's end. A party of its own is left where it walks.
            if (natural == null)
            {
                party.Position = new CampaignVec2(LivingWorld.SceneToMap(place), true);
                HarmonyLib.AccessTools.PropertySetter(typeof(MobileParty), nameof(MobileParty.PathBegin)).Invoke(party, new object[] { chord + 1 });
            }
            Agent me = _world.MainAgent;
            Vec2 ahead = LivingWorld.MapToScene(party.Path.PathPoints[Math.Min(party.Path.Size - 1, chord + 1)]) - place;
            Vec2 side = (ahead.LengthSquared > 1f ? ahead.Normalized() : new Vec2(0f, 1f)).RightVec();
            me.TeleportToPosition(Ground(place + side * 45f));
            yield return 2f;
            for (int i = 0; i < 40 && pp.ShownOf(party) < Math.Min(4, party.MemberRoster.TotalHealthyCount); i++) yield return 0.5f;
            Record($"  {party.Name}: {party.MemberRoster.TotalManCount} men, on chord {chord} of {party.Path.Size}, {drift:F0} m off the road; {pp.ShownOf(party)} shown, route {(RoadRouting.OnRoadRoute.Contains(party) ? "road" : "LOST")}");
            if (pp.ShownOf(party) == 0) { Fail("its men were not shown"); party.Ai.SetDoNotMakeNewDecisions(false); yield break; }

            float Sample(out float campaign, out float running, out int n)
            {
                List<Agent> men = pp.MenOf(party).ToList();
                n = men.Count;
                campaign = OffRoad(net, LivingWorld.MapToScene(party.Position.ToVec2()));
                running = men.Count > 0 ? men.Count(a => MenSpeed(a) > 3.5f) / (float)men.Count : 0f;
                return men.Count > 0 ? men.Average(a => OffRoad(net, a.Position.AsVec2)) : 999f;
            }
            yield return 8f;
            float offMen = 0f, offCampaign = 0f;
            for (int i = 0; i < 6; i++)
            {
                yield return 2f;
                offMen += Sample(out float c, out _, out _) / 6f;
                offCampaign += c / 6f;
            }
            Record($"  party_road_snap=0: its men {offMen:F1} m from the road on average, the campaign position {offCampaign:F1} m");

            int snaps0 = PartyPresence.RoadSnaps, columns0 = PartyPresence.RoadColumns, catchUps0 = pp.CatchUps;
            BattleSettings.Override("party_road_snap", TurnOn("party_road_snap"));
            foreach (float w in MeasureFrames(25f)) yield return w;   // (the anchor slides over, the men follow)
            Record($"  party_road_snap=1, the slide: {_frameStats}");
            float onMen = 0f, onCampaign = 0f, onRun = 0f;
            int close = 0, samples = 0;
            for (int i = 0; i < 10; i++)
            {
                yield return 2f;
                float m = Sample(out float c, out float r, out int n);
                if (n == 0) continue;
                samples++;
                onMen += m;
                onCampaign += c;
                onRun += r;
                if (m <= 10f) close++;
            }
            if (samples > 0) { onMen /= samples; onCampaign /= samples; onRun /= samples; }
            Record($"  party_road_snap=1: its men {onMen:F1} m from the road on average, within 10 m in {close} of {samples} samples; the campaign position {onCampaign:F1} m; " +
                   $"{onRun * 100f:F0} % running; {PartyPresence.RoadSnaps - snaps0} snapped updates, {PartyPresence.RoadColumns - columns0} road columns, {pp.CatchUps - catchUps0} catch-ups");
            foreach (string line in pp.Report().Where(l => l.Contains(party.Name.ToString()))) Record($"  {line}");
            Check(offMen > onMen + 5f, $"the men walk nearer the road with the switch on ({offMen:F0} m to {onMen:F0} m)");
            Check(samples > 0 && close * 10 >= samples * 7, $"they walk on the road, within 10 m, in {close} of {samples} samples");
            Check(onRun <= 0.25f, $"they keep to a walk ({onRun * 100f:F0} % running)");
            Check(pp.CatchUps == catchUps0, $"nobody caught up for it ({pp.CatchUps - catchUps0})");
            BattleSettings.Override("party_road_snap", "0");
            yield return 3f;
            party.Ai.SetDoNotMakeNewDecisions(false);
            Check(WorldRunning(), "world running");
        }
    }
}
