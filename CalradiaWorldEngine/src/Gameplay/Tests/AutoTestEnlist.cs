using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Enlisted;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:enlist

        /// <summary>
        /// play:enlist (R-112 step 0 and slice A, tools/design/ENLISTED.md; not in "all"; sets enlist and enlist_discharge for its run;
        /// enlist_off holds enlist off: the talk has no such line and every check below must fail). A free player (no kingdom), a lord with
        /// an army of his own made at the player's side, and then, by talk and in this order:
        /// <list type="number">
        /// <item>a man with men of his own is turned away ("hand them over"), hands them to a garrison, and is taken (the oath by talk):
        /// the main party is attached to the lord's army, the record is made;</item>
        /// <item>step 0, the held party: the player stands still while the army marches; the campaign moves the party away from him
        /// (OpenWorldPlayer does not write his position into it), still attached to the lord; then he keeps up by hand for half a minute;</item>
        /// <item>a fight the army is in, the player in it as a soldier of the army (what the party in the army does at a MapEvent: recorded
        /// for slice A's part 3, the line);</item>
        /// <item>leaving: asking for a discharge in the field is refused; after the term it is honourable and pays what is owed and the
        /// discharge pay; the army ending ends the service by itself;</item>
        /// <item>desertion: strayed past the leash for its time, the player is out of the army, a deserter: crime rating with the kingdom up,
        /// the lord's liking down, no record.</item>
        /// </list>
        /// </summary>
        private IEnumerable<float> EnlistTest()
        {
            bool? pacing = RealTimePacing.Override;
            float hour = CampaignTicker.ForcedHour;
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            MobileParty host = null;
            Kingdom crimeKingdom = null;   // (the crime rating the word's desertions raised is put back: the next word starts clean)
            float crimeStart = 0f;
            MobileParty mp = MobileParty.MainParty;
            Agent me = _world.MainAgent;
            try
            {
                Pin("enlist", TurnOn("enlist"));
                Pin("enlist_discharge", TurnOn("enlist_discharge"));
                Pin("party_camp", "0");
                Pin("party_pursuit", "0");
                EnlistInLine.CostTicks = 0; EnlistInLine.CostWorst = 0; EnlistInLine.CostCalls = 0;   // (the cost counters start with this word)
                EnlistBehavior.CampaignCostTicks = 0; EnlistBehavior.CampaignCostWorst = 0; EnlistBehavior.CampaignCostCalls = 0;
                CampaignTicker.ForcedHour = 11f;   // (by day)
                yield return 2f;
                EnlistBehavior eb = EnlistBehavior.Instance;
                Record($"  phase4_fixes {KingdomLayer.Enabled}, KingdomLayer.On {KingdomLayer.On}, behaviour {(eb != null ? "present" : "MISSING")}, enlist {BattleSettings.Enlist}, enlist_discharge {BattleSettings.EnlistDischarge}");
                if (eb == null) { Fail("EnlistBehavior MISSING (not added by GameplayHost?)"); yield break; }
                if (!KingdomLayer.Enabled) { Fail("phase4_fixes=1 is needed (ArmyMembership is behind KingdomLayer.On)"); yield break; }
                if (Clan.PlayerClan.Kingdom != null)
                {
                    NativeCalls.LeaveKingdom(Clan.PlayerClan);
                    Record("  the player left their kingdom first: a free man enlists");
                    yield return 1f;
                }
                if (eb.Record != null) { eb.Record = null; if (mp.Army != null) mp.Army = null; }

                // A lord with an army of his own, standing at the player's side (an army of one party: native's own creation).
                host = KingdomHost(0, 120, 30);
                if (host == null) { Fail("no lord's party free to lead an army"); yield break; }
                host.Ai.SetDoNotMakeNewDecisions(true);
                Hero lord = host.LeaderHero;
                Kingdom kingdom = lord.MapFaction as Kingdom;
                crimeKingdom = kingdom;
                crimeStart = kingdom != null ? kingdom.MainHeroCrimeRating : 0f;
                Army army = NativeCalls.CreateArmyFor(lord);
                if (army == null || kingdom == null) { Fail($"no army made for {lord?.Name} (kingdom {kingdom?.Name})"); yield break; }
                Vec2 here = mp.Position.ToVec2();
                host.Position = new CampaignVec2(here + new Vec2(0.03f, 0.03f), true);
                host.SetMoveModeHold();
                if (lord.Gold < 600) lord.ChangeHeroGold(600 - lord.Gold);   // (a lord who can pay: the discharge's pay comes from his purse)
                yield return 2f;
                Record($"  {lord.Name} of {kingdom.Name} leads {army.Name} ({army.Parties.Count} party, {host.MemberRoster.TotalManCount} men); the player: {mp.MemberRoster.TotalRegulars} men of their own, crime rating {kingdom.MainHeroCrimeRating:F0}");
                Check(EnlistBehavior.Peek(lord) == (mp.MemberRoster.TotalRegulars > 0 ? Refusal.LeadsMen : Refusal.None),
                      $"the refuse rule reads the world: {EnlistBehavior.Peek(lord)} ({mp.MemberRoster.TotalRegulars} men under the player)");

                // 1. Turned away with men of his own, then taken.
                if (mp.MemberRoster.TotalRegulars > 0)
                {
                    foreach (float w in ProofTalk(lord.CharacterObject, "enlist-men", null, new[] { "serve in your army" })) yield return w;
                    Check(eb.Record == null && mp.Army == null, $"with {mp.MemberRoster.TotalRegulars} men of his own he is turned away (record {(eb.Record == null ? "none" : "MADE")}, army {(mp.Army == null ? "none" : "ATTACHED")})");
                    HandMenOver(mp);
                    yield return 1f;
                    Check(mp.MemberRoster.TotalRegulars == 0, $"the men are handed to a garrison ({mp.MemberRoster.TotalRegulars} left)");
                }
                int goldBefore = Hero.MainHero.Gold;
                foreach (float w in ProofTalk(lord.CharacterObject, "enlist", null, new[] { "serve in your army" })) yield return w;
                for (int i = 0; i < 10 && mp.AttachedTo == null; i++) yield return 0.5f;
                Check(eb.Record != null && mp.Army == army, $"taken by talk: record {(eb.Record != null ? $"made, day {eb.Record.DayEnlisted}, rank {eb.Record.Rank}" : "NONE")}, army {(mp.Army == army ? "his" : mp.Army == null ? "none" : "ANOTHER")}");
                Check(mp.AttachedTo == host, $"the main party is attached to {mp.AttachedTo?.Name.ToString() ?? "nothing"}");
                Check(Clan.PlayerClan.Kingdom == null, "he serves as a free man: no kingdom taken");
                if (eb.Record == null || mp.AttachedTo != host) yield break;   // nothing below means anything without the oath

                // 2. Step 0: the held party. The army marches; the player stands.
                Settlement far = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(host.MapFaction))
                    .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - me.Position.AsVec2).Length).Skip(1).First();
                host.SetMoveGoToSettlement(far, MobileParty.NavigationType.Default, false);
                yield return 2f;
                Vec2 partyAt0 = LivingWorld.MapToScene(mp.Position.ToVec2());
                Vec2 leaderAt0 = LivingWorld.MapToScene(host.Position.ToVec2());
                Vec2 meAt0 = me.Position.AsVec2;
                int days0 = eb.Record.DaysServed;
                for (int i = 0; i < 30; i++) yield return 1f;
                Vec2 partyAt1 = LivingWorld.MapToScene(mp.Position.ToVec2());
                Vec2 leaderAt1 = LivingWorld.MapToScene(host.Position.ToVec2());
                float partyMoved = (partyAt1 - partyAt0).Length, leaderMoved = (leaderAt1 - leaderAt0).Length;
                float apart = (partyAt1 - me.Position.AsVec2).Length, gap = (partyAt1 - leaderAt1).Length;
                Record($"  the player stood at {(me.Position.AsVec2 - meAt0).Length:F1} m from where he was; in 30 s the leader moved {leaderMoved:F1} m, the party {partyMoved:F1} m, {gap:F1} m behind him; party to player {apart:F1} m; attached {mp.AttachedTo?.Name}");
                Check(leaderMoved > 8f, $"the army marched ({leaderMoved:F1} m in 30 s)");
                Check(mp.AttachedTo == host && partyMoved > 8f && gap < 80f, $"the campaign moved the held party with the army (party {partyMoved:F1} m, {gap:F1} m from the leader), not the player's feet");
                Check(eb.Record != null && mp.Army == army, "still enlisted after 30 s of standing");
                // He keeps up by hand for half a minute.
                for (int i = 0; i < 15; i++)
                {
                    Vec2 pm = LivingWorld.MapToScene(mp.Position.ToVec2());
                    Vec2 off = (pm - me.Position.AsVec2);
                    if (off.Length > 12f) me.TeleportToPosition(Ground(pm - off.Normalized() * 8f));
                    yield return 2f;
                }
                Check(eb.Record != null && mp.AttachedTo == host, $"kept up for 30 s: still attached ({mp.AttachedTo?.Name}), still enlisted");

                // (The fight the army is in comes last, step 6: a lost fight takes the player prisoner and ends the service. Run
                // 20261116_170602's first version forced a player-only encounter with the band (MeetHostile), which left the lord's
                // army out of the MapEvent, put the player alone against 13 looters and ended his service as a prisoner.)

                // 4. Leaving. A discharge asked for in the field is refused ...
                host.SetMoveModeHold();
                foreach (float w in ProofTalk(lord.CharacterObject, "discharge-field", null, new[] { "my discharge" })) yield return w;
                Check(eb.Record != null && mp.Army == army, $"a discharge asked in the field, term not served: refused (record {(eb.Record != null ? "kept" : "GONE")}, army {(mp.Army == army ? "kept" : "LEFT")})");
                // ... after the term it is honourable and pays what is owed and the discharge pay.
                if (eb.Record != null)
                {
                    eb.Record.DaysServed = ServiceRules.TermDays;
                    eb.Record.PayOwed = 40;
                    int expect = ServiceRules.PayAtLeaving(Leaving.Honourable, eb.Record);
                    int gold0 = Hero.MainHero.Gold, lord0 = lord.Gold;
                    Record($"  before the discharge: the lord {lord.Name} ({(lord.IsAlive ? "alive" : "DEAD")}) has {lord0} denars, the player {gold0}; {eb.Record.PayOwed} owed, {expect} due");
                    foreach (float w in ProofTalk(lord.CharacterObject, "discharge", null, new[] { "my discharge" })) yield return w;
                    yield return 1f;
                    Check(eb.Record == null && mp.Army == null && mp.AttachedTo == null, $"discharged after the term: record {(eb.Record == null ? "closed" : "STILL OPEN")}, army {(mp.Army == null ? "none" : "STILL")}");
                    Check(Hero.MainHero.Gold - gold0 == expect && lord0 - lord.Gold == expect, $"paid {Hero.MainHero.Gold - gold0} of {expect} from the lord's purse ({lord0 - lord.Gold})");
                }

                // The army ending ends the service by itself.
                foreach (float w in ProofTalk(lord.CharacterObject, "enlist-2", null, new[] { "serve in your army" })) yield return w;
                for (int i = 0; i < 6 && mp.AttachedTo == null; i++) yield return 0.5f;
                Check(eb.Record != null && mp.AttachedTo == host, "enlisted again");
                if (eb.Record != null)
                {
                    NativeCalls.DisbandArmy(army);
                    yield return 2f;
                    Check(eb.Record == null && mp.Army == null, $"the army disbanded under him: record {(eb.Record == null ? "closed" : "STILL OPEN")}, army {(mp.Army == null ? "none" : "STILL")}");
                    // Native tells him so with its "army dispersed" menu (Continue): a soldier presses it.
                    var seenMenu = new List<string>();
                    if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "army_dispersed")
                        foreach (float w in DriveEncounter(() => Campaign.Current.CurrentMenuContext == null, seenMenu)) yield return w;
                    foreach (string s in seenMenu) Record("  " + s);
                }

                // 5. Desertion: out of the army by the leash.
                army = NativeCalls.CreateArmyFor(lord);
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(me.Position.AsVec2) + new Vec2(0.03f, 0.03f), true);
                host.SetMoveModeHold();
                yield return 2f;
                foreach (float w in ProofTalk(lord.CharacterObject, "enlist-3", null, new[] { "serve in your army" })) yield return w;
                for (int i = 0; i < 6 && mp.AttachedTo == null; i++) yield return 0.5f;
                Check(army != null && eb.Record != null && mp.AttachedTo == host, "enlisted a third time");
                if (eb.Record != null && mp.AttachedTo == host)
                {
                    float crime0 = kingdom.MainHeroCrimeRating;
                    int rel0 = (int)lord.GetRelationWithPlayer();
                    // (A placement by the terrain, as the scout word's: run 20261116_182403's navmesh-line teleport left the player inside the leash,
                    // and nothing strayed.)
                    Vec2 off = me.Position.AsVec2 + new Vec2(400f, 0f);
                    me.TeleportToPosition(Ground(off));
                    yield return 3f;
                    me = _world.MainAgent ?? me;
                    Record($"  strayed: the player is {(LivingWorld.MapToScene(mp.Position.ToVec2()) - me.Position.AsVec2).Length:F0} m from the party (the leash is {ArmyMembership.LeashMetres:F0} m for {ArmyMembership.LeashSeconds:F0} s)");
                    yield return ArmyMembership.LeashSeconds + 4f;
                    float crime1 = kingdom.MainHeroCrimeRating;
                    int rel1 = (int)lord.GetRelationWithPlayer();
                    Check(mp.Army == null && eb.Record == null, $"straying {ArmyMembership.LeashSeconds:F0} s left the army and closed the record (army {(mp.Army == null ? "none" : "STILL")}, record {(eb.Record == null ? "closed" : "OPEN")})");
                    Check(crime1 - crime0 >= ServiceRules.DesertionCrimeRating(Rank.Recruit) - 0.5f, $"a deserter: crime rating with {kingdom.Name} {crime0:F0} -> {crime1:F0} (expected +{ServiceRules.DesertionCrimeRating(Rank.Recruit)})");
                    Check(rel1 < rel0, $"the lord's liking down: {rel0} -> {rel1} (expected {ServiceRules.DesertionRelation(Rank.Recruit)})");
                }

                // 6. A fight the army is in, the player attached to it: the band attacks the lord, as the campaign has it, and the player's
                // party comes into the MapEvent with the army (nothing here starts the player's own encounter).
                me = _world.MainAgent ?? me;
                if (army == null || army.LeaderParty != host) army = NativeCalls.CreateArmyFor(lord);
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(me.Position.AsVec2) + new Vec2(0.03f, 0.03f), true);
                host.SetMoveModeHold();
                yield return 2f;
                foreach (float w in ProofTalk(lord.CharacterObject, "enlist-4", null, new[] { "serve in your army" })) yield return w;
                for (int i = 0; i < 6 && mp.AttachedTo == null; i++) yield return 0.5f;
                Check(army != null && eb.Record != null && mp.AttachedTo == host, "enlisted a fourth time, for the fight");
                if (eb.Record != null && mp.AttachedTo == host)
                {
                    MobileParty band = BringBandits(10);
                    if (band == null) Record("  (no bandit party to fight)");
                    else
                    {
                        Record($"  {band.Name} ({band.MemberRoster.TotalManCount} men) attacks {lord.Name}'s army; the player is attached to {mp.AttachedTo?.Name}");
                        FieldStand();
                        StartBattleAction.Apply(host.Party, band.Party);
                        foreach (float w in WaitFight(60f)) yield return w;
                        MapEvent ev = mp.MapEvent;
                        Record($"  fight: in player fight {OpenWorldCampaignContext.InPlayerFight}; the player's MapEvent {(ev != null ? ev.EventType + ", " + ev.InvolvedParties.Count() + " parties" : "none")}; " +
                               $"the lord's party in it {(host.MapEvent != null && host.MapEvent == ev)}, the band {(band.MapEvent != null && band.MapEvent == ev)}");
                        Check(OpenWorldCampaignContext.InPlayerFight, "the fight the army is in is fought in place with the player in it");
                        if (OpenWorldCampaignContext.InPlayerFight)
                        {
                            yield return 3f;   // (the join to a formation comes a second after the fight begins: the army's men are in the team by then)
                            Agent a = _world.MainAgent;
                            int mine =_world.Agents.Count(x => x.IsActive() && x.Team == a?.Team);
                            Record($"  the player's agent: team {a?.Team?.Side}, formation {(a?.Formation != null ? a.Formation.FormationIndex.ToString() : "none")}, {mine} on his side (the lord has {host.MemberRoster.TotalManCount} men); " +
                                   $"role: general {a?.Team?.IsPlayerGeneral}, sergeant {a?.Team?.IsPlayerSergeant}; in the line: {EnlistInLine.LastJoin} (joins {EnlistInLine.Joins})");
                            Check(a?.Team != null && !a.Team.IsPlayerGeneral && !a.Team.IsPlayerSergeant && a.Formation != null, "a recruit has no command and a formation of the army's men");
                            // (The driver's usual end is "no menu"; a soldier's menu afterwards is native's army_wait, hidden while attached, and its
                            // "Leave Army" is what the driver clicked in run 20261117_044834 -- a desertion. Done is: no encounter, no fight, that menu or none.)
                            foreach (float w in FieldFinish(true, () => PlayerEncounter.Current == null && !OpenWorldCampaignContext.InPlayerFight &&
                                (Campaign.Current.CurrentMenuContext == null || Campaign.Current.CurrentMenuContext.GameMenu.StringId == "army_wait" || Campaign.Current.CurrentMenuContext.GameMenu.StringId == "army_wait_at_settlement") &&
                                Game.Current.GameStateManager.ActiveState is MissionState)) yield return w;
                        }
                        me = _world.MainAgent ?? me;
                        Record($"  the army's fight: the adapter started {EnlistBehavior.FightsJoined} encounter(s); fights in the record {eb.Record?.Fights}");
                        Check(eb.Record != null && mp.AttachedTo == host, $"after the fight: still enlisted ({eb.Record != null}), attached to {mp.AttachedTo?.Name.ToString() ?? "nothing"}");
                    }
                }
                // What the two per-tick paths cost a frame while he served, all the steps above (CLAUDE.md section 4: any change to a per-tick path).
                string hookCost = EnlistInLine.Cost(out double hookMs), campCost = EnlistBehavior.CampaignCost(out double campMs);
                Record($"  main-thread cost while enlisted: the PartyOrders hook {hookCost}; the campaign-tick listener {campCost}");
                Check(EnlistInLine.CostCalls > 500 && hookMs + campMs < 0.05, $"the two per-tick paths cost {hookMs + campMs:F4} ms a frame while enlisted (budget 0.05 ms) over {EnlistInLine.CostCalls} frames");
            }
            finally
            {
                EnlistBehavior e2 = EnlistBehavior.Instance;
                if (e2 != null && e2.Record != null) e2.Record = null;
                if (mp.Army != null) { EnlistBehavior.ExitArmyMenu(); mp.Army = null; }
                if (crimeKingdom != null) crimeKingdom.MainHeroCrimeRating = crimeStart;
                if (host != null) { host.Ai.SetDoNotMakeNewDecisions(false); }
                CampaignTicker.ForcedHour = hour;
                PartyPresence.TestIgnoreView = false;
                RealTimePacing.Override = pacing;
            }
        }

        /// <summary>A lord of a kingdom (not a minor faction's, not the player's clan's) with no army, nearest the player, brought up to size as BringHost
        /// does. Run 20261117_031609 took BringHost's nearest lord party, Nevig of the Forest People (no kingdom), and the word had no army to make.</summary>
        private MobileParty KingdomHost(int riders, int foot, int archers)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty host = MobileParty.All
                .Where(p => p.IsActive && p.IsLordParty && p.LeaderHero != null && p != MobileParty.MainParty && p.MapFaction is Kingdom && p.LeaderHero.Clan != Clan.PlayerClan &&
                            p.Army == null && p.AttachedTo == null && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea)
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

        /// <summary>The player's own men to the nearest town's garrison (what "hand them over to someone you trust" comes to in a test).</summary>
        private void HandMenOver(MobileParty mp)
        {
            Vec2 here = mp.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            TroopRoster garrison = town.Town.GarrisonParty != null ? town.Town.GarrisonParty.MemberRoster : town.Party.MemberRoster;
            foreach (TroopRosterElement e in mp.MemberRoster.GetTroopRoster().ToList())
            {
                if (e.Character.IsHero) continue;
                garrison.AddToCounts(e.Character, e.Number, false, e.WoundedNumber);
                mp.MemberRoster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
            }
            Record($"  his men handed to the garrison of {town.Name}");
        }
    }
}
