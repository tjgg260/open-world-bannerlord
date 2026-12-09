using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Quests;
using CalradiaWorldEngine.Gameplay.Settlements;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.CraftingSystem;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// The vanilla issue types, one complete of each, commonest first within each word (VANILLA_PARITY_AUDIT "Proof tests" has the
    /// table). A hook sets up what a player would already have done elsewhere (goods bought, a party found, a camp reached), but the
    /// quest's end is its own: its talk, its map event, its menu. The issue is forced where it can be: its behaviour's own check on
    /// a hero (IssueManager.CheckForIssues), so an issue whose conditions no hero meets fails with that said. Accepted through the
    /// talk (hero_give_issue ... issue_offer_player_accept_quest), by hook only when that talk doesn't take, and the line says which.
    /// One line per type: "ISSUE &lt;class&gt; [&lt;kind&gt;] accept talk|hook: &lt;what&gt;". Written blind against the v1.5.5 decompile;
    /// every option list is recorded, so a wrong turn shows what was offered.
    /// </summary>
    public partial class AutoTestPlay
    {
        private sealed class IssueCase
        {
            public string Word, Class, Kind;
            /// <summary>Set: no hook can honestly complete it, and why (the row in the audit's table). Not driven; not a failure.</summary>
            public string NoHook;
            public bool SameKingdom;
            /// <summary>Set: the driver takes its own issue and gives its own verdict (Drive gets nulls).</summary>
            public bool Alone;
            public Action Before;
            public Func<Hero, bool> Owner;
            public Func<IssueBase, QuestBase, IEnumerable<float>> Drive;
        }

        private readonly Dictionary<QuestBase, QuestBase.QuestCompleteDetails> _questEnds = new Dictionary<QuestBase, QuestBase.QuestCompleteDetails>();
        private readonly Dictionary<IssueBase, IssueBase.IssueUpdateDetails> _issueEnds = new Dictionary<IssueBase, IssueBase.IssueUpdateDetails>();
        private Action _proofScreen;
        private readonly List<string> _npcSaid = new List<string>();
        private bool _issueListen, _aloneOk;

        private void ListenForEnds()
        {
            if (_issueListen) return;
            _issueListen = true;
            CampaignEvents.OnQuestCompletedEvent.AddNonSerializedListener(this, (q, d) => _questEnds[q] = d);
            CampaignEvents.OnIssueUpdatedEvent.AddNonSerializedListener(this, (i, d, h) => { if (d != IssueBase.IssueUpdateDetails.None) _issueEnds[i] = d; });
        }

        // ---------------------------------------------------------------- the table

        private List<IssueCase> IssueCases()
        {
            ItemObject Item(string id) => MBObjectManager.Instance.GetObject<ItemObject>(id);
            CharacterObject looter = MBObjectManager.Instance.GetObject<CharacterObject>("looter");
            IssueCase C(string word, string cls, string kind, Func<IssueBase, QuestBase, IEnumerable<float>> drive) => new IssueCase { Word = word, Class = cls, Kind = kind, Drive = drive };
            IssueCase None(string word, string cls, string kind, string why) => new IssueCase { Word = word, Class = cls, Kind = kind, NoHook = why };
            return new List<IssueCase>
            {
                // ---- goods and men handed to the giver, commonest first
                C("issuesgoods", "VillageNeedsToolsIssue", "deliver", (i, q) => DeliverToGiver(q, QF<ItemObject>(q, "_requestedTradeGood"), QF<int>(q, "_numberOfRequestedGood"), "brought your tools")),
                C("issuesgoods", "HeadmanVillageNeedsDraughtAnimalsIssue", "deliver", (i, q) => DeliverToGiver(q, QF<ItemObject>(q, "_requestedAnimal"), QF<int>(q, "_requestedAnimalAmount"), "Here are your animals", "you can pay what you can afford")),
                C("issuesgoods", "GangLeaderNeedsRecruitsIssue", "men, party screen", (i, q) => DeliverMen(q, looter, QF<int>(q, "_requestedRecruitCount"), false, "brought you a few men", "Sure.")),
                C("issuesgoods", "LandLordNeedsManualLaborersIssue", "prisoners, party screen", (i, q) => DeliverMen(q, looter, QF<int>(q, "_requestedPrisonerCount"), true, "brought you a few men", "Sure.", "Here is all I've got")),
                C("issuesgoods", "LordNeedsHorsesIssue", "deliver", (i, q) => DeliverToGiver(q, QF<ItemObject>(q, "_mountObjectToBeDelivered"), QF<int>(q, "_numMountsToBeDelivered"), "*go")),
                C("issuesgoods", "GangLeaderNeedsSpecialWeaponsIssue", "crafting order", DriveSpecialWeapons),
                C("issuesgoods", "LandLordTheArtOfTheTradeIssue", "sell, report", DriveArtOfTrade),
                C("issuesgoods", "HeadmanNeedsGrainIssue", "deliver", (i, q) => DeliverToGiver(q, DefaultItems.Grain, QF<int>(q, "_neededGrainAmount"), "Here is your grain")),
                C("issuesgoods", "ArtisanOverpricedGoodsIssue", "deliver", (i, q) => DeliverToGiver(q, QF<ItemObject>(q, "_requestedTradeGood"), QF<int>(q, "_requestedTradeGoodAmount"), "*go")),
                C("issuesgoods", "GangLeaderNeedsWeaponsIssue", "deliver", DriveGangWeapons),
                C("issuesgoods", "VillageNeedsCraftingMaterialsIssue", "deliver", (i, q) => DeliverToGiver(q, QF<ItemObject>(q, "_requestedItem"), QF<int>(q, "_requestedItemAmount"), "I have them with me")),

                // ---- carried to someone else, or a talk at the end of a wait
                C("issuestravel", "HeadmanNeedsToDeliverAHerdIssue", "carry to a notable", (i, q) => DeliverToTarget(q, QF<Hero>(q, "_targetHero"))),
                C("issuestravel", "LandlordTrainingForRetainersIssue", "troops levelled (hook), pop-up", DriveTraining),
                C("issuestravel", "ArtisanCantSellProductsAtAFairPriceIssue", "carry to a notable", (i, q) => DeliverToTarget(q, QF<Hero>(q, "_targetHero"))),
                C("issuestravel", "RuralNotableInnAndOutIssue", "pay the game host (talk)", DriveInnAndOut),
                C("issuestravel", "LordsNeedsTutorIssue", "pupil's skills (hook), talk", DriveTutor),

                // ---- a fight: the quest's own party brought to the player, or its camp raided
                C("issuesfight", "MerchantNeedsHelpWithOutlawsIssue", "parties destroyed", DriveOutlaws),
                C("issuesfight", "NearbyBanditBaseIssue", "camp raided", (i, q) => DriveCamp(QF<Settlement>(q, "_targetHideout") ?? QF<Settlement>(i, "_targetHideout"))),
                None("issuesfight", "EscortMerchantCaravanIssue", "follow a caravan", "the caravan must walk from town to town with the player in sight for days; at real pace that is hours, and a hook moving it only proves vanilla's own counter. issuesalt runs its alternative solution"),
                C("issuesfight", "CapturedByBountyHuntersIssue", "camp raided", (i, q) => DriveCamp(QF<Settlement>(q, "_questHideout"))),
                C("issuesfight", "CaravanAmbushIssue", "the ambushers beaten", (i, q) => DriveFight(q, "_banditParty", "HourlyTick")),
                C("issuesfight", "LandlordNeedsAccessToVillageCommonsIssue", "the rival herders beaten", (i, q) => DriveFight(q, "_rivalMobileParty", "SpawnRivalParty")),
                C("issuesfight", "ExtortionByDesertersIssue", "the deserters beaten", (i, q) => DriveFight(q, "_deserterMobileParty", "CreateDeserterParty")),
                C("issuesfight", "MerchantArmyOfPoachersIssue", "the poachers beaten", (i, q) => DriveFight(q, "_poachersParty", null)),
                C("issuesfight", "LandLordCompanyOfTroubleIssue", "the company beaten", (i, q) => DriveFight(q, "_companyOfTroubleParty", null)),
                C("issuesfight", "LesserNobleRevoltIssue", "the noble's band beaten", (i, q) => DriveFight(q, "_lesserNobleParty", "SpawnLesserNobleParty")),
                C("issuesfight", "SmugglersIssue", "the smugglers beaten", (i, q) => DriveFight(q, "_smugglerParty", null)),

                // ---- the realm: a lord's task, the player in his kingdom
                new IssueCase { Word = "issuesrealm", Class = "ArmyNeedsSuppliesIssue", Kind = "deliver to an army", SameKingdom = true, Before = ArmyForSupplies, Drive = DriveArmySupplies },
                new IssueCase { Word = "issuesrealm", Class = "RaidAnEnemyTerritoryIssue", Kind = "raids counted (hook), report", SameKingdom = true, Drive = DriveRaidEnemy },
                new IssueCase { Word = "issuesrealm", Class = "ScoutEnemyGarrisonsIssue", Kind = "one scouted for real, two by hook", SameKingdom = true, Drive = DriveScout },
                new IssueCase { Word = "issuesrealm", Class = "TheConquestOfSettlementIssue", Kind = "siege's end (hook)", SameKingdom = true, Drive = DriveConquest },
                new IssueCase { Word = "issuesrealm", Class = "LordWantsRivalCapturedIssue", Kind = "rival held (hook), report", SameKingdom = true, Drive = DriveRivalCaptured },

                // ---- scenes a hook can't stand in for, or Phase 1's two fixes
                C("issuesscene", "TheSpyPartyIssue", "suspects, talk, duel", DriveSpyParty),
                new IssueCase { Word = "issuesscene", Class = "ArtisanOverpricedGoodsIssue", Kind = "decree (lord solution)", Alone = true, Drive = DriveDecree },
                None("issuesscene", "FamilyFeudIssue", "village scene", "the culprit follows the player to the rival village and a talk with several agents starts a street fight: three stages of agents walking and native multi-character talk that a hook can only fake. play:questscenes proves its parts (follower, StartCustomFight); issuesalt its alternative"),
                None("issuesscene", "NotableWantsDaughterFoundIssue", "search villages", "the daughter and the rogue are spawned from mission-started listeners and found by walking among villagers; a hook would only skip the search. issuesalt runs its alternative"),
                None("issuesscene", "ProdigalSonIssue", "house interior", "the fight is in a town house pocket with its thugs placed at mission start; interiors are out of scope. issuesalt runs its alternative"),
                None("issuesscene", "RivalGangMovingInIssue", "wait, then a town-centre fight", "its fight needs both gangs' parties built by the quest and days of preparation; forcing the clock past them skips what could break. play:questscenes proves OpenCombatMissionWithDialogue; issuesalt its alternative"),
                None("issuesscene", "SnareTheWealthyIssue", "persuasion, then an ambush", "a persuasion's dice decide whether the caravan's merchant comes, then a three-sided ambush. A hook decides both; issuesalt runs its alternative"),
                None("issuesscene", "BettingFraudIssue", "five tournaments", "five real tournaments, thrown on command, each its own arena pocket. Far over a 15-minute batch, no alternative solution; play:tournament proves one tournament"),
                None("issuesscene", "LadysKnightOutIssue", "a tournament round", "completes from TournamentFinished after real rounds in the quest's town; firing the event only runs vanilla's listener. play:tournament proves the tournament; a decree is its other path"),
            };
        }

        private IEnumerable<float> IssuesTest(string word)
        {
            ListenForEnds();
            List<IssueCase> cases = IssueCases().Where(c => c.Word == word).ToList();
            int pass = 0, fail = 0, none = 0;
            foreach (IssueCase c in cases)
            {
                foreach (float w in Settle()) yield return w;
                if (c.NoHook != null)
                {
                    none++;
                    Record($"  ISSUE {c.Class} [{c.Kind}] NOHOOK: {c.NoHook}");
                    continue;
                }
                bool ok = false;
                foreach (float w in Guarded(c.Class, 180f, IssueRun(c, r => ok = r), why => Fail($"  FAIL ISSUE {c.Class} [{c.Kind}]: {why}"))) yield return w;
                if (ok) pass++; else fail++;
                // A quest left running by a failed case: let go, it must not run on into the next (a half-set quest threw every hour once).
                foreach (QuestBase q in Campaign.Current.QuestManager.Quests.Where(x => x.IsOngoing && x.IsSpecialQuest == false && x.QuestGiver != null && !ok && x.IssueQuest()).ToList())
                {
                    try { q.CompleteQuestWithCancel(); } catch (Exception e) { Record($"  (cancelling {q.Title} threw {e.GetType().Name})"); }
                }
                foreach (float w in ProofLeave()) yield return w;
            }
            Record($"  ISSUES {word}: {pass} completed, {fail} failed, {none} no hook, of {cases.Count}");
            GoHome();
        }

        private IEnumerable<float> IssueRun(IssueCase c, Action<bool> result)
        {
            c.Before?.Invoke();
            yield return 0.5f;
            if (c.Alone)
            {
                _aloneOk = false;
                foreach (float w in c.Drive(null, null)) yield return w;
                result(_aloneOk);
                yield break;
            }
            IssueBase issue = ForceIssue(c.Class, c.Owner, out string how);
            if (issue == null)
            {
                Fail($"  FAIL ISSUE {c.Class} [{c.Kind}]: not forced: {how}");
                yield break;
            }
            Record($"  --- {c.Class}: {issue.Title} from {issue.IssueOwner?.Name} ({issue.IssueOwner?.CurrentSettlement?.Name?.ToString() ?? "no settlement"}), {how}");
            string accepted = null;
            foreach (float w in AcceptIssue(issue, c.SameKingdom, a => accepted = a)) yield return w;
            QuestBase q = issue.IssueQuest;
            if (q == null || !q.IsOngoing)
            {
                Fail($"  FAIL ISSUE {c.Class} [{c.Kind}]: not accepted ({accepted})");
                yield break;
            }
            foreach (float w in c.Drive(issue, q)) yield return w;
            for (int i = 0; i < 10 && q.IsOngoing; i++) yield return 0.5f;
            bool success = !q.IsOngoing && _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails end) && end == QuestBase.QuestCompleteDetails.Success;
            string state = q.IsOngoing ? "STILL ONGOING" : _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails e2) ? e2.ToString() : "ended, no event";
            Check(success, $"ISSUE {c.Class} [{c.Kind}] accept {accepted}: quest {state}");
            result(success);
        }

        // ---------------------------------------------------------------- forcing and taking an issue

        private static Vec2 HeroAt(Hero h) => (h.CurrentSettlement?.Position ?? h.PartyBelongedTo?.Position ?? h.HomeSettlement?.Position ?? MobileParty.MainParty.Position).ToVec2();

        /// <summary>Who might be asked: the 150 nearest notables, the 60 nearest lords and every ruler, nearest first (asking every hero
        /// of the map, each through some 60 issue listeners, would be a stall in one frame).</summary>
        private static List<Hero> IssueCandidates(Func<Hero, bool> owner)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            SettlementPresence presence = SettlementPresence.Instance;
            var all = Hero.AllAliveHeroes.Where(h => (h.IsNotable || h.IsLord) && h != Hero.MainHero && h.Clan != Clan.PlayerClan && !h.IsPrisoner && !h.IsChild && h.CanHaveCampaignIssues() && (owner == null || owner(h)) &&
                                                     (h.CurrentSettlement == null || presence == null || h.CurrentSettlement.IsHideout || presence.GateOf(h.CurrentSettlement, out _, out _)))
                .OrderBy(h => (HeroAt(h) - here).LengthSquared).ToList();
            return all.Where(h => h.IsNotable).Take(150).Concat(all.Where(h => h.IsLord).Take(60)).Concat(all.Where(h => h.IsFactionLeader)).Distinct()
                .OrderBy(h => (HeroAt(h) - here).LengthSquared).ToList();
        }

        /// <summary>An issue of this class: one on the map if a nearby hero has it free; else the first hero, nearest first, whose check
        /// offers it. Heroes with no issue are asked first; only then the 40 nearest with an open one, which is set aside for it. Null, and why, if none does.</summary>
        private IssueBase ForceIssue(string cls, Func<Hero, bool> owner, out string how)
        {
            IssueManager mgr = Campaign.Current.IssueManager;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            List<Hero> candidates = IssueCandidates(owner);
            IssueBase have = mgr.Issues.Values.Where(i => i != null && i.GetType().Name == cls && i.IsOngoingWithoutQuest && candidates.Contains(i.IssueOwner))
                .OrderBy(i => (HeroAt(i.IssueOwner) - here).LengthSquared).FirstOrDefault();
            if (have != null) { how = "already on the map"; return have; }
            int asked = 0;
            foreach (Hero h in candidates.Where(x => x.Issue == null).Concat(candidates.Where(x => x.Issue != null && x.Issue.IsOngoingWithoutQuest).Take(40)).ToList())
            {
                if (h.Issue != null) mgr.DeactivateIssue(h.Issue);
                asked++;
                foreach (PotentialIssueData pid in mgr.CheckForIssues(h).ToList())
                {
                    if (!pid.IsValid || pid.IssueType?.Name != cls) continue;
                    PotentialIssueData chosen = pid;
                    mgr.CreateNewIssue(in chosen, h);
                    how = $"forced on the nearest hero who qualifies ({asked} asked)";
                    return h.Issue;
                }
            }
            how = $"no hero meets its conditions ({asked} of the nearest asked)";
            return null;
        }

        /// <summary>What the player would have by the time he asks: renown, money, men, the giver's good will, and for a lord's task
        /// a place in his kingdom.</summary>
        private void IssuePrep(Hero owner, bool sameKingdom)
        {
            for (int i = 0; i < 12 && Clan.PlayerClan.Tier < 4; i++) Clan.PlayerClan.AddRenown(200f, false);
            if (Hero.MainHero.Gold < 100000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 100000 - Hero.MainHero.Gold);
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, 500f);
            if (Hero.MainHero.GetRelation(owner) < 25) ChangeRelationAction.ApplyPlayerRelation(owner, 30, false, false);
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 60) FillParty(MobileParty.MainParty, 60, 0.2f);
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            Kingdom k = owner.Clan?.Kingdom;
            if (sameKingdom && k != null && Clan.PlayerClan.Kingdom != k)
            {
                if (Clan.PlayerClan.Kingdom != null) NativeCalls.LeaveKingdom(Clan.PlayerClan);
                ChangeKingdomAction.ApplyByJoinToKingdom(Clan.PlayerClan, k);
            }
        }

        private IEnumerable<float> AcceptIssue(IssueBase issue, bool sameKingdom, Action<string> how)
        {
            Hero h = issue.IssueOwner;
            IssuePrep(h, sameKingdom);
            yield return 0.5f;
            foreach (float w in ProofVisit(h)) yield return w;
            foreach (float w in ProofTalk(h, "accept", "id:hero_give_issue", "id:issue_offer_player_accept_quest", "id:issue_explanation_player_response_pre_quest_solution",
                                          "id:issue_explanation_player_response_pre_lord_solution", "id:issue_lord_solution_player_response", "id:issue_alternative_solution_player_response")) yield return w;
            yield return 1f;
            if (issue.IssueQuest != null && issue.IssueQuest.IsOngoing && Campaign.Current.QuestManager.Quests.Contains(issue.IssueQuest)) { how("talk"); yield break; }
            how("hook");
            Record($"  (the talk didn't take {issue.GetType().Name}: started by hook; issue state ongoing {issue.IsOngoingWithoutQuest})");
            if (issue.IsOngoingWithoutQuest && issue.StartIssueWithQuest() && issue.IssueQuest != null)
            {
                QuestBase q = issue.IssueQuest;
                if (!Campaign.Current.QuestManager.Quests.Contains(q) && !q.IsFinalized)
                {
                    bool done = false;
                    foreach (string name in new[] { "QuestAcceptedConsequences", "OnQuestAccepted", "QuestAcceptedByPlayerConsequences" })
                        if (!done && HarmonyLib.AccessTools.GetDeclaredMethods(q.GetType()).Any(m => m.Name == name && m.GetParameters().Length == 0)) done = Poke(q, name);
                    if (!done) q.StartQuest();
                }
            }
            yield return 1f;
        }

        /// <summary>To where the hero is: a notable's settlement walked into; a lord met where the player stands (his talk doesn't read where).</summary>
        private IEnumerable<float> ProofVisit(Hero h)
        {
            if (h.IsNotable && h.CurrentSettlement != null && !h.CurrentSettlement.IsHideout)
                foreach (float w in ProofEnter(h.CurrentSettlement)) yield return w;
        }

        // ---------------------------------------------------------------- talks

        private IEnumerable<float> ProofTalk(Hero h, string tag, params string[] want) => ProofTalk(h.CharacterObject, tag, null, want);

        private IEnumerable<float> ProofTalk(CharacterObject c, string tag, Action<List<ConversationSentenceOption>> look, string[] want)
        {
            Agent me = _world.MainAgent;
            if (me == null) { Record("  (no player to talk)"); yield break; }
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { EndConversationForcibly(); yield return 1f; }
            Agent a = _world.Agents.FirstOrDefault(x => x.IsActive() && x.Character == c && (x.Position - me.Position).Length < 200f);
            bool spawned = a == null;
            if (a != null) a.TeleportToPosition(me.Position + me.LookDirection * 2f);
            else a = SpawnInFront(c, me, 2f);
            yield return 1f;
            if (a == null || OpenWorldConversations.Instance?.StartTalk(a) != true)
            {
                Record($"  [{tag}] could not start a talk with {c.Name}");
                if (spawned && a != null) a.FadeOut(true, true);
                yield break;
            }
            yield return 1f;
            foreach (float w in ProofConverse(tag, look, want)) yield return w;
            yield return 1f;
            if (spawned && a.IsActive()) a.FadeOut(true, true);
        }

        /// <summary>Plays a talk through by the words wanted, in order, at each step: "id:x" an exact line id, "*go" the first clickable line
        /// that doesn't put it off (never at the hero's main options), anything else a piece of the line's id or text. No match: a way out.
        /// A screen a line opened is answered by <see cref="_proofScreen"/>.</summary>
        private IEnumerable<float> ProofConverse(string tag, Action<List<ConversationSentenceOption>> look, string[] want)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            string[] leave = { "player_is_leaving_neutral_or_friendly", "player_is_leaving_enemy_polite" };
            string[] putOff = { "not yet", "still ", "working on", "later", "in due time", "hasty", "too much", "no,", "sorry", "soon", "right moment", "waiting", "more time", "other business", "haven't", "checking in", "just happened", "keep this", "should be on my way", "actually" };
            var used = new HashSet<string>();
            for (int step = 0; step < 50 && cm.IsConversationInProgress; step++)
            {
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is PartyState || top is InventoryState)
                {
                    if (_proofScreen != null) _proofScreen();
                    else if (top is PartyState) PartyScreenHelper.CloseScreen(false, false);
                    else InventoryScreenHelper.CloseScreen(false);
                    yield return 1.5f;
                    continue;
                }
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0)
                {
                    _npcSaid.Add(cm.CurrentSentenceText);
                    cm.ContinueConversation();
                    yield return 0.7f;
                    continue;
                }
                look?.Invoke(options);
                bool atMain = options.Any(o => leave.Contains(o.Id));
                int pick = -1;
                foreach (string w in want)
                {
                    if (w == "*go")
                    {
                        if (!atMain) pick = options.FindIndex(o => o.IsClickable && !putOff.Any(x => (o.Text?.ToString() ?? "").IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0));
                    }
                    else if (w.StartsWith("id:")) pick = options.FindIndex(o => o.IsClickable && !used.Contains(o.Id + o.Text) && o.Id == w.Substring(3));
                    else pick = options.FindIndex(o => o.IsClickable && !used.Contains(o.Id + o.Text) && ((o.Id?.IndexOf(w.Replace(' ', '_'), StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 || (o.Text?.ToString() ?? "").IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0));
                    if (pick >= 0) break;
                }
                if (pick < 0) pick = options.FindIndex(o => leave.Contains(o.Id) || (o.Id != null && (o.Id.Contains("leave") || o.Id.Contains("nevermind") || o.Id.Contains("goodbye") || o.Id.EndsWith("_bye"))));
                if (pick < 0) pick = options.Count - 1;
                ConversationSentenceOption chosen = options[pick];
                used.Add(chosen.Id + chosen.Text);
                Record($"  [{tag}] {string.Join(" | ", options.Select(o => $"{o.Id}{(o.IsClickable ? "" : " (greyed)")}: {o.Text}"))} -> {chosen.Id}");
                cm.DoOption(pick);
                yield return 0.7f;
            }
            if (cm.IsConversationInProgress)
            {
                Record($"  [{tag}] still talking after 50 steps; ended by hand");
                cm.EndConversation();
                yield return 1f;
            }
            for (int i = 0; i < 4 && InformationManager.IsAnyInquiryActive(); i++) yield return 1f;
        }

        /// <summary>The Done of a party screen with men moved over: up to <paramref name="count"/> of those the screen lets go.</summary>
        private void GiveOnPartyScreen(PartyScreenLogic.TroopType type, int count)
        {
            PartyScreenLogic logic = PartyScreenHelper.GetActivePartyState()?.PartyScreenLogic;
            if (logic == null) { Record("  (no party screen logic)"); return; }
            int left = count;
            foreach (TroopRosterElement e in logic.GetRoster(PartyScreenLogic.PartyRosterSide.Right, type).GetTroopRoster().ToList())
            {
                if (left <= 0) break;
                if (e.Character.IsHero || !logic.IsTroopTransferable(type, e.Character, (int)PartyScreenLogic.PartyRosterSide.Right)) continue;
                int n = Math.Min(left, e.Number);
                var c = new PartyScreenLogic.PartyCommand();
                c.FillForTransferTroop(PartyScreenLogic.PartyRosterSide.Right, type, e.Character, n, Math.Min(n, e.WoundedNumber), -1);
                logic.AddCommand(c);
                left -= n;
            }
            Record($"  party screen: {count - left} of {count} moved over");
            PartyScreenHelper.CloseScreen(false, false);
            if (Game.Current.GameStateManager.ActiveState is PartyState) PartyScreenHelper.CloseScreen(true, false);
        }

        // ---------------------------------------------------------------- drivers: goods, men, talks

        private IEnumerable<float> DeliverToGiver(QuestBase q, ItemObject item, int n, params string[] want)
        {
            Record($"  {n} {item?.Name} handed to the party");
            GiveItems(item, n + 1);
            yield return 0.5f;
            foreach (float w in ProofTalk(q.QuestGiver, "report", new[] { "id:hero_task_given" }.Concat(want).Concat(new[] { "*go" }).ToArray())) yield return w;
        }

        private IEnumerable<float> DeliverMen(QuestBase q, CharacterObject troop, int n, bool prisoners, params string[] want)
        {
            TroopRoster roster = prisoners ? MobileParty.MainParty.PrisonRoster : MobileParty.MainParty.MemberRoster;
            roster.AddToCounts(troop, n + 2);
            _proofScreen = () => GiveOnPartyScreen(prisoners ? PartyScreenLogic.TroopType.Prisoner : PartyScreenLogic.TroopType.Member, n);
            yield return 0.5f;
            foreach (float w in ProofTalk(q.QuestGiver, "report", new[] { "id:hero_task_given" }.Concat(want).Concat(new[] { "*go" }).ToArray())) yield return w;
            _proofScreen = null;
        }

        private IEnumerable<float> DeliverToTarget(QuestBase q, Hero target)
        {
            if (target == null) { Record("  (no target hero)"); yield break; }
            foreach (float w in ProofVisit(target)) yield return w;
            foreach (float w in ProofTalk(target, "deliver", "*go")) yield return w;
        }

        private IEnumerable<float> DriveGangWeapons(IssueBase issue, QuestBase q)
        {
            WeaponClass cls = QF<WeaponClass>(q, "_requestedWeaponClass");
            int n = QF<int>(q, "_requestedWeaponAmount");
            ItemObject w0 = Items.All.FirstOrDefault(i => i.WeaponComponent?.PrimaryWeapon != null && i.WeaponComponent.PrimaryWeapon.WeaponClass == cls && !i.NotMerchandise);
            Record($"  {n} {w0?.Name} ({cls}) handed over inside the town, so past the gate guards (the gate fight is play:questscenes')");
            foreach (float w in DeliverToGiver(q, w0, n, "Here is your cargo")) yield return w;
        }

        private IEnumerable<float> DriveSpecialWeapons(IssueBase issue, QuestBase q)
        {
            // The forge itself is play:proofeconomy's; the orders' end as the behaviour reports each one.
            CraftingOrder order = QF<CraftingOrder>(q, "_currentCraftingOrder");
            int n = QF<int>(q, "_numberOfDaggersRequested");
            Town town = q.QuestGiver?.CurrentSettlement?.Town;
            ItemObject made = Items.All.FirstOrDefault(i => i.WeaponComponent?.PrimaryWeapon?.WeaponClass == WeaponClass.Dagger);
            for (int i = 0; i < n; i++) CampaignEventDispatcher.Instance.OnCraftingOrderCompleted(town, order, made, Hero.MainHero);
            Record($"  {n} crafting orders reported done by hook (order {(order != null ? "there" : "MISSING")})");
            yield return 0.5f;
            foreach (float w in ProofTalk(q.QuestGiver, "report", "id:hero_task_given", "*go")) yield return w;
        }

        private IEnumerable<float> DriveArtOfTrade(IssueBase issue, QuestBase q)
        {
            ItemObject item = QF<ItemObject>(q, "_selectedItemObject");
            int n = QF<int>(q, "_selectedItemObjectCount");
            Settlement market = q.QuestGiver?.CurrentSettlement?.Village?.Bound ?? NearestSettlement(s => s.IsTown);
            Hero giver = q.QuestGiver;
            Record($"  {n} {item?.Name} to sell at {market?.Name}; the party has {MobileParty.MainParty.ItemRoster.GetItemNumber(item)}");
            if (MobileParty.MainParty.ItemRoster.GetItemNumber(item) < n) MobileParty.MainParty.ItemRoster.AddToCounts(item, n - MobileParty.MainParty.ItemRoster.GetItemNumber(item));
            foreach (float w in ProofEnter(market)) yield return w;
            foreach (float w in ProofTrade(market, null, 0, item, n)) yield return w;
            Record($"  sold: {QF<int>(q, "_soldCount")} of {n}, {QF<int>(q, "_gatheredDenars")} denars gathered, target {QF<int>(q, "_targetDenarsToAchieve")}, undersold {QF<bool>(q, "_productsUndersold")}");
            foreach (float w in ProofVisit(giver)) yield return w;
            foreach (float w in ProofTalk(giver, "report", "id:hero_task_given", "*go")) yield return w;
        }

        private IEnumerable<float> DriveTraining(IssueBase issue, QuestBase q)
        {
            // Levelling takes days of fights: the borrowed men turned into what training makes of them, the quest's own check and its pop-up.
            CharacterObject given = QF<CharacterObject>(q, "_questGivenChar"), target = QF<CharacterObject>(q, "_questTargetChar");
            TroopRoster roster = MobileParty.MainParty.MemberRoster;
            int n = given == null ? 0 : roster.GetTroopCount(given);
            if (n > 0) { roster.AddToCounts(given, -n); roster.AddToCounts(target, n); }
            Record($"  {n} {given?.Name} made {target?.Name}");
            PopupCloser.Suspended = true;
            Poke(q, "CheckSuccess", false);
            for (int i = 0; i < 10 && !InformationManager.IsAnyInquiryActive(); i++) yield return 0.5f;
            var vm = PopupCloser.Active;
            Record($"  the pop-up: \"{vm?.TitleText}\"");
            vm?.ExecuteAffirmativeAction();
            PopupCloser.Suspended = false;
            yield return 1f;
        }

        private IEnumerable<float> DriveInnAndOut(IssueBase issue, QuestBase q)
        {
            Settlement target = QF<Settlement>(q, "_targetSettlement");
            CharacterObject host = target?.Culture?.TavernGamehost;
            if (target == null || host == null) { Record($"  (town {target?.Name}, host {host?.Name})"); yield break; }
            foreach (float w in ProofEnter(target)) yield return w;
            // The host's talk, out of doors: tavern interiors are out of scope, the talk and its 1000 denars are native's.
            foreach (float w in ProofTalk(host, "game host", null, new[] { "You won a deed", "just pay you", "*go" })) yield return w;
        }

        private IEnumerable<float> DriveTutor(IssueBase issue, QuestBase q)
        {
            Hero pupil = QF<Hero>(q, "_youngHero");
            if (pupil == null) { Record("  (no pupil)"); yield break; }
            // His first words, then the time with him: skills gained stand for the days.
            foreach (float w in ProofTalk(pupil, "pupil", "*go")) yield return w;
            int gain = QF<int>(q, "_targetSkillGain");
            if (pupil.HeroDeveloper != null) pupil.HeroDeveloper.AddSkillXp(DefaultSkills.OneHanded, 200000f, true, true);
            SetQF(q, "_questCompletedStartConversation", true);
            Record($"  the pupil's skills raised by hook (target gain {gain}); his closing talk");
            yield return 1f;
            foreach (float w in ProofTalk(pupil, "pupil", "*go")) yield return w;
        }

        // ---------------------------------------------------------------- drivers: fights

        /// <summary>A quest's own party brought to the player and fought in place, native's aftermath played through.</summary>
        private IEnumerable<float> FightParty(MobileParty p)
        {
            if (p == null || !p.IsActive) { Record($"  (no party to fight: {p?.Name})"); yield break; }
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            p.Position = new CampaignVec2(here + new Vec2(0.03f, 0.03f), true);
            p.Ai.SetDoNotMakeNewDecisions(true);
            p.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            Record($"  {p.Name} ({p.MemberRoster.TotalHealthyCount} men) brought to the player, at war {p.MapFaction?.IsAtWarWith(MobileParty.MainParty.MapFaction)}");
            yield return 2f;
            Agent me = _world.MainAgent;
            me?.SetMortalityState(Agent.MortalityState.Immortal);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, p.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) { ChargeThroughWindow(); yield return 0.5f; }
            if (Campaign.Current.ConversationManager.IsConversationInProgress)
                foreach (float w in ProofConverse("meeting", null, new[] { "fight", "attack", "so be it", "get ready", "*go" })) yield return w;
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) { ChargeThroughWindow(); yield return 0.5f; }
            Record($"  in a fight {OpenWorldCampaignContext.InPlayerFight} (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {(PlayerEncounter.Current != null ? "open" : "none")})");
            yield return 3f;
            // The band to its last man, the results panel closed as a player's Done does. (Run 20261110_200155, battle_hud=1: one
            // volley left 2 of 12, the panel stood its 90 s under the strike's wait, the game reopened the fight on the remnant
            // and the aftermath's "Leave" ended it uncounted: the quest line's clear stage read 0 bands and timed out.)
            for (int round = 0; round < 4; round++)
            {
                foreach (float w in StrikeDownEnemies(60f, 10)) yield return w;
                Battle.BattleHudView hud = Battle.BattleHudView.Instance;
                if (hud != null && hud.EndPanelUp) { hud.CloseEndPanel("the test"); Record($"  (the results panel closed, round {round + 1})"); }
                yield return 3f;   // (the encounter takes the result; a band not yet broken is met again within a second)
                if (!OpenWorldCampaignContext.InPlayerFight) break;
            }
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            if (seen.Count > 0) Record("  aftermath: " + string.Join("; ", seen));
            _world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
        }

        /// <summary>A field fight the player leads waits out the hosts' deployment window (battle_deployment, up to
        /// battle_deployment_s): the test gives the Charge from the order bar, as a player in a hurry would. (The quest line's
        /// looters were met and the fight was not on 20 s later: it started at 46 s -- questlines, run 20261108_135952.)</summary>
        private void ChargeThroughWindow()
        {
            Gameplay.Battle.FieldDeployment d = Gameplay.Battle.FieldDeployment.Instance;
            if (d == null || d.Now != Gameplay.Battle.FieldDeployment.Phase.Forming) return;
            Record("  (the hosts form up: Charge, as a player would)");
            d.ChargeOrdered();
        }

        private IEnumerable<float> DriveFight(QuestBase q, string field, string spawnMethod)
        {
            MobileParty p = QF<MobileParty>(q, field);
            if (p == null && spawnMethod != null) { Poke(q, spawnMethod); yield return 1f; p = QF<MobileParty>(q, field); }
            for (int i = 0; i < 10 && p == null; i++) { yield return 1f; p = QF<MobileParty>(q, field); }
            foreach (float w in FightParty(p)) yield return w;
        }

        private IEnumerable<float> DriveOutlaws(IssueBase issue, QuestBase q)
        {
            int total = QF<int>(q, "_totalPartyCount");
            List<MobileParty> valid = QF<List<MobileParty>>(q, "_validPartiesList");
            Record($"  {total} parties to destroy; {valid?.Count} valid so far");
            for (int i = 0; i < total && q.IsOngoing && valid != null; i++)
            {
                MobileParty bandits = BringBandits(8);
                if (bandits == null) break;
                if (!valid.Contains(bandits)) valid.Add(bandits);
                foreach (float w in FightParty(bandits)) yield return w;
                foreach (float w in Settle()) yield return w;
            }
        }

        private IEnumerable<float> DriveCamp(Settlement hideout)
        {
            if (hideout == null) { Record("  (no hideout in the quest)"); yield break; }
            foreach (float w in new Hideouts.AutoTestHideout(_world, Check, Record).ClearCamp(hideout)) yield return w;
        }

        // ---------------------------------------------------------------- drivers: the realm

        private void ArmyForSupplies()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Hero lord = Hero.AllAliveHeroes.Where(h => h.IsLord && h.PartyBelongedTo != null && h.PartyBelongedTo.LeaderHero == h && h.PartyBelongedTo.Army == null && h.MapFaction is Kingdom && h.Clan != Clan.PlayerClan && !h.IsPrisoner)
                .OrderBy(h => (HeroAt(h) - here).LengthSquared).FirstOrDefault();
            if (lord == null) { Record("  (no lord to lead an army)"); return; }
            Army army = NativeCalls.CreateArmyFor(lord);
            if (army != null) army.Cohesion = 100f;
            Record($"  {lord.Name} leads an army for it: {army != null}");
        }

        private IEnumerable<float> DriveArmySupplies(IssueBase issue, QuestBase q)
        {
            GiveItems(DefaultItems.Grain, QF<int>(q, "_requestedGrainAmount") + 2);
            ItemObject wine = MBObjectManager.Instance.GetObject<ItemObject>("wine");
            GiveItems(wine, QF<int>(q, "_requestedWineAmount") + 1);
            foreach (float w in ProofTalk(q.QuestGiver, "report", "id:hero_task_given", "Yes. I have brought")) yield return w;
        }

        private IEnumerable<float> DriveRaidEnemy(IssueBase issue, QuestBase q)
        {
            // Raiding itself is play:raid's: three of the enemy's villages counted as raided, the report to the ruler.
            List<Settlement> raided = QF<List<Settlement>>(q, "_raidedVillages");
            Kingdom enemy = QF<Kingdom>(q, "_enemyKingdom");
            foreach (Settlement v in Settlement.All.Where(s => s.IsVillage && s.MapFaction == enemy).Take(3)) raided?.Add(v);
            Record($"  raided counted by hook: {raided?.Count} of 3 ({enemy?.Name})");
            yield return 0.5f;
            foreach (float w in ProofTalk(q.QuestGiver, "report", "id:hero_task_given", "I raided")) yield return w;
        }

        private IEnumerable<float> DriveScout(IssueBase issue, QuestBase q)
        {
            object first = QF<object>(q, "_questSettlement1"), second = QF<object>(q, "_questSettlement2"), third = QF<object>(q, "_questSettlement3");
            Settlement s = QF<Settlement>(first, "Settlement");
            if (s == null) { Record("  (no settlements to scout)"); yield break; }
            // The first for real: the party within sight of it for its eight hours, in camp. (Its garrison may mind: the party is ignored for the test.)
            SettlementPresence presence = SettlementPresence.Instance;
            if (presence != null && presence.GateOf(s, out Vec2 centre, out Vec2 gate))
            {
                Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
                _world.MainAgent.TeleportToPosition(Ground(gate + outward * 150f));
                yield return 5f;
                foreach (float w in WaitDays(0.45, 50.0, () => QF<int>(first, "CurrentScoutProgress") >= 8)) yield return w;
                Record($"  {s.Name}: scout progress {QF<int>(first, "CurrentScoutProgress")} by the campaign's hours");
                Check(QF<int>(first, "CurrentScoutProgress") >= 1, $"scouting {s.Name} counts up with the party in sight of it");
            }
            foreach (object rest in new[] { first, second, third }) Poke(rest, "SetScoutingCompleted");
            Poke(q, "HourlyTick");
            yield return 1f;
        }

        private IEnumerable<float> DriveConquest(IssueBase issue, QuestBase q)
        {
            // The siege itself is siegecampaign's: the quest's own listener told the player's party took its town.
            Settlement target = QF<Settlement>(q, "_targetSettlement");
            Poke(q, "OnSiegeCompleted", target, MobileParty.MainParty, true, MapEvent.BattleTypes.Siege);
            Record($"  the siege of {target?.Name} reported won by hook");
            yield return 1f;
        }

        private IEnumerable<float> DriveRivalCaptured(IssueBase issue, QuestBase q)
        {
            Hero target = QF<Hero>(q, "_targetHero");
            if (target == null) { Record("  (no target)"); yield break; }
            if (!target.IsPrisoner) TakePrisonerAction.Apply(PartyBase.MainParty, target);
            Record($"  {target.Name} held by hook: prisoner {target.IsPrisoner}, in the party {MobileParty.MainParty.PrisonRoster.Contains(target.CharacterObject)}");
            yield return 1f;
            foreach (float w in ProofTalk(q.QuestGiver, "report", "id:hero_task_given", "I've captured")) yield return w;
        }

        // ---------------------------------------------------------------- drivers: Phase 1's quest fixes

        /// <summary>The Spy Party (Phase 1: spy_party_suspects replays its listener): the four suspects in the town centre, the spy's talk with
        /// the clues known, the duel in place, won by concession.</summary>
        private IEnumerable<float> DriveSpyParty(IssueBase issue, QuestBase q)
        {
            Settlement town = QF<Settlement>(q, "_selectedSettlement");
            if (town == null) { Record("  (no town)"); yield break; }
            foreach (float w in ProofEnter(town)) yield return w;
            IEnumerable list = QF<IEnumerable>(q, "_suspectList");
            object spy = QF<object>(q, "_selectedSpy");
            var characters = new List<CharacterObject>();
            if (list != null) foreach (object s in list) { CharacterObject c = SuspectCharacter(s); if (c != null) characters.Add(c); }
            int shown = 0;
            for (int i = 0; i < 40 && shown == 0; i++)
            {
                shown = _world.Agents.Count(a => a.IsActive() && a.Character is CharacterObject co && characters.Contains(co));
                if (shown == 0) yield return 0.5f;
            }
            Check(shown > 0, $"the Spy Party's suspects are in {town.Name}: {shown} of {characters.Count} shown");
            CharacterObject spyChar = SuspectCharacter(spy);
            if (spyChar == null) { Record("  (no spy character)"); yield break; }
            foreach (string learned in new[] { "_playerLearnedHasHair", "_playerLearnedHasNoMarkings", "_playerLearnedHasBigSword", "_playerLearnedHasBeard" }) SetQF(q, learned, true);
            foreach (float w in ProofTalk(spyChar, "spy", null, new[] { "I am on a hunt", "hunting a spy", "*go" })) yield return w;
            PocketDuel duel = PocketDuel.Instance;
            for (int i = 0; i < 40 && duel != null && !duel.Busy; i++) yield return 0.5f;
            Check(duel != null && duel.Busy, $"the duel asked for ({duel?.Where})");
            if (duel == null || !duel.Busy) yield break;
            for (int i = 0; i < 90 && duel.Opponent == null; i++) yield return 1f;
            yield return 2f;
            duel.Concede(true);
            for (int i = 0; i < 30 && duel.Busy; i++) yield return 0.5f;
            yield return 2f;
            // The quest's menu pump decides (BeforeGameMenuOpened on the town menu).
            if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "town") GameMenu.SwitchToMenu("town");
            yield return 2f;
            if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
        }

        private static CharacterObject SuspectCharacter(object suspect)
        {
            if (suspect == null) return null;
            foreach (string name in new[] { "AgentCharacter", "Character", "SuspectCharacter" })
            {
                object v = HarmonyLib.AccessTools.Property(suspect.GetType(), name)?.GetValue(suspect) ?? HarmonyLib.AccessTools.Field(suspect.GetType(), name)?.GetValue(suspect);
                if (v is CharacterObject c) return c;
            }
            return null;
        }

        /// <summary>A decree (Phase 1's map-state transpiler on IssueBase.BeforeGameMenuOpened): an owner's order instead of doing the work,
        /// asked for in the talk, on a town given to the player; the next menu opening settles it.</summary>
        private IEnumerable<float> DriveDecree(IssueBase issue, QuestBase q)
        {
            IssueBase fresh = ForceIssue("ArtisanOverpricedGoodsIssue", h => h.IsArtisan, out string how);
            Check(fresh != null, $"an artisan's issue for the decree: {how}");
            if (fresh == null) yield break;
            Hero h2 = fresh.IssueOwner;
            Settlement town = h2.CurrentSettlement;
            if (town.OwnerClan != Clan.PlayerClan) NativeCalls.GiveSettlement(town, Hero.MainHero);
            IssuePrep(h2, false);
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, Math.Max(100f, fresh.NeededInfluenceForLordSolution + 50f));
            foreach (float w in ProofEnter(town)) yield return w;
            foreach (float w in ProofTalk(h2, "decree", "id:hero_give_issue", "id:issue_offer_player_accept_lord", "id:issue_explanation_player_response_pre_lord_solution", "id:issue_lord_solution_player_response", "id:issue_alternative_solution_player_response")) yield return w;
            Check(fresh.IsSolvingWithLordSolution, $"the decree taken by talk (solving with the lord's solution {fresh.IsSolvingWithLordSolution})");
            // BeforeGameMenuOpened: the town's menu opening (the world's, unseen).
            GameMenu.SwitchToMenu("town");
            yield return 2f;
            if (Campaign.Current.ConversationManager.IsConversationInProgress)
                foreach (float w in ProofConverse("counter-offer", null, new[] { "*go" })) yield return w;
            yield return 1f;
            bool ended = _issueEnds.TryGetValue(fresh, out IssueBase.IssueUpdateDetails end) && end == IssueBase.IssueUpdateDetails.IssueFinishedWithSuccess;
            _aloneOk = !fresh.IsSolvingWithLordSolution && ended;
            Check(_aloneOk, $"ISSUE ArtisanOverpricedGoodsIssue [decree]: solving {fresh.IsSolvingWithLordSolution}, last update {(_issueEnds.TryGetValue(fresh, out IssueBase.IssueUpdateDetails last) ? last.ToString() : "none")}");
        }

        // ---------------------------------------------------------------- the alternative solution

        private static readonly string[] AltClasses =
        {
            "EscortMerchantCaravanIssue", "GangLeaderNeedsRecruitsIssue", "HeadmanNeedsToDeliverAHerdIssue", "HeadmanVillageNeedsDraughtAnimalsIssue", "LandLordNeedsManualLaborersIssue",
            "LandLordTheArtOfTheTradeIssue", "LandlordTrainingForRetainersIssue", "LordNeedsHorsesIssue", "MerchantNeedsHelpWithOutlawsIssue", "NearbyBanditBaseIssue", "VillageNeedsToolsIssue",
            "ArtisanCantSellProductsAtAFairPriceIssue", "ArtisanOverpricedGoodsIssue", "CapturedByBountyHuntersIssue", "CaravanAmbushIssue", "ExtortionByDesertersIssue", "GangLeaderNeedsToOffloadStolenGoodsIssue",
            "GangLeaderNeedsWeaponsIssue", "HeadmanNeedsGrainIssue", "LandlordNeedsAccessToVillageCommonsIssue", "LordNeedsGarrisonTroopsIssue", "MerchantArmyOfPoachersIssue", "RivalGangMovingInIssue", "RuralNotableInnAndOutIssue",
            "FamilyFeudIssue", "NotableWantsDaughterFoundIssue", "ProdigalSonIssue", "SnareTheWealthyIssue", "TheSpyPartyIssue", "LesserNobleRevoltIssue", "SmugglersIssue", "VillageNeedsCraftingMaterialsIssue",
        };

        /// <summary>
        /// play:issuesalt: "send a companion and N men" (audit Q5), every issue type that has it. The first through the real talk and its party
        /// screen; the rest started as that talk's consequence does, so all run together over one waited stretch; each must come back with
        /// native's result (troops finished, or failed by the risk it carries) within the wait.
        /// </summary>
        private IEnumerable<float> IssuesAlternative()
        {
            ListenForEnds();
            for (int i = 0; i < 12 && Clan.PlayerClan.Tier < 4; i++) Clan.PlayerClan.AddRenown(200f, false);
            if (Hero.MainHero.Gold < 100000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 100000 - Hero.MainHero.Gold);
            FillParty(MobileParty.MainParty, 200, 0.2f);
            CharacterObject template = CharacterObject.All.FirstOrDefault(c => c.Occupation == Occupation.Wanderer && c.IsHero);
            if (template == null) { Fail("no wanderer template"); yield break; }
            Hero Companion()
            {
                Hero c = HeroCreator.CreateSpecialHero(template, null, null, null, 30);
                AddCompanionAction.Apply(Clan.PlayerClan, c);
                AddHeroToPartyAction.Apply(c, MobileParty.MainParty, false);
                return c;
            }
            var sent = new List<(string Cls, IssueBase Issue, string How)>();
            var skipped = new List<string>();
            foreach (string cls in AltClasses)
            {
                IssueBase issue = ForceIssue(cls, null, out string how);
                if (issue == null || !issue.IsThereAlternativeSolution) { skipped.Add($"{cls} ({how})"); continue; }
                if (Hero.MainHero.GetRelation(issue.IssueOwner) < 25) ChangeRelationAction.ApplyPlayerRelation(issue.IssueOwner, 30, false, false);
                if (sent.Count == 0)
                {
                    // Through the talk: native's lines, its companion line, its party screen.
                    Companion();
                    Hero h = issue.IssueOwner;
                    foreach (float w in ProofVisit(h)) yield return w;
                    int needed = issue.GetTotalAlternativeSolutionNeededMenCount();
                    _proofScreen = () => GiveOnPartyScreen(PartyScreenLogic.TroopType.Member, needed);
                    foreach (float w in ProofTalk(h, "send men", "id:hero_give_issue", "id:issue_offer_player_accept_alternative_3", "id:issue_offer_player_accept_alternative",
                                                  "id:issue_explanation_player_response_pre_quest_solution", "id:issue_explanation_player_response_pre_lord_solution", "id:issue_lord_solution_player_response", "id:issue_alternative_solution_player_response")) yield return w;
                    _proofScreen = null;
                    Check(issue.IsSolvingWithAlternative, $"ISSUE {cls} [alternative] through the talk and its party screen: solving {issue.IsSolvingWithAlternative}, {issue.AlternativeSolutionSentTroops.TotalManCount} men sent ({needed} needed), back {issue.AlternativeSolutionReturnTimeForTroops}");
                    if (issue.IsSolvingWithAlternative) sent.Add((cls, issue, "talk"));
                    continue;
                }
                TroopRoster roster = issue.AlternativeSolutionSentTroops;
                Hero who = Companion();
                MobileParty.MainParty.MemberRoster.AddToCounts(who.CharacterObject, -1);
                roster.AddToCounts(who.CharacterObject, 1);
                int men = issue.GetTotalAlternativeSolutionNeededMenCount();
                CharacterObject troop = CharacterObject.All.Where(c => !c.IsHero && c.Occupation == Occupation.Soldier && c.Tier >= 3 && issue.IsTroopTypeNeededByAlternativeSolution(c)).OrderBy(c => c.Tier).FirstOrDefault()
                                        ?? CharacterObject.All.FirstOrDefault(c => !c.IsHero && c.Occupation == Occupation.Soldier && issue.IsTroopTypeNeededByAlternativeSolution(c));
                if (troop != null) roster.AddToCounts(troop, men);
                bool fit = issue.DoTroopsSatisfyAlternativeSolution(roster, out TaleWorlds.Localization.TextObject why);
                if (!fit)
                {
                    skipped.Add($"{cls} (the men sent don't fit it: {why}; {roster.TotalManCount} sent, {men} needed)");
                    roster.Clear();
                    continue;
                }
                issue.AlternativeSolutionStartConsequence();
                issue.StartIssueWithAlternativeSolution();
                sent.Add((cls, issue, "hook"));
            }
            Record($"  sent: {string.Join(", ", sent.Select(s => s.Cls))}");
            foreach (string s in skipped) Record($"  not sent: {s}");
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction));
            foreach (float w in ProofEnter(town)) yield return w;
            foreach (float w in WaitDays(25.0, 480.0, () => sent.All(s => !s.Issue.IsSolvingWithAlternative))) yield return w;
            int finished = 0;
            foreach (var (cls, issue, how) in sent)
            {
                bool over = !issue.IsSolvingWithAlternative && _issueEnds.TryGetValue(issue, out IssueBase.IssueUpdateDetails d) && (d == IssueBase.IssueUpdateDetails.SentTroopsFinishedQuest || d == IssueBase.IssueUpdateDetails.SentTroopsFailedQuest);
                if (over) finished++;
                Check(over, $"ISSUE {cls} [alternative] started by {how}: {(_issueEnds.TryGetValue(issue, out IssueBase.IssueUpdateDetails last) ? last.ToString() : "no result")}{(issue.IsSolvingWithAlternative ? ", still away until " + issue.AlternativeSolutionReturnTimeForTroops : "")}");
            }
            Check(sent.Count >= AltClasses.Length / 2, $"ISSUES issuesalt: {finished} came back of {sent.Count} sent; {skipped.Count} of {AltClasses.Length} types not sent");
            foreach (float w in ProofLeave()) yield return w;
            GoHome();
        }

        // ---------------------------------------------------------------- the hidden-menu bridges

        /// <summary>
        /// play:proofbridges: the three quest steps Phase 1 gave a place in the world (Quests/QuestMenuBridges, Menus/SettlementMenuKey), by
        /// those places: Revenue Farming (the headman's prompt, native's collection menus, "Hand over" at the keep door), Lord Needs Garrison
        /// Troops (the commander at the keep door), Gang Leader Needs to Offload Stolen Goods (the camp's meeting point, the boss's words).
        /// </summary>
        private IEnumerable<float> ProofBridges()
        {
            ListenForEnds();
            Check(QuestMenuBridges.Enabled, $"quest_menu_bridges on ({QuestMenuBridges.Enabled}, quest scenes {QuestScenes.Enabled}); settlement menu key {SettlementMenuKey.Enabled}");
            foreach (var (name, steps) in new (string, Func<Action<bool>, IEnumerable<float>>)[] { ("GangLeaderNeedsToOffloadStolenGoodsIssue", BridgeBoss), ("RevenueFarmingIssue", BridgeRevenue), ("LordNeedsGarrisonTroopsIssue", BridgeGarrison) })
            {
                foreach (float w in Settle()) yield return w;
                bool ok = false;
                foreach (float w in Guarded(name, 270f, steps(r => ok = r), why => Fail($"  FAIL ISSUE {name} [bridge]: {why}"))) yield return w;
                Record($"  bridge {name}: {(ok ? "completed" : "NOT completed")}");
                foreach (QuestBase q in Campaign.Current.QuestManager.Quests.Where(x => x.IsOngoing && !ok && x.GetType().Name == name + "Quest").ToList()) q.CompleteQuestWithCancel();
                foreach (float w in ProofLeave()) yield return w;
            }
            GoHome();
        }

        private IEnumerable<float> BridgeTake(string cls, bool sameKingdom, Action<QuestBase> got)
        {
            IssueBase issue = ForceIssue(cls, null, out string how);
            if (issue == null) { Fail($"  FAIL ISSUE {cls}: not forced: {how}"); yield break; }
            Record($"  --- {cls}: {issue.Title} from {issue.IssueOwner?.Name}, {how}");
            string accepted = null;
            foreach (float w in AcceptIssue(issue, sameKingdom, a => accepted = a)) yield return w;
            Record($"  accepted by {accepted}");
            got(issue.IssueQuest);
        }

        private void BridgeVerdict(string cls, QuestBase q, Action<bool> result)
        {
            bool success = q != null && !q.IsOngoing && _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails e) && e == QuestBase.QuestCompleteDetails.Success;
            Check(success, $"ISSUE {cls} [bridge]: quest {(q == null ? "none" : q.IsOngoing ? "STILL ONGOING" : _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails e2) ? e2.ToString() : "ended, no event")}");
            result(success);
        }

        private IEnumerable<float> BridgeRevenue(Action<bool> result)
        {
            QuestBase q = null;
            foreach (float w in BridgeTake("RevenueFarmingIssue", true, x => q = x)) yield return w;
            if (q == null) yield break;
            IEnumerable villages = QF<IEnumerable>(q, "_revenueVillages");
            var hub = Interaction.InteractionHub.Instance;
            int n = 0;
            foreach (object rv in villages)
            {
                n++;
                Village village = HarmonyLib.AccessTools.Property(rv.GetType(), "Village")?.GetValue(rv) as Village ?? HarmonyLib.AccessTools.Field(rv.GetType(), "Village")?.GetValue(rv) as Village;
                if (village == null) { Record("  (a revenue village with no village)"); continue; }
                foreach (float w in ProofEnter(village.Settlement)) yield return w;
                Agent headman = People.SettlementPeople.Instance?.People.Where(p => p.Agent != null && (p.Character?.Character as CharacterObject)?.Occupation == Occupation.Headman).Select(p => p.Agent).FirstOrDefault();
                string prompt = headman != null ? hub?.Prompt(headman) : null;
                Record($"  {village.Name}: headman {(headman != null ? "there" : "not shown")}, prompt \"{prompt}\"");
                bool ran = headman != null && prompt != null && prompt.IndexOf("revenue", StringComparison.OrdinalIgnoreCase) >= 0 && hub.TryInteract(headman);
                if (!ran) ran = NativeMenuAction.Run("village", "revenue_farming_quest_collect_tax_menu_button");
                Check(ran, $"collect revenue started at {village.Name} ({(headman != null ? "at the headman" : "by the menu option")}); menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
                DateTime wall = DateTime.Now.AddSeconds(70);
                while (DateTime.Now < wall && !RevenueDone(rv))
                {
                    // The wait runs by itself; an event's menu: its last enabled option (the mild one).
                    MenuContext menu = Campaign.Current.CurrentMenuContext;
                    if (menu != null && menu.GameMenu.IsWaitActive != true && !SettlementPresence.IsHiddenVisitMenu(menu))
                    {
                        int count = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                        int pick = Enumerable.Range(0, count).Where(k => Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k)).DefaultIfEmpty(-1).Last();
                        if (pick >= 0) { Record($"  menu {menu.GameMenu.StringId}: {Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, pick)}"); menu.InvokeConsequence(pick); }
                    }
                    yield return 1f;
                }
                Check(RevenueDone(rv), $"{village.Name}'s revenue collected (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                MenuContext left = Campaign.Current.CurrentMenuContext;
                if (left != null && !SettlementPresence.IsHiddenVisitMenu(left) && left.GameMenu.StringId != "village") GameMenu.SwitchToMenu("village");
                yield return 1f;
            }
            Poke(q, "HourlyTick");
            yield return 1f;
            Check(QF<bool>(q, "_allRevenuesAreCollected"), $"all {n} villages' revenue collected");
            Settlement town = q.QuestGiver?.Clan?.Settlements.Where(s => s.IsTown && SettlementPresence.Instance.GateOf(s, out _, out _)).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (town == null) { Fail("  FAIL no town of the lord's clan to hand over at"); yield break; }
            foreach (float w in ProofEnter(town)) yield return w;
            var steps = QuestMenuBridges.KeepSteps(town);
            Record($"  the keep door at {town.Name} offers: {string.Join(", ", steps.Select(s => s.Id))}");
            int at = steps.FindIndex(s => s.Id == "quest_revenue");
            Check(at >= 0, $"\"Hand over the revenue\" at the keep door of {town.Name}");
            if (at >= 0) steps[at].Run();
            yield return 2f;
            BridgeVerdict("RevenueFarmingIssue", q, result);
        }

        private static bool RevenueDone(object rv)
        {
            System.Reflection.MethodInfo m = HarmonyLib.AccessTools.Method(rv.GetType(), "GetIsCompleted");
            return m != null && m.Invoke(rv, null) is bool b && b;
        }

        private IEnumerable<float> BridgeGarrison(Action<bool> result)
        {
            QuestBase q = null;
            foreach (float w in BridgeTake("LordNeedsGarrisonTroopsIssue", true, x => q = x)) yield return w;
            if (q == null) yield break;
            Settlement s = QF<Settlement>(q, "_settlement");
            CharacterObject troop = QF<CharacterObject>(q, "_requestedTroopType");
            int n = QF<int>(q, "_requestedTroopAmount");
            if (s == null || troop == null) { Fail($"  FAIL garrison: settlement {s?.Name}, troop {troop?.Name}"); yield break; }
            MobileParty.MainParty.MemberRoster.AddToCounts(troop, n + 2);
            Poke(q, "CalculateTroopAmount");
            Record($"  {n} {troop.Name} for {s.Name}");
            foreach (float w in ProofEnter(s)) yield return w;
            var steps = QuestMenuBridges.KeepSteps(s);
            Record($"  the keep door at {s.Name} offers: {string.Join(", ", steps.Select(x => x.Id))}");
            int at = steps.FindIndex(x => x.Id == "quest_garrison");
            Check(at >= 0, $"\"Talk to the garrison commander\" at the keep door of {s.Name}");
            if (at < 0) yield break;
            steps[at].Run();
            ConversationManager cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 12 && !cm.IsConversationInProgress; i++) yield return 0.5f;
            Check(cm.IsConversationInProgress, $"the commander speaks ({cm.OneToOneConversationCharacter?.Name})");
            foreach (float w in ProofConverse("garrison", null, new[] { "Here are your men", "*go" })) yield return w;
            yield return 1f;
            BridgeVerdict("LordNeedsGarrisonTroopsIssue", q, result);
        }

        private IEnumerable<float> BridgeBoss(Action<bool> result)
        {
            QuestBase q = null;
            foreach (float w in BridgeTake("GangLeaderNeedsToOffloadStolenGoodsIssue", false, x => q = x)) yield return w;
            if (q == null) yield break;
            Settlement hideout = QF<Settlement>(q, "_questHideout");
            foreach (float w in ProofLeave()) yield return w;
            foreach (float w in new Hideouts.AutoTestHideout(_world, Check, Record).WalkIntoCamp(hideout)) yield return w;
            Hideouts.HideoutPresence presence = Hideouts.HideoutPresence.Instance;
            Check(presence?.InsideCamp?.Spot.Settlement == hideout, $"in the quest's camp {hideout?.Name} (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            Hideouts.HideoutPresence.Camp camp = presence?.InsideCamp;
            Agent man = camp?.People.Select(p => p.Agent).FirstOrDefault(a => a != null && a.IsActive());
            string prompt = man != null ? Interaction.InteractionHub.Instance?.Prompt(man) : null;
            Record($"  a man of the camp: {(man != null ? "there" : "none shown")}, prompt \"{prompt}\"");
            bool ran = man != null && prompt != null && prompt.IndexOf("meeting", StringComparison.OrdinalIgnoreCase) >= 0 && Interaction.InteractionHub.Instance.TryInteract(man);
            if (!ran) ran = NativeMenuAction.Run("hideout_place", "talk_to_boss");
            ConversationManager cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 12 && !cm.IsConversationInProgress; i++) yield return 0.5f;
            Check(ran && cm.IsConversationInProgress, $"\"Approach to the meeting point\": the boss speaks ({cm.OneToOneConversationCharacter?.Name}; ran {ran})");
            foreach (float w in ProofConverse("boss", null, new[] { "Here are the denars", "*go" })) yield return w;
            Check(QF<bool>(q, "_playerHasTheGoods"), $"paid: the goods are the player's ({QF<bool>(q, "_isPayingForGoods")})");
            // Leaving the camp: the merchant catches up, the goods given back.
            presence?.LeaveCamp();
            for (int i = 0; i < 16 && !cm.IsConversationInProgress; i++) yield return 0.5f;
            if (cm.IsConversationInProgress) foreach (float w in ProofConverse("merchant", null, new[] { "they are here", "*go" })) yield return w;
            yield return 1f;
            BridgeVerdict("GangLeaderNeedsToOffloadStolenGoodsIssue", q, result);
        }

        // ---------------------------------------------------------------- our own quest lines

        /// <summary>
        /// play:questlines (audit Q15: 56 lines, 98 stages, never run): chains covering every stage kind (fetch, pray, deliver, bring, carry,
        /// clear, hideout), each taken at a notable's talk and played to the giver's pay. At each stage: the quest holds that stage's flows and no
        /// others, no line is offered twice, and once in a line the giver's Discuss answers in the stage's words. A chain's "bring" waits for the giver's talk.
        /// Then a carry line whose target dies: it must end, not sit until its timeout.
        /// </summary>
        private IEnumerable<float> QuestLinesTest()
        {
            ListenForEnds();
            Pin("alive_quest_lines", TurnOn("alive_quest_lines"));   // (questlines_off holds it off)
            BattleSettings.Override("alive_places", "1");
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && s.Notables.Any(n => n.IsAlive));
            if (town == null) { Fail("no town"); yield break; }
            IssuePrep(town.Notables.First(n => n.IsAlive), false);
            string[] kinds = { "fetch", "pray", "deliver", "bring", "carry", "clear", "hideout" };
            var firsts = QuestLineText.All.Where(d => d.First && QuestLines.ChainFeasible(d, town)).ToList();
            Record($"  {QuestLineText.All.Count} stages, {QuestLineText.All.Count(d => d.First)} lines; {firsts.Count} can be set from {town.Name}");
            List<string> ChainKinds(LineDef d) { var l = new List<string>(); for (int g = 0; d != null && g < 8; d = QuestLines.Find(d.Next), g++) l.Add(d.Kind); return l; }
            // As few lines as cover the kinds: most new kinds first.
            var chosen = new List<LineDef>();
            var left = new HashSet<string>(kinds);
            while (left.Count > 0)
            {
                LineDef best = firsts.Except(chosen).OrderByDescending(d => ChainKinds(d).Distinct().Count(left.Contains)).ThenBy(d => ChainKinds(d).Count).FirstOrDefault();
                if (best == null || !ChainKinds(best).Any(left.Contains)) break;
                chosen.Add(best);
                foreach (string k in ChainKinds(best)) left.Remove(k);
            }
            Check(left.Count == 0, $"every stage kind can be set from {town.Name}: chains {string.Join(", ", chosen.Select(d => $"{d.Id} ({string.Join(">", ChainKinds(d))})"))}{(left.Count > 0 ? "; NOT: " + string.Join(", ", left) : "")}");
            foreach (LineDef first in chosen)
            {
                foreach (float w in Settle()) yield return w;
                bool ok = false;
                foreach (float w in Guarded(first.Id, 230f, QuestLineRun(town, first, r => ok = r), why => Fail($"  FAIL LINE {first.Id}: {why}"))) yield return w;
                foreach (QuestBase q in Campaign.Current.QuestManager.Quests.Where(x => x.IsOngoing && x is LineQuest).ToList()) q.CompleteQuestWithCancel();
                foreach (float w in ProofLeave()) yield return w;
            }
            // A target's death.
            foreach (float w in Settle()) yield return w;
            foreach (float w in Guarded("a dead target", 60f, QuestLineDeadTarget(town))) yield return w;
            GoHome();
        }

        private IssueBase NewLineIssue(Settlement town, LineDef first, out Hero giver)
        {
            giver = town.Notables.FirstOrDefault(n => n.IsAlive && n.Issue == null) ?? town.Notables.FirstOrDefault(n => n.IsAlive && n.Issue != null && n.Issue.IsOngoingWithoutQuest);
            if (giver == null) return null;
            if (giver.Issue != null) Campaign.Current.IssueManager.DeactivateIssue(giver.Issue);
            QuestLines.Aim(first, town, out string place, out Hero target);
            var pid = new PotentialIssueData((in PotentialIssueData p, Hero o) => new LineIssue(o, first, place, target), typeof(LineIssue), IssueBase.IssueFrequency.Common);
            Campaign.Current.IssueManager.CreateNewIssue(in pid, giver);
            return giver.Issue;
        }

        private IEnumerable<float> QuestLineRun(Settlement town, LineDef first, Action<bool> result)
        {
            IssueBase issue = NewLineIssue(town, first, out Hero giver);
            if (issue == null) { Fail($"  FAIL LINE {first.Id}: no notable free in {town.Name}"); yield break; }
            Record($"  --- {first.Id}: \"{issue.Title}\" from {giver.Name}");
            string accepted = null;
            foreach (float w in AcceptIssue(issue, false, a => accepted = a)) yield return w;
            LineQuest q = issue.IssueQuest as LineQuest;
            if (q == null || !q.IsOngoing) { Fail($"  FAIL LINE {first.Id}: not accepted ({accepted})"); yield break; }
            Check(accepted == "talk", $"LINE {first.Id} taken at {giver.Name}'s talk ({accepted}): {q.NoteText()}");
            int dupes = 0;
            string dupeText = "";
            Action<List<ConversationSentenceOption>> look = options =>
            {
                foreach (var g in options.GroupBy(o => o.Text?.ToString() ?? "").Where(g => g.Count() > 1)) { dupes++; dupeText = $"\"{g.Key}\" x{g.Count()}"; }
                var reportLike = options.Where(o => ReportWords.Any(w => (o.Text?.ToString() ?? "").IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                if (reportLike.Count > 1) { dupes++; dupeText = $"{reportLike.Count} report lines: {string.Join(" / ", reportLike.Select(o => o.Text))}"; }
            };
            for (int guard = 0; guard < 8 && q.IsOngoing; guard++)
            {
                LineDef d = QuestLines.Find(QF<string>(q, "_def"));
                int stage = q.Stage;
                dupes = 0;
                Record($"  stage {stage + 1}: {d?.Id} [{d?.Kind}]");
                if (d == null) break;
                CheckLineFlows(q, d);
                if (stage == 1)
                {
                    // Once in a line: "About the task you gave me..." still leads somewhere, in this stage's words.
                    string discuss = QuestLines.Fill(d.Discuss, d, giver, QF<string>(q, "_place"), QF<Hero>(q, "_target"), q.RewardGold);
                    _npcSaid.Clear();
                    foreach (float w in ProofVisit(giver)) yield return w;
                    foreach (float w in ProofTalk(giver.CharacterObject, "discuss", look, new[] { "id:hero_task_given" })) yield return w;
                    Check(_npcSaid.Any(s => s.Contains(discuss)), $"LINE {d.Id}: the giver discusses this stage (\"{discuss}\"; said: {string.Join(" / ", _npcSaid)})");
                }
                foreach (float w in QuestLineStage(q, d, giver, look)) yield return w;
                if (dupes > 0 && stage > 0) Check(false, $"LINE {d.Id} stage {stage + 1}: DUPLICATE lines offered ({dupeText}) -- flows of an earlier stage left behind");
                else if (d.Kind == "carry" || d.Kind == "deliver" || d.Kind == "bring" || d.Next == null) Check(dupes == 0, $"LINE {d.Id} stage {stage + 1}: no line offered twice");
                if (!q.IsOngoing || q.Stage != stage) continue;
                Poke(q, "HourlyTick");   // (the hour: a stage met goes on)
                yield return 1f;
                if (!q.IsOngoing || q.Stage != stage) continue;
                Check(false, $"LINE {d.Id} [{d.Kind}]: stuck at stage {stage + 1}: objective met {q.ObjectiveMet()}");
                break;
            }
            bool success = !q.IsOngoing && _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails e) && e == QuestBase.QuestCompleteDetails.Success;
            Check(success, $"LINE {first.Id} played to the end: {(q.IsOngoing ? $"STILL ONGOING at stage {q.Stage + 1}" : _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails e2) ? e2.ToString() : "ended, no event")}");
            result(success);
        }

        /// <summary>What the conversation manager holds for the quest at this stage: its three player lines once each, and one Discuss, this
        /// stage's. (Read from its list: a talk only shows the lines that fit its moment.)</summary>
        private void CheckLineFlows(LineQuest q, LineDef d)
        {
            List<ConversationSentence> all = QF<List<ConversationSentence>>(Campaign.Current.ConversationManager, "_sentences");
            if (all == null) { Check(false, $"LINE {d.Id}: the manager's sentences can't be read"); return; }
            List<ConversationSentence> mine = all.Where(s => s.RelatedObject == q).ToList();
            string discuss = QuestLines.Fill(d.Discuss, d, q.QuestGiver, QF<string>(q, "_place"), QF<Hero>(q, "_target"), q.RewardGold);
            int players = mine.Count(s => s.IsPlayer), discusses = mine.Count(s => !s.IsPlayer && s.Text?.ToString() == discuss);
            Check(players == 3 && discusses == 1, $"LINE {d.Id} stage {q.Stage + 1}: the quest holds {players} player lines (3), {discusses} of this stage's Discuss (1), {mine.Count} sentences in all");
        }

        private static readonly string[] ReportWords = { "I've searched the place", "I've said the words", "I've brought what you asked", "are dealt with", "That hideout is cleared", "I carried your word", "It is done" };

        /// <summary>One stage done as a player would, the hook only bringing the bandits and handing the goods.</summary>
        private IEnumerable<float> QuestLineStage(LineQuest q, LineDef d, Hero giver, Action<List<ConversationSentenceOption>> look)
        {
            Settlement home = giver.CurrentSettlement ?? giver.HomeSettlement;
            Hero target = QF<Hero>(q, "_target");
            ItemObject item = d.Item != null ? MBObjectManager.Instance.GetObject<ItemObject>(d.Item) : null;
            switch (d.Kind)
            {
                case "fetch":
                case "pray":
                {
                    string id = QF<string>(q, "_place");
                    Places.Place pl = Places.All.FirstOrDefault(p => p.Id == id);
                    Check(pl != null, $"LINE {d.Id}: its place \"{id}\" ({pl?.Name})");
                    if (pl == null) yield break;
                    foreach (float w in ProofLeave()) yield return w;
                    _world.MainAgent.TeleportToPosition(Ground(pl.At + new Vec2(pl.Radius + 3f, 0f)));
                    yield return 4f;
                    if (d.Kind == "fetch") { PlacesBehavior.Instance.ForgetForTest(pl.Id); Record($"  searched: \"{Places.Instance.Search(pl)}\""); }
                    else Record($"  prayed: {Places.Instance.Pray(pl)}");
                    Check(q.ObjectiveMet(), $"LINE {d.Id}: the {d.Kind} counts");
                    yield return 1f;
                    break;
                }
                case "bring":
                    GiveItems(item, d.Count);
                    Record($"  {d.Count} {item?.Name} in the party, the player not at {giver.Name}");
                    if (d.Next != null)
                    {
                        // The hour passes the goods by: only the giver's talk takes them, and that goes on to the next stage.
                        int stage = q.Stage, held = MobileParty.MainParty.ItemRoster.GetItemNumber(item);
                        Poke(q, "HourlyTick");
                        yield return 0.5f;
                        Check(q.Stage == stage && MobileParty.MainParty.ItemRoster.GetItemNumber(item) == held, $"LINE {d.Id}: a chain's bring waits for the giver (stage {stage + 1} -> {q.Stage + 1} on the hour; goods {held} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(item)})");
                        foreach (float w in ProofVisit(giver)) yield return w;
                        foreach (float w in ProofTalk(giver.CharacterObject, "hand over", look, new[] { "I've brought what you asked" })) yield return w;
                        Check(q.Stage == stage + 1 && MobileParty.MainParty.ItemRoster.GetItemNumber(item) == held - d.Count, $"LINE {d.Id}: handed to {giver.Name} in a talk (stage {stage + 1} -> {q.Stage + 1}; goods {held} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(item)})");
                        yield break;
                    }
                    break;
                case "deliver":
                    GiveItems(item, d.Count);
                    Check(target != null, $"LINE {d.Id}: goods for {target?.Name} at {target?.CurrentSettlement?.Name}");
                    if (target == null) yield break;
                    foreach (float w in ProofVisit(target)) yield return w;
                    foreach (float w in ProofTalk(target.CharacterObject, "deliver", look, new[] { "I've brought the goods" })) yield return w;
                    yield break;
                case "carry":
                    Check(target != null, $"LINE {d.Id}: word for {target?.Name} at {target?.CurrentSettlement?.Name}");
                    if (target == null) yield break;
                    foreach (float w in ProofVisit(target)) yield return w;
                    foreach (float w in ProofTalk(target.CharacterObject, "carry", look, new[] { "I come with word" })) yield return w;
                    Check(QF<bool>(q, "_spoke") || q.Stage > 0 || !q.IsOngoing, $"LINE {d.Id}: {target.Name} has heard");
                    if (d.Next != null) yield break;
                    break;
                case "clear":
                    foreach (float w in ProofEnter(home)) yield return w;
                    foreach (float w in ProofLeave()) yield return w;
                    for (int i = 0; i < Math.Max(1, d.Count) && !q.ObjectiveMet(); i++)
                    {
                        MobileParty bandits = BringBandits(6);
                        foreach (float w in FightParty(bandits)) yield return w;
                        foreach (float w in Settle()) yield return w;
                    }
                    Check(q.ObjectiveMet(), $"LINE {d.Id}: {d.Count} bands broken near {home?.Name} ({QF<int>(q, "_count")})");
                    break;
                case "hideout":
                {
                    Settlement camp = Settlement.All.Where(s => s.IsHideout && s.Position.Distance(home.Position) < 150f && Hideouts.HideoutPresence.Instance?.Camps.Any(c => c.Spot.Settlement == s) == true)
                        .OrderBy(s => s.Position.Distance(home.Position)).FirstOrDefault();
                    if (camp == null) { Check(false, $"LINE {d.Id}: no placed camp within 150 map units of {home?.Name}"); yield break; }
                    foreach (float w in ProofLeave()) yield return w;
                    foreach (float w in new Hideouts.AutoTestHideout(_world, Check, Record).ClearCamp(camp)) yield return w;
                    Check(q.ObjectiveMet(), $"LINE {d.Id}: the hideout counts ({QF<int>(q, "_count")} of {d.Count})");
                    break;
                }
            }
            // A stage with a Next goes on by itself on the hour; the last is told to the giver.
            if (d.Next != null) yield break;
            Poke(q, "HourlyTick");
            foreach (float w in ProofVisit(giver)) yield return w;
            foreach (float w in ProofTalk(giver.CharacterObject, "report", look, ReportWords)) yield return w;
        }

        private IEnumerable<float> QuestLineDeadTarget(Settlement town)
        {
            LineDef carry = QuestLineText.All.FirstOrDefault(d => d.First && d.Kind == "carry" && QuestLines.ChainFeasible(d, town));
            if (carry == null) { Fail("  FAIL no carry line to set from " + town.Name); yield break; }
            IssueBase issue = NewLineIssue(town, carry, out Hero giver);
            if (issue == null || !issue.StartIssueWithQuest()) { Fail($"  FAIL {carry.Id} not started"); yield break; }
            LineQuest q = issue.IssueQuest as LineQuest;
            Poke(q, "Accepted");
            Hero target = QF<Hero>(q, "_target");
            yield return 1f;
            if (target == null) { Fail($"  FAIL {carry.Id}: no target"); yield break; }
            KillCharacterAction.ApplyByMurder(target, null, false);
            yield return 1f;
            Poke(q, "HourlyTick");
            yield return 1f;
            Check(!q.IsOngoing, $"LINE {carry.Id}: its target {target.Name} dead (alive {target.IsAlive}): the quest ends rather than sit until its timeout ({(q.IsOngoing ? "STILL ONGOING" : _questEnds.TryGetValue(q, out QuestBase.QuestCompleteDetails e) ? e.ToString() : "ended")})");
            if (q.IsOngoing) q.CompleteQuestWithCancel();
        }
    }

    internal static class ProofQuestExtensions
    {
        /// <summary>A quest taken from a vanilla or a mod's issue (not the story's), for cleaning up after a failed case.</summary>
        public static bool IssueQuest(this QuestBase q) => q != null && Campaign.Current.IssueManager.Issues.Values.Any(i => i?.IssueQuest == q);
    }
}
