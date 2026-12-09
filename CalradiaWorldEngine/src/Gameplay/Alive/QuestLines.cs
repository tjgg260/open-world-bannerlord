using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.QuestScroll;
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
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Written quest lines (alive_quest_lines): native issues and quests (IssueBase + QuestBase, offered through
    /// OnCheckForIssueEvent, saved through <see cref="JobsTypeDefiner"/>) whose text is written for the people and places of the
    /// land (<see cref="QuestLineText"/>, <see cref="QuestLineMore"/>). A line is one or more stages, each a kind:
    /// <list type="bullet">
    /// <item><b>fetch:</b> search a ruin of the giver's land; <b>pray:</b> say the words at a shrine;</item>
    /// <item><b>deliver:</b> carry goods to a village headman; <b>bring:</b> bring goods to the giver;</item>
    /// <item><b>carry:</b> take word to a notable of another settlement and hear his answer;</item>
    /// <item><b>clear:</b> break bandit bands near the giver's settlement; <b>hideout:</b> break a hideout near it.</item>
    /// </list>
    /// A stage with a Next goes on to it when met (the log says so, the objective changes), goods brought when the giver is handed them
    /// in a talk; the last is reported to the giver in a talk and paid. A notable offers one line of his own culture's, by his trade and what the land near him has, and
    /// the line changes each week.
    /// </summary>
    public sealed class QuestLinesBehavior : CampaignBehaviorBase
    {
        private static readonly Dictionary<string, string> Picked = new Dictionary<string, string>();

        public override void RegisterEvents() => CampaignEvents.OnCheckForIssueEvent.AddNonSerializedListener(this, OnCheck);

        public override void SyncData(IDataStore dataStore) { }

        internal static bool GiverFits(Hero h, string giver)
        {
            switch (giver)
            {
                case "artisan": return h.IsArtisan;
                case "merchant": return h.IsMerchant;
                case "gangleader": return h.IsGangLeader;
                case "headman": return h.IsHeadman || (h.CurrentSettlement?.IsVillage == true && h.IsNotable);
            }
            return false;
        }

        private void OnCheck(Hero hero)
        {
            try
            {
                if (!BattleSettings.AliveQuestLines || hero == null || !hero.IsNotable || hero.CurrentSettlement == null) return;
                Settlement s = hero.CurrentSettlement;
                if (!s.IsTown && !s.IsVillage) return;
                string culture = hero.Culture?.StringId;
                var defs = QuestLineText.All.Where(d => d.Culture == culture && d.First && GiverFits(hero, d.Giver) && QuestLines.ChainFeasible(d, s)).ToList();
                if (defs.Count == 0) return;
                LineDef pick = defs[Math.Abs(hero.StringId.GetHashCode() + (int)(CampaignTime.Now.ToDays / 7.0)) % defs.Count];
                if (BattleSettings.AliveNoticeWeekly && QuestLines.Weekly(s, out Hero wkGiver) is LineDef wk && wkGiver == hero) pick = wk;
                Picked[hero.StringId] = pick.Id;
                Campaign.Current.IssueManager.AddPotentialIssueData(hero, new PotentialIssueData(Create, typeof(LineIssue), IssueBase.IssueFrequency.Common));
            }
            catch (Exception e)
            {
                Log.Info($"quest lines: {e.GetType().Name}: {e.Message}");
            }
        }

        private static IssueBase Create(in PotentialIssueData pid, Hero owner)
        {
            if (!Picked.TryGetValue(owner.StringId, out string id)) return null;
            LineDef d = QuestLines.Find(id);
            Settlement s = owner.CurrentSettlement;
            if (d == null || s == null || !QuestLines.ChainFeasible(d, s)) return null;
            QuestLines.Aim(d, s, out string place, out Hero target);
            return new LineIssue(owner, d, place, target, BattleSettings.AliveNoticeWeekly && QuestLines.Weekly(s, out Hero wk) == d && wk == owner);
        }
    }

    internal static class QuestLines
    {
        public static LineDef Find(string id) => id == null ? null : QuestLineText.All.FirstOrDefault(d => d.Id == id);

        /// <summary>Every stage of a line can be set (a ruin or a shrine within 15 km, a headman or a notable in reach, the
        /// goods exist).</summary>
        public static bool ChainFeasible(LineDef d, Settlement s)
        {
            int guard = 0;
            for (LineDef x = d; x != null && guard < 8; x = Find(x.Next), guard++)
            {
                if (!StageFeasible(x, s)) return false;
            }
            return true;
        }

        public static bool StageFeasible(LineDef d, Settlement s)
        {
            switch (d.Kind)
            {
                case "deliver": return MBObjectManager.Instance.GetObject<ItemObject>(d.Item) != null && FindTarget(s) != null;
                case "bring": return MBObjectManager.Instance.GetObject<ItemObject>(d.Item) != null;
                case "carry": return FindCarryTarget(s) != null;
                case "clear": return true;
                case "hideout": return Settlement.All.Any(x => x.IsHideout && x.Position.Distance(s.Position) < 150f);
                default: return PickPlace(d, s) != null;
            }
        }

        /// <summary>The place and the person a stage aims at.</summary>
        public static void Aim(LineDef d, Settlement s, out string place, out Hero target)
        {
            place = "";
            target = null;
            switch (d.Kind)
            {
                case "fetch": case "pray": place = PickPlace(d, s)?.Id ?? ""; break;
                case "deliver": target = FindTarget(s); break;
                case "carry": target = FindCarryTarget(s); break;
            }
        }

        /// <summary>The ruin (fetch) or shrine (pray) of the line nearest the settlement within 15 km: the template of the line
        /// first, then any of its class.</summary>
        public static Places.Place PickPlace(LineDef d, Settlement s)
        {
            string cls = d.Kind == "fetch" ? "ruin" : "shrine";
            Vec2 at = LivingWorld.MapToScene(s.Position.ToVec2());
            var near = Places.All.Where(p => p.Class == cls && (p.At - at).Length < 15000f).OrderBy(p => (p.At - at).LengthSquared).ToList();
            if (near.Count == 0) return null;
            string[] want = (d.Place ?? "").Split(',');
            Places.Place exact = near.FirstOrDefault(p => want.Contains(p.Template));
            return exact ?? near[0];
        }

        /// <summary>A village headman near the settlement (its own bound villages, else the nearest village), 1-7 km away.</summary>
        public static Hero FindTarget(Settlement s)
        {
            IEnumerable<Settlement> villages = s.IsTown && s.Town != null ? s.Town.Villages.Select(v => v.Settlement) : Enumerable.Empty<Settlement>();
            var all = villages.Concat(Settlement.All.Where(x => x.IsVillage && x != s)).Where(v => v != s && v.Position.Distance(s.Position) < 140f && v.Position.Distance(s.Position) > 20f)
                .OrderBy(v => v.Position.Distance(s.Position)).ToList();
            foreach (Settlement v in all)
            {
                Hero h = v.Notables.FirstOrDefault(n => n.IsHeadman) ?? v.Notables.FirstOrDefault();
                if (h != null && h.IsAlive) return h;
            }
            return null;
        }

        /// <summary>A notable of the nearest other town or village (of the giver's culture first) within 14 km, to carry word to.</summary>
        public static Hero FindCarryTarget(Settlement s)
        {
            var near = Settlement.All.Where(x => (x.IsTown || x.IsVillage) && x != s && x.Position.Distance(s.Position) > 20f && x.Position.Distance(s.Position) < 280f)
                .OrderBy(x => (x.Culture == s.Culture ? 0 : 1000f) + x.Position.Distance(s.Position)).ToList();
            foreach (Settlement x in near)
            {
                Hero h = x.Notables.FirstOrDefault(n => n.IsAlive);
                if (h != null) return h;
            }
            return null;
        }

        /// <summary>The name of the town a settlement belongs to (a village: its bound town; a castle: the nearest town): what
        /// the region-named lines call the country.</summary>
        private static readonly Dictionary<string, (int Week, LineDef Def, Hero Giver)> _weekly = new Dictionary<string, (int, LineDef, Hero)>();

        /// <summary>This week's quest of the region (the notice board's sheet): one first-stage line of the town's culture that a
        /// notable of the town or its villages can give, chosen by town and week so every board names a different one and the
        /// choice holds all week. Null where none can be set.</summary>
        public static LineDef Weekly(Settlement at, out Hero giver)
        {
            giver = null;
            Settlement town = at == null ? null : at.IsTown ? at : at.Village?.Bound;
            if (town == null || town.Culture == null) return null;
            int week = (int)(CampaignTime.Now.ToDays / 7.0);
            if (_weekly.TryGetValue(town.StringId, out var c) && c.Week == week && (c.Giver == null || c.Giver.IsAlive)) { giver = c.Giver; return c.Def; }
            int seed = week;
            foreach (char ch in town.StringId) seed = seed * 31 + ch;
            seed &= 0x7fffffff;
            var places = new List<Settlement> { town };
            if (town.Town != null) places.AddRange(town.Town.Villages.Select(v => v.Settlement));
            var pairs = new List<(LineDef, Hero)>();
            foreach (LineDef d in QuestLineText.All.Where(x => x.Culture == town.Culture.StringId && x.First))
            {
                foreach (Settlement p in places)
                {
                    foreach (Hero h in p.Notables.Where(n => n.IsAlive && n.Issue == null && QuestLinesBehavior.GiverFits(n, d.Giver)))
                    {
                        if (StageFeasible(d, p) && ChainFeasible(d, p)) pairs.Add((d, h));
                    }
                }
            }
            LineDef def = null;
            if (pairs.Count > 0)
            {
                var pick = pairs[seed % pairs.Count];
                def = pick.Item1;
                giver = pick.Item2;
            }
            _weekly[town.StringId] = (week, def, giver);
            return def;
        }

        public static string RegionName(Settlement s)
        {
            if (s == null) return "these parts";
            Settlement town = s.IsTown ? s : s.IsVillage ? s.Village?.Bound?.Town?.Settlement ?? s.Village?.Bound : s.IsCastle ? s.Town?.Settlement : null;
            if (town == null || !(town.IsTown || town.IsCastle))
                town = Settlement.All.Where(x => x.IsTown).OrderBy(x => x.Position.Distance(s.Position)).FirstOrDefault() ?? s;
            return town.Name.ToString();
        }

        /// <summary>The nearest town or castle of another culture (the frontier a line is about), within 40 km; else the nearest
        /// other town.</summary>
        public static string NeighbourName(Settlement s)
        {
            if (s == null) return "the border";
            var others = Settlement.All.Where(x => (x.IsTown || x.IsCastle) && x != s).OrderBy(x => x.Position.Distance(s.Position)).ToList();
            Settlement n = others.FirstOrDefault(x => x.Culture != s.Culture && x.Position.Distance(s.Position) < 800f) ?? others.FirstOrDefault(x => x.MapFaction != s.MapFaction) ?? others.FirstOrDefault();
            return n?.Name.ToString() ?? "the border";
        }

        public static string Fill(string tpl, LineDef d, Hero giver, string placeId, Hero target, int gold)
        {
            if (string.IsNullOrEmpty(tpl) || d == null) return tpl ?? "";
            Places.Place pl = string.IsNullOrEmpty(placeId) ? null : Places.All.FirstOrDefault(p => p.Id == placeId);
            Settlement there = target?.CurrentSettlement ?? target?.HomeSettlement;
            ItemObject item = d.Item != null ? MBObjectManager.Instance.GetObject<ItemObject>(d.Item) : null;
            string way = pl != null ? QuestScribe.WayTo(LivingWorld.SceneToMap(pl.At)) : there != null ? QuestScribe.WayTo(there.Position.ToVec2()) : "hereabouts";
            string placeName = pl != null ? "near " + (Settlement.Find(pl.OwnerId ?? "")?.Name.ToString() ?? "the wilds") : there?.Name.ToString() ?? "the place";
            Settlement home = giver?.CurrentSettlement ?? giver?.HomeSettlement;
            return tpl.Replace("{G}", giver?.Name.ToString() ?? "the giver").Replace("{PLACE}", placeName).Replace("{WAY}", way)
                .Replace("{ITEM}", item?.Name.ToString().ToLowerInvariant() ?? d.Item ?? "goods").Replace("{COUNT}", d.Count.ToString()).Replace("{TARGET}", target?.Name.ToString() ?? "the headman")
                .Replace("{THERE}", there?.Name.ToString() ?? "the village").Replace("{GOLD}", gold.ToString()).Replace("{HOME}", home?.Name.ToString() ?? "here")
                .Replace("{REGION}", RegionName(home)).Replace("{NEIGHBOUR}", NeighbourName(home));
        }
    }

    public class LineIssue : JobIssueBase
    {
        [SaveableField(10)] private string _def;
        [SaveableField(20)] private string _place;
        [SaveableField(30)] private Hero _target;
        [SaveableField(40)] private bool _weekly;   // the quest of the week: paid a quarter more

        public LineIssue(Hero owner, LineDef d, string place, Hero target, bool weekly = false) : base(owner, CampaignTime.DaysFromNow(d.Days))
        {
            _weekly = weekly;
            _def = d.Id;
            _place = place ?? "";
            _target = target;
        }

        internal LineDef Def => QuestLines.Find(_def);
        protected override int RewardGold => (int)((Def?.Gold ?? 100) * JobsBehavior.PayScale(Town) * (_weekly ? 1.25f : 1f));
        private string F(string t) => QuestLines.Fill(t, Def, IssueOwner, _place, _target, RewardGold);

        public override TextObject Title => new TextObject("{=!}" + (Def == null ? "A favour" : F(Def.Title)));
        public override TextObject Description => new TextObject("{=!}" + (IssueOwner.Name + " asks a favour: " + (Def == null ? "" : F(Def.Title))));
        public override TextObject IssueBriefByIssueGiver => new TextObject("{=!}" + F(Def?.Brief));
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject("{=!}" + F(Def?.Solution));

        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && Def != null && BattleSettings.AliveQuestLines && (_target == null || _target.IsAlive);

        protected override QuestBase GenerateIssueQuest(string questId) => new LineQuest(questId, IssueOwner, CampaignTime.DaysFromNow(Def.Days), RewardGold, _def, _place, _target);
    }

    public class LineQuest : JobQuestBase
    {
        [SaveableField(10)] private string _def;
        [SaveableField(20)] private string _place;
        [SaveableField(30)] private Hero _target;
        [SaveableField(40)] private double _start;
        [SaveableField(50)] private bool _noted;
        [SaveableField(60)] private int _count;
        [SaveableField(70)] private bool _spoke;
        [SaveableField(80)] private int _stage;

        public LineQuest(string id, Hero giver, CampaignTime duration, int gold, string def, string place, Hero target) : base(id, giver, duration, gold)
        {
            _def = def;
            _place = place ?? "";
            _target = target;
            _start = CampaignTime.Now.ToDays;
            SetDialogs();
            InitializeQuestOnCreation();
        }

        private LineDef Def => QuestLines.Find(_def);
        private string F(string t) => QuestLines.Fill(t, Def, QuestGiver, _place, _target, RewardGold);
        private Settlement Home => QuestGiver?.CurrentSettlement ?? QuestGiver?.HomeSettlement;

        public override TextObject Title => new TextObject("{=!}" + (Def == null ? "A favour" : F(Def.Title)));
        protected override TextObject StartLog => new TextObject("{=!}" + F(Def?.StartLog));

        /// <summary>The objective as the scroll's note.</summary>
        internal string NoteText() => Def == null ? null : F(Def.StartLog);
        internal int Stage => _stage;

        /// <summary>This quest's fetch stage waits on a search of this ruin (alive_quest_lines_fetch_again, Places.Search).</summary>
        internal bool WaitsOnSearch(string placeId) =>
            IsOngoing && Def?.Kind == "fetch" && !string.IsNullOrEmpty(_place) && _place == placeId && !ObjectiveMet();

        /// <summary>Whether this stage's objective has been met.</summary>
        public bool ObjectiveMet()
        {
            LineDef d = Def;
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (d == null) return false;
            switch (d.Kind)
            {
                case "deliver": case "bring": return HaveGoods();
                case "carry": return _spoke;
                case "clear": case "hideout": return _count >= Math.Max(1, d.Count);
                case "fetch": return pb != null && !string.IsNullOrEmpty(_place) && pb.CacheDay(_place) >= _start;
                case "pray": return pb != null && !string.IsNullOrEmpty(_place) && pb.PrayedDay(_place) >= _start;
            }
            return false;
        }

        private ItemObject Item => Def?.Item != null ? MBObjectManager.Instance.GetObject<ItemObject>(Def.Item) : null;

        private bool HaveGoods() => Item != null && MobileParty.MainParty.ItemRoster.GetItemNumber(Item) >= Def.Count;

        protected override void SetDialogs()
        {
            LineDef d = Def;
            if (d == null) return;
            SetOfferAndDiscuss(F(d.Accepted), F(d.Discuss));
            ConversationManager cm = Campaign.Current.ConversationManager;
            // At the giver: the report of a stage that ends the line.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                .PlayerLine(new TextObject("{=!}" + ReportLine()))
                .Condition(() => IsOngoing && Hero.OneToOneConversationHero == QuestGiver && Def != null && ReportsToGiver() && ObjectiveMet())
                .NpcLine(new TextObject("{=!}Good. Let me tell you what comes of it."))
                .Consequence(Report)
                .CloseDialog(), this);
            // At the headman: goods carried to him.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                .PlayerLine(new TextObject("{=!}I've brought the goods from " + QuestGiver?.Name + "."))
                .Condition(() => IsOngoing && Def != null && Def.Kind == "deliver" && Hero.OneToOneConversationHero == _target && HaveGoods())
                .NpcLine(new TextObject("{=!}Just in time. My thanks to you, and to " + QuestGiver?.Name + " for sending you."))
                .Consequence(Deliver)
                .CloseDialog(), this);
            // At the notable word is carried to.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 125)
                .PlayerLine(new TextObject("{=!}I come with word from " + QuestGiver?.Name + "."))
                .Condition(() => IsOngoing && Def != null && Def.Kind == "carry" && !_spoke && Hero.OneToOneConversationHero == _target)
                .NpcLine(new TextObject("{=!}" + F(Def?.Reply ?? "Ah. Tell them I have heard, and will answer in my own time.")))
                .Consequence(Spoke)
                .CloseDialog(), this);
        }

        private string ReportLine()
        {
            switch (Def?.Kind)
            {
                case "fetch": return "I've searched the place you spoke of.";
                case "pray": return "I've said the words as you asked.";
                case "bring": return "I've brought what you asked for.";
                case "clear": return "The bandits near " + Home?.Name + " are dealt with.";
                case "hideout": return "That hideout is cleared.";
                case "carry": return "I carried your word, and here is the answer.";
            }
            return "It is done.";
        }

        /// <summary>Whether this stage ends with a talk with the giver: the last stage (but a delivery ends at the headman), and goods
        /// brought, which only he can take.</summary>
        private bool ReportsToGiver() => Def.Kind != "deliver" && (Def.Next == null || Def.Kind == "bring");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
        }

        // alive_quest_lines_clear_at_start: the bands near home counted as the player's fight with them begins (not saved: a fight
        // spans no save)
        private MapEvent _clearEvent;
        private int _clearBands;

        private bool NearBand(MapEventParty p) => p?.Party?.MobileParty?.IsBandit == true && Home != null && (p.Party.Position.ToVec2() - Home.Position.ToVec2()).Length < 100f;

        /// <summary>A clear stage's fight as it begins: the bandit bands near home on the side against the player. Run
        /// 20261113_064420 (the wild lane): three Sea Raiders bands beaten just outside Charas, none counted -- by the event's end the
        /// beaten side listed none that the count took (each band all wounded and taken in the loot step, or not a bandit party).</summary>
        private void OnMapEventStarted(MapEvent e, PartyBase attacker, PartyBase defender)
        {
            if (!BattleSettings.AliveQuestLinesClearAtStart || !IsOngoing || Def?.Kind != "clear" || e == null || e.IsHideoutBattle || Home == null) return;
            MapEventSide foe = attacker == PartyBase.MainParty ? e.DefenderSide : defender == PartyBase.MainParty ? e.AttackerSide : null;
            if (foe == null) return;
            _clearEvent = e;
            _clearBands = foe.Parties.Count(NearBand);
            Log.Info($"quest lines: clear stage: a fight begins near {Home.Name} with {foe.Parties.Count} parties against the player, {_clearBands} of them bandit bands within 100");
        }

        private void OnMapEventEnded(MapEvent e)
        {
            if (!IsOngoing || Def == null || e == null || !e.IsPlayerMapEvent || e.WinningSide == BattleSideEnum.None || e.WinningSide != e.PlayerSide || Home == null) return;
            if (Def.Kind == "hideout" && e.IsHideoutBattle && (e.Position.ToVec2() - Home.Position.ToVec2()).Length < 150f) _count++;
            else if (Def.Kind == "clear" && !e.IsHideoutBattle)
            {
                var beaten = e.GetMapEventSide(e.DefeatedSide).Parties;
                int listed = beaten.Count(NearBand);
                int counted = BattleSettings.AliveQuestLinesClearAtStart && _clearEvent == e ? Math.Max(listed, _clearBands) : listed;
                // (one line per win: what the beaten side still lists and what was counted -- the wild lane's ask)
                Log.Info($"quest lines: clear stage: the player won near {Home.Name}; the beaten side lists {beaten.Count}: " +
                         string.Join(", ", beaten.Select(p => $"{p.Party?.Name} (party {(p.Party?.MobileParty != null ? "yes" : "none")}, bandit {p.Party?.MobileParty?.IsBandit}, " +
                                                              $"{(p.Party != null ? (p.Party.Position.ToVec2() - Home.Position.ToVec2()).Length.ToString("F1") : "?")} from {Home.Name})")) +
                         $"; counted {counted} (listed {listed}, at the start {(_clearEvent == e ? _clearBands.ToString() : "-")}); {_count + counted} of {Math.Max(1, Def.Count)}");
                _count += counted;
                if (_clearEvent == e) _clearEvent = null;
            }
            else return;
            if (_count < Math.Max(1, Def.Count))
                AddLog(new TextObject("{=!}" + $"A band broken ({_count} of {Math.Max(1, Def.Count)})."));
        }

        protected override void HourlyTick()
        {
            if (!IsOngoing || Def == null) return;
            if ((Def.Kind == "carry" || Def.Kind == "deliver") && _target != null && !_target.IsAlive) { CompleteQuestWithCancel(new TextObject("{=!}" + $"{_target.Name} is dead; there is no one left to take this to.")); return; }
            if (!ObjectiveMet()) return;
            if (Def.Next != null && Def.Kind != "deliver" && Def.Kind != "carry" && Def.Kind != "bring") { Advance(); return; }
            if (_noted) return;
            _noted = true;
            if (ReportsToGiver())
                AddLog(new TextObject("{=!}" + (Def.Kind == "bring" ? $"You have what {QuestGiver?.Name} wanted. Take it to them." : $"That is done. Tell {QuestGiver?.Name}.")));
        }

        private void Spoke()
        {
            _spoke = true;
            AddLog(new TextObject("{=!}" + $"{_target?.Name} has heard {QuestGiver?.Name}'s word."));
            if (Def.Next != null) Advance();
        }

        private void Deliver()
        {
            ItemObject it = Item;
            if (it != null) MobileParty.MainParty.ItemRoster.AddToCounts(it, -Def.Count);
            if (_target != null) ChangeRelationAction.ApplyPlayerRelation(_target, 2, false, true);
            if (Def.Next != null) { Advance(); return; }
            if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, 2, false, true);
            Pay(F(Def.Done));
        }

        private void Report()
        {
            if (Def.Next != null) { Advance(); return; }   // goods handed over mid-chain (Advance takes them): the line goes on
            if (Def.Kind == "bring" && Item != null) MobileParty.MainParty.ItemRoster.AddToCounts(Item, -Def.Count);
            if (QuestGiver != null) ChangeRelationAction.ApplyPlayerRelation(QuestGiver, 3, false, true);
            GainRenownAction.Apply(Hero.MainHero, 0.5f + _stage * 0.5f, false);
            Pay(F(Def.Done));
        }

        /// <summary>This stage met: the next one's objective, aimed from the giver's settlement.</summary>
        private void Advance()
        {
            LineDef next = QuestLines.Find(Def.Next);
            Settlement home = Home;
            if (next == null || home == null) { Pay(F(Def.Done)); return; }
            if (Def.Kind == "bring" && Item != null) MobileParty.MainParty.ItemRoster.AddToCounts(Item, -Def.Count);   // (the goods are handed over at this stage)
            AddLog(new TextObject("{=!}" + F(Def.Done)));
            QuestLines.Aim(next, home, out string place, out Hero target);
            _stage++;
            _def = next.Id;
            _place = place;
            _target = target ?? _target;
            _start = CampaignTime.Now.ToDays;
            _count = 0;
            _spoke = false;
            _noted = false;
            AddLog(new TextObject("{=!}" + F(next.StartLog)));
            // (A talk's sentences are held by index into the manager's list, so never changed under it: a stage met in a talk changes
            // them when the talk ends.)
            ConversationManager cm = Campaign.Current.ConversationManager;
            if (cm.IsConversationInProgress) cm.ConversationEndOneShot += RebuildDialogs;
            else RebuildDialogs();
            Log.Info($"quest lines: {QuestGiver?.Name}'s line goes on to {next.Id} (stage {_stage + 1})");
        }

        /// <summary>The lines for the stage the quest is at, in place of the last stage's: each flow's text is baked when it's made and its
        /// condition reads the quest as it is now, so a flow left behind would be offered again, in the old stage's words. The offer is
        /// over and stays out; QuestBase only adds Discuss when a quest is created or loaded, so it is added here. Never throws: this runs
        /// in ConversationEndOneShot, where a throw would stop every later EndConversation.</summary>
        private void RebuildDialogs()
        {
            try
            {
                if (!IsOngoing || Def == null) return;
                ConversationManager cm = Campaign.Current.ConversationManager;
                cm.RemoveRelatedLines(this);
                SetDialogs();
                if (DiscussDialogFlow != null) cm.AddDialogFlow(DiscussDialogFlow, this);
            }
            catch (Exception e)
            {
                Log.Info($"quest lines: {_def}: its lines not rebuilt: {e.GetType().Name}: {e.Message}");
            }
        }

        protected override void OnTimedOut() => Log.Info($"quest lines: {_def} ran out of time");
    }
}
