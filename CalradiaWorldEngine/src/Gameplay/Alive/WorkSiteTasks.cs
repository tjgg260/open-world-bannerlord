using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Something to do at the countryside work sites (THINGS_TO_DO_STATUS.md: "nothing to do there"; alive_work_tasks, off by
    /// default). A rider within <see cref="TellMetres"/> of a site with its villagers at work is told of it, once a site a day.
    /// On foot, the use key on one of its workers:
    /// <list type="bullet">
    /// <item>"Lend a hand": the player works beside them for <see cref="BattleSettings.AliveWorkTaskSeconds"/> (the site's own
    /// work animation; moving off, mounting or being hurt ends it unpaid), then a day labourer's coin, the kind's skill XP, a
    /// share of what the site makes and, once a week, a little regard from the village's notables. Once a site a day.</item>
    /// <item>"Buy &lt;produce&gt;" (sites that make a trade good, after the day's help or instead of it): one at the bound town's
    /// price less a fifth, as many times as the player likes while the site has stock (5 a day).</item>
    /// </list>
    /// Native has day labour in no form; this is KCD2's "help the villagers for a coin" in Bannerlord's terms.
    /// </summary>
    public class WorkSiteTasks : MissionLogic
    {
        public const float TellMetres = 70f;
        private const int StockPerDay = 5;

        /// <summary>A site kind's trade good (item id; empty: coin only), the skill its work trains, the work's words.</summary>
        private static readonly Dictionary<string, (string Item, string Skill, string Work)> Kinds = new Dictionary<string, (string, string, string)>
        {
            ["quarry"] = ("", "Athletics", "the quarry"),
            ["mine"] = ("iron", "Athletics", "the mine"),
            ["clay"] = ("clay", "Athletics", "the clay pit"),
            ["lumber"] = ("hardwood", "Athletics", "the lumber camp"),
            ["charcoal"] = ("", "Athletics", "the charcoal burners' camp"),
            ["salt"] = ("salt", "Athletics", "the salt pans"),
            ["fish"] = ("fish", "Athletics", "the fishing nets"),
            ["vines"] = ("grape", "Athletics", "the vines"),
            ["olive"] = ("olives", "Athletics", "the olive grove"),
            ["fold"] = ("", "Riding", "the sheepfold"),
            ["horses"] = ("", "Riding", "the horse pens"),
            ["hunters"] = ("hides", "Scouting", "the hunters' camp"),
            // R-125 (the valley's field gangs, S5's land_work plan, are the sites a rider meets most: 61 % of R1): coin only, and told by name, not "at the work"
            ["field"] = ("", "Athletics", "the fields"),
        };

        public static WorkSiteTasks Instance => Mission.Current?.GetMissionBehavior<WorkSiteTasks>();

        // Tests and reports.
        public static int Told { get; private set; }
        public static int Helped { get; private set; }
        public static int Bought { get; private set; }
        public static int Abandoned { get; private set; }
        public static string LastTold { get; private set; } = "";
        public static string LastReward { get; private set; } = "";

        private readonly Dictionary<int, double> _toldDay = new Dictionary<int, double>();
        private readonly Dictionary<int, double> _helpedDay = new Dictionary<int, double>();
        private readonly Dictionary<int, (double Day, int Sold)> _stock = new Dictionary<int, (double, int)>();
        private readonly Dictionary<string, double> _regardWeek = new Dictionary<string, double>();
        private float _timer;

        // the work under way
        private WorkSite _working;
        private Settlement _workingVillage;
        private Vec2 _workAt;
        private float _workLeft, _workHealth;

        public bool Working => _working != null;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.AliveWorkTasks) return;
            if (_working != null) { TickWork(dt); return; }
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            Agent me = Mission.MainAgent;
            WorkLife wl = WorkLife.Instance;
            if (me == null || !me.IsActive() || wl == null) return;
            double today = Math.Floor(CampaignTime.Now.ToDays);
            Vec2 here = me.Position.AsVec2;
            foreach (WorkLife.Place p in wl.Places)
            {
                if (p.Site == null || !p.Workers.Any(w => w.Agent != null && w.Agent.IsActive() && !w.Leaving)) continue;
                if ((p.Site.At.AsVec2 - here).Length > TellMetres) continue;
                if (_toldDay.TryGetValue(p.Site.Number, out double d) && d == today) continue;
                string meeting = MeetingDirector.On ? "work:" + p.Site.Kind : null;
                if (!MeetingDirector.May(meeting)) continue;
                MeetingDirector.Told(meeting);
                _toldDay[p.Site.Number] = today;
                Told++;
                string village = p.Settlement?.Name?.ToString() ?? "village";
                (string item, _, string work) = KindOf(p.Site);
                string sells = item.Length > 0 ? $" and sell {ItemName(item)} there" : "";
                LastTold = $"{village} folk are at work at {work}; they'd take a hand for a coin{sells}.";
                InformationManager.DisplayMessage(new InformationMessage(LastTold + (me.MountAgent != null ? " (get down and speak to one of them)" : "")));
                Log.Info($"worksite: told {(me.MountAgent != null ? "a rider" : "on foot")} of {p.Site.Kind} site {p.Site.Number} ({village}) at {(p.Site.At.AsVec2 - here).Length:F0} m");
            }
        }

        private static (string Item, string Skill, string Work) KindOf(WorkSite s) =>
            Kinds.TryGetValue(s.Kind, out var k) ? k : ("", "Athletics", "the work");

        private static string ItemName(string id) => MBObjectManager.Instance.GetObject<ItemObject>(id)?.Name?.ToString().ToLowerInvariant() ?? id;

        /// <summary>The site and village of one of its workers, or null.</summary>
        internal static WorkLife.Place PlaceOfWorker(Agent a)
        {
            WorkLife wl = WorkLife.Instance;
            if (wl == null || a == null) return null;
            return wl.Places.FirstOrDefault(p => p.Site != null && p.Workers.Any(w => w.Agent == a && !w.Leaving));
        }

        internal bool HelpedToday(WorkSite s) => _helpedDay.TryGetValue(s.Number, out double d) && d == Math.Floor(CampaignTime.Now.ToDays);

        internal int StockLeft(WorkSite s)
        {
            double today = Math.Floor(CampaignTime.Now.ToDays);
            return _stock.TryGetValue(s.Number, out var st) && st.Day == today ? StockPerDay - st.Sold : StockPerDay;
        }

        internal ItemObject Produce(WorkSite s)
        {
            string id = KindOf(s).Item;
            return id.Length == 0 ? null : MBObjectManager.Instance.GetObject<ItemObject>(id);
        }

        internal int Price(Settlement village, ItemObject item)
        {
            Town town = village?.Village?.Bound?.Town;
            int p = town != null ? town.GetItemPrice(item, MobileParty.MainParty, false) : item.Value;
            return Math.Max(1, (int)Math.Round(p * 0.8f));
        }

        /// <summary>Lend a hand: the work starts (the site's own loop on the player), paid when it's done.</summary>
        internal bool StartWork(Agent player, WorkLife.Place p)
        {
            if (_working != null || p?.Site == null || HelpedToday(p.Site) || player.MountAgent != null) return false;
            _working = p.Site;
            _workingVillage = p.Settlement;
            _workAt = player.Position.AsVec2;
            _workLeft = Math.Max(10f, BattleSettings.AliveWorkTaskSeconds);
            _workHealth = player.Health;
            string loop = p.Points.Values.Select(pt => pt.Loop).FirstOrDefault(l => !string.IsNullOrEmpty(l)) ?? "";
            try
            {
                if (loop.Length > 0)
                {
                    var act = ActionIndexCache.Create(loop);
                    if (MBActionSet.CheckActionAnimationClipExists(player.ActionSet, in act)) player.SetActionChannel(0, in act, true);
                }
            }
            catch (Exception) { }
            InformationManager.DisplayMessage(new InformationMessage($"You set to work beside them at {KindOf(p.Site).Work}."));
            Log.Info($"worksite: the player works at {p.Site.Kind} site {p.Site.Number} for {_workLeft:F0} s (loop '{loop}')");
            return true;
        }

        private void TickWork(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || me.MountAgent != null || (me.Position.AsVec2 - _workAt).Length > 3f || me.Health < _workHealth - 0.5f)
            {
                Abandoned++;
                Log.Info($"worksite: the work at {_working.Kind} site {_working.Number} left unfinished");
                InformationManager.DisplayMessage(new InformationMessage("You leave the work unfinished; nobody pays for half a job."));
                EndPose(me);
                _working = null;
                return;
            }
            if ((_workLeft -= dt) > 0f) return;
            WorkSite s = _working;
            Settlement village = _workingVillage;
            _working = null;
            EndPose(me);
            _helpedDay[s.Number] = Math.Floor(CampaignTime.Now.ToDays);
            (string itemId, string skillId, string work) = KindOf(s);
            int coin = 8 + (int)(Hero.MainHero.GetSkillValue(DefaultSkills.Athletics) / 25);
            Hero.MainHero.ChangeHeroGold(coin);
            SkillObject skill = skillId == "Riding" ? DefaultSkills.Riding : skillId == "Scouting" ? DefaultSkills.Scouting : DefaultSkills.Athletics;
            Hero.MainHero.AddSkillXp(skill, 60f);
            string share = "";
            ItemObject item = itemId.Length > 0 ? MBObjectManager.Instance.GetObject<ItemObject>(itemId) : null;
            if (item != null)
            {
                MobileParty.MainParty.ItemRoster.AddToCounts(item, 1);
                share = $" and a share of the {item.Name.ToString().ToLowerInvariant()}";
            }
            string regard = "";
            double week = Math.Floor(CampaignTime.Now.ToDays / 7.0);
            if (village != null && (!_regardWeek.TryGetValue(village.StringId, out double w) || w != week))
            {
                _regardWeek[village.StringId] = week;
                foreach (Hero n in village.Notables.Where(n => n.IsAlive)) ChangeRelationAction.ApplyPlayerRelation(n, 1, false, true);
                regard = village.Notables.Any() ? $"; {village.Name} thinks a little better of you" : "";
            }
            Helped++;
            LastReward = $"{coin} denars, {skill.Name} xp{share}{regard}";
            InformationManager.DisplayMessage(new InformationMessage($"The work at {work} is done: {LastReward}.", Colors.Green));
            Log.Info($"worksite: helped at {s.Kind} site {s.Number} ({village?.Name}): {LastReward}");
        }

        private static void EndPose(Agent me)
        {
            try { if (me != null && me.IsActive()) me.SetActionChannel(0, ActionIndexCache.act_none, true); } catch (Exception) { }
        }

        /// <summary>Buy one of what the site makes at the bound town's price less a fifth.</summary>
        internal bool Buy(WorkLife.Place p)
        {
            ItemObject item = Produce(p.Site);
            if (item == null || StockLeft(p.Site) <= 0) return false;
            int price = Price(p.Settlement, item);
            if (Hero.MainHero.Gold < price)
            {
                InformationManager.DisplayMessage(new InformationMessage($"You haven't the {price} denars."));
                return false;
            }
            Hero.MainHero.ChangeHeroGold(-price);
            MobileParty.MainParty.ItemRoster.AddToCounts(item, 1);
            double today = Math.Floor(CampaignTime.Now.ToDays);
            int sold = _stock.TryGetValue(p.Site.Number, out var st) && st.Day == today ? st.Sold : 0;
            _stock[p.Site.Number] = (today, sold + 1);
            Bought++;
            LastReward = $"1 {item.Name} for {price} denars";
            InformationManager.DisplayMessage(new InformationMessage($"You buy {LastReward}."));
            Log.Info($"worksite: bought at {p.Site.Kind} site {p.Site.Number}: {LastReward} ({StockLeft(p.Site)} left today)");
            return true;
        }

        protected override void OnEndMission() { _working = null; }
    }

    /// <summary>"[F] Lend a hand" / "[F] Buy &lt;produce&gt;" on a work site's villager (alive_work_tasks).</summary>
    public class WorkSiteHandler : IInteractionHandler
    {
        public string Id => "worksite";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}");
            WorkSiteTasks t = WorkSiteTasks.Instance;
            if (!BattleSettings.AliveWorkTasks || t == null || t.Working || player.MountAgent != null || !(target is Agent a)) return false;
            WorkLife.Place p = WorkSiteTasks.PlaceOfWorker(a);
            if (p == null) return false;
            if (!t.HelpedToday(p.Site)) { verb = new TextObject("{=cwe_worksite_help}Lend a hand"); return true; }
            ItemObject item = t.Produce(p.Site);
            if (item == null || t.StockLeft(p.Site) <= 0) return false;
            verb = new TextObject("{=!}" + $"Buy {item.Name} ({t.Price(p.Settlement, item)} denars)");
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            WorkSiteTasks t = WorkSiteTasks.Instance;
            WorkLife.Place p = WorkSiteTasks.PlaceOfWorker(target as Agent);
            if (t == null || p == null) return false;
            return !t.HelpedToday(p.Site) ? t.StartWork(player, p) : t.Buy(p);
        }
    }
}
