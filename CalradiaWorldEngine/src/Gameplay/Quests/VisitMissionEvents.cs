using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// VC4 pattern 2: quests that act when a settlement mission opens. Natively a visit to a town or village opens a
    /// mission, and its events fire then -- BeforeMissionOpened (quest characters added to the locations), OnMissionStarted
    /// (a quest's mission behaviour, its "first tick"), OnMissionEnded (the quest's verdict: Family Feud and Notable Wants
    /// Daughter Found complete there). In the open world the one mission opened at load. Here those listeners -- of an
    /// allow list of quests only, read off the events' listener lists -- run again per visit:
    /// <list type="bullet">
    /// <item>BeforeMissionOpened + OnMissionStarted once the visit's cast is filled (SettlementPeople.Populated), and
    /// AfterMissionStarted (The Spy Party's four suspects are added to the town centre there; spy_party_suspects), whose
    /// characters go with the visit;</item>
    /// <item>OnMissionStarted again on each location change (into a house: Prodigal Son);</item>
    /// <item>OnMissionEnded as the player leaves, before the visit ends (SettlementPresence.LeavingSettlement): the quests
    /// read flags that their own OnSettlementLeft clears.</item>
    /// </list>
    /// Behaviours a listener adds are tracked and replaced, never doubled, and removed when the visit ends.
    /// <para>Then the characters following the player (LocationEncounter.CharactersAccompanyingPlayer, following at
    /// mission start: Family Feud's culprit) come in at the player's side, as MissionLocationLogic spawns them in every
    /// town or village mission, and follow (FollowAgentBehavior). The world shows the party's own column outside the
    /// settlement; these are the ones a quest takes along into it.</para>
    /// </summary>
    public static class VisitMissionEvents
    {
        /// <summary>The quests (listener owners) whose mission hooks are replayed; the census (tools/re/QUEST_CENSUS.md) and
        /// a read of each listener put them here.</summary>
        public static readonly HashSet<string> Allowed = new HashSet<string>
        {
            "SandBox.Issues.FamilyFeudIssueBehavior+FamilyFeudIssueQuest",
            "SandBox.Issues.ProdigalSonIssueBehavior+ProdigalSonIssueQuest",
            "SandBox.Issues.NotableWantsDaughterFoundIssueBehavior+NotableWantsDaughterFoundIssueQuest",
            "SandBox.Issues.TheSpyPartyIssueQuestBehavior+TheSpyPartyIssueQuest",   // (AfterMissionStarted only)
        };

        private static readonly Dictionary<object, List<MissionBehavior>> Added = new Dictionary<object, List<MissionBehavior>>();
        internal static readonly bool WorldStateAdded = WorldStatics.Register("VisitMissionEvents.Added", Added);
        public static int Runs { get; private set; }
        public static int Calls { get; private set; }
        public static string LastRun = "";

        private static bool _hooked;

        public static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            People.SettlementPeople.Populated += _ => OnVisitBegins();
            People.SettlementPeople.LocationChanged += _ => { MissionStarted("location change"); BringFollowers(); };
            Settlements.SettlementPresence.LeavingSettlement += _ => OnVisitEnds();
        }

        /// <summary>Everything this holds belongs to a mission and a campaign: dropped when the world mission ends (a load, a
        /// quit to the menu mid-visit), or the next drop would send FadeOut to agents of a destroyed mission.</summary>
        public static void Reset()
        {
            foreach (var f in Followers) People.SettlementPeople.Claimed.Remove(f.Character);
            Followers.Clear();
            Added.Clear();
            AfterStartedAdded.Clear();
            People.SettlementPeople.QuestPlaced.Clear();
        }

        private static HashSet<LocationCharacter> VisitCharacters() => new HashSet<LocationCharacter>(
            Settlement.CurrentSettlement?.LocationComplex?.GetListOfLocations().SelectMany(l => l.GetCharacterList()) ?? Enumerable.Empty<LocationCharacter>());

        public static void OnVisitBegins()
        {
            if (!QuestScenes.Enabled) return;
            // The characters a quest places for the visit (Prodigal Son's thugs, Family Feud's) are kept by the dusk and dawn cast redo.
            var before = VisitCharacters();
            CrashTrail.Step("visit events: before mission opened");
            Run(CampaignEvents.BeforeMissionOpenedEvent, null, false, "before mission opened");
            foreach (LocationCharacter lc in VisitCharacters()) if (!before.Contains(lc)) People.SettlementPeople.QuestPlaced.Add(lc);
            CrashTrail.Step("visit events: mission started");
            MissionStarted("visit");
            CrashTrail.Step("visit events: after mission started");
            AfterMissionStarted();
            CrashTrail.Step("visit events: followers");
            SpawnFollowers();
            CrashTrail.Step("visit events: done");
        }

        /// <summary>The characters AfterMissionStarted's listeners added to the visit's locations (they go with the visit: a
        /// second visit's replay would double them).</summary>
        private static readonly List<(Location Location, LocationCharacter Character)> AfterStartedAdded = new List<(Location, LocationCharacter)>();

        /// <summary>AfterMissionStarted for the visit, once (the allowed listeners: The Spy Party adds its four suspects to the
        /// town centre, on a visit to the settlement it picked). What they add is placed by the quest, as BeforeMissionOpened's.</summary>
        private static void AfterMissionStarted()
        {
            if (!BattleSettings.SpyPartySuspects) return;
            var before = new HashSet<LocationCharacter>(VisitCharacters());
            Run(CampaignEvents.AfterMissionStarted, Mission.Current, false, "after mission started");
            foreach (Location l in Settlement.CurrentSettlement?.LocationComplex?.GetListOfLocations() ?? Enumerable.Empty<Location>())
                foreach (LocationCharacter lc in l.GetCharacterList().ToList())
                    if (!before.Contains(lc))
                    {
                        People.SettlementPeople.QuestPlaced.Add(lc);
                        AfterStartedAdded.Add((l, lc));
                    }
        }

        public static void MissionStarted(string why)
        {
            if (!QuestScenes.Enabled) return;
            Run(CampaignEvents.OnMissionStartedEvent, Mission.Current, true, $"mission started ({why})");
        }

        public static void OnVisitEnds()
        {
            if (!QuestScenes.Enabled) return;
            Run(CampaignEvents.OnMissionEndedEvent, Mission.Current, false, "mission ended");
            foreach ((Location l, LocationCharacter lc) in AfterStartedAdded) l.RemoveLocationCharacter(lc);
            AfterStartedAdded.Clear();
            People.SettlementPeople.QuestPlaced.Clear();
            DropFollowers();
            foreach (List<MissionBehavior> l in Added.Values)
                foreach (MissionBehavior b in l)
                    if (b.Mission != null) Mission.Current?.RemoveMissionBehavior(b);
            Added.Clear();
        }

        // ---------------------------------------------------------------- the characters following the player

        private static readonly List<(LocationCharacter Character, Location Location, Agent Agent, bool AddedToLocation)> Followers = new List<(LocationCharacter, Location, Agent, bool)>();
        internal static readonly bool WorldStateFollowers = WorldStatics.Register("VisitMissionEvents.Followers", Reset, () => Followers.Count);
        public static int FollowersSpawned { get; private set; }
        public static IEnumerable<Agent> FollowerAgents => Followers.Select(f => f.Agent).Where(a => a != null && a.IsActive());

        /// <summary>MissionLocationLogic.SpawnCharactersAccompanyingPlayer for the visit: each character following at
        /// mission start, by the player, on the player's team, following.</summary>
        public static void SpawnFollowers()
        {
            LocationEncounter enc = PlayerEncounter.LocationEncounter;
            Mission m = Mission.Current;
            Agent me = Agent.Main;
            if (enc?.CharactersAccompanyingPlayer == null || m == null || me == null) return;
            Location loc = CampaignMission.Current?.Location;
            foreach (AccompanyingCharacter ac in enc.CharactersAccompanyingPlayer.ToList())
            {
                LocationCharacter lc = ac.LocationCharacter;
                if (lc?.Character == null || !ac.IsFollowingPlayerAtMissionStart || Followers.Any(f => f.Character == lc && f.Agent != null && f.Agent.IsActive())) continue;
                if (lc.Character.IsHero && lc.Character.HeroObject.IsWounded) continue;
                if (loc != null && !ac.CanEnterLocation(loc)) continue;
                try
                {
                    bool added = loc != null && !loc.GetCharacterList().Contains(lc);
                    if (added) loc.AddCharacter(lc);
                    People.SettlementPeople.Claimed.Add(lc);
                    Agent standing = People.SettlementPeople.Instance?.Find(lc)?.Agent;
                    if (standing != null && standing.IsActive())
                    {
                        // Already in the cast (a quest character placed in the village): that one follows.
                        standing.TeleportToPosition(NearPlayer(m, me));
                        standing.SetTeam(m.PlayerTeam, true);
                        Follow(standing, me);
                        Followers.Add((lc, loc, standing, added));
                        FollowersSpawned++;
                        Log.Info($"quests: {lc.Character.Name} (in the cast) follows the player");
                        continue;
                    }
                    Vec3 at = NearPlayer(m, me);
                    Vec2 dir = me.LookDirection.AsVec2.Normalized();
                    AgentBuildData data = new AgentBuildData(lc.AgentData).Team(m.PlayerTeam).InitialPosition(in at).InitialDirection(in dir)
                        .CivilianEquipment(lc.UseCivilianEquipment).NoHorses(true);
                    Agent a = m.SpawnAgent(data);
                    if (!string.IsNullOrEmpty(lc.ActionSetCode))
                    {
                        AnimationSystemData anim = data.AgentMonster.FillAnimationSystemData(MBGlobals.GetActionSet(lc.ActionSetCode), lc.Character.GetStepSize(), false);
                        a.SetActionSet(ref anim);
                    }
                    QuestScenes.GiveNavigator(a, lc);
                    lc.AfterAgentCreated?.Invoke(a);
                    Follow(a, me);
                    Followers.Add((lc, loc, a, added));
                    FollowersSpawned++;
                    Log.Info($"quests: {lc.Character.Name} follows the player into {loc?.StringId ?? "the settlement"}");
                }
                catch (Exception e)
                {
                    Log.Info($"quests: {lc.Character?.Name} following the player failed: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        private static void Follow(Agent a, Agent me)
        {
            DailyBehaviorGroup g = a.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>();
            if (g == null) return;
            FollowAgentBehavior follow = g.GetBehavior<FollowAgentBehavior>() ?? g.AddBehavior<FollowAgentBehavior>();
            g.SetScriptedBehavior<FollowAgentBehavior>();
            follow.SetTargetAgent(me);
        }

        private static Vec3 NearPlayer(Mission m, Agent me)
        {
            Vec2 p = m.GetRandomPositionAroundPoint(me.GetWorldPosition().GetNavMeshVec3(), 0.5f, 2f).AsVec2;
            return new WorldPosition(m.Scene, new Vec3(p.x, p.y, me.Position.z + 1f)).GetGroundVec3();
        }

        /// <summary>A location change (a house, back to the street): the followers come along.</summary>
        private static void BringFollowers()
        {
            Mission m = Mission.Current;
            Agent me = Agent.Main;
            if (!QuestScenes.Enabled || m == null || me == null) return;
            foreach (Agent a in FollowerAgents.ToList())
            {
                if (a.Position.DistanceSquared(me.Position) > 15f * 15f) a.TeleportToPosition(NearPlayer(m, me));
            }
        }

        private static void DropFollowers()
        {
            foreach ((LocationCharacter lc, Location loc, Agent a, bool added) in Followers)
            {
                if (a != null && a.IsActive()) a.FadeOut(true, false);
                People.SettlementPeople.Claimed.Remove(lc);
                if (added && loc != null && loc.GetCharacterList().Contains(lc)) loc.RemoveLocationCharacter(lc);
            }
            Followers.Clear();
        }

        /// <summary>The listeners of an MbEvent (its private singly linked list: head first, as Invoke walks it) whose owner
        /// is an allowed quest. A snapshot: a quest may complete (and unsubscribe) while the list runs.</summary>
        public static List<(object Owner, Delegate Action)> Listeners(object mbEvent)
        {
            var res = new List<(object, Delegate)>();
            if (mbEvent == null) return res;
            FieldInfo head = mbEvent.GetType().GetField("_nonSerializedListenerList", BindingFlags.Instance | BindingFlags.NonPublic);
            object rec = head?.GetValue(mbEvent);
            int guard = 0;
            while (rec != null && guard++ < 10000)
            {
                Type t = rec.GetType();
                object owner = t.GetProperty("Owner", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(rec);
                var act = t.GetProperty("Action", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(rec) as Delegate;
                if (owner != null && act != null && (Allowed.Contains(owner.GetType().FullName) || Compat.ModPlacesBehavior.AllowsListener(owner))) res.Add((owner, act));   // (mod_quest_scenes: a mod's quest still going)
                rec = t.GetField("Next", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(rec);
            }
            return res;
        }

        /// <summary>All listeners of an event, for tests (any owner).</summary>
        public static int ListenerCount(object mbEvent)
        {
            FieldInfo head = mbEvent?.GetType().GetField("_nonSerializedListenerList", BindingFlags.Instance | BindingFlags.NonPublic);
            object rec = head?.GetValue(mbEvent);
            int n = 0;
            while (rec != null && n < 10000)
            {
                n++;
                rec = rec.GetType().GetField("Next", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(rec);
            }
            return n;
        }

        private static void Run(object ev, Mission m, bool trackBehaviours, string what)
        {
            if (!(CampaignMission.Current is SandBox.Missions.MissionLogics.CampaignMissionComponent) || Mission.Current == null) return;
            if (PlayerEncounter.LocationEncounter == null && m != null) return;   // (Family Feud's needs the visit's encounter)
            List<(object Owner, Delegate Action)> list = Listeners(ev);
            Runs++;
            LastRun = $"{what}: {list.Count} quest listeners";
            foreach ((object owner, Delegate act) in list)
            {
                if (trackBehaviours && Added.TryGetValue(owner, out List<MissionBehavior> prev))
                {
                    foreach (MissionBehavior b in prev) if (b.Mission != null) Mission.Current.RemoveMissionBehavior(b);   // a re-run replaces, never doubles
                }
                var before = new HashSet<MissionBehavior>(Mission.Current.MissionBehaviors);
                try
                {
                    Calls++;
                    if (act is Action a0) a0();
                    else act.DynamicInvoke(m);
                }
                catch (Exception e)
                {
                    Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                    Log.Info($"quests: {what}: {owner.GetType().Name}.{act.Method.Name} threw {inner.GetType().Name}: {inner.Message}");
                }
                if (trackBehaviours) Added[owner] = Mission.Current.MissionBehaviors.Where(b => !before.Contains(b)).ToList();
            }
            if (list.Count > 0) Log.Info($"quests: replayed {LastRun}");
        }
    }
}
