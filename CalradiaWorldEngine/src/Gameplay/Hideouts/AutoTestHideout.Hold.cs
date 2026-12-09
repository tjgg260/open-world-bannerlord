using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Tests;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    public sealed partial class AutoTestHideout
    {
        /// <summary>
        /// "play:things_camp_hold" (40 men) and "play:things_camp_hold_start" (the new game's own party, untouched); their _off arms hold camp_waits_for_column
        /// off (shared notes roadmap/CAMP_FIGHT_PLAN.md). The player is MORTAL. One camp in every arm: "hideout:&lt;id&gt;" names it (else the camp nearest the start,
        /// named in the record), emptied and filled natively (two parties of its culture) whatever the campaign had put there. From 700 m with his men, up the
        /// approach and into the middle at a canter, no jumps and no holding for them, as a rider does. Then:
        /// <list type="bullet">
        /// <item>40 men: he stands in the middle. The camp turns only with three in four of his men with him (or not yet shown) unless he struck first;
        /// he does not fall before his men's first blow on a bandit; the camp is cleared and he is alive at the end; none of his men came in from the
        /// reserve in his view (switch on). Pictures when the hold begins and when the column arrives ("thingshots").</item>
        /// <item>The new game's party: once the camp holds he is warned (the odds, "You can still ride out") and rides out; no fight begins, or if one did,
        /// it began with his men beside him and he did not fall before they struck; he is alive and out of the ring at the end.</item>
        /// </list>
        /// </summary>
        public IEnumerable<float> RunCampHold(bool start)
        {
            if (P == null || !HideoutPresence.Enabled) { _check(false, "hideouts are on"); yield break; }
            Agent me = _world.MainAgent;
            if (me == null) { _check(false, "the player is in the world"); yield break; }
            bool on = BattleSettings.CampWaitsForColumn;
            Vec2 here = me.Position.AsVec2;
            string want = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("hideout:"))?.Substring(8);
            HideoutPresence.Camp camp = want != null ? P.CampOf(want) : null;
            bool named = camp != null;
            if (camp == null) camp = P.Camps.OrderBy(c => (c.Spot.Centre - here).LengthSquared).FirstOrDefault();
            if (camp == null) { _check(false, $"a camp in the world (named {want ?? "none"})"); yield break; }
            _record($"  the camp: {camp.Spot.Id} ({(named ? "named by hideout:" : want != null ? $"hideout:{want} NOT found, the nearest to the start" : "the nearest to the start; pin it with hideout:<id>")}), " +
                    $"{(camp.Spot.Centre - here).Length:F0} m away; camp_waits_for_column {(on ? 1 : 0)}; the player mortal");
            // The same camp, filled the same way, in every arm.
            if (camp.Spot.Settlement.Parties.Any(p => p.IsBandit)) HideoutNative.Clear(camp.Spot.Settlement);
            yield return 1f;
            bool filled = HideoutNative.Infest(camp.Spot.Settlement);
            yield return 2f;
            int campMen = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalHealthyCount);
            _check(filled && camp.Wanted, $"the camp is filled natively: {campMen} men ({string.Join(", ", camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Select(p => p.Name + " " + p.MemberRoster.TotalManCount))})");
            if (!camp.Wanted) yield break;
            HideoutNative.SetSpottedFlag(camp.Spot.Settlement, false);
            int have = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            if (!start && have < 40) HideoutNative.GiveArmy(MobileParty.MainParty, 40 - have);
            int army = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            _record($"  (the army: {have} men fit at the start, {army} now ({(start ? "the new game's own party" : "topped up to 40")}), against a camp of {campMen}; " +
                    $"weak {CampTurn.Weak(army, campMen)})");
            me.SetMortalityState(Agent.MortalityState.Mortal);
            int h0 = HideoutPresence.HoldsBegun, t0 = HideoutPresence.HoldsTurned, s0 = HideoutPresence.HoldsStruck, l0 = HideoutPresence.HoldsLeft;
            int lines0 = HideoutPresence.HoldLines, shouts0 = HideoutPresence.HoldShouts, raids0 = HideoutRaid.Raids;
            int seen0 = OpenWorldBattles.CampReservesInView, unseen0 = OpenWorldBattles.CampReservesUnseen;
            StandAt(camp, 700f);
            yield return 4f;
            float until = _world.CurrentTime + 150f;
            while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && Loader.NavLoaded(camp.Spot.Id))) yield return 1f;
            foreach (float s in MenWithHim(90f, "at 700 m")) yield return s;
            // (vc11 20261128_041455 / _044146 at hideout_seaside_11: "(none shown)" at 700 m, all 40 came in from the reserve at his side and the camp turned
            // at once, rightly -- the hold was never met, and the off arm passed too. A column that is not in the world tests nothing here.)
            if (!start) _check(MenMetres().Count > 0, $"your column is in the world behind you (the hold is met only so): {ColumnReport()} -- else name another camp with hideout:<id>");
            foreach (float s in WalkIn(camp, 698f, camp.Spot.EncounterRing - 10f, Canter, false, null, null)) yield return s;
            until = _world.CurrentTime + 20f;
            while (_world.CurrentTime < until && P.InsideCamp != camp) yield return 0.5f;
            _check(P.InsideCamp == camp, $"the ring starts the visit ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "no menu"})");
            foreach (float s in WalkIn(camp, camp.Spot.EncounterRing - 12f, 2f, Canter, false, () => HideoutRaid.Running || P.Holding == camp, null)) yield return s;
            until = _world.CurrentTime + 10f;
            while (_world.CurrentTime < until && !HideoutRaid.Running && P.Holding != camp) { StandAt(camp, 2f); yield return 0.5f; }
            _record($"  (into the camp's middle: your men {ColumnReport()}; holding {P.Holding == camp}, raid {HideoutRaid.Running})");
            bool held = HideoutPresence.HoldsBegun > h0;
            if (held)
            {
                _record($"  the camp holds its turn: \"{HideoutPresence.LastHoldLine}\" ({HideoutPresence.HoldShouts - shouts0} shouts)");
                foreach (float s in ThingsShots.Take("camp_hold_begins", null, _record)) yield return s;
            }
            if (on) _check(held || HideoutRaid.Running, $"the camp holds or turns ({(held ? "held" : HideoutRaid.LastStart ?? "neither")})");

            if (start)
            {
                // Warned, then he rides out (as a player with a weak party may).
                until = _world.CurrentTime + 8f;
                while (_world.CurrentTime < until && !HideoutRaid.Running) { StandAt(camp, 2f); yield return 0.5f; }
                bool weak = CampTurn.Weak(army, campMen) || army <= 0;
                if (on) _check(HideoutPresence.HoldLines > lines0 && (!weak || (HideoutPresence.LastHoldLine ?? "").Contains("ride out")),
                               $"you are warned: \"{HideoutPresence.LastHoldLine ?? "nothing said"}\" ({HideoutPresence.HoldLines - lines0} lines)");
                if (!HideoutRaid.Running)
                {
                    float outTo = camp.Spot.EncounterRing * 1.3f + 10f;
                    for (float d = 2f; d <= outTo && !HideoutRaid.Running; d += 2f) { StandAt(camp, d, look: false); yield return 2f / Canter; }
                    until = _world.CurrentTime + 10f;
                    while (_world.CurrentTime < until && P.InsideCamp == camp && !HideoutRaid.Running) yield return 0.5f;
                }
            }
            else
            {
                // He stands in the middle; with the switch on the camp turns when his men are with him (up to 3 minutes for the column).
                bool shotArrival = false;
                until = _world.CurrentTime + 180f;
                while (_world.CurrentTime < until && !HideoutRaid.Running)
                {
                    StandAt(camp, 2f);
                    yield return 1f;
                }
                if (HideoutRaid.Running && HideoutPresence.ColumnArrivedAt >= 0f && HideoutPresence.HoldsTurned > t0)
                {
                    _record($"  the column arrives after {HideoutPresence.ColumnArrivedAt - HideoutPresence.HoldBeganAt:F0} s of the hold: \"{CampTurn.ArrivedLine}\"");
                    shotArrival = true;
                }
                if (shotArrival) foreach (float s in ThingsShots.Take("camp_column_arrives", null, _record)) yield return s;
            }

            bool raided = HideoutRaid.Raids > raids0;
            bool fell = false;
            if (raided)
            {
                // At the turn: three in four with him or not yet shown (they come in at his side), unless he struck first.
                List<float> d = MenMetres();
                int total = Math.Max(0, MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1);
                int with = d.Count(x => x <= CampTurn.With), notShown = Math.Max(0, total - d.Count);
                bool player = CampTurn.CauseOf((HideoutRaid.LastStart ?? "").Split(':').Skip(1).FirstOrDefault()?.Trim()) == CampTurn.Cause.Player;
                _check(player || total == 0 || (with + notShown) * CampTurn.ShareDen >= total * CampTurn.ShareNum,
                       $"the camp turned with your men beside you: {with} of {total} within {CampTurn.With:F0} m, {notShown} not yet shown ({HideoutRaid.LastStart}; {ColumnReport()})");
                ConversationManagerAnswer();
                float beginAt = _world.CurrentTime;
                while (_world.CurrentTime < beginAt + 25f && HideoutRaid.Running && !OpenWorldCampaignContext.InPlayerFight && !Campaign.Current.ConversationManager.IsConversationInProgress)
                {
                    ConversationManagerAnswer();
                    yield return 0.5f;
                }
                int blows0 = OpenWorldBattles.BlowsOnPlayer;
                float fightFrom = _world.CurrentTime, fellAt = -1f;
                DateTime wall = DateTime.Now.AddSeconds(300);
                while (DateTime.Now < wall && HideoutRaid.Running && (OpenWorldCampaignContext.InPlayerFight || Campaign.Current.ConversationManager.IsConversationInProgress))
                {
                    ConversationManagerAnswer();
                    Agent m = _world.MainAgent;
                    if (fellAt < 0f && (m == null || !m.IsActive() || m.Health <= 1f)) fellAt = _world.CurrentTime - fightFrom;
                    yield return 0.5f;
                }
                float fellFight = OpenWorldBattles.PlayerFellAt >= 0f ? OpenWorldBattles.PlayerFellAt : fellAt;
                fell = fellFight >= 0f;
                float mine = OpenWorldBattles.FirstMineBlowAt;
                _record($"  the fight: your men's first blow on a bandit at {(mine < 0f ? "none" : $"{mine:F0} s")}, you fell at {(fell ? $"{fellFight:F0} s" : "never")}, " +
                        $"blows on you {OpenWorldBattles.BlowsOnPlayer - blows0}; your men at the end {ColumnReport()}");
                _check(mine >= 0f && (!fell || fellFight >= mine), "you did not fall before your men struck");
                for (int i = 0; i < 20 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
                {
                    if (CloseAftermathScreen()) { yield return 2f; continue; }
                    if (Campaign.Current.CurrentMenuContext == null) { yield return 1f; continue; }
                    var ctx = Campaign.Current.CurrentMenuContext;
                    if (Settlements.SettlementPresence.IsHiddenVisitMenu(ctx)) break;
                    _record($"  aftermath menu {ctx.GameMenu?.StringId}");
                    int leave = ctx.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, ctx) ?? -1;
                    if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(ctx, leave);
                    else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
                    yield return 1f;
                }
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(true);
                yield return 2f;
            }
            Agent end = _world.MainAgent;
            bool alive = end != null && end.IsActive() && end.Health > 1f && !fell;
            _record($"  holds {HideoutPresence.HoldsBegun - h0} (turned by the column {HideoutPresence.HoldsTurned - t0}, by your act {HideoutPresence.HoldsStruck - s0}, " +
                    $"left {HideoutPresence.HoldsLeft - l0}); lines {HideoutPresence.HoldLines - lines0}, shouts {HideoutPresence.HoldShouts - shouts0}; raids {HideoutRaid.Raids - raids0} " +
                    $"({HideoutRaid.LastEnd ?? "none ended"}); your men from the reserve in your view {OpenWorldBattles.CampReservesInView - seen0}, unseen {OpenWorldBattles.CampReservesUnseen - unseen0}");
            if (on) _check(OpenWorldBattles.CampReservesInView - seen0 == 0, $"none of your men came in from the reserve in your view ({OpenWorldBattles.CampReservesInView - seen0} in view, {OpenWorldBattles.CampReservesUnseen - unseen0} unseen)");
            if (start)
                _check(alive && P.InsideCamp != camp && !HideoutRaid.Running, $"you walk out alive (alive {alive}, out of the ring {P.InsideCamp != camp}, a raid {(raided ? "began" : "never began")})");
            else
                _check(raided && !HideoutRaid.Running && !camp.Wanted && alive, $"you win the camp, alive: {HideoutRaid.LastEnd ?? "no raid"} (alive {alive}; bandit parties {camp.Spot.Settlement.Parties.Count(p => p.IsBandit)})");
        }
    }
}
