using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.LogEntries;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// What the people of a roadside scene say, and the choices (ALIVE_WORLD.md 1.2), each through native actions:
    /// <list type="bullet">
    /// <item><b>Pilgrims:</b> alms (20 denars, Generosity), praying with them (recent morale +2, as a round of drinks),
    /// the news of where they came from (the chat log's last lines), or go in peace.</item>
    /// <item><b>Refugees:</b> food (3 of your food, relation +2 with their village's notables, Mercy), volunteers (1-3 of
    /// their culture's basic troop join), or turn them away.</item>
    /// <item><b>Broken wagon:</b> help mend it (20 s at the wheel, the act_repair loop; relation +2 with the nearest
    /// town's merchant, Engineering), buy the goods (the native trade screen on the cart's goods, priced by the nearest
    /// town), rob it (the goods are yours, crime +5 with the realm, Mercy and Honor down), or ride on.</item>
    /// <item><b>Wounded soldier:</b> he says who won the battle; tend him (Medicine: he lives and joins you, or dies),
    /// water and leave him, or take his gear (Mercy down).</item>
    /// </list>
    /// Screens and the repair loop run once the conversation has closed.
    /// </summary>
    public static partial class RoadsideTalk
    {
        private static Happenings.Live _live;
        private static Agent _agent;
        internal static readonly bool WorldStateAgent = WorldStatics.Register("RoadsideTalk._agent", () => _agent = null, () => _agent != null ? 1 : 0);
        private static Action _after;
        private static float _helpLeft;
        private static Happenings.Live _helping;

        public static int Choices { get; private set; }
        public static string LastLine { get; private set; } = "";

        public static void AddDialogs(CampaignGameStarter st)
        {
            // Pilgrims.
            st.AddDialogLine("cwe_alive_pilgrim_start", "start", "cwe_alive_pilgrim", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Pilgrims), null, 200);
            st.AddPlayerLine("cwe_alive_pilgrim_alms", "cwe_alive_pilgrim", "cwe_alive_pilgrim_thanks", "{=cwe_alive_alms}Take these coins for your journey. (20{GOLD_ICON})", null, Alms, 100, CanPay20);
            st.AddPlayerLine("cwe_alive_pilgrim_pray", "cwe_alive_pilgrim", "cwe_alive_pilgrim_thanks", "{=cwe_alive_pray}I'll say a prayer with you.", null, Pray);
            st.AddPlayerLine("cwe_alive_pilgrim_news", "cwe_alive_pilgrim", "cwe_alive_pilgrim_news_r", "{=cwe_alive_pnews}What news from where you've been?", null, PilgrimNews);
            st.AddDialogLine("cwe_alive_pilgrim_news_r", "cwe_alive_pilgrim_news_r", "cwe_alive_pilgrim", "{=!}{CWE_ALIVE_ANSWER}", null, null);
            st.AddPlayerLine("cwe_alive_pilgrim_bye", "cwe_alive_pilgrim", "close_window", "{=cwe_alive_peace}Go in peace.", null, () => Done("went on"), 1);
            st.AddDialogLine("cwe_alive_pilgrim_thanks", "cwe_alive_pilgrim_thanks", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // Refugees.
            st.AddDialogLine("cwe_alive_refugee_start", "start", "cwe_alive_refugee", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Refugees), null, 200);
            st.AddPlayerLine("cwe_alive_refugee_food", "cwe_alive_refugee", "cwe_alive_refugee_thanks", "{=cwe_alive_food}Here, take some food.", null, Feed, 100, HasFood);
            st.AddPlayerLine("cwe_alive_refugee_hire", "cwe_alive_refugee", "cwe_alive_refugee_thanks", "{=cwe_alive_hire}Any of you able to fight? I'm hiring.", null, Volunteers);
            st.AddPlayerLine("cwe_alive_refugee_away", "cwe_alive_refugee", "close_window", "{=cwe_alive_away}I can't help you.", null, () => Done("turned away"), 1);
            st.AddDialogLine("cwe_alive_refugee_thanks", "cwe_alive_refugee_thanks", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // The broken wagon.
            st.AddDialogLine("cwe_alive_wagon_start", "start", "cwe_alive_wagon", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.BrokenWagon), null, 200);
            st.AddPlayerLine("cwe_alive_wagon_help", "cwe_alive_wagon", "cwe_alive_wagon_thanks", "{=cwe_alive_mend}Let me help you with that wheel.", null, Help);
            st.AddPlayerLine("cwe_alive_wagon_buy", "cwe_alive_wagon", "close_window", "{=cwe_alive_buy}I'll buy what you carry, if you'll sell.", null, Buy);
            st.AddPlayerLine("cwe_alive_wagon_rob", "cwe_alive_wagon", "cwe_alive_wagon_robbed", "{=cwe_alive_rob}Hand over the goods, and the mule.", null, Rob);
            st.AddPlayerLine("cwe_alive_wagon_bye", "cwe_alive_wagon", "close_window", "{=cwe_alive_rideon}Good luck with it.", null, () => Done("rode on"), 1);
            st.AddDialogLine("cwe_alive_wagon_thanks", "cwe_alive_wagon_thanks", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);
            st.AddDialogLine("cwe_alive_wagon_robbed", "cwe_alive_wagon_robbed", "close_window", "{=cwe_alive_robbed}Take it, take it! May it choke you.", null, null);

            // The wounded soldier.
            st.AddDialogLine("cwe_alive_wounded_start", "start", "cwe_alive_wounded", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Wounded), null, 200);
            st.AddPlayerLine("cwe_alive_wounded_tend", "cwe_alive_wounded", "cwe_alive_wounded_r", "{=cwe_alive_tend}Let me see that wound.", null, Tend);
            st.AddPlayerLine("cwe_alive_wounded_water", "cwe_alive_wounded", "cwe_alive_wounded_r", "{=cwe_alive_water}Here, drink. Someone will come for you.", null, Water);
            st.AddPlayerLine("cwe_alive_wounded_loot", "cwe_alive_wounded", "cwe_alive_wounded_r", "{=cwe_alive_loot}You won't be needing your gear.", null, Loot);
            st.AddPlayerLine("cwe_alive_wounded_bye", "cwe_alive_wounded", "close_window", "{=cwe_alive_leave}I can't stay.", null, () => Done("left him"), 1);
            st.AddDialogLine("cwe_alive_wounded_r", "cwe_alive_wounded_r", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);
            AddMoreDialogs(st);
            AddMomentDialogs(st);   // R-147's kinds (RoadsideTalk.Moments.cs); their scenes exist only with roadside_moments on
        }

        private static Happenings H => Happenings.Instance;

        private static bool Is(Happenings.Kind kind)
        {
            if (H == null) return false;
            Agent a = (Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent;
            Happenings.Live l = H.Of(a);
            if (l == null || l.Kind != kind || l.Done) return false;
            _live = l;
            _agent = a;
            if (kind == Happenings.Kind.Wounded) RoadsideExtras.WoundedTells(l);
            MBTextManager.SetTextVariable("CWE_ALIVE_GREET", Greeting(l));
            return true;
        }

        private static string Greeting(Happenings.Live l)
        {
            switch (l.Kind)
            {
                case Happenings.Kind.Pilgrims:
                    return $"Peace be with you, traveller. We walk to pray, as our fathers did. The road is long{(l.Near != null ? $" from {l.Near.Name}" : "")}.";
                case Happenings.Kind.Refugees:
                    return l.Village != null
                        ? $"They burned {l.Village.Name}. Took the grain, the beasts, all of it. We're making for {l.Goal?.Name.ToString() ?? "the town"}... if they'll let us in."
                        : "We had a home, once. Now we have this road.";
                case Happenings.Kind.BrokenWagon:
                    return "The axle went on that cursed rut. I've goods to get to market, and the whole load's in the mud.";
                case Happenings.Kind.Wounded:
                    return l.Battle != null
                        ? $"Water... please. {l.Battle.Winner} fell on us here. We were {l.Battle.Loser}, and they broke us. I crawled this far."
                        : "Water... please. There was a fight. I don't know who's left.";
            }
            return GreetingMore(l) ?? GreetingMoment(l) ?? "...";
        }

        private static void Answer(string text)
        {
            LastLine = text;
            MBTextManager.SetTextVariable("CWE_ALIVE_ANSWER", text);
        }

        private static void Done(string choice)
        {
            Choices++;
            H?.Resolve(_live, choice);
        }

        private static bool CanPay20(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= 20) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        // ---------------------------------------------------------------- pilgrims

        private static void Alms()
        {
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, 20, false);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Generosity, 20);
            Answer("Bless you. We'll remember you at the shrine.");
            Done("alms");
        }

        private static void Pray()
        {
            MobileParty.MainParty.RecentEventsMorale += 2f;
            Answer("Your men will walk lighter for it. Go well.");
            Done("prayed");
        }

        /// <summary>alive_roadside_facts: a thing told with its source becomes the player's knowledge (a fact in their journal, from whom).</summary>
        private static void Tell(string text, Knowledge.FactKind kind, Knowledge.Importance importance, Vec2 sceneAt, string source, Settlement about = null)
        {
            if (!BattleSettings.AliveRoadsideFacts || !Knowledge.KnowledgeBehavior.Active) return;
            Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Instance;
            if (k == null) return;
            Vec2 map = LivingWorld.SceneToMap(sceneAt);
            var f = new Knowledge.Fact { Kind = kind, Importance = importance, Text = text, X = map.x, Y = map.y, Settlement = about?.StringId ?? Knowledge.LogFacts.Nearest(map)?.StringId };
            Knowledge.Fact added = k.Add(f);
            if (added == null) return;
            added.PlayerKnows = false;   // (PlayerNews' witness rule took it as "you saw it", with no line: the teller is the source)
            Knowledge.PlayerNews.Deliver(added, source);
        }

        private static void PilgrimNews()
        {
            // Pilgrims carry the talk of the towns they walked from: what that town knows and the player does not, with its source.
            Knowledge.KnowledgeBehavior kb = Knowledge.KnowledgeBehavior.Instance;
            if (BattleSettings.AliveRoadsideFacts && Knowledge.KnowledgeBehavior.Active && kb != null && _live.Near != null)
            {
                var facts = kb.HeldBy(_live.Near).Where(f => !f.PlayerKnows && f.Kind != Knowledge.FactKind.Sighting)
                    .OrderByDescending(f => f.Importance).ThenByDescending(f => f.When).Take(2).ToList();
                if (facts.Count > 0)
                {
                    foreach (Knowledge.Fact f in facts) Knowledge.PlayerNews.Deliver(f, $"A pilgrim from {_live.Near.Name} says");
                    Answer("Pilgrims hear everything on the road. That is all I have for you.");
                    H?.Resolve(_live, "news");
                    _live.Done = false;
                    Choices++;
                    return;
                }
            }
            var lines = Campaign.Current.LogEntryHistory.GameActionLogs.OfType<IChatNotification>().Where(e => e.IsVisibleNotification)
                .Reverse().Take(2).Select(e => e.GetNotificationText().ToString()).ToList();
            Answer(lines.Count == 0 ? "Nothing but prayers and blisters." : "On the road we heard this: " + string.Join(" And ", lines));
            H?.Resolve(_live, "news");
            _live.Done = false;   // they still take alms or a prayer
            Choices++;
        }

        // ---------------------------------------------------------------- refugees

        private static bool HasFood(out TextObject why)
        {
            why = null;
            if (FoodCount() >= 3) return true;
            why = new TextObject("{=cwe_alive_nofood}You have no food to spare.");
            return false;
        }

        private static int FoodCount()
        {
            ItemRoster goods = MobileParty.MainParty.ItemRoster;
            int n = 0;
            for (int i = 0; i < goods.Count; i++)
            {
                ItemRosterElement e = goods.GetElementCopyAtIndex(i);
                if (e.EquipmentElement.Item?.IsFood == true) n += e.Amount;
            }
            return n;
        }

        private static void Feed()
        {
            ItemRoster goods = MobileParty.MainParty.ItemRoster;
            int left = 3;
            for (int i = goods.Count - 1; i >= 0 && left > 0; i--)
            {
                ItemRosterElement e = goods.GetElementCopyAtIndex(i);
                if (e.EquipmentElement.Item?.IsFood != true) continue;
                int n = Math.Min(left, e.Amount);
                goods.AddToCounts(e.EquipmentElement, -n);
                left -= n;
            }
            if (_live.Village != null)
                foreach (Hero n in _live.Village.Settlement.Notables) ChangeRelationAction.ApplyPlayerRelation(n, 2, false, true);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 20);
            Answer("Bless you. Bless you. The children haven't eaten since the fire.");
            if (_live.Village != null) Tell($"{_live.Village.Settlement.Name} was burned by raiders; its people are on the roads", Knowledge.FactKind.Raid, Knowledge.Importance.Regional,
                LivingWorld.MapToScene(_live.Village.Settlement.Position.ToVec2()), "refugees on the road", _live.Village.Settlement);
            Done("fed");
        }

        private static void Volunteers()
        {
            CultureObject c = _live.Village?.Settlement.Culture ?? _live.Near?.Culture ?? Hero.MainHero.Culture;
            int n = 1 + new Random((int)(_live.At.x + _live.At.y)).Next(3);
            if (c?.BasicTroop != null) MobileParty.MainParty.MemberRoster.AddToCounts(c.BasicTroop, n);
            Answer(n == 1 ? "My boy will go with you. Better a soldier than a beggar." : $"{n} of us will go. There's nothing left to stay for.");
            Done($"volunteers {n}");
        }

        // ---------------------------------------------------------------- the wagon

        private static void Help()
        {
            Happenings.Live l = _live;
            Answer("You'd do that? Here, hold it up while I knock the pin in.");
            _after = () =>
            {
                _helping = l;
                _helpLeft = 20f;
                Happenings.Pose(Agent.Main, "act_repair");
            };
        }

        private static void Buy()
        {
            Happenings.Live l = _live;
            Settlement market = l?.Near?.IsTown == true ? l.Near : l?.Near?.Village?.Bound ?? Settlement.All.FirstOrDefault(s => s.IsTown);
            _after = () =>
            {
                if (market?.Town == null || l.Goods == null) return;
                InventoryScreenHelper.OpenScreenAsTrade(l.Goods, market.Town);
            };
            Done("bought");
        }

        private static void Rob()
        {
            Happenings.Live l = _live;
            ItemRoster goods = MobileParty.MainParty.ItemRoster;
            if (l.Goods != null)
            {
                for (int i = 0; i < l.Goods.Count; i++) goods.AddToCounts(l.Goods.GetElementCopyAtIndex(i).EquipmentElement, l.Goods.GetElementCopyAtIndex(i).Amount);
                l.Goods.Clear();
            }
            IFaction realm = l.Near?.MapFaction;
            if (realm != null) ChangeCrimeRatingAction.Apply(realm, 5f, true);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, -30);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, -30);
            Answer("Take it, take it! May it choke you.");
            Done("robbed");
        }

        // ---------------------------------------------------------------- the wounded

        private static void Tend()
        {
            Happenings.Live l = _live;
            Agent man = _agent;
            int medicine = Hero.MainHero.GetSkillValue(DefaultSkills.Medicine);
            double chance = 0.35 + medicine / 250.0;
            bool lives = new Random((int)(l.At.x * 7 + l.At.y)).NextDouble() < chance;
            Hero.MainHero.AddSkillXp(DefaultSkills.Medicine, 30f);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 20);
            Hero lord = lives && BattleSettings.AliveRoadsideWoundedMore ? LordOf(l) : null;
            if (lord != null)
            {
                // A lord's man at peace with you goes home; his clan leader thinks well of you.
                ChangeRelationAction.ApplyPlayerRelation(lord, 3, false, true);
                RoadsideExtras.LongDeed(l, "tended a wounded man of " + lord.Name + "'s and sent him home");
                Answer($"I'll... get home. {lord.Name} will hear who stopped for me.");
                Done("tended: he goes home");
                _after = () => { if (man != null && man.IsActive()) man.FadeOut(false, true); };
            }
            else if (lives)
            {
                CharacterObject troop = man?.Character as CharacterObject;
                if (troop != null) MobileParty.MainParty.MemberRoster.AddToCounts(troop, 1, false, 1);
                Answer("I'll walk... I'll walk with you. I owe you my life.");
                Done("tended: he lives and joins");
                _after = () => { if (man != null && man.IsActive()) man.FadeOut(false, true); };
            }
            else
            {
                Answer("It's... too late for me. Tell them... tell them I stood.");
                Done("tended: he died");
                _after = () => { if (man != null && man.IsActive()) Mission.Current.KillAgentCheat(man); };
            }
        }

        private static void Water()
        {
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 10);
            Answer("Thank you... thank you.");
            Done("water");
        }

        private static void Loot()
        {
            Happenings.Live l = _live;
            CharacterObject troop = _agent?.Character as CharacterObject;
            int taken = 0;
            if (troop != null)
            {
                Equipment eq = troop.Equipment;
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumEquipmentSetSlots && taken < 2; i++)
                {
                    EquipmentElement e = eq[i];
                    if (e.Item == null || e.Item.ItemType == ItemObject.ItemTypeEnum.Horse || e.Item.ItemType == ItemObject.ItemTypeEnum.HorseHarness) continue;
                    MobileParty.MainParty.ItemRoster.AddToCounts(e, 1);
                    taken++;
                }
            }
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, -30);
            Answer("...");
            Done($"looted {taken}");
        }

        // ---------------------------------------------------------------- after the talk

        /// <summary>Every mission tick (from <see cref="Happenings"/>): what waits for the conversation to close.</summary>
        internal static void Tick(float dt)
        {
            if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return;
            if (_after != null)
            {
                Action a = _after;
                _after = null;
                try { a(); } catch (Exception e) { Log.Info($"happenings: after the talk: {e.GetType().Name}: {e.Message}"); }
            }
            if (_helping != null)
            {
                _helpLeft -= dt;
                if (_helpLeft <= 0f) Mended();
            }
        }

        private static void Mended()
        {
            Happenings.Live l = _helping;
            _helping = null;
            Agent me = Agent.Main;
            if (me != null && me.IsActive()) me.SetActionChannel(0, ActionIndexCache.act_none, ignorePriority: true);
            Settlement town = l.Near?.IsTown == true ? l.Near : l.Near?.Village?.Bound;
            Hero merchant = town?.Notables.FirstOrDefault(n => n.IsMerchant) ?? town?.Notables.FirstOrDefault();
            if (merchant != null) ChangeRelationAction.ApplyPlayerRelation(merchant, 2, false, true);
            Hero.MainHero.AddSkillXp(DefaultSkills.Engineering, 30f);
            InformationManager.DisplayMessage(new InformationMessage($"The wheel is back on. The carter will tell them in {town?.Name.ToString() ?? "town"} who stopped to help.", Colors.Green));
            Choices++;
            H?.Resolve(l, "helped mend it");
        }

        /// <summary>Tests: the mending finished now (the loop's 20 s skipped).</summary>
        public static bool FinishHelpForTest()
        {
            if (_helping == null) return false;
            _helpLeft = 0f;
            Tick(0f);
            return true;
        }

        public static bool Helping => _helping != null;
    }

    /// <summary>"Talk" to the people of a roadside scene (the interaction framework).</summary>
    public class RoadsideTalkHandler : IInteractionHandler
    {
        public string Id => "roadside";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            if (!(target is Agent agent) || agent == player || !agent.IsActive() || !agent.IsHuman) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
            if (Campaign.Current?.ConversationManager == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            Happenings.Live l = Happenings.Instance?.Of(agent);
            // (Not with an agent that has no animation state: native reads it unchecked when a talk starts.)
            return l != null && !l.Done && BattleSettings.AliveEncounters > 0 && Happenings.AnimationReady(agent);
        }

        public bool Interact(Agent player, IFocusable target)
        {
            if (!(target is Agent agent) || Conversation.OpenWorldConversations.Instance == null) return false;
            Happenings.Instance?.Halt(Happenings.Instance.Of(agent));
            return Conversation.OpenWorldConversations.Instance.StartTalk(agent);
        }
    }
}
