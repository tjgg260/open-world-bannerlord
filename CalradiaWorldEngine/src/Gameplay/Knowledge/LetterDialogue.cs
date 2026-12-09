using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160 living letters (tools/design/LIVING_LETTERS.md; switch living_letters): the talk. Dialogue only, no menus.
    /// <list type="bullet">
    /// <item><b>Giving it:</b> to a companion riding with the player, "I need you to carry a letter for me, yourself": to whom (the
    /// lords and ladies he has met and his own kin, nearest first, with the cost of the road), then what it says (good wishes, a
    /// request for news, ride with me, meet me here, a letter home). She says how long she expects to be and sets out when the
    /// talk ends.</item>
    /// <item><b>Meeting her on the road:</b> she still carries it ("Ride on" or "Give it back and fall in"), or she is back.</item>
    /// <item><b>The answer:</b> "What answer do you bring?": she tells it in her own words, and falls in with her escort when the
    /// talk ends.</item>
    /// </list>
    /// </summary>
    internal static class LetterDialogue
    {
        private static Hero _to;
        private static string _reply = "";
        private static bool _sending;
        private static Couriers.Errand _met;
        // R-160 delta (living_letters_any_bearer): who carries it when it is not the companion spoken to, whether the one spoken to
        // is himself the bearer, and the hub the talk goes back to.
        private static Couriers.Offer _offer;
        private static bool _offerSpeaks;
        private const string HubHero = "hero_main_options", HubKeeper = "tavernkeeper_talk", HubFolk = "town_or_village_player", HubPilgrim = "cwe_alive_pilgrim";
        private static readonly string[] Hubs = { HubHero, HubKeeper, HubFolk, HubPilgrim };
        private static string _back = HubHero;

        public static int Given { get; private set; }
        public static int GivenHired { get; private set; }
        public static int Asked { get; private set; }
        public static string LastReply => _reply;

        public static void AddDialogs(CampaignGameStarter st)
        {
            // ---- giving the letter
            st.AddPlayerLine("cwe_ll_give", "hero_main_options", "cwe_ll_list", "{=cwe_ll_give}I need you to carry a letter for me, yourself.",
                CanGive, () => { Begin(null, false, HubHero); ConversationSentence.SetObjectsToRepeatOver(Couriers.Recipients(Hero.OneToOneConversationHero).Cast<object>().ToList(), 5); }, 126);
            AddAnyBearer(st);
            st.AddDialogLine("cwe_ll_to_any", "cwe_ll_list", "cwe_ll_pick", "{=!}{CWE_LL_WHOM}", () => _offer != null, null, 110);
            st.AddDialogLine("cwe_ll_to", "cwe_ll_list", "cwe_ll_pick", "{=cwe_ll_to}Gladly. To whom?", null, null);
            st.AddRepeatablePlayerLine("cwe_ll_item", "cwe_ll_pick", "cwe_ll_kind", "{=!}{CWE_LL_ITEM}", "{=cwe_more}Someone else.", "cwe_ll_list",
                ItemCondition, () => _to = ConversationSentence.SelectedRepeatObject as Hero);
            st.AddPlayerLine("cwe_ll_never", "cwe_ll_pick", "cwe_ll_no", "{=cwe_never}Never mind.", null, null);
            st.AddDialogLine("cwe_ll_say", "cwe_ll_kind", "cwe_ll_kind_pick", "{=cwe_ll_say}And what shall it say?", null, null);
            Kind(st, LetterRules.Goodwill, "{=cwe_ll_goodwill}My good wishes, and that I count {CWE_LL_HIM} a friend.");
            Kind(st, LetterRules.News, "{=cwe_ll_news}Ask what news there is, and how things stand.");
            Kind(st, LetterRules.Follow, "{=cwe_ll_follow}Ask {CWE_LL_HIM} to join me, and ride with me a while.");
            Kind(st, LetterRules.Meet, "{=cwe_ll_meet}Ask {CWE_LL_HIM} to meet me at {CWE_LL_PLACE}.");
            Kind(st, LetterRules.Home, "{=cwe_ll_home}That I think of home. Ask how the house fares.");
            st.AddPlayerLine("cwe_ll_never2", "cwe_ll_kind_pick", "cwe_ll_no", "{=cwe_never}Never mind.", null, null);
            st.AddDialogLine("cwe_ll_go", "cwe_ll_reply", "close_window", "{=!}{CWE_LL_REPLY}", () => _sending && SetReply(), null);
            foreach (string hub in Hubs)
            {
                string h = hub;
                st.AddDialogLine("cwe_ll_cant_" + h, "cwe_ll_reply", h, "{=!}{CWE_LL_REPLY}", () => !_sending && _back == h && SetReply(), null);
                st.AddDialogLine("cwe_ll_no_line_" + h, "cwe_ll_no", h, "{=cwe_ll_no}As you wish.", () => _back == h, null);
            }

            // ---- meeting her (or him) while out, and the answer
            st.AddDialogLine("cwe_ll_start_back", "start", "cwe_ll_back", "{=!}{CWE_LL_GREET}", () => Met(LetterRules.Stage.Back), null, 205);
            st.AddDialogLine("cwe_ll_start_out", "start", "cwe_ll_out", "{=!}{CWE_LL_GREET}", () => Met(LetterRules.Stage.Outbound), null, 205);
            st.AddPlayerLine("cwe_ll_ask", "cwe_ll_back", "cwe_ll_answer", "{=cwe_ll_ask}What answer do you bring?", null, Ask);
            st.AddDialogLine("cwe_ll_answer_line", "cwe_ll_answer", "cwe_ll_done", "{=!}{CWE_LL_REPLY}", SetReply, null);
            st.AddPlayerLine("cwe_ll_fall_in", "cwe_ll_done", "close_window", "{=cwe_ll_fall_in}You have done well. Rest, and fall in.",
                () => _met == null || LetterRules.RejoinsRoster(_met.BearerKind), null);
            st.AddPlayerLine("cwe_ll_go_home", "cwe_ll_done", "close_window", "{=cwe_ll_go_home}You have earned your pay. Go home safely.",
                () => _met != null && !LetterRules.RejoinsRoster(_met.BearerKind), null);
            st.AddPlayerLine("cwe_ll_ride_on", "cwe_ll_out", "close_window", "{=cwe_ll_ride_on}Ride on, then. Go safely.", null, null);
            st.AddPlayerLine("cwe_ll_call_off", "cwe_ll_out", "close_window", "{=cwe_ll_call_off}Give it back to me. The letter can wait.", null,
                () =>
                {
                    Couriers.Errand e = _met;
                    if (Couriers.Hired(e)) Couriers.CallOffHired(e);   // (he ends once the encounter is over)
                    else AfterTalk(() => Couriers.CallOff(e));
                });
        }

        // ---------------------------------------------------------------- anyone can carry it (living_letters_any_bearer)

        /// <summary>The five ways to give a letter to someone other than a companion: a companion picks one of the men, a lord or a
        /// notable lends his man, an innkeeper finds a runner, a townsman runs it himself or a villager's boy does, a pilgrim takes it
        /// on his way. Each opens the shipped "to whom, and what shall it say".</summary>
        private static void AddAnyBearer(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_ll_soldier", HubHero, "cwe_ll_list", "{=cwe_ll_soldier}Pick one of the men to carry a letter for me.",
                () => Can(CompanionPicks(), out _), () => Start(Couriers.SoldierOffer(), false, HubHero, o =>
                    $"{o.Name ?? "One of the " + o.Troop.Name} will take it, with a comrade. To whom?"), 125);
            st.AddPlayerLine("cwe_ll_lend", HubHero, "cwe_ll_list", "{=cwe_ll_lend}Would you lend me one of your men to carry a letter?",
                () => Can(LendsMan(), out _), () => Start(Couriers.LordsManOffer(Hero.OneToOneConversationHero), false, HubHero, o =>
                    $"One of my riders will take it, for your sake. {(Hero.OneToOneConversationHero.IsLord ? "Remember the favour." : "You will owe me.")} To whom?"), 124);
            st.AddPlayerLine("cwe_ll_keeper", HubKeeper, "cwe_ll_list", "{=cwe_ll_keeper}Can you find me a runner to carry a letter?",
                () => Can(Runner(false), out _), () => Start(Runner(false), false, HubKeeper, o => "There's always a lad here looking for coin. To whom?"), 110);
            st.AddPlayerLine("cwe_ll_folk_run", HubFolk, "cwe_ll_list", "{=cwe_ll_folk_run}Would you run a letter for me? I'll pay.",
                () => Can(Runner(true), out _), () => Start(Runner(true), true, HubFolk, o => "For coin, gladly. To whom?"), 110);
            st.AddPlayerLine("cwe_ll_folk_boy", HubFolk, "cwe_ll_list", "{=cwe_ll_folk_boy}Is there a boy here who'd run a letter for a coin or two?",
                () => Can(Boy(), out _), () => Start(Boy(), false, HubFolk, o => "My boy will, if it's not too far. To whom?"), 110);
            st.AddPlayerLine("cwe_ll_pilgrim", HubPilgrim, "cwe_ll_list", "{=cwe_ll_pilgrim}Would you carry a letter on your way?",
                () => Can(PilgrimOffer(), out _), () => Start(PilgrimOffer(), true, HubPilgrim, o => "If it lies on my road. To whom shall it go?"), 110);
        }

        private static void Begin(Couriers.Offer o, bool speaks, string back)
        {
            _offer = o;
            _offerSpeaks = speaks;
            _back = back;
            _to = null;
        }

        private static void Start(Couriers.Offer o, bool speaks, string back, Func<Couriers.Offer, string> whom)
        {
            Begin(o, speaks, back);
            if (o == null) return;
            MBTextManager.SetTextVariable("CWE_LL_WHOM", whom(o));
            ConversationSentence.SetObjectsToRepeatOver(Couriers.RecipientsFor(o).Cast<object>().ToList(), 5);
        }

        /// <summary>The offer can be taken up now: the switch, no fight, and someone in his reach to write to.</summary>
        private static bool Can(Couriers.Offer o, out string why)
        {
            why = "";
            if (o == null || !Couriers.AnyBearerOn || MobileParty.MainParty?.MapEvent != null) return false;
            return Couriers.RecipientsFor(o).Count > 0;
        }

        private static Couriers.Offer CompanionPicks()
        {
            Hero h = Hero.OneToOneConversationHero;
            return h != null && h.IsPlayerCompanion && h.PartyBelongedTo == MobileParty.MainParty && !h.IsWounded ? Couriers.SoldierOffer() : null;
        }

        private static Couriers.Offer LendsMan()
        {
            Hero h = Hero.OneToOneConversationHero;
            if (h == null || h.IsPlayerCompanion || h.Clan == Clan.PlayerClan || h.IsPrisoner || h.IsChild) return null;
            if (h.MapFaction != null && Hero.MainHero.MapFaction != null && h.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return null;
            bool lord = h.IsLord && h.GetRelationWithPlayer() >= LetterRules.LendRelation;
            return lord || h.IsNotable ? Couriers.LordsManOffer(h) : null;
        }

        /// <summary>A runner from this town: the townsman spoken to (himself), or one the innkeeper finds.</summary>
        private static Couriers.Offer Runner(bool himself)
        {
            Settlement s = Settlement.CurrentSettlement;
            if (s == null || !s.IsTown || Hero.OneToOneConversationHero != null) return null;
            CharacterObject c = himself ? CharacterObject.OneToOneConversationCharacter : s.Culture?.Townsman;
            if (c == null || c.IsHero || (himself && c.Occupation != Occupation.Townsfolk)) return null;
            return new Couriers.Offer { Kind = LetterRules.ByRunner, Troop = c, Home = s };
        }

        /// <summary>A villager's boy: a young man of the village's culture, on foot.</summary>
        private static Couriers.Offer Boy()
        {
            Settlement s = Settlement.CurrentSettlement;
            CharacterObject spoken = CharacterObject.OneToOneConversationCharacter;
            if (s == null || !s.IsVillage || Hero.OneToOneConversationHero != null || spoken == null || spoken.IsHero) return null;
            CharacterObject c = s.Culture?.Villager ?? spoken;
            return c == null ? null : new Couriers.Offer { Kind = LetterRules.ByBoy, Troop = c, Home = s };
        }

        /// <summary>The pilgrim spoken to on the road, himself.</summary>
        private static Couriers.Offer PilgrimOffer()
        {
            CharacterObject c = CharacterObject.OneToOneConversationCharacter;
            if (c == null || c.IsHero || Hero.OneToOneConversationHero != null) return null;
            return new Couriers.Offer { Kind = LetterRules.ByPilgrim, Troop = c, Home = Settlement.CurrentSettlement ?? LogFacts.Nearest(MobileParty.MainParty.Position.ToVec2()) };
        }

        private static void Kind(CampaignGameStarter st, string kind, string text) =>
            st.AddPlayerLine("cwe_ll_" + kind + "_pick", "cwe_ll_kind_pick", "cwe_ll_reply", text, () => KindCondition(kind), () => Choose(kind));

        // ---------------------------------------------------------------- giving

        private static bool CanGive()
        {
            Hero h = Hero.OneToOneConversationHero;
            return Couriers.LettersOn && h != null && h.IsPlayerCompanion && h.PartyBelongedTo == MobileParty.MainParty && !h.IsWounded &&
                   Couriers.ErrandOf(h) == null && Couriers.Recipients(h).Count > 0;
        }

        private static bool ItemCondition()
        {
            if (!(ConversationSentence.CurrentProcessedRepeatObject is Hero h)) return false;
            Settlement near = h.CurrentSettlement ?? LogFacts.Nearest(LogFacts.WhereIs(h));
            int days = _offer == null ? Couriers.DaysAway(h) : Couriers.DaysAway(h, _offer);
            int cost = _offer == null ? Couriers.LetterCost(h) : Couriers.CostOf(h, _offer);
            string where = h.CurrentSettlement != null ? $"at {near?.Name}" : $"near {near?.Name}";
            string price = cost > 0 ? $"{cost} {(cost == 1 ? "denar" : "denars")}" : "a favour";
            ConversationSentence.SelectedRepeatLine.SetTextVariable("CWE_LL_ITEM",
                $"{h.Name}{(h.Clan != null && h.Clan != Clan.PlayerClan ? " of the " + h.Clan.Name : "")}, {where} ({days} {(days == 1 ? "day" : "days")}, {price})");
            return true;
        }

        private static bool KindCondition(string kind)
        {
            if (_to == null || !Couriers.MayWrite(kind, _to, out _)) return false;
            MBTextManager.SetTextVariable("CWE_LL_HIM", _to.IsFemale ? "her" : "him");
            if (kind == LetterRules.Meet)
            {
                Settlement here = Settlement.CurrentSettlement ?? LogFacts.Nearest(MobileParty.MainParty.Position.ToVec2());
                if (here == null) return false;
                MBTextManager.SetTextVariable("CWE_LL_PLACE", here.Name);
            }
            return true;
        }

        /// <summary>The letter is chosen: she answers now, and sets out when the talk has ended (her agent must not change parties in
        /// mid-sentence).</summary>
        private static void Choose(string kind)
        {
            Hero bearer = Hero.OneToOneConversationHero, to = _to;
            if (_offer != null)
            {
                Couriers.Offer o = _offer;
                _sending = Couriers.CanSendHired(o, to, kind, out _, out string whyNot);
                if (!_sending) { _reply = $"It can't be done: {whyNot}."; return; }
                int d = Couriers.DaysAway(to, o);
                _reply = _offerSpeaks && LetterRules.ComesBack(o.Kind)
                    ? (d <= 1 ? "I'll be off at once. Look for me by tomorrow night." : $"I'll be off at once. Look for me in {d} days or so.")
                    : LetterRules.SetsOut(o.Kind, d);
                AfterTalk(() => GiveHired(o, to, kind));
                return;
            }
            _sending = Couriers.CanSend(bearer, to, kind, out _, out string why);
            if (!_sending) { _reply = $"I can't: {why}."; return; }
            int days = Couriers.DaysAway(to);
            _reply = days <= 1 ? $"I'll ride at once. Look for me again by tomorrow night." : $"I'll ride at once. Look for me again in {days} days or so.";
            AfterTalk(() => Give(bearer, to, kind));
        }

        /// <summary>A heroless bearer sets out (tests call it too).</summary>
        public static Couriers.Errand GiveHired(Couriers.Offer o, Hero to, string kind)
        {
            Couriers.Errand e = Couriers.SendByHired(o, to, kind, out string why);
            if (e != null) GivenHired++;
            else Log.Info($"letters: {o?.Kind} bearer did not set out after all: {why}");
            return e;
        }

        /// <summary>She sets out (tests call it too: the same step the talk's end runs).</summary>
        public static Couriers.Errand Give(Hero bearer, Hero to, string kind)
        {
            Couriers.Errand e = Couriers.SendByBearer(bearer, to, kind, out string why);
            if (e != null) Given++;
            else Log.Info($"letters: {bearer?.Name} did not set out after all: {why}");
            return e;
        }

        private static bool SetReply()
        {
            MBTextManager.SetTextVariable("CWE_LL_REPLY", _reply);
            return true;
        }

        // ---------------------------------------------------------------- met on the road, and the answer

        private static bool Met(LetterRules.Stage stage)
        {
            Hero h = Hero.OneToOneConversationHero;
            if (KnowledgeBehavior.Instance == null) return false;
            if (h == null) return MetHired(stage);
            Couriers.Errand e = Couriers.ErrandOf(h);
            if (e == null || e.Party == null || h.PartyBelongedTo == MobileParty.MainParty || LetterRules.StageOf(e.Returning, e.Back) != stage) return false;
            _met = e;
            Hero to = string.IsNullOrEmpty(e.Target) ? null : Hero.Find(e.Target);
            string greet = stage == LetterRules.Stage.Outbound ? $"I still carry your letter for {to?.Name}. Is something amiss?"
                : e.Undelivered ? "I am back, and sooner than I hoped."
                : $"I am back. I found {to?.Name}.";
            MBTextManager.SetTextVariable("CWE_LL_GREET", greet);
            return true;
        }

        /// <summary>A heroless bearer met on the road (the hail's encounter opens the talk with his party).</summary>
        private static bool MetHired(LetterRules.Stage stage)
        {
            Couriers.Errand e = Couriers.HiredErrandOf(MobileParty.ConversationParty ?? TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.EncounteredMobileParty);
            if (e == null || e.Told || e.LeaveAt > 0 || LetterRules.StageOf(e.Returning, e.Back) != stage) return false;
            _met = e;
            Hero to = string.IsNullOrEmpty(e.Target) ? null : Hero.Find(e.Target);
            string greet = stage == LetterRules.Stage.Outbound ? $"I still carry your letter for {to?.Name}, my lord."
                : e.Undelivered ? "My lord, I bring your letter back."
                : $"My lord, an answer from {to?.Name}.";
            MBTextManager.SetTextVariable("CWE_LL_GREET", greet);
            return true;
        }

        private static void Ask()
        {
            Couriers.Errand e = _met;
            if (e == null) { _reply = "There is nothing to tell."; return; }
            Couriers.MetOnTheRoad(e);
            _reply = string.IsNullOrEmpty(e.Answer) ? "There was no answer." : e.Answer;
            if (e.AiiReply != null)
            {
                Hero to = Hero.Find(e.Target ?? "");
                _reply = $"I bring {to?.Name}'s own letter, sealed. {_reply}";
            }
            Asked++;
            Log.Info($"letters: #{e.Id} the player asked what answer {Couriers.NameOf(e)} brings: {_reply}");
            ShowScroll();
            if (Couriers.Hired(e))
            {
                e.Told = true;   // (he falls in or rides home once the encounter is over: Couriers.HiredTold)
                AfterTalk(() => { HideScroll(); Couriers.AiiHandOver(e); });
                return;
            }
            AfterTalk(() => { HideScroll(); Couriers.AiiHandOver(e); Couriers.Rejoin(e, "the answer was told"); });
        }

        // ---------------------------------------------------------------- the letter in her hand

        private static Agent _scrollAgent;
        private static int _scrollIndex = -1;
        public static int ScrollsShown { get; private set; }

        /// <summary>While she tells the answer she holds the reply: native's scroll (the carry_scroll prefab) in her off hand, and
        /// native's reading pose (act_reader) where her action set has it and she is on foot. The pairing of that clip and that
        /// prop for a letter is from Nuntius: Living Letters by FrannCC (with permission); here it is done with the agent's own
        /// calls (as the town crier's book, Alive/Crier), not on the raw skeleton. Hidden again when the talk ends.</summary>
        private static void ShowScroll()
        {
            try
            {
                if (!(Campaign.Current?.ConversationManager?.OneToOneConversationAgent is Agent a) || !a.IsActive() || a.Monster == null) return;
                if (!GameEntity.PrefabExists("carry_scroll")) return;
                if (_scrollAgent == a && _scrollIndex >= 0) a.SetSynchedPrefabComponentVisibility(_scrollIndex, true);
                else
                {
                    _scrollIndex = a.AddSynchedPrefabComponentToBone("carry_scroll", a.Monster.OffHandItemBoneIndex);
                    _scrollAgent = a;
                }
                ScrollsShown++;
                if (a.MountAgent == null)
                {
                    ActionIndexCache read = ActionIndexCache.Create("act_reader");
                    if (MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in read)) a.SetActionChannel(0, in read, true);
                }
            }
            catch (Exception ex) { Log.Info($"letters: the scroll was not shown: {ex.GetType().Name}: {ex.Message}"); }
        }

        private static void HideScroll()
        {
            try
            {
                Agent a = _scrollAgent;
                if (a == null || _scrollIndex < 0 || !a.IsActive()) { _scrollAgent = null; _scrollIndex = -1; return; }
                a.SetSynchedPrefabComponentVisibility(_scrollIndex, false);
                ActionIndexCache read = ActionIndexCache.Create("act_reader");
                if (a.GetCurrentAction(0) == read) a.SetActionChannel(0, ActionIndexCache.act_none, true);
            }
            catch (Exception ex) { Log.Info($"letters: the scroll was not put away: {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>Runs once the conversation has ended (never inside it: parties change and agents are re-made).</summary>
        private static void AfterTalk(Action act)
        {
            ConversationManager cm = Campaign.Current?.ConversationManager;
            void Run()
            {
                try { act(); }
                catch (Exception ex) { Log.Info($"letters: after the talk: {ex.GetType().Name}: {ex.Message}"); }
            }
            if (cm != null && cm.IsConversationInProgress) cm.ConversationEndOneShot += Run;
            else Run();
        }
    }
}
