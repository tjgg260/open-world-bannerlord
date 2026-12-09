using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.QuestScroll;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.ViewModelCollection.Quests;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:questscroll": the quests screen (J) as a parchment scroll (Gameplay/QuestScroll).
        /// 1. Two quests from notables' issues are taken (StartIssueWithQuest), one finished (CompleteQuestWithSuccess),
        ///    so the scroll has an active and an old entry.
        /// 2. quest_style=scroll: J's screen loads CweQuestScroll on the native QuestsVM: the scroll's widgets are there,
        ///    the active list shows the quest, its stages are drawn, pencil and ink marks exist; screenshot
        ///    screens/quest_scroll.png. Tracking toggled through the VM's own command, and back.
        /// 3. quest_style=native: the game's own screen (no scroll widgets).
        /// Back in the world after each.</summary>
        private IEnumerable<float> QuestScrollTest()
        {
            GameStateManager gsm = Game.Current.GameStateManager;
            // 1. Quests to show.
            var issues = Campaign.Current.IssueManager.Issues.Values.Where(i => i != null && i.IsOngoingWithoutQuest && i.IssueOwner != null && i.IssueOwner.IsAlive).Take(6).ToList();
            var taken = new List<QuestBase>();
            foreach (IssueBase issue in issues)
            {
                if (taken.Count >= 3) break;
                try
                {
                    // An issue's quest starts (QuestBase.StartQuest: the quest manager lists it, its first log is written)
                    // when its accepting conversation ends; it is ongoing from its creation, but unlisted until then.
                    // Without the talk, it is started here, as that conversation's consequence would.
                    if (issue.StartIssueWithQuest() && issue.IssueQuest != null)
                    {
                        // The quest's own acceptance consequence when it has one (it starts the quest and sets it up: a bare
                        // StartQuest left "Landowner Needs Access to Village Commons" without its herders party, and an hour
                        // later its rival party was sent to engage null -- the campaign tick threw every frame from then on,
                        // integration run 2026-10-18 15:36).
                        QuestBase q = issue.IssueQuest;
                        var accept = q.GetType().GetMethod("QuestAcceptedConsequences", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public, null, Type.EmptyTypes, null);
                        if (!Campaign.Current.QuestManager.Quests.Contains(q) && !q.IsFinalized)
                        {
                            if (accept != null) accept.Invoke(q, null);
                            else q.StartQuest();
                        }
                        if (issue.IssueQuest.IsOngoing) taken.Add(issue.IssueQuest);
                        else Record($"  {issue.IssueQuest.Title}: not ongoing after starting");
                    }
                }
                catch (Exception e)
                {
                    Record($"  {issue.GetType().Name}: could not start its quest: {e.GetType().Name}: {e.InnerException?.Message ?? e.Message}");
                    // (Half started -- its consequence wanted a conversation: let go, not left to run.)
                    try { if (issue.IssueQuest != null && issue.IssueQuest.IsOngoing) issue.IssueQuest.CompleteQuestWithCancel(); }
                    catch (Exception) { }
                }
            }
            Record($"  quests taken: {string.Join("; ", taken.Select(q => q.Title.ToString()))} (of {issues.Count} open issues looked at)");
            if (taken.Count >= 2)
            {
                QuestBase last = taken[taken.Count - 1];
                try { last.CompleteQuestWithSuccess(); Record($"  finished: {last.Title}"); }
                catch (Exception e) { Record($"  finishing a quest failed: {e.Message}"); }
            }
            QuestBase ongoing = taken.FirstOrDefault(q => q.IsOngoing);
            yield return 1f;

            // 2. The scroll.
            BattleSettings.Override("quest_style", "scroll");
            int shown0 = QuestScrollPatch.Shown;
            gsm.PushState(gsm.CreateState<QuestsState>());
            yield return 3f;
            ScreenBase screen = ScreenManager.TopScreen;
            GauntletLayer layer = screen == null ? null : Traverse.Create(screen).Field("_gauntletLayer").GetValue<GauntletLayer>();
            QuestsVM vm = screen == null ? null : Traverse.Create(screen).Field("_dataSource").GetValue<QuestsVM>();
            if (vm != null && ongoing != null)
            {
                vm.SetSelectedQuest(ongoing);   // the active quest chosen, as J with a quest selected opens
                yield return 1f;
            }
            Widget root = layer?.UIContext?.Root;
            Widget scroll = root?.FindChild("Scroll", true);
            Check(gsm.ActiveState is QuestsState && QuestScrollPatch.Shown == shown0 + 1 && scroll != null,
                  $"J opens the scroll: state {gsm.ActiveState?.GetType().Name}, scroll movie loaded {QuestScrollPatch.Shown - shown0} time(s){(QuestScrollPatch.LastError != null ? $" (last error: {QuestScrollPatch.LastError})" : "")}, " +
                  $"scroll widget {(scroll != null ? "there" : "MISSING")}");
            var inks = new List<CweInkWidget>();
            if (root != null) Collect(root, inks);
            Check(inks.Count >= 4, $"ink marks on the scroll: {inks.Count} ({string.Join(", ", inks.GroupBy(i => i.Mark).Select(g => $"{g.Key} {g.Count()}"))})");
            int active = vm?.ActiveQuestsList?.Count ?? -1, old = vm?.OldQuestsList?.Count ?? -1;
            Widget activeList = root?.FindChild("ActiveQuestsList", true);
            Check(vm != null && active >= 1 && activeList != null && activeList.ChildCount == active,
                  $"the native quests on the scroll: {active} active ({activeList?.ChildCount} entries drawn), {old} done; chosen: {vm?.SelectedQuest?.Name}; " +
                  $"{vm?.CurrentQuestStages?.Count} stages written ({root?.FindChild("CurrentQuestStagesList", true)?.ChildCount} drawn)");
            string shot = Path.Combine(ModulePaths.Own, "screens");
            try
            {
                Directory.CreateDirectory(shot);
                TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(Path.Combine(shot, "quest_scroll.png"));
                Record($"  screenshot: {Path.Combine(shot, "quest_scroll.png")}");
            }
            catch (Exception e)
            {
                Record("  screenshot failed: " + e.Message);
            }
            yield return 1.5f;
            QuestItemVM chosen = vm?.SelectedQuest;
            if (chosen != null && chosen.IsTrackable)
            {
                bool before = chosen.IsTracked;
                chosen.ExecuteToggleQuestTrack();
                yield return 0.5f;
                bool after = chosen.IsTracked;
                chosen.ExecuteToggleQuestTrack();
                yield return 0.5f;
                Check(after != before && chosen.IsTracked == before, $"tracking from the scroll (the native command): {before} -> {after} -> {chosen.IsTracked}");
            }
            else Record($"  tracking: the chosen quest is {(chosen == null ? "none" : "not trackable")}");
            vm?.ExecuteClose();
            yield return 2f;
            Check(WorldRunning() && !(gsm.ActiveState is QuestsState), $"Done closes the scroll back to the world (state {gsm.ActiveState?.GetType().Name})");

            // 3. The native screen.
            BattleSettings.Override("quest_style", "native");
            int shown1 = QuestScrollPatch.Shown;
            gsm.PushState(gsm.CreateState<QuestsState>());
            yield return 3f;
            screen = ScreenManager.TopScreen;
            layer = screen == null ? null : Traverse.Create(screen).Field("_gauntletLayer").GetValue<GauntletLayer>();
            Check(gsm.ActiveState is QuestsState && QuestScrollPatch.Shown == shown1 && layer?.UIContext?.Root?.FindChild("Scroll", true) == null,
                  $"quest_style=native: the game's own screen ({gsm.ActiveState?.GetType().Name}, scroll not loaded)");
            gsm.PopState();
            yield return 2f;
            BattleSettings.Override("quest_style", "scroll");
            // The quests taken for the scroll are let go: none of them was set up by its own talk, so none may run on
            // into the steps after this one.
            foreach (QuestBase q in taken.Where(q => q.IsOngoing))
            {
                try { q.CompleteQuestWithCancel(); Record($"  cancelled: {q.Title}"); }
                catch (Exception e) { Record($"  cancelling {q.Title} failed: {e.GetType().Name}: {e.Message}"); }
            }
            Check(WorldRunning(), "world running");
        }

        private static void Collect(Widget w, List<CweInkWidget> into)
        {
            if (w is CweInkWidget ink) into.Add(ink);
            for (int i = 0; i < w.ChildCount; i++) Collect(w.GetChild(i), into);
        }
    }
}
