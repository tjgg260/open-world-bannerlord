using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Helpers;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Two family pop-ups the campaign shows on the map screen, which is not on screen in the world (family_popups):
    /// <list type="bullet">
    /// <item><b>A marriage offer for a member of your clan.</b> The notice's click (or the offer itself, MarriageOfferCampaignBehavior.
    /// CreateMarriageOffer) fires OnMarriageOfferedToPlayerEvent, whose only listener, MapScreen.OnMarriageOfferedToPlayer, adds a
    /// Gauntlet layer to the map screen under the world (invisible) and locks the campaign's clock: the offer could not be answered
    /// and lapsed after two days, the clock frozen meanwhile. Here that handler is skipped and the offer is an inquiry: the two heroes,
    /// the consequences native lists (GetMarriageAcceptedConsequences), Accept or Decline -- the behaviour's own answers
    /// (IMarriageOfferCampaignBehavior). Shown at a natural pause (KingdomLayer's queue); an offer that lapsed or was answered
    /// meanwhile is dropped.</item>
    /// <item><b>The heir.</b> When the clan's leader dies (HeirSelectionCampaignBehavior.OnBeforeMainCharacterDied) with heirs of age,
    /// OnHeirSelectionRequestedEvent has MapScreen add the same kind of invisible layer and lock the clock for good. Here the list of
    /// heirs, best first, is a pick inquiry with native's "are you sure"; the campaign's clock is held from the death to the choice
    /// (OpenWorldCampaignContext asks <see cref="HeirPending"/>), and a list put away without a pick comes back. The pick is native's
    /// OnHeirSelectionOver (ApplyHeirSelectionAction: clan leader, items, workshops, caravans, the new main hero and party), then
    /// <see cref="TakeHeroSwitch"/> has OpenWorldPlayer replace the dead hero's agent with the heir's where he stood.</item>
    /// </list>
    /// With no heir native's own "Clan Destroyed" inquiry and game over screen already show.
    /// </summary>
    internal static class FamilyPopups
    {
        public static bool Enabled => BattleSettings.FamilyPopups && KingdomLayer.On;

        public static int OffersShown { get; private set; }
        public static int OffersAccepted { get; private set; }
        public static int OffersDeclined { get; private set; }
        public static int HeirListsShown { get; private set; }
        public static string LastHeir { get; private set; }

        /// <summary>An heir is to be chosen (the clan's leader died): the campaign's clock is held.</summary>
        public static bool HeirPending => _heirs != null;

        // ---------------------------------------------------------------- marriage offers

        private static readonly AccessTools.FieldRef<MarriageOfferCampaignBehavior, Hero> PlayerSide =
            AccessTools.FieldRefAccess<MarriageOfferCampaignBehavior, Hero>("_currentOfferedPlayerClanHero");
        private static readonly AccessTools.FieldRef<MarriageOfferCampaignBehavior, Hero> OtherSide =
            AccessTools.FieldRefAccess<MarriageOfferCampaignBehavior, Hero>("_currentOfferedOtherClanHero");

        private static Hero _offerQueuedFor;

        /// <summary>The live offer, as the behaviour holds it: your clan's hero and the other clan's. False when there is none.</summary>
        private static bool Current(out Hero mine, out Hero theirs)
        {
            mine = theirs = null;
            MarriageOfferCampaignBehavior b = Campaign.Current?.GetCampaignBehavior<MarriageOfferCampaignBehavior>();
            if (b == null) return false;
            mine = PlayerSide(b);
            theirs = OtherSide(b);
            return mine != null && theirs != null;
        }

        /// <summary>The offer is made, or its notice clicked (MapScreen.OnMarriageOfferedToPlayer, skipped in the world): an inquiry at
        /// the next natural pause, once for the offer.</summary>
        public static void Offered()
        {
            if (!Enabled || !Current(out Hero mine, out Hero theirs) || _offerQueuedFor == mine) return;
            _offerQueuedFor = mine;
            KingdomLayer.Enqueue(() => ShowOffer(mine, theirs));
        }

        private static void ShowOffer(Hero mine, Hero theirs)
        {
            if (!Current(out Hero m, out Hero t) || m != mine || t != theirs)
            {
                _offerQueuedFor = null;   // lapsed, answered or called off while it waited
                return;
            }
            IMarriageOfferCampaignBehavior behaviour = Campaign.Current.GetCampaignBehavior<IMarriageOfferCampaignBehavior>();
            var text = new StringBuilder();
            text.AppendLine($"{mine.Name} ({(int)mine.Age}) of your clan is offered the hand of {theirs.Name} ({(int)theirs.Age}) of the {theirs.Clan.Name}.");
            try
            {
                text.AppendLine().AppendLine(new TextObject("{=Lm6Mkhru}Consequences").ToString());
                foreach (TextObject c in behaviour?.GetMarriageAcceptedConsequences() ?? new MBBindingList<TextObject>()) text.AppendLine("- " + c);
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: the marriage offer's consequences not listed: {e.GetType().Name}: {e.Message}");
            }
            OffersShown++;
            Log.Info($"kingdom: marriage offer shown -- {mine.Name} and {theirs.Name} of {theirs.Clan.Name}");
            InformationManager.ShowInquiry(new InquiryData(GameTexts.FindText("str_marriage_offer_from_clan").SetTextVariable("CLAN_NAME", theirs.Clan.Name).ToString(), text.ToString().TrimEnd(),
                true, true, new TextObject("{=Y94H6XnK}Accept").ToString(), new TextObject("{=cOgmdp9e}Decline").ToString(),
                () => Answer(behaviour, mine, true), () => Answer(behaviour, mine, false)));
        }

        private static void Answer(IMarriageOfferCampaignBehavior behaviour, Hero mine, bool accept)
        {
            _offerQueuedFor = null;
            try
            {
                if (accept) { behaviour.OnMarriageOfferAcceptedOnPopUp(); OffersAccepted++; }
                else { behaviour.OnMarriageOfferDeclinedOnPopUp(); OffersDeclined++; }
                Log.Info($"kingdom: marriage offer for {mine.Name} {(accept ? "accepted" : "declined")}");
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: answering the marriage offer failed: {e.GetType().Name}: {e.Message}");
            }
        }

        // ---------------------------------------------------------------- the heir

        private static Dictionary<Hero, int> _heirs;
        private static Hero _mainBefore;
        private static bool _switch;

        /// <summary>OnHeirSelectionRequestedEvent (MapScreen's handler skipped in the world): the choice is asked for at once.</summary>
        public static void HeirRequested(Dictionary<Hero, int> heirs)
        {
            _heirs = heirs;
            Log.Info($"kingdom: the clan's leader is dead -- {heirs?.Count ?? 0} heir(s) to choose from; the campaign's clock is held");
        }

        /// <summary>KingdomLayer.Tick, each campaign tick: the list, whenever none is up and the world is on screen.</summary>
        public static void Tick()
        {
            if (_heirs == null) return;
            if (!Enabled || _heirs.Count == 0) { _heirs = null; return; }
            if (InformationManager.IsAnyInquiryActive() || !(ScreenManager.TopScreen is MissionScreen)) return;
            // (The captor's "off with your head" is still being said: the choice comes after the talk, or the heir's agent would take over under it.)
            if (BattleSettings.DeathFixes && Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return;
            ShowHeirs();
        }

        private static void ShowHeirs()
        {
            List<InquiryElement> elements = _heirs.OrderByDescending(kv => kv.Value).Select(kv => new InquiryElement(kv.Key, Describe(kv.Key), null)).ToList();
            HeirListsShown++;
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(new TextObject("{=2maftPJP}Assign As Clan & Faction Leader").ToString(),
                new TextObject("{=!}The clan's leader has died. Who plays on?").ToString(), elements, false, 1, 1,
                new TextObject("{=KXQ7Mvec}Select As Main Character").ToString(), "",
                picked =>
                {
                    if (picked.FirstOrDefault()?.Identifier is Hero heir) Confirm(heir);
                },
                null), false);
        }

        private static string Describe(Hero heir)
        {
            string relation = "";
            try { relation = ", " + CampaignUIHelper.GetHeroRelationToHeroText(heir, Hero.MainHero, uppercaseFirst: false); }
            catch (Exception) { }
            return $"{heir.Name}, {(int)heir.Age}{relation}";
        }

        private static void Confirm(Hero heir)
        {
            TextObject sure = new TextObject("{=GEvP9i5f}You will play on as {HEIR.NAME}.");
            StringHelpers.SetCharacterProperties("HEIR", heir.CharacterObject, sure);
            InformationManager.ShowInquiry(new InquiryData(GameTexts.FindText("str_decision").ToString(), sure.ToString() + " " + new TextObject("{=awjomtnJ}Are you sure?"),
                true, true, GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(), () => Choose(heir), null));
        }

        private static void Choose(Hero heir)
        {
            _mainBefore = Hero.MainHero;
            _heirs = null;
            LastHeir = heir.Name.ToString();
            Log.Info($"kingdom: {heir.Name} chosen to play on");
            try
            {
                CampaignEventDispatcher.Instance.OnHeirSelectionOver(heir);   // native's: ApplyHeirSelectionAction.ApplyByDeath
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: applying the heir failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            HeroChanged(_mainBefore);
        }

        /// <summary>The main hero has changed (an heir by death, or by retirement: Realm/RetirementPlace): the world follows.</summary>
        internal static void HeroChanged(Hero before)
        {
            if (BattleSettings.DeathFixes) Tidy();
            _switch = Hero.MainHero != before;
            Log.Info($"kingdom: the main hero is now {Hero.MainHero?.Name} (was {before?.Name}); main party {TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.Name}");
        }

        /// <summary>Nothing of the old hero's is left over the heir: an encounter of the old party's would show its menu over the world with time held, and its Leave
        /// would throw (no settlement holds the new main party). DeathHandover.Dying keeps new ones from starting; this is for one that was there all the same.</summary>
        private static void Tidy()
        {
            try
            {
                if (TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Current != null)
                {
                    Log.Info($"kingdom: the old hero's encounter is ended (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                    TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Finish(true);
                }
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: ending the old hero's encounter threw {e.GetType().Name}: {e.Message}");
            }
            try
            {
                if (Campaign.Current.CurrentMenuContext != null) TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: closing the old hero's menu threw {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>OpenWorldPlayer, each frame: true once after an heir took over -- the dead hero's agent is replaced by the heir's.</summary>
        public static bool TakeHeroSwitch()
        {
            if (!_switch) return false;
            _switch = false;
            return true;
        }

        /// <summary>A new campaign or a load: nothing carried over.</summary>
        public static void Reset()
        {
            _offerQueuedFor = null;
            _heirs = null;
            _switch = false;
        }
    }
}
