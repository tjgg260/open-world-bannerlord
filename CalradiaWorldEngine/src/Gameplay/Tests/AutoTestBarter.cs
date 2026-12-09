using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BarterSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:barter (vanilla completeness: barter with a lord): a lord at peace with the player, spawned in front of
        /// them, talked to: native's "There is something I'd like to discuss." then "I have a proposal that may benefit us
        /// both." opens native's barter over the world (BarterManager.BarterBegin, the mission in Barter mode); cancelled,
        /// the talk ends and the world walks on (mission mode back, the player in control).
        /// </summary>
        private IEnumerable<float> BarterTest()
        {
            GoHome();
            yield return 2f;
            IFaction mine = MobileParty.MainParty.MapFaction;
            Hero lord = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && !h.IsPrisoner && h.MapFaction is Kingdom && !h.MapFaction.IsAtWarWith(mine) &&
                                                                h != Hero.MainHero && h.Clan != Clan.PlayerClan && BarterManager.Instance.CanPlayerBarterWithHero(h));
            Check(lord != null, $"a lord to barter with: {lord?.Name} ({lord?.MapFaction?.Name})");
            if (lord == null) yield break;
            Agent me = _world.MainAgent;
            Agent agent = SpawnInFront(lord.CharacterObject, me, 2.5f);
            if (agent == null) { Fail("the lord could not be shown"); yield break; }
            yield return 1f;
            BarterData begun = null;
            BarterManager.BarterBeginEventDelegate onBegin = args => begun = args;
            BarterManager.Instance.BarterBegin += onBegin;
            try
            {
                Conversation.OpenWorldConversations.Instance?.StartTalk(agent);
                yield return 1f;
                var cm = Campaign.Current.ConversationManager;
                for (int step = 0; step < 30 && cm.IsConversationInProgress && begun == null; step++)
                {
                    var options = cm.CurOptions ?? new List<TaleWorlds.CampaignSystem.Conversation.ConversationSentenceOption>();
                    if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                    int pick = options.FindIndex(o => o.Id == "hero_barter" && o.IsClickable);
                    if (pick < 0) pick = options.FindIndex(o => o.Id == "main_option_discussions_3" && o.IsClickable);
                    // A lord meeting the player for the first time: the introductions first (run 20261021_000724 stopped there).
                    if (pick < 0) pick = options.FindIndex(o => o.Id != null && o.Id.StartsWith("lord_meet_player_response") && o.IsClickable);
                    Record($"  [lord] options: {string.Join(" | ", options.Select(o => o.Id))} -> {(pick >= 0 ? options[pick].Id : "none")}");
                    if (pick < 0) break;
                    cm.DoOption(pick);
                    yield return 0.7f;
                }
                yield return 1.5f;
                Check(begun != null && _world.Mode == MissionMode.Barter, $"native's barter over the world (begun {begun != null}, mission mode {_world.Mode}, offered {begun?.GetBarterables()?.Count() ?? 0} barterables)");
                if (begun != null) BarterManager.Instance.CancelAndFinalizePlayerBarter(Hero.MainHero, lord, begun);
                yield return 1.5f;
                for (int i = 0; i < 10 && cm.IsConversationInProgress; i++) { if ((cm.CurOptions?.Count ?? 0) == 0) cm.ContinueConversation(); else cm.DoOption(cm.CurOptions.Count - 1); yield return 0.7f; }
                if (cm.IsConversationInProgress) cm.EndConversation();
                yield return 2f;
                Check(!cm.IsConversationInProgress && _world.Mode != MissionMode.Barter && _world.Mode != MissionMode.Conversation && _world.MainAgent?.Controller == AgentControllerType.Player && WorldRunning(),
                      $"back in the world after the barter (mode {_world.Mode}, player in control {_world.MainAgent?.Controller == AgentControllerType.Player})");
            }
            finally
            {
                BarterManager.Instance.BarterBegin -= onBegin;
                if (agent.IsActive()) agent.FadeOut(false, true);
            }
        }
    }
}
