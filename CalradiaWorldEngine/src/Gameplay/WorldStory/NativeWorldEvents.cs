using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// Vanilla's campaign events as <see cref="WorldEvent"/>s (v1.5.5). Every listener only captures and queues: nothing here changes the
    /// world, and each is guarded, because a throwing listener in a daily tick silently stops the daily ticks. Mercenary comings and goings,
    /// clans removed with a dead realm and other churn are left out; they would bury the story.
    /// </summary>
    internal sealed class NativeWorldEvents : IWorldEventSource
    {
        private Action<WorldEvent> _emit;
        /// <summary>Above this a town is fed again: no flicker around zero stocks.</summary>
        private const float FedAgain = 15f;

        public string Name => "native";
        public bool Available => true;

        public void Start(CampaignBehaviorBase o, Action<WorldEvent> emit)
        {
            _emit = emit;
            CampaignEvents.BeforeHeroKilledEvent.AddNonSerializedListener(o, OnBeforeKilled);
            CampaignEvents.KingdomDecisionAdded.AddNonSerializedListener(o, OnDecisionAdded);
            CampaignEvents.KingdomDecisionConcluded.AddNonSerializedListener(o, OnDecisionConcluded);
            CampaignEvents.RulingClanChanged.AddNonSerializedListener(o, OnRulingClan);
            CampaignEvents.RebellionFinished.AddNonSerializedListener(o, OnRebellion);
            CampaignEvents.RebelliousClanDisbandedAtSettlement.AddNonSerializedListener(o, OnRebelsSettled);
            CampaignEvents.KingdomCreatedEvent.AddNonSerializedListener(o, OnKingdomCreated);
            CampaignEvents.KingdomDestroyedEvent.AddNonSerializedListener(o, OnKingdomDestroyed);
            CampaignEvents.OnClanChangedKingdomEvent.AddNonSerializedListener(o, OnClanChanged);
            CampaignEvents.OnClanDestroyedEvent.AddNonSerializedListener(o, OnClanDestroyed);
            CampaignEvents.WarDeclared.AddNonSerializedListener(o, OnWar);
            CampaignEvents.MakePeace.AddNonSerializedListener(o, OnPeace);
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(o, OnSiege);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(o, OnOwner);
            CampaignEvents.OnSiegeAftermathAppliedEvent.AddNonSerializedListener(o, OnAftermath);
            CampaignEvents.RaidCompletedEvent.AddNonSerializedListener(o, OnRaid);
            CampaignEvents.TownRebelliosStateChanged.AddNonSerializedListener(o, OnRestive);
            CampaignEvents.ArmyCreated.AddNonSerializedListener(o, OnArmy);
            CampaignEvents.ArmyDispersed.AddNonSerializedListener(o, OnArmyGone);
            CampaignEvents.HeroPrisonerTaken.AddNonSerializedListener(o, OnCaptured);
            CampaignEvents.HeroPrisonerReleased.AddNonSerializedListener(o, OnFreed);
            CampaignEvents.OnGivenBirthEvent.AddNonSerializedListener(o, OnBirth);
            CampaignEvents.HeroComesOfAgeEvent.AddNonSerializedListener(o, OnOfAge);
            CampaignEvents.BeforeHeroesMarried.AddNonSerializedListener(o, OnMarried);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(o, OnBattleEnded);
        }

        /// <summary>R-126 (world_quests): a village's carts or a caravan beaten near the player, by bandits (robbed) or a lord at war. Real battles
        /// only, as LandRobberies keeps them (land_meetings); the player's own fights are not news. Every field battle on the map ends here, so
        /// the cheap checks come first.</summary>
        private void OnBattleEnded(MapEvent e) => Guard("a battle on the road", () =>
        {
            if (!BattleSettings.WorldQuests || e == null || !e.HasWinner || !e.IsFieldBattle || e.IsPlayerMapEvent) return;
            MobileParty me = MobileParty.MainParty;
            if (me == null) return;
            Vec2 at = e.Position.ToVec2();
            if ((at - me.Position.ToVec2()).Length > ArisingTemplates.LocalRange) return;
            MobileParty victim = null, winner = null;
            foreach (MapEventParty p in e.GetMapEventSide(e.DefeatedSide)?.Parties ?? Enumerable.Empty<MapEventParty>())
            {
                MobileParty m = p?.Party?.MobileParty;
                if (m != null && (m.IsVillager || m.IsCaravan)) { victim = m; break; }
            }
            if (victim == null) return;
            foreach (MapEventParty p in e.GetMapEventSide(e.WinningSide)?.Parties ?? Enumerable.Empty<MapEventParty>())
            {
                MobileParty m = p?.Party?.MobileParty;
                if (m != null && (m.IsBandit || m.IsLordParty)) { winner = m; break; }
            }
            if (winner == null) return;
            // phase 2 (world_quests_near): a caravan's own merchant, who may give the job in his town
            Hero owner = BattleSettings.WorldQuestsNear && victim.IsCaravan ? victim.CaravanPartyComponent?.Owner : null;
            _emit(new WorldEvent(winner.IsBandit ? WorldEventKind.PartyRobbed : WorldEventKind.PartyBeatenInWar, 0)
                {
                    Party = winner.StringId, Detail = victim.IsCaravan ? "caravan" : "villagers", Number = winner.MemberRoster?.TotalManCount ?? 0,
                    Hero = owner?.StringId, HeroName = owner?.Name?.ToString(),
                }
                .WithOther(winner.LeaderHero).WithKingdom(winner.MapFaction as Kingdom).WithSettlement(victim.HomeSettlement).At(at));
        });

        private void Guard(string what, Action a)
        {
            if (!WorldStoryBehavior.On) return;
            try { a(); }
            catch (Exception e) { Log.Info($"world story: {what}: {e.GetType().Name}: {e.Message}"); }
        }

        private static Kingdom RealmOf(Hero h) => h?.Clan?.Kingdom;

        private static bool RulerOf(Hero h, out Kingdom k)
        {
            k = RealmOf(h);
            return k != null && !k.IsEliminated && k.Leader == h;
        }

        /// <summary>The families that matter to a realm's story: not minor bands, bandits or mercenaries.</summary>
        private static bool Noble(Clan c) => c != null && !c.IsMinorFaction && !c.IsBanditFaction && !c.IsClanTypeMercenary;

        private void OnBeforeKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool show) => Guard("a death", () =>
        {
            if (victim == null || !victim.IsLord || victim == Hero.MainHero) return;
            bool ruler = RulerOf(victim, out Kingdom k);
            bool head = victim.Clan?.Leader == victim;
            if (detail == KillCharacterAction.KillCharacterActionDetail.Lost && !ruler) return;   // (a removal with a dead clan, not a death)
            if (!ruler && !(head && Noble(victim.Clan))) return;
            _emit(new WorldEvent(ruler ? WorldEventKind.RulerDied : WorldEventKind.LordDied, ruler ? 2 : 1) { Detail = detail.ToString() }
                .WithHero(victim).WithOther(killer).WithClan(victim.Clan).WithKingdom(RealmOf(victim)));
        });

        private void OnDecisionAdded(KingdomDecision d, bool playerInvolved) => Guard("a decision", () =>
        {
            if (!(d is KingSelectionKingdomDecision) || d.Kingdom == null) return;
            _emit(new WorldEvent(WorldEventKind.SuccessionOpened, 2).WithKingdom(d.Kingdom).WithClan(d.ProposerClan).At(RealmCentre(d.Kingdom)));
        });

        private void OnDecisionConcluded(KingdomDecision d, DecisionOutcome outcome, bool playerInvolved) => Guard("a decision", () =>
        {
            if (d?.Kingdom == null || outcome == null) return;
            if (outcome is KingSelectionKingdomDecision.KingSelectionDecisionOutcome king && king.King != null)
                _emit(new WorldEvent(WorldEventKind.SuccessionDecided, 2).WithHero(king.King).WithClan(king.King.Clan).WithKingdom(d.Kingdom));
            else if (d is ExpelClanFromKingdomDecision)
                _emit(new WorldEvent(WorldEventKind.ClanExpelled, 2) { Detail = d.GetChosenOutcomeText(outcome, KingdomDecision.SupportStatus.Equal, true)?.ToString() }.WithKingdom(d.Kingdom).At(RealmCentre(d.Kingdom)));
        });

        private void OnRulingClan(Kingdom k, Clan clan) => Guard("a new ruling clan", () =>
        {
            if (k == null || clan == null || k.RulingClan == null) return;
            if (clan.Kingdom != k) return;   // (a realm being founded: KingdomManager.CreateKingdom names its ruler before the clan joins)
            if (k.UnresolvedDecisions.Any(x => x is KingSelectionKingdomDecision)) return;   // (the interim holder while the council sits, KillCharacterAction:84)
            _emit(new WorldEvent(WorldEventKind.RulingHouseChanged, 2).WithHero(clan.Leader).WithClan(clan).WithKingdom(k));
        });

        private void OnRebellion(Settlement s, Clan oldOwner) => Guard("a rebellion", () =>
        {
            if (s == null) return;
            _emit(new WorldEvent(WorldEventKind.RebellionRose, 2).WithClan(s.OwnerClan).WithHero(s.OwnerClan?.Leader).WithKingdom(oldOwner?.Kingdom).WithSettlement(s));
        });

        private void OnRebelsSettled(Settlement s, Clan clan) => Guard("rebels settling", () =>
        {
            if (s == null || clan == null) return;
            _emit(new WorldEvent(WorldEventKind.RebelsSettled, 1).WithHero(clan.Leader).WithClan(clan).WithSettlement(s));
        });

        private void OnKingdomCreated(Kingdom k) => Guard("a new realm", () =>
        {
            if (k == null) return;
            WorldStoryBehavior.Instance?.Data.RealmsSeen.Add(k.StringId);
            _emit(new WorldEvent(WorldEventKind.KingdomRose, 2).WithKingdom(k).WithHero(k.Leader).WithClan(k.RulingClan).At(RealmCentre(k)));
        });

        private void OnKingdomDestroyed(Kingdom k) => Guard("a fallen realm", () =>
        {
            if (k == null) return;
            _emit(new WorldEvent(WorldEventKind.KingdomFell, 2).WithKingdom(k));
        });

        private void OnClanChanged(Clan clan, Kingdom from, Kingdom to, ChangeKingdomAction.ChangeKingdomActionDetail detail, bool show) => Guard("a clan changing realm", () =>
        {
            if (!Noble(clan) || clan == Clan.PlayerClan) return;
            WorldEventKind kind;
            switch (detail)
            {
                case ChangeKingdomAction.ChangeKingdomActionDetail.JoinKingdomByDefection: kind = WorldEventKind.ClanDefected; break;
                case ChangeKingdomAction.ChangeKingdomActionDetail.JoinKingdom: kind = WorldEventKind.ClanJoined; break;
                case ChangeKingdomAction.ChangeKingdomActionDetail.LeaveKingdom:
                case ChangeKingdomAction.ChangeKingdomActionDetail.LeaveWithRebellion: kind = WorldEventKind.ClanLeft; break;
                default: return;
            }
            _emit(new WorldEvent(kind, 1) { Detail = detail.ToString() }.WithHero(clan.Leader).WithClan(clan).WithKingdom(to ?? from).WithKingdom2(to != null ? from : null));
        });

        private void OnClanDestroyed(Clan clan) => Guard("a clan's end", () =>
        {
            if (!Noble(clan) || clan == Clan.PlayerClan) return;
            _emit(new WorldEvent(WorldEventKind.ClanFell, 1) { Detail = clan.IsRebelClan ? "rebel" : "" }.WithClan(clan).WithKingdom(clan.Kingdom).WithSettlement(clan.HomeSettlement));
        });

        private void OnWar(IFaction a, IFaction b, DeclareWarAction.DeclareWarDetail detail) => Guard("a war", () =>
        {
            if (!(a is Kingdom ka) || !(b is Kingdom kb)) return;   // (a rebel clan's war is told by its rising)
            _emit(new WorldEvent(WorldEventKind.WarBegan, 2) { Detail = detail.ToString() }.WithKingdom(ka).WithKingdom2(kb).At(RealmCentre(kb)));
        });

        private void OnPeace(IFaction a, IFaction b, MakePeaceAction.MakePeaceDetail detail) => Guard("a peace", () =>
        {
            if (!(a is Kingdom ka) || !(b is Kingdom kb)) return;
            _emit(new WorldEvent(WorldEventKind.PeaceMade, 2).WithKingdom(ka).WithKingdom2(kb).At(RealmCentre(kb)));
        });

        private void OnSiege(SiegeEvent siege) => Guard("a siege", () =>
        {
            Settlement s = siege?.BesiegedSettlement;
            if (s == null || !s.IsTown) return;
            MobileParty by = siege.BesiegerCamp?.LeaderParty;
            _emit(new WorldEvent(WorldEventKind.TownBesieged, 1).WithOther(by?.LeaderHero).WithKingdom2(by?.MapFaction as Kingdom).WithKingdom(s.MapFaction as Kingdom).WithSettlement(s));
        });

        private void OnOwner(Settlement s, bool open, Hero to, Hero from, Hero capturer, ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail) => Guard("a change of lord", () =>
        {
            if (detail != ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail.BySiege || s == null || !s.IsFortification) return;
            _emit(new WorldEvent(WorldEventKind.TownTaken, s.IsTown ? 2 : 1) { Detail = s.IsTown ? "town" : "castle" }
                .WithOther(capturer ?? to).WithKingdom(to?.Clan?.Kingdom).WithKingdom2(from?.Clan?.Kingdom).WithClan(from?.Clan).WithSettlement(s));
        });

        private void OnAftermath(MobileParty by, Settlement s, SiegeAftermathAction.SiegeAftermath what, Clan was, Dictionary<MobileParty, float> shares) => Guard("a sack", () =>
        {
            if (s == null || what == SiegeAftermathAction.SiegeAftermath.ShowMercy) return;
            _emit(new WorldEvent(WorldEventKind.TownSacked, 2) { Detail = what.ToString() }.WithOther(by?.LeaderHero).WithKingdom(by?.MapFaction as Kingdom).WithClan(was).WithSettlement(s));
        });

        private void OnRaid(BattleSideEnum winner, RaidEventComponent raid) => Guard("a raid", () =>
        {
            Settlement s = raid?.MapEventSettlement;
            if (winner != BattleSideEnum.Attacker || s == null) return;
            MobileParty by = raid.AttackerSide?.LeaderParty?.MobileParty;
            _emit(new WorldEvent(WorldEventKind.VillageRaided, 0) { Party = by?.StringId }.WithOther(by?.LeaderHero).WithKingdom(by?.MapFaction as Kingdom).WithSettlement(s));
        });

        private void OnRestive(Town town, bool restive) => Guard("a restive town", () =>
        {
            if (town?.Settlement == null) return;
            _emit(new WorldEvent(restive ? WorldEventKind.TownRestive : WorldEventKind.TownQuiet, restive ? 1 : 0).WithKingdom(town.Settlement.MapFaction as Kingdom).WithSettlement(town.Settlement));
        });

        private void OnArmy(Army army) => Guard("an army", () =>
        {
            MobileParty p = army?.LeaderParty;
            if (p == null || army.Kingdom == null || p == MobileParty.MainParty) return;
            _emit(new WorldEvent(WorldEventKind.ArmyMustered, 0) { Party = p.StringId, Number = army.TotalManCount }.WithHero(army.ArmyOwner).WithKingdom(army.Kingdom).At(p.Position.ToVec2()));
        });

        private void OnArmyGone(Army army, Army.ArmyDispersionReason why, bool show) => Guard("an army's end", () =>
        {
            MobileParty p = army?.LeaderParty;
            if (p == null || army.Kingdom == null || p == MobileParty.MainParty) return;
            _emit(new WorldEvent(WorldEventKind.ArmyDispersed, 0) { Party = p.StringId, Detail = why.ToString() }.WithHero(army.ArmyOwner).WithKingdom(army.Kingdom).At(p.Position.ToVec2()));
        });

        private void OnCaptured(PartyBase by, Hero prisoner) => Guard("a capture", () =>
        {
            if (!RulerOf(prisoner, out Kingdom k)) return;
            _emit(new WorldEvent(WorldEventKind.RulerCaptured, 2).WithHero(prisoner).WithOther(by?.LeaderHero).WithKingdom(k).WithKingdom2(by?.MapFaction as Kingdom));
        });

        private void OnFreed(Hero prisoner, PartyBase by, IFaction faction, EndCaptivityDetail detail, bool show) => Guard("a release", () =>
        {
            if (!RulerOf(prisoner, out Kingdom k)) return;
            _emit(new WorldEvent(WorldEventKind.RulerFreed, 1).WithHero(prisoner).WithKingdom(k));
        });

        private void OnBirth(Hero mother, List<Hero> children, int stillborn) => Guard("a birth", () =>
        {
            Hero child = children?.FirstOrDefault();
            if (child == null || mother?.Clan?.Kingdom == null || mother.Clan != mother.Clan.Kingdom.RulingClan || mother.Clan == Clan.PlayerClan) return;
            _emit(new WorldEvent(WorldEventKind.HeirBorn, 1).WithHero(child).WithOther(mother).WithClan(mother.Clan).WithKingdom(mother.Clan.Kingdom));
        });

        private void OnOfAge(Hero h) => Guard("coming of age", () =>
        {
            if (h?.Clan?.Kingdom == null || h.Clan != h.Clan.Kingdom.RulingClan || h.Clan == Clan.PlayerClan) return;
            _emit(new WorldEvent(WorldEventKind.HeirOfAge, 1).WithHero(h).WithClan(h.Clan).WithKingdom(h.Clan.Kingdom));
        });

        private void OnMarried(Hero a, Hero b, bool show) => Guard("a marriage", () =>
        {
            if (a == null || b == null || a == Hero.MainHero || b == Hero.MainHero) return;
            bool royal = a.Clan?.Kingdom != null && a.Clan == a.Clan.Kingdom.RulingClan || b.Clan?.Kingdom != null && b.Clan == b.Clan.Kingdom.RulingClan;
            if (!royal) return;
            _emit(new WorldEvent(WorldEventKind.RoyalMarriage, 1).WithHero(a).WithOther(b).WithKingdom(a.Clan?.Kingdom).WithKingdom2(b.Clan?.Kingdom));
        });

        /// <summary>Hunger has no event: a town whose stocks ran out, and one fed again.</summary>
        public void DailyPoll()
        {
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            if (story == null) return;
            // KingdomCreatedEvent fires only through KingdomManager.CreateKingdom; Kingdom.CreateKingdom alone makes a realm in silence (MOD_INTEGRATION.md). Any realm not yet seen is told here, once.
            bool first = story.Data.RealmsSeen.Count == 0;
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated || !story.Data.RealmsSeen.Add(k.StringId) || first) continue;
                _emit(new WorldEvent(WorldEventKind.KingdomRose, 2).WithKingdom(k).WithHero(k.Leader).WithClan(k.RulingClan).At(RealmCentre(k)));
            }
            HashSet<string> starving = story.Data.Starving;
            foreach (Town t in Town.AllTowns)
            {
                Settlement s = t.Settlement;
                if (s == null) continue;
                if (t.FoodStocks <= 0f && starving.Add(s.StringId))
                    _emit(new WorldEvent(WorldEventKind.TownStarving, 1) { Detail = s.IsUnderSiege ? "siege" : "" }.WithKingdom(s.MapFaction as Kingdom).WithSettlement(s));
                else if (t.FoodStocks >= FedAgain && starving.Remove(s.StringId))
                    _emit(new WorldEvent(WorldEventKind.TownEased, 0).WithKingdom(s.MapFaction as Kingdom).WithSettlement(s));
            }
        }

        internal static Vec2 RealmCentre(Kingdom k) => k?.FactionMidSettlement != null ? k.FactionMidSettlement.Position.ToVec2() : Vec2.Invalid;
    }

    /// <summary>Politics from vanilla alone: a council choosing a ruler, and native rebels holding a town. Vanilla has nothing else that contests a
    /// throne (WORLD_STORY.md section 1).</summary>
    internal sealed class NativePolitics : IWorldPolitics
    {
        public string Name => "native";

        public List<Contest> Contests()
        {
            var list = new List<Contest>();
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated || !k.UnresolvedDecisions.Any(d => d is KingSelectionKingdomDecision)) continue;
                Clan best = k.Clans.Where(c => !c.IsEliminated && !c.IsUnderMercenaryService && c.Leader != null && c != k.RulingClan).OrderByDescending(c => c.CurrentTotalStrength).FirstOrDefault();
                list.Add(new Contest { Id = "vote:" + k.StringId, Kind = "vote", Realm = k.StringId, RealmName = k.Name?.ToString(), Challenger = best?.Leader?.StringId, ChallengerName = best?.Leader?.Name?.ToString(), Why = "the council sits" });
            }
            foreach (Clan c in Clan.All)
            {
                if (!c.IsRebelClan || c.IsEliminated || c.Leader == null || c.Settlements.Count == 0) continue;
                Kingdom against = c.FactionsAtWarWith.OfType<Kingdom>().FirstOrDefault(x => !x.IsEliminated && x.Culture == c.Culture) ?? c.FactionsAtWarWith.OfType<Kingdom>().FirstOrDefault(x => !x.IsEliminated);
                list.Add(new Contest { Id = "rebels:" + c.StringId, Kind = "rebels", Realm = against?.StringId, RealmName = against?.Name?.ToString(), Challenger = c.Leader.StringId, ChallengerName = c.Leader.Name?.ToString(), Why = "rebels hold " + c.Settlements[0].Name });
            }
            return list;
        }

        public void Nudge(Contest contest, Hero lord, int amount)
        {
            Hero challenger = contest?.Challenger != null ? Hero.Find(contest.Challenger) : null;
            if (challenger == null || lord == null || challenger == lord || !challenger.IsAlive || !lord.IsAlive) return;
            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(challenger, lord, amount, false);
        }
    }
}
