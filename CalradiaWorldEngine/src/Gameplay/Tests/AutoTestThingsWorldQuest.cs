using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using WS = CalradiaWorldEngine.Gameplay.WorldStory;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_worldquest" (R-126; the arm sets world_quests, _salt, _near, _pacing and _report to 1): a job the world
        /// made near the player, start to finish, nothing forced in what it proves. The job must come up by itself: the player waits where
        /// he is, campaign time running, up to 12 minutes of play, for the director's own offer of a hunt or a warning (relief and
        /// recovery want goods bought: not this word). The giver found in his place and the job taken in a real talk (native's issue
        /// lines; FindPerson's step to him stands in for the ride). A hunt: the player set down beside the band (the ride again), the
        /// encounter begun as riding into it begins it, and the player's own men fight it out while he keeps out of it, as the camp
        /// word's raid does (no strike-down: a fight they can't win fails here). The quest must hear of the win by itself (stage 1);
        /// then the giver is told in the job's own line and pays. A warning: the one to warn found and told in the job's own line,
        /// paid. Last, "report it": a band the player saw in the last three days told to a notable near it, by the line's own id (untried,
        /// not failed, when no band was seen). Asserts: an offer by itself in time; taken by talk; the deed counted by the quest itself;
        /// finished and paid by talk; the report line offered and answered.</summary>
        private IEnumerable<float> ThingsWorldQuest()
        {
            foreach (float w in WorldQuestBody()) yield return w;
            CampaignTicker.ForcedHour = -1f;
            _world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
        }

        private IEnumerable<float> WorldQuestBody()
        {
            WS.WorldStoryBehavior story = WS.WorldStoryBehavior.Instance;
            if (story == null || !BattleSettings.WorldQuestsNear)
            {
                Fail($"world quests near the player are off (story {story != null}, world_quests_near {BattleSettings.WorldQuestsNear}): the arm sets them");
                yield break;
            }
            var clock = Stopwatch.StartNew();
            WS.ArisingIssue issue = null;
            for (int i = 0; i < 144 && (issue = OpenWorldJob()) == null; i++) yield return 5f;
            Check(issue != null, $"a hunt or a warning near the player came up by itself in {clock.Elapsed.TotalMinutes:F1} min ({WS.ArisingDirector.WorldQuestsOffered} world jobs offered; last: {WS.ArisingDirector.LastOffer})");
            if (issue == null) yield break;
            string template = issue.Case.Template;
            Hero giver = issue.IssueOwner;
            Settlement home = giver.CurrentSettlement ?? giver.HomeSettlement;
            Record($"  \"{issue.Title}\" ({template}, from {issue.Case.Cause}) on {giver.Name} of {home?.Name}, {SceneFar(home):F0} m away: \"{issue.IssueBriefByIssueGiver}\"");
            CampaignTicker.ForcedHour = 10f;

            // Taken by talk.
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Agent him = null;
            foreach (float s in FindPerson(giver, home, a => him = a)) yield return s;
            if (him == null) { Fail($"{giver.Name} can't be found in {home?.Name}"); yield break; }
            var heard = new List<string>();
            foreach (float s in RealTalk(him, o => o.Id != null && o.Id.Contains("issue") && !o.Id.Contains("reject") && !o.Id.Contains("alternative") && !o.Id.Contains("lord"), heard)) yield return s;
            foreach (string line in heard.Take(5)) Record($"  [{giver.Name}] {line}");
            WS.ArisingQuest q = Campaign.Current.QuestManager.Quests.OfType<WS.ArisingQuest>().FirstOrDefault(x => x.IsOngoing && x.QuestGiver == giver);
            Check(q != null, $"the job taken in a talk with {giver.Name}: {q?.Title}");
            if (q == null) yield break;
            WS.QuestCase c = q.Case;
            Record($"  the scroll: \"{q.NoteText()}\"{(c.Lead != null ? $" (a stretch pencilled: {c.Lead})" : "")}");
            int gold0 = Hero.MainHero.Gold;

            if (template == WS.ArisingTemplates.Hunt)
            {
                MobileParty band = WS.ArisingTemplates.PartyById(c.Party);
                Check(band != null && band.IsActive, $"the band {c.Party} is still in the field ({band?.Name}, {band?.MemberRoster?.TotalHealthyCount ?? 0} men)");
                if (band == null || !band.IsActive) yield break;
                foreach (float s in WorldJobFight(band)) yield return s;
                Check(q.IsOngoing && c.Stage >= 1, $"the hunt heard of the win by itself: stage {c.Stage}");
                if (c.Stage < 1) yield break;
                foreach (float s in FindPerson(giver, home, a => him = a)) yield return s;
                if (him == null) { Fail($"{giver.Name} can't be found in {home?.Name} on the way back"); yield break; }
                heard.Clear();
                foreach (float s in RealTalk(him, JobLine(WS.ArisingTemplates.Say(template + ".p_report", c).ToString()), heard)) yield return s;
                foreach (string line in heard.Take(3)) Record($"  [{giver.Name}] {line}");
                Check(!q.IsOngoing && Hero.MainHero.Gold > gold0, $"told {giver.Name} the band is broken: finished {!q.IsOngoing}; gold {gold0} -> {Hero.MainHero.Gold}; \"{WS.ArisingQuest.LastEnd}\"");
            }
            else
            {
                Hero target = c.Target != null ? Hero.Find(c.Target) : null;
                Settlement there = target?.CurrentSettlement ?? (c.There != null ? Settlement.Find(c.There) : null);
                Check(target != null && target.IsAlive && there != null, $"the one to warn: {c.TargetName} at {c.ThereName}, {SceneFar(there):F0} m away");
                if (target == null || there == null) yield break;
                Agent them = null;
                foreach (float s in FindPerson(target, there, a => them = a)) yield return s;
                if (them == null) { Fail($"{target.Name} can't be found in {there.Name}"); yield break; }
                heard.Clear();
                foreach (float s in RealTalk(them, JobLine(WS.ArisingTemplates.Say(template + ".p_warn", c).ToString()), heard)) yield return s;
                foreach (string line in heard.Take(3)) Record($"  [{target.Name}] {line}");
                Check(!q.IsOngoing && Hero.MainHero.Gold > gold0, $"the warning carried to {target.Name}: finished {!q.IsOngoing}; gold {gold0} -> {Hero.MainHero.Gold}; \"{WS.ArisingQuest.LastEnd}\"");
            }

            foreach (float s in WorldJobReport(story.Data)) yield return s;
        }

        /// <summary>The first hunt or warning standing on a notable, untaken (hunts first: they are the band causes' own).</summary>
        private static WS.ArisingIssue OpenWorldJob() => Campaign.Current.IssueManager.Issues.Values.OfType<WS.ArisingIssue>()
            .Where(i => i.IssueQuest == null && i.IssueOwner != null && i.IssueOwner.IsAlive && (i.Case.Template == WS.ArisingTemplates.Hunt || i.Case.Template == WS.ArisingTemplates.Warn))
            .OrderBy(i => i.Case.Template == WS.ArisingTemplates.Hunt ? 0 : 1).FirstOrDefault();

        /// <summary>The job's own player line, by its words.</summary>
        private static Func<ConversationSentenceOption, bool> JobLine(string text) => o =>
        {
            string t = o.Text?.ToString();
            return t != null && (t == text || (text.Length > 24 && t.StartsWith(text.Substring(0, 24))));
        };

        private float SceneFar(Settlement s) => s == null ? -1f : (LivingWorld.MapToScene(s.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).Length;

        /// <summary>The band met where it is (the player set down beside it: the ride), the encounter begun as riding into it does, and the
        /// player's men left to win it; the deployment's Charge given as a player in a hurry gives it.</summary>
        private IEnumerable<float> WorldJobFight(MobileParty band)
        {
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(band.Position.ToVec2()) + new Vec2(25f, 0f)));
            yield return 3f;
            if (!band.IsActive) { Record($"  {band.Name} was gone before the player got there"); yield break; }
            _world.MainAgent?.SetMortalityState(Agent.MortalityState.Immortal);
            int mine = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            Record($"  {band.Name} ({band.MemberRoster.TotalHealthyCount} men) met where they are; the player's men: {mine}");
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, band.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) { ChargeThroughWindow(); yield return 0.5f; }
            if (Campaign.Current.ConversationManager.IsConversationInProgress)
                foreach (float w in ProofConverse("meeting", null, new[] { "fight", "attack", "so be it", "get ready", "*go" })) yield return w;
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) { ChargeThroughWindow(); yield return 0.5f; }
            Check(OpenWorldCampaignContext.InPlayerFight, $"the fight with {band.Name} begins (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            DateTime wall = DateTime.Now.AddSeconds(300);
            while (DateTime.Now < wall && OpenWorldCampaignContext.InPlayerFight)
            {
                ChargeThroughWindow();
                Battle.BattleHudView hud = Battle.BattleHudView.Instance;
                if (hud != null && hud.EndPanelUp) hud.CloseEndPanel("the test");
                yield return 2f;
            }
            Check(!OpenWorldCampaignContext.InPlayerFight, $"the player's men won it by themselves in {300 - (wall - DateTime.Now).TotalSeconds:F0} s (the band {(band.IsActive ? "still in the field" : "gone")})");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            if (seen.Count > 0) Record("  aftermath: " + string.Join("; ", seen));
            _world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
        }

        /// <summary>"Report it": a band the player saw, still out, told to a notable at peace near it whose place hasn't heard.</summary>
        private IEnumerable<float> WorldJobReport(WS.StoryData d)
        {
            if (!BattleSettings.WorldQuestsReport) { Record("  report it: off (world_quests_report 0)"); yield break; }
            float near = WS.ArisingTemplates.NearRange;
            Hero notable = null;
            MobileParty band = null;
            foreach (string id in (d?.Seen ?? new Dictionary<string, double>()).Keys)
            {
                MobileParty p = WS.ArisingTemplates.PartyById(id);
                if (p == null || !p.IsActive) continue;
                Vec2 at = p.Position.ToVec2();
                notable = Settlement.All.Where(s => (s.IsVillage || s.IsTown) && (s.Position.ToVec2() - at).Length <= near && !d.Stamps.ContainsKey("told:" + id + ":" + s.StringId)
                        && !(s.MapFaction != null && Hero.MainHero.MapFaction != null && s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)))
                    .OrderBy(s => (s.Position.ToVec2() - at).LengthSquared)
                    .SelectMany(s => s.Notables).FirstOrDefault(n => n != null && n.IsAlive && n.CurrentSettlement != null);
                if (notable != null) { band = p; break; }
            }
            if (notable == null) { Record($"  report it: untried: no band seen in the last three days with a notable near it ({d?.Seen?.Count ?? 0} seen)"); yield break; }
            Settlement s0 = notable.CurrentSettlement;
            string stamp = "told:" + band.StringId + ":" + s0.StringId;
            Record($"  report it: {band.Name} ({band.MemberRoster.TotalHealthyCount} men), seen; told to {notable.Name} of {s0.Name}");
            Agent him = null;
            foreach (float s in FindPerson(notable, s0, a => him = a)) yield return s;
            if (him == null) { Fail($"{notable.Name} can't be found in {s0.Name}"); yield break; }
            int jobs0 = WS.ArisingDirector.WorldQuestsOffered;
            var heard = new List<string>();
            foreach (float s in RealTalk(him, o => o.Id == "cwe_wq_report", heard)) yield return s;
            foreach (string line in heard.Take(3)) Record($"  [{notable.Name}] {line}");
            Check(heard.Any(h => h.Contains("cwe_wq_report:")), "the report line is offered");
            Check(d.Stamps.ContainsKey(stamp), $"told, and answered: {(WS.ArisingDirector.WorldQuestsOffered > jobs0 ? "a hunt at once" : "thanks, and the place knows")}");
        }
    }
}
