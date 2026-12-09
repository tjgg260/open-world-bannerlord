using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    public enum HouseholdRole { Servant, Steward, Captain, Chaplain, Scribe }

    /// <summary>
    /// The people of your house and hall (<see cref="PropertiesBehavior"/> adds them to the locations; SettlementPeople
    /// puts them in the world): who each agent is, and what they do when you talk to them -- the native screens opened
    /// from people instead of menus. The servant: your house chest, a night's sleep. The steward: the treasury (the
    /// settlement's stash), how the town fares. The captain of the guard: the garrison. The chaplain: a blessing.
    /// </summary>
    public static class Household
    {
        private static readonly Dictionary<IAgent, (HouseholdRole Role, Settlement Settlement)> Agents = new Dictionary<IAgent, (HouseholdRole, Settlement)>();

        public static int Talks { get; private set; }
        public static string LastOpened { get; private set; }

        public static string Tag(HouseholdRole r) => "cwe_household_" + r.ToString().ToLowerInvariant();

        public static HouseholdRole? Tagged(LocationCharacter lc)
        {
            string t = lc?.SpecialTargetTag;
            if (t == null || !t.StartsWith("cwe_household_")) return null;
            return Enum.TryParse(t.Substring("cwe_household_".Length), true, out HouseholdRole r) ? r : (HouseholdRole?)null;
        }

        internal static void Register(IAgent agent, HouseholdRole role, Settlement s)
        {
            foreach (IAgent gone in Agents.Keys.Where(a => !(a is Agent x) || !x.IsActive()).ToList()) Agents.Remove(gone);
            if (agent != null) Agents[agent] = (role, s);
        }

        public static HouseholdRole? RoleOf(IAgent agent) => agent != null && Agents.TryGetValue(agent, out var v) ? v.Role : (HouseholdRole?)null;

        public static IEnumerable<(Agent Agent, HouseholdRole Role)> Present =>
            Agents.Where(kv => kv.Key is Agent a && a.IsActive()).Select(kv => ((Agent)kv.Key, kv.Value.Role));

        private static HouseholdRole? Talking => RoleOf(Campaign.Current?.ConversationManager?.OneToOneConversationAgent);

        private static Settlement Where =>
            Campaign.Current?.ConversationManager?.OneToOneConversationAgent is IAgent a && Agents.TryGetValue(a, out var v) ? v.Settlement : Settlement.CurrentSettlement;

        private static bool Is(HouseholdRole r) => Talking == r;

        internal static bool TalkingIs(HouseholdRole a, HouseholdRole b) => Talking == a || Talking == b;

        internal static void AddDialogs(CampaignGameStarter s)
        {
            s.AddDialogLine("cwe_household_start", "start", "cwe_household_options", "{=!}{CWE_HH_GREET}", Greet, () => Talks++, 400);
            s.AddDialogLine("cwe_household_again", "cwe_household_again", "cwe_household_options", "{=!}Anything else?", null, null, 400);

            // The servant (your house).
            s.AddPlayerLine("cwe_servant_chest", "cwe_household_options", "cwe_household_done", "{=!}Open my chest.", () => Is(HouseholdRole.Servant),
                () => After(() => Open("house chest", () => InventoryScreenHelper.OpenScreenAsStash(PropertiesBehavior.Instance.StashOf(Where)))), 400);
            s.AddPlayerLine("cwe_servant_sleep", "cwe_household_options", "cwe_household_sleep", "{=!}I'll sleep here tonight.", () => Is(HouseholdRole.Servant), null, 400);
            s.AddDialogLine("cwe_servant_sleep_r", "cwe_household_sleep", "close_window", "{=!}The bed's made. Sleep well.", null,
                () => After(() =>
                {
                    // (Native fires the end-of-talk one-shot before the talk counts as over: TryRest here always refused, so the
                    // rest starts from CampRest's next tick, like the campfire's.)
                    Companions.Campfire.RemakeCamp = true;
                    LastOpened = "rest";
                }), 400);

            s.AddPlayerLine("cwe_servant_rent_q", "cwe_household_options", "cwe_servant_rent_r", "{=!}How long is the rent paid?", () => Is(HouseholdRole.Servant) && RentedHere(), null, 400);
            s.AddDialogLine("cwe_servant_rent_r", "cwe_servant_rent_r", "cwe_household_options", "{=!}{CWE_HH_RENT}", RentText, null, 400);
            s.AddPlayerLine("cwe_servant_rent_pay", "cwe_household_options", "cwe_servant_rent_paid", "{=!}Here is the rent for another month. ({CWE_HH_RENT_PRICE}{GOLD_ICON})", CanPayRent,
                () => PropertiesBehavior.Instance?.PayRent(Where), 400);
            s.AddDialogLine("cwe_servant_rent_paid", "cwe_servant_rent_paid", "cwe_household_options", "{=!}Thank you. It will be with the landlord by evening.", null, null, 400);
            s.AddPlayerLine("cwe_servant_buyout", "cwe_household_options", "cwe_servant_buyout_r", "{=!}I would like to buy this house outright. ({CWE_HH_BUYOUT}{GOLD_ICON})", CanBuyOut,
                () => PropertiesBehavior.Instance?.BuyOut(Where), 400);
            s.AddDialogLine("cwe_servant_buyout_r", "cwe_servant_buyout_r", "cwe_household_options", "{=!}Then it is yours, and I with it. I will tell the landlord.", null, null, 400);
            s.AddPlayerLine("cwe_servant_news", "cwe_household_options", "cwe_servant_news_r", "{=!}What's the talk in town?", () => Is(HouseholdRole.Servant) && BattleSettings.HouseNews, null, 400);
            s.AddDialogLine("cwe_servant_news_r", "cwe_servant_news_r", "cwe_household_options", "{=!}{CWE_HH_NEWS}", TownTalk, null, 400);

            // The scribe (your hall): the realm's news, as the notice boards have it.
            s.AddPlayerLine("cwe_scribe_news", "cwe_household_options", "cwe_scribe_news_r", "{=!}What news of the realm?", () => Is(HouseholdRole.Scribe) && BattleSettings.HallScribe, null, 400);
            s.AddDialogLine("cwe_scribe_news_r", "cwe_scribe_news_r", "cwe_household_options", "{=!}{CWE_HH_NEWS}", RealmTalk, null, 400);

            // The scribe lays the realm's business before the ruler or vassal: the native kingdom screen (votes, policies, proposals).
            s.AddPlayerLine("cwe_scribe_realm", "cwe_household_options", "cwe_household_done", "{=!}Lay the realm's business before me: the decisions and the policies.",
                () => Is(HouseholdRole.Scribe) && BattleSettings.HallRealm && BattleSettings.Phase4Fixes && Clan.PlayerClan?.Kingdom != null,
                () => After(() => Open("realm business", () => KingdomClan.NativeCalls.OpenKingdom(KingdomClan.NativeCalls.OpenDecisionFor(Clan.PlayerClan.Kingdom)))), 400);

            // The scribe proclaims a triumph for the victory you, or your realm's army, won (triumph): held next morning in the capital.
            s.AddPlayerLine("cwe_scribe_triumph", "cwe_household_options", "cwe_household_done", "{=!}Proclaim a triumph for our victory.",
                () => Is(HouseholdRole.Scribe) && Alive.TriumphBehavior.CanAsk(Where), () => Alive.TriumphBehavior.Ask(Where), 400);

            // The steward (your hall).
            s.AddPlayerLine("cwe_steward_clan", "cwe_household_options", "cwe_household_done", "{=!}Open the clan's books: the fiefs, the parties, the governors.",
                () => Is(HouseholdRole.Steward) && BattleSettings.HallRealm && BattleSettings.Phase4Fixes, () => After(() => Open("clan books", KingdomClan.NativeCalls.OpenClan)), 400);
            s.AddPlayerLine("cwe_steward_treasury", "cwe_household_options", "cwe_household_done", "{=!}Show me the treasury.", () => Is(HouseholdRole.Steward),
                () => After(() => Open("treasury", () => InventoryScreenHelper.OpenScreenAsStash(Where.Stash))), 400);
            s.AddPlayerLine("cwe_steward_report", "cwe_household_options", "cwe_steward_report_r", "{=!}How fares {CWE_HH_PLACE}?", () => Is(HouseholdRole.Steward), null, 400);
            s.AddDialogLine("cwe_steward_report_r", "cwe_steward_report_r", "cwe_household_options", "{=!}{CWE_HH_REPORT}", Report, null, 400);

            // The captain of the guard.
            s.AddPlayerLine("cwe_captain_garrison", "cwe_household_options", "cwe_household_done", "{=!}I want to see the garrison.", () => Is(HouseholdRole.Captain),
                () => After(() => Open("garrison", () =>
                {
                    Settlement w = Where;
                    if (w.Town.GarrisonParty == null) w.AddGarrisonParty();
                    PartyScreenHelper.OpenScreenAsManageTroops(w.Town.GarrisonParty);
                })), 400);
            s.AddPlayerLine("cwe_captain_report", "cwe_household_options", "cwe_captain_report_r", "{=!}Report.", () => Is(HouseholdRole.Captain), null, 400);
            s.AddDialogLine("cwe_captain_report_r", "cwe_captain_report_r", "cwe_household_options", "{=!}{CWE_HH_REPORT}", Garrison, null, 400);

            // The chaplain.
            s.AddPlayerLine("cwe_chaplain_bless", "cwe_household_options", "cwe_chaplain_bless_r", "{=!}A blessing, before I ride out.", () => Is(HouseholdRole.Chaplain), null, 400);
            s.AddDialogLine("cwe_chaplain_bless_r", "cwe_chaplain_bless_r", "cwe_household_options", "{=!}May the road be dry, the river shallow and your enemies slow. Go well, {?PLAYER.GENDER}my lady{?}my lord{\\?}.", null, null, 400);

            s.AddDialogLine("cwe_household_done", "cwe_household_done", "close_window", "{=!}At once.", null, null, 400);
            s.AddPlayerLine("cwe_household_bye", "cwe_household_options", "close_window", "{=!}That will be all.", () => Talking != null, null, 300);
        }

        /// <summary>The house servant's answer: up to three things the town is saying (Knowledge on), each told to the player as
        /// news with its source; else that nothing is new.</summary>
        private static bool RentedHere() => BattleSettings.HouseRent && PropertiesBehavior.Instance?.IsRented(Where) == true;

        private static bool CanPayRent()
        {
            if (!Is(HouseholdRole.Servant) || !RentedHere()) return false;
            int rent = PropertiesBehavior.RentPrice(Where);
            MBTextManager.SetTextVariable("CWE_HH_RENT_PRICE", rent);
            int until = PropertiesBehavior.Instance.RentPaidUntil(Where);
            return Hero.MainHero.Gold >= rent && until - (int)Math.Floor(CampaignTime.Now.ToDays) + PropertiesBehavior.RentDays <= PropertiesBehavior.RentMaxDaysAhead;
        }

        private static bool CanBuyOut()
        {
            if (!Is(HouseholdRole.Servant) || !RentedHere()) return false;
            int cost = PropertiesBehavior.Instance.BuyOutCost(Where);
            MBTextManager.SetTextVariable("CWE_HH_BUYOUT", cost);
            return Hero.MainHero.Gold >= cost;
        }

        private static bool RentText()
        {
            int days = PropertiesBehavior.Instance.RentPaidUntil(Where) - (int)Math.Floor(CampaignTime.Now.ToDays);
            MBTextManager.SetTextVariable("CWE_HH_RENT", days <= 0 ? "The rent is due today, my lord." : days == 1 ? "The rent is paid for one more day." : $"The rent is paid for {days} more days.");
            return true;
        }

        private static bool TownTalk()
        {
            Settlement w = Where;
            int n = w == null ? 0 : Knowledge.KnowledgeBehavior.Active && Knowledge.KnowledgeBehavior.Instance != null ? Knowledge.PlayerNews.TellFrom(w, 3) : 0;
            MBTextManager.SetTextVariable("CWE_HH_NEWS", n > 0 ? "I've just said the whole of it, as it was told me at the well." : $"Nothing new in {w?.Name}, {(Hero.MainHero.IsFemale ? "my lady" : "my lord")}: the market, the weather, who owes whom.");
            return true;
        }

        /// <summary>The scribe's answer: the realm's news this settlement holds that the player does not yet know (up to three).</summary>
        private static bool RealmTalk()
        {
            Settlement w = Where;
            int n = 0;
            Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Active ? Knowledge.KnowledgeBehavior.Instance : null;
            if (k != null && w != null)
            {
                foreach (Knowledge.Fact f in k.HeldBy(w).Where(x => !x.PlayerKnows && x.Importance == Knowledge.Importance.Realm).OrderByDescending(x => x.When).Take(3).ToList())
                    if (Knowledge.PlayerNews.Deliver(f, $"The scribe of {w.Name} reads")) n++;
            }
            MBTextManager.SetTextVariable("CWE_HH_NEWS", n > 0 ? "That is all that has come in since you last asked." : "Nothing has come to the hall that you do not know.");
            return true;
        }

        private static bool Greet()
        {
            HouseholdRole? r = Talking;
            if (r == null || !BattleSettings.Properties) return false;
            Settlement w = Where;
            MBTextManager.SetTextVariable("CWE_HH_PLACE", w?.Name ?? new TextObject("{=!}the town"));
            string lord = Hero.MainHero.IsFemale ? "my lady" : "my lord";
            MBTextManager.SetTextVariable("CWE_HH_GREET",
                r == HouseholdRole.Servant ? $"Welcome home, {lord}. The fire's lit."
                : r == HouseholdRole.Steward ? $"{lord.Substring(0, 1).ToUpper()}{lord.Substring(1)}. The accounts of {w?.Name} are ready whenever you are."
                : r == HouseholdRole.Captain ? $"The guard stands ready, {lord}."
                : r == HouseholdRole.Scribe ? $"My pens are ready, {lord}. The letters of {w?.Name} are in order."
                : $"Peace be with you, {lord}.");
            return true;
        }

        private static bool Report()
        {
            Settlement w = Where;
            Town t = w?.Town;
            if (t == null) { MBTextManager.SetTextVariable("CWE_HH_REPORT", "I have no accounts to give."); return true; }
            string food = t.FoodStocks < 20 ? "The granaries are nearly empty." : t.FoodChange < 0 ? "We eat more than we bring in." : "The granaries are full enough.";
            MBTextManager.SetTextVariable("CWE_HH_REPORT",
                $"Prosperity {t.Prosperity:F0}, loyalty {t.Loyalty:F0}, security {t.Security:F0}. {food} The stash holds {w.Stash?.Count ?? 0} kinds of goods.");
            return true;
        }

        private static bool Garrison()
        {
            Settlement w = Where;
            var g = w?.Town?.GarrisonParty;
            int men = g?.MemberRoster.TotalManCount ?? 0;
            MBTextManager.SetTextVariable("CWE_HH_REPORT", men == 0
                ? "We have no garrison to speak of. The walls are only stone without men."
                : $"{men} men under arms, {g.MemberRoster.TotalWounded} of them wounded. Their wages are {g.TotalWage} a day.");
            return true;
        }

        /// <summary>Runs when the conversation is over (a screen opened mid-talk sat under the conversation).</summary>
        private static void After(Action a) => Campaign.Current.ConversationManager.ConversationEndOneShot += a;

        private static void Open(string what, Action open)
        {
            try
            {
                open();
                LastOpened = what;
                Log.Info($"properties: opened the {what}");
            }
            catch (Exception e)
            {
                Log.Info($"properties: opening the {what} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public static void Clear() => Agents.Clear();
    }
}
