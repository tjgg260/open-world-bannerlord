using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// R-126 phase 2, "report it" (world_quests_report; QUESTS_FROM_THE_WORLD.md 5b): the listener the parts catalogue lacked. Each campaign
    /// hour, the bandit bands the player is within sight of are kept (StoryData.Seen, three days). Talking to a notable at peace with the player,
    /// one line offers what they saw, when a band seen is still in the field within the near range of the notable's place and this place hasn't
    /// been told: a free notable with a slot gives the hunt at once (ArisingDirector.OfferReported: a native issue on him, so the board and "has a
    /// task" show it); otherwise he thanks the player (+1 relation, once a band and place) and the place now knows of the band (a Knowledge fact
    /// it holds). Nothing is forced: the band and the place are real, and the player chose to speak.
    /// </summary>
    internal static class QuestReports
    {
        private const double KeepHours = 72;
        private static MobileParty _band;
        private static readonly List<string> Old = new List<string>();

        /// <summary>The bands in the player's sight now (Knowledge's witness range), and the ones seen too long ago forgotten. Hourly.</summary>
        public static void Hourly(StoryData d, double now)
        {
            MobileParty me = MobileParty.MainParty;
            if (me == null || d == null) return;
            if (d.Seen == null) d.Seen = new Dictionary<string, double>();
            Vec2 at = me.Position.ToVec2();
            float r2 = KnowledgeBehavior.PlayerWitnessRange * KnowledgeBehavior.PlayerWitnessRange;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == null || !p.IsBandit || !p.IsActive || p.CurrentSettlement != null || (p.MemberRoster?.TotalManCount ?? 0) < 3) continue;
                if ((p.Position.ToVec2() - at).LengthSquared <= r2) d.Seen[p.StringId] = now;
            }
            Old.Clear();
            foreach (KeyValuePair<string, double> kv in d.Seen) if (now - kv.Value > KeepHours) Old.Add(kv.Key);
            foreach (string k in Old) d.Seen.Remove(k);
        }

        internal static void AddDialogs(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_wq_report", "hero_main_options", "cwe_wq_report_reply", "{=cwe_wq_report_p}I saw armed men on the road, not far from here.",
                Can, Tell, 101);
            st.AddDialogLine("cwe_wq_report_line", "cwe_wq_report_reply", "hero_main_options", "{=!}{CWE_WQ_REPORT}", null, null);
        }

        private static StoryData Data => WorldStoryBehavior.Instance?.Data;

        /// <summary>The line is offered: a notable at peace with the player, a band the player saw within the near range of his place, untold here.</summary>
        private static bool Can()
        {
            _band = null;
            try
            {
                if (!WorldStoryBehavior.On || !BattleSettings.WorldQuestsReport) return false;
                Hero h = Hero.OneToOneConversationHero;
                Settlement s = h?.CurrentSettlement;
                StoryData d = Data;
                if (h == null || !h.IsNotable || s == null || d?.Seen == null || d.Seen.Count == 0) return false;
                if (s.MapFaction != null && Hero.MainHero?.MapFaction != null && s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return false;
                float near = ArisingTemplates.NearRange;
                Vec2 sp = s.Position.ToVec2();
                foreach (KeyValuePair<string, double> kv in d.Seen)
                {
                    if (d.Stamps.ContainsKey(Told(kv.Key, s))) continue;
                    MobileParty p = ArisingTemplates.PartyById(kv.Key);
                    if (p == null || !p.IsActive || (p.Position.ToVec2() - sp).Length > near) continue;
                    _band = p;
                    return true;
                }
                return false;
            }
            catch (Exception x)
            {
                Log.Info($"world quests: report line: {x.GetType().Name}: {x.Message}");
                return false;
            }
        }

        private static string Told(string band, Settlement s) => "told:" + band + ":" + s.StringId;

        /// <summary>What the notable does with it: the job, or thanks and the place knows.</summary>
        private static void Tell()
        {
            string answer = "{=cwe_wq_report_thanks}We'll keep the carts in, then. My thanks.";
            try
            {
                Hero h = Hero.OneToOneConversationHero;
                Settlement s = h?.CurrentSettlement;
                StoryData d = Data;
                MobileParty band = _band;
                if (h == null || s == null || d == null || band == null) return;
                double now = CampaignTime.Now.ToHours;
                d.Stamps[Told(band.StringId, s)] = now + KeepHours;
                if (ArisingDirector.OfferReported(d, band, h, out QuestCase made))
                {
                    answer = "{=cwe_wq_report_job}Then you know where to look. See them gone, and it's worth your while.";
                    Log.Info($"world quests: the player told {h.Name} at {s.Name} of {band.Name} ({band.MemberRoster?.TotalManCount ?? 0} men): a hunt for {made.Gold} denars");
                }
                else
                {
                    ChangeRelationAction.ApplyPlayerRelation(h, 1, false, true);
                    Knows(s, band, now);
                    Log.Info($"world quests: the player told {h.Name} at {s.Name} of {band.Name}: thanks, +1 relation; the place knows");
                }
            }
            catch (Exception x)
            {
                Log.Info($"world quests: report: {x.GetType().Name}: {x.Message}");
            }
            finally
            {
                MBTextManager.SetTextVariable("CWE_WQ_REPORT", new TextObject(answer).ToString());
                _band = null;
            }
        }

        /// <summary>The place holds the news of the band now, as told by the player.</summary>
        private static void Knows(Settlement s, MobileParty band, double now)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            Vec2 at = band.Position.ToVec2();
            var f = new Fact
            {
                Kind = FactKind.Bandits, Importance = Importance.Local, Truth = Truth.True, X = at.x, Y = at.y, Settlement = s.StringId, ByPlayer = true,
                Text = Chronicle.T("{=cwe_wq_report_fact}armed men on the road near {PLACE}", ("PLACE", s.Name?.ToString() ?? "")),
            };
            Fact added = k.Add(f) ?? f;
            added.Settlements[s.StringId] = now;
        }
    }
}
