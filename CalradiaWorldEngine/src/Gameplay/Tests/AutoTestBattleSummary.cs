using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Battle;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:battlesummary (R-146, no battle summary; pins battle_summary_in_world on for the word; not in "all"). Unforced:
        /// the player's host of 40 meets a band of 10 (looters with a few soldiers in real gear) and fights it as any meeting
        /// does (FightBandits: the player's own agent on AI, as every fight word). Nothing drives the aftermath: no menu option
        /// picked, no screen closed. Checks, from the fight's end to the captain's report: no menu view, no loot or prisoner
        /// screen, the encounter finished, the prisoners taken as native's take-all, the captain's report opened with the
        /// MapEvent's numbers; then "Let the common men go" (a line said in the talk) frees this fight's prisoners. A cheat
        /// blow ends a fight still going after two minutes (recorded; it goes through native's aftermath as any death).
        /// play:battlesummary_off holds the switch off: must fail.
        /// </summary>
        private IEnumerable<float> BattleSummaryTest()
        {
            Pin("battle_summary_in_world", TurnOn("battle_summary_in_world"));
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 40, 0.3f);
            yield return 8f;
            MobileParty bandits = BringBandits(8);
            if (bandits == null) { Fail("  FAIL precondition: no bandits"); yield break; }
            CharacterObject soldier = CharacterObject.All.FirstOrDefault(c => !c.IsHero && !c.IsMounted && c.Tier == 3 && c.Occupation == Occupation.Soldier);
            if (soldier != null) bandits.MemberRoster.AddToCounts(soldier, 2);
            int prison0 = MobileParty.MainParty.PrisonRoster.TotalManCount;
            int begun0 = BattleSummary.Begun, finished0 = BattleSummary.Finished, reports0 = BattleSummary.Reports, nudged0 = BattleSummary.Nudged;
            float renown0 = Hero.MainHero.Clan.Renown;
            Record($"  {bandits.Name}: {bandits.MemberRoster.TotalHealthyCount} men against the player's {MobileParty.MainParty.MemberRoster.TotalHealthyCount}; switch {BattleSettings.BattleSummaryInWorld}");
            foreach (float w in FightBandits(bandits, false)) yield return w;
            for (int i = 0; i < 60 && !OpenWorldCampaignContext.InPlayerFight && bandits.IsActive && bandits.MapEvent == null; i++) yield return 0.5f;
            for (int i = 0; i < 400 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (i == 240)
                {
                    var left = _world.GetMissionBehavior<OpenWorldBattles>()?.PlayerFightEnemies() ?? new List<Agent>();
                    Record($"  the fight drags on: {left.Count} enemies left, struck down by a cheat blow");
                    foreach (Agent a in left) if (a.IsActive()) _world.KillAgentCheat(a);
                }
                yield return 0.5f;
            }
            if (_world.MainAgent != null) _world.MainAgent.Controller = AgentControllerType.Player;
            // Menu views are counted from the fight's end: the meeting before a fight has its own view (run 20261202_202214
            // counted that one and failed a clean aftermath).
            int menus0 = Menus.OpenWorldMenuView.Instance?.Created ?? 0;

            // From the fight's end: watch, never drive. 30 s for the encounter to finish by itself.
            var seen = new HashSet<string>();
            for (int i = 0; i < 60 && PlayerEncounter.Current != null; i++)
            {
                var top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState) seen.Add("loot screen");
                if (top is PartyState) seen.Add("prisoner screen");
                string m = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
                if (m != null && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null) seen.Add("menu " + m);
                yield return 0.5f;
            }
            int shown = (Menus.OpenWorldMenuView.Instance?.Created ?? 0) - menus0;
            Check(BattleSummary.Begun > begun0, $"the result applied unseen ({BattleSummary.Begun - begun0})");
            Check(PlayerEncounter.Current == null && BattleSummary.Finished > finished0,
                  $"the encounter finished by itself ({(PlayerEncounter.Current == null ? "closed" : PlayerEncounter.Current.EncounterState.ToString())}; {BattleSummary.Nudged - nudged0} steps by hand)");
            Check(shown == 0 && seen.Count == 0, $"no menu and no screen after the fight ({shown} menu views; {(seen.Count == 0 ? "nothing seen" : string.Join(", ", seen))})");
            int took = MobileParty.MainParty.PrisonRoster.TotalManCount - prison0;
            Check(took == BattleSummary.Prisoners, $"prisoners taken as native's take-all ({took} in the roster, {BattleSummary.Prisoners} taken by the step)");
            Record($"  renown {renown0:F1} -> {Hero.MainHero.Clan.Renown:F1}");

            // The captain comes and reports (up to 40 s); the talk is the player's: its prisoner line said here.
            for (int i = 0; i < 80 && BattleSummary.Reports == reports0; i++) yield return 0.5f;
            Check(BattleSummary.Reports > reports0, $"the captain reported: \"{BattleSummary.LastReport}\"");
            for (int i = 0; i < 10 && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) yield return 0.5f;
            if (Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                yield return 2f;
                if (took > 0)
                {
                    int released0 = BattleSummary.Released;
                    foreach (float w in Say("cwe_bs_free")) yield return w;
                    for (int i = 0; i < 10 && BattleSummary.Released == released0; i++) yield return 0.5f;
                    Check(BattleSummary.Released - released0 == took && MobileParty.MainParty.PrisonRoster.TotalManCount == prison0,
                          $"\"Let the common men go\" freed this fight's prisoners ({BattleSummary.Released - released0} of {took})");
                }
                else
                {
                    Record("  (no prisoners taken: the prisoner lines are not offered)");
                    foreach (float w in Say("cwe_bs_wounded")) yield return w;
                }
            }
            foreach (float s in ThingsShots.Take("battle_report", _world.MainAgent?.Position.AsVec2 ?? default, Record)) yield return s;
        }
    }
}
