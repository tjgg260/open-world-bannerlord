using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.SaveSystem;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Hunting contracts (ALIVE_WORLD.md 3.3, "Hunting contract"; battle_settings jobs_hunting, with wildlife on): a
    /// village headman's job, written like the other odd jobs (Alive/Jobs: a native issue and quest, in the quest
    /// scroll and saved through <see cref="HuntingJobsTypeDefiner"/>). One of three by the village and the day:
    /// <list type="bullet">
    /// <item><b>Wolves</b> (wildlife_wolves on; not in the desert): kill 2-3 wolves within 6 km of the village; they hunt
    /// at night away from houses. 60 a head.</item>
    /// <item><b>A boar cull</b> (forest within a kilometre of the village): kill 3-4 boar within 3 km; 20 a head and
    /// 30 for the job.</item>
    /// <item><b>Meat for a feast</b>: bring 8-12 meat and 2-3 hides; the bound town's price for them and a quarter
    /// more.</item>
    /// </list>
    /// The kills are the player's own (WildlifeBehavior's record, after the job was taken); a poached deer is still
    /// poached. Done, the player tells the headman and is paid; 5-7 days, then it times out.
    /// </summary>
    public sealed class HuntingJobsBehavior : CampaignBehaviorBase
    {
        public enum Kind { Wolves = 0, Boar = 1, Feast = 2 }

        public override void RegisterEvents()
        {
            CampaignEvents.OnCheckForIssueEvent.AddNonSerializedListener(this, OnCheckForIssue);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnCheckForIssue(Hero hero)
        {
            if (!Allowed || hero == null || !hero.IsHeadman || hero.CurrentSettlement?.IsVillage != true) return;
            Campaign.Current.IssueManager.AddPotentialIssueData(hero, new PotentialIssueData(Create, typeof(HuntJobIssue), IssueBase.IssueFrequency.Common));
        }

        public static bool Allowed => BattleSettings.JobsHunting && BattleSettings.Wildlife;

        private static IssueBase Create(in PotentialIssueData pid, Hero owner) => new HuntJobIssue(owner, KindFor(owner.CurrentSettlement));

        /// <summary>What the village wants, by where it is and the day.</summary>
        public static Kind KindFor(Settlement village)
        {
            Vec2 at = LivingWorld.MapToScene(village.Position.ToVec2());
            int roll = Math.Abs(village.StringId.GetHashCode() ^ (int)CampaignTime.Now.ToDays) % 100;
            bool forest = false;
            for (int k = 0; k < 8 && !forest; k++)
            {
                float a = k * 0.785f;
                forest = WildlifeLogic.TerrainAt(at + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * 800f) == TerrainType.Forest;
            }
            TerrainType here = WildlifeLogic.TerrainAt(at);
            bool wolfCountry = BattleSettings.WildlifeWolves && here != TerrainType.Desert && here != TerrainType.Dune;
            int wolfChance = CampaignTime.Now.GetSeasonOfYear == CampaignTime.Seasons.Winter ? 60 : 35;
            if (wolfCountry && roll < wolfChance) return Kind.Wolves;
            if (forest && roll < wolfChance + 35) return Kind.Boar;
            return Kind.Feast;
        }

        /// <summary>Tests and boards: a contract given to a headman now.</summary>
        public static IssueBase CreateForTest(Hero owner)
        {
            var pid = new PotentialIssueData(Create, typeof(HuntJobIssue), IssueBase.IssueFrequency.Common);
            Campaign.Current.IssueManager.CreateNewIssue(in pid, owner);
            return owner.Issue;
        }
    }

    /// <summary>Save definer for the hunting contracts (its own base id, after Alive/Jobs' 3 141 000).</summary>
    public class HuntingJobsTypeDefiner : SaveableTypeDefiner
    {
        public HuntingJobsTypeDefiner() : base(3_142_000) { }

        protected override void DefineClassTypes()
        {
            AddClassDefinition(typeof(HuntJobIssue), 1);
            AddClassDefinition(typeof(HuntJobQuest), 2);
        }
    }

    public class HuntJobIssue : JobIssueBase
    {
        [SaveableField(10)] private int _kind;
        [SaveableField(11)] private int _needed;
        [SaveableField(12)] private int _hides;

        public HuntJobIssue(Hero owner, HuntingJobsBehavior.Kind kind) : base(owner, CampaignTime.DaysFromNow(8f))
        {
            _kind = (int)kind;
            var rnd = new Random(owner.StringId.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            _needed = kind == HuntingJobsBehavior.Kind.Wolves ? 2 + rnd.Next(2) : kind == HuntingJobsBehavior.Kind.Boar ? 3 + rnd.Next(2) : 8 + rnd.Next(5);
            _hides = kind == HuntingJobsBehavior.Kind.Feast ? 2 + rnd.Next(2) : 0;
        }

        private HuntingJobsBehavior.Kind K => (HuntingJobsBehavior.Kind)_kind;

        protected override int RewardGold => HuntJobQuest.Reward(K, _needed, _hides, Town);

        public override TextObject Title => new TextObject(K == HuntingJobsBehavior.Kind.Wolves ? "{=!}Wolves at the flocks" : K == HuntingJobsBehavior.Kind.Boar ? "{=!}Boar in the fields" : "{=!}Meat for a feast");

        public override TextObject Description => new TextObject(K == HuntingJobsBehavior.Kind.Wolves ? $"{{=!}}{IssueOwner.Name} of {Town?.Name} wants the wolves that take the village's sheep killed."
            : K == HuntingJobsBehavior.Kind.Boar ? $"{{=!}}{IssueOwner.Name} of {Town?.Name} wants the boar rooting up the fields thinned."
            : $"{{=!}}{IssueOwner.Name} of {Town?.Name} needs meat and hides from the hunt for a feast.");

        public override TextObject IssueBriefByIssueGiver => new TextObject(K == HuntingJobsBehavior.Kind.Wolves ? "{=!}Wolves came down out of the woods and took two of our sheep. They'll be back for the rest, and then for the children."
            : K == HuntingJobsBehavior.Kind.Boar ? "{=!}The wild boar come out of the woods at dusk and root up the fields. A sounder can ruin a man's barley in a night."
            : "{=!}We have a wedding coming and nothing to roast. The beasts we keep are for milk and wool, not for the spit.");

        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject(K == HuntingJobsBehavior.Kind.Wolves ? $"{{=!}}Kill {_needed} of them. They hunt at night, away from the houses. {RewardGold} denars when it's done."
            : K == HuntingJobsBehavior.Kind.Boar ? $"{{=!}}Kill {_needed} of them, within an hour's walk of the village. {RewardGold} denars."
            : $"{{=!}}Bring us {_needed} meat and {_hides} hides from the hunt. {RewardGold} denars, more than the market gives.");

        public override bool IssueStayAliveConditions() => HuntingJobsBehavior.Allowed && IssueOwner?.CurrentSettlement != null && IssueOwner.IsAlive;

        protected override QuestBase GenerateIssueQuest(string questId) =>
            new HuntJobQuest(questId, IssueOwner, CampaignTime.DaysFromNow(K == HuntingJobsBehavior.Kind.Feast ? 7f : 5f), RewardGold, Town, K, _needed, _hides);
    }

    public class HuntJobQuest : JobQuestBase
    {
        [SaveableField(10)] private Settlement _village;
        [SaveableField(11)] private int _kind;
        [SaveableField(12)] private int _needed;
        [SaveableField(13)] private int _hides;
        [SaveableField(14)] private double _since;
        [SaveableField(15)] private int _counted;

        public HuntJobQuest(string id, Hero giver, CampaignTime duration, int gold, Settlement village, HuntingJobsBehavior.Kind kind, int needed, int hides)
            : base(id, giver, duration, gold)
        {
            _village = village;
            _kind = (int)kind;
            _needed = needed;
            _hides = hides;
            _since = CampaignTime.Now.ToHours;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public HuntingJobsBehavior.Kind JobKind => (HuntingJobsBehavior.Kind)_kind;
        public int Needed => _needed;
        public Settlement Village => _village;

        private string Species => JobKind == HuntingJobsBehavior.Kind.Wolves ? "wolf" : "boar";
        private float Radius => JobKind == HuntingJobsBehavior.Kind.Wolves ? 6000f : 3000f;

        /// <summary>Kills counted so far (the player's own, since the job was taken, near the village).</summary>
        public int Kills => _village == null ? 0 : WildlifeBehavior.Instance?.KillsSince(_since, Species, LivingWorld.MapToScene(_village.Position.ToVec2()), Radius) ?? 0;

        public bool Done => JobKind == HuntingJobsBehavior.Kind.Feast ? HaveGoods : Kills >= _needed;

        private bool HaveGoods
        {
            get
            {
                ItemRoster goods = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.ItemRoster;
                return goods.GetItemNumber(DefaultItems.Meat) >= _needed && goods.GetItemNumber(DefaultItems.Hides) >= _hides;
            }
        }

        public static int Reward(HuntingJobsBehavior.Kind kind, int needed, int hides, Settlement village)
        {
            float scale = JobsBehavior.PayScale(village?.Village?.Bound ?? village);
            switch (kind)
            {
                case HuntingJobsBehavior.Kind.Wolves: return (int)(60 * needed * scale);
                case HuntingJobsBehavior.Kind.Boar: return (int)((30 + 20 * needed) * scale);
                default:
                    Town town = village?.Village?.Bound?.Town;
                    int meat = town != null ? town.GetItemPrice(DefaultItems.Meat, null, false) : DefaultItems.Meat.Value;
                    int hide = town != null ? town.GetItemPrice(DefaultItems.Hides, null, false) : DefaultItems.Hides.Value;
                    return (int)((meat * needed + hide * hides) * 1.25f);
            }
        }

        public override TextObject Title => new TextObject(JobKind == HuntingJobsBehavior.Kind.Wolves ? $"{{=!}}Wolves at {_village?.Name}" : JobKind == HuntingJobsBehavior.Kind.Boar ? $"{{=!}}Boar at {_village?.Name}" : $"{{=!}}A feast at {_village?.Name}");

        protected override TextObject StartLog => new TextObject(JobKind == HuntingJobsBehavior.Kind.Wolves ? $"{{=!}}Kill {_needed} wolves within 6 km of {_village?.Name} for {QuestGiver.Name}, then tell him."
            : JobKind == HuntingJobsBehavior.Kind.Boar ? $"{{=!}}Kill {_needed} boar within 3 km of {_village?.Name} for {QuestGiver.Name}, then tell him."
            : $"{{=!}}Bring {QuestGiver.Name} of {_village?.Name} {_needed} meat and {_hides} hides from the hunt.");

        protected override void SetDialogs()
        {
            SetOfferAndDiscuss(JobKind == HuntingJobsBehavior.Kind.Feast ? "Good. Bring it before the guests come." : "Good. Mind yourself out there.",
                JobKind == HuntingJobsBehavior.Kind.Feast ? "Have you the meat?" : "Is it done?");
            Campaign.Current.ConversationManager.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                .PlayerLine(new TextObject(JobKind == HuntingJobsBehavior.Kind.Wolves ? "{=!}The wolves are dead." : JobKind == HuntingJobsBehavior.Kind.Boar ? "{=!}I've thinned the boar out." : "{=!}I've brought the meat for your feast."))
                .Condition(() => IsOngoing && Hero.OneToOneConversationHero == QuestGiver && Done)
                .NpcLine(new TextObject(JobKind == HuntingJobsBehavior.Kind.Feast ? "{=!}That will feed the whole village. Here, as we agreed." : "{=!}The village owes you. Here, as we agreed."))
                .Consequence(Deliver)
                .CloseDialog(), this);
        }

        private void Deliver()
        {
            if (!Done) return;
            if (JobKind == HuntingJobsBehavior.Kind.Feast)
            {
                ItemRoster goods = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.ItemRoster;
                goods.AddToCounts(DefaultItems.Meat, -_needed);
                if (_hides > 0) goods.AddToCounts(DefaultItems.Hides, -_hides);
            }
            Pay(JobKind == HuntingJobsBehavior.Kind.Feast ? $"You brought {_village?.Name} the meat for its feast." : $"You did what {_village?.Name} asked: {_needed} {(JobKind == HuntingJobsBehavior.Kind.Wolves ? "wolves" : "boar")} dead.");
        }

        /// <summary>Tests: as the telling line.</summary>
        public void DeliverForTest() => Deliver();

        protected override void HourlyTick()
        {
            if (!IsOngoing || JobKind == HuntingJobsBehavior.Kind.Feast) return;
            int k = Math.Min(Kills, _needed);
            if (k == _counted) return;
            _counted = k;
            AddLog(new TextObject($"{{=!}}{k} of {_needed} {(JobKind == HuntingJobsBehavior.Kind.Wolves ? "wolves" : "boar")} killed." + (k >= _needed ? $" Tell {QuestGiver?.Name}." : "")));
        }

        protected override void OnTimedOut() => Log.Info($"jobs: the hunting contract of {_village?.Name} ran out");
    }
}
