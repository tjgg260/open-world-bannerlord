using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// Other mods' popups as talk (mod compatibility workstream 2; switch mod_popups_as_talk; tools/design/MOD_MENUS_AS_TALK.md "Popups";
    /// rules in <see cref="PopupTalkRules"/>). The user, 12-05: no menus over the world except dialogue. A popup a gameplay mod shows while
    /// the player walks the world (InformationManager.ShowInquiry, MBInformationManager.ShowMultiSelectionInquiry with one pick) is said
    /// by a person near the player instead: a companion within 30 m, else a friendly local within 15 m. Its buttons, or the list's items,
    /// are the player's lines, and when the talk ends the popup's own callback runs with that answer, as clicking it would. A talk left
    /// without an answer shows the popup after all, so no mod's event is lost. Popups with a timer, many picks, more than eight choices,
    /// none, or nobody near stay popups, as do the game's own, ours and the settings libraries'. Every gameplay mod's popup, talk or not,
    /// goes to ModPlacesBehavior.NoteText (things-todo-wild's mod places, found by name: inert until that is in the build), so a
    /// settlement it names holds it as news.
    /// <para>The hook is the two popup events themselves, not a patch on ShowInquiry (small enough to be inlined into its callers,
    /// Patches/StoryPopups): at session start each event's handlers are taken aside and ours put in their place; ours forwards to them
    /// every popup it does not turn into talk.</para>
    /// </summary>
    public sealed class PopupTalk : CampaignBehaviorBase
    {
        private sealed class Live
        {
            public InquiryData Inquiry;
            public MultiSelectionInquiryData Pick;
            public bool Pause, Prioritize;
            public Agent Speaker;
            public string Source, Say;
            public List<PopupTalkRules.Choice> Choices;
            public int Chosen = int.MinValue;
        }

        private static Live _live;
        private static bool _bypass;
        private static Action<InquiryData, bool, bool> _forwardInquiry;
        private static Action<MultiSelectionInquiryData, bool, bool> _forwardPick;
        private static readonly FieldInfo InquiryEvent = typeof(InformationManager).GetField("OnShowInquiry", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo PickEvent = typeof(MBInformationManager).GetField("OnShowMultiSelectionInquiry", BindingFlags.Static | BindingFlags.NonPublic);
        private static MethodInfo _noteText;
        private static bool _noteLooked;

        /// <summary>For tests and the log.</summary>
        public static int Talked, Answered, ShownAfter, Noted;
        public static readonly Dictionary<PopupTalkRules.Why, int> Kept = new Dictionary<PopupTalkRules.Why, int>();
        public static string Last = "";

        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, Start);
        public override void SyncData(IDataStore dataStore) { }

        private static void Start(CampaignGameStarter st)
        {
            _live = null;
            AddDialogs(st);
            Install();
        }

        // ---------------- the hook ----------------

        /// <summary>Takes each popup event's handlers aside and puts ours in their place (once: a second session finds ours there).</summary>
        private static void Install()
        {
            try
            {
                if (InquiryEvent != null && InquiryEvent.GetValue(null) is Action<InquiryData, bool, bool> a && !Is(a, nameof(OnInquiry)))
                {
                    _forwardInquiry = a;
                    InquiryEvent.SetValue(null, (Action<InquiryData, bool, bool>)OnInquiry);
                }
                if (PickEvent != null && PickEvent.GetValue(null) is Action<MultiSelectionInquiryData, bool, bool> b && !Is(b, nameof(OnPick)))
                {
                    _forwardPick = b;
                    PickEvent.SetValue(null, (Action<MultiSelectionInquiryData, bool, bool>)OnPick);
                }
                Log.Info($"popups as talk: hooked ({(_forwardInquiry != null ? "inquiries" : "NO inquiry handler")}, {(_forwardPick != null ? "pick lists" : "NO pick-list handler")})");
            }
            catch (Exception e) { Log.Info("popups as talk: not hooked: " + e.Message); }
        }

        private static bool Is(Delegate d, string name)
        {
            foreach (Delegate x in d.GetInvocationList()) if (x.Method.DeclaringType == typeof(PopupTalk) && x.Method.Name == name) return true;
            return false;
        }

        /// <summary>A handler that subscribed after ours went in is taken aside too, so a popup is never shown twice.</summary>
        private static void Heal<T>(FieldInfo f, ref T forward, T ours) where T : Delegate
        {
            if (!(f?.GetValue(null) is T now)) return;
            Delegate[] list = now.GetInvocationList();
            if (list.Length == 1) return;
            foreach (Delegate x in list)
                if (!(x.Method.DeclaringType == typeof(PopupTalk))) forward = (T)Delegate.Combine(forward, x);
            f.SetValue(null, ours);
        }

        private static void OnInquiry(InquiryData data, bool pause, bool prioritize)
        {
            Heal(InquiryEvent, ref _forwardInquiry, (Action<InquiryData, bool, bool>)OnInquiry);
            if (_bypass || data == null || !TryTalk(data, null, pause, prioritize)) _forwardInquiry?.Invoke(data, pause, prioritize);
        }

        private static void OnPick(MultiSelectionInquiryData data, bool pause, bool prioritize)
        {
            Heal(PickEvent, ref _forwardPick, (Action<MultiSelectionInquiryData, bool, bool>)OnPick);
            if (_bypass || data == null || !TryTalk(null, data, pause, prioritize)) _forwardPick?.Invoke(data, pause, prioritize);
        }

        /// <summary>The assembly of the code that showed the popup: the first frame outside the popup managers and this class.</summary>
        private static string Caller()
        {
            try
            {
                var st = new StackTrace(2, false);
                for (int i = 0; i < st.FrameCount; i++)
                {
                    MethodBase m = st.GetFrame(i)?.GetMethod();
                    Type t = m?.DeclaringType;
                    if (t == null || t == typeof(PopupTalk) || t == typeof(InformationManager) || t == typeof(MBInformationManager)) continue;
                    return t.Assembly.GetName().Name;
                }
            }
            catch (Exception) { }
            return null;
        }

        // ---------------- the decision ----------------

        private static bool TryTalk(InquiryData q, MultiSelectionInquiryData p, bool pause, bool prioritize)
        {
            string source = Caller();
            bool fromMod = PopupTalkRules.IsFromMod(source);
            string say = q != null ? PopupTalkRules.Say(q.TitleText, q.Text) : PopupTalkRules.Say(p.TitleText, p.DescriptionText);
            if (fromMod) Note(source, say);
            if (!BattleSettings.ModPopupsAsTalk) return false;

            List<PopupTalkRules.Choice> choices;
            int min = 0, max = 1, count;
            if (q != null)
            {
                choices = PopupTalkRules.ButtonChoices(q.IsAffirmativeOptionShown, q.AffirmativeText, q.IsNegativeOptionShown, q.NegativeText);
                count = choices.Count;
            }
            else
            {
                var titles = new List<string>();
                var enabled = new List<bool>();
                foreach (InquiryElement e in p.InquiryElements ?? new List<InquiryElement>()) { titles.Add(e?.Title ?? ""); enabled.Add(e != null && e.IsEnabled); }
                min = p.MinSelectableOptionCount;
                max = p.MaxSelectableOptionCount;
                count = PopupTalkRules.PickCount(enabled, titles.Count);
                choices = PopupTalkRules.PickChoices(titles, enabled, p.IsExitShown, p.NegativeText);
            }
            bool timed = q != null && (q.ExpireTime > 0f || q.TimeoutAction != null);
            bool inWorld = Mission.Current != null && Conversation.OpenWorldConversations.Instance != null && Mission.Current.MainAgent != null;
            bool busy = inWorld && (_live != null || Campaign.Current?.ConversationManager?.IsConversationInProgress == true ||
                                    Mission.Current.Mode == MissionMode.Battle || Mission.Current.Mode == MissionMode.Conversation ||
                                    Mission.Current.Mode == MissionMode.Deployment || Mission.Current.Mode == MissionMode.Duel);
            Agent speaker = fromMod && inWorld && !busy ? FindSpeaker(Mission.Current) : null;
            PopupTalkRules.Why why = PopupTalkRules.Decide(fromMod, inWorld, busy, timed, min, max, count, speaker != null);
            if (why != PopupTalkRules.Why.Talk)
            {
                Kept[why] = Kept.TryGetValue(why, out int n) ? n + 1 : 1;
                if (fromMod) Log.Info($"popups as talk: {source}'s popup stays a popup ({why}): \"{Short(say)}\"");
                return false;
            }
            _live = new Live { Inquiry = q, Pick = p, Pause = pause, Prioritize = prioritize, Speaker = speaker, Source = source, Say = say, Choices = choices };
            if (!Conversation.OpenWorldConversations.Instance.StartTalk(speaker))
            {
                _live = null;
                Kept[PopupTalkRules.Why.Busy] = Kept.TryGetValue(PopupTalkRules.Why.Busy, out int n) ? n + 1 : 1;
                Log.Info($"popups as talk: {source}'s popup stays a popup (the talk would not start)");
                return false;
            }
            Campaign.Current.ConversationManager.ConversationEndOneShot += Finish;
            Talked++;
            Last = $"{source}: said by {speaker.Name}: \"{Short(say)}\" ({choices.Count} lines)";
            Log.Info("popups as talk: " + Last);
            return true;
        }

        /// <summary>A companion of the player's within 30 m, else the nearest friendly local within 15 m (not a hero, not on a job of
        /// another talk). Null: nobody to say it.</summary>
        private static Agent FindSpeaker(Mission m)
        {
            Agent me = m.MainAgent;
            if (me == null) return null;
            Agent best = null;
            float bestD = float.MaxValue;
            bool bestCompanion = false;
            foreach (Agent a in m.Agents)
            {
                if (a == me || !a.IsActive() || !a.IsHuman || !a.IsAIControlled || a.Age < 16f || !(a.Character is CharacterObject co)) continue;
                if (a == Alive.IncidentTalk.SpeakerNow) continue;
                bool companion = co.HeroObject != null && co.HeroObject.IsPlayerCompanion;
                if (co.IsHero && !companion) continue;
                float d = a.Position.Distance(me.Position);
                if (d > (companion ? 30f : 15f)) continue;
                bool enemy;
                try { enemy = a.IsEnemyOf(me); } catch (Exception) { enemy = true; }
                if (enemy) continue;
                if (companion && !bestCompanion || companion == bestCompanion && d < bestD) { best = a; bestD = d; bestCompanion = companion; }
            }
            return best;
        }

        private static void Note(string source, string text)
        {
            try
            {
                if (!_noteLooked)
                {
                    _noteLooked = true;
                    _noteText = typeof(PopupTalk).Assembly.GetType("CalradiaWorldEngine.Gameplay.Compat.ModPlacesBehavior")?
                        .GetMethod("NoteText", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
                }
                if (_noteText != null && _noteText.Invoke(null, new object[] { source, text }) is bool b && b) Noted++;
            }
            catch (Exception) { }
        }

        private static string Short(string s) => s == null ? "" : s.Length > 90 ? s.Substring(0, 90) + "..." : s;

        // ---------------- the talk ----------------

        private static void AddDialogs(CampaignGameStarter st)
        {
            st.AddDialogLine("cwe_pop_start", "start", "cwe_pop_opts", "{=!}{CWE_POP_SAY}", IsSpeaker, null, 270);
            for (int i = 0; i <= PopupTalkRules.MaxChoices; i++)
            {
                int k = i;
                st.AddPlayerLine("cwe_pop_opt_" + k, "cwe_pop_opts", "cwe_pop_said", "{=!}{CWE_POP_OPT_" + k + "}", () => HasChoice(k), () => Choose(k), 100 - k);
            }
            st.AddDialogLine("cwe_pop_said", "cwe_pop_said", "close_window", "{=!}{CWE_POP_SAID}", null, null, 270);
        }

        private static bool IsSpeaker()
        {
            Live l = _live;
            if (l == null || l.Chosen != int.MinValue || !(Campaign.Current.ConversationManager.OneToOneConversationAgent is Agent a) || a != l.Speaker) return false;
            MBTextManager.SetTextVariable("CWE_POP_SAY", l.Say);
            for (int i = 0; i <= PopupTalkRules.MaxChoices; i++)
                MBTextManager.SetTextVariable("CWE_POP_OPT_" + i, i < l.Choices.Count ? l.Choices[i].Text : "");
            return true;
        }

        private static bool HasChoice(int k)
        {
            Live l = _live;
            return l != null && l.Chosen == int.MinValue && k < l.Choices.Count && Campaign.Current.ConversationManager.OneToOneConversationAgent == l.Speaker;
        }

        private static void Choose(int k)
        {
            Live l = _live;
            if (l == null || k >= l.Choices.Count) return;
            l.Chosen = l.Choices[k].Answer;
            MBTextManager.SetTextVariable("CWE_POP_SAID", PopupTalkRules.Ack(l.Say.GetHashCode() ^ k));
        }

        /// <summary>The talk has ended: the popup's own callback runs with the answer; with none, the popup is shown after all.</summary>
        private static void Finish()
        {
            Live l = _live;
            _live = null;
            if (l == null) return;
            try
            {
                if (l.Chosen == int.MinValue)
                {
                    ShownAfter++;
                    Log.Info($"popups as talk: {l.Source}'s popup left without an answer: shown as a popup after all");
                    _bypass = true;
                    try
                    {
                        if (l.Inquiry != null) InformationManager.ShowInquiry(l.Inquiry, l.Pause, l.Prioritize);
                        else MBInformationManager.ShowMultiSelectionInquiry(l.Pick, l.Pause, l.Prioritize);
                    }
                    finally { _bypass = false; }
                    return;
                }
                Answered++;
                if (l.Inquiry != null)
                {
                    if (l.Chosen == -2) l.Inquiry.NegativeAction?.Invoke();
                    else l.Inquiry.AffirmativeAction?.Invoke();
                }
                else if (l.Chosen == -2) l.Pick.NegativeAction?.Invoke(new List<InquiryElement>());
                else if (l.Chosen >= 0 && l.Chosen < l.Pick.InquiryElements.Count) l.Pick.AffirmativeAction?.Invoke(new List<InquiryElement> { l.Pick.InquiryElements[l.Chosen] });
                Log.Info($"popups as talk: {l.Source}'s popup answered ({l.Chosen})");
            }
            catch (Exception e) { Log.Info($"popups as talk: {l.Source}'s answer threw: {e}"); }
        }
    }
}
