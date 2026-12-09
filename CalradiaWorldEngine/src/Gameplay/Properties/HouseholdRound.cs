using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// The household's daily round (battle_settings household_round; PropertiesBehavior's "not yet"): the people of your hall and house -- the steward, the
    /// captain of the guard, the chaplain, the scribe, the servant -- no longer stand where they were put all day. While the player is in the pocket, each
    /// walks, by the hour, to the spots of the room that suit his work (the room's own native spots: a desk, a work place, a wall, a guard post, a seat to
    /// read at):
    /// <list type="bullet">
    /// <item>the steward and the scribe at the desk in the morning and the afternoon, at ease at midday, reading in the evening;</item>
    /// <item>the captain on his rounds (a new post every forty-five seconds) in the day, at the door by night;</item>
    /// <item>the chaplain kneeling at dawn and at dusk, reading between;</item>
    /// <item>the servant at the work places of the room, standing by at midday and in the evening.</item>
    /// </list>
    /// Each keeps to a spot nobody else of the household has, stays ninety to a hundred and eighty seconds (the captain forty-five) and faces as the spot
    /// does. Not while he is being talked to.
    /// </summary>
    public class HouseholdRound : MissionLogic
    {
        public static HouseholdRound Instance => Mission.Current?.GetMissionBehavior<HouseholdRound>();
        public static bool Enabled => BattleSettings.HouseholdRound;

        private sealed class Member
        {
            public Agent Agent;
            public HouseholdRole Role;
            public string Period = "";
            public Vec3 Target = Vec3.Invalid;
            public Vec2 Facing;
            public float Until, Reissue;
            public int Leg;
            public bool Kneel;
        }

        private static readonly string[] Desk = { "sp_npc_working_at_desk", "sp_notable_working", "sp_npc_writer_hangout", "sp_notable_dictating", "sp_npc_dictating" };
        private static readonly string[] Work = { "sp_npc_working_while_stand", "sp_npc_working_while_stand_2", "sp_npc_repair_set", "sp_npc_working" };
        private static readonly string[] Wait = { "sp_npc_wait", "sp_npc_wait_wall", "sp_npc_wait_limited", "sp_npc_hangout_set" };
        private static readonly string[] Wall = { "sp_npc_wait_wall", "sp_npc_wait" };
        private static readonly string[] Read = { "sp_npc_sitting_and_reading", "sp_notable_sitting_and_reading", "sp_npc_hangout_set", "sp_npc_wait_wall" };
        private static readonly string[] Post = { "sp_guard", "sp_guard_unarmed", "sp_guard_patrol_simple", "sp_npc_wait_wall" };

        private readonly Dictionary<Agent, Member> _members = new Dictionary<Agent, Member>();
        private List<Interiors.InteriorSpot> _spots = new List<Interiors.InteriorSpot>();
        private string _pocket = "";
        private float _timer, _t, _spotsAt;

        public int Moves { get; private set; }
        public int Members => _members.Count;
        public string Last { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static string PeriodOf(float hour) =>
            hour >= 5f && hour < 8f ? "dawn" : hour >= 8f && hour < 12f ? "morning" : hour >= 12f && hour < 14f ? "midday" : hour >= 14f && hour < 18f ? "afternoon" : hour >= 18f && hour < 22f ? "evening" : "night";

        /// <summary>The kinds of spot a role looks for in a period (ordered by preference), and whether he kneels there.</summary>
        public static string[] Prefs(HouseholdRole role, string period, out bool kneel)
        {
            kneel = false;
            switch (role)
            {
                case HouseholdRole.Steward:
                case HouseholdRole.Scribe:
                    return period == "morning" || period == "afternoon" ? Desk : period == "evening" ? Read : period == "night" ? Wall : Wait;
                case HouseholdRole.Captain:
                    return period == "midday" ? Wait : Post;
                case HouseholdRole.Chaplain:
                    kneel = period == "dawn" || period == "evening";
                    return kneel ? Wall : period == "morning" || period == "afternoon" ? Read : period == "night" ? Wall : Wait;
                default:   // the servant
                    return period == "dawn" || period == "morning" || period == "afternoon" ? Work : period == "night" ? Wall : Wait;
            }
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 2f;
            try { Update(); }
            catch (Exception e) { Log.Info($"properties: household round {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            _members.Clear();
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (!Enabled || me == null || !Interiors.Interiors.IsInside) { _members.Clear(); _pocket = ""; return; }
            // The pocket's spots, read once a visit to a room (Current describes it afresh each time it is asked).
            if (_t >= _spotsAt)
            {
                _spotsAt = _t + 20f;
                Interiors.InteriorInfo here = Interiors.Interiors.Current;
                string key = here == null ? "" : here.SettlementId + "/" + here.LocationId;
                if (key != _pocket) { _pocket = key; _members.Clear(); }
                _spots = here?.SpawnSpots ?? new List<Interiors.InteriorSpot>();
            }
            if (_spots.Count == 0) return;
            string period = PeriodOf(CampaignTime.Now.CurrentHourInDay);
            var present = Household.Present.Where(x => x.Agent.IsActive() && Math.Abs(x.Agent.Position.z - me.Position.z) < 15f && (x.Agent.Position - me.Position).Length < 80f).ToList();
            foreach (Member m in _members.Values.Where(m => !present.Any(p => p.Agent == m.Agent)).ToList()) _members.Remove(m.Agent);
            foreach (var (agent, role) in present)
            {
                if (!_members.TryGetValue(agent, out Member m)) _members[agent] = m = new Member { Agent = agent, Role = role };
                if (InTalk(agent)) continue;
                bool arrived = m.Target.IsValid && (agent.Position.AsVec2 - m.Target.AsVec2).Length < 1.3f;
                if (arrived && m.Facing.IsNonZero()) { agent.LookDirection = new Vec3(m.Facing.x, m.Facing.y, 0f); }
                if (m.Period != period || _t >= m.Until || !m.Target.IsValid) Choose(m, period);
                else if (_t >= m.Reissue && !arrived) { m.Reissue = _t + 15f; TownLife.GoTo(Mission, agent, m.Target, 1.0f); }
                if (arrived && m.Kneel && m.Reissue >= 0f) { m.Reissue = -1f; agent.DisableScriptedMovement(); TownLife.Pose(agent, "act_main_story_conspirator_kneel_down_1", "act_main_story_conspirator_kneel_down_2"); }
            }
        }

        private static bool InTalk(Agent a) =>
            Campaign.Current?.ConversationManager?.IsConversationInProgress == true && Campaign.Current.ConversationManager.OneToOneConversationAgent == (IAgent)a;

        private void Choose(Member m, string period)
        {
            string[] prefs = Prefs(m.Role, period, out bool kneel);
            var taken = _members.Values.Where(o => o != m && o.Target.IsValid).Select(o => o.Target).ToList();
            Interiors.InteriorSpot pick = default;
            bool found = false;
            foreach (string tag in prefs)
            {
                var cand = _spots.Where(s => (s.Name == tag || s.Tags.Contains(tag)) && taken.All(t => (t.AsVec2 - s.Frame.origin.AsVec2).Length > 1.5f)).ToList();
                if (cand.Count == 0) continue;
                // The captain walks the posts in turn; the others take one at random.
                pick = m.Role == HouseholdRole.Captain && period != "midday" && period != "night" ? cand[m.Leg++ % cand.Count] : cand[Rng.Next(cand.Count)];
                found = true;
                break;
            }
            bool changed = m.Period != period;
            m.Period = period;
            m.Kneel = kneel;
            m.Until = _t + (m.Role == HouseholdRole.Captain ? 45f : 90f + (float)Rng.NextDouble() * 90f);
            if (!found) { if (changed) m.Reissue = 0f; return; }
            m.Target = pick.Frame.origin;
            Vec3 f = pick.Frame.rotation.f;
            m.Facing = new Vec2(f.x, f.y);
            m.Reissue = _t + 15f;
            m.Agent.SetActionChannel(0, ActionIndexCache.act_none, true);
            TownLife.GoTo(Mission, m.Agent, m.Target, 1.0f);
            Moves++;
            Last = $"{m.Role} to {(pick.Name ?? "a spot")} ({period})";
        }

        private static readonly Random Rng = new Random(53);
    }
}
