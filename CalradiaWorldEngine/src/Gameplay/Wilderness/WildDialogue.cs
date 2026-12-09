using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Survival;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.LogEntries;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// Talking to the people of the wilderness sites (WILDERNESS_DESIGN.md 5.3-5.5). Their start lines outrank the
    /// native ones (the inn's keeper is a native tavernkeeper character, whose native lines read the current settlement,
    /// which there isn't out here); each works from the site's owner (decision 9 recommended: the inn has its own cast,
    /// using its owner town's data):
    /// <list type="bullet">
    /// <item><b>Innkeeper</b>: a night's rest (the camp rest, with the inn's bed: 10 wounded men and the heroes' wounds
    /// mended at once, as a fortification heals in a day), a round of drinks (+2 recent morale, as a town tavern), news
    /// from the road (the knowledge layer's talk of the owner town and the parties passing, else the last chat lines),
    /// and the owner town's mercenaries (they drink here; the town's pool is shared, not doubled).</item>
    /// <item><b>Trader</b> at a trading post: the owner town's market, through the native trade screen (the town's
    /// gold and goods: its branch office).</item>
    /// <item><b>Toll guard</b>: a toll of 5 denars and 1 for every 10 men, paid into the owner's trade tax (native
    /// tariff income); refusing is a crime with the owner's realm (decision 5 recommended: the player only, a flat
    /// fee). Paid once a day.</item>
    /// <item><b>Watchmen</b> at forts and towers, and the folk at working sites, camps and hermitages: a line in their
    /// voice, then the townsfolk hub (with dialogue_ask, "I have some questions...").</item>
    /// </list>
    /// Actions that open a screen or a menu (rest, trade) run when the conversation has closed.
    /// </summary>
    public static class WildDialogue
    {
        private static WildernessLife.Live _site;
        private static Action _after;
        private static int _mercs, _mercCost;
        private static CharacterObject _mercType;

        public static int Rests { get; private set; }
        public static int Rounds { get; private set; }
        public static int Trades { get; private set; }
        public static int TollsPaid { get; private set; }
        public static int TollsRefused { get; private set; }
        public static int Hired { get; private set; }
        public static string LastAnswer { get; private set; } = "";

        public static void AddDialogs(CampaignGameStarter st)
        {
            // The innkeeper (the first of an inn's or relay post's people).
            st.AddDialogLine("cwe_wild_inn_start", "start", "cwe_wild_inn", "{=!}{CWE_WILD_GREET}", () => Is("inn", 0) || Is("relay_post", 0), null, 200);
            st.AddPlayerLine("cwe_wild_inn_rest", "cwe_wild_inn", "cwe_wild_inn_rest_r", "{=cwe_wild_rest}I'd like a bed for the night, and room for my men.", null, Rest);
            st.AddDialogLine("cwe_wild_inn_rest_r", "cwe_wild_inn_rest_r", "close_window", "{=cwe_wild_rest_r}There's straw enough for all. Sleep well.", null, null);
            st.AddPlayerLine("cwe_wild_inn_drink", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_drink}A round of drinks for my men. ({CWE_WILD_ROUND} denars)", RoundCondition, Round, 100, RoundClickable);
            st.AddPlayerLine("cwe_wild_inn_news", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_news}What news from the road?", null, News);
            st.AddPlayerLine("cwe_wild_inn_road", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_road}What's the road like ahead?", () => Is("inn", 0) && _site != null && Alive.LandMeetings.KeeperSays(_site.Site.At, false) != null,
                () => LastAnswer = Alive.LandMeetings.KeeperSays(_site.Site.At, true) ?? "Dry enough.");   // (R-125: the land's own robberies and lonely stretches)
            st.AddPlayerLine("cwe_wild_inn_meal", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_meal}A hot meal for us all. ({CWE_WILD_MEAL} denars)", MealCondition, Meal, 100, MealClickable);
            st.AddPlayerLine("cwe_wild_inn_mercs", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_mercs}Are there fighting men looking for work?", () => Is("inn", 0), Mercenaries);
            st.AddPlayerLine("cwe_wild_inn_hire", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_hire}I'll hire them. ({CWE_WILD_HIRE} denars)", HireCondition, Hire, 100, HireClickable);
            // R-156 4c (road_post_talk): the relay post's ostler sells remounts and changes blown horses (MarchPaces' costs)
            st.AddPlayerLine("cwe_wild_relay_remounts", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_remounts}I need remounts. ({CWE_WILD_REMOUNTS} horses, {CWE_WILD_REMOUNT_COST} denars)", RemountCondition, BuyRemounts, 100, RemountClickable);
            st.AddPlayerLine("cwe_wild_relay_change", "cwe_wild_inn", "cwe_wild_inn_reply", "{=cwe_wild_change}Our horses are blown. Change them for rested ones. ({CWE_WILD_CHANGE} denars)", ChangeCondition, ChangeHorses, 100, ChangeClickable);
            st.AddPlayerLine("cwe_wild_inn_bye", "cwe_wild_inn", "close_window", "{=cwe_wild_bye}Farewell.", null, null, 1);
            st.AddDialogLine("cwe_wild_inn_reply", "cwe_wild_inn_reply", "cwe_wild_inn", "{=!}{CWE_WILD_ANSWER}", () => { MBTextManager.SetTextVariable("CWE_WILD_ANSWER", LastAnswer); return true; }, null);

            // The trader at a trading post.
            st.AddDialogLine("cwe_wild_trader_start", "start", "cwe_wild_trader", "{=!}{CWE_WILD_GREET}", () => Is("trading_post", 0), null, 200);
            st.AddPlayerLine("cwe_wild_trader_trade", "cwe_wild_trader", "close_window", "{=cwe_wild_trade}Let me see your goods.", null, Trade);
            st.AddPlayerLine("cwe_wild_trader_bye", "cwe_wild_trader", "close_window", "{=cwe_wild_bye}Farewell.", null, null, 1);

            // The toll.
            st.AddDialogLine("cwe_wild_toll_start", "start", "cwe_wild_toll", "{=!}{CWE_WILD_GREET}", () => Is("toll", 0), null, 200);
            st.AddPlayerLine("cwe_wild_toll_pay", "cwe_wild_toll", "close_window", "{=cwe_wild_toll_pay}Here. ({CWE_WILD_TOLL} denars)", TollCondition, PayToll, 100, TollClickable);
            st.AddPlayerLine("cwe_wild_toll_refuse", "cwe_wild_toll", "cwe_wild_toll_refused", "{=cwe_wild_toll_no}I'm not paying.", TollCondition, RefuseToll);
            st.AddPlayerLine("cwe_wild_toll_bye", "cwe_wild_toll", "close_window", "{=cwe_wild_bye}Farewell.", null, null, 1);
            st.AddDialogLine("cwe_wild_toll_refused", "cwe_wild_toll_refused", "close_window", "{=!}{CWE_WILD_ANSWER}", () => { MBTextManager.SetTextVariable("CWE_WILD_ANSWER", LastAnswer); return true; }, null);
            // R-156 4c (road_post_talk): a man of the owner's realm passes in its service; anyone may try his tongue once a day
            st.AddPlayerLine("cwe_wild_toll_service", "cwe_wild_toll", "cwe_wild_toll_reply", "{=cwe_wild_toll_service}I ride in the service of {CWE_WILD_REALM}.", ServiceCondition, PassInService, 110);
            st.AddPlayerLine("cwe_wild_toll_talk", "cwe_wild_toll", "cwe_wild_toll_reply", "{=cwe_wild_toll_talk}Come now. Surely a traveller's word is worth more than a few coins?", TalkCondition, TalkPast, 90);
            st.AddDialogLine("cwe_wild_toll_reply", "cwe_wild_toll_reply", "cwe_wild_toll", "{=!}{CWE_WILD_ANSWER}", () => { MBTextManager.SetTextVariable("CWE_WILD_ANSWER", LastAnswer); return true; }, null);

            // Everyone else at a site: a line in their voice, then the townsfolk hub.
            st.AddDialogLine("cwe_wild_folk_start", "start", "town_or_village_player", "{=!}{CWE_WILD_GREET}", () => Is(null, -1), null, 190);
        }

        // ---------------------------------------------------------------- who

        /// <summary>The conversation is with a site's person: of this kind (null: any) and this slot (-1: any). Sets
        /// the greeting.</summary>
        private static bool Is(string kind, int slot)
        {
            if (!BattleSettings.Wilderness) return false;
            // (A native map conversation's partner is a MapConversationAgent, not an Agent: a hard cast threw out of every such talk.)
            Agent a = Campaign.Current.ConversationManager.OneToOneConversationAgent as Agent;
            if (a == null) return false;
            WildernessLife.Live l = WildernessLife.Instance?.Of(a);
            if (l == null) return false;
            if (kind != null && l.Site.Kind != kind) return false;
            int index = l.Slot.TryGetValue(a, out int sl) ? sl : -1;   // (the role is the slot made for, not the place in a list that dead or unmade ones shorten)
            if (slot >= 0 && index != slot) return false;
            _site = l;
            MBTextManager.SetTextVariable("CWE_WILD_GREET", Greeting(l, index));
            return true;
        }

        private static string Greeting(WildernessLife.Live l, int index)
        {
            WildSite s = l.Site;
            string owner = s.Owner?.Name?.ToString() ?? "the lord";
            switch (s.Kind)
            {
                case "inn": return $"Welcome, traveller. Food, drink and a dry floor; the {Pretty(s.Template)} on the road to {owner}.";
                case "relay_post": return $"Fresh horses and water, a fire and a bench. The post serves the road to {owner}.";
                case "trading_post": return $"Goods from {owner}'s market, at {owner}'s prices. Have a look.";
                case "toll":
                    MBTextManager.SetTextVariable("CWE_WILD_TOLL", Toll());
                    return Paid(s) ? $"You've paid today. Pass." : $"Halt. The road toll for {owner} is {Toll()} denars.";
                case "fort": case "tower":
                    bool war = s.Owner?.MapFaction != null && Hero.MainHero.MapFaction != null && s.Owner.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction);
                    return war ? $"You're a long way from friends. Move along before we change our minds." : $"We keep watch for {owner}. All quiet, for now.";
                case "campground":
                    return l.Camp == "refugees" ? "They burned our village. We have nothing left but what we carried."
                         : l.Camp == "fair" ? "Fair day! The tourney draws folk from all over." : "The army gathers here. Keep out of the way of the horses.";
                case "hermitage": return "Peace to you. Few come this far from the road.";
                default: return index == 0 ? "Hard work, but honest. What do you want?" : "Mind the tools.";
            }
        }

        private static string Pretty(string t) => string.IsNullOrEmpty(t) ? "inn" : t.Replace('_', ' ');

        // ---------------------------------------------------------------- the inn

        private static void Rest()
        {
            WildernessLife.Live l = _site;
            _after = () =>
            {
                // pass_time (R-163): the night's bed ends itself at dawn, as a town inn's room does.
                string why = Pacing.PassTime.Enabled ? Pacing.PassTime.Sleep(1, "a roadside inn") : Pacing.CampRest.TryRest();
                if (why != null) { InformationManager.DisplayMessage(new InformationMessage(why)); return; }
                Rests++;
                // The inn's bed: what a fortification's day of rest mends (DefaultPartyHealingModel's +10 men, +8 hp).
                TroopRoster roster = MobileParty.MainParty.MemberRoster;
                int healed = 0;
                for (int i = 0; i < roster.Count && healed < 10; i++)
                {
                    TroopRosterElement e = roster.GetElementCopyAtIndex(i);
                    if (e.Character.IsHero || e.WoundedNumber <= 0) continue;
                    int n = Math.Min(e.WoundedNumber, 10 - healed);
                    roster.AddToCounts(e.Character, 0, false, -n);
                    healed += n;
                }
                foreach (Hero h in roster.GetTroopRoster().Where(e => e.Character.IsHero).Select(e => e.Character.HeroObject))
                    h.HitPoints = Math.Min(h.MaxHitPoints, h.HitPoints + 8);
                InformationManager.DisplayMessage(new InformationMessage($"You rest at the {Pretty(l?.Site.Template)}: {healed} wounded men mended.", Colors.Green));
            };
        }

        private static int RoundCost() => 10 + MobileParty.MainParty.MemberRoster.TotalManCount;

        private static bool RoundCondition()
        {
            MBTextManager.SetTextVariable("CWE_WILD_ROUND", RoundCost());
            return Is("inn", 0) || Is("relay_post", 0);
        }

        private static bool RoundClickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= RoundCost()) return true;
            why = new TextObject("{=cwe_wild_nocoin}You haven't the coin.");
            return false;
        }

        private static void Round()
        {
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, RoundCost(), false);
            MobileParty.MainParty.RecentEventsMorale += 2f;
            Rounds++;
            LastAnswer = "Drink up, lads! (Your men's spirits lift.)";
        }

        // R-88 (alive_inn_meal): a hot meal, the user's 2026-11-14 decision: +1 morale and the day's rest bonus.
        /// <summary>Denars for the party's meal: 4 and a denar for every 3 men.</summary>
        public static int MealCost() => Logic.InnRules.MealCost(MobileParty.MainParty.MemberRoster.TotalManCount);

        /// <summary>March fatigue a meal takes off (a camp's rest takes 12.5 an hour: this is about two and a half hours of it).</summary>
        public const float MealRest = Logic.InnRules.MealRest;
        public const float MealMorale = Logic.InnRules.MealMorale;
        public static int Meals { get; private set; }

        private static bool MealCondition()
        {
            MBTextManager.SetTextVariable("CWE_WILD_MEAL", MealCost());
            return BattleSettings.AliveInnMeal && Is("inn", 0);
        }

        private static bool MealClickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= MealCost()) return true;
            why = new TextObject("{=cwe_wild_nocoin}You haven't the coin.");
            return false;
        }

        private static void Meal()
        {
            int cost = MealCost();
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, false);
            MobileParty.MainParty.RecentEventsMorale += MealMorale;
            Survival.SurvivalBehavior.Instance?.Eat(MealRest, "the inn");
            Meals++;
            LastAnswer = "Hot stew and bread, and a place at the long table. (Your men are fed and rested a little.)";
        }

        private static void News()
        {
            Settlement town = _site?.Site.Market;
            string answer = null;
            if (Knowledge.KnowledgeBehavior.Active && Knowledge.KnowledgeBehavior.Instance != null && town != null)
            {
                var keeper = new Knowledge.Speaker
                {
                    Role = Knowledge.Role.Tavernkeeper, Where = town, Character = CharacterObject.OneToOneConversationCharacter, Culture = town.Culture,
                    Seed = _site.Site.Id.GetHashCode() & 0x7fffffff, Honor = 1,
                };
                answer = Knowledge.AskDialogue.AnswerAs(keeper, "news", null);
            }
            if (answer == null)
            {
                var lines = Campaign.Current.LogEntryHistory.GameActionLogs.OfType<IChatNotification>().Where(c => c.IsVisibleNotification).Reverse().Take(2)
                    .Select(c => c.GetNotificationText()?.ToString()).Where(t => !string.IsNullOrEmpty(t)).ToList();
                answer = lines.Count == 0 ? "Nothing but the weather." : "Travellers say: " + string.Join(" And ", lines);
            }
            LastAnswer = answer;
        }

        private static RecruitmentCampaignBehavior.TownMercenaryData MercData()
        {
            Town town = _site?.Site.Market?.Town;
            if (town == null || town.IsCastle) return null;
            return Campaign.Current.GetCampaignBehavior<RecruitmentCampaignBehavior>()?.GetMercenaryData(town);
        }

        private static void Mercenaries()
        {
            var data = MercData();
            if (data == null || data.Number <= 0 || data.TroopType == null)
            {
                _mercs = 0;
                LastAnswer = "Not tonight. Try the town.";
                return;
            }
            _mercType = data.TroopType;
            _mercs = data.Number;
            _mercCost = Campaign.Current.Models.PartyWageModel.GetTroopRecruitmentCost(data.TroopType, Hero.MainHero).RoundedResultNumber;
            LastAnswer = $"{_mercs} {data.TroopType.Name} drink in the corner, looking for a paymaster. {_mercCost} denars a head, I'd say.";
        }

        private static bool HireCondition()
        {
            if (!Is("inn", 0) || _mercs <= 0 || _mercType == null) return false;
            MBTextManager.SetTextVariable("CWE_WILD_HIRE", _mercs * _mercCost);
            return true;
        }

        private static bool HireClickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= _mercs * _mercCost) return true;
            why = new TextObject("{=cwe_wild_nocoin}You haven't the coin.");
            return false;
        }

        private static void Hire()
        {
            var data = MercData();
            int n = Math.Min(_mercs, data?.Number ?? 0);
            if (n <= 0) { LastAnswer = "They've gone already."; return; }
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, n * _mercCost, false);
            MobileParty.MainParty.MemberRoster.AddToCounts(_mercType, n);
            data.ChangeMercenaryCount(-n);
            Hired += n;
            _mercs = 0;
            LastAnswer = $"{n} {_mercType.Name} join you.";
        }

        // ---------------------------------------------------------------- trade

        private static void Trade()
        {
            Settlement market = _site?.Site.Market;
            _after = () =>
            {
                if (market?.Town == null) return;
                InventoryScreenHelper.OpenScreenAsTrade(market.ItemRoster, market.Town);
                Trades++;
            };
        }

        // ---------------------------------------------------------------- tolls

        public static int Toll()
        {
            MobileParty p = MobileParty.MainParty;
            int packs = 0, goods = 0;
            if (BattleSettings.TollTariff)
            {
                // toll_tariff: the load pays too: pack animals, and the trade goods in the baggage.
                ItemRoster items = p.ItemRoster;
                for (int i = 0; i < items.Count; i++)
                {
                    ItemObject item = items.GetItemAtIndex(i);
                    if (item == null) continue;
                    int n = items.GetElementNumber(i);
                    if (item.HorseComponent != null && item.HorseComponent.IsPackAnimal) packs += n;
                    else if (item.IsTradeGood) goods += n * item.Value;
                }
            }
            return TollLedger.PlayerToll(p.MemberRoster.TotalManCount, BattleSettings.TollTariff, packs, goods);   // the rule: TollLedger.cs (offline tests)
        }

        private static bool Paid(WildSite s) => WildernessBehavior.Instance?.TollPaidRecently(s.Id) == true;

        private static bool TollCondition()
        {
            MBTextManager.SetTextVariable("CWE_WILD_TOLL", Toll());
            return Is("toll", 0) && !Paid(_site.Site);
        }

        private static bool TollClickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= Toll()) return true;
            why = new TextObject("{=cwe_wild_nocoin}You haven't the coin.");
            return false;
        }

        public static void PayToll()
        {
            WildSite s = _site?.Site;
            if (s == null) return;
            int toll = Toll();
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, toll, false);
            if (s.Market?.Town != null) s.Market.Town.TradeTaxAccumulated += toll;
            WildernessBehavior.Instance?.TollPaid(s.Id);
            TollsPaid++;
        }

        // ---------------------------------------------------------------- R-156 4c road posts (road_post_talk)

        public static int TollsWaived { get; private set; }
        public static int TollsTalked { get; private set; }
        public static int TollTalksFailed { get; private set; }
        public static int RemountsSold { get; private set; }
        public static int HorsesChanged { get; private set; }
        private static readonly Dictionary<string, int> _talkedOn = new Dictionary<string, int>();

        private static int Today() => (int)Math.Floor(CampaignTime.Now.ToDays);

        private static bool ServiceCondition()
        {
            if (!BattleSettings.RoadPostTalk || !TollCondition()) return false;
            IFaction realm = _site?.Site?.Owner?.MapFaction;
            if (realm == null) return false;
            MBTextManager.SetTextVariable("CWE_WILD_REALM", realm.Name);
            return CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.InService(Clan.PlayerClan?.Kingdom?.StringId, (realm as Kingdom)?.StringId);
        }

        private static void PassInService()
        {
            WildSite s = _site?.Site;
            if (s == null) return;
            WildernessBehavior.Instance?.TollPaid(s.Id);
            TollsWaived++;
            LastAnswer = $"Then pass, and good speed. {s.Owner?.Name?.ToString() ?? "The lord"} keeps his own free.";
        }

        private static bool TalkCondition()
        {
            if (!BattleSettings.RoadPostTalk || !TollCondition()) return false;
            return !(_talkedOn.TryGetValue(_site.Site.Id, out int day) && day == Today());
        }

        private static void TalkPast()
        {
            WildSite s = _site?.Site;
            if (s == null) return;
            _talkedOn[s.Id] = Today();
            int charm = Hero.MainHero.GetSkillValue(DefaultSkills.Charm);
            if (CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.TalksPast(charm, s.Id, Today()))
            {
                WildernessBehavior.Instance?.TollPaid(s.Id);
                Hero.MainHero.AddSkillXp(DefaultSkills.Charm, 20f);
                TollsTalked++;
                LastAnswer = "Hah. Fair enough, you've an honest face. Go on, before the sergeant sees.";
            }
            else
            {
                TollTalksFailed++;
                LastAnswer = $"Words don't fill {s.Owner?.Name?.ToString() ?? "the lord"}'s chest. {Toll()} denars, or turn back.";
            }
        }

        private static int Riders(out int spare)
        {
            MobileParty p = MobileParty.MainParty;
            spare = p.ItemRoster?.NumberOfMounts ?? 0;
            int riders = 0;
            TroopRoster roster = p.MemberRoster;
            for (int i = 0; i < roster.Count; i++)
            {
                CharacterObject c = roster.GetCharacterAtIndex(i);
                if (c == null || c.IsHero || !c.IsMounted) continue;
                riders += roster.GetElementNumber(i) - roster.GetElementWoundedNumber(i);
            }
            return riders;
        }

        private static ItemObject PostHorse()
        {
            string culture = _site?.Site?.Culture;
            string id = culture == "nord" ? "sturgia_horse" : culture == "empire" || culture == "vlandia" || culture == "sturgia" || culture == "battania"
                        || culture == "khuzait" || culture == "aserai" ? culture + "_horse" : "vlandia_horse";
            return TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>(id) ?? TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("vlandia_horse");
        }

        private static bool RemountCondition()
        {
            if (!BattleSettings.RoadPostTalk || !Is("relay_post", 0)) return false;
            ItemObject horse = PostHorse();
            int n = CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.Remounts(Riders(out int spare), spare);
            if (horse == null || n <= 0) return false;
            MBTextManager.SetTextVariable("CWE_WILD_REMOUNTS", n);
            MBTextManager.SetTextVariable("CWE_WILD_REMOUNT_COST", CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.RemountPrice(n, horse.Value));
            return true;
        }

        private static bool RemountClickable(out TextObject why)
        {
            why = null;
            ItemObject horse = PostHorse();
            int n = CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.Remounts(Riders(out int spare), spare);
            if (horse != null && Hero.MainHero.Gold >= CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.RemountPrice(n, horse.Value)) return true;
            why = new TextObject("{=cwe_wild_no_gold}You don't have enough denars.");
            return false;
        }

        private static void BuyRemounts()
        {
            ItemObject horse = PostHorse();
            int n = CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.Remounts(Riders(out int spare), spare);
            if (horse == null || n <= 0) return;
            int price = CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.RemountPrice(n, horse.Value);
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price, false);
            MobileParty.MainParty.ItemRoster.AddToCounts(horse, n);
            RemountsSold += n;
            LastAnswer = $"{n} good {horse.Name} from the pen. They'll carry you to the next post and further.";
        }

        private static bool ChangeCondition()
        {
            if (!BattleSettings.RoadPostTalk || !Is("relay_post", 0)) return false;
            if (CalradiaWorldEngine.Gameplay.Party.MarchPaces.TiredOf(MobileParty.MainParty).Blown <= 0f) return false;
            MBTextManager.SetTextVariable("CWE_WILD_CHANGE", CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.ChangePrice(Riders(out _), true));
            return true;
        }

        private static bool ChangeClickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.ChangePrice(Riders(out _), true)) return true;
            why = new TextObject("{=cwe_wild_no_gold}You don't have enough denars.");
            return false;
        }

        private static void ChangeHorses()
        {
            int price = CalradiaWorldEngine.Gameplay.Logic.RoadPostRules.ChangePrice(Riders(out _), true);
            if (!CalradiaWorldEngine.Gameplay.Party.MarchPaces.RestHorses(MobileParty.MainParty)) { LastAnswer = "Your horses look rested enough to me."; return; }
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price, false);
            HorsesChanged++;
            LastAnswer = "Rested horses, saddled and watered. Leave yours with the boy; the next rider takes them on.";
        }

        private static void RefuseToll()
        {
            WildSite s = _site?.Site;
            IFaction owner = s?.Owner?.MapFaction;
            if (owner != null) ChangeCrimeRatingAction.Apply(owner, 5f, true);
            TollsRefused++;
            LastAnswer = $"Then you'll answer to {s?.Owner?.Name?.ToString() ?? "the lord"} for it.";
        }

        // ---------------------------------------------------------------- after the talk

        /// <summary>WildernessBehavior's tick: what the conversation asked for, once it has closed.</summary>
        public static void AfterTalk()
        {
            if (_after == null || Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return;
            Action a = _after;
            _after = null;
            try { a(); }
            catch (Exception e) { Log.Info($"wilderness: after the talk: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Tests: act as if this site's person were spoken to.</summary>
        public static void ForTest(WildernessLife.Live l) => _site = l;
        public static void RestForTest() { Rest(); }
        public static void TradeForTest() { Trade(); }
        public static string NewsForTest() { News(); return LastAnswer; }
        public static string MercenariesForTest() { Mercenaries(); return LastAnswer; }
    }

    /// <summary>"Talk" to the people of the wilderness sites (the interaction framework).</summary>
    public class WildTalkHandler : IInteractionHandler
    {
        public string Id => "wild_talk";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            if (!BattleSettings.Wilderness || !(target is Agent agent) || agent == player || !agent.IsActive()) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            return WildernessLife.Instance?.Of(agent) != null;
        }

        public bool Interact(Agent player, IFocusable target) =>
            target is Agent agent && Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(agent);
    }
}
