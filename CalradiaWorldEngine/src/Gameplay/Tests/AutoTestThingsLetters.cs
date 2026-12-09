using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// things_letters (R-160, tools/design/LIVING_LETTERS.md). "livingnew town_V1 1 set:living_letters=1 play:things_letters" on MiniHy.
    /// One letter from the player's own talk to its answer, then one waylaid:
    /// 1. the player talks to a companion and gives her a goodwill letter for a lord through the dialogue lines themselves;
    /// 2. she leaves his party when the talk ends, leads her own with her escort, and her own character is seen riding in it;
    /// 3. a save while she rides goes through;
    /// 4. she reaches him: the relation rises, and nothing is told to the player yet;
    /// 5. she rides back and keeps beside the player; "What answer do you bring?" plays her answer; she and the escort fall in;
    /// 6. a second letter: her party is attacked on the road and beaten (the native battle and its captivity), and the news names her.
    /// Setup (forced, not claims): a wanderer made a companion, two mounted troops, gold, a lord at peace a kilometre or more away marked as met, the
    /// campaign clock run faster, and in 6 the bandits' attack itself (StartBattleAction) with men added to them.
    /// Not covered: a load in mid-journey (it needs a second run), the follow and meet letters, the unasked rejoin after a day.
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsLetters()
        {
            Pin("living_letters", TurnOn("living_letters"));
            BattleSettings.Override("messengers", "1");
            MobileParty main = MobileParty.MainParty;
            Mission m = Mission.Current;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) { Fail("KnowledgeBehavior MISSING"); yield break; }
            float intercept0 = Couriers.InterceptChance, scale0 = CampaignTicker.TimeScale;
            Couriers.InterceptChance = 0f;

            // ---- setup
            Hero her = main.MemberRoster.GetTroopRoster().Select(e => e.Character).Where(c => c.IsHero && c.HeroObject.IsPlayerCompanion).Select(c => c.HeroObject).FirstOrDefault();
            if (her == null)
            {
                her = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.CompanionOf == null && !h.IsPrisoner && h.PartyBelongedTo == null);
                if (her != null)
                {
                    AddCompanionAction.Apply(Clan.PlayerClan, her);
                    AddHeroToPartyAction.Apply(her, main, false);
                }
            }
            Check(her != null && her.PartyBelongedTo == main, $"setup: a companion in the player's party ({her?.Name})");
            if (her == null || her.PartyBelongedTo != main) yield break;
            CharacterObject horse = CharacterObject.All.Where(c => c.Culture == Hero.MainHero.Culture && !c.IsHero && c.IsMounted && c.Occupation == Occupation.Soldier)
                                                   .OrderBy(c => c.Tier).FirstOrDefault();
            if (horse != null && Bearers.PickEscort(main.MemberRoster, Bearers.MaxEscorts).Sum(x => x.Count) < Bearers.MaxEscorts) main.MemberRoster.AddToCounts(horse, Bearers.MaxEscorts);
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 2000, true);
            Vec2 me = main.Position.ToVec2();
            Hero lord = Hero.AllAliveHeroes.Where(h => h.IsLord && h.Clan != Clan.PlayerClan && !h.IsPrisoner && !h.IsChild && h.MapFaction != null &&
                                                       !h.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) && (h.CurrentSettlement != null || h.PartyBelongedTo != null) &&
                                                       (LogFacts.WhereIs(h) - me).Length > 20f)   // (a ride of a kilometre at least: not the town at whose gate the player stands)
                            .OrderBy(h => (LogFacts.WhereIs(h) - me).LengthSquared).FirstOrDefault();
            if (lord == null) { Fail("setup: no lord at peace to write to"); yield break; }
            lord.SetHasMet();
            float away = (LogFacts.WhereIs(lord) - me).Length;
            Record($"  setup: {her.Name} carries; {lord.Name} of {lord.Clan?.Name} is {away * 0.05f:F1} km away ({(lord.CurrentSettlement != null ? "in " + lord.CurrentSettlement.Name : "with " + lord.PartyBelongedTo?.Name)}), relation {lord.GetRelationWithPlayer():F0}");
            yield return 2f;
            int menBefore = main.MemberRoster.TotalManCount, goldBefore = Hero.MainHero.Gold;
            int relBefore = (int)lord.GetRelationWithPlayer();

            // ---- 1. the player gives her the letter, by the dialogue lines
            Agent herAgent = m.Agents.FirstOrDefault(a => a.IsActive() && a.IsHuman && a.Character == her.CharacterObject);
            Check(herAgent != null, $"she is with the player in the world ({(herAgent != null ? $"{(herAgent.Position.AsVec2 - m.MainAgent.Position.AsVec2).Length:F0} m" : "no agent of hers")})");
            if (herAgent == null) yield break;
            int given0 = LetterDialogue.Given;
            var seen = new List<string>();
            foreach (float w in LetterTalk(herAgent, seen, o => o.Id == "cwe_ll_give" || o.Id == "cwe_ll_goodwill_pick" || (o.Id == "cwe_ll_item" && (o.Text?.ToString() ?? "").StartsWith(lord.Name.ToString())))) yield return w;
            yield return 1.5f;
            Couriers.Errand first = Couriers.ErrandOf(her);
            Check(LetterDialogue.Given == given0 + 1 && first != null, $"the talk gave her the letter (lines: {string.Join(" > ", seen)}); she said: \"{LetterDialogue.LastReply}\"");
            if (first == null) yield break;
            MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == first.Party && x.IsActive);
            if (p == null) { Fail("her party is not on the map"); yield break; }

            // ---- 2. she leads her own party and is seen riding in it
            Check(p.LeaderHero == her && her.PartyBelongedTo == p && p.MemberRoster.TotalManCount == 1 + Bearers.MaxEscorts,
                  $"she leads it: leader {p.LeaderHero?.Name}, {p.MemberRoster.TotalManCount} riders, \"{p.Name}\"");
            Check(main.MemberRoster.TotalManCount == menBefore - 1 - Bearers.MaxEscorts && !main.MemberRoster.Contains(her.CharacterObject) && Hero.MainHero.Gold < goldBefore,
                  $"she and her escort left the player's party ({menBefore} -> {main.MemberRoster.TotalManCount}); the road cost {goldBefore - Hero.MainHero.Gold} denars");
            Agent rider = null;
            for (int i = 0; i < 60 && rider == null; i++)
            {
                yield return 1f;
                rider = m.Agents.FirstOrDefault(a => a.IsActive() && a.IsHuman && a.Character == her.CharacterObject && PartyPresence.Instance?.PartyOf(a) == p);
            }
            Check(rider != null && rider.MountAgent != null, $"her own character rides in her party ({(rider != null ? $"mount {rider.MountAgent?.Character?.Name}, {(rider.Position.AsVec2 - m.MainAgent.Position.AsVec2).Length:F0} m off" : "not seen in 60 s")})");
            Vec2 at0 = p.Position.ToVec2();
            yield return 10f;
            Check((p.Position.ToVec2() - at0).Length > 0.5f, $"the party moves ({(p.Position.ToVec2() - at0).Length:F1} map units in 10 s, speed {p.Speed:F1})");

            // ---- 3. a save while she rides
            Check(CalradiaWorldEngine.Gameplay.Save.SaveService.QuickSave(), "quicksave queued while she rides");
            for (int i = 0; i < 60 && CalradiaWorldEngine.Gameplay.Save.SaveService.IsSaving; i++) yield return 0.5f;
            Check(!CalradiaWorldEngine.Gameplay.Save.SaveService.IsSaving && p.IsActive && Couriers.ErrandOf(her) == first, "saved; her party and her errand are as they were");

            // ---- 4. the reading
            CampaignTicker.TimeScale = Math.Max(scale0, 24f);
            for (int i = 0; i < 1200 && !first.Returning && p.IsActive; i++) yield return 0.5f;
            int gain = LetterRules.GoodwillGain(her.GetSkillValue(DefaultSkills.Charm));
            Check(first.Returning && !first.Undelivered && (int)lord.GetRelationWithPlayer() == Math.Min(100, relBefore + gain),
                  $"delivered: relation {relBefore} -> {lord.GetRelationWithPlayer():F0} (her Charm {her.GetSkillValue(DefaultSkills.Charm)} earns {gain}); {Couriers.LastReport}");

            // ---- 5. back, asked, and fallen in
            for (int i = 0; i < 1200 && first.Back <= 0 && p.IsActive; i++) yield return 0.5f;
            CampaignTicker.TimeScale = scale0;
            Check(first.Back > 0 && p.IsActive, $"she is back beside the player ({(p.Position.ToVec2() - main.Position.ToVec2()).Length * 50f:F0} m by the map)");
            rider = null;
            for (int i = 0; i < 60 && rider == null; i++)
            {
                yield return 1f;
                rider = m.Agents.FirstOrDefault(a => a.IsActive() && a.IsHuman && a.Character == her.CharacterObject && (a.Position.AsVec2 - m.MainAgent.Position.AsVec2).Length < 60f);
            }
            Check(rider != null, $"she is in the world near the player ({(rider != null ? $"{(rider.Position.AsVec2 - m.MainAgent.Position.AsVec2).Length:F0} m" : "not within 60 m in 60 s")})");
            if (rider != null)
            {
                int asked0 = LetterDialogue.Asked, scrolls0 = LetterDialogue.ScrollsShown;
                seen.Clear();
                foreach (float w in LetterTalk(rider, seen, o => o.Id == "cwe_ll_ask" || o.Id == "cwe_ll_fall_in")) yield return w;
                yield return 2f;
                Check(LetterDialogue.Asked == asked0 + 1 && LetterDialogue.LastReply.Contains(lord.Name.ToString()),
                      $"\"What answer do you bring?\" (lines: {string.Join(" > ", seen)}): \"{LetterDialogue.LastReply}\"");
                Check(LetterDialogue.ScrollsShown == scrolls0 + 1, $"she held the reply as she told it (native carry_scroll in her off hand; mounted {rider.MountAgent != null})");
            }
            Check(her.PartyBelongedTo == main && !p.IsActive && Couriers.ErrandOf(her) == null, $"she fell in again and her party ended ({her.PartyBelongedTo?.Name}; party active {p.IsActive})");
            Check(main.MemberRoster.TotalManCount == menBefore, $"her escort is back ({main.MemberRoster.TotalManCount} of {menBefore})");
            Check(WorldRunning() && m.Mode != MissionMode.Conversation, $"back in the world, mode {m.Mode}");

            // ---- 6. waylaid: the native battle and its captivity
            Couriers.Errand second = LetterDialogue.Give(her, lord, LetterRules.News);   // (the step the talk's end runs; the talk itself is proven at 1.)
            MobileParty p2 = second == null ? null : MobileParty.All.FirstOrDefault(x => x.StringId == second.Party && x.IsActive);
            MobileParty bandits = MobileParty.All.Where(x => x.IsActive && x.IsBandit && x.MapEvent == null && x.CurrentSettlement == null)
                                             .OrderBy(x => (x.Position.ToVec2() - me).LengthSquared).FirstOrDefault();
            Check(p2 != null && bandits != null, $"a second letter rides ({p2?.Name}); bandits to waylay her: {bandits?.Name}");
            if (p2 != null && bandits != null)
            {
                yield return 3f;
                CharacterObject looter = bandits.MemberRoster.GetTroopRoster().Select(x => x.Character).FirstOrDefault(c => !c.IsHero);
                if (looter != null) bandits.MemberRoster.AddToCounts(looter, 40);
                bandits.Position = p2.Position;
                int facts0 = k.Facts.Count(f => f.Kind == FactKind.Courier);
                StartBattleAction.Apply(bandits.Party, p2.Party);
                CampaignTicker.TimeScale = Math.Max(scale0, 24f);
                for (int i = 0; i < 600 && p2.IsActive; i++) yield return 0.5f;
                CampaignTicker.TimeScale = scale0;
                yield return 2f;
                Fact news = k.Facts.LastOrDefault(f => f.Kind == FactKind.Courier && f.Hero == her.StringId);
                Record($"  after the fight: her party active {p2.IsActive}; she is alive {her.IsAlive}, prisoner {her.IsPrisoner} of {her.PartyBelongedToAsPrisoner?.Name}, in party {her.PartyBelongedTo?.Name}; {Couriers.LastReport}");
                Check(!p2.IsActive && her.IsAlive, "her party was beaten and she lives");
                Check(news != null && k.Facts.Count(f => f.Kind == FactKind.Courier) > facts0 && news.Text.Contains(her.Name.ToString()), $"it is news, and names her: {news?.Text}");
                Check(her.IsPrisoner ? Couriers.ErrandOf(her) == null && Couriers.BearersTaken >= 1 : Couriers.ErrandOf(her)?.AfootUntil > 0,
                      her.IsPrisoner ? $"taken: her captivity is native's (held by {her.PartyBelongedToAsPrisoner?.Name}); the errand ended" : "she got away: she walks back");
            }
            Couriers.InterceptChance = intercept0;
            CampaignTicker.TimeScale = scale0;
            // (Nothing of the word is left riding for the words after it.)
            Couriers.Errand left = Couriers.ErrandOf(her);
            if (left != null && left.Party != null)
            {
                bool rejoined = Couriers.Rejoin(left, "the test is over");
                Record($"  cleanup: her errand #{left.Id} ended, rejoined {rejoined}");
            }
            yield return 1f;
            Check(WorldRunning(), "world running");
        }

        /// <summary>The player talks to her and takes, at each turn, the first option the pick accepts (else the last, which leaves).</summary>
        private IEnumerable<float> LetterTalk(Agent who, List<string> seen, Func<ConversationSentenceOption, bool> pick)
        {
            if (Conversation.OpenWorldConversations.Instance == null || !Conversation.OpenWorldConversations.Instance.StartTalk(who)) { Fail($"talk with {who.Name} did not start"); yield break; }
            ConversationManager cm = Campaign.Current.ConversationManager;
            yield return 1.5f;
            for (int step = 0; step < 24 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                int i = options.FindIndex(o => pick(o));
                if (i < 0) i = options.Count - 1;
                seen.Add(options[i].Id);
                cm.DoOption(i);
                yield return 0.8f;
            }
            if (cm.IsConversationInProgress) cm.EndConversation();
            yield return 1f;
        }
    }
}
