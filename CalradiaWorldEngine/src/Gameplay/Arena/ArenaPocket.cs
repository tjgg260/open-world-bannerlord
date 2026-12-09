using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interiors;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Arena
{
    /// <summary>
    /// What tournaments (<see cref="PocketTournament"/>) and practice fights (<see cref="ArenaPractice"/>) share in a
    /// town's arena, the interior pocket Gameplay/Interiors streams above the town (its own native arena scene: every
    /// set, spawn point and camera of it):
    /// <list type="bullet">
    /// <item>the arena's entities by tag, scoped to the pocket (native looks them up scene-wide; in the open world that
    /// is every town's arena and more);</item>
    /// <item>the arena sets (<c>arena_set</c>: tournament fight, practice, archery, jousting) -- native deletes all but
    /// the one in use; here the others are hidden while it is in use, and shown again after;</item>
    /// <item>a fixed pool of arena teams, hostile only to each other (the world's teams can't be removed or cleared, as
    /// native arena code does between matches);</item>
    /// <item>arena fighters are knocked out, never killed (native ArenaAgentStateDeciderLogic, scoped to them);</item>
    /// <item>the player's own world agent stands aside while the player fights in an arena body of their own (native
    /// spawns one per match): hidden and still where it stood, and it takes control back afterwards.</item>
    /// </list>
    /// </summary>
    public sealed class ArenaPocket : MissionLogic, IAgentStateDecider
    {
        public static ArenaPocket Instance => Mission.Current?.GetMissionBehavior<ArenaPocket>();

        /// <summary>Agents of an arena fight (tournament or practice): knocked out, never killed.</summary>
        internal readonly HashSet<Agent> Fighters = new HashSet<Agent>();

        /// <summary>Agents a blow must kill (Gameplay/Alive/Executions: the condemned). The mission asks only its first
        /// IAgentStateDecider, this one; without it the native roll left a beheaded bandit "Unconscious".</summary>
        public static readonly HashSet<Agent> Doomed = new HashSet<Agent>();
        internal static readonly bool WorldStateDoomed = WorldStatics.Register("ArenaPocket.Doomed", Doomed);

        public AgentState GetAgentState(Agent affected, float deathProbability, out bool usedSurgery)
        {
            usedSurgery = false;
            if (Doomed.Remove(affected)) return AgentState.Killed;
            if (Fighters.Contains(affected)) return AgentState.Unconscious;
            // Outside an arena fight: the combat mechanics decide spared and finished men (the first decider wins).
            return Combat.CombatMechanics.Instance?.GetAgentState(affected, deathProbability, out usedSurgery) ?? AgentState.None;   // None: the native roll
        }

        // ------------------------------------------------------------------ the pocket and its entities

        /// <summary>The town's arena pocket, if the player is in it.</summary>
        public static InteriorInfo ArenaOf(string settlementId)
        {
            InteriorInfo inside = InteriorsApi.Current;
            if (inside != null && inside.SettlementId == settlementId && inside.LocationId == "arena") return inside;
            // A town whose arena is its own ring (interiors_in_buildings, InBuildings.Ring): on its floor.
            return inside == null ? InteriorsApi.RingArena(settlementId) : null;
        }

        /// <summary>Every entity of the pocket (its piece roots and all their descendants).</summary>
        public static IEnumerable<GameEntity> Entities(InteriorInfo arena)
        {
            var stack = new Stack<GameEntity>(arena.Entities.Where(e => e != null));
            while (stack.Count > 0)
            {
                GameEntity e = stack.Pop();
                yield return e;
                foreach (GameEntity c in e.GetChildren()) stack.Push(c);
            }
        }

        /// <summary>The pocket's entities with a tag, those inside hidden arena sets left out.</summary>
        public IEnumerable<GameEntity> Tagged(InteriorInfo arena, string tag) =>
            Entities(arena).Where(e => e.HasTag(tag) && !InHiddenSet(e));

        private bool InHiddenSet(GameEntity e)
        {
            for (GameEntity p = e; p != null; p = p.Parent)
            {
                if (_hidden.Contains(p)) return true;
            }
            return false;
        }

        private readonly List<GameEntity> _hidden = new List<GameEntity>();

        /// <summary>Shows the arena set tagged with the first of <paramref name="setTags"/> found and hides the others
        /// (native deletes them). Returns the set used, or null if the arena has no sets.</summary>
        public GameEntity UseSet(InteriorInfo arena, params string[] setTags)
        {
            RestoreSets();
            var sets = Entities(arena).Where(e => e.HasTag("arena_set")).ToList();
            GameEntity keep = null;
            foreach (string t in setTags)
            {
                keep = sets.FirstOrDefault(s => s.HasTag(t)) ?? sets.FirstOrDefault(s => Descends(s, t));
                if (keep != null) break;
            }
            foreach (GameEntity s in sets.Where(s => s != keep))
            {
                s.SetVisibilityExcludeParents(false);
                try { s.SetPhysicsState(false, true); } catch (Exception) { }
                _hidden.Add(s);
            }
            Log.Info($"arena: {arena.SettlementId} arena -- {sets.Count} sets, using {(keep != null ? string.Join("/", setTags.Where(t => keep.HasTag(t) || Descends(keep, t)).Take(1)) : "none found")}, {_hidden.Count} hidden");
            return keep;
        }

        private static bool Descends(GameEntity root, string tag) => root.GetChildren().Any(c => c.HasTag(tag) || Descends(c, tag));

        /// <summary>The other sets back as they were.</summary>
        public void RestoreSets()
        {
            foreach (GameEntity s in _hidden)
            {
                try
                {
                    s.SetVisibilityExcludeParents(true);
                    s.SetPhysicsState(true, true);
                }
                catch (Exception e) { Log.Info($"arena: restoring a set failed: {e.Message}"); }
            }
            _hidden.Clear();
        }

        /// <summary>Spawn frames with a tag (rotation upright, as native orthonormalises them).</summary>
        public List<MatrixFrame> Frames(InteriorInfo arena, string tag) => Tagged(arena, tag).Select(e =>
        {
            MatrixFrame f = e.GetGlobalFrame();
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return f;
        }).ToList();

        // ------------------------------------------------------------------ teams

        private List<Team> _teams;

        /// <summary>Five arena teams, each hostile to the others and to nobody else. Created once per world mission.</summary>
        public IReadOnlyList<Team> Teams
        {
            get
            {
                if (_teams == null)
                {
                    uint[] colors = { 0xFFB03030u, 0xFF3050B0u, 0xFF30A040u, 0xFFC0A020u, 0xFF8040A0u };
                    _teams = colors.Select(c => Mission.Teams.Add(BattleSideEnum.None, c, 0xFFFFFFFFu, null, false, false, false)).ToList();
                    for (int i = 0; i < _teams.Count; i++)
                    {
                        for (int j = i + 1; j < _teams.Count; j++) _teams[i].SetIsEnemyOf(_teams[j], true);
                    }
                    Log.Info($"arena: {_teams.Count} arena teams made ({Mission.Teams.Count} teams in the world now)");
                }
                return _teams;
            }
        }

        // ------------------------------------------------------------------ the player standing aside

        private Agent _stashed;
        private Agent.MortalityState _stashedMortality;

        /// <summary>The player's world agent, while an arena body fights for them (null otherwise).</summary>
        public Agent Stashed => _stashed;

        /// <summary>The world agent stands aside: still, hidden, unhurt, out of control -- the next agent spawned with
        /// the player's controller becomes the main agent.</summary>
        public void StashPlayer()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || me == _stashed || Fighters.Contains(me)) return;
            _stashed = me;
            _stashedMortality = me.CurrentMortalityState;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            me.Controller = AgentControllerType.None;
            me.AgentVisuals?.SetVisible(false);
            me.MountAgent?.AgentVisuals?.SetVisible(false);
            Log.Info("arena: the player's world agent stands aside for the arena");
        }

        /// <summary>The world agent takes control again (where it stood), the arena body gone.</summary>
        public void RestorePlayer()
        {
            Agent me = _stashed;
            _stashed = null;
            if (me == null || !me.IsActive())
            {
                if (Mission.MainAgent == null) Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                return;
            }
            me.AgentVisuals?.SetVisible(true);
            me.MountAgent?.AgentVisuals?.SetVisible(true);
            me.SetMortalityState(_stashedMortality);
            me.Controller = AgentControllerType.Player;   // (sets Mission.MainAgent)
            Log.Info("arena: the player's world agent back in control");
        }

        // ------------------------------------------------------------------ shared spawn

        /// <summary>An arena fighter: knocked out rather than killed, left to the arena's own AI (no reachability holds).</summary>
        public Agent SpawnFighter(AgentBuildData data, bool player)
        {
            if (player) StashPlayer();
            Agent a = Mission.SpawnAgent(data);
            Fighters.Add(a);
            if (a.MountAgent != null) Fighters.Add(a.MountAgent);
            if (!player)
            {
                a.SetWatchState(Agent.WatchState.Alarmed);
                a.SetAutomaticTargetSelection(true);
            }
            return a;
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            // (Removed fighters stay in the set until their fight forgets them: the decider has already run.)
            if (affected == _stashed) _stashed = null;
        }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Func<Agent, bool> before = ReachabilityGuard.Exempt;
            ReachabilityGuard.Exempt = a => Fighters.Contains(a) || before?.Invoke(a) == true;
        }

        public override void OnRemoveBehavior()
        {
            RestoreSets();
            Fighters.Clear();
            base.OnRemoveBehavior();
        }
    }
}
