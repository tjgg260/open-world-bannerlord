using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Battle;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:staleorigin (battle_stale_origin_guard; O5 run 20261116_060815 ended there): a fight with a band; in one frame the
        /// encounter is finished (PlayerEncounter.Finish, the path the encounter menu's exit took in O5: it finalizes the map event)
        /// while the band's men still stand, and before the fight's next update unbinds them one of them is struck down and another
        /// faded at once. Checks: his origin's troop had left the event (the case is real), the guard skipped native's
        /// OnAgentRemoved and our fall report, and the world runs on. The word forces the state (Finish mid-fight): what it proves is
        /// that the guard survives that state, not that play reaches it. The word <c>staleoriginoff</c> (play:staleorigin,staleoriginoff):
        /// the same with the guard off -- the case that crashed O5, so LAST in a run; a run that ends there with native's
        /// NullReferenceException in PartyGroupAgentOrigin.OnAgentRemoved shows the guard is what holds. Not in "all".
        /// </summary>
        private IEnumerable<float> StaleOriginTest(bool off)
        {
            string guard = SwitchOverride("battle_stale_origin_guard", "1");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the stale origin", 240f, StaleOriginSteps(off))) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                try { _staleHelper?.Ai.SetDoNotMakeNewDecisions(false); } catch (Exception) { }
                _staleHelper = null;
                BattleSettings.Override("battle_stale_origin_guard", guard);
                FieldPlayerBack();
                GoHome();
            }
        }

        private MobileParty _staleHelper;

        /// <summary>The nearest lord's party at peace with the player, free to be brought into the fight.</summary>
        private static MobileParty LateHelper()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            return MobileParty.AllLordParties
                .Where(p => p != null && p != MobileParty.MainParty && p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null &&
                            p.Army == null && !p.IsCurrentlyAtSea && p.MapFaction != null && !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) &&
                            p.MemberRoster.TotalHealthyCount > 15)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
        }

        private IEnumerable<float> StaleOriginSteps(bool off)
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            if (battles == null) { Fail("  FAIL no battles in the mission"); yield break; }
            foreach (float w in FieldParty(30)) yield return w;
            MobileParty enemy = FieldBand(30);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(60f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            yield return 6f;
            // O5's sequence: a lord joined the fight late (Romund) before the event ended. A fight with no late joiner kept its troop
            // table through the end (run 20261116_064418: staleorigin's fight, nothing stale after the Finish); staleoriginoff's,
            // where Derthert joined late on his own, went stale. Here a lord at peace with the player is brought in, as a witness joins.
            MapEvent fight = MobileParty.MainParty.MapEvent;
            MobileParty helper = LateHelper();
            if (fight == null || helper == null) { Fail($"  FAIL no late joiner (the fight's event {(fight != null ? "on" : "none")}, a lord's party {(helper != null ? "found" : "none")})"); yield break; }
            _staleHelper = helper;
            helper.Position = new CampaignVec2(MobileParty.MainParty.Position.ToVec2() + new Vec2(3f, 0f), true);
            helper.Ai.SetDoNotMakeNewDecisions(true);
            BattleSideEnum side = fight.PlayerSide;
            bool joined = false;
            try
            {
                if (fight.CanPartyJoinBattle(helper.Party, side))
                {
                    helper.Party.MapEventSide = fight.GetMapEventSide(side);   // native's own join, as Witnesses makes it
                    battles.JoinHere(fight, side, helper);
                    joined = helper.MapEvent == fight;
                }
            }
            catch (Exception e) { Record($"  (the late join threw {e.GetType().Name}: {e.Message})"); }
            Record($"  {helper.Name} ({helper.MemberRoster.TotalHealthyCount} men) joins the player's side late: {joined}");
            if (!joined) { Fail("  FAIL the late joiner did not join"); yield break; }
            yield return 5f;   // its men in from the reserve
            List<Agent> theirs =battles.PlayerFightEnemies().Where(a => a.IsActive() && !a.IsFadingOut() && !WieldIndexGuard.Gone(a) && a.Origin is PartyGroupAgentOrigin).ToList();
            if (theirs.Count < 2) { Fail($"  FAIL {theirs.Count} of the band's men with the event's origin up (2 needed)"); yield break; }
            Agent struck = theirs[0], faded = theirs[1];
            int skipped0 = StaleOriginGuard.Skipped, unreported0 = StaleOriginGuard.Unreported;
            if (off)
            {
                BattleSettings.Override("battle_stale_origin_guard", "0");
                Record("  NEXT: the same with battle_stale_origin_guard=0, as O5 ran. If this result ends here and the game is gone with a " +
                       "NullReferenceException in PartyGroupAgentOrigin.OnAgentRemoved, the guard is what holds.");
            }
            // One frame, no yield between: the encounter finished (its map event finalized), then the two removals.
            bool finalized = false, staleStruck = false, staleFaded = false;
            try
            {
                MapEvent ev = MobileParty.MainParty.MapEvent;
                PlayerEncounter.Finish(false);
                finalized = ev == null || ev.IsFinalized;
            }
            catch (Exception e) { Record($"  (finishing the encounter threw {e.GetType().Name}: {e.Message})"); }
            staleStruck = struck.IsActive() && StaleOriginGuard.Stale(struck.Origin);
            staleFaded = faded.IsActive() && StaleOriginGuard.Stale(faded.Origin);
            Record($"  the encounter finished in the fight: event finalized {finalized}; the struck man's troop gone from the event {staleStruck}, the faded man's {staleFaded}");
            if (struck.IsActive()) KillSafe(struck);
            try { if (faded.IsActive()) faded.FadeOut(true, false); }
            catch (Exception e) { Record($"  (the fade threw {e.GetType().Name}: {e.Message})"); }
            yield return 1f;
            yield return 1f;
            Check(staleStruck || staleFaded, "the case is real: a standing man's troop had left its finished event before the fight's update");
            Check(StaleOriginGuard.Skipped > skipped0, $"native's OnAgentRemoved skipped for them: {StaleOriginGuard.Skipped - skipped0} ({StaleOriginGuard.Report()})");
            Check(StaleOriginGuard.Unreported > unreported0, $"the fall not reported to the finished event: {StaleOriginGuard.Unreported - unreported0}");
            Check(_world.MainAgent != null, "the world runs on");
            for (int i = 0; i < 10 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 1f;
            Check(!OpenWorldCampaignContext.InPlayerFight, "the fight is over in the world");
            try
            {
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(false);
                if (Campaign.Current.CurrentMenuContext != null) Game.Current.GameStateManager.LastOrDefault<MapState>()?.ExitMenuMode();
            }
            catch (Exception e) { Record($"  (clearing the encounter threw {e.GetType().Name}: {e.Message})"); }
            yield return 2f;
        }
    }
}
