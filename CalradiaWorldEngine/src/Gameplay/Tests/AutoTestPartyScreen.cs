using System.Collections.Generic;
using System.Linq;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:partyscreen (vanilla completeness: upgrading troops and recruiting prisoners): the native party screen
        /// (P) over the world, driven by its own logic as its buttons would -- two of the culture's recruits upgraded (they
        /// were given the XP), two prisoners recruited (given the conformity), Done -- and the campaign's rosters carry the
        /// change once the world is back.
        /// </summary>
        private IEnumerable<float> PartyScreenTest()
        {
            GoHome();
            yield return 1f;
            CharacterObject basic = Hero.MainHero.Culture.BasicTroop;
            CharacterObject looter = CharacterObject.All.FirstOrDefault(c => c.StringId == "looter") ?? CharacterObject.All.First(c => c.Occupation == Occupation.Bandit && !c.IsHero);
            TroopRoster members = MobileParty.MainParty.MemberRoster, prisoners = MobileParty.MainParty.PrisonRoster;
            members.AddToCounts(basic, 5);
            prisoners.AddToCounts(looter, 4);
            CharacterObject target = basic.UpgradeTargets?.FirstOrDefault();
            Check(target != null, $"{basic.Name} upgrades to {target?.Name}");
            if (target == null) yield break;
            members.AddXpToTroop(basic, basic.GetUpgradeXpCost(PartyBase.MainParty, 0) * 5);
            prisoners.AddXpToTroop(looter, Campaign.Current.Models.PrisonerRecruitmentCalculationModel.GetConformityNeededToRecruitPrisoner(looter) * 4);
            if (Hero.MainHero.Gold < 2000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 2000 - Hero.MainHero.Gold);
            int basicBefore = members.GetTroopRoster().Where(e => e.Character == basic).Sum(e => e.Number);
            int targetBefore = members.GetTroopRoster().Where(e => e.Character == target).Sum(e => e.Number);
            int looterMembersBefore = members.GetTroopRoster().Where(e => e.Character == looter).Sum(e => e.Number);
            int looterPrisonersBefore = prisoners.GetTroopRoster().Where(e => e.Character == looter).Sum(e => e.Number);

            PartyScreenHelper.OpenScreenAsNormal();
            yield return 1.5f;
            PartyState ps = Game.Current.GameStateManager.ActiveState as PartyState;
            PartyScreenLogic logic = ps?.PartyScreenLogic;
            Check(logic != null, $"the party screen over the world (top state {Game.Current.GameStateManager.ActiveState?.GetType().Name})");
            if (logic == null) yield break;
            var up = new PartyScreenLogic.PartyCommand();
            up.FillForUpgradeTroop(PartyScreenLogic.PartyRosterSide.Right, PartyScreenLogic.TroopType.Member, basic, 2, 0, -1);
            logic.AddCommand(up);
            bool recruitable = logic.IsPrisonerRecruitable(PartyScreenLogic.TroopType.Prisoner, looter, PartyScreenLogic.PartyRosterSide.Right);
            var rec = new PartyScreenLogic.PartyCommand();
            rec.FillForRecruitTroop(PartyScreenLogic.PartyRosterSide.Right, PartyScreenLogic.TroopType.Prisoner, looter, 2, -1);
            logic.AddCommand(rec);
            Record($"  on the screen: done active {logic.IsDoneActive()}, {looter.Name} recruitable {recruitable}");
            PartyScreenHelper.CloseScreen(false, false);   // Done
            yield return 2f;
            Check(Game.Current.GameStateManager.ActiveState is MissionState && WorldRunning(), $"back in the world (top state {Game.Current.GameStateManager.ActiveState?.GetType().Name})");
            int basicAfter = members.GetTroopRoster().Where(e => e.Character == basic).Sum(e => e.Number);
            int targetAfter = members.GetTroopRoster().Where(e => e.Character == target).Sum(e => e.Number);
            int looterMembersAfter = members.GetTroopRoster().Where(e => e.Character == looter).Sum(e => e.Number);
            int looterPrisonersAfter = prisoners.GetTroopRoster().Where(e => e.Character == looter).Sum(e => e.Number);
            Check(basicAfter == basicBefore - 2 && targetAfter == targetBefore + 2,
                  $"upgraded: {basic.Name} {basicBefore} -> {basicAfter}, {target.Name} {targetBefore} -> {targetAfter}");
            Check(recruitable && looterPrisonersAfter == looterPrisonersBefore - 2 && looterMembersAfter == looterMembersBefore + 2,
                  $"recruited prisoners: {looter.Name} prisoners {looterPrisonersBefore} -> {looterPrisonersAfter}, in the party {looterMembersBefore} -> {looterMembersAfter}");
        }
    }
}
