using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Knowledge;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        private static Settlement NearestTown(Vec2 at) => Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).First();

        /// <summary>"play:knowledge" (news_physical=1 for the run): the knowledge layer and physical news.
        /// A war declared far away is recorded and held back; something next to the player is witnessed; a town's talk
        /// is told on entering; a caravan carries news into a town; a day's diffusion reaches the neighbours; the
        /// encyclopedia's "last seen" is what the player heard. knowledge_dump.txt.</summary>
        private IEnumerable<float> KnowledgeTest()
        {
            BattleSettings.Override("news_physical", "1");
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) { Fail("KnowledgeBehavior MISSING"); yield break; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            int recorded0 = KnowledgePatches.Recorded, held0 = KnowledgePatches.HeldBack;

            // 1. A war far away.
            IFaction mine = Hero.MainHero.MapFaction;
            var far = Kingdom.All.Where(x => !x.IsEliminated && x != mine && x.FactionMidSettlement != null)
                .OrderByDescending(x => (x.FactionMidSettlement.Position.ToVec2() - me).Length).ToList();
            Kingdom a = far.FirstOrDefault(), b = far.Skip(1).FirstOrDefault(x => a != null && !x.IsAtWarWith(a));
            if (a != null && b != null)
            {
                DeclareWarAction.ApplyByDefault(a, b);
                yield return 1f;
                Fact war = k.Facts.LastOrDefault(f => f.Kind == FactKind.War && f.Factions.Contains(a.StringId) && f.Factions.Contains(b.StringId));
                Check(KnowledgePatches.Recorded > recorded0 && war != null && !war.PlayerKnows && KnowledgePatches.HeldBack > held0,
                      $"{a.Name} declares war on {b.Name}: recorded as a fact ({war?.Text}), held in {war?.Settlements.Count} places and {war?.Parties.Count} parties, " +
                      $"the chat line held back {KnowledgePatches.HeldBack - held0}, the player knows {war?.PlayerKnows}");
            }
            else Record("  no two far kingdoms at peace to test a war with");

            // 2. Witnessed.
            Settlement town = NearestTown(me);
            Fact here = k.Add(new Fact { Kind = FactKind.Battle, Importance = Importance.Regional, Text = "a skirmish was fought on the road", X = me.x, Y = me.y, Settlement = town.StringId });
            Check(here.PlayerKnows && here.PlayerSource == "you saw it" && PlayerNews.ShowsAtOnce(here), $"next to the player: witnessed ({here.PlayerSource})");

            // 3. A town's talk, told on entering.
            Vec2 tp = town.Position.ToVec2();
            Fact talk = k.AddPrivate(new Fact { Kind = FactKind.Other, Importance = Importance.Regional, Text = "the miller's daughter married a soldier", X = tp.x, Y = tp.y, Settlement = town.StringId });
            talk.Settlements[town.StringId] = CampaignTime.Now.ToHours;
            int told = PlayerNews.TellFrom(town, 3);
            Check(told >= 1 && talk.PlayerKnows && talk.PlayerSource.StartsWith("In "), $"{town.Name}'s talk told: {told} pieces; \"{PlayerNews.LastDelivered}\"");

            // 4. Carried by a caravan.
            MobileParty caravan = MobileParty.All.FirstOrDefault(p => p.IsActive && p.IsCaravan);
            Settlement other = Settlement.All.Where(s => s.IsTown && s != town).OrderBy(s => (s.Position.ToVec2() - tp).LengthSquared).First();
            if (caravan != null)
            {
                Fact carried = k.AddPrivate(new Fact { Kind = FactKind.Price, Importance = Importance.Regional, Text = "salt is dear in the north", X = tp.x, Y = tp.y });
                carried.Parties[caravan.StringId] = CampaignTime.Now.ToHours;
                k.Exchange(caravan, other);
                Check(carried.Settlements.ContainsKey(other.StringId), $"{caravan.Name} carried news into {other.Name}");
            }

            // 5. A day's diffusion: three days old in one town reaches its neighbours.
            Fact old = k.AddPrivate(new Fact { Kind = FactKind.Siege, Importance = Importance.Regional, Text = "a siege far away", X = tp.x, Y = tp.y, Settlement = town.StringId, When = CampaignTime.Now.ToHours - 72 });
            old.Settlements[town.StringId] = old.When;
            typeof(KnowledgeBehavior).GetMethod("Diffuse", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(k, null);
            Check(old.Settlements.Count > 1, $"diffusion: held in {old.Settlements.Count} places after a day's tick ({string.Join(", ", old.Settlements.Keys.Take(6))})");

            // 6. "Last seen", honestly.
            Hero lord = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h.Clan != Clan.PlayerClan && h.PartyBelongedTo != null && KnowledgeBehavior.LatestSighting(k.PlayerJournal, h.StringId) == null);
            if (lord != null)
            {
                string before = HeroHelper.GetLastSeenText(lord).ToString();
                Fact seen = k.AddPrivate(new Fact { Kind = FactKind.Sighting, Hero = lord.StringId, Settlement = other.StringId, X = other.Position.ToVec2().x, Y = other.Position.ToVec2().y,
                    Text = $"{lord.Name} was at {other.Name}", When = CampaignTime.Now.ToHours - 30 });
                k.PlayerLearn(seen, "a test said");
                string after = HeroHelper.GetLastSeenText(lord).ToString();
                Check(before.Contains("no word") && after.Contains(other.Name.ToString()), $"last seen of {lord.Name}: \"{before}\" -> \"{after}\"");
            }
            try { File.WriteAllText(Path.Combine(ModulePaths.Own, "knowledge_dump.txt"), k.Dump()); } catch (IOException) { }
            Record($"  {k.Facts.Count} facts, player knows {k.PlayerJournal.Count()}; news delivered {PlayerNews.Delivered}, notices held {PlayerNews.NoticesHeld}");
            BattleSettings.Override("news_physical", "0");
            Check(WorldRunning(), "world running");
        }

        /// <summary>"play:messengers" (news_physical and messengers on): a herald with the realm's news rides from a
        /// town to the player and delivers it; a letter to a companion's party sets it riding to the player and the
        /// rider comes back with the answer; a courier caught on the road becomes news.</summary>
        private IEnumerable<float> MessengersTest()
        {
            BattleSettings.Override("news_physical", "1");
            BattleSettings.Override("messengers", "1");
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) { Fail("KnowledgeBehavior MISSING"); yield break; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            CampaignTicker.TimeScale = Math.Max(CampaignTicker.TimeScale, 8f);   // couriers ride campaign hours; the test runs them faster
            float intercept0 = Couriers.InterceptChance;
            Couriers.InterceptChance = 0f;   // delivery first (the interception is tested at 3. below)
            // 1. The realm's news.
            Settlement from = Settlement.All.Where(s => s.IsTown && (s.Position.ToVec2() - me).Length > 30f).OrderBy(s => (s.Position.ToVec2() - me).LengthSquared).First();
            int sent0 = Couriers.Sent, arrived0 = Couriers.Arrivals;
            Fact news = k.Add(new Fact { Kind = FactKind.Siege, Importance = Importance.Regional, PlayerRealm = true, AboutPlayer = true, Text = $"{from.Name} is under siege",
                X = from.Position.ToVec2().x, Y = from.Position.ToVec2().y, Settlement = from.StringId });
            Check(Couriers.Sent == sent0 + 1, $"a herald sent from {from.Name}, {(from.Position.ToVec2() - me).Length * LivingWorld.Scale / 1000f:F1} km away");
            string heraldId = k.Errands.LastOrDefault()?.Party;
            for (int i = 0; i < 240 && !news.PlayerKnows; i++)
            {
                if (i % 10 == 0)
                {
                    MobileParty h = MobileParty.All.FirstOrDefault(p => p.StringId == heraldId);
                    Vec2 pm = MobileParty.MainParty.Position.ToVec2();
                    Log.Info(h == null ? $"messengers test: herald {heraldId} gone" :
                        $"messengers test: herald at {h.Position.ToVec2()} ({(h.Position.ToVec2() - pm).Length:F1} from the player at {pm}), active {h.IsActive}, behaviour {h.DefaultBehavior}/{h.ShortTermBehavior}, " +
                        $"target {h.TargetPosition.ToVec2()}, speed {h.Speed:F1}, map event {h.MapEvent != null}, settlement {h.CurrentSettlement?.Name}, ignored {h.ShouldBeIgnored}, at sea {h.IsCurrentlyAtSea}");
                }
                yield return 0.5f;
            }
            Check(news.PlayerKnows && news.PlayerSource.StartsWith("A rider"), $"the herald arrived: {news.PlayerSource}: {news.Text} ({Couriers.Arrivals - arrived0} arrivals)");

            // 2. A letter to a companion's party.
            Hero wanderer = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.CompanionOf == null && h.CurrentSettlement != null && !h.IsPrisoner);
            if (wanderer != null)
            {
                AddCompanionAction.Apply(Clan.PlayerClan, wanderer);
                MobileParty party = MobilePartyHelper.CreateNewClanMobileParty(wanderer, Clan.PlayerClan);
                yield return 2f;
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 2000, true);
                Couriers.Errand e = Couriers.SendLetter(wanderer, "come", out string why);
                Check(e != null && party != null, $"letter to {wanderer.Name}'s party ({party?.Name}, {(party != null ? (party.Position.ToVec2() - me).Length * 0.05f : -1f):F1} km): {(e != null ? "a rider sent" : why)}");
                for (int i = 0; i < 300 && e != null && !(Couriers.LastReport ?? "").Contains("sends word"); i++) yield return 0.5f;
                Check((Couriers.LastReport ?? "").Contains("sends word") && party != null && party.Ai.DoNotMakeNewDecisions,
                      $"delivered and answered: \"{Couriers.LastReport}\"; the party on its errand {party?.Ai.DoNotMakeNewDecisions}, heading {party?.TargetPosition.ToVec2()} (the player at {MobileParty.MainParty.Position.ToVec2()})");
            }
            else Record("  no free wanderer to make a companion of");

            // 3. Intercepted.
            int lost0 = Couriers.LostCount;
            Fact news2 = k.Add(new Fact { Kind = FactKind.Death, Importance = Importance.Regional, PlayerRealm = true, AboutPlayer = true, Text = "a test death",
                X = from.Position.ToVec2().x, Y = from.Position.ToVec2().y, Settlement = from.StringId });
            yield return 1f;
            MobileParty rider = MobileParty.All.LastOrDefault(p => p.IsActive && p.Name?.ToString() == "Courier");
            MobileParty bandits = MobileParty.All.FirstOrDefault(p => p.IsActive && p.IsBandit);
            if (rider != null && bandits != null)
            {
                DestroyPartyAction.Apply(bandits.Party, rider);
                yield return 1f;
                Check(Couriers.LostCount == lost0 + 1 && k.Facts.Any(f => f.Kind == FactKind.Courier), $"a courier caught by {bandits.Name}: lost {Couriers.LostCount - lost0}, and it is news: {k.Facts.LastOrDefault(f => f.Kind == FactKind.Courier)?.Text}");
            }
            Couriers.InterceptChance = intercept0;
            CampaignTicker.TimeScale = 1f;
            BattleSettings.Override("messengers", "0");
            BattleSettings.Override("news_physical", "0");
            Check(WorldRunning(), "world running");
        }

        /// <summary>"play:dialogue" (dialogue_ask on): answers from speakers in a town (news, a lord's whereabouts, the
        /// way, bandits, prices, men for hire, lore, a paid answer, a hostile liar), sharing a sighting with a lord, a
        /// rumour; then a real conversation with a lord through the "I have some questions..." hub.</summary>
        private IEnumerable<float> DialogueTest()
        {
            BattleSettings.Override("dialogue_ask", "1");
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) { Fail("KnowledgeBehavior MISSING"); yield break; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            Settlement town = NearestTown(me);
            Vec2 tp = town.Position.ToVec2();
            double now = CampaignTime.Now.ToHours;
            var inn = new Speaker { Role = Role.Tavernkeeper, Where = town, Character = town.Culture.BasicTroop, Culture = town.Culture, Seed = 11, Honor = 1 };

            Fact talk = k.AddPrivate(new Fact { Kind = FactKind.Army, Importance = Importance.Regional, Text = "an army was seen crossing the ford", X = tp.x, Y = tp.y, Settlement = town.StringId });
            talk.Settlements[town.StringId] = now;
            string news = AskDialogue.AnswerAs(inn, "news", null);
            Check(news.Contains("ford") && talk.PlayerKnows && talk.PlayerSource.Contains("innkeeper"), $"news: \"{news}\" (journal: {talk.PlayerSource})");

            Hero lord = Hero.AllAliveHeroes.First(h => h.IsLord && h.Clan != Clan.PlayerClan && h.PartyBelongedTo != null);
            Fact seen = k.AddPrivate(new Fact { Kind = FactKind.Sighting, Hero = lord.StringId, Settlement = town.StringId, X = tp.x, Y = tp.y, When = now - 20, Text = $"{lord.Name} was at {town.Name}" });
            seen.Settlements[town.StringId] = now - 20;
            string where = AskDialogue.AnswerAs(inn, "lord", lord);
            Check(where.Contains(lord.Name.ToString()) && where.Contains(town.Name.ToString()), $"where is {lord.Name}: \"{where}\"");

            Settlement dest = Settlement.All.Where(s => s.IsTown && s != town).OrderBy(s => (s.Position.ToVec2() - tp).LengthSquared).First();
            string way = AskDialogue.AnswerAs(inn, "way", dest);
            string truth = new[] { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" }[AskDialogue.Octant(dest.Position.ToVec2() - tp)];
            Check(way.Contains(dest.Name.ToString()) && way.Contains(" of here"), $"the way to {dest.Name} (truly {truth}): \"{way}\"");

            foreach (string topic in new[] { "bandits", "prices", "recruits", "lore" })
            {
                string ans = AskDialogue.AnswerAs(inn, topic, null);
                Check(!string.IsNullOrEmpty(ans) && ans != "..." && ans != "I couldn't say.", $"{topic}: \"{ans}\"");
            }
            var villager = new Speaker { Role = Role.Villager, Where = town, Character = town.Culture.BasicTroop, Culture = town.Culture, Seed = 3, Honor = 1 };
            Settlement farTown = Settlement.All.Where(s => s.IsTown).OrderByDescending(s => (s.Position.ToVec2() - tp).LengthSquared).First();
            string vague = AskDialogue.AnswerAs(villager, "way", farTown);
            string paid = AskDialogue.AnswerAs(villager, "way", farTown, true);
            Check(paid.Contains(" of here"), $"far away ({farTown.Name}): \"{vague}\"; paid: \"{paid}\"");
            int lies = 0;
            for (int i = 0; i < 8; i++)
            {
                var liar = new Speaker { Role = Role.Townsfolk, Where = town, Character = town.Culture.BasicTroop, Culture = town.Culture, Seed = 100 + i * 37, Honor = -2, Relation = -30, Hostile = true };
                string ans = AskDialogue.AnswerAs(liar, "way", dest);
                if (!ans.Contains(truth + " of here")) lies++;
            }
            Check(lies > 0, $"hostile and dishonest speakers mislead: {lies} of 8 gave a wrong direction to {dest.Name}");

            // Share a fresh sighting of an enemy army with a lord.
            Hero friend = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h.MapFaction != null && h.Clan != Clan.PlayerClan && !h.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) && h.PartyBelongedTo != null &&
                                                                  Kingdom.All.Any(x => x.IsAtWarWith(h.MapFaction)));
            if (friend != null)
            {
                Kingdom enemy = Kingdom.All.First(x => x.IsAtWarWith(friend.MapFaction));
                Fact army = k.AddPrivate(new Fact { Kind = FactKind.Army, Importance = Importance.Regional, Text = $"an army of {enemy.Name} marches on {town.Name}", X = tp.x, Y = tp.y, Settlement = town.StringId, When = now - 5 });
                army.Factions.Add(enemy.StringId);
                k.PlayerLearn(army, "you saw it");
                int rel0 = (int)friend.GetRelationWithPlayer();
                var lordSpeaker = new Speaker { Role = Role.Lord, Hero = friend, Character = friend.CharacterObject, Where = friend.CurrentSettlement, Party = friend.PartyBelongedTo, Culture = friend.Culture, Seed = 5 };
                string thanks = AskDialogue.AnswerAs(lordSpeaker, "share", army);
                Check((int)friend.GetRelationWithPlayer() > rel0, $"shared with {friend.Name}: \"{thanks}\" (relation {rel0} -> {(int)friend.GetRelationWithPlayer()})");
            }
            string rumour = AskDialogue.AnswerAs(inn, "rumour", "self");
            Record($"  rumour (praise): \"{rumour}\"");

            // A real conversation with a lord: our hub among the native options.
            MobileParty lp = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea
                                                                   && p.MapFaction != null && !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && p.LeaderHero.Clan != Clan.PlayerClan)
                .OrderBy(p => (p.Position.ToVec2() - me).LengthSquared).FirstOrDefault();
            if (lp != null)
            {
                lp.Position = new CampaignVec2(me + new Vec2(0.05f, 0.05f), true);
                lp.Ai.SetDoNotMakeNewDecisions(true);
                lp.SetMoveModeHold();
                yield return 2f;
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, lp.Party);
                yield return 2f;
                ConversationManager cm = Campaign.Current.ConversationManager;
                var seenOptions = new List<string>();
                bool hub = false, asked = false;
                for (int step = 0; step < 30 && cm.IsConversationInProgress; step++)
                {
                    List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                    if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                    seenOptions.AddRange(options.Select(o => o.Id));
                    int pick = -1;
                    if (!hub) pick = options.FindIndex(o => o.Id != null && o.Id.StartsWith("cwe_ask_hub"));
                    else if (!asked) pick = options.FindIndex(o => o.Id == "cwe_ask_news");
                    else pick = options.FindIndex(o => o.Id == "cwe_ask_done");
                    if (pick < 0 && !hub)
                    {
                        // Before the main options (a first meeting's introduction, a greeting): answer with the first
                        // option that isn't a threat and go on.
                        Record($"  [dialogue] options: {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))}");
                        int on = options.FindIndex(o => o.IsClickable && (o.Id == null || !o.Id.Contains("hostile")));
                        if (on < 0) break;
                        cm.DoOption(on);
                        yield return 0.7f;
                        continue;
                    }
                    if (pick < 0) break;
                    if (!hub) hub = true; else if (!asked) asked = true;
                    Record($"  [dialogue] {options[pick].Id}: {options[pick].Text}");
                    cm.DoOption(pick);
                    yield return 0.7f;
                    if (asked) Record($"  [dialogue] {lp.LeaderHero.Name}: {cm.CurrentSentenceText}");
                    if (asked && options[pick].Id == "cwe_ask_done") break;
                }
                Check(hub && asked && seenOptions.Contains("cwe_ask_news") && seenOptions.Contains("cwe_ask_way"), $"conversation with {lp.LeaderHero.Name}: our hub {hub}, topics {string.Join(", ", seenOptions.Where(o => o != null && o.StartsWith("cwe_")).Distinct())}");
                foreach (float w in DriveConversation("dialogue")) yield return w;
                yield return 2f;
                lp.Ai.SetDoNotMakeNewDecisions(false);
            }
            BattleSettings.Override("dialogue_ask", "0");
            Check(WorldRunning(), "world running");
        }
    }
}
