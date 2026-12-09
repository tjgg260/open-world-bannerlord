using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Siege camp life, the campaign side (WISHLIST_SOCIETY_WAR section 8; from the paused claude/siege-wishlist branch):
    /// <c>siege_surrender_terms=1</c>: a garrison the player besieges that has starved for <c>siege_surrender_days</c>
    /// days (default 5) offers terms: the keys for the garrison's lives. Accepted, the town changes hands as a capture
    /// (ChangeOwnerOfSettlementAction.ApplyBySiege, which disbands the old garrison: its men march out) and the siege
    /// ends. Native never surrenders a starving town (starvation only wounds 10 % of the garrison a day). Disease and
    /// night desertion in the camp are SiegeAttrition's (siege_attrition); the camp's props are SiegeCampVisible's.
    /// Only the player's siege offers terms (whether AI garrisons surrender too is still the user's call).
    /// </summary>
    public class SiegeSurrender : CampaignBehaviorBase
    {
        /// <summary>Settlement id -> the campaign day its starving began, for the surrender terms (saved).</summary>
        private readonly Dictionary<string, float> _starvingSince = new Dictionary<string, float>();
        /// <summary>Sieges whose garrison has offered its terms once already (saved: a reload does not ask again).</summary>
        private readonly HashSet<string> _termsOffered = new HashSet<string>();

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickSettlementEvent.AddNonSerializedListener(this, OnDailyTickSettlement);
            CampaignEvents.OnSiegeEventEndedEvent.AddNonSerializedListener(this, OnSiegeEnded);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        /// <summary>Settlement id -> the campaign day the player last offered terms (once a day; not saved: a reload may ask
        /// again the same day, which costs nothing).</summary>
        private readonly Dictionary<string, int> _offeredOn = new Dictionary<string, int>();

        /// <summary>The player offers terms (G2 inventory S-8a, "offers or accepts terms"; siege_terms_offer): native's siege
        /// menu gains "Offer the garrison terms" in the player's own siege of a garrison alone (no lord inside) once its
        /// food runs short. The garrison weighs it: days starving, the besiegers' numbers against its own, and an empty
        /// granary. Accepted, it marches out as for its own offer (<see cref="Surrender"/>); refused, ask again tomorrow.</summary>
        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption("menu_siege_strategies", "cwe_offer_terms", "{=!}Offer the garrison terms", args =>
            {
                Settlement s = MobileParty.MainParty?.BesiegedSettlement;
                if (!BattleSettings.SiegeTermsOffer || s?.Town == null || !CanSurrender(s, s.SiegeEvent)) return false;
                args.optionLeaveType = GameMenuOption.LeaveType.Conversation;
                if (s.Town.FoodStocks > s.Town.FoodChangeWithoutMarketStocks * -10f && !s.IsStarving)
                {
                    args.IsEnabled = false;
                    args.Tooltip = new TextObject("{=!}The garrison still has food for many days.");
                }
                else if (_offeredOn.TryGetValue(s.StringId, out int day) && day == (int)CampaignTime.Now.ToDays)
                {
                    args.IsEnabled = false;
                    args.Tooltip = new TextObject("{=!}They gave their answer today.");
                }
                return true;
            }, args => OfferTerms(MobileParty.MainParty?.BesiegedSettlement), false, 3);
        }

        private void OfferTerms(Settlement s)
        {
            if (s?.Town == null || !CanSurrender(s, s.SiegeEvent)) return;
            _offeredOn[s.StringId] = (int)CampaignTime.Now.ToDays;
            float today = (float)CampaignTime.Now.ToDays;
            float starving = _starvingSince.TryGetValue(s.StringId, out float since) ? today - since : 0f;
            int besiegers = s.SiegeEvent.BesiegerCamp.GetInvolvedPartiesForEventType().Sum(p => p.MemberRoster.TotalHealthyCount);
            int garrison = Math.Max(1, s.SiegeEvent.GetSiegeEventSide(BattleSideEnum.Defender).GetInvolvedPartiesForEventType().Sum(p => p.MemberRoster.TotalHealthyCount));
            float chance = MathF.Clamp(SurrenderRules.ChanceUnclamped(starving, besiegers, garrison, s.Town.FoodStocks <= 0f, s.SiegeEvent.IsBlockadeActive),
                SurrenderRules.ChanceMin, SurrenderRules.ChanceMax);   // the rules: SurrenderRules.cs (offline tests)
            bool yes = MBRandom.RandomFloat < chance;
            Log.Info($"siege terms: the player offers {s.Name} terms -- starving {starving:F1} days, {besiegers} against {garrison}, food {s.Town.FoodStocks:F0}, chance {chance:P0}: {(yes ? "accepted" : "refused")}");
            if (yes)
            {
                InformationManager.DisplayMessage(new InformationMessage($"The garrison of {s.Name} accepts your terms.", Colors.Green));
                Surrender(s);
            }
            else InformationManager.DisplayMessage(new InformationMessage($"The garrison of {s.Name} refuses your terms -- for today.", Colors.Yellow));
        }

        /// <summary>Saved as plain strings ("id=day;..." and "id,..."), as the module's other behaviours save: no
        /// container types to define for the save system.</summary>
        public override void SyncData(IDataStore dataStore)
        {
            // (the format: SurrenderRules.cs, offline tests)
            string starving = SurrenderRules.WriteStarving(_starvingSince);
            string offered = SurrenderRules.WriteOffered(_termsOffered);
            dataStore.SyncData("cwe_siegeStarvingSince", ref starving);
            dataStore.SyncData("cwe_siegeTermsOffered", ref offered);
            if (!dataStore.IsLoading) return;
            _starvingSince.Clear();
            _termsOffered.Clear();
            SurrenderRules.ReadStarving(starving, _starvingSince);
            SurrenderRules.ReadOffered(offered, _termsOffered);
        }

        private void OnSiegeEnded(SiegeEvent siege)
        {
            string id = siege?.BesiegedSettlement?.StringId;
            if (id == null) return;
            _starvingSince.Remove(id);
            _termsOffered.Remove(id);
        }

        private void OnDailyTickSettlement(Settlement s)
        {
            if (!BattleSettings.SiegeSurrenderTerms) return;
            SiegeEvent siege = s?.SiegeEvent;
            if (siege == null) return;
            try
            {
                if (BattleSettings.SiegeSurrenderTerms) Terms(s, siege);
            }
            catch (Exception e)
            {
                Log.Info($"siege terms: {s.StringId}: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A starving garrison the player besieges offers its keys for its life -- only a garrison on its own
        /// (no lord's party inside, which would be left in an enemy town).</summary>
        private void Terms(Settlement s, SiegeEvent siege)
        {
            if (!CanSurrender(s, siege)) return;
            float today = (float)CampaignTime.Now.ToDays;
            if (!s.IsStarving)
            {
                _starvingSince.Remove(s.StringId);
                return;
            }
            if (!_starvingSince.TryGetValue(s.StringId, out float since)) _starvingSince[s.StringId] = since = today;
            // A port the besiegers' ships blockade (War Sails: SiegeEvent.IsBlockadeActive) has no supply by sea either: it
            // gives up two days sooner.
            float days = SurrenderRules.DaysBeforeTerms(BattleSettings.SiegeSurrenderDays, siege.IsBlockadeActive);
            if (!SurrenderRules.OffersTerms(today, since, days, _termsOffered.Contains(s.StringId))) return;
            _termsOffered.Add(s.StringId);
            Log.Info($"siege terms: {s.Name} has starved {today - since:F0} days{(siege.IsBlockadeActive ? " under a blockade" : "")} -- the garrison offers terms");
            // R-146 (siege_by_dialogue): the herald's terms come by word, through the captain, not a pop-up.
            if (SiegeByWord.On && SiegeByWord.Instance != null)
            {
                SiegeByWord.Instance.OfferTerms(s, () => Surrender(s));
                return;
            }
            InformationManager.ShowInquiry(new InquiryData(
                new TextObject("{=!}Terms from the walls").ToString(),
                new TextObject("{=!}The garrison of {TOWN} has starved for days. Its commander offers you the keys if his men may march out with their lives.")
                    .SetTextVariable("TOWN", s.Name).ToString(),
                true, true,
                new TextObject("{=!}Accept").ToString(), new TextObject("{=!}Refuse").ToString(),
                () => Surrender(s), null));
        }

        /// <summary>The player's own siege of a town or castle, no battle running, and nobody inside but the garrison and
        /// militia. Checked again when the answer comes (the inquiry can wait).</summary>
        private static bool CanSurrender(Settlement s, SiegeEvent siege)
        {
            if (s?.Town == null || siege == null || siege.BesiegerCamp.LeaderParty != MobileParty.MainParty) return false;
            if (s.Party.MapEvent != null || MobileParty.MainParty.MapEvent != null) return false;
            return !siege.GetSiegeEventSide(BattleSideEnum.Defender).GetInvolvedPartiesForEventType().Any(p => p.LeaderHero != null);
        }

        /// <summary>The garrison marches out; the town is the player's, as a capture; the siege and the player's
        /// siege encounter end as the native "break the siege" does.</summary>
        private static void Surrender(Settlement s)
        {
            try
            {
                if (!CanSurrender(s, s?.SiegeEvent))
                {
                    Log.Info($"siege terms: terms for {s?.StringId} no longer stand (siege over, a battle on, or a lord inside)");
                    return;
                }
                int marched = s.Town.GarrisonParty?.MemberRoster.TotalManCount ?? 0;
                // BySiege disbands the old garrison (DestroyPartyAction) and raises a new, empty one for the new owner.
                ChangeOwnerOfSettlementAction.ApplyBySiege(Hero.MainHero, Hero.MainHero, s);
                s.SiegeEvent?.FinalizeSiegeEvent();
                if (PlayerEncounter.Current != null && PlayerEncounter.Battle == null) PlayerEncounter.Finish();
                Log.Info($"siege terms: {s.Name} surrendered on terms; {marched} men marched out");
                InformationManager.DisplayMessage(new InformationMessage($"{s.Name} opens its gates. {marched} men march out.", Colors.Green));
            }
            catch (Exception e)
            {
                Log.Info($"siege terms: the surrender of {s?.StringId} failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
