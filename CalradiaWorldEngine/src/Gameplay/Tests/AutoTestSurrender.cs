using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:surrender (vanilla completeness): a lord's party at war with the player, far stronger, attacks; its
        /// native meeting talk is held in the world, the lord demands surrender and the player answers native's
        /// "Don't attack! We surrender." (player_is_leaving_surrender: PlayerEncounter.PlayerSurrender). The player is
        /// taken prisoner with no fight in place; then escapes, and the war is made peace again.
        /// </summary>
        private IEnumerable<float> SurrenderTest()
        {
            bool skipWas = OpenWorldConversations.ForceSkipHostileMeetings;
            OpenWorldConversations.ForceSkipHostileMeetings = false;   // the meeting talk is the point
            var declared = new List<IFaction>();
            try
            {
                GoHome();
                yield return 2f;
                MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && e.Character.IsHero == false);
                Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
                Vec2 here = MobileParty.MainParty.Position.ToVec2();
                MobileParty lord = MobileParty.AllLordParties
                    .Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea && p.MapFaction is Kingdom &&
                                p.MapFaction != MobileParty.MainParty.MapFaction && p.LeaderHero != Hero.MainHero && p.MemberRoster.TotalHealthyCount > 20)
                    .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
                Check(lord != null, $"a lord's party to attack the player: {lord?.Name} ({lord?.MemberRoster.TotalHealthyCount} men, {lord?.MapFaction?.Name})");
                if (lord == null) yield break;
                if (!lord.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                {
                    DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, lord.MapFaction);
                    declared.Add(lord.MapFaction);
                }
                lord.Position = new CampaignVec2(here + new Vec2(2f, 0f), true);   // 100 m off
                lord.Ai.SetDoNotMakeNewDecisions(true);
                lord.SetMoveModeHold();
                yield return 3f;
                EncounterManager.StartPartyEncounter(lord.Party, PartyBase.MainParty);
                ConversationManager cm = Campaign.Current.ConversationManager;
                for (int i = 0; i < 30 && !cm.IsConversationInProgress; i++) yield return 0.5f;
                Check(cm.IsConversationInProgress && !OpenWorldCampaignContext.InPlayerFight,
                      $"{lord.Name} attacks: its meeting talk in the world (talking {cm.IsConversationInProgress}, with {cm.OneToOneConversationCharacter?.Name}; fighting {OpenWorldCampaignContext.InPlayerFight})");
                bool chosen = false;
                var said = new List<string>();
                for (int step = 0; step < 12 && cm.IsConversationInProgress && !chosen; step++)
                {
                    List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                    if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                    said.Add(string.Join(" | ", options.Select(o => o.Id)));
                    int pick = options.FindIndex(o => o.Id == "player_is_leaving_surrender");
                    if (pick >= 0) { cm.DoOption(pick); chosen = true; yield return 0.7f; continue; }
                    // A lord meeting the player for the first time: the introductions first (integration run 20261021_173341).
                    pick = options.FindIndex(o => o.Id != null && o.Id.StartsWith("lord_meet_player_response") && o.IsClickable);
                    if (pick < 0) break;
                    cm.DoOption(pick);
                    yield return 0.7f;
                }
                Record($"  options seen: {string.Join(" / ", said)}");
                Check(chosen, "the player answers \"Don't attack! We surrender.\" (player_is_leaving_surrender)");
                for (int i = 0; i < 12 && cm.IsConversationInProgress; i++) { if ((cm.CurOptions?.Count ?? 0) == 0) cm.ContinueConversation(); else cm.DoOption(0); yield return 0.7f; }
                for (int i = 0; i < 30 && !PlayerCaptivity.IsCaptive; i++) yield return 0.5f;
                yield return 2f;
                Check(PlayerCaptivity.IsCaptive && !OpenWorldCampaignContext.InPlayerFight,
                      $"surrendered: a prisoner of {PlayerCaptivity.CaptorParty?.Name} (captive {PlayerCaptivity.IsCaptive}; menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}; " +
                      $"encounter {(PlayerEncounter.Current != null ? "open" : "closed")}; no fight {!OpenWorldCampaignContext.InPlayerFight}; world running {WorldRunning()})");
                if (PlayerCaptivity.IsCaptive) EndCaptivityAction.ApplyByEscape(Hero.MainHero);
                yield return 2f;
                foreach (float w in Settle()) yield return w;
                Check(!PlayerCaptivity.IsCaptive && WorldRunning(), $"escaped again (captive {PlayerCaptivity.IsCaptive}, world running {WorldRunning()})");
                if (lord.IsActive) lord.Ai.SetDoNotMakeNewDecisions(false);
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = skipWas;
                foreach (IFaction f in declared)
                {
                    if (f.IsAtWarWith(MobileParty.MainParty.MapFaction)) MakePeaceAction.Apply(MobileParty.MainParty.MapFaction, f);
                }
            }
            GoHome();
            yield return 2f;
        }
    }
}
