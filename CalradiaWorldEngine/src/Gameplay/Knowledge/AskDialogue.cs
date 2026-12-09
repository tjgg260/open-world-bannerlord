using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// Dialogue: ask, share, act (WISHLIST_SOCIETY_WAR.md section D), behind battle_settings dialogue_ask=1. One player
    /// line, "I have some questions...", hangs on the native hubs: lords, notables and companions (hero_main_options),
    /// townsfolk and villagers (town_or_village_player), the innkeeper (tavernkeeper_talk) and caravans (caravan_talk).
    /// It opens our hub (cwe_ask), whose topics are offered by the speaker's role (<see cref="Speaker"/>), and every
    /// answer comes from what that speaker plausibly knows (the knowledge layer, native data), and can be wrong:
    /// <list type="bullet">
    /// <item><b>Ask:</b> news (their place's and party's talk); where a lord was last seen (their sightings; a lord of
    /// the same realm knows roughly where his peers are); the way to a place (direction and distance, worse far from the
    /// speaker's home and by role); bandits about (parties near, and a hideout as an area); prices (a town's cheap and
    /// dear goods, a village's produce, a caravan's home market); men for hire (notables' volunteers); the land
    /// (culture lore).</item>
    /// <item><b>Share:</b> report what you know of an enemy to a lord (fresh and true: relation, and influence in your
    /// own realm; stale or false: none or a loss); warn a village of raiders near it (relation); spread a rumour
    /// (praise of yourself, slander of a lord: Roguery decides; caught, it costs relation and crime). A rumour is
    /// planted where it was told and travels from there like any news.</item>
    /// <item><b>Act:</b> pay for a better answer (never a lie); have a companion send a letter by rider (Couriers).</item>
    /// </list>
    /// Everything the player is told goes into their journal with its source, lies included (they are false facts,
    /// and passing them on to a lord costs you). Decisions taken (doc defaults): deliberate lies only from the
    /// dishonest and the hostile; "where are we" stays WhereAreWe's (a written answer, no map mark); planted rumours
    /// move relations, not AI lords; lines are written here (templates, not per-case lines), English for now.
    /// Not yet: hiring a guide or escort, threats and bribes by persuasion, joining a patrol or hunt, being hidden by
    /// villagers.
    /// </summary>
    public static partial class AskDialogue
    {
        public static int PayCost = 40;
        private static Speaker _speaker;
        private static string _hub, _answer = "", _lastTopic;
        private static object _lastSubject;
        private static bool _lastUnknown;
        private static Hero _letterTo;
        // (Saved with the store: static copies outlived a load and blocked, or recycled, the cooldowns of another timeline.)
        private static HashSet<string> Shared => K.AskShared;
        private static Dictionary<string, double> Times => K.AskTimes;
        private static bool Recent(string key, double hours)
        {
            double now = CampaignTime.Now.ToHours;
            return Times.TryGetValue(key, out double t) && now >= t && now - t < hours;
        }
        private static bool _lastPaid;

        public static string LastAnswer => _answer;
        public static int Asked { get; private set; }

        private static readonly string[] Eight = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        public static void AddDialogs(CampaignGameStarter st)
        {
            foreach (string token in new[] { "hero_main_options", "town_or_village_player", "tavernkeeper_talk", "caravan_talk", "cwe_wild_inn" })
            {
                string t = token;
                st.AddPlayerLine("cwe_ask_hub_" + t, t, "cwe_ask", "{=cwe_ask_hub}I have some questions...", () => HubCondition(t), () => Begin(t), 98);
            }
            st.AddDialogLine("cwe_ask_open", "cwe_ask", "cwe_ask_options", "{=!}{CWE_ASK_OPEN}", OpenCondition, null);

            // Ask
            Topic(st, "news", "{=cwe_ask_news}What news is there?");
            List(st, "lord", "{=cwe_ask_lord}I'm looking for someone of rank.", "{=cwe_ask_lord_who}Whom do you seek?", LordsToAsk, o => ((Hero)o).Name.ToString());
            List(st, "way", "{=cwe_ask_way}Which is the way to...", "{=cwe_ask_way_where}Where to?", Destinations, o => ((Settlement)o).Name.ToString());
            List(st, "errand", "{=cwe_ask_errand}I'm looking for someone, or somewhere, on an errand...", "{=cwe_ask_errand_who}Who, or where?", Errands, ErrandLabel);   // R-163 mod_map_ui
            List(st, "guide", "{=cwe_ask_guide}Could someone show us the way to...", "{=cwe_ask_guide_where}Where to?", Destinations, o => $"{((Settlement)o).Name} ({Alive.Guide.Price((Settlement)o)} denars)");
            Topic(st, "bandits", "{=cwe_ask_bandits}Is there any trouble on the roads? Bandits?");
            Topic(st, "prices", "{=cwe_ask_prices}How are prices here?");
            Topic(st, "recruits", "{=cwe_ask_recruits}Are there fighting men looking for work?");
            Topic(st, "lore", "{=cwe_ask_lore}Tell me about this land.");
            Topic(st, "weather", "{=cwe_ask_weather}How are the roads? And the weather?");
            Topic(st, "hide", "{=cwe_ask_hide}We are being hunted. Can you hide us?");
            Topic(st, "report", "{=cwe_ask_report}How fares the company?");
            Topic(st, "places", "{=cwe_ask_places}Any old places hereabouts?");
            // Share
            List(st, "share", "{=cwe_share}I bring word you should hear.", "{=cwe_share_what}Go on.", ShareCandidates, o => $"{((Fact)o).Text} ({PlayerNews.Age((Fact)o)})");
            Topic(st, "warn", "{=cwe_warn}Raiders are about. Look to your people.");
            List(st, "rumour", "{=cwe_rumour}Have you heard what they say about...", "{=cwe_rumour_what}About whom?", RumourSubjects,
                 o => o is Hero h ? h.Name.ToString() : "me, and my deeds");
            // Act
            st.AddPlayerLine("cwe_ask_pay", "cwe_ask_options", "cwe_ask_reply", "{=cwe_ask_pay}Perhaps a few coins would help you remember. ({CWE_PAY} denars)",
                CanPay, () => { Pay(); Answer(_lastTopic, _lastSubject, true); }, 99, PayClickable);
            AddPersuade(st);   // the other way to the better answer: bribe, threaten or shame it out (ask_persuade)
            st.AddPlayerLine("cwe_letter", "cwe_ask_options", "cwe_letter_list", "{=cwe_letter}I need a rider sent with a letter.",
                () => Can("letter"), () => ConversationSentence.SetObjectsToRepeatOver(LetterRecipients(), 5));
            st.AddDialogLine("cwe_letter_to", "cwe_letter_list", "cwe_letter_pick", "{=cwe_letter_to}To whom?", null, null);
            st.AddRepeatablePlayerLine("cwe_letter_item", "cwe_letter_pick", "cwe_letter_kind", "{=!}{CWE_ITEM}", "{=cwe_more}Someone else.", "cwe_letter_list",
                () => SetItem(o => $"{((Hero)o).Name} ({Couriers.LetterCost((Hero)o)} denars)"), () => _letterTo = ConversationSentence.SelectedRepeatObject as Hero);
            st.AddPlayerLine("cwe_letter_never", "cwe_letter_pick", "cwe_ask_again", "{=cwe_never}Never mind.", null, null);
            st.AddDialogLine("cwe_letter_say", "cwe_letter_kind", "cwe_letter_kind_pick", "{=cwe_letter_say}And what shall it say?", null, null);
            st.AddPlayerLine("cwe_letter_come", "cwe_letter_kind_pick", "cwe_ask_reply", "{=cwe_letter_come}Come to me with all speed.", null, () => Answer("letter", "come"));
            st.AddPlayerLine("cwe_letter_follow", "cwe_letter_kind_pick", "cwe_ask_reply", "{=cwe_letter_follow}Join me, and ride with me a while.", null, () => Answer("letter", "follow"));
            st.AddPlayerLine("cwe_letter_never2", "cwe_letter_kind_pick", "cwe_ask_again", "{=cwe_never}Never mind.", null, null);

            // Replies, and back to the native hub
            st.AddDialogLine("cwe_ask_reply_line", "cwe_ask_reply", "cwe_ask_options", "{=!}{CWE_ANSWER}", () => { MBTextManager.SetTextVariable("CWE_ANSWER", _answer); return true; }, null);
            st.AddDialogLine("cwe_ask_again_line", "cwe_ask_again", "cwe_ask_options", "{=cwe_ask_again}What else?", null, null);
            st.AddPlayerLine("cwe_ask_done", "cwe_ask_options", "cwe_ask_back", "{=cwe_ask_done}That's all.", null, null, 1);
            foreach (string token in new[] { "caravan_talk", "tavernkeeper_talk", "town_or_village_player", "hero_main_options", "cwe_wild_inn" })
            {
                string t = token;
                st.AddDialogLine("cwe_ask_back_" + t, "cwe_ask_back", t, "{=cwe_ask_back}Anything else?", () => _hub == t, null);
            }
            st.AddDialogLine("cwe_ask_back_any", "cwe_ask_back", "close_window", "{=cwe_ask_bye}Fare you well.", null, null, 1);
        }

        private static void Topic(CampaignGameStarter st, string topic, string text) =>
            st.AddPlayerLine("cwe_ask_" + topic, "cwe_ask_options", "cwe_ask_reply", text, () => Can(topic), () => Answer(topic, null));

        /// <summary>A topic about one of a list: the player picks it from repeated lines.</summary>
        private static void List(CampaignGameStarter st, string topic, string text, string prompt, Func<List<object>> items, Func<object, string> label)
        {
            st.AddPlayerLine("cwe_ask_" + topic, "cwe_ask_options", "cwe_ask_" + topic + "_list", text,
                () => Can(topic) && items().Count > 0, () => ConversationSentence.SetObjectsToRepeatOver(items(), 5));
            st.AddDialogLine("cwe_ask_" + topic + "_prompt", "cwe_ask_" + topic + "_list", "cwe_ask_" + topic + "_pick", prompt, null, null);
            st.AddRepeatablePlayerLine("cwe_ask_" + topic + "_item", "cwe_ask_" + topic + "_pick", "cwe_ask_reply", "{=!}{CWE_ITEM}", "{=cwe_more}Something else.",
                "cwe_ask_" + topic + "_list", () => SetItem(label), () => Answer(topic, ConversationSentence.SelectedRepeatObject));
            st.AddPlayerLine("cwe_ask_" + topic + "_never", "cwe_ask_" + topic + "_pick", "cwe_ask_again", "{=cwe_never}Never mind.", null, null);
        }

        private static bool SetItem(Func<object, string> label)
        {
            object o = ConversationSentence.CurrentProcessedRepeatObject;
            if (o == null) return false;
            ConversationSentence.SelectedRepeatLine.SetTextVariable("CWE_ITEM", label(o));
            return true;
        }

        // ---------------------------------------------------------------- the hub

        private static bool HubCondition(string token)
        {
            if (!BattleSettings.DialogueAsk || !KnowledgeBehavior.Active || KnowledgeBehavior.Instance == null) return false;
            Hero h = Hero.OneToOneConversationHero;
            switch (token)
            {
                case "hero_main_options": return h != null && h != Hero.MainHero && !h.IsPrisoner && !(MobileParty.ConversationParty?.IsCaravan ?? false);
                case "caravan_talk": return MobileParty.ConversationParty?.IsCaravan == true;
                default: return CharacterObject.OneToOneConversationCharacter != null;
            }
        }

        private static void Begin(string token)
        {
            _speaker = Speaker.Current();
            _hub = token;
            _lastTopic = null;
            _lastSubject = null;
            _lastUnknown = false;
        }

        private static bool OpenCondition()
        {
            Speaker s = _speaker ?? (_speaker = Speaker.Current());
            string[] open = s == null ? new[] { "Ask." } :
                s.Hostile ? new[] { "Be quick about it.", "What do you want?", "Ask, and be gone." } :
                s.Relation > 10 ? new[] { "For you, gladly. Ask.", "Of course, friend. What is it?" } :
                new[] { "Ask away.", "What would you know?", "If I can help." };
            MBTextManager.SetTextVariable("CWE_ASK_OPEN", open[(s?.Seed ?? 0) % open.Length]);
            return true;
        }

        public static bool Can(string topic)
        {
            Speaker s = _speaker;
            if (s == null) return false;
            switch (topic)
            {
                case "news": case "lord": case "way": case "lore": return true;
                case "errand": return BattleSettings.ModMapUi && !s.Hostile;
                case "weather": return BattleSettings.AskWeather && Weather.WeatherEffects.Enabled && s.Where != null && !s.Hostile;
                case "guide": return BattleSettings.AskGuide && !s.Hostile && s.Where != null && Alive.Guide.Instance != null && !Alive.Guide.Instance.Active && Roads.RoadNetwork.Current != null &&
                                     (s.Role == Role.Headman || s.Role == Role.Villager || s.Role == Role.Notable || s.Role == Role.Tavernkeeper || s.Role == Role.Townsfolk);
                case "report": return BattleSettings.AskReport && s.Role == Role.Companion && s.Hero?.PartyBelongedTo == MobileParty.MainParty;
                case "hide": return BattleSettings.AskHide && !s.Hostile && s.Where != null && s.Where.IsVillage && !Recent("hide:" + s.Where.StringId, 24) &&
                                    (s.Role == Role.Headman || s.Role == Role.Villager || s.Role == Role.Notable) && Pursuers(s.Where).Count > 0;
                case "bandits": return s.Role != Role.Lord && (s.Role != Role.Merchant || s.Where?.IsVillage == true);
                case "places": return BattleSettings.AlivePlacesAsk && !s.Hostile && (s.Role == Role.Villager || s.Role == Role.Headman || s.Role == Role.Townsfolk || s.Role == Role.Tavernkeeper || s.Role == Role.Notable);
                case "prices": return s.Role == Role.Merchant || s.Role == Role.Caravan || s.Role == Role.Tavernkeeper || s.Role == Role.Headman || s.Role == Role.Notable;
                case "recruits": return s.Role == Role.Tavernkeeper || s.Role == Role.Townsfolk || s.Role == Role.Villager || s.Role == Role.Notable || s.Role == Role.Headman;
                case "share": return s.Role == Role.Lord && !s.Hostile;
                case "warn": return (s.Role == Role.Headman || s.Role == Role.Villager || s.Role == Role.Notable) && s.Where?.IsVillage == true && Threat(s.Where) != null &&
                                    !Recent("warn:" + s.Where.StringId, 7 * 24);
                case "rumour": return !s.Hostile && s.Where != null && (s.Role == Role.Tavernkeeper || s.Role == Role.Townsfolk || s.Role == Role.Villager ||
                                      s.Role == Role.Merchant || s.Role == Role.Notable || s.Role == Role.Headman);
                case "letter":
                    // A companion of the player's party, or (courier_posts) the keeper of a wayside inn or relay post, who sends a rider.
                    return Couriers.On && LetterRecipients().Count > 0 &&
                           (s.Role == Role.Companion && s.Hero?.PartyBelongedTo == MobileParty.MainParty ||
                            BattleSettings.CourierPosts && _hub == "cwe_wild_inn" && s.Role == Role.Tavernkeeper);
            }
            return false;
        }

        private static bool CanPay()
        {
            Speaker s = _speaker;
            if (s == null || !_lastUnknown || _lastPaid || _lastTopic == null || _lastTopic == "share" || _lastTopic == "warn" || _lastTopic == "rumour" || _lastTopic == "letter" ||
                _lastTopic == "prices" || _lastTopic == "recruits" || _lastTopic == "lore" || _lastTopic == "lord" && s.Role != Role.Soldier) return false;   // (paying improves only what money can)
            if (s.Role == Role.Lord || s.Role == Role.Companion) return false;
            MBTextManager.SetTextVariable("CWE_PAY", PayCost);
            return true;
        }

        private static bool PayClickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= PayCost) return true;
            why = new TextObject("{=cwe_pay_none}You haven't the coin.");
            return false;
        }

        private static void Pay() => GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, _speaker?.Hero, PayCost, false);

        // ---------------------------------------------------------------- answers

        /// <summary>Sets the reply for a topic (and what the player learns from it).</summary>
        public static string Answer(string topic, object subject, bool paid = false)
        {
            Speaker s = _speaker ?? (_speaker = Speaker.Current());
            _lastTopic = topic;
            _lastSubject = subject;
            _lastUnknown = false;
            _lastPaid = paid;
            Asked++;
            try
            {
                _answer = s == null ? "..." : Reply(s, topic, subject, paid);
            }
            catch (Exception e)
            {
                Log.Info($"dialogue: answering {topic} failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _answer = "I couldn't say.";
            }
            Log.Info($"dialogue: {s?.Source} asked about {topic}{(subject != null ? " " + subject : "")}{(paid ? " (paid)" : "")}: {_answer}");
            return _answer;
        }

        /// <summary>Tests: answer as if this speaker were in a conversation.</summary>
        public static string AnswerAs(Speaker s, string topic, object subject, bool paid = false)
        {
            _speaker = s;
            return Answer(topic, subject, paid);
        }

        private static string Reply(Speaker s, string topic, object subject, bool paid)
        {
            switch (topic)
            {
                case "news": return News(s, paid);
                case "lord": return Lord(s, subject as Hero, paid);
                case "way": return Way(s, subject as Settlement, paid);
                case "errand": return Errand(s, subject, paid);
                case "bandits": return Bandits(s, paid);
                case "prices": return Prices(s);
                case "recruits": return Recruits(s);
                case "lore": return Lore(s);
                case "weather": return Weather_(s);
                case "hide": return Hide(s);
                case "report": return Report(s);
                case "guide": return GuideTo(s, subject as Settlement);
                case "places": return Alive.PlacesMore.Ask(s.Where != null ? LivingWorld.MapToScene(s.Where.Position.ToVec2()) : TaleWorlds.MountAndBlade.Mission.Current?.MainAgent?.Position.AsVec2 ?? Vec2.Zero);
                case "share": return Share(s, subject as Fact);
                case "warn": return Warn(s);
                case "rumour": return Rumour(s, subject);
                case "letter": return Letter(s, subject as string);
            }
            return "...";
        }

        private static string Pick(Speaker s, params string[] options) => options[(s.Seed + Asked) % options.Length];

        private static KnowledgeBehavior K => KnowledgeBehavior.Instance;

        private static string News(Speaker s, bool paid)
        {
            double now = CampaignTime.Now.ToHours;
            // news_feed (audit 12-01 THI-6): what the speaker's own place or party holds is theirs to tell even when it is local (a deed done here,
            // a job's word, bandits seen); before, the unpaid answer left every local fact out and the valley answered "Nothing worth the telling".
            bool feed = BattleSettings.NewsFeed;
            var facts = s.Knows().Where(f => !f.PlayerKnows && f.Kind != FactKind.Sighting && f.AgeHours(now) < (paid ? 60 : 30) * 24 && (paid || feed || f.Importance != Importance.Local || f.Kind == FactKind.Rumour || f.Kind == FactKind.Courier
                        || (f.Kind == FactKind.Bandits && Alive.LandMeetings.On)))   // (R-125: a robbery near is told of for the asking)
                .OrderByDescending(f => NewsWeight(f, now)).Take(paid ? 3 : 2).ToList();
            if (s.Lies(paid, 1))
            {
                Hero lord = Hero.AllAliveHeroes.Where(h => h.IsLord && h.MapFaction != null && h.MapFaction != Hero.MainHero.MapFaction).OrderBy(h => (h.StringId.GetHashCode() + s.Seed) & 0xffff).FirstOrDefault();
                Settlement town = Settlement.All.Where(x => x.IsTown).OrderBy(x => (x.StringId.GetHashCode() + s.Seed) & 0xffff).First();
                if (lord != null)
                {
                    Fact lie = K.AddPrivate(new Fact { Kind = FactKind.Army, Importance = Importance.Regional, Truth = Truth.False, Hero = lord.StringId, Settlement = town.StringId,
                        X = town.Position.ToVec2().x, Y = town.Position.ToVec2().y, Text = $"{lord.Name} is gathering an army at {town.Name}", When = now - 24 });
                    lie.Factions.Add(lord.MapFaction.StringId);
                    K.PlayerLearn(lie, s.Source + " said");
                    return $"{Pick(s, "They say", "Word is", "I hear")} {lie.Text}. {Pick(s, "Mark my words.", "You didn't hear it from me.", "Everyone knows it.")}";
                }
            }
            if (facts.Count == 0 && feed && LocalNews.Tell(s) is string local)
                return Pick(s, "Nothing from far off. But here: ", "Not much. Only this: ", "Quiet, mostly. Though ") + local;
            if (facts.Count == 0)
            {
                _lastUnknown = true;
                return Pick(s, "Nothing worth the telling.", "Quiet times, thank the heavens.", "I hear nothing new. Ask at the tavern.");
            }
            var parts = new List<string>();
            foreach (Fact f in facts)
            {
                K.PlayerLearn(f, s.Source + " said");
                parts.Add($"{Capital(f.Text.TrimEnd('.', ' '))}, {PlayerNews.Age(f)}.");
            }
            string join = Pick(s, " And ", " Also, ", " What's more, ");
            return Pick(s, "Well... ", "They say this: ", "Here is what I've heard. ") + parts[0] + string.Concat(parts.Skip(1).Select(x => join + x));
        }

        /// <summary>What is worth the telling first: a step of importance outweighs two days of age, so the realm's
        /// news of last week gives way to what was seen nearby today.</summary>
        private static double NewsWeight(Fact f, double now) => (int)f.Importance * 48.0 - f.AgeHours(now);

        private static string Lord(Speaker s, Hero lord, bool paid)
        {
            if (lord == null) return "Who?";
            double now = CampaignTime.Now.ToHours;
            Fact seen = KnowledgeBehavior.LatestSighting(s.Knows(), lord.StringId);
            bool peer = s.Role == Role.Lord && s.Hero?.MapFaction != null && s.Hero.MapFaction == lord.MapFaction;
            if ((seen == null || seen.AgeHours(now) > 48) && (peer || paid && s.Role == Role.Soldier))
            {
                // A lord knows roughly where his peers are (a day's old word); a paid soldier, where his lord went.
                Vec2 at = LogFacts.WhereIs(lord);
                Settlement near = LogFacts.Nearest(at);
                if (near != null)
                    seen = K.AddPrivate(new Fact { Kind = FactKind.Sighting, Importance = Importance.Local, Hero = lord.StringId, Settlement = near.StringId, X = at.x, Y = at.y,
                        When = now - 12, Text = $"{lord.Name} was near {near.Name}" + (lord.PartyBelongedTo?.Army != null ? " with an army" : "") });
                if (seen != null && seen.Factions.Count == 0 && lord.MapFaction != null) seen.Factions.Add(lord.MapFaction.StringId);
            }
            if (s.Lies(paid, 2))
            {
                Settlement wrong = Settlement.All.Where(x => (x.IsTown || x.IsCastle) && x.MapFaction == lord.MapFaction && x.StringId != seen?.Settlement)
                    .OrderBy(x => (x.StringId.GetHashCode() + s.Seed) & 0xffff).FirstOrDefault();
                if (wrong != null)
                {
                    Fact lie = K.AddPrivate(new Fact { Kind = FactKind.Sighting, Importance = Importance.Local, Truth = Truth.False, Hero = lord.StringId, Settlement = wrong.StringId,
                        X = wrong.Position.ToVec2().x, Y = wrong.Position.ToVec2().y, When = now - 30, Text = $"{lord.Name} was at {wrong.Name}" });
                    if (lord.MapFaction != null) lie.Factions.Add(lord.MapFaction.StringId);   // passing the lie on to a lord costs, as designed
                    K.PlayerLearn(lie, s.Source + " said");
                    return $"{lord.Name}? {Pick(s, "At", "Last I heard, at", "Gone to")} {wrong.Name}, {PlayerNews.Age(lie)}.";
                }
            }
            if (seen == null)
            {
                _lastUnknown = true;
                return Pick(s, $"I've no word of {lord.Name}.", $"{lord.Name}? Not seen hereabouts.", "Couldn't tell you.");
            }
            K.PlayerLearn(seen, s.Source + " said");
            return $"{Capital(seen.Text)}, {PlayerNews.Age(seen)}." + (seen.AgeHours(now) > 72 ? " " + Pick(s, "Who knows where by now.", "Long gone, I'd think.", "That was a while ago.") : "");
        }

        private static string Way(Speaker s, Settlement target, bool paid)
        {
            if (target == null) return "Where?";
            Vec2 from = s.Where?.Position.ToVec2() ?? MobileParty.MainParty.Position.ToVec2();
            Vec2 d = target.Position.ToVec2() - from;
            int oct = Octant(d);
            float km = d.Length * 0.05f;
            float fam = paid ? 1f : s.Familiarity(target);
            var rnd = new Random(s.Seed + target.StringId.GetHashCode());
            bool lie = s.Lies(paid, 3);
            if (lie) oct = (oct + 4) % 8;
            else if (rnd.NextDouble() > fam) { oct = (oct + (rnd.Next(2) == 0 ? 1 : 7)) % 8; km *= 0.5f + (float)rnd.NextDouble(); }
            if (!lie && fam < 0.3f && !paid)
            {
                _lastUnknown = true;
                return Pick(s, $"{target.Name}? Somewhere off to the {Eight[oct]}, far from here. I've never been.", $"Far, far to the {Eight[oct]}. That's all I know.");
            }
            string hedge = fam < 0.6f && !paid ? " " + Pick(s, "Or so I'm told.", "If memory serves.", "Ask again on the way.") : "";
            return $"{target.Name} lies {Eight[oct]} of here, {Distance(km)}.{hedge}";
        }

        private static string Bandits(Speaker s, bool paid)
        {
            Settlement at = s.Where;
            if (at == null) { _lastUnknown = true; return "I wouldn't know."; }
            Vec2 p = at.Position.ToVec2();
            bool knows = paid || s.Role == Role.Villager || s.Role == Role.Headman || s.Role == Role.Soldier || s.Role == Role.Tavernkeeper || s.Role == Role.Caravan || s.Role == Role.Companion;
            var bands = MobileParty.AllBanditParties.Where(m => m.IsActive && (m.Position.ToVec2() - p).Length < 80f).OrderBy(m => (m.Position.ToVec2() - p).LengthSquared).ToList();   // (about a day's march)
            var nests = Settlement.All.Where(x => x.IsHideout && x.Hideout != null && x.Hideout.IsInfested && (x.Position.ToVec2() - p).Length < 600f).ToList();
            if (!knows)
            {
                _lastUnknown = true;
                return bands.Count > 0 ? "There's talk of brigands. Where, I couldn't say." : "Not that I've heard.";
            }
            var parts = new List<string>();
            if (bands.Count == 0) parts.Add(Pick(s, "The roads are quiet for now.", "No bandits that I know of, lately."));
            else
            {
                Vec2 d = bands[0].Position.ToVec2() - p;
                parts.Add($"{(bands.Count == 1 ? "A band" : bands.Count <= 4 ? $"{bands.Count} bands" : "Several bands")} about; the nearest to the {Eight[Octant(d)]}, {Distance(d.Length * 0.05f)}.");
            }
            if (nests.Count > 0)
            {
                Settlement n = nests.OrderBy(x => (x.Position.ToVec2() - p).LengthSquared).First();
                var rnd = new Random(s.Seed + n.StringId.GetHashCode());
                Vec2 guess = n.Position.ToVec2() + new Vec2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * 120f;   // an area, not a point
                Vec2 d = guess - p;
                parts.Add($"There's a nest of them somewhere to the {Eight[Octant(d)]}, {Distance(d.Length * 0.05f)}, in the wild country.");
                // One fact per nest a week: asking again, here or anywhere, must not mint a fresh, shareable fact each time.
                double nowH = CampaignTime.Now.ToHours;
                if (!K.Facts.Any(x => x.Kind == FactKind.Bandits && x.Settlement == n.StringId && x.PlayerKnows && x.AgeHours(nowH) < 7 * 24))
                {
                    Fact f = K.AddPrivate(new Fact { Kind = FactKind.Bandits, Importance = Importance.Local, Settlement = n.StringId, X = guess.x, Y = guess.y,
                        When = nowH, Text = $"bandits are said to lair to the {Eight[Octant(d)]} of {at.Name}" });
                    K.PlayerLearn(f, s.Source + " said");
                }
            }
            return string.Join(" ", parts);
        }

        private static string Prices(Speaker s)
        {
            Settlement at = s.Role == Role.Caravan ? s.Party?.HomeSettlement ?? s.Where : s.Where;
            if (at?.Town != null)
            {
                var goods = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<ItemObject>().Where(i => i.IsTradeGood && i.Value > 0).Select(i => (i, r: at.Town.GetItemPrice(i, null, false) / (float)i.Value)).ToList();
                if (goods.Count >= 4)
                {
                    var cheap = goods.OrderBy(g => g.r).Take(2).Select(g => g.i.Name.ToString()).ToList();
                    var dear = goods.OrderByDescending(g => g.r).Take(2).Select(g => g.i.Name.ToString()).ToList();
                    string where = at == s.Where ? "here" : $"in {at.Name}";
                    return $"{Capital(cheap[0])} and {cheap[1]} come cheap {where}; {dear[0]} and {dear[1]} fetch a good price.";
                }
            }
            if (at?.Village != null)
                return $"We've {at.Village.VillageType?.PrimaryProduction?.Name?.ToString()?.ToLowerInvariant() ?? "little"} to sell, and we buy what the town sends.";
            _lastUnknown = true;
            return "Ask the merchants in town.";
        }

        private static string Recruits(Speaker s)
        {
            Settlement at = s.Where;
            if (at == null) { _lastUnknown = true; return "I wouldn't know."; }
            var willing = at.Notables.Select(n => (n, c: n.VolunteerTypes?.Count(v => v != null) ?? 0)).Where(x => x.c > 0).OrderByDescending(x => x.c).Take(3).ToList();
            if (willing.Count == 0) return Pick(s, "No one's looking for a fight here, not now.", "The young ones have all gone already.");
            return Pick(s, "Speak to ", "Try ", "You'll want ") + string.Join(", ", willing.Select(w => $"{w.n.Name} ({w.c} willing)")) + ".";
        }

        private static readonly Dictionary<string, string> LoreByCulture = new Dictionary<string, string>
        {
            ["empire"] = "The Empire was one, once, from the western sea to the steppe. Now three claim the purple, and every road has a tax-man and a toll for each of them.",
            ["vlandia"] = "Vlandians came over the sea as hired swords and stayed as lords. They hold to their crossbows, their heavy horse and their oaths, in that order.",
            ["battania"] = "These are the old forests. The clans remember every insult back to the first Calradian legion, and they fight from the trees.",
            ["sturgia"] = "Long winters, short tempers. The rivers are the roads here, and the boyars quarrel over every portage.",
            ["aserai"] = "The sand keeps the Aserai free. Water and trade are their wealth; the caravans cross where outsiders die.",
            ["khuzait"] = "The steppe has no walls. The Khuzait move with the grass and strike before you hear them coming.",
            ["nord"] = "The Nords came by the long ships. They hold the coasts and the fjords, and they'll trade or raid as the wind sits.",
        };

        /// <summary>ask_weather: the weather where the speaker is, as a local tells it: rain or snow lately, the fog, the mud of the roads.</summary>
        private static string Weather_(Speaker s)
        {
            Vec2 at = s.Where.Position.ToVec2();
            var ev = Weather.WeatherEffects.EventAt(at);
            string sky;
            switch (ev)
            {
                case TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.LightRain: sky = Pick(s, "It rained lately, and the ground is still wet.", "A drizzle yesterday; the fields are heavy with it."); break;
                case TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.HeavyRain: sky = Pick(s, "Rain, and more of it. The roads are running with water.", "It has poured for days. Nothing dries."); break;
                case TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Storm: sky = "A storm is on us. Only a madman would be out in it."; break;
                case TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Snowy: sky = Pick(s, "Snow lies on the ground, and the sky promises more.", "Snow. The passes will be slow."); break;
                case TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Blizzard: sky = "A blizzard. Keep your men under a roof."; break;
                default: sky = Pick(s, "The weather has been fair.", "Dry and clear, thank the heavens."); break;
            }
            var parts = new List<string> { sky };
            if (Weather.WeatherEffects.FogAt(at) > 0.5f) parts.Add("There is a fog in the mornings hereabouts; you will hear a rider before you see him.");
            int mud = Weather.WeatherEffects.Mud(MobileParty.MainParty);
            if (mud == 2) parts.Add("The roads are deep in mud: it will slow you by a fifth, less on the paved highways and in the woods.");
            else if (mud == 1) parts.Add("The tracks are muddy; a loaded horse will not make good time.");
            else if (ev == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Clear) parts.Add("The roads are dry and hard.");
            return string.Join(" ", parts);
        }

        /// <summary>ask_guide: a local to walk the way (Alive/Guide): paid, then ahead on the road.</summary>
        private static string GuideTo(Speaker s, Settlement dest)
        {
            if (dest == null) return "To where?";
            int price = Alive.Guide.Price(dest);
            if (Hero.MainHero.Gold < price) return $"A guide to {dest.Name} costs {price} denars, friend. You haven't them.";
            string why = Alive.Guide.Instance?.Start(dest, s.Where);
            if (why != null) return why;
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, s.Hero, price, false);
            return Pick(s, $"Keep my back in sight and I'll have you at {dest.Name}.", $"{dest.Name}? I'll walk you there. Mind you don't dawdle.");
        }

        /// <summary>ask_report: a companion tells how the company fares, from the numbers the campaign keeps.</summary>
        private static string Report(Speaker s)
        {
            MobileParty p = MobileParty.MainParty;
            int men = p.MemberRoster.TotalManCount, wounded = p.MemberRoster.TotalWounded, prisoners = p.PrisonRoster.TotalManCount;
            var parts = new List<string> { Pick(s, "Here is how we stand, captain.", "Since you ask:", "The company, then.") };
            parts.Add($"{men} of us{(wounded > 0 ? $", {wounded} of them wounded" : ", all on our feet")}.");
            Survival.SurvivalBehavior surv = Survival.SurvivalBehavior.Instance;
            if (Survival.SurvivalBehavior.Enabled && surv != null) parts.Add($"The men are {Survival.SurvivalBehavior.Word(surv.Fatigue)}{(surv.Thirsty ? ", and thirsty" : "")}.");
            int days = p.GetNumDaysForFoodToLast();
            parts.Add(days < 2 ? "We are nearly out of food." : days < 5 ? $"Food for {days} days; I'd buy more." : $"Food enough for {days} days.");
            if (Survival.SurvivalBehavior.Enabled && surv != null && surv.FodderDays > 0) parts.Add($"The horses are {surv.FodderDays} day{(surv.FodderDays == 1 ? "" : "s")} short of fodder.");
            float morale = p.Morale;
            parts.Add(morale < 30 ? "Spirits are low." : morale < 60 ? "Spirits are fair." : "Spirits are high.");
            if (prisoners > 0) parts.Add($"{prisoners} prisoners in tow.");
            if (p.TotalWage > 0) parts.Add($"The wages come to {p.TotalWage} denars a day.");
            return string.Join(" ", parts);
        }

        /// <summary>Hostile parties close to a village and bent on the player's party.</summary>
        private static List<MobileParty> Pursuers(Settlement near)
        {
            Vec2 p = near.Position.ToVec2();
            IFaction mine = Hero.MainHero?.MapFaction;
            return MobileParty.AllLordParties.Concat(MobileParty.AllBanditParties)
                .Where(m => m.IsActive && m.TargetParty == MobileParty.MainParty && (m.Position.ToVec2() - p).Length < 12f && (m.IsBandit || mine != null && m.MapFaction != null && m.MapFaction.IsAtWarWith(mine)))
                .ToList();
        }

        /// <summary>ask_hide: the village covers for the player: the hunters are called off for hours. The villagers risk a flogging
        /// for it, so it costs a little of their regard and they may refuse (their regard for the player, Charm and Roguery).</summary>
        private static string Hide(Speaker s)
        {
            Settlement v = s.Where;
            List<MobileParty> hunters = Pursuers(v);
            Times["hide:" + v.StringId] = CampaignTime.Now.ToHours;
            if (hunters.Count == 0) return "Hunted? I see nobody. Ease yourselves.";
            float rel = s.Hero != null ? s.Hero.GetRelationWithPlayer() : v.Notables.Count > 0 ? v.Notables.Average(n => n.GetRelationWithPlayer()) : 0f;
            float chance = 0.3f + rel / 200f + Hero.MainHero.GetSkillValue(DefaultSkills.Charm) / 500f + Hero.MainHero.GetSkillValue(DefaultSkills.Roguery) / 700f;
            if (new Random(s.Seed + (int)CampaignTime.Now.ToHours).NextDouble() < Math.Min(0.85, chance))
            {
                foreach (MobileParty m in hunters) m.Ai.SetDoNotAttackMainParty(8);
                foreach (Hero n in v.Notables) ChangeRelationAction.ApplyPlayerRelation(n, -1, false, false);
                Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, 15f);
                Log.Info($"ask: {v.Name} hides the party from {hunters.Count} hunter(s)");
                return Pick(s, "Into the barn, and quickly. If they ask, we've seen no one.", "The hay loft. We'll say you took the north road. Go!");
            }
            foreach (Hero n in v.Notables) ChangeRelationAction.ApplyPlayerRelation(n, -2, false, false);
            return Pick(s, "No. We want no trouble here. Go on your way.", "Bring that down on our heads? No. Not for any coin.");
        }

        private static string Lore(Speaker s)
        {
            string c = s.Where?.Culture?.StringId ?? s.Culture?.StringId ?? "";
            string lore = LoreByCulture.TryGetValue(c, out string l) ? l : "Hard country, and harder times. Keep to the roads and pay your tolls.";
            string here = s.Where != null ? $" {s.Where.Name} has stood {(s.Where.IsTown ? "behind its walls" : s.Where.IsCastle ? "on its rock" : "by its fields")} longer than anyone remembers." : "";
            return lore + here;
        }

        // ---------------------------------------------------------------- share

        private static string Share(Speaker s, Fact f)
        {
            if (f == null || s.Hero == null) return "...";
            Shared.Add(f.Id + "/" + s.Hero.StringId);
            double age = f.AgeHours(CampaignTime.Now.ToHours);
            bool known = s.Knows().Contains(f);
            if (s.Hero.PartyBelongedTo != null) f.Parties[s.Hero.PartyBelongedTo.StringId] = CampaignTime.Now.ToHours;
            if (f.Truth != Truth.True)
            {
                ChangeRelationAction.ApplyPlayerRelation(s.Hero, -3, false, true);
                return "That is not what my scouts say. Who sold you that tale?";
            }
            if (known) return "I know of it already. But my thanks.";
            if (age > 96) return "That is old news by now. Still, I thank you.";
            if (Recent("thanked:" + s.Hero.StringId, 24)) return "My thanks. My scouts will look into it.";   // one reward per lord a day
            Times["thanked:" + s.Hero.StringId] = CampaignTime.Now.ToHours;
            ChangeRelationAction.ApplyPlayerRelation(s.Hero, age <= 48 ? 2 : 1, false, true);
            if (Hero.MainHero.MapFaction is Kingdom && s.Hero.MapFaction == Hero.MainHero.MapFaction && f.Kind != FactKind.Bandits) GainKingdomInfluenceAction.ApplyForDefault(Hero.MainHero, 5f);
            return Pick(s, "Good. This is worth knowing. I won't forget it.", "Fresh word, and from a friend. Thank you.", "Then we must be ready. You have my thanks.");
        }

        private static string Warn(Speaker s)
        {
            Settlement v = s.Where;
            Fact threat = Threat(v, true);
            Times["warn:" + v.StringId] = CampaignTime.Now.ToHours;
            if (threat != null) threat.Settlements[v.StringId] = CampaignTime.Now.ToHours;
            if (s.Hero != null) ChangeRelationAction.ApplyPlayerRelation(s.Hero, 3, false, true);
            else foreach (Hero n in v.Notables) ChangeRelationAction.ApplyPlayerRelation(n, 1, false, false);
            string refuge = v.Village?.Bound?.Name?.ToString() ?? "the hills";
            return $"Raiders? Then we'll drive the herds to {refuge} at once. Bless you for the warning.";
        }

        /// <summary>Something the player knows (or can see) threatening a village: bandits or an enemy army near it.</summary>
        private static Fact Threat(Settlement v, bool record = false)
        {
            if (v == null || K == null) return null;
            Vec2 p = v.Position.ToVec2();
            double now = CampaignTime.Now.ToHours;
            IFaction mine = v.MapFaction;
            Fact known = K.PlayerJournal.FirstOrDefault(f => f.AgeHours(now) < 72 && (new Vec2(f.X, f.Y) - p).Length < 100f &&
                (f.Kind == FactKind.Bandits || f.Kind == FactKind.Raid || (f.Kind == FactKind.Army || f.Kind == FactKind.Sighting && f.Text.Contains("army")) &&
                 f.Factions.Any(id => Kingdom.All.FirstOrDefault(k => k.StringId == id) is Kingdom k && mine != null && k.IsAtWarWith(mine))));
            if (known != null) return known;
            MobileParty band = MobileParty.AllBanditParties.FirstOrDefault(m => m.IsActive && (m.Position.ToVec2() - p).Length < 150f &&
                                                                  (m.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length < KnowledgeBehavior.PlayerWitnessRange * 2);
            if (band == null) return null;
            var seen = new Fact { Kind = FactKind.Bandits, Importance = Importance.Local, Settlement = v.StringId, X = band.Position.ToVec2().x, Y = band.Position.ToVec2().y,
                When = now, Text = $"{band.Name} were seen near {v.Name}", PlayerKnows = true, PlayerHeard = now, PlayerSource = "you saw them" };
            return record ? K.AddPrivate(seen) : seen;   // (a line's condition writes nothing to the journal)
        }

        private static string Rumour(Speaker s, object subject)
        {
            Settlement at = s.Where;
            double now = CampaignTime.Now.ToHours;
            if (Recent("rumour:" + at.StringId, 72)) return "You've been spinning tales here already. Folk are tiring of it.";
            Times["rumour:" + at.StringId] = now;
            Hero me = Hero.MainHero;
            bool praise = !(subject is Hero);
            float chance = 0.3f + me.GetSkillValue(DefaultSkills.Roguery) / 400f + (praise ? me.GetSkillValue(DefaultSkills.Charm) / 600f : 0f);
            bool ok = new Random(s.Seed + (int)now).NextDouble() < chance;
            me.AddSkillXp(DefaultSkills.Roguery, 20f);
            if (!ok)
            {
                if (s.Hero != null) ChangeRelationAction.ApplyPlayerRelation(s.Hero, -2, false, true);
                if (at.MapFaction != null) ChangeCrimeRatingAction.Apply(at.MapFaction, 5f, true);
                return Pick(s, "Who put you up to this? I'll hear none of it.", "That's a lie and you know it. Get out of here.");
            }
            Fact f;
            if (praise)
            {
                foreach (Hero n in at.Notables) ChangeRelationAction.ApplyPlayerRelation(n, 1, false, false);
                f = new Fact { Kind = FactKind.Deed, Importance = Importance.Local, Truth = Truth.Distorted, Text = $"{me.Name} is a fair and fearless captain, they say" };
            }
            else
            {
                Hero lord = (Hero)subject;
                foreach (Hero n in at.Notables) ChangeRelationAction.ApplyRelationChangeBetweenHeroes(n, lord, -2, false);
                f = new Fact { Kind = FactKind.Rumour, Importance = Importance.Local, Truth = Truth.False, Hero = lord.StringId,
                    Text = Pick(s, $"{lord.Name} cheats his own men of their pay", $"{lord.Name} fled the field in his last battle", $"{lord.Name} sells his prisoners to the slavers") };
            }
            f.Settlement = at.StringId;
            f.X = at.Position.ToVec2().x;
            f.Y = at.Position.ToVec2().y;
            f.When = now;
            K.AddPrivate(f).Settlements[at.StringId] = now;   // planted here: it travels from here like any talk
            f.PlayerKnows = true;
            f.PlayerHeard = now;
            f.PlayerSource = "you spread it";
            return praise ? Pick(s, "Is that so? I'll tell the others.", "A fine tale. It'll be all over town by evening.")
                          : Pick(s, "No! I always thought there was something about him.", "Well, well. I'll not keep that to myself.");
        }

        private static string Letter(Speaker s, string kind)
        {
            if (_letterTo == null) return "To whom?";
            Couriers.Errand e = Couriers.SendLetter(_letterTo, kind ?? "come", out string why);
            return e != null ? $"I'll see a rider off to {_letterTo.Name} at once." : $"We can't: {why}.";
        }

        // ---------------------------------------------------------------- lists

        private static List<object> LordsToAsk()
        {
            Speaker s = _speaker;
            if (s == null) return new List<object>();
            var known = s.Knows().Where(f => f.Kind == FactKind.Sighting && f.Hero != null).OrderByDescending(f => f.When).Select(f => f.Hero).Distinct().ToList();
            var heroes = new List<Hero>();
            foreach (string id in known) { Hero h = Hero.Find(id); if (h != null) heroes.Add(h); }
            if (s.Hero?.MapFaction != null && s.Role == Role.Lord) heroes.AddRange(Hero.AllAliveHeroes.Where(h => h.IsLord && h.MapFaction == s.Hero.MapFaction).OrderByDescending(h => h.Clan?.Renown ?? 0f).Take(6));
            if (s.Where?.OwnerClan?.Leader != null) heroes.Add(s.Where.OwnerClan.Leader);
            if (s.Where?.MapFaction?.Leader != null) heroes.Add(s.Where.MapFaction.Leader);
            return heroes.Where(h => h != null && h.IsAlive && h != Hero.MainHero && h != s.Hero && h.IsLord).Distinct().Take(8).Cast<object>().ToList();
        }

        private static List<object> Destinations()
        {
            Speaker s = _speaker;
            Vec2 p = s?.Where?.Position.ToVec2() ?? MobileParty.MainParty.Position.ToVec2();
            var forts = Settlement.All.Where(x => (x.IsTown || x.IsCastle) && x != s?.Where).OrderBy(x => (x.Position.ToVec2() - p).LengthSquared).Take(6);
            var villages = Settlement.All.Where(x => x.IsVillage && x != s?.Where).OrderBy(x => (x.Position.ToVec2() - p).LengthSquared).Take(2);
            return forts.Concat(villages).Cast<object>().ToList();
        }

        private static List<object> ShareCandidates()
        {
            Speaker s = _speaker;
            if (s?.Hero?.MapFaction == null || K == null) return new List<object>();
            double now = CampaignTime.Now.ToHours;
            IFaction theirs = s.Hero.MapFaction;
            return K.PlayerJournal.Where(f => f.AgeHours(now) < 7 * 24 && !Shared.Contains(f.Id + "/" + s.Hero.StringId) &&
                (f.Kind == FactKind.Army || f.Kind == FactKind.Siege || f.Kind == FactKind.Sighting || f.Kind == FactKind.Bandits || f.Kind == FactKind.Raid) &&
                (f.Kind == FactKind.Bandits || f.Factions.Any(id => (Kingdom.All.FirstOrDefault(k => k.StringId == id) as IFaction ?? Clan.All.FirstOrDefault(c => c.StringId == id)) is IFaction fa && fa.IsAtWarWith(theirs))))
                .Take(5).Cast<object>().ToList();
        }

        private static List<object> RumourSubjects()
        {
            Speaker s = _speaker;
            var list = new List<object> { "self" };
            if (s?.Where == null) return list;
            var lords = new List<Hero>();
            if (s.Where.OwnerClan?.Leader != null) lords.Add(s.Where.OwnerClan.Leader);
            if (s.Where.MapFaction?.Leader != null) lords.Add(s.Where.MapFaction.Leader);
            lords.AddRange(Hero.AllAliveHeroes.Where(h => h.IsLord && h.MapFaction != null && h.MapFaction == s.Where.MapFaction).OrderByDescending(h => h.Clan?.Renown ?? 0f).Take(3));
            list.AddRange(lords.Where(h => h != Hero.MainHero && h.Clan != Clan.PlayerClan).Distinct().Take(4));
            return list;
        }

        private static List<object> LetterRecipients() =>
            Clan.PlayerClan.Heroes.Where(h => h.IsAlive && h != Hero.MainHero && h.PartyBelongedTo != null && h.PartyBelongedTo != MobileParty.MainParty && h.PartyBelongedTo.LeaderHero == h)
                .Cast<object>().ToList();

        // ---------------------------------------------------------------- words

        public static int Octant(Vec2 d)
        {
            double ang = Math.Atan2(d.x, d.y) * 180.0 / Math.PI;   // 0 = north (+y), clockwise
            if (ang < 0) ang += 360.0;
            return (int)Math.Round(ang / 45.0) % 8;
        }

        public static string Distance(float km)
        {
            float days = km / 3.9f, hours = days * 24f;
            if (hours < 1f) return "just over the next rise";
            if (hours < 3f) return "an hour or two's walk";
            if (hours < 9f) return "a few hours' march";
            if (days < 0.75f) return "half a day's march";
            if (days < 1.3f) return "a day's march";
            if (days < 1.8f) return "a day and a half";
            return $"some {Math.Round(days):F0} days' march";
        }

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        private static string Lower(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
    }
}
