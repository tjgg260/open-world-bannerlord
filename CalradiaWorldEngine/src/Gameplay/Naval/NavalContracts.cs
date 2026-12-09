using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The sea's work as native issues on the jobs framework (Alive/Jobs: JobIssueBase, JobQuestBase), offered by the notables
    /// of port towns (OnCheckForIssueEvent):
    /// <list type="bullet">
    /// <item><b>Pirate hunt</b> (naval_contracts; a merchant): a named sea-raider crew at sea near the port -- beat them
    /// in a fight you are in (MapEventEnded, your side winning, their party in it);</item>
    /// <item><b>Escort</b> (naval_contracts; a merchant): a merchant fleet in the port about to sail -- keep within reach of
    /// it at sea until it makes its next port;</item>
    /// <item><b>Cargo</b> (naval_contracts; a merchant): goods handed over at the quay, to be landed at a far port by a date
    /// (SettlementEntered there with the goods);</item>
    /// <item><b>Smuggling</b> (naval_smuggling; a gang leader): contraband into another realm's port past the harbour watch
    /// -- the watch searches as the gate guards do (Society/Law: half the time by day, a quarter at night, less with
    /// Roguery, never with Smuggler Connections); found: confiscated and +10 crime there.</item>
    /// </list>
    /// </summary>
    public sealed class NavalContractsBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.OnCheckForIssueEvent.AddNonSerializedListener(this, OnCheck);
        public override void SyncData(IDataStore dataStore) { }

        private static void OnCheck(Hero hero)
        {
            try
            {
                if (NavalFlags.SailingShut) return;   // nobody can sail to do it
                if (hero == null || !hero.IsNotable || hero.CurrentSettlement?.IsTown != true || !hero.CurrentSettlement.HasPort) return;
                Settlement town = hero.CurrentSettlement;
                int week = (int)(CampaignTime.Now.ToDays / 7.0);
                int pick = Math.Abs(hero.StringId.GetHashCode() + week) % 3;
                if (hero.IsMerchant && BattleSettings.NavalContracts)
                {
                    if (pick == 0 && PirateHuntIssue.Target(town) != null) Offer(hero, typeof(PirateHuntIssue), (in PotentialIssueData d, Hero o) => new PirateHuntIssue(o, PirateHuntIssue.Target(o.CurrentSettlement)));
                    else if (pick == 1 && SeaEscortIssue.Fleet(town) != null) Offer(hero, typeof(SeaEscortIssue), (in PotentialIssueData d, Hero o) => new SeaEscortIssue(o, SeaEscortIssue.Fleet(o.CurrentSettlement)));
                    else if (SeaCargoIssue.Destination(town) != null) Offer(hero, typeof(SeaCargoIssue), (in PotentialIssueData d, Hero o) => SeaCargoIssue.Make(o));
                }
                else if (hero.IsGangLeader && BattleSettings.NavalSmuggling && SmugglingIssue.Destination(town) != null)
                {
                    Offer(hero, typeof(SmugglingIssue), (in PotentialIssueData d, Hero o) => SmugglingIssue.Make(o));
                }
            }
            catch (Exception e)
            {
                Log.Info($"naval contracts: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Offer(Hero hero, Type type, PotentialIssueData.StartIssueDelegate make) =>
            Campaign.Current.IssueManager.AddPotentialIssueData(hero, new PotentialIssueData(make, type, IssueBase.IssueFrequency.Common));

        /// <summary>Port towns at sea distance (map units) from a town, the nearest first.</summary>
        internal static Settlement PortBetween(Settlement from, float min, float max, Func<Settlement, bool> also = null) =>
            Settlement.All.Where(s => s.IsTown && s.HasPort && s != from && s.Position.Distance(from.Position) > min && s.Position.Distance(from.Position) < max && (also == null || also(s)))
                .OrderBy(s => Math.Abs(s.Position.ToVec2().GetHashCode() ^ from.StringId.GetHashCode()) % 97).FirstOrDefault();

        internal static ItemObject Goods(Settlement town, string[] wanted)
        {
            foreach (string id in wanted.OrderBy(x => Math.Abs((x + town.StringId).GetHashCode())))
            {
                ItemObject it = MBObjectManager.Instance.GetObject<ItemObject>(id);
                if (it != null) return it;
            }
            return null;
        }
    }

    public class NavalJobsTypeDefiner : SaveableTypeDefiner
    {
        public NavalJobsTypeDefiner() : base(3_143_000) { }

        protected override void DefineClassTypes()
        {
            AddClassDefinition(typeof(PirateHuntIssue), 1);
            AddClassDefinition(typeof(PirateHuntQuest), 2);
            AddClassDefinition(typeof(SeaEscortIssue), 3);
            AddClassDefinition(typeof(SeaEscortQuest), 4);
            AddClassDefinition(typeof(SeaCargoIssue), 5);
            AddClassDefinition(typeof(SeaCargoQuest), 6);
            AddClassDefinition(typeof(SmugglingIssue), 7);
            AddClassDefinition(typeof(SmugglingQuest), 8);
        }
    }

    // ==================================================================== pirate hunt

    public class PirateHuntIssue : JobIssueBase
    {
        [SaveableField(10)] private MobileParty _crew;

        public PirateHuntIssue(Hero owner, MobileParty crew) : base(owner, CampaignTime.DaysFromNow(12f)) { _crew = crew; }

        /// <summary>A sea-raider crew at sea within 120 map units of the town.</summary>
        internal static MobileParty Target(Settlement town) => town == null ? null : MobileParty.All
            .Where(p => p.IsActive && p.IsBandit && p.IsCurrentlyAtSea && p.MapEvent == null && p.MemberRoster.TotalHealthyCount > 0 && p.Position.Distance(town.Position) < 120f)
            .OrderBy(p => p.Position.Distance(town.Position)).FirstOrDefault();

        internal static string CrewName(MobileParty p) => p?.LeaderHero != null ? $"{p.LeaderHero.Name}'s crew" : p?.Name?.ToString() ?? "the raiders";

        protected override int RewardGold => (int)((150 + 6 * (_crew?.MemberRoster.TotalManCount ?? 20)) * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject($"{{=!}}Hunt {CrewName(_crew)}");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} wants {CrewName(_crew)} off the sea lanes.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}{CrewName(_crew)} took two of my cargoes this month, out past the harbour mouth. Nobody will sail. The harbourmaster shrugs.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Find them at sea and finish them. {RewardGold} denars when they're gone, and my captains will drink to you.");
        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && !NavalFlags.SailingShut && BattleSettings.NavalContracts && _crew != null && _crew.IsActive;
        protected override QuestBase GenerateIssueQuest(string questId) => new PirateHuntQuest(questId, IssueOwner, CampaignTime.DaysFromNow(15f), RewardGold, _crew);
    }

    public class PirateHuntQuest : JobQuestBase
    {
        [SaveableField(10)] private MobileParty _crew;
        [SaveableField(20)] private string _name;

        public PirateHuntQuest(string id, Hero giver, CampaignTime duration, int gold, MobileParty crew) : base(id, giver, duration, gold)
        {
            _crew = crew;
            _name = PirateHuntIssue.CrewName(crew);
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public override TextObject Title => new TextObject($"{{=!}}Hunt {_name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}{QuestGiver?.Name} of {QuestGiver?.CurrentSettlement?.Name} wants {_name} beaten at sea. They were last seen off the harbour mouth.");

        protected override void SetDialogs() => SetOfferAndDiscuss($"Good. They sail out of the haze at dawn. Bring back the news, not their boat.", $"Is it done? {_name} are still out there, from what my captains say.");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        private void OnMapEventEnded(MapEvent e)
        {
            if (!IsOngoing || e == null || !e.IsPlayerMapEvent || _crew == null) return;
            if (!e.InvolvedParties.Any(p => p.MobileParty == _crew)) return;
            if (e.WinningSide == e.PlayerSide) Pay($"You beat {_name} at sea. {QuestGiver?.Name}'s captains can sail again.");
        }

        protected override void HourlyTick()
        {
            if (IsOngoing && (_crew == null || !_crew.IsActive)) Failed($"{_name} are gone, but not by your hand.");
        }

        protected override void OnTimedOut() => Log.Info("naval contracts: the pirate hunt ran out of time");
    }

    // ==================================================================== escort

    public class SeaEscortIssue : JobIssueBase
    {
        [SaveableField(10)] private MobileParty _fleet;

        public SeaEscortIssue(Hero owner, MobileParty fleet) : base(owner, CampaignTime.DaysFromNow(4f)) { _fleet = fleet; }

        /// <summary>A merchant fleet (a caravan with ships) in the town, or at sea within 30 map units of it.</summary>
        internal static MobileParty Fleet(Settlement town) => town == null ? null : MobileParty.All
            .Where(p => p.IsActive && p.IsCaravan && p.Ships.Count > 0 && p.MapEvent == null && (p.CurrentSettlement == town || p.IsCurrentlyAtSea && p.Position.Distance(town.Position) < 30f))
            .OrderBy(p => p.Position.Distance(town.Position)).FirstOrDefault();

        protected override int RewardGold => (int)(220 * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject($"{{=!}}Sail with {_fleet?.Name}");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} wants an escort for {_fleet?.Name}.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}{_fleet?.Name} sails with my goods aboard, and the coast is full of raiders. I want your ships beside hers to her next port.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Keep her in sight all the way. {RewardGold} denars when she's tied up safe.");
        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && !NavalFlags.SailingShut && BattleSettings.NavalContracts && _fleet != null && _fleet.IsActive;
        protected override QuestBase GenerateIssueQuest(string questId) => new SeaEscortQuest(questId, IssueOwner, CampaignTime.DaysFromNow(10f), RewardGold, _fleet, IssueOwner.CurrentSettlement);
    }

    public class SeaEscortQuest : JobQuestBase
    {
        [SaveableField(10)] private MobileParty _fleet;
        [SaveableField(20)] private Settlement _from;
        [SaveableField(30)] private int _hoursAtSea;
        [SaveableField(40)] private int _hoursNear;
        [SaveableField(50)] private string _name;

        public SeaEscortQuest(string id, Hero giver, CampaignTime duration, int gold, MobileParty fleet, Settlement from) : base(id, giver, duration, gold)
        {
            _fleet = fleet;
            _from = from;
            _name = fleet?.Name?.ToString() ?? "the merchant";
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public override TextObject Title => new TextObject($"{{=!}}Sail with {_name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}Sail beside {_name} from {_from?.Name} to her next port, and keep her in sight at sea.");
        protected override void SetDialogs() => SetOfferAndDiscuss("She sails when the tide's right. Stay close.", $"Is {_name} safe in port yet?");

        /// <summary>Within reach at sea (10 map units, ~500 m) for most of her hours at sea; she makes a port that is not her start.</summary>
        protected override void HourlyTick()
        {
            if (!IsOngoing) return;
            if (_fleet == null || !_fleet.IsActive) { Failed($"{_name} was lost at sea.", -5); return; }
            if (_fleet.IsCurrentlyAtSea)
            {
                _hoursAtSea++;
                if (MobileParty.MainParty.IsCurrentlyAtSea && MobileParty.MainParty.Position.Distance(_fleet.Position) < 10f) _hoursNear++;
            }
            else if (_fleet.CurrentSettlement != null && _fleet.CurrentSettlement != _from && _hoursAtSea > 0)
            {
                if (_hoursNear * 10 >= _hoursAtSea * 6) Pay($"{_name} tied up safe at {_fleet.CurrentSettlement.Name} with your ships beside her.");
                else Failed($"{_name} made {_fleet.CurrentSettlement.Name}, but you were not with her for most of the way.", -2);
            }
        }

        protected override void OnTimedOut() => Log.Info("naval contracts: the escort ran out of time");
    }

    // ==================================================================== cargo

    public class SeaCargoIssue : JobIssueBase
    {
        private static readonly string[] Wares = { "wine", "oil", "pottery", "linen", "velvet", "fur", "jewelry", "salt", "tools" };

        [SaveableField(10)] private Settlement _to;
        [SaveableField(20)] private string _item;
        [SaveableField(30)] private int _count;

        public SeaCargoIssue(Hero owner, Settlement to, string item, int count) : base(owner, CampaignTime.DaysFromNow(6f))
        {
            _to = to;
            _item = item;
            _count = count;
        }

        internal static Settlement Destination(Settlement town) => NavalContractsBehavior.PortBetween(town, 150f, 520f);

        internal static SeaCargoIssue Make(Hero owner)
        {
            Settlement town = owner.CurrentSettlement;
            Settlement to = Destination(town);
            ItemObject it = NavalContractsBehavior.Goods(town, Wares);
            return to == null || it == null ? null : new SeaCargoIssue(owner, to, it.StringId, 10 + Math.Abs(owner.StringId.GetHashCode()) % 11);
        }

        private float Units => _to != null && Town != null ? _to.Position.Distance(Town.Position) : 300f;
        private ItemObject Item => MBObjectManager.Instance.GetObject<ItemObject>(_item);
        protected override int RewardGold => (int)((100 + Units * 0.9f) * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject($"{{=!}}Cargo for {_to?.Name}");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} has {_count} loads of {Item?.Name} for {_to?.Name}.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}I've {_count} loads of {Item?.Name} sold to a buyer in {_to?.Name}, and the ship that was to carry them is aground. Have you a hold?");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Land them at {_to?.Name} within {Days} days. {RewardGold} denars, paid there by my factor.");
        private int Days => (int)Math.Ceiling(3f + Units / 45f);
        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && !NavalFlags.SailingShut && BattleSettings.NavalContracts && _to != null && Item != null;
        protected override QuestBase GenerateIssueQuest(string questId) => new SeaCargoQuest(questId, IssueOwner, CampaignTime.DaysFromNow(Days), RewardGold, _to, _item, _count);
    }

    public class SeaCargoQuest : JobQuestBase
    {
        [SaveableField(10)] private Settlement _to;
        [SaveableField(20)] private string _item;
        [SaveableField(30)] private int _count;

        public SeaCargoQuest(string id, Hero giver, CampaignTime duration, int gold, Settlement to, string item, int count) : base(id, giver, duration, gold)
        {
            _to = to;
            _item = item;
            _count = count;
            ItemObject it = Item;
            if (it != null) MobileParty.MainParty.ItemRoster.AddToCounts(it, count);   // loaded at the quay
            SetDialogs();
            InitializeQuestOnCreation();
        }

        private ItemObject Item => MBObjectManager.Instance.GetObject<ItemObject>(_item);
        public override TextObject Title => new TextObject($"{{=!}}Cargo for {_to?.Name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}{_count} loads of {Item?.Name} are in your hold for {_to?.Name}. Land them there in time; {QuestGiver?.Name}'s factor will pay.");
        protected override void SetDialogs() => SetOfferAndDiscuss("They're being swung aboard now. Mind the weather.", $"The {Item?.Name}? It's wanted in {_to?.Name}.");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnEntered);
        }

        private void OnEntered(MobileParty party, Settlement s, Hero hero)
        {
            if (!IsOngoing || party != MobileParty.MainParty || s != _to || Item == null) return;
            int have = MobileParty.MainParty.ItemRoster.GetItemNumber(Item);
            if (have < _count) { InformationManager.DisplayMessage(new InformationMessage($"The factor at {s.Name} wants {_count} loads of {Item.Name}; you have {have}.")); return; }
            MobileParty.MainParty.ItemRoster.AddToCounts(Item, -_count);
            Pay($"{QuestGiver?.Name}'s factor took the {Item.Name} off your hands at {s.Name} and counted out the coin.");
        }

        protected override void OnTimedOut()
        {
            // The cargo was owed: what is left of it goes back to the giver's account (taken from the hold).
            ItemObject it = Item;
            if (it != null) MobileParty.MainParty.ItemRoster.AddToCounts(it, -Math.Min(_count, MobileParty.MainParty.ItemRoster.GetItemNumber(it)));
            if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, -5, false, true);
            Log.Info("naval contracts: the cargo was late");
        }
    }

    // ==================================================================== smuggling

    public class SmugglingIssue : JobIssueBase
    {
        private static readonly string[] Contraband = { "jewelry", "velvet", "wine", "spice", "fur" };

        [SaveableField(10)] private Settlement _to;
        [SaveableField(20)] private string _item;
        [SaveableField(30)] private int _count;

        public SmugglingIssue(Hero owner, Settlement to, string item, int count) : base(owner, CampaignTime.DaysFromNow(5f))
        {
            _to = to;
            _item = item;
            _count = count;
        }

        /// <summary>A port of another realm, 80-400 map units away.</summary>
        internal static Settlement Destination(Settlement town) =>
            NavalContractsBehavior.PortBetween(town, 80f, 400f, s => s.MapFaction != null && s.MapFaction != town.MapFaction);

        internal static SmugglingIssue Make(Hero owner)
        {
            Settlement town = owner.CurrentSettlement;
            Settlement to = Destination(town);
            ItemObject it = NavalContractsBehavior.Goods(town, Contraband);
            return to == null || it == null ? null : new SmugglingIssue(owner, to, it.StringId, 6 + Math.Abs(owner.StringId.GetHashCode()) % 7);
        }

        private ItemObject Item => MBObjectManager.Instance.GetObject<ItemObject>(_item);
        protected override int RewardGold => (int)((300 + (_to != null && Town != null ? _to.Position.Distance(Town.Position) : 200f)) * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject($"{{=!}}Untaxed {Item?.Name} for {_to?.Name}");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} has goods that must not meet the harbour watch of {_to?.Name}.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}{_count} bales of {Item?.Name}, no seal, no duty paid. My friends in {_to?.Name} want them, and the harbour watch there wants a word with anyone carrying them.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Get them past the watch and into {_to?.Name}. {RewardGold} denars. Come at night if you've any sense.");
        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && !NavalFlags.SailingShut && BattleSettings.NavalSmuggling && _to != null && Item != null;
        protected override QuestBase GenerateIssueQuest(string questId) => new SmugglingQuest(questId, IssueOwner, CampaignTime.DaysFromNow(12f), RewardGold, _to, _item, _count);
    }

    public class SmugglingQuest : JobQuestBase
    {
        [SaveableField(10)] private Settlement _to;
        [SaveableField(20)] private string _item;
        [SaveableField(30)] private int _count;

        public SmugglingQuest(string id, Hero giver, CampaignTime duration, int gold, Settlement to, string item, int count) : base(id, giver, duration, gold)
        {
            _to = to;
            _item = item;
            _count = count;
            ItemObject it = Item;
            if (it != null) MobileParty.MainParty.ItemRoster.AddToCounts(it, count);
            SetDialogs();
            InitializeQuestOnCreation();
        }

        private ItemObject Item => MBObjectManager.Instance.GetObject<ItemObject>(_item);
        public override TextObject Title => new TextObject($"{{=!}}Untaxed {Item?.Name} for {_to?.Name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}{_count} bales of {Item?.Name} with no seal are in your hold. Bring them into {_to?.Name} past its harbour watch.");
        protected override void SetDialogs() => SetOfferAndDiscuss("They're under the sailcloth. Don't open them for anyone.", $"Still carrying my bales? {_to?.Name}'s watch has eyes everywhere.");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnEntered);
        }

        /// <summary>The harbour watch searches as Society/Law's gate guards do; found, it is confiscated and a crime.</summary>
        private void OnEntered(MobileParty party, Settlement s, Hero hero)
        {
            if (!IsOngoing || party != MobileParty.MainParty || s != _to || Item == null) return;
            int have = MobileParty.MainParty.ItemRoster.GetItemNumber(Item);
            if (have < _count) return;
            float chance = (CampaignTime.Now.IsNightTime ? 0.25f : 0.5f) - Hero.MainHero.GetSkillValue(DefaultSkills.Roguery) * 0.002f;
            if (Hero.MainHero.GetPerkValue(DefaultPerks.Roguery.SmugglerConnections)) chance = 0f;
            if (BattleSettings.SocietyForceSearch) chance = 1f;
            if (MBRandom.RandomFloat < chance)
            {
                MobileParty.MainParty.ItemRoster.AddToCounts(Item, -_count);
                if (s.MapFaction != null) ChangeCrimeRatingAction.Apply(s.MapFaction, 10f, true);
                InformationManager.DisplayMessage(new InformationMessage($"The harbour watch of {s.Name} cuts open a bale: unsealed {Item.Name}. They take it all, and your name."));
                Failed($"The harbour watch of {s.Name} found the {Item.Name}.", -3);
                return;
            }
            MobileParty.MainParty.ItemRoster.AddToCounts(Item, -_count);
            Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, 150f);
            Pay($"The {Item.Name} slipped past the harbour watch of {s.Name}; a man in a dark cloak took the bales off your hands.");
        }

        protected override void OnTimedOut()
        {
            if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, -5, false, true);
            Log.Info("naval contracts: the smuggling ran out of time");
        }
    }
}
