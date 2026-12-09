using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>Save definer for the arising quests (its own base id; Jobs, Hunting and Naval hold 3_141_000 to 3_143_000). Registered whatever the switch says,
    /// so a save made with it on loads with it off.</summary>
    public class WorldStoryTypeDefiner : SaveableTypeDefiner
    {
        public WorldStoryTypeDefiner() : base(3_146_000) { }

        protected override void DefineClassTypes()
        {
            AddClassDefinition(typeof(ArisingIssue), 1);
            AddClassDefinition(typeof(ArisingQuest), 2);
        }
    }

    /// <summary>
    /// A job the world made, on a notable until someone takes it. Its facts are one JSON string (<see cref="QuestCase"/>), so a dead or vanished person is a fact to react to.
    /// It stays alive only while the matter does; with the switch off it goes at the native daily check.
    /// </summary>
    public class ArisingIssue : JobIssueBase
    {
        [SaveableField(10)] private string _case;

        private QuestCase _c;
        internal QuestCase Case => _c ?? (_c = JsonConvert.DeserializeObject<QuestCase>(_case ?? "{}"));

        public ArisingIssue(Hero owner, QuestCase c, float days) : base(owner, CampaignTime.DaysFromNow(days))
        {
            _c = c;
            _case = JsonConvert.SerializeObject(c);
        }

        private TextObject Say(string key) => ArisingTemplates.Say(Case.Template + "." + key, Case);

        protected override int RewardGold => Case.Gold;
        public override TextObject Title => Say("title");
        public override TextObject Description => Say("desc");
        public override TextObject IssueBriefByIssueGiver => Say("brief");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => Say("explain");

        public override bool IssueStayAliveConditions()
        {
            if (!WorldStoryBehavior.On || IssueOwner == null || !IssueOwner.IsAlive || IssueOwner.CurrentSettlement == null) return false;
            QuestCase c = Case;
            if (c.Target != null && Hero.Find(c.Target)?.IsAlive != true && ArisingTemplates.Successor(c.There, c.Target) == null) return false;
            return ArisingTemplates.StillMatters(c.Template, c.Subject, c.Realm, c.Party, c.Contest, 0, out _);
        }

        protected override QuestBase GenerateIssueQuest(string questId) => new ArisingQuest(questId, IssueOwner, CampaignTime.DaysFromNow(Case.Days), RewardGold, JsonConvert.SerializeObject(Case));
    }

    /// <summary>
    /// A job someone took. Everything that can change under it is checked each hour in <see cref="Reconcile"/>: the matter settled, the person asked for dead, the town under a new lord. Each has an
    /// answer and none leaves the quest stuck; the existing quest lines (Alive/QuestLines) have none of this. Nothing here fails the player for what the world did.
    /// </summary>
    public class ArisingQuest : JobQuestBase
    {
        [SaveableField(10)] private string _case;

        private QuestCase _c;

        /// <summary>A host is counted from this near (map units: a kilometre on the 1x map).</summary>
        public const float CountingRange = 20f;

        /// <summary>This session: what happened to quests (tests and logs).</summary>
        public static int Finished, MovedOn, Recast;
        public static string LastEnd = "";

        internal QuestCase Case => _c ?? (_c = JsonConvert.DeserializeObject<QuestCase>(_case ?? "{}"));
        private void Keep() => _case = JsonConvert.SerializeObject(_c);
        private TextObject Say(string key) => ArisingTemplates.Say((key.Contains('.') ? "" : Case.Template + ".") + key, Case);

        public ArisingQuest(string id, Hero giver, CampaignTime duration, int gold, string json) : base(id, giver, duration, gold)
        {
            _case = json;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public override TextObject Title => Say("title");
        protected override TextObject StartLog => Say("log_start");

        private Hero Target => Case.Target != null ? Hero.Find(Case.Target) : null;
        private Hero ReportTo => Case.ReportTo != null ? Hero.Find(Case.ReportTo) : QuestGiver;
        private Hero Other => Case.Other != null ? Hero.Find(Case.Other) : null;

        /// <summary>The note in the quest scroll (QuestScribe).</summary>
        internal string NoteText()
        {
            QuestCase c = Case;
            if (c.Template == ArisingTemplates.Muster && c.Stage >= 1) return Say("note_seen").ToString();
            if ((c.Template == ArisingTemplates.Witness || c.Template == ArisingTemplates.Birth) && c.Stage >= 1) return Say("note_told").ToString();
            if (c.Template == ArisingTemplates.Hunt && c.Stage >= 1) return Say("note_told").ToString();
            string note = Say("note").ToString();
            return c.Lead != null && c.Stage == 0 ? note + " " + Say("any.lead") : note;   // (phase 2: the stretch the band holds)
        }

        /// <summary>R-126: a hunt hears of its band's fights (the player's win over it is the deed). Registered again on each rebuild, once.</summary>
        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            if (Case.Template != ArisingTemplates.Hunt) return;
            CampaignEvents.MapEventEnded.ClearListeners(this);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnBattleEnded);
        }

        private void OnBattleEnded(TaleWorlds.CampaignSystem.MapEvents.MapEvent e)
        {
            try
            {
                QuestCase c = Case;
                if (!IsOngoing || c.Stage >= 1 || e == null || !e.IsPlayerMapEvent || !e.HasWinner || e.WinningSide != e.PlayerSide) return;
                foreach (TaleWorlds.CampaignSystem.MapEvents.MapEventParty p in e.GetMapEventSide(e.DefeatedSide)?.Parties ?? Enumerable.Empty<TaleWorlds.CampaignSystem.MapEvents.MapEventParty>())
                {
                    if (p?.Party?.MobileParty?.StringId != c.Party) continue;
                    c.Stage = 1;
                    Keep();
                    AddLog(Say("beaten"));   // (no rebuild here: the lines read the stage when asked, and a listener mustn't re-register itself)
                    Log.Info($"world quests: the player beat the band {c.Party} of the hunt for {c.SubjectName}");
                    return;
                }
            }
            catch (Exception x)
            {
                Log.Info($"world quests: a hunt's battle: {x.GetType().Name}: {x.Message}");
            }
        }

        protected override void SetDialogs()
        {
            QuestCase c = Case;
            SetOfferAndDiscuss(Say("accepted").ToString(), Say("discuss").ToString());
            ConversationManager cm = Campaign.Current.ConversationManager;
            switch (c.Template)
            {
                case ArisingTemplates.Letter:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_deliver")).Condition(() => IsOngoing && Hero.OneToOneConversationHero == Target)
                        .NpcLine(Say("n_deliver")).Consequence(LetterDelivered).CloseDialog(), this);
                    if (c.Other != null)
                    {
                        cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 124)
                            .PlayerLine(Say("p_other")).Condition(() => IsOngoing && Hero.OneToOneConversationHero == Other)
                            .NpcLine(Say("n_other")).Consequence(LetterSold).CloseDialog(), this);
                    }
                    break;
                case ArisingTemplates.Grain:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_deliver")).Condition(() => IsOngoing && Hero.OneToOneConversationHero == ReportTo && HaveGrain())
                        .NpcLine(Say("n_deliver")).Consequence(GrainDelivered).CloseDialog(), this);
                    break;
                case ArisingTemplates.Muster:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_report")).Condition(() => IsOngoing && Case.Stage >= 1 && Hero.OneToOneConversationHero == ReportTo)
                        .NpcLine(Say("n_report")).Consequence(MusterReported).CloseDialog(), this);
                    break;
                case ArisingTemplates.Birth:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_ask")).Condition(() => IsOngoing && Case.Stage == 0 && Hero.OneToOneConversationHero == Target)
                        .NpcLine(Say("n_ask")).Consequence(WitnessTold).CloseDialog(), this);
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_true")).Condition(() => IsOngoing && Case.Stage >= 1 && Hero.OneToOneConversationHero == ReportTo)
                        .NpcLine(Say("n_true")).Consequence(BirthTrue).CloseDialog(), this);
                    if (c.Other != null)
                    {
                        cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 124)
                            .PlayerLine(Say("p_false")).Condition(() => IsOngoing && Case.Stage >= 1 && Hero.OneToOneConversationHero == Other)
                            .NpcLine(Say("n_false")).Consequence(BirthFalse).CloseDialog(), this);
                    }
                    break;
                case ArisingTemplates.Witness:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_ask")).Condition(() => IsOngoing && Case.Stage == 0 && Hero.OneToOneConversationHero == Target)
                        .NpcLine(Say("n_ask")).Consequence(WitnessTold).CloseDialog(), this);
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_report")).Condition(() => IsOngoing && Case.Stage >= 1 && Hero.OneToOneConversationHero == ReportTo)
                        .NpcLine(Say("n_report")).Consequence(WitnessReported).CloseDialog(), this);
                    break;
                case ArisingTemplates.Recover:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_deliver")).Condition(() => IsOngoing && Hero.OneToOneConversationHero == ReportTo && HaveItem(Case.Item, Case.Amount))
                        .NpcLine(Say("n_deliver")).Consequence(RecoverDelivered).CloseDialog(), this);
                    break;
                case ArisingTemplates.Relief:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_deliver")).Condition(() => IsOngoing && Hero.OneToOneConversationHero == ReportTo && HaveItem(ArisingTemplates.GrainId, Case.Amount))
                        .NpcLine(Say("n_deliver")).Consequence(ReliefDelivered).CloseDialog(), this);
                    break;
                case ArisingTemplates.Warn:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_warn")).Condition(() => IsOngoing && Hero.OneToOneConversationHero == Target)
                        .NpcLine(Say("n_warn")).Consequence(WarnDelivered).CloseDialog(), this);
                    break;
                case ArisingTemplates.Hunt:
                    cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                        .PlayerLine(Say("p_report")).Condition(() => IsOngoing && Case.Stage == 1 && Hero.OneToOneConversationHero == ReportTo)
                        .NpcLine(Say("n_report")).Consequence(HuntReported).CloseDialog(), this);
                    if (c.Camp != null)
                    {
                        cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                            .PlayerLine(Say("p_ask")).Condition(() => IsOngoing && Case.Stage == 0 && Hero.OneToOneConversationHero == Target)
                            .NpcLine(Say("n_ask")).Consequence(CampFound).CloseDialog(), this);
                        cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 124)
                            .PlayerLine(Say("p_found")).Condition(() => IsOngoing && Case.Stage == 2 && Hero.OneToOneConversationHero == ReportTo)
                            .NpcLine(Say("n_found")).Consequence(CampReported).CloseDialog(), this);
                    }
                    break;
            }
        }

        /// <summary>The words change with who is asked for: the old ones go first, so nobody is offered a stale line.</summary>
        private void Rebuild()
        {
            Campaign.Current.ConversationManager.RemoveRelatedLines(this);
            SetDialogs();
            InitializeQuestOnCreation();
        }

        protected override void HourlyTick()
        {
            if (!IsOngoing) return;
            if (!WorldStoryBehavior.On)
            {
                CompleteQuestWithCancel(ArisingTemplates.Say("any.off", Case));   // (the switch off, a save with the quest in it: it closes itself and nothing asks for it)
                return;
            }
            try { Reconcile(); }
            catch (Exception e) { Log.Info($"world story: quest {StringId}: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>What has changed under the quest since last time. Public for the tests, which change the world and call it.</summary>
        internal void Reconcile()
        {
            QuestCase c = Case;
            if (!ArisingTemplates.StillMatters(c.Template, c.Subject, c.Realm, c.Party, c.Contest, c.Stage, out string why)) { EndMovedOn(why); return; }
            if (c.Target != null && c.Stage == 0 && Target?.IsAlive != true)
            {
                Hero next = ArisingTemplates.Successor(c.There, c.Target);
                if (next == null) { EndMovedOn(c.Template + ".target_gone"); return; }
                string was = c.TargetName;
                ArisingTemplates.SetTarget(c, next);
                Keep();
                Recast++;
                AddLog(new TextObject("{=cwe_ws_any_recast}{WAS} is dead. {T} at {THERE} is the one to see now.").SetTextVariable("WAS", was ?? "").SetTextVariable("T", c.TargetName ?? "").SetTextVariable("THERE", c.ThereName ?? ""));
                Rebuild();
                Log.Info($"world story: {c.Template}: {was} is dead, {c.TargetName} takes the place");
            }
            if (ReportTo?.IsAlive != true)
            {
                Settlement home = ReportTo?.HomeSettlement ?? QuestGiver?.HomeSettlement;
                Hero next = ArisingTemplates.Successor(home?.StringId, c.ReportTo);
                if (next == null) { EndMovedOn("any.giver_gone"); return; }
                c.ReportTo = next.StringId;
                c.ReportToName = next.Name?.ToString();
                Keep();
                Recast++;
                AddLog(new TextObject("{=cwe_ws_any_new_giver}The one who sent you is dead. {T} has taken on their affairs at {THERE}.").SetTextVariable("T", c.ReportToName ?? "").SetTextVariable("THERE", home?.Name?.ToString() ?? ""));
                Rebuild();
            }
            Settlement at = ReportTo?.CurrentSettlement ?? ReportTo?.HomeSettlement;
            string owner = at?.OwnerClan?.StringId;
            if (owner != null && c.OwnerSeen != null && owner != c.OwnerSeen)
            {
                c.OwnerSeen = owner;
                Keep();
                AddLog(ArisingTemplates.Say("any.owner", c));
            }
            if (c.Template == ArisingTemplates.Muster && c.Stage == 0) LookForTheHost(c);
        }

        private void LookForTheHost(QuestCase c)
        {
            Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == c.Realm);
            Army army = k?.Armies.FirstOrDefault(a => a.LeaderParty?.StringId == c.Party);
            if (army?.LeaderParty == null || MobileParty.MainParty == null) return;
            if ((army.LeaderParty.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length > CountingRange) return;
            c.Stage = 1;
            c.Amount = (army.TotalManCount + 25) / 50 * 50;
            Keep();
            AddLog(Say("seen"));
            Rebuild();
        }

        private bool HaveGrain()
        {
            ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>(ArisingTemplates.GrainId);
            return grain != null && MobileParty.MainParty.ItemRoster.GetItemNumber(grain) >= Case.Amount;
        }

        /// <summary>The world goes on: no blame, and no pay.</summary>
        private void EndMovedOn(string why)
        {
            MovedOn++;
            TextObject text = ArisingTemplates.Say(why, Case);
            LastEnd = text.ToString();
            Log.Info($"world story: a job moved on: {LastEnd}");
            CompleteQuestWithCancel(text);
        }

        private void Done(string doneKey, string chronKey, int gold, int relation)
        {
            QuestCase c = Case;
            if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold, false);
            if (relation != 0 && ReportTo?.IsAlive == true) ChangeRelationAction.ApplyPlayerRelation(ReportTo, relation, false, true);
            AddLog(Say(doneKey));
            Finished++;
            LastEnd = Say(doneKey).ToString();
            Log.Info($"world story: a job done: {LastEnd} ({gold} denars)");
            Deed(c, chronKey);
            CompleteQuestWithSuccess();
        }

        /// <summary>What it came to, as a small line in the chronicle: the player is one person in it.</summary>
        private void Deed(QuestCase c, string key)
        {
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            if (story == null) return;
            Vec2 at = MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Zero;
            story.Emit(new WorldEvent(WorldEventKind.PlayerDeed, 1) { Detail = Say(key).ToString(), Source = "player", Kingdom = c.Realm, KingdomName = c.RealmName, Settlement = c.Subject, SettlementName = c.SubjectName }.At(at));
        }

        /// <summary>The contest's challenger gains or loses a little with the lord of the place the letter went to: what lords read when they choose a side.</summary>
        private void Nudge(int amount)
        {
            QuestCase c = Case;
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            if (story == null || c.Contest == null) return;
            Contest contest = story.Politics.Contests().FirstOrDefault(x => x.Id == c.Contest);
            Hero lord = Settlement.Find(c.There ?? "")?.OwnerClan?.Leader;
            if (contest != null && lord != null) story.Politics.Nudge(contest, lord, amount);
        }

        internal void LetterDelivered()
        {
            Nudge(5);
            if (Target != null) ChangeRelationAction.ApplyPlayerRelation(Target, 1, false, true);
            Done("done", "chron_done", RewardGold, 3);
        }

        /// <summary>Sold to someone else in the sender's own town: more money and a worse name, and the letter never arrives.</summary>
        internal void LetterSold()
        {
            Nudge(-5);
            if (ReportTo?.IsAlive == true) ChangeRelationAction.ApplyPlayerRelation(ReportTo, -15, false, true);
            if (Other?.IsAlive == true) ChangeRelationAction.ApplyPlayerRelation(Other, 5, false, true);
            Done("betrayed", "chron_betrayed", RewardGold * 2, 0);
        }

        internal void GrainDelivered()
        {
            QuestCase c = Case;
            ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>(ArisingTemplates.GrainId);
            if (grain != null) MobileParty.MainParty.ItemRoster.AddToCounts(grain, -c.Amount);
            Town town = Settlement.Find(c.Subject ?? "")?.Town;
            if (town != null)
            {
                town.FoodStocks += c.Amount;
                town.Loyalty += 2f;
            }
            Done("done", "chron_done", RewardGold, 5);
        }

        internal void MusterReported() => Done("done", "chron_done", RewardGold, 3);

        internal void WitnessTold()
        {
            Case.Stage = 1;
            Keep();
            AddLog(Say("told"));
        }

        internal void WitnessReported() => Done("done", "chron_done", RewardGold, 3);

        /// <summary>The claim's standing moves a little with what the player said was so: its strength, and how soon it comes out.</summary>
        private void Proof(float strength, int ripeness)
        {
            StoryData d = WorldStoryBehavior.Instance?.Data;
            Claim claim = d?.Claims.FirstOrDefault(x => x.ContestId == Case.Contest);
            if (claim == null) return;
            claim.Strength = Math.Max(0.05f, Math.Min(1f, claim.Strength + strength));
            claim.Ripeness = Math.Max(0f, Math.Min(100f, claim.Ripeness + ripeness));
            claim.PlayerBacking += Math.Sign(ripeness);
        }

        internal void BirthTrue()
        {
            Proof(0.15f, 10);
            Done("done", "chron_done", RewardGold, 3);
        }

        internal void BirthFalse()
        {
            Proof(-0.15f, -10);
            if (ReportTo?.IsAlive == true) ChangeRelationAction.ApplyPlayerRelation(ReportTo, -5, false, true);
            Done("sold", "chron_sold", RewardGold, 0);
        }

        // ---------------------------------------------------------------- R-126's shells (world_quests)

        private bool HaveItem(string id, int n)
        {
            ItemObject item = id == null ? null : MBObjectManager.Instance.GetObject<ItemObject>(id);
            return item != null && MobileParty.MainParty.ItemRoster.GetItemNumber(item) >= n;
        }

        private void HandOver(string id, int n)
        {
            ItemObject item = id == null ? null : MBObjectManager.Instance.GetObject<ItemObject>(id);
            if (item != null) MobileParty.MainParty.ItemRoster.AddToCounts(item, -n);
        }

        /// <summary>The goods are back with the village they were taken from.</summary>
        internal void RecoverDelivered()
        {
            HandOver(Case.Item, Case.Amount);
            Done("done", "chron_done", RewardGold, 4);
        }

        /// <summary>Grain for a burned village: paid at cost, remembered for the rest.</summary>
        internal void ReliefDelivered()
        {
            HandOver(ArisingTemplates.GrainId, Case.Amount);
            Done("done", "chron_done", RewardGold, 6);
        }

        /// <summary>The next place had word in time.</summary>
        internal void WarnDelivered()
        {
            if (Target?.IsAlive == true) ChangeRelationAction.ApplyPlayerRelation(Target, 3, false, true);
            Done("done", "chron_done", RewardGold, 2);
        }

        /// <summary>The band is broken.</summary>
        internal void HuntReported() => Done("done", "chron_done", RewardGold, 4);

        /// <summary>Someone who saw which way they went shows where the band holes up: the camp is on the player's map (native's own spotting,
        /// HideoutCampaignBehavior: Settlement.IsVisible).</summary>
        internal void CampFound()
        {
            QuestCase c = Case;
            Settlement camp = Settlement.Find(c.Camp ?? "");
            if (camp != null && camp.IsHideout && !camp.IsVisible) camp.IsVisible = true;
            c.Stage = 2;
            Keep();
            AddLog(Say("told"));
            Log.Info($"world quests: the hunt for {c.SubjectName}: the band's camp {c.Camp} shown");
        }

        /// <summary>Knowing where they hole up is worth half.</summary>
        internal void CampReported() => Done("done_found", "chron_camp", RewardGold / 2, 2);

        protected override void OnTimedOut() => Log.Info($"world story: {Case.Template} ran out of time; the matter went on without the player");

        /// <summary>Tests: the host seen, as if ridden near it.</summary>
        internal void TestSeeHost(int men)
        {
            Case.Stage = 1;
            Case.Amount = men;
            Keep();
            AddLog(Say("seen"));
            Rebuild();
        }
    }
}
