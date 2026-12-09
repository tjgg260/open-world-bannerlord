using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Wilderness;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:wilderness" (wilderness on for the run; needs wilderness_sites_&lt;scene&gt;.tsv from
        /// tools/world/wilderness.py in the world data):
        /// 1. the sites load (counts per kind);
        /// 2. at the nearest inn: its people and props appear; talking to the keeper opens the inn's lines; news, the
        ///    mercenaries, a round of drinks, a night's rest (the camp rest, the wounded mended);
        /// 3. the nearest trading post opens the owner town's market;
        /// 4. a toll is paid into the owner's trade tax;
        /// 5. a tournament in a town pitches a fair on its campground;
        /// 6. a ruin's cache;
        /// 7. off: everything goes.</summary>
        private IEnumerable<float> WildernessTest()
        {
            BattleSettings.Override("wilderness", "1");
            WildernessLife life = WildernessLife.Instance;
            var sites = WildSites.All(_world.SceneName);
            Check(life != null && sites.Count > 0, $"sites: {sites.Count} ({string.Join(", ", sites.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key}"))}){(sites.Count == 0 ? " -- " + WildSites.LastError : "")}");
            if (life == null || sites.Count == 0) yield break;
            Agent me = _world.MainAgent;
            Vec2 here = me.Position.AsVec2;
            WildSite Nearest(string kind) => sites.Where(s => s.Kind == kind && s.Owner != null).OrderBy(s => (s.At - here).LengthSquared).FirstOrDefault();

            // 2. The inn.
            WildSite inn = Nearest("inn");
            if (inn != null)
            {
                me.TeleportToPosition(Ground(inn.At + new Vec2(inn.Radius + 6f, 0f)));
                for (int i = 0; i < 10 && !life.Shown.Any(l => l.Site == inn); i++) yield return 0.5f;
                yield return 1f;
                WildernessLife.Live l = life.Shown.FirstOrDefault(x => x.Site == inn);
                Check(l != null && l.People.Count >= 3, $"{inn.Name} ({inn.Template}, {inn.Culture}): {l?.People.Count} people ({string.Join(", ", l?.People.Select(a => a.Name) ?? new string[0])}), {l?.Props.Count} props");
                Agent keeper = l?.People.FirstOrDefault(a => a.IsActive());
                ConversationManager cm = Campaign.Current.ConversationManager;
                if (keeper != null && OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(keeper))
                {
                    yield return 1.5f;
                    var ids = (cm.CurOptions ?? new List<ConversationSentenceOption>()).Select(o => o.Id).ToList();
                    Record($"  [inn] {cm.CurrentSentenceText} | options: {string.Join(", ", ids)}");
                    Check(ids.Contains("cwe_wild_inn_rest") && ids.Contains("cwe_wild_inn_news"), "the innkeeper's own lines (rest, drinks, news, mercenaries)");
                    int news = ids.IndexOf("cwe_wild_inn_news");
                    if (news >= 0) { cm.DoOption(news); yield return 1f; Record($"  [inn] news: {cm.CurrentSentenceText}"); }
                    foreach (float w in DriveConversation("inn")) yield return w;
                }
                WildDialogue.ForTest(l);
                Record($"  mercenaries: {WildDialogue.MercenariesForTest()}");
                // A night's rest, with wounded to mend.
                if (MobileParty.MainParty.MemberRoster.TotalRegulars < 10) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 12);
                var basic = Hero.MainHero.Culture.BasicTroop;
                MobileParty.MainParty.MemberRoster.AddToCounts(basic, 0, false, Math.Min(5, MobileParty.MainParty.MemberRoster.GetTroopRoster().Where(e => e.Character == basic).Sum(e => e.Number - e.WoundedNumber)));
                int wounded0 = MobileParty.MainParty.MemberRoster.TotalWoundedRegulars, rests0 = WildDialogue.Rests;
                WildDialogue.RestForTest();
                WildDialogue.AfterTalk();
                yield return 1f;
                Check(WildDialogue.Rests > rests0 && MobileParty.MainParty.MemberRoster.TotalWoundedRegulars < wounded0,
                      $"a night at the inn: wounded {wounded0} -> {MobileParty.MainParty.MemberRoster.TotalWoundedRegulars}; menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId}");
                if (Campaign.Current.CurrentMenuContext != null) GameMenu.ExitToLast();
                yield return 2f;
            }
            else Record("  no inn in the sites");

            // 3. A trading post.
            WildSite post = Nearest("trading_post");
            if (post != null)
            {
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(post.At + new Vec2(post.Radius + 6f, 0f)));
                yield return 3f;
                WildernessLife.Live l = life.ShowNow(post);
                WildDialogue.ForTest(l);
                WildDialogue.TradeForTest();
                WildDialogue.AfterTalk();
                yield return 2f;
                bool open = Game.Current.GameStateManager.ActiveState is InventoryState;
                Check(open, $"{post.Name}: trading from {post.Market?.Name}'s market (screen {Game.Current.GameStateManager.ActiveState?.GetType().Name})");
                if (open) InventoryScreenHelper.CloseScreen(false);
                yield return 2f;
            }

            // 4. A toll.
            WildSite toll = Nearest("toll");
            if (toll != null)
            {
                WildernessLife.Live l = life.ShowNow(toll);
                WildDialogue.ForTest(l);
                int tax0 = toll.Market?.Town?.TradeTaxAccumulated ?? 0, gold0 = Hero.MainHero.Gold;
                if (gold0 < 100) TaleWorlds.CampaignSystem.Actions.GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 500, true);
                WildDialogue.PayToll();
                Check(WildernessBehavior.Instance.TollPaidRecently(toll.Id) && (toll.Market?.Town?.TradeTaxAccumulated ?? 0) > tax0,
                      $"toll at {toll.Name}: {WildDialogue.Toll()} denars into {toll.Market?.Name}'s trade tax ({tax0} -> {toll.Market?.Town?.TradeTaxAccumulated})");
            }

            // 5. A fair on a town's campground.
            WildSite ground = sites.Where(s => s.Kind == "campground" && s.Owner?.IsTown == true).OrderBy(s => (s.At - here).LengthSquared).FirstOrDefault();
            if (ground != null)
            {
                Town town = ground.Owner.Town;
                if (!town.HasTournament)
                {
                    try { Campaign.Current.TournamentManager.AddTournament(Campaign.Current.Models.TournamentModel.CreateTournament(town)); }
                    catch (Exception e) { Record($"  a tournament could not be started: {e.Message}"); }
                }
                int pitched0 = life.Pitched;
                WildernessLife.Live l = life.ShowNow(ground);
                Check(life.Pitched > pitched0 && l.Camp == "fair", $"{ground.Name} with a tournament in {town.Name}: camp {l.Camp}, {l.Props.Count} props, {l.People.Count} people ({life.LastReport})");
            }

            // 6. A ruin's cache.
            WildSite ruin = Nearest("ruin");
            if (ruin != null)
            {
                me = _world.MainAgent;
                int gold0 = Hero.MainHero.Gold, looted0 = life.Looted;
                me.TeleportToPosition(Ground(ruin.At));
                for (int i = 0; i < 12 && life.Looted == looted0; i++) yield return 0.5f;
                Check(life.Looted > looted0 && Hero.MainHero.Gold > gold0, $"{ruin.Name}: {life.LastReport}");
            }

            BattleSettings.Override("wilderness", "0");
            yield return 3f;
            Check(!life.Shown.Any() && WorldRunning(), $"switched off: {life.Shown.Count()} sites shown; world running");
        }
    }
}
