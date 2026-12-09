using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>Fastest news can physically travel: a rider changing horses, about 15 km an hour sustained.</summary>
        private const double FastestNewsKmh = 15.0;

        /// <summary>
        /// "play:news_travels" (news_ask; tools/design/NEWS_ASK.md; start in Sargot, "livingnew town_V1 ..."; set:news_physical=1): a village
        /// about 20 km from Sargot is raided by native's own action (ChangeVillageStateAction.ApplyBySettingToLooted, as a raid's end does,
        /// a bandit party the raider). The news must not be in Sargot at once; the player waits (native's wait, as a player would) until it
        /// is, at most seven days (Themys to Sargot is 4.3 days at caravan pace, on the first daily pass after); it must arrive no sooner than a rider could bring it (distance / 15 km/h) and by rider, caravan or the
        /// day's talk between places; then Sargot's tavern keeper, asked "What news?", tells it within three asks (the gravest, newest and
        /// nearest first). The keeper is asked in a real conversation when one stands in the world, else through the same answer code.
        /// The off arm, play:news_travels_off, pins news_ask=0: the news still travels, but "What news?" is not offered, so it fails there.
        /// </summary>
        private IEnumerable<float> NewsTravels()
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            Check(BattleSettings.NewsPhysical && k != null, "news_physical on and the knowledge layer running");
            if (k == null) yield break;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            Settlement home = NearestTown(me);
            double kmPerUnit = Pacing.RealTimePacing.MetersPerMapUnit / 1000.0;
            Vec2 hp = home.Position.ToVec2();
            float witness = KnowledgeBehavior.WitnessSettlementRange * 1.3f;
            Settlement village = Settlement.All
                .Where(s => s.IsVillage && s.Village != null && s.Village.VillageState == Village.VillageStates.Normal && (s.Position.ToVec2() - hp).Length > witness)
                .OrderBy(s => Math.Abs((s.Position.ToVec2() - hp).Length * kmPerUnit - 20.0)).FirstOrDefault();
            MobileParty raider = village == null ? null : MobileParty.AllBanditParties.Where(p => p.IsActive).OrderBy(p => (p.Position.ToVec2() - village.Position.ToVec2()).LengthSquared).FirstOrDefault();
            Check(village != null && raider != null, $"a village about 20 km from {home.Name} ({village?.Name}) and a band to raid it ({raider?.Name})");
            if (village == null || raider == null) yield break;
            double km = (village.Position.ToVec2() - hp).Length * kmPerUnit;
            Record($"  {village.Name} ({village.StringId}, bound to {village.Village.Bound?.Name}) is {km:F1} km from {home.Name} ({(village.Position.ToVec2() - hp).Length:F0} map units; witnesses within {KnowledgeBehavior.WitnessSettlementRange:F0}); raider {raider.Name}");

            // The raid, by native's own action.
            double t0 = CampaignTime.Now.ToHours;
            int carried0 = k.Carried, diffused0 = k.Diffused;
            ChangeVillageStateAction.ApplyBySettingToLooted(village, raider);
            yield return 1f;
            Fact raid = k.Facts.LastOrDefault(f => f.Kind == FactKind.Raid && f.Settlement == village.StringId && f.When >= t0 - 0.5);
            Check(raid != null, $"the raid became news: {raid?.Text} (held in {raid?.Settlements.Count} places, {raid?.Parties.Count} parties)");
            if (raid == null) { ChangeVillageStateAction.ApplyBySettingToNormal(village); yield break; }
            Check(!raid.Settlements.ContainsKey(home.StringId), $"{home.Name} does not know it at once (held in {string.Join(", ", raid.Settlements.Keys.Take(6))})");
            var keeperSpeaker = new Speaker { Role = Role.Tavernkeeper, Where = home, Character = home.Culture.Tavernkeeper ?? home.Culture.BasicTroop, Culture = home.Culture, Seed = 7, Honor = 1 };
            NewsTell.Answer early = NewsTell.AnswerFor(keeperSpeaker, null, false);
            Check(early.FactId != raid.Id, $"asked at once, the keeper does not tell it: \"{early.Text}\"");
            if (early.FactId == raid.Id) raid.PlayerKnows = false;   // (so the later ask is a fair test)

            // Wait, as a player would, until Sargot holds it.
            double arrivedSeen = -1;
            foreach (float w in WaitDays(7.0, 900.0, () => raid.Settlements.ContainsKey(home.StringId))) yield return w;
            if (raid.Settlements.TryGetValue(home.StringId, out double stamped)) arrivedSeen = CampaignTime.Now.ToHours;
            double floor = km / FastestNewsKmh;
            Record($"  {home.Name} heard it {(arrivedSeen < 0 ? "never" : $"{(stamped - t0):F1} h after (stamped), seen there by {(arrivedSeen - t0):F1} h")}; a rider's best {floor:F1} h; " +
                   $"carried by parties {k.Carried - carried0}, diffused {k.Diffused - diffused0}; held in {raid.Settlements.Count} places, {raid.Parties.Count} parties");
            Check(arrivedSeen >= 0, $"the news reached {home.Name} within seven days");
            if (arrivedSeen < 0) { ChangeVillageStateAction.ApplyBySettingToNormal(village); yield break; }
            Check(stamped - t0 >= floor - 0.01, $"no sooner than a rider could bring it: {(stamped - t0):F1} h for {km:F1} km ({km / Math.Max(0.1, stamped - t0):F1} km/h; the fastest {FastestNewsKmh} km/h)");
            Check(k.Carried > carried0 || k.Diffused > diffused0, "it came by a party or the day's talk between places, not out of the air");

            // Sargot's tavern keeper, asked "What news?".
            Agent keeper = _world.Agents.Where(a => a.IsActive() && a.IsHuman && (a.Character as CharacterObject)?.Occupation == Occupation.Tavernkeeper)
                .OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
            bool offered = false, told = false;
            var heard = new List<string>();
            if (keeper != null && InteractionHub.Instance != null && (keeper.Position - _world.MainAgent.Position).Length < 400f)
            {
                Vec3 front = keeper.Position + keeper.LookDirection * 1.4f;
                _world.MainAgent.TeleportToPosition(front);
                _world.MainAgent.LookDirection = (keeper.Position - front).NormalizedCopy();
                yield return 1f;
                InteractionHub.Instance.TryInteract(keeper);
                yield return 1.5f;
                ConversationManager cm = Campaign.Current.ConversationManager;
                for (int step = 0; step < 24 && cm.IsConversationInProgress && !told; step++)
                {
                    List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                    if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                    int pick = options.FindIndex(o => o.Id != null && o.Id.StartsWith("cwe_news_ask_"));
                    if (pick < 0)
                    {
                        if (step == 0 || heard.Count == 0) Record($"  [dialogue] options: {string.Join(" | ", options.Select(o => o.Id))}");
                        if (heard.Count >= 3) break;
                        int on = options.FindIndex(o => o.IsClickable && o.Id != null && !o.Id.Contains("hostile") && !o.Id.Contains("leave") && !o.Id.Contains("bye"));
                        if (on < 0 || step > 6) break;
                        cm.DoOption(on);
                        yield return 0.7f;
                        continue;
                    }
                    offered = true;
                    cm.DoOption(pick);
                    yield return 1.2f;
                    heard.Add(NewsTell.Last?.ToString() ?? cm.CurrentSentenceText);
                    told = NewsTell.Last?.FactId == raid.Id;
                    if (heard.Count >= 3) break;
                }
                foreach (float w in DriveConversation("news")) yield return w;
                Record($"  a real conversation with {keeper.Name}: \"What news?\" offered {offered}");
            }
            else
            {
                // No keeper standing in the world (the tavern is an inside room): the same answer code, as the keeper.
                offered = BattleSettings.NewsAsk;
                Record($"  no tavern keeper in the world within 400 m: asked through the answer code (the line offered: news_ask={(offered ? 1 : 0)})");
                for (int i = 0; i < 3 && offered && !told; i++)
                {
                    NewsTell.Answer a = NewsTell.AnswerFor(keeperSpeaker, null, false);
                    heard.Add(a.ToString());
                    told = a.FactId == raid.Id;
                }
            }
            foreach (string h in heard) Record("  told: " + h);
            Check(offered, "\"What news?\" is offered to the tavern keeper (news_ask)");
            Check(told, $"the tavern keeper tells of the raid on {village.Name} within three asks");
            ChangeVillageStateAction.ApplyBySettingToNormal(village);
        }
    }
}
