using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using Helpers;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // ==================================================================== bounty (alive_jobs_bounty)

    /// <summary>
    /// A named outlaw band (ALIVE_WORLD.md 3.3, bounties), as a native issue: a gang leader names the biggest bandit band
    /// near the town and a price. Break it in the field and the bounty is paid; if the band's chief was taken alive he is
    /// handed over at once and it pays double (there is no yield rule on main, so he is any prisoner of the chief's troop
    /// type). Someone else breaking the band ends the job.
    /// </summary>
    public class BountyJobIssue : JobIssueBase
    {
        private static readonly string[] First = { "Garrick", "Black Osric", "Red Hald", "One-Eared Brand", "Sly Tomas", "Mad Ketil", "Old Marn", "Lame Ivor", "Crow Edric", "Hungry Wulf" };
        private static readonly string[] Of = { "the Ford", "the Barrow", "the Greywood", "the Salt Marsh", "the Broken Bridge", "the Hollow" };

        [SaveableField(10)] private MobileParty _band;
        [SaveableField(20)] private string _name;

        public BountyJobIssue(Hero owner, MobileParty band) : base(owner, CampaignTime.DaysFromNow(14f))
        {
            _band = band;
            int h = Math.Abs((band?.StringId ?? "x").GetHashCode());
            _name = First[h % First.Length] + " of " + Of[(h / 7) % Of.Length];
        }

        protected override int RewardGold => (int)((300 + 12 * (_band?.MemberRoster.TotalHealthyCount ?? 10)) * JobsBehavior.PayScale(Town));
        public override TextObject Title => new TextObject($"{{=!}}A price on {_name}");
        public override TextObject Description => new TextObject($"{{=!}}{IssueOwner.Name} wants {_name} and his band broken.");
        public override TextObject IssueBriefByIssueGiver => new TextObject($"{{=!}}{_name} and his men have bled this country dry. The town has put up a price.");
        public override TextObject IssueQuestSolutionExplanationByIssueGiver => new TextObject($"{{=!}}Break his band in the field: {RewardGold} denars, double if you bring him in alive.");

        public override bool IssueStayAliveConditions() => base.IssueStayAliveConditions() && _band != null && _band.IsActive;

        protected override QuestBase GenerateIssueQuest(string questId) => new BountyJobQuest(questId, IssueOwner, CampaignTime.DaysFromNow(14f), RewardGold, _band, _name);
    }

    public class BountyJobQuest : JobQuestBase
    {
        [SaveableField(10)] private MobileParty _band;
        [SaveableField(20)] private string _name;
        [SaveableField(30)] private string _chief;
        [SaveableField(40)] private string _lastSeen;

        public BountyJobQuest(string id, Hero giver, CampaignTime duration, int gold, MobileParty band, string name) : base(id, giver, duration, gold)
        {
            _band = band;
            _name = name;
            _chief = band?.MemberRoster.GetTroopRoster().OrderByDescending(t => t.Character.Tier).Select(t => t.Character.StringId).FirstOrDefault();
            SetDialogs();
            InitializeQuestOnCreation();
        }

        public MobileParty Band => _band;
        public string Name_ => _name;
        public override TextObject Title => new TextObject($"{{=!}}Bounty: {_name}");
        protected override TextObject StartLog => new TextObject($"{{=!}}Break {_name}'s band for {QuestGiver.Name}. Ask after him on the roads.");

        protected override void SetDialogs() => SetOfferAndDiscuss("Find him. The roads will thank you.", $"Any word of {_name}?");

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        protected override void HourlyTick()
        {
            if (!IsOngoing) return;
            if (_band == null || !_band.IsActive) { Failed($"{_name}'s band was broken by someone else."); return; }
            Settlement near = Settlement.All.Where(s => s.IsTown || s.IsVillage || s.IsCastle).OrderBy(s => s.Position.DistanceSquared(_band.Position)).FirstOrDefault();
            if (near != null && near.Name.ToString() != _lastSeen)
            {
                _lastSeen = near.Name.ToString();
                AddLog(new TextObject($"{{=!}}{_name}'s band was last seen near {_lastSeen}."));
            }
        }

        private void OnMapEventEnded(MapEvent e)
        {
            if (!IsOngoing || e == null || !e.IsPlayerMapEvent || e.WinningSide == BattleSideEnum.None || e.WinningSide != e.PlayerSide) return;
            MapEventSide lost = e.GetMapEventSide(e.DefeatedSide);
            if (!lost.Parties.Any(p => p.Party?.MobileParty == _band)) return;
            CharacterObject chief = _chief != null ? MBObjectManager.Instance.GetObject<CharacterObject>(_chief) : null;
            bool alive = chief != null && MobileParty.MainParty.PrisonRoster.GetTroopCount(chief) > 0;
            if (alive)
            {
                MobileParty.MainParty.PrisonRoster.AddToCounts(chief, -1);
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, RewardGold, false);
                Pay($"{_name} is brought in alive and handed to the town's gaoler: double the price.");
            }
            else Pay($"{_name}'s band is broken.");
        }
    }

    // ==================================================================== gate duty traffic (alive_jobs_gate_traffic)

    /// <summary>
    /// The travellers of a gate shift (ALIVE_WORLD.md 3.3): while an ongoing gate-duty job has the player at his post, a
    /// traveller walks up from outside the wall every ~90 s. Most are honest; some carry contraband, some of those offer a
    /// bribe. Wave one through, ask to see the load, take or refuse the coin. A search that finds contraband, or a refused
    /// bribe, is an incident handled (10 denars each at the end); contraband waved through, or coin taken, is checked by
    /// the captain when the shift ends (<see cref="GateDutyJobQuest"/>).
    /// </summary>
    public sealed class GateTraffic : MissionLogic
    {
        public sealed class Arrival
        {
            public Agent Man, Beast;
            public bool Contraband, Bribe, Done, Searched, Arrived, Late;
            public bool Away;              // alive_jobs_gate_traffic_unseen: turned back or shut out -- he walks off, not into the town
            public Vec2 Stop, Inside, Outside;
            public float Born, Left;
            public string Goods = "sacks of grain";
        }

        public static GateTraffic Instance => Mission.Current?.GetMissionBehavior<GateTraffic>();

        private readonly List<Arrival> _arrivals = new List<Arrival>();
        private float _t, _next, _nextArrival = 20f;
        private string _lateFor = "";
        private readonly Dictionary<Agent, Arrival> _of = new Dictionary<Agent, Arrival>();

        public int Spawned { get; private set; }
        /// <summary>Tests and logs (the NPC audit's item 41): travellers that came into being, or faded, where the player could see.</summary>
        public int SpawnedInView { get; private set; }
        public int FadedInView { get; private set; }
        public IReadOnlyList<Arrival> Arrivals => _arrivals;

        public Arrival Of(Agent a) => a != null && _of.TryGetValue(a, out Arrival r) ? r : null;

        internal static GateDutyJobQuest Shift() =>
            Campaign.Current?.QuestManager?.Quests.OfType<GateDutyJobQuest>().FirstOrDefault(q => q.IsOngoing);

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_t < _next) return;
            _next = _t + 1f;
            try
            {
                GateDutyJobQuest q = BattleSettings.AliveJobsGateTraffic ? Shift() : null;
                Agent me = Mission.MainAgent;
                if (q == null || me == null || !me.IsActive())
                {
                    // alive_jobs_gate_traffic_unseen: the shift is over -- those still at the gate walk off and fade once out of sight
                    if (BattleSettings.AliveJobsGateTrafficUnseen && me != null && me.IsActive())
                    {
                        if (Mission.Mode == MissionMode.Conversation) return;   // (after the talk)
                        foreach (Arrival a in _arrivals.ToList()) { if (!a.Done) { a.Done = true; a.Away = true; } Walk(a, me, null); }
                        return;
                    }
                    if (_arrivals.Count > 0) Clear();
                    return;
                }
                bool atPost = (me.Position.AsVec2 - q.Gate).Length < GateDutyJobQuest.Post;
                foreach (Arrival a in _arrivals.ToList()) Walk(a, me, q);
                if (atPost && BattleSettings.AliveJobsGateCurfew && Routines.CurfewGates.Night && _lateFor != q.StringId && _arrivals.All(a => a.Done || a.Late))
                {
                    // The curfew falls on the shift: one late traveller begs to be let in.
                    _lateFor = q.StringId;
                    Arrival late = Spawn(q, true);
                    if (late != null) InformationManager.DisplayMessage(new InformationMessage("The curfew bell. The gate is yours to keep shut.", Colors.Yellow));
                }
                else if (atPost && _t >= _nextArrival && _arrivals.Count(a => !a.Done) < 2 && !(BattleSettings.AliveJobsGateCurfew && Routines.CurfewGates.Night)) Spawn(q);
            }
            catch (Exception e)
            {
                Log.Info($"gate traffic: {e.GetType().Name}: {e.Message}");
                _next = _t + 10f;
            }
        }

        protected override void OnEndMission() => Clear();

        private void Clear()
        {
            foreach (Arrival a in _arrivals)
            {
                foreach (Agent g in new[] { a.Man, a.Beast }) { try { if (g != null && g.IsActive()) g.FadeOut(true, true); } catch (Exception) { } _of.Remove(g); }
            }
            _arrivals.Clear();
        }

        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            foreach (float r in new[] { 0f, 2f, 5f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    Vec2 c = p + new Vec2((float)Math.Cos(k * Math.PI / 4), (float)Math.Sin(k * Math.PI / 4)) * r;
                    float h = scene.GetTerrainHeight(c, true);
                    var face = PathFaceRecord.NullFaceRecord;
                    foreach (float lift in new[] { 0.3f, 1f, 2f })
                    {
                        scene.GetNavMeshFaceIndex(ref face, new Vec3(c.x, c.y, h + lift), true);
                        if (face.IsValid()) return new Vec3(c.x, c.y, h + lift);
                    }
                }
            }
            return Vec3.Invalid;
        }

        public Arrival Spawn(GateDutyJobQuest q, bool late = false)
        {
            Settlement town = q.GateTown;
            Agent me = Mission.MainAgent;
            if (town == null || me == null) return null;
            Vec2 centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (q.Gate - centre).Normalized();
            if (!outward.IsNonZero()) outward = new Vec2(1f, 0f);
            var rnd = new Random((int)(_t * 10f) ^ Spawned);
            double roll = rnd.NextDouble();
            var a = new Arrival { Contraband = !late && roll < 0.4, Born = _t, Late = late };
            a.Bribe = a.Contraband && roll < 0.15;
            a.Goods = a.Contraband ? new[] { "bundles of spears under the straw", "crates of mail shirts", "a cart of blades packed in flour" }[rnd.Next(3)] : new[] { "sacks of grain", "barrels of wine", "bolts of linen", "crates of pottery" }[rnd.Next(4)];
            Vec2 from = q.Gate + outward * 110f;
            if (BattleSettings.AliveJobsGateTrafficUnseen)
            {
                // Out of the player's sight on the approach (110-230 m out), or no traveller this time (tried again in 10 s).
                Vec2 hidden = Vec2.Invalid;
                foreach (float r in new[] { 110f, 140f, 170f, 200f, 230f })
                {
                    Vec3 p = OnNavmesh(q.Gate + outward * r);
                    if (p.IsValid && AlivePeople.Hidden(p)) { hidden = q.Gate + outward * r; break; }
                }
                if (!hidden.IsValid) { _nextArrival = _t + 10f; return null; }
                from = hidden;
            }
            a.Stop = me.Position.AsVec2 + outward * 3.5f;
            a.Inside = centre;
            a.Outside = from;
            CultureObject culture = town.Culture;
            CharacterObject c = rnd.Next(2) == 0 ? culture.Townsman : culture.Villager;
            Vec3 at = OnNavmesh(from);
            if (c == null || !at.IsValid) return null;
            try
            {
                Vec2 dir = -outward;
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir).CivilianEquipment(true).NoHorses(true).Controller(AgentControllerType.AI);
                a.Man = Mission.SpawnAgent(data);
                _of[a.Man] = a;
                ItemObject mule = MBObjectManager.Instance.GetObject<ItemObject>("mule");
                Vec3 behind = OnNavmesh(from + outward * 2.5f);
                if (mule != null && behind.IsValid)
                {
                    a.Beast = Mission.SpawnMonster(new ItemRosterElement(mule, 1), default(ItemRosterElement), in behind, in dir);
                    if (a.Beast != null) { a.Beast.SetAgentFlags(a.Beast.GetAgentFlags() & ~AgentFlag.CanWander); _of[a.Beast] = a; }
                }
            }
            catch (Exception e)
            {
                Log.Info($"gate traffic: a traveller could not be spawned: {e.Message}");
                return null;
            }
            _arrivals.Add(a);
            Spawned++;
            if (!AlivePeople.Hidden(at)) SpawnedInView++;
            _nextArrival = _t + 90f;
            Log.Info($"gate traffic: a traveller with {a.Goods} comes up to {town.Name}'s gate{(a.Contraband ? " (contraband)" : "")}{(a.Bribe ? " (and a bribe)" : "")}");
            return a;
        }

        private void Walk(Arrival a, Agent me, GateDutyJobQuest q)
        {
            if (a.Man == null || !a.Man.IsActive()) { Drop(a); return; }
            if (a.Done)
            {
                if (BattleSettings.AliveJobsGateTrafficUnseen)
                {
                    // Through the gate (or, turned back, away up the road), faded only once out of sight (at most 2 min).
                    Vec2 to = a.Away ? a.Outside : a.Inside;
                    if (a.Left == 0f) { a.Left = _t; a.Man.SetMaximumSpeedLimit(-1f, false); Move(a.Man, to); if (a.Beast != null) Move(a.Beast, to); }
                    if (_t - a.Left > 2f && (AlivePeople.Hidden(a.Man.Position) || _t - a.Left > 120f)) Drop(a);
                    return;
                }
                // Through the gate and away.
                if (a.Left == 0f) { a.Left = _t; Move(a.Man, a.Inside); if (a.Beast != null) Move(a.Beast, a.Inside); }
                if (_t - a.Left > 14f) Drop(a);
                return;
            }
            if (a.Arrived) return;
            if ((a.Man.Position.AsVec2 - a.Stop).Length < 3f)
            {
                a.Arrived = true;
                a.Man.DisableScriptedMovement();
                a.Man.SetMaximumSpeedLimit(-1f, false);
                if (a.Beast != null) a.Beast.DisableScriptedMovement();
                return;
            }
            Move(a.Man, a.Stop);
            if (a.Beast != null) Move(a.Beast, a.Stop + (a.Man.Position.AsVec2 - a.Stop).Normalized() * 2.5f);
        }

        private void Move(Agent g, Vec2 to)
        {
            if (g == null || !g.IsActive()) return;
            Vec3 at = OnNavmesh(to);
            if (!at.IsValid) return;
            var wp = new WorldPosition(Mission.Scene, at);
            g.SetMaximumSpeedLimit(1.5f, false);
            g.SetScriptedPosition(ref wp, false);
        }

        private void Drop(Arrival a)
        {
            if (a.Man != null && a.Man.IsActive() && !AlivePeople.Hidden(a.Man.Position)) FadedInView++;
            foreach (Agent g in new[] { a.Man, a.Beast })
            {
                try { if (g != null && g.IsActive()) g.FadeOut(true, true); } catch (Exception) { }
                if (g != null) _of.Remove(g);
            }
            _arrivals.Remove(a);
        }

        // ---------------------------------------------------------------- the talk

        public static void AddDialogs(CampaignGameStarter st)
        {
            st.AddDialogLine("cwe_gate_start", "start", "cwe_gate", "{=!}{CWE_GATE_GREET}", IsArrival, null, 200);
            st.AddPlayerLine("cwe_gate_pass", "cwe_gate", "cwe_gate_r", "{=cwe_gate_pass}On you go.", null, Pass);
            st.AddPlayerLine("cwe_gate_search", "cwe_gate", "cwe_gate_r", "{=cwe_gate_search}Open your load. I'll see for myself.", () => !Cur.Searched && !Cur.Late, Search);
            st.AddPlayerLine("cwe_gate_shut", "cwe_gate", "cwe_gate_r", "{=cwe_gate_shut}The gate is shut till dawn. Sleep under the wall.", () => Cur.Late, ShutOut);
            st.AddPlayerLine("cwe_gate_late_in", "cwe_gate", "cwe_gate_r", "{=cwe_gate_late_in}(Take the coin and open the wicket.)", () => Cur.Late, LetLateIn);
            st.AddPlayerLine("cwe_gate_take", "cwe_gate", "cwe_gate_r", "{=cwe_gate_take}(Take the coin and wave him through.)", () => Cur.Bribe && !Cur.Searched, TakeBribe);
            st.AddPlayerLine("cwe_gate_refuse", "cwe_gate", "cwe_gate_r", "{=cwe_gate_refuse}Put your coin away. Open the load.", () => Cur.Bribe && !Cur.Searched, RefuseBribe);
            st.AddDialogLine("cwe_gate_r", "cwe_gate_r", "close_window", "{=!}{CWE_GATE_ANSWER}", null, null);
        }

        private static Arrival Cur;

        private static bool IsArrival()
        {
            GateTraffic g = Instance;
            if (g == null || !BattleSettings.AliveJobsGateTraffic || Shift() == null) return false;
            Agent a = (Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent;
            Arrival r = g.Of(a);
            if (r == null || r.Done || a != r.Man) return false;
            Cur = r;
            Settlement town = Shift().GateTown;
            string greet = r.Late ? $"Captain, please, the bell has gone but I've a sick child in {town?.Name}! Thirty denars for the favour... (He holds the coins out.)" : r.Bribe
                ? $"Business in {town?.Name}, captain. {char.ToUpper(r.Goods[0])}{r.Goods.Substring(1)}. (He presses twenty denars into your hand.) For your trouble. Say nothing of the load."
                : r.Contraband ? $"Business in {town?.Name}, captain. Just {r.Goods}, nothing to trouble you."
                : $"Business in {town?.Name}, captain. {char.ToUpper(r.Goods[0])}{r.Goods.Substring(1)}, and nothing else.";
            MBTextManager.SetTextVariable("CWE_GATE_GREET", greet);
            return true;
        }

        private static void Answer(string t) => MBTextManager.SetTextVariable("CWE_GATE_ANSWER", t);

        private static void Pass()
        {
            GateDutyJobQuest q = Shift();
            if (Cur.Contraband && !Cur.Searched) { q?.LetThrough(); Answer("Thank you, captain. Good day to you."); }
            else Answer("Good day to you, captain.");
            Cur.Done = true;
        }

        private static void Search()
        {
            GateDutyJobQuest q = Shift();
            Cur.Searched = true;
            if (Cur.Contraband)
            {
                q?.Dealt();
                Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, 10f);
                Answer($"(He mutters, and hands over {Cur.Goods}. You turn him back from the gate.)");
                Cur.Contraband = false;
                Cur.Away = true;
            }
            else Answer("There. Nothing but what I said. Satisfied?");
            Cur.Done = true;
        }

        private static void ShutOut()
        {
            Shift()?.Dealt();
            Answer("Heaven keep you, captain... I'll wait by the wall.");
            Cur.Done = true;
            Cur.Away = true;
            Cur.Late = false;
        }

        private static void LetLateIn()
        {
            GateDutyJobQuest q = Shift();
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 30, false);
            q?.Bribed();
            q?.LetThrough();   // a breach of the curfew: the captain will hear
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, -10);
            Answer("Bless you, captain!");
            Cur.Done = true;
            Cur.Late = false;
        }

        private static void TakeBribe()
        {
            GateDutyJobQuest q = Shift();
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 20, false);
            q?.Bribed();
            q?.LetThrough();
            TraitLevelingHelper_Honor(-20);
            Answer("A pleasure, captain.");
            Cur.Done = true;
        }

        private static void TraitLevelingHelper_Honor(int xp) => TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, xp);

        private static void RefuseBribe()
        {
            Search();
            TraitLevelingHelper_Honor(15);
        }
    }

    /// <summary>"Talk" to a traveller at the gate post.</summary>
    public class GateArrivalHandler : IInteractionHandler
    {
        public string Id => "gate-traffic";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            GateTraffic g = GateTraffic.Instance;
            if (g == null || !BattleSettings.AliveJobsGateTraffic || !(target is Agent a) || !a.IsActive() || !a.IsHuman) return false;
            GateTraffic.Arrival r = g.Of(a);
            return r != null && r.Man == a && r.Arrived && !r.Done && Happenings.AnimationReady(a) &&
                   Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
        }

        public bool Interact(Agent player, IFocusable target) =>
            target is Agent a && Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(a);
    }
}
