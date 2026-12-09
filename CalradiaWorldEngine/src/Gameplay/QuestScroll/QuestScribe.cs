using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.World;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.Quests;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.QuestScroll
{
    /// <summary>
    /// The scroll's own voice (quest_scribe; GAMEPLAY_PLAN "Quest log as a medieval scroll"): the quest entries are written as
    /// notes, not as native's log lines. "Deliver 20 grain to the headman of Ryibelet before the new moon" -- a task
    /// in the imperative, its places told by the way to them (a half day's ride north-east of here, by the Epicrotea
    /// road) rather than by a marker, and its time by the moon or the days left. Applied to each stage of each quest as the
    /// quests screen builds them (a Harmony postfix on QuestItemVM's constructors): the last stage of a quest gets the
    /// objective note, and a task stage's name has its places and time told this way; the earlier stages keep native's
    /// words. Our own jobs (Alive/Jobs) are written out in full; a native quest's own task text is re-voiced.
    /// Seals (quest_seals): a lord's quest carries the red wax seal, a notable's a smaller brown one, one with no giver
    /// an ink dot (QuestItemVM.IsMainQuest, which a sandbox game never uses, marks "sealed by a lord").
    /// </summary>
    internal static class QuestScribe
    {
        private static bool _applied;
        public static int Rewritten { get; private set; }
        public static string LastNote { get; private set; } = "";

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            try
            {
                var post = new HarmonyMethod(typeof(QuestScribe), nameof(AfterItem));
                int n = 0;
                foreach (var ctor in typeof(QuestItemVM).GetConstructors())
                {
                    h.Patch(ctor, postfix: post);
                    n++;
                }
                Log.Info($"quest scribe: {n} QuestItemVM constructors patched");
            }
            catch (Exception e)
            {
                Log.Info("quest scribe: patching failed: " + e.Message);
            }
        }

        private static void AfterItem(QuestItemVM __instance)
        {
            try
            {
                if (BattleSettings.QuestStyle != "scroll") return;
                Hero giver = __instance.Quest?.QuestGiver ?? __instance.Issue?.IssueOwner ?? __instance.QuestLogEntry?.RelatedHero;
                if (BattleSettings.QuestSeals) __instance.IsMainQuest = giver != null && IsLord(giver);
                if (!BattleSettings.QuestScribe) return;
                if (__instance.Quest != null) Write(__instance, __instance.Quest);
                else if (__instance.Issue != null) WriteIssue(__instance, __instance.Issue);
            }
            catch (Exception e)
            {
                Log.Info($"quest scribe: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A lord, a lady or a clan's head: the seal is red wax. A notable, a wanderer, a headman: a plain one.</summary>
        public static bool IsLord(Hero h) => h != null && (h.IsLord || h.IsKingdomLeader || h.Clan != null && h.Clan.Leader == h && !h.IsNotable);

        // ---------------------------------------------------------------- writing

        private static void Write(QuestItemVM item, QuestBase quest)
        {
            string note = Note(quest);
            QuestStageVM last = item.Stages.LastOrDefault();
            foreach (QuestStageVM st in item.Stages)
            {
                if (st.HasATask && st.StageTask != null && st.StageTask.IsValid)
                {
                    string voiced = Voice(st.StageTask.TaskName, quest);
                    if (voiced != null) st.StageTask.TaskName = voiced;
                }
            }
            if (last != null && note != null && quest.IsOngoing)
            {
                last.DescriptionText = last.DescriptionText + "\n" + note;
                Rewritten++;
                LastNote = note;
            }
        }

        private static void WriteIssue(QuestItemVM item, IssueBase issue)
        {
            QuestStageVM last = item.Stages.LastOrDefault();
            if (last == null) return;
            string due = issue.IssueDueTime != CampaignTime.Never ? " " + Due(issue.IssueDueTime) : "";
            last.DescriptionText = last.DescriptionText + "\nThe matter may be taken up with " + issue.IssueOwner.Name + (due.Length > 0 ? "," + due : "") + ".";
        }

        /// <summary>The objective of a quest as a note, or null when nothing is known of it but the native text.</summary>
        public static string Note(QuestBase quest)
        {
            string due = quest.QuestDueTime != CampaignTime.Never ? " " + Due(quest.QuestDueTime) : "";
            string giver = quest.QuestGiver != null ? quest.QuestGiver.Name.ToString() : "the giver";
            switch (quest)
            {
                case CourierJobQuest c:
                    return $"Carry the sealed letter into {c.Target?.Name}'s hand at {Place(c.Target?.CurrentSettlement ?? c.Target?.HomeSettlement)}{due}. {(c.Urgent ? "It is wanted in haste. " : "")}Do not break the seal.";
                case EscortJobQuest e:
                    return $"Walk beside {giver}'s mules to {Place(e.To)}, and keep them in sight the whole way{due}.";
                case GateDutyJobQuest g:
                    return $"Stand a four hours' shift at the gate of {g.GateTown?.Name}, {Place(g.GateTown)}. Stay at your post{due}.";
                case BanditsJobQuest b:
                    return $"Break two bands of bandits within a half-day of {b.TownOf?.Name}, {Place(b.TownOf)}{due}. A hideout counts for the whole.";
                case WorldStory.ArisingQuest a:
                    return a.NoteText() + (due.Length > 0 ? " The term set: " + due.Trim() + "." : "");
                case LineQuest l:
                    return l.NoteText() + (due.Length > 0 ? " The term set: " + due.Trim() + "." : "");
                case BountyJobQuest o:
                    return $"Find {o.Name_} and break his band; he was last seen {(o.Band != null ? Place(Nearest(o.Band)) : "on the roads")}{due}. Taken alive, he is worth double.";
            }
            return null;
        }

        private static Settlement Nearest(MobileParty p) =>
            Settlement.All.Where(s => s.IsTown || s.IsVillage || s.IsCastle).OrderBy(s => s.Position.DistanceSquared(p.Position)).FirstOrDefault();

        /// <summary>A native task's name in the scribe's voice: the places told by their ways, the time by the moon.</summary>
        public static string Voice(string task, QuestBase quest)
        {
            if (string.IsNullOrEmpty(task)) return null;
            string text = task;
            // The first settlement named in it is told by its road.
            foreach (Settlement s in Settlement.All.Where(x => x.IsTown || x.IsVillage || x.IsCastle))
            {
                string name = s.Name.ToString();
                int at = text.IndexOf(name, StringComparison.Ordinal);
                if (at < 0) continue;
                text = text.Substring(0, at) + name + ", " + Place(s, false) + text.Substring(at + name.Length);
                break;
            }
            if (quest.QuestDueTime != CampaignTime.Never && quest.IsOngoing && text.IndexOf("before", StringComparison.OrdinalIgnoreCase) < 0) text += " " + Due(quest.QuestDueTime);
            return text;
        }

        // ---------------------------------------------------------------- the places

        /// <summary>A place told by the way to it from where the player stands: "Ryibelet, half a day's ride north-east, by
        /// the Epicrotea road".</summary>
        /// <summary>How to reach a map point from where the player stands, in words: "half a day's ride north-east".</summary>
        public static string WayTo(Vec2 map)
        {
            Vec2 d = map - MobileParty.MainParty.Position.ToVec2();
            float km = d.Length * 0.05f;
            string how = km < 1.5f ? "hard by" : km < 5f ? "a short ride" : km < 12f ? "half a day's ride" : km < 28f ? "a day's ride" : km < 60f ? $"{Math.Round(km / 28f + 0.4f)} days' ride" : "a week's journey and more";
            return km < 1.5f ? how : how + " " + Wind(d);
        }

        public static string Place(Settlement s, bool withName = true)
        {
            if (s == null) return "somewhere it is not written";
            MobileParty me = MobileParty.MainParty;
            Vec2 d = s.Position.ToVec2() - me.Position.ToVec2();
            float km = d.Length * 0.05f;   // a map unit is 50 m
            string how = km < 1.5f ? "hard by" : km < 5f ? "a short ride" : km < 12f ? "half a day's ride" : km < 28f ? "a day's ride" : km < 60f ? $"{Math.Round(km / 28f + 0.4f)} days' ride" : "a week's journey and more";
            string dir = km < 1.5f ? "" : " " + Wind(d);
            Settlement road = Settlement.All.Where(t => t.IsTown && t != s).OrderBy(t => t.Position.DistanceSquared(s.Position)).FirstOrDefault();
            string by = road != null && !s.IsTown ? $", by the {road.Name} road" : "";
            return (withName ? s.Name + ", " : "") + how + dir + by;
        }

        private static string Wind(Vec2 d)
        {
            string[] eight = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
            int i = ((int)Math.Round(Math.Atan2(d.y, d.x) / (Math.PI / 4)) + 8) % 8;
            return eight[i];
        }

        // ---------------------------------------------------------------- the time

        /// <summary>A date told by the moon and the days left.</summary>
        public static string Due(CampaignTime due)
        {
            double left = due.ToDays - CampaignTime.Now.ToDays;
            if (left < 0.0) return "(the time is past)";
            if (left < 1.0) return "before the day is out";
            if (left < 2.0) return "by tomorrow's dusk";
            if (left < 6.0) return $"within {Math.Ceiling(left)} days";
            float p = (float)((due.ToDays % WorldClock.PhaseDays) / WorldClock.PhaseDays);
            if (p >= 0.92f || p < 0.04f) return "before the new moon";
            if (p >= 0.46f && p < 0.56f) return "before the full moon";
            if (left < 10.0) return "within the week";
            if (left < 17.0) return "within a fortnight";
            if (left < 30.0) return "before the moon has turned";
            return "before the season turns";
        }
    }
}
