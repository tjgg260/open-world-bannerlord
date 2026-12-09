using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Every native call of the Phase 4 build (<see cref="KingdomBuild"/>) in one place, each checked against the
    /// v1.5.5 + War Sails decompile (2026-10-16) and called directly. The army calls copy ArmyManagementVM.ExecuteDone,
    /// the clan-party calls ClanPartiesVM (CreateNewClanParty, GetCanCreateNewParty, disband).
    /// </summary>
    internal static class NativeCalls
    {
        // ---------------------------------------------------------------- screens

        /// <summary>The kingdom screen (K) over the world. Fix 2 keeps MapNavigationHelper from popping the world.</summary>
        public static void OpenKingdom(object selected = null)
        {
            GameStateManager gsm = Game.Current.GameStateManager;
            // KingdomState's constructors: (), (KingdomDecision), (Army), (Settlement), (IFaction), (PolicyObject).
            gsm.PushState(selected == null ? gsm.CreateState<KingdomState>() : gsm.CreateState<KingdomState>(selected));
        }

        /// <summary>The clan screen (L) over the world.</summary>
        public static void OpenClan() => Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<ClanState>());

        /// <summary>The town management overlay of a settlement's menu (the native "manage_production" consequence).</summary>
        public static void OpenTownManagement(MenuContext menu) => menu.OpenTownManagement();

        // ---------------------------------------------------------------- armies

        public static bool CanPlayerCreateArmy(out TextObject reason) =>
            Campaign.Current.Models.ArmyManagementCalculationModel.CanPlayerCreateArmy(out reason);

        /// <summary>Influence the player pays to call this party into their army.</summary>
        public static int CallCost(MobileParty party)
        {
            return Campaign.Current.Models.ArmyManagementCalculationModel.CalculatePartyInfluenceCost(MobileParty.MainParty, party);
        }

        /// <summary>A new army led by the player, gathering where they stand (the nearest town or castle of their kingdom).</summary>
        public static Army CreatePlayerArmy()
        {
            if (MobileParty.MainParty.Army != null) return MobileParty.MainParty.Army;
            if (!(Hero.MainHero.MapFaction is Kingdom k)) return null;
            // As ArmyManagementVM.ExecuteDone: CreateArmy(Hero, Settlement, ArmyTypes, MBReadOnlyList<MobileParty> = null), the
            // home settlement and Defender (the nearest fief of the realm when the hero has no home).
            k.CreateArmy(Hero.MainHero, Hero.MainHero.HomeSettlement ?? SettlementHelperNearest(k), Army.ArmyTypes.Defender);
            return MobileParty.MainParty.Army;
        }

        /// <summary>Calls a party into the player's army: it joins and makes for the player, as ArmyManagementVM.ExecuteDone.</summary>
        public static void CallIntoArmy(MobileParty party)
        {
            Army army = MobileParty.MainParty.Army;
            if (army == null || party == null || party.Army == army) return;
            // ExecuteDone only sets Army: the setter sends the party to its army leader (no SetPartyAiAction, whose War Sails
            // form takes navigation type and port flags). The caller pays the influence (ChangeClanInfluenceAction).
            party.Army = army;
        }

        // ---------------------------------------------------------------- clan

        /// <summary>Clan parties the player may still field (ClanPartiesVM.GetCanCreateNewParty: WarPartyLimit over the
        /// clan's war parties, never at sea).</summary>
        public static bool CanFieldAnotherParty() =>
            Clan.PlayerClan.WarPartyComponents.Count < Clan.PlayerClan.WarPartyLimit && !MobileParty.MainParty.IsCurrentlyAtSea;

        /// <summary>A new clan party led by this hero (the clan screen's "create new party").</summary>
        public static MobileParty CreateClanParty(Hero leader)
        {
            // As ClanPartiesVM.CreateNewClanParty: MobilePartyHelper.CreateNewClanMobileParty(Hero, Clan) (it takes the hero
            // out of the main party), the leader's purse topped up to the party gold threshold, the party held in place.
            MobileParty p = Helpers.MobilePartyHelper.CreateNewClanMobileParty(leader, Clan.PlayerClan);
            int threshold = Campaign.Current.Models.ClanFinanceModel.PartyGoldLowerThreshold;
            if (leader.Gold < threshold) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, leader, threshold - leader.Gold);
            p?.SetMoveModeHold();
            return p;
        }

        /// <summary>The hero's party is gone: troops and prisoners come to the main party, the hero with them.</summary>
        public static void FoldIntoMainParty(MobileParty party)
        {
            Hero leader = party.LeaderHero;
            MobileParty main = MobileParty.MainParty;
            foreach (TroopRosterElement e in party.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
            {
                main.MemberRoster.AddToCounts(e.Character, e.Number, false, e.WoundedNumber, e.Xp);
                party.MemberRoster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
            }
            foreach (TroopRosterElement e in party.PrisonRoster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
            {
                main.PrisonRoster.AddToCounts(e.Character, e.Number, false, e.WoundedNumber);
                party.PrisonRoster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
            }
            foreach (Hero h in party.MemberRoster.GetTroopRoster().Where(e => e.Character.IsHero).Select(e => e.Character.HeroObject).ToList())
            {
                AddHeroToPartyAction.Apply(h, main, false);
            }
            if (leader != null && leader.PartyBelongedTo != main) AddHeroToPartyAction.Apply(leader, main, false);
            // DestroyPartyAction.Apply(PartyBase destroyer, MobileParty destroyed) on the emptied party (no destroyer).
            if (party.IsActive && party.MemberRoster.TotalManCount == 0) DestroyPartyAction.Apply(null, party);
        }

        /// <summary>The clan screen's "disband party": the party walks to the nearest friendly settlement and breaks up there.</summary>
        public static void StartDisband(MobileParty party) =>
            DisbandPartyAction.StartDisband(party);   // as ClanPartiesVM's disband

        // ---------------------------------------------------------------- fiefs

        public static void SetGovernor(Town town, Hero hero) => ChangeGovernorAction.Apply(town, hero);

        public static void RemoveGovernor(Hero hero) => ChangeGovernorAction.RemoveGovernorOf(hero);

        // ---------------------------------------------------------------- decisions

        /// <summary>A decision the player is asked about now: one they choose (ruler) or support (a clan of the realm).</summary>
        public static KingdomDecision OpenDecisionFor(Kingdom k) =>
            k?.UnresolvedDecisions.FirstOrDefault(d => !d.ShouldBeCancelled() && (d.NeedsPlayerResolution || d.IsPlayerParticipant));

        // ---------------------------------------------------------------- tests only (AutoTestKingdom)

        /// <summary>An army led by an AI lord, for the follow test.</summary>
        public static Army CreateArmyFor(Hero lord)
        {
            if (!(lord?.MapFaction is Kingdom k) || lord.PartyBelongedTo == null) return null;
            k.CreateArmy(lord, lord.HomeSettlement ?? SettlementHelperNearest(k), Army.ArmyTypes.Patrolling);
            return lord.PartyBelongedTo.Army;
        }

        public static void DisbandArmy(Army army) =>
            DisbandArmyAction.ApplyByUnknownReason(army);

        public static void LeaveKingdom(Clan clan)
        {
            if (clan.IsUnderMercenaryService) ChangeKingdomAction.ApplyByLeaveKingdomAsMercenary(clan, true);
            else ChangeKingdomAction.ApplyByLeaveKingdom(clan, true);
        }

        public static void GiveSettlement(Settlement s, Hero to) =>
            ChangeOwnerOfSettlementAction.ApplyByDefault(to, s);

        /// <summary>A policy vote proposed by the player's clan (KingdomPolicyDecision + Kingdom.AddDecision).</summary>
        public static KingdomDecision ProposePolicy(Kingdom k, PolicyObject policy)
        {
            var d = new KingdomPolicyDecision(Clan.PlayerClan, policy, false);
            k.AddDecision(d, true);
            return d;
        }

        /// <summary>Closes the town management overlay as its own "done" would (MenuViewContext.CloseTownManagement).</summary>
        public static bool CloseTownManagement(object menuViewContext)
        {
            if (!(menuViewContext is SandBox.View.Menu.MenuViewContext m)) return false;
            m.CloseTownManagement();
            return true;
        }

        // ---------------------------------------------------------------- helpers

        private static Settlement SettlementHelperNearest(Kingdom k)
        {
            var here = MobileParty.MainParty.Position.ToVec2();
            return Settlement.All.Where(s => (s.IsTown || s.IsCastle) && s.MapFaction == k)
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault() ?? Hero.MainHero.HomeSettlement;
        }
    }
}
