using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Enlisted;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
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
        // ---------------------------------------------------------------- play:enlist_save

        /// <summary>
        /// play:enlist_save (R-112; not in "all"; sets enlist and enlist_discharge for its run): a free player enlists by talk with a lord of a kingdom
        /// who leads an army, the army marches ten seconds, the game is saved and ended, the save is loaded, and the soldier must still be a soldier:
        /// the service record (lord, day enlisted, days served) back as it was, the main party attached to the same lord's army, the campaign still moving
        /// the held party with the army for thirty seconds with the leash not leaving it. Then he is released and the test save is deleted.
        /// </summary>
        private IEnumerable<float> EnlistSaveTest()
        {
            bool? pacing = RealTimePacing.Override;
            RealTimePacing.Override = true;
            PartyPresence.TestIgnoreView = true;
            string name = "cwe_test_enlist_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            MobileParty host = null;
            try
            {
                Pin("enlist", TurnOn("enlist"));
                Pin("enlist_discharge", TurnOn("enlist_discharge"));
                Pin("party_camp", "0");
                Pin("party_pursuit", "0");
                yield return 2f;
                EnlistBehavior eb = EnlistBehavior.Instance;
                if (eb == null) { Fail("EnlistBehavior MISSING"); yield break; }
                MobileParty mp = MobileParty.MainParty;
                if (Clan.PlayerClan.Kingdom != null) { NativeCalls.LeaveKingdom(Clan.PlayerClan); yield return 1f; }
                if (eb.Record != null) { eb.Record = null; if (mp.Army != null) mp.Army = null; }
                if (mp.MemberRoster.TotalRegulars > 0) HandMenOver(mp);

                host = KingdomHost(0, 120, 30);
                if (host == null) { Fail("no lord of a kingdom free to lead an army"); yield break; }
                host.Ai.SetDoNotMakeNewDecisions(true);
                Hero lord = host.LeaderHero;
                Army army = NativeCalls.CreateArmyFor(lord);
                if (army == null) { Fail($"no army made for {lord.Name}"); yield break; }
                Agent me = _world.MainAgent;
                host.Position = new CampaignVec2(LivingWorld.SceneToMap(me.Position.AsVec2) + new Vec2(0.03f, 0.03f), true);
                host.SetMoveModeHold();
                yield return 2f;
                foreach (float w in ProofTalk(lord.CharacterObject, "enlist", null, new[] { "serve in your army" })) yield return w;
                for (int i = 0; i < 10 && mp.AttachedTo == null; i++) yield return 0.5f;
                Check(eb.Record != null && mp.AttachedTo == host, $"enlisted by talk with {lord.Name}: record {(eb.Record != null ? "made" : "NONE")}, attached to {mp.AttachedTo?.Name.ToString() ?? "nothing"}");
                if (eb.Record == null || mp.AttachedTo != host) yield break;

                Settlement far = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(host.MapFaction))
                    .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - me.Position.AsVec2).Length).Skip(1).First();
                host.SetMoveGoToSettlement(far, MobileParty.NavigationType.Default, false);
                yield return 10f;
                string lordId = eb.Record.LordStringId;
                int dayEnlisted = eb.Record.DayEnlisted, daysServed = eb.Record.DaysServed;
                Record($"  before the save: record lord {lordId}, enlisted day {dayEnlisted}, {daysServed} days served, rank {eb.Record.Rank}; attached to {mp.AttachedTo?.Name}");

                // Save, end the game, load: as play:saveload does.
                string blocker = SaveService.Blocker();
                bool saving = SaveService.SaveAs(name);
                Check(saving, $"save as {name} while enlisted (blocker before: {blocker ?? "none"}; the army menu is {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                if (!saving) yield break;   // (run 20261117_053402 went on to end the game with nothing saved)
                for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
                Check(MBSaveLoad.IsSaveGameFileExists(name), "saved");
                GameplayPatches.AllowEndOpenWorld = true;
                Record("  ending the game (to the main menu)");
                MBGameManager.EndGame();
                for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
                GameplayPatches.AllowEndOpenWorld = false;
                Check(Game.Current == null, "back at the main menu");
                var loaded = MBSaveLoad.LoadSaveGameData(name);
                Check(loaded != null && loaded.Successful, $"loaded {name}");
                if (loaded == null || !loaded.Successful) yield break;
                MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
                Mission old = _world;
                for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null && OpenWorldCampaignContext.Current.Mission.CurrentTime > 10f); i++) yield return 0.5f;
                if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
                for (int i = 0; i < 20; i++) yield return 0.5f;

                // After the load: the soldier is still a soldier.
                EnlistBehavior eb2 = EnlistBehavior.Instance;
                MobileParty mp2 = MobileParty.MainParty;
                Hero lord2 = Hero.FindFirst(h => h.StringId == lordId);
                MobileParty host2 = lord2?.PartyBelongedTo;
                Check(_world != old && _world?.MainAgent != null, $"the world opened again after the load ({OpenWorldSaveBehavior.Reopened} reopen)");
                Check(eb2 != null && eb2.Record != null && eb2.Record.LordStringId == lordId && eb2.Record.DayEnlisted == dayEnlisted && eb2.Record.DaysServed >= daysServed,
                      $"the service record came back: {(eb2?.Record != null ? $"lord {eb2.Record.LordStringId}, enlisted day {eb2.Record.DayEnlisted}, {eb2.Record.DaysServed} days, rank {eb2.Record.Rank}" : "NONE")}");
                Check(host2 != null && mp2.AttachedTo == host2 && mp2.Army != null && mp2.Army.LeaderParty == host2,
                      $"the main party is attached to {lord2?.Name.ToString() ?? "nobody"}'s army again (attached to {mp2.AttachedTo?.Name.ToString() ?? "nothing"})");
                Check(EnlistBehavior.Serving, "enlist reads as serving after the load");
                if (host2 == null || eb2 == null || eb2.Record == null) yield break;
                host = host2;

                // The held party still moves with the army, and the leash does not take him out of it.
                Settlement far2 = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(host2.MapFaction))
                    .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).Length).Skip(1).First();
                host2.Ai.SetDoNotMakeNewDecisions(true);
                host2.SetMoveGoToSettlement(far2, MobileParty.NavigationType.Default, false);
                yield return 2f;
                Vec2 leader0 = LivingWorld.MapToScene(host2.Position.ToVec2()), party0 = LivingWorld.MapToScene(mp2.Position.ToVec2());
                for (int i = 0; i < 30; i++) yield return 1f;
                Vec2 leader1 = LivingWorld.MapToScene(host2.Position.ToVec2()), party1 = LivingWorld.MapToScene(mp2.Position.ToVec2());
                float leaderMoved = (leader1 - leader0).Length, partyMoved = (party1 - party0).Length, gap = (party1 - leader1).Length;
                Record($"  after the load, 30 s: the leader moved {leaderMoved:F1} m, the party {partyMoved:F1} m, {gap:F1} m behind him; party to player {(party1 - _world.MainAgent.Position.AsVec2).Length:F1} m");
                Check(leaderMoved > 8f && partyMoved > 8f && gap < 80f, "the campaign still moves the held party with the army after the load");
                Check(eb2.Record != null && mp2.AttachedTo == host2, $"still enlisted and attached after 30 s ({(eb2.Record != null ? "record kept" : "RECORD GONE")})");

                // Out of the army by the book: released (the army in a town), and the test save deleted.
                if (eb2.Record != null) Record($"  released: {eb2.Leave(LeaveCause.AskedDischarge, true)}");
                Check(MBSaveLoad.DeleteSaveGame(name) && !MBSaveLoad.IsSaveGameFileExists(name), $"test save {name} deleted");
            }
            finally
            {
                if (Campaign.Current != null)   // (a word that ended the game and failed to load has no campaign to put back)
                {
                    EnlistBehavior e2 = EnlistBehavior.Instance;
                    if (e2 != null && e2.Record != null) e2.Record = null;
                    if (MobileParty.MainParty?.Army != null) { EnlistBehavior.ExitArmyMenu(); MobileParty.MainParty.Army = null; }
                    if (host != null) host.Ai.SetDoNotMakeNewDecisions(false);
                }
                PartyPresence.TestIgnoreView = false;
                RealTimePacing.Override = pacing;
            }
        }
    }
}
