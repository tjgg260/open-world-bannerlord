using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.SaveSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Odd jobs (ALIVE_WORLD.md section 3, foundation A3), behind battle_settings alive_jobs: short physical contracts
    /// written the native way (decision 3, the recommended option), so they live in the quest scroll, the native issue
    /// line ("I heard you may need some help...") and saves. Each is an IssueBase + QuestBase pair offered through
    /// CampaignEvents.OnCheckForIssueEvent and saved through <see cref="JobsTypeDefiner"/> (its own base id). Wave 2's
    /// first cut:
    /// <list type="bullet">
    /// <item><b>Courier</b> (a town's merchant): a sealed letter to a notable in another town, handed over in a talk.
    /// 20 + 1 for every 5 map units; late, the job times out.</item>
    /// <item><b>Bandit clearing</b> (a town's notable, when bandits roam within 5 km): beat 2 bandit parties near the
    /// town within 7 days; 100 + 50 a band.</item>
    /// <item><b>Gate duty</b> (a town's notable, for the gate captain): stand a 4-hour shift within 40 m of the town's gate;
    /// walking off it fails; 30 and relation +1.</item>
    /// <item><b>Caravan escort</b> (a merchant whose caravan is in town): keep within 300 m of the caravan until it reaches
    /// its next town; more than 2 hours away, or the caravan lost, fails it (relation -3); 50 + 4 a road km.</item>
    /// </list>
    /// Pay is scaled by the town's prosperity (x 0.7-1.5). Hunting contracts wait for the wildlife layer and bounties for
    /// the yield rule (not on main). Notice boards (<see cref="NoticeBoards"/>) advertise these and native issues.
    /// </summary>
    public sealed class JobsBehavior : CampaignBehaviorBase
    {
        public static float PayScale(Settlement s) => MathF.Clamp(0.7f + (s?.Town?.Prosperity ?? 3000f) / 10000f, 0.7f, 1.5f);

        public override void RegisterEvents()
        {
            CampaignEvents.OnCheckForIssueEvent.AddNonSerializedListener(this, OnCheckForIssue);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnCheckForIssue(Hero hero) => OffersFor(hero, Offer);

        /// <summary>What a notable offers by his own check (native's OnCheckForIssue), handed to <paramref name="offer"/>: the event
        /// offers it to native's issue manager; play:jobs reads it, so jobs_off fails when alive_jobs is off.</summary>
        internal static void OffersFor(Hero hero, Action<Hero, Type, bool> offer)
        {
            if (!BattleSettings.AliveJobs || hero == null || !hero.IsNotable || hero.CurrentSettlement?.IsTown != true) return;
            Settlement town = hero.CurrentSettlement;
            // One kind a notable, by what he is and what is true about the town.
            if (hero.IsMerchant && CaravanIn(town) != null) offer(hero, typeof(EscortJobIssue), true);
            else if (hero.IsMerchant) offer(hero, typeof(CourierJobIssue), CourierTarget(hero) != null);
            else if (hero.IsGangLeader || hero.IsArtisan)
            {
                bool bandits = BanditsNear(town, 100f) > 0;
                // alive_jobs_gate_share: a craftsman vouches for the gate captain whether or not bandits roam. Without it the shift
                // (and its travellers, GateTraffic) is offered only with no band within 5 km of the town, which is next to never.
                if (BattleSettings.AliveJobsGateShare && hero.IsArtisan && !RefusedUntil.IsFuture) offer(hero, typeof(GateDutyJobIssue), true);
                else if (bandits && BattleSettings.AliveJobsBounty && hero.IsGangLeader && BountyTarget(town) != null && (hero.StringId.GetHashCode() & 1) == 0) offer(hero, typeof(BountyJobIssue), true);
                else if (!bandits && RefusedUntil.IsFuture) { }   // (a gate captain who caught you being lax won't have you back for a week)
                else offer(hero, bandits ? typeof(BanditsJobIssue) : typeof(GateDutyJobIssue), true);
            }
        }

        private static void Offer(Hero hero, Type type, bool ok)
        {
            if (ok) Campaign.Current.IssueManager.AddPotentialIssueData(hero, new PotentialIssueData(Create, type, IssueBase.IssueFrequency.Common));
            else Campaign.Current.IssueManager.AddPotentialIssueData(hero, new PotentialIssueData(type, IssueBase.IssueFrequency.Common));
        }

        private static IssueBase Create(in PotentialIssueData pid, Hero owner)
        {
            if (pid.IssueType == typeof(CourierJobIssue)) return new CourierJobIssue(owner, CourierTarget(owner));
            if (pid.IssueType == typeof(BanditsJobIssue)) return new BanditsJobIssue(owner);
            if (pid.IssueType == typeof(GateDutyJobIssue)) return new GateDutyJobIssue(owner);
            if (pid.IssueType == typeof(BountyJobIssue)) return new BountyJobIssue(owner, BountyTarget(owner.CurrentSettlement));
            if (pid.IssueType == typeof(EscortJobIssue)) return new EscortJobIssue(owner, CaravanIn(owner.CurrentSettlement));
            return null;
        }

        /// <summary>Tests (and boards): a job of a kind given to a notable now, whatever the daily roll.</summary>
        public static IssueBase CreateForTest(Hero owner, Type type)
        {
            var pid = new PotentialIssueData(Create, type, IssueBase.IssueFrequency.Common);
            Campaign.Current.IssueManager.CreateNewIssue(in pid, owner);
            return owner.Issue;
        }

        public static Hero CourierTarget(Hero giver)
        {
            Settlement home = giver.CurrentSettlement;
            if (home == null) return null;
            Vec2 h = home.Position.ToVec2();
            return Town.AllTowns.Select(t => t.Settlement).Where(s => s != home && s.MapFaction != null && !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction))
                .Select(s => (s, d: (s.Position.ToVec2() - h).Length)).Where(x => x.d > 30f && x.d < 160f).OrderBy(x => x.d)
                .Select(x => x.s.Notables.FirstOrDefault(n => n.IsMerchant) ?? x.s.Notables.FirstOrDefault()).FirstOrDefault(n => n != null);
        }

        /// <summary>Gate duty is refused to the player until this time (a lax shift found out).</summary>
        public static CampaignTime RefusedUntil = CampaignTime.Never;

        /// <summary>The caravan an ongoing escort job guards, or null.</summary>
        public static MobileParty EscortedCaravan() =>
            Campaign.Current?.QuestManager?.Quests.OfType<EscortJobQuest>().FirstOrDefault(q => q.IsOngoing)?.Caravan;

        /// <summary>The bandit band a bounty would name: the biggest ordinary band within 150 map units of the town.</summary>
        public static MobileParty BountyTarget(Settlement town) =>
            town == null ? null : MobileParty.All.Where(p => p.IsActive && p.IsBandit && !p.IsBanditBossParty && p.MapEvent == null && p.MemberRoster.TotalHealthyCount >= 8 &&
                                                            (p.Position.ToVec2() - town.Position.ToVec2()).Length < 150f)
                .OrderByDescending(p => p.MemberRoster.TotalHealthyCount).FirstOrDefault();

        public static MobileParty CaravanIn(Settlement town) =>
            town == null ? null : MobileParty.All.FirstOrDefault(p => p.IsActive && p.IsCaravan && p.CurrentSettlement == town && p.TargetSettlement != null && p.TargetSettlement != town);

        public static int BanditsNear(Settlement town, float units) =>
            MobileParty.All.Count(p => p.IsActive && p.IsBandit && (p.Position.ToVec2() - town.Position.ToVec2()).Length < units);

        internal static Vec2 Scene(Vec2 map) => LivingWorld.MapToScene(map);

        private static Mission _gatesFor;
        private static readonly Dictionary<Settlement, Vec2> Gates = new Dictionary<Settlement, Vec2>();

        /// <summary>A settlement's gate in the world. With alive_real_gate, the world's own gate (native_settlements, as
        /// SettlementPresence has it); otherwise, and where the world has none, the campaign's GatePosition: in the shipped world that
        /// stands 112 m outside Sargot's real gate, so gate duty's post, the notice board and the contest field were set out there
        /// (the relay's audit, 11-12).</summary>
        public static Vec2 GateIn(Settlement s)
        {
            if (s == null) return Vec2.Invalid;
            if (BattleSettings.AliveRealGate)
            {
                if (_gatesFor != Mission.Current) { Gates.Clear(); _gatesFor = Mission.Current; }
                if (Gates.TryGetValue(s, out Vec2 g)) return g;
                Settlements.SettlementPresence p = Settlements.SettlementPresence.Instance;
                if (p != null && p.GateOf(s, out _, out Vec2 own) && own.IsValid) { Gates[s] = own; return own; }
            }
            return Scene(s.GatePosition.ToVec2());
        }
    }

    /// <summary>Save definer for the jobs (its own base id; native's are in the 450000-590000 range).</summary>
    public class JobsTypeDefiner : SaveableTypeDefiner
    {
        public JobsTypeDefiner() : base(3_141_000) { }

        protected override void DefineClassTypes()
        {
            AddClassDefinition(typeof(CourierJobIssue), 1);
            AddClassDefinition(typeof(CourierJobQuest), 2);
            AddClassDefinition(typeof(BanditsJobIssue), 3);
            AddClassDefinition(typeof(BanditsJobQuest), 4);
            AddClassDefinition(typeof(GateDutyJobIssue), 5);
            AddClassDefinition(typeof(GateDutyJobQuest), 6);
            AddClassDefinition(typeof(EscortJobIssue), 7);
            AddClassDefinition(typeof(EscortJobQuest), 8);
            AddClassDefinition(typeof(BountyJobIssue), 9);
            AddClassDefinition(typeof(BountyJobQuest), 10);
            AddClassDefinition(typeof(LineIssue), 11);
            AddClassDefinition(typeof(LineQuest), 12);
            AddClassDefinition(typeof(TaleQuest), 13);
        }
    }

    // ==================================================================== shared

    /// <summary>What every job issue says the same way (no alternative or lord solution: jobs are done in person).</summary>
    public abstract class JobIssueBase : IssueBase
    {
        protected JobIssueBase(Hero owner, CampaignTime duration) : base(owner, duration) { }

        public override bool IsThereAlternativeSolution => false;
        public override bool IsThereLordSolution => false;
        public override TextObject IssueAcceptByPlayer => new TextObject("{=cwe_job_accept}What's the work?");
        public override TextObject IssueQuestSolutionAcceptByPlayer => new TextObject("{=cwe_job_take}I'll do it.");
        public override IssueFrequency GetFrequency() => IssueFrequency.Common;
        protected override void OnGameLoad() { }
        protected override void HourlyTick() { }
        protected override void CompleteIssueWithTimedOutConsequences() { }

        protected override bool CanPlayerTakeQuestConditions(Hero issueGiver, out PreconditionFlags flags, out Hero relationHero, out SkillObject skill, out int requiredGold)
        {
            relationHero = null;
            skill = null;
            requiredGold = 0;
            flags = PreconditionFlags.None;
            if (issueGiver.GetRelationWithPlayer() < -10f) { flags |= PreconditionFlags.Relation; relationHero = issueGiver; }
            if (issueGiver.MapFaction != null && issueGiver.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) flags |= PreconditionFlags.AtWar;
            return flags == PreconditionFlags.None;
        }

        public override bool IssueStayAliveConditions() => BattleSettings.AliveJobs && IssueOwner?.CurrentSettlement != null;

        protected Settlement Town => IssueOwner?.CurrentSettlement ?? IssueOwner?.HomeSettlement;
    }

    public abstract class JobQuestBase : QuestBase
    {
        protected JobQuestBase(string id, Hero giver, CampaignTime duration, int gold) : base(id, giver, duration, gold) { }

        public override bool IsRemainingTimeHidden => false;

        protected void SetOfferAndDiscuss(string accepted, string discuss)
        {
            OfferDialogFlow = DialogFlow.CreateDialogFlow("issue_classic_quest_start").NpcLine(new TextObject("{=!}" + accepted))
                .Condition(() => Hero.OneToOneConversationHero == QuestGiver).Consequence(Accepted).CloseDialog();
            DiscussDialogFlow = DialogFlow.CreateDialogFlow("quest_discuss").NpcLine(new TextObject("{=!}" + discuss))
                .Condition(() => Hero.OneToOneConversationHero == QuestGiver).CloseDialog();
        }

        private void Accepted()
        {
            StartQuest();
            AddLog(StartLog);
            try { OnTaken(); } catch (Exception e) { Log.Info($"jobs: {GetType().Name} taken, its start step failed: {e.Message}"); }
            Log.Info($"jobs: {GetType().Name} taken from {QuestGiver?.Name}: {StartLog}");
        }

        protected abstract TextObject StartLog { get; }

        /// <summary>A job's own first step once it is taken (nothing by default).</summary>
        protected virtual void OnTaken() { }

        protected void Pay(string how)
        {
            if (RewardGold > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, RewardGold, false);
            AddLog(new TextObject("{=!}" + how));
            Log.Info($"jobs: {GetType().Name} done: {how} ({RewardGold} denars)");
            JobsLog.Done++;
            JobsLog.Last = how;
            CompleteQuestWithSuccess();
        }

        protected void Failed(string why, int relation = 0)
        {
            if (relation != 0 && QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, relation, false, true);
            Log.Info($"jobs: {GetType().Name} failed: {why}");
            JobsLog.Failed++;
            JobsLog.Last = why;
            CompleteQuestWithFail(new TextObject("{=!}" + why));
        }

        protected override void InitializeQuestOnGameLoad() => SetDialogs();
    }

    /// <summary>What the jobs did this session (tests and logs).</summary>
    public static class JobsLog
    {
        public static int Done, Failed;
        public static string Last = "";
    }

    // ==================================================================== courier

    public class CourierJobIssue : JobIssueBase
    {
        [SaveableField(10)] private Hero _target;
        [SaveableField(20)] private bool _urgent;

        public CourierJobIssue(Hero owner, Hero target) : base(owner, CampaignTime.DaysFromNow(10f))
        {
            _target = target;
            _urgent = BattleSettings.AliveJobsCourierSeal && MBRandom.RandomFloat < 0.25f;
        }

        private float Units => _target?.CurrentSettlement != null && Town != null ? (_target.CurrentSettlement.Position.ToVec2() - Town.Position.ToVec2()).Length : 60f;
        protected override int RewardGold => (int)((20 + Units / 5f) * JobsBehavior.PayScale(Town) * (_urgent ? 2f : 1f));

        public override TextObject Title => new TextObject(_urgent ? "{=!}A letter to carry, in haste" : "{=!}A letter to carry");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} needs a sealed letter carried to {_target?.Name} in {_target?.CurrentSettlement?.Name}.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}I have a letter that must reach {_target?.Name} in {_target?.CurrentSettlement?.Name}, sealed and by a hand I can trust. The riders want a fortune.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Put it in {_target?.Name}'s hand, nobody else's. {RewardGold} denars when it's there.");

        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && _target != null && _target.IsAlive;

        protected override QuestBase GenerateIssueQuest(string questId) =>
            new CourierJobQuest(questId, IssueOwner, CampaignTime.DaysFromNow(_urgent ? Math.Max(1f, Units * 0.05f / 10f * 2f) : Math.Max(2f, Units * 0.05f / 6f * 2f)), RewardGold, _target, _urgent);
    }

    public class CourierJobQuest : JobQuestBase
    {
        [SaveableField(10)] private Hero _target;
        [SaveableField(20)] private bool _urgent;

        public CourierJobQuest(string id, Hero giver, CampaignTime duration, int gold, Hero target, bool urgent = false) : base(id, giver, duration, gold)
        {
            _target = target;
            _urgent = urgent;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public Hero Target => _target;
        public bool Urgent => _urgent;

        /// <summary>alive_jobs_courier_ring (the relay's audit, things_to_do row 11): the receiver's town tracked by the quest, so the map's
        /// quest ring (quest_map_rings draws only tracked objects) shows where the letter goes; before, the player found the town and
        /// then the receiver by name alone.</summary>
        protected override void OnTaken()
        {
            if (!BattleSettings.AliveJobsCourierRing) return;
            Settlement where = _target?.CurrentSettlement ?? _target?.HomeSettlement;
            if (where == null) return;
            AddTrackedObject(where);
            Log.Info($"jobs: the letter's town {where.Name} is tracked (its ring on the map)");
        }
        public override TextObject Title => new TextObject($"{{=!}}A letter for {_target?.Name}{(_urgent ? " (urgent)" : "")}");
        protected override TextObject StartLog => new TextObject($"{{=!}}{QuestGiver.Name} gave you a sealed letter for {_target?.Name} in {_target?.CurrentSettlement?.Name ?? _target?.HomeSettlement?.Name}.");

        protected override void SetDialogs()
        {
            SetOfferAndDiscuss("Here. Mind the seal.", "The letter? It must reach them soon.");
            Campaign.Current.ConversationManager.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                .PlayerLine(new TextObject($"{{=!}}I carry a letter for you, from {QuestGiver?.Name}."))
                .Condition(() => IsOngoing && Hero.OneToOneConversationHero == _target)
                .NpcLine(new TextObject("{=!}From them? At last. Thank you, traveller."))
                .Consequence(Delivered)
                .CloseDialog(), this);
            // alive_jobs_courier_seal: handed over after reading it on the road, the seal mended.
            Campaign.Current.ConversationManager.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 124)
                .PlayerLine(new TextObject($"{{=!}}I carry a letter for you, from {QuestGiver?.Name}. (You read it on the road, and mended the seal.)"))
                .Condition(() => IsOngoing && Hero.OneToOneConversationHero == _target && BattleSettings.AliveJobsCourierSeal)
                .NpcLine(new TextObject("{=!}Ah. Thank you, traveller."))
                .Consequence(ReadAndDeliver)
                .CloseDialog(), this);
        }

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        /// <summary>A fight lost on the road loses the letter (alive_jobs_courier_seal).</summary>
        private void OnMapEventEnded(MapEvent e)
        {
            if (!IsOngoing || !BattleSettings.AliveJobsCourierSeal || e == null || !e.IsPlayerMapEvent || e.WinningSide == BattleSideEnum.None || e.WinningSide == e.PlayerSide) return;
            Failed("The letter was taken from you when you were beaten on the road.", -5);
        }

        /// <summary>The letter read on the road: a fact learnt, then the receiver may notice the seal (Roguery).</summary>
        private void ReadAndDeliver()
        {
            Settlement from = QuestGiver?.CurrentSettlement ?? QuestGiver?.HomeSettlement;
            KnowledgeLearn(from);
            Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, 25f);
            float noticed = Math.Max(0.15f, 0.6f - Hero.MainHero.GetSkillValue(DefaultSkills.Roguery) / 500f);
            if (MBRandom.RandomFloat < noticed)
            {
                if (_target != null) ChangeRelationAction.ApplyPlayerRelation(_target, -10, false, true);
                if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, -10, false, true);
                if (QuestGiver != null && QuestGiver.IsLord && QuestGiver.MapFaction != null) ChangeCrimeRatingAction.Apply(QuestGiver.MapFaction, 5f, true);
                Failed($"{_target?.Name} noticed the broken seal.");
                return;
            }
            Delivered();
        }

        /// <summary>What the letter said: a fact its sender's town holds.</summary>
        private static void KnowledgeLearn(Settlement from)
        {
            CalradiaWorldEngine.Gameplay.Knowledge.KnowledgeBehavior k = CalradiaWorldEngine.Gameplay.Knowledge.KnowledgeBehavior.Instance;
            if (k == null || !CalradiaWorldEngine.Gameplay.Knowledge.KnowledgeBehavior.Active || from == null) return;
            var f = k.HeldBy(from).Where(x => !x.PlayerKnows).OrderByDescending(x => x.When).FirstOrDefault();
            if (f != null)
            {
                k.PlayerLearn(f, "a letter opened on the road");
                InformationManager.DisplayMessage(new InformationMessage("The letter tells you: " + f.Text, Colors.Yellow));
            }
            else InformationManager.DisplayMessage(new InformationMessage("The letter is only business: prices and promises.", Colors.Yellow));
        }

        private void Delivered() => Pay($"You put the letter in {_target?.Name}'s hand.");

        /// <summary>Tests: as the handing-over line.</summary>
        public void DeliverForTest() => Delivered();

        protected override void OnTimedOut() => Log.Info("jobs: the letter came too late");
    }

    // ==================================================================== bandit clearing

    public class BanditsJobIssue : JobIssueBase
    {
        public BanditsJobIssue(Hero owner) : base(owner, CampaignTime.DaysFromNow(10f)) { }

        protected override int RewardGold => (int)((100 + 50 * BanditsJobQuest.Needed) * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject("{=!}Bandits on the roads");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} wants the bandits around {Town?.Name} thinned.");
        public override TextObject IssueBriefByIssueGiver => new TextObject("{=!}Bandits are thick on the roads. Carts don't come in, and when they do, half the load's gone.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Break {BanditsJobQuest.Needed} of their bands near the town within the week. {RewardGold} denars.");

        protected override QuestBase GenerateIssueQuest(string questId) => new BanditsJobQuest(questId, IssueOwner, CampaignTime.DaysFromNow(7f), RewardGold, Town);
    }

    public class BanditsJobQuest : JobQuestBase
    {
        public const int Needed = 2;
        public const float RangeUnits = 100f;   // 5 km

        [SaveableField(10)] private Settlement _town;
        [SaveableField(20)] private int _beaten;

        public BanditsJobQuest(string id, Hero giver, CampaignTime duration, int gold, Settlement town) : base(id, giver, duration, gold)
        {
            _town = town;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public int Beaten => _beaten;
        public Settlement TownOf => _town;
        public override TextObject Title => new TextObject($"{{=!}}Bandits around {_town?.Name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}Break {Needed} bandit bands within 5 km of {_town?.Name} for {QuestGiver.Name}.");

        protected override void SetDialogs() => SetOfferAndDiscuss("Good. Show them the roads aren't theirs.", "How many have you broken?");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        private void OnMapEventEnded(MapEvent e)
        {
            if (!IsOngoing || e == null || !e.IsPlayerMapEvent || e.WinningSide == BattleSideEnum.None || e.WinningSide != e.PlayerSide) return;
            if (BattleSettings.AliveJobsHideout && e.IsHideoutBattle && (e.Position.ToVec2() - _town.Position.ToVec2()).Length < RangeUnits * 1.5f)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 200, false);
                AddLog(new TextObject("{=!}A hideout cleared: 200 denars on top."));
                Count(Needed);
                return;
            }
            int bands = e.GetMapEventSide(e.DefeatedSide).Parties.Count(p => p.Party?.MobileParty?.IsBandit == true && (p.Party.Position.ToVec2() - _town.Position.ToVec2()).Length < RangeUnits);
            if (bands > 0) Count(bands);
        }

        /// <summary>Bands beaten (the map event's, or a test's).</summary>
        public void Count(int bands)
        {
            _beaten += bands;
            AddLog(new TextObject($"{{=!}}A band broken ({_beaten} of {Needed})."));
            if (_beaten >= Needed) Pay($"The roads round {_town?.Name} are safer for now.");
        }
    }

    // ==================================================================== gate duty

    public class GateDutyJobIssue : JobIssueBase
    {
        public GateDutyJobIssue(Hero owner) : base(owner, CampaignTime.DaysFromNow(5f)) { }

        protected override int RewardGold => (int)(30 * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject("{=!}A shift at the gate");
        public override TextObject Description => new TextObject($"{{=!}}The gate captain of {Town?.Name} is short of men; {IssueOwner.Name} vouches for the pay.");
        public override TextObject IssueBriefByIssueGiver => new TextObject("{=!}The captain at the gate is a man short since the fever. He'll pay for an honest pair of eyes.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Stand a shift at the gate: four hours, and don't wander off. {RewardGold} denars.");

        protected override QuestBase GenerateIssueQuest(string questId) => new GateDutyJobQuest(questId, IssueOwner, CampaignTime.DaysFromNow(2f), RewardGold, Town);
    }

    public class GateDutyJobQuest : JobQuestBase
    {
        public const int ShiftHours = 4;
        public const float Post = 40f;

        [SaveableField(10)] private Settlement _town;
        [SaveableField(20)] private int _hours;
        [SaveableField(30)] private int _handled;
        [SaveableField(40)] private int _lax;
        [SaveableField(50)] private int _bribes;

        public GateDutyJobQuest(string id, Hero giver, CampaignTime duration, int gold, Settlement town) : base(id, giver, duration, gold)
        {
            _town = town;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public int Hours => _hours;
        public int Handled => _handled;
        public int Lax => _lax;
        public int Bribes => _bribes;
        public Settlement GateTown => _town;

        /// <summary>A traveller dealt with at the post (alive_jobs_gate_traffic): searched, turned back, or refused a bribe.</summary>
        public void Dealt() { _handled++; AddLog(new TextObject($"{{=!}}A traveller dealt with ({_handled})")); }
        /// <summary>A traveller waved through who should not have been.</summary>
        public void LetThrough() { _lax++; }
        public void Bribed() { _bribes++; }
        public Vec2 Gate => JobsBehavior.GateIn(_town);   // (alive_real_gate: the world's own gate)
        public override TextObject Title => new TextObject($"{{=!}}The gate of {_town?.Name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}Stand a {ShiftHours}-hour shift at the gate of {_town?.Name}.");

        protected override void SetDialogs() => SetOfferAndDiscuss("The captain will be glad of you.", "The captain asked after you.");

        protected override void HourlyTick() => Tick();

        /// <summary>An hour of the shift (the hourly tick, or a test).</summary>
        public void Tick()
        {
            if (!IsOngoing) return;
            Agent me = Mission.Current?.MainAgent;
            bool atPost = me != null && (me.Position.AsVec2 - Gate).Length < Post;
            if (atPost)
            {
                _hours++;
                if (_hours >= ShiftHours)
                {
                    // The captain's check on the shift (alive_jobs_gate_traffic).
                    if (_lax > 0)
                    {
                        if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, -5, false, true);
                        JobsBehavior.RefusedUntil = CampaignTime.DaysFromNow(7f);
                        Failed($"The captain found {_lax} contraband cart(s) you waved through.");
                        return;
                    }
                    if (_bribes > 0 && MBRandom.RandomFloat < 0.25f)
                    {
                        if (_town?.MapFaction != null) ChangeCrimeRatingAction.Apply(_town.MapFaction, 10f, true);
                        Failed("Your bribes were found out.");
                        return;
                    }
                    if (_handled > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 10 * _handled, false);
                    if (_town?.OwnerClan?.Leader != null && _handled >= 3) ChangeRelationAction.ApplyPlayerRelation(_town.OwnerClan.Leader, 1, false, true);
                    if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, 1, false, true);
                    Pay($"Your shift at the gate of {_town?.Name} is done{(_handled > 0 ? $"; {_handled} travellers dealt with" : "")}.");
                }
            }
            else if (_hours > 0) Failed($"You walked off your post at the gate of {_town?.Name}.");
        }
    }

    // ==================================================================== caravan escort

    public class EscortJobIssue : JobIssueBase
    {
        [SaveableField(10)] private MobileParty _caravan;

        public EscortJobIssue(Hero owner, MobileParty caravan) : base(owner, CampaignTime.DaysFromNow(3f)) { _caravan = caravan; }

        private float Km => _caravan?.TargetSettlement != null && Town != null ? (_caravan.TargetSettlement.Position.ToVec2() - Town.Position.ToVec2()).Length * 0.05f : 3f;
        protected override int RewardGold => (int)((50 + 4 * Km) * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject("{=!}A caravan wants guarding");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name}'s caravan leaves for {_caravan?.TargetSettlement?.Name} and wants another blade alongside.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}My mules go to {_caravan?.TargetSettlement?.Name}. The roads are bad; I'd sleep easier with you walking beside them.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Keep with them all the way: {RewardGold} denars when they're through the gate.");

        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && _caravan != null && _caravan.IsActive;

        protected override QuestBase GenerateIssueQuest(string questId) => new EscortJobQuest(questId, IssueOwner, CampaignTime.DaysFromNow(3f), RewardGold, _caravan);
    }

    public class EscortJobQuest : JobQuestBase
    {
        public const float Near = 300f;
        public const int AwayHours = 2;

        [SaveableField(10)] private MobileParty _caravan;
        [SaveableField(20)] private Settlement _to;
        [SaveableField(30)] private int _away;
        [SaveableField(40)] private bool _attacked;

        public EscortJobQuest(string id, Hero giver, CampaignTime duration, int gold, MobileParty caravan) : base(id, giver, duration, gold)
        {
            _caravan = caravan;
            _to = caravan?.TargetSettlement;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public MobileParty Caravan => _caravan;
        public Settlement To => _to;
        public override TextObject Title => new TextObject($"{{=!}}Escort to {_to?.Name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}Walk with {QuestGiver.Name}'s caravan to {_to?.Name}; stay within 300 m.");

        protected override void SetDialogs() => SetOfferAndDiscuss("They're loading now. Don't let them out of your sight.", "Are my mules safe?");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        /// <summary>The caravan fought and lived (alive_jobs_escort_ambush): a bonus when it arrives.</summary>
        private void OnMapEventEnded(MapEvent e)
        {
            if (!IsOngoing || e == null || _caravan == null) return;
            if (e.InvolvedParties.Any(p => p.MobileParty == _caravan)) _attacked = true;
        }

        protected override void HourlyTick() => Tick();

        public void Tick()
        {
            if (!IsOngoing) return;
            if (_caravan == null || !_caravan.IsActive) { Failed("The caravan was lost.", -3); return; }
            Agent me = Mission.Current?.MainAgent;
            float d = me != null ? (me.Position.AsVec2 - JobsBehavior.Scene(_caravan.Position.ToVec2())).Length : float.MaxValue;
            bool near = d < Near || MobileParty.MainParty.CurrentSettlement == _caravan.CurrentSettlement && _caravan.CurrentSettlement != null;
            if (_caravan.CurrentSettlement == _to && near)
            {
                bool bonus = _attacked && BattleSettings.AliveJobsEscortAmbush;
                if (bonus) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, RewardGold / 2, false);
                Pay($"The caravan reached {_to?.Name} safely{(bonus ? ", though it was attacked on the way (half again for saving it)" : "")}.");
                return;
            }
            _away = near ? 0 : _away + 1;
            if (_away > AwayHours) Failed($"You left {QuestGiver?.Name}'s caravan on the road.", -3);
        }
    }
}
