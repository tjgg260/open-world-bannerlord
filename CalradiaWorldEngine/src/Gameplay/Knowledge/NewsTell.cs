using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// "What news?" (news_ask, 0 until proven; tools/design/NEWS_ASK.md; the relay for the user, 12-01: "Do we have a realistic
    /// information flow system?"). One player line on the tavern keeper's, townsfolk's and villagers' hub, a caravan's, and the road's
    /// travellers (a carter's wagon, pilgrims, refugees). The person answers from what their own place or party has heard, by the
    /// knowledge layer (news moves only physically), the gravest, newest and nearest first (<see cref="NewsTellRules"/>), and says it
    /// aloud in their own voice when their culture's table has a tell frame for it (AmbientTalk.Tell.cs). Knowing nothing: "Nothing
    /// that I've heard." What is told goes into the player's journal with its source. Honest: the lies of "I have some questions..."
    /// stay there.
    /// </summary>
    public static class NewsTell
    {
        private static readonly string[] Hubs = { "tavernkeeper_talk", "town_or_village_player", "caravan_talk", "cwe_alive_wagon", "cwe_alive_pilgrim", "cwe_alive_refugee" };

        /// <summary>The last answer, for the log and the tests.</summary>
        public sealed class Answer
        {
            public string Text, Source, Line, Voice, Role, Culture;
            public NewsTellRules.Outcome Outcome;
            public int FactId = -1, Known;
            public bool Spoken, Said;
            public override string ToString() =>
                $"{Source} ({Role}, voice {Voice ?? "none"}, {Culture}): {Outcome}{(FactId >= 0 ? $" fact {FactId}" : "")} of {Known} known: \"{Text}\" " +
                $"[{Line ?? "no table line"}{(Spoken ? ", voiced" : ", not voiced")}{(Said ? ", said aloud" : "")}]";
        }

        public static Answer Last;
        public static int Asked;
        private static bool _pending;

        public static void AddDialogs(CampaignGameStarter st)
        {
            foreach (string hub in Hubs)
            {
                string t = hub;
                st.AddPlayerLine("cwe_news_ask_" + t, t, "cwe_news_answer_" + t, "{=cwe_news_ask}What news?", () => Can(t), () => _pending = true, 97);
                st.AddDialogLine("cwe_news_answer_" + t, "cwe_news_answer_" + t, t, "{=!}{CWE_NEWS_ANSWER}", AnswerCondition, null);
            }
        }

        private static bool Can(string hub)
        {
            if (!BattleSettings.NewsAsk || !KnowledgeBehavior.Active || KnowledgeBehavior.Instance == null || CharacterObject.OneToOneConversationCharacter == null) return false;
            Hero h = Hero.OneToOneConversationHero;
            if (h != null && (h.IsLord || h.IsWanderer || h.Clan == Clan.PlayerClan)) return false;   // lords and companions: "I have some questions..."
            return hub != "caravan_talk" || MobileParty.ConversationParty?.IsCaravan == true;
        }

        /// <summary>The answer's line: worked out once as it is shown (the condition may be asked again; the answer is not).</summary>
        private static bool AnswerCondition()
        {
            if (_pending)
            {
                _pending = false;
                Agent agent = null;
                try { agent = Campaign.Current?.ConversationManager?.OneToOneConversationAgent as Agent; } catch (Exception) { }
                Speaker s = Speaker.Current();
                Last = s == null ? new Answer { Text = NewsTellRules.NoneText(NewsTellRules.Outcome.NothingHeard) } : AnswerFor(s, agent, true);
            }
            MBTextManager.SetTextVariable("CWE_NEWS_ANSWER", Last?.Text ?? "...");
            return true;
        }

        /// <summary>What this person tells, and (say) says it aloud in a conversation with them. The proof word calls it too.</summary>
        public static Answer AnswerFor(Speaker s, Agent agent, bool say)
        {
            Asked++;
            var a = new Answer { Source = s.Source };
            try
            {
                KnowledgeBehavior k = KnowledgeBehavior.Instance;
                double now = CampaignTime.Now.ToHours;
                Vec2 here = s.Where?.Position.ToVec2() ?? s.Party?.Position.ToVec2() ?? MobileParty.MainParty.Position.ToVec2();
                double kmPerUnit = Pacing.RealTimePacing.MetersPerMapUnit / 1000.0;
                List<Fact> ordered = k == null ? new List<Fact>() :
                    NewsTellRules.Order(k.Facts, s.Where?.StringId, s.Party?.StringId, now, f => (new Vec2(f.X, f.Y) - here).Length * kmPerUnit);
                a.Known = ordered.Count;
                a.Outcome = NewsTellRules.Choose(ordered, out Fact told);
                a.FactId = told?.Id ?? -1;

                a.Role = s.Character != null ? VoiceLines.RoleOf(s.Character) : "towns";
                a.Voice = agent != null && s.Character != null ? VoiceLines.AmbientVoice(s.Character, agent) : null;
                a.Culture = (s.Where?.Culture ?? s.Culture)?.StringId;
                TalkTable table = AmbientTalk.TableOf(a.Culture);
                TalkNames names = AmbientTalk.NamesTable;
                Func<string, string, bool> hasClip = VoiceLines.HasClip;
                int seed = s.Seed + Asked;
                TalkLine line;
                TalkFact tf = null;
                bool spoken = false;
                if (a.Outcome == NewsTellRules.Outcome.Tell)
                {
                    tf = AmbientTalk.Frame(told, RealmOf(s.Where), told.AgeHours(now), s.Where);
                    line = tf != null ? NewsTellRules.PickTell(table, a.Role, tf, names, a.Voice, hasClip, seed, out spoken) : null;
                    a.Text = line != null ? TalkFrames.Render(line, tf, names) : $"{Capital(told.Text.TrimEnd('.', ' '))}, {PlayerNews.Age(told)}.";
                    k.PlayerLearn(told, s.Source + " said");
                }
                else if (BattleSettings.NewsFeed && LocalNews.Tell(s) is string local)
                {
                    // news_feed: nothing new in the store, so the place's own life now (a notable's job, bandits near, bread, the harvest). Written,
                    // not voiced: no clip holds these words.
                    line = null;
                    a.Text = local;
                    a.Outcome = NewsTellRules.Outcome.Tell;
                }
                else
                {
                    line = NewsTellRules.PickNone(table, a.Role, a.Outcome, a.Voice, hasClip, out spoken);
                    a.Text = line?.Text ?? NewsTellRules.NoneText(a.Outcome);
                }
                a.Line = line?.Set;
                a.Spoken = spoken;
                if (say && spoken && agent != null) a.Said = AmbientTalk.Instance?.SayInTalk(agent, a.Voice, line, tf, a.Text) == true;
            }
            catch (Exception e)
            {
                Log.Info($"news ask: answering failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                a.Text = a.Text ?? NewsTellRules.NoneText(NewsTellRules.Outcome.NothingHeard);
            }
            Log.Info("news ask: " + a);
            return a;
        }

        private static string RealmOf(Settlement s) => s?.MapFaction is Kingdom k ? k.StringId : (s?.MapFaction as Clan)?.Kingdom?.StringId;

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
