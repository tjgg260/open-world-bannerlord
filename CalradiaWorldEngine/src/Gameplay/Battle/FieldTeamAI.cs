using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>The general of a team in a field fight: native's TeamAIGeneral, knowing which side of the MapEvent it fights
    /// for. The world's teams have fixed sides (OpenWorldBattles.AfterStart: the player's is always Defender, the enemy's
    /// always Attacker), and native reads Team.Side for "may this team defend": see <see cref="FieldTeamAI"/>.</summary>
    public sealed class FieldGeneral : TeamAIGeneral
    {
        public readonly bool DefendsInThisFight;
        public Team Mine => Team;

        public FieldGeneral(Mission mission, Team team, bool defends) : base(mission, team)
        {
            DefendsInThisFight = defends;
        }
    }

    /// <summary>CasualtyHandler for the world's fights. BehaviorRetreat.GetAiWeight, TacticCharge.GetTacticWeight and
    /// TeamQuerySystem's remaining power dereference it without a check, and the world never had one: the first tactic
    /// weighed would have thrown inside Team.Tick. Native's own counts in OnAgentRemoved, which arrives on workers in a big
    /// battle, into plain Dictionaries the main thread reads; and by the time WorkerMarshal replays it a frame late the
    /// agent's Formation is cleared. So here its callbacks do nothing and OpenWorldBattles reports each fall on the main
    /// thread, with the formation it noted when the man joined.</summary>
    public sealed class FieldCasualties : CasualtyHandler
    {
        private readonly Dictionary<Formation, int> _counts;
        private readonly Dictionary<Formation, float> _loss;

        public FieldCasualties()
        {
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            _counts = typeof(CasualtyHandler).GetField("_casualtyCounts", Hidden)?.GetValue(this) as Dictionary<Formation, int>;
            _loss = typeof(CasualtyHandler).GetField("_powerLoss", Hidden)?.GetValue(this) as Dictionary<Formation, float>;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow) { }
        public override void OnAgentFleeing(Agent affectedAgent) { }

        /// <summary>A new fight: the sums start again. (The logic stays in the mission between fights, as SiegePower.)</summary>
        public void Reset()
        {
            _counts?.Clear();
            _loss?.Clear();
        }

        public void Add(Formation formation, BasicCharacterObject troop)
        {
            if (formation == null || troop == null || _counts == null || _loss == null) return;
            _counts.TryGetValue(formation, out int n);
            _counts[formation] = n + 1;
            _loss.TryGetValue(formation, out float p);
            _loss[formation] = p + troop.GetPower();
        }
    }

    /// <summary>
    /// The enemy as an army in the player's field fights (battle_settings enemy_formations; tools/design/parity_audit/battles.md
    /// section 3): what native's MissionCombatantsLogic.EarlyStart sets up for a battle mission, installed for one fight on
    /// the world's standing teams and taken off at its end (SiegeAssault.Begin / End and NavalFight.InstallTeamAI are the
    /// same pattern). OpenWorldBattles owns the fight; this owns the teams' AI while it lasts.
    /// <list type="bullet">
    /// <item><b>Only the player's field fights.</b> Shown AI battles share two neutral teams (one general would command them
    /// all as one army) and quests, hideouts and raids stand men on scripted spots; those stay as they were.</item>
    /// <item><b>Sides.</b> Team.Side is fixed, so the tactic options come from the MapEvent's attacker and defender, and
    /// IsDefenseApplicable (native: false unless Team.Side is Defender, which would leave a defending enemy's
    /// TacticDefensiveEngagement at weight 0) is worked out again for a team the MapEvent says defends. What still reads
    /// Team.Side: TacticCharge's weight gives Defender teams +0.33, so a defending enemy is a little less keen to charge
    /// than in native.</item>
    /// <item><b>Tactic options</b> are native's by the side's best Tactics skill, with three left out because on this ground
    /// they cannot be right: TacticDefensiveLine, TacticDefensiveRing and TacticHoldChokePoint choose from scene
    /// TacticalPositions / TacticalRegions, which on a native field map are the terrain's own but here are only the
    /// settlements' siege objects (cleared from the AI below), so they would always weigh 0; and TacticCoordinatedRetreat
    /// asks for flee positions and boundaries the world does not have (Mission.Boundaries is cleared, CellStreamer). A
    /// formation can still break off by BehaviorRetreat: its men run through Agent.Retreat, which OpenWorldFlee answers.</item>
    /// <item><b>The player's team gets a general too</b>, as every team has in native (MissionCombatantsLogic loops them
    /// all). While the player commands, it does nothing: AddTeamAI leaves a player general's formations under him,
    /// FormationAI only applies a behaviour to an AI-controlled formation, and SplitFormationClassIntoGivenNumber does not
    /// touch a formation that is not IsAIOwned. When the player falls, Mission.OnAgentRemoved calls DelegateCommandToAI as it
    /// always did, and now there is someone to delegate to; without it his men stood on his last order. enemy_formations_player_general=0
    /// leaves it out for an A/B.</item>
    /// <item><b>Path searches</b> (the whole-map freezes, OpenWorldFlee's header, AStarCapPatch). Read from the decompile and
    /// the native call graph: no field behaviour or tactic asks for a path itself. BehaviorFlank's one navmesh call is a face
    /// lookup, and only when the mission is not FieldBattle; HoldHighGround's point comes from GetBestSlopeTowardsDirection,
    /// a height sampler with no call out of it; ShootFromCliff needs a tactical position (none); Vanguard only follows the
    /// main formation; ArrangementOrder.CreateStrategicAreas' path query has no caller. The real risk is what those behaviours
    /// <i>return</i>: a Move target behind a town wall or on another part of the navmesh, and every man of the formation then
    /// searches for it in the engine's planner, again and again. So: the A* cap for the fight (AStarCapPatch.Scope, as a siege),
    /// and every AI-controlled formation's order target is checked (<see cref="CheckTargets"/>), with a formation that
    /// was sent somewhere it cannot go falling back to a charge.</item>
    /// <item><b>Relief valve.</b> With enemy_formations_relief_men or more standing, only the enemy_formations_full_ai
    /// AI-controlled formations nearest the player keep the full AI; the others go to BehaviorCharge, which is what the
    /// formations' per-man position work is spared by. One way: a charge does not form up again.</item>
    /// <item><b>Clean end.</b> Native never takes a team's AI off, and leaving it on breaks the next assault: a formation that
    /// still has BehaviorCharge gets no siege behaviours (TeamAISiegeAttacker checks that). So the behaviours go, the enemy's
    /// emptied formations are Reset (orders, arrangement, HasBeenPositioned: otherwise the next fight's men first walk to
    /// where the last fight stood), the player's go back under him.</item>
    /// </list>
    /// Nothing here has run in a game yet (see the perf lane's brief in the commit message).
    /// </summary>
    public sealed class FieldTeamAI
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly PropertyInfo TeamAIProperty = typeof(Team).GetProperty("TeamAI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo BehaviorsField = typeof(FormationAI).GetField("_behaviors", Hidden);
        private static readonly FieldInfo SpecialBehaviorsField = typeof(FormationAI).GetField("_specialBehaviorData", Hidden);
        private static readonly FieldInfo ActiveBehaviorField = typeof(FormationAI).GetField("_activeBehavior", Hidden);
        private static readonly FieldInfo CurrentTacticField = typeof(TeamAIComponent).GetField("_currentTactic", Hidden);
        private static readonly PropertyInfo DeathCount = typeof(TeamQuerySystem).GetProperty(nameof(TeamQuerySystem.DeathCount));
        private static readonly PropertyInfo DeathByRangedCount = typeof(TeamQuerySystem).GetProperty(nameof(TeamQuerySystem.DeathByRangedCount));

        /// <summary>The fight's AI now, or null (one player fight at a time).</summary>
        public static FieldTeamAI Current { get; private set; }

        private readonly Mission _mission;
        private readonly MapEvent _event;
        private readonly Team _player, _enemy;
        private readonly List<Team> _teams = new List<Team>();
        private readonly Sieges.SiegePower _power;
        private readonly FieldCasualties _casualties;
        private readonly Dictionary<Team, TeamAIComponent> _before = new Dictionary<Team, TeamAIComponent>();
        private readonly Dictionary<Formation, bool> _aiControlBefore = new Dictionary<Formation, bool>();
        private readonly Dictionary<Formation, (List<BehaviorComponent> Behaviors, List<object> Special, BehaviorComponent Active)> _behaviorsBefore =
            new Dictionary<Formation, (List<BehaviorComponent>, List<object>, BehaviorComponent)>();
        private readonly Dictionary<Formation, Vec2> _targetChecked = new Dictionary<Formation, Vec2>();
        private readonly HashSet<Formation> _charging = new HashSet<Formation>();
        private string _setUp = "";
        private Mission.MissionTeamAITypeEnum _typeBefore;
        private IDisposable _capScope;
        private float _t, _nextTargets, _nextRelief, _nextHeld, _nextLog = 10f;
        private bool _started, _ended;
        private int _assigned, _badTargets, _relieved, _pathQueries, _logged;
        private int _searchMax, _searchAtCap, _searchSamples;

        public Team Enemy => _enemy;

        /// <summary>No formation of the player's side has men: he stands alone, or his men are down. He is not in a formation
        /// himself (native's player is), so the enemy's formations have none to read, and native's AI assumes one: with a
        /// general above TacticCharge, BehaviorProtectFlank stops and BehaviorAdvance walks to a median target that is not
        /// there. They charge instead, and KeepFightGoing's Engage still applies to them (men with no target to go to are
        /// the case it was written for).</summary>
        public bool PlayerAlone => !_player.HasAnyFormationsIncludingSpecialThatIsNotEmpty();

        /// <summary>Tests (play:formations): the enemy general's tactic now (native's class), or null.</summary>
        public string EnemyTactic => CurrentTacticField?.GetValue(_enemy.TeamAI)?.GetType().Name;

        /// <summary>Tests (play:formations): the enemy's formations with men in them: class, men, active behaviour, held to a charge.</summary>
        public List<(FormationClass Class, int Men, string Behaviour, bool Held)> EnemyFormationsNow() =>
            _enemy.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0)
                .Select(f => (f.FormationIndex, f.CountOfUnits, f.IsAIControlled ? f.AI?.ActiveBehavior?.GetType().Name.Replace("Behavior", "") ?? "none" : "player's", _charging.Contains(f))).ToList();

        /// <summary>Whether this fight gets it: the switch, a field battle, no quest's placement, nobody else's AI on the
        /// mission (a siege assault, a sea battle).</summary>
        public static bool Wanted(Mission mission, MapEvent ev, bool quest) =>
            BattleSettings.EnemyFormations && !quest && ev != null && ev.IsFieldBattle && !Sieges.SiegeModule.FightRunning &&
            mission.MissionTeamAIType == Mission.MissionTeamAITypeEnum.NoTeamAI;

        public FieldTeamAI(Mission mission, MapEvent ev, Team player, Team enemy)
        {
            _mission = mission;
            _event = ev;
            _player = player;
            _enemy = enemy;
            // The open world has no BattlePowerCalculationLogic (it reads an agent spawn logic we do not have) and never had a
            // CasualtyHandler; both stay in the mission between fights, only their sums start again.
            _power = mission.GetMissionBehavior<IBattlePowerCalculationLogic>() as Sieges.SiegePower;
            if (_power == null)
            {
                mission.AddMissionBehavior(_power = new Sieges.SiegePower());
                _power.OnBehaviorInitialize();
            }
            _power.Reset();
            _casualties = mission.GetMissionBehavior<FieldCasualties>();
            if (_casualties == null)
            {
                mission.AddMissionBehavior(_casualties = new FieldCasualties());
                _casualties.OnBehaviorInitialize();
            }
            _casualties.Reset();
        }

        /// <summary>Native counts every troop of the side, reinforcements included (BattlePowerCalculationLogic): call it for
        /// each man before <see cref="Install"/>, and for each late one.</summary>
        public void AddPower(Team team, BasicCharacterObject troop)
        {
            if (team != null && troop != null) _power.Add(team, troop);
        }

        /// <summary>Teams in mission order, as native, once the sums are in.</summary>
        public void Install()
        {
            var clock = Stopwatch.StartNew();
            _typeBefore = _mission.MissionTeamAIType;
            Current = this;
            _mission.MissionTeamAIType = Mission.MissionTeamAITypeEnum.FieldBattle;
            int cap = BattleSettings.EnemyFormationsPathCap;
            if (cap > 0 && AStarCapPatch.Installed) _capScope = AStarCapPatch.Scope(cap);
            if (BattleSettings.SiegeCallProfile)
            {
                Sieges.SiegeCallProfile.PatchOnce();
                Sieges.SiegeCallProfile.Start();
            }
            BattleSideEnum playerSide = _event.PlayerSide;
            var notes = new List<string>();
            foreach (Team t in _mission.Teams.Where(t => t == _enemy || t == _player).ToList())
            {
                if (t == _player && !BattleSettings.EnemyFormationsPlayerGeneral) continue;
                BattleSideEnum side = t == _player ? playerSide : playerSide.GetOppositeSide();
                notes.Add(InstallTeam(t, side));
                _teams.Add(t);
            }
            _setUp = string.Join("; ", notes);
            Log.Info($"field AI: on for {_event.EventType} ({clock.ElapsedMilliseconds} ms): {_setUp}; A* cap {(AStarCapPatch.Installed ? AStarCapPatch.CurrentCap.ToString() : "not installed")}, " +
                     $"relief at {BattleSettings.EnemyFormationsReliefMen} men (full AI for {BattleSettings.EnemyFormationsFullAI} formations)");
        }

        private string InstallTeam(Team t, BattleSideEnum side)
        {
            _before[t] = t.TeamAI;
            foreach (Formation f in t.FormationsIncludingSpecialAndEmpty)
            {
                _aiControlBefore[f] = f.IsAIControlled;
                Snapshot(f);
            }
            // (The team's query system outlives the fight, and the defence rule reads its deaths: this fight's only.)
            DeathCount?.SetValue(t.QuerySystem, 0);
            DeathByRangedCount?.SetValue(t.QuerySystem, 0);
            bool defends = side == BattleSideEnum.Defender;
            var ai = new FieldGeneral(_mission, t, defends);
            // The team AI's constructor takes every TacticalPosition, TacticalRegion and StrategicArea in the mission: here,
            // the siege objects of whatever settlements are loaded, near or not. None of them is this field's.
            ai.TacticalPositions.Clear();
            ai.TacticalRegions.Clear();
            ai.RemoveAllStrategicAreas();
            // The SiegeAssault order: the AI on the team, then the "first unit" set-up for formations that already have men
            // (the player's walkers), then its tactics, so that AddTeamAI's first decision has options.
            TeamAIProperty?.SetValue(t, ai);
            foreach (Formation f in t.FormationsIncludingSpecialAndEmpty.Where(f => f.CountOfUnits > 0).ToList()) ai.OnUnitAddedToFormationForTheFirstTime(f);
            int tactics = Tactics(side, t == _enemy);
            string options = AddOptions(t, tactics, defends);
            t.AddTeamAI(ai, false);
            t.QuerySystem.Expire();
            t.ResetTactic();
            return $"{(t == _player ? "player's team" : "enemy")} ({side} of the MapEvent, Tactics {tactics}): {options}";
        }

        /// <summary>The best Tactics skill among the side's party leaders (native: IBattleCombatant.GetTacticsSkillAmount over
        /// the battle's parties; a party with no hero leading counts 0). enemy_formations_min_tactics is a floor for tests.</summary>
        private int Tactics(BattleSideEnum side, bool enemy)
        {
            int best = 0;
            foreach (MapEventParty p in _event.GetMapEventSide(side).Parties)
            {
                Hero leader = p.Party?.LeaderHero;
                if (leader != null) best = Math.Max(best, leader.GetSkillValue(DefaultSkills.Tactics));
            }
            return enemy ? Math.Max(best, BattleSettings.EnemyFormationsMinTactics) : best;
        }

        /// <summary>MissionCombatantsLogic.EarlyStart's list, by the MapEvent's side (what is left out, and why: the class's summary).</summary>
        private static string AddOptions(Team t, int tactics, bool defends)
        {
            t.AddTacticOption(new TacticCharge(t));
            string list = "charge";
            if (tactics >= 20)
            {
                t.AddTacticOption(new TacticFullScaleAttack(t));
                list += ", full-scale attack";
                if (defends)
                {
                    t.AddTacticOption(new TacticDefensiveEngagement(t));
                    list += ", defensive engagement";
                }
                else
                {
                    t.AddTacticOption(new TacticRangedHarrassmentOffensive(t));
                    list += ", ranged harassment";
                }
            }
            if (tactics >= 50)
            {
                t.AddTacticOption(new TacticFrontalCavalryCharge(t));
                list += ", frontal cavalry charge";
            }
            return list;
        }

        /// <summary>An enemy man into his class's formation, as native's spawn logic and PartyOrders.Assign do for the player's:
        /// fresh spawns, reinforcements, adopted walkers and woken reserves all come through here.</summary>
        public void Assign(Agent a, CharacterObject troop)
        {
            // (Only men: a horse in a formation made native's horse stats throw on the formation's next order, PartyOrders.Assign.)
            if (a == null || troop == null || !a.IsActive() || !a.IsHuman || a.Team != _enemy) return;
            FormationClass fc = _mission.GetAgentTroopClass(_enemy.Side, troop).DefaultClass();
            if (fc >= FormationClass.NumberOfRegularFormations) fc = FormationClass.Infantry;
            if (!a.HasMount) fc = fc.DismountedClass();
            if (a.IsAIControlled && a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
            a.Formation = _enemy.GetFormation(fc);
            _assigned++;
        }

        /// <summary>A man of the fight fell (OpenWorldBattles.OnAgentRemoved: on the main thread when worker_marshal is on).</summary>
        public void OnFallen(Formation home, BasicCharacterObject troop)
        {
            if (WorkerMarshal.OnMainThread) _casualties.Add(home, troop);
        }

        /// <summary>From OpenWorldBattles' half-second update.</summary>
        /// <returns>True when the caller should let go of men ReachabilityGuard holds (see below).</returns>
        public bool Update(float dt, int standing, Vec2 playerAt, int island)
        {
            _t += dt;
            SampleSearches();
            // AddTeamAI's decision came before there were men, and the team's next one is 5 s off: the first choice with them.
            if (!_started && _t >= 1f)
            {
                _started = true;
                foreach (Team t in _teams)
                {
                    t.QuerySystem.Expire();
                    t.ResetTactic();
                }
            }
            if (_t >= _nextTargets)
            {
                _nextTargets = _t + 1f;
                // (From 3 s: both sides' men come up one by one in turns, so by then the player's are on the field if he has any.)
                if (_t >= 3f && PlayerAlone)
                {
                    foreach (Formation f in _enemy.FormationsIncludingEmpty)
                    {
                        if (f.CountOfUnits > 0 && !_charging.Contains(f)) Charge(f, "the player stands alone");
                    }
                }
                KeepCharging();
                CheckTargets(island);
            }
            if (_t >= _nextRelief)
            {
                _nextRelief = _t + 5f;
                Relief(standing, playerAt);
            }
            if (_t >= _nextLog)
            {
                _nextLog = _t + 10f;
                Log.Info(Describe());
                if (BattleSettings.SiegeCallProfile) Sieges.SiegeCallProfile.Report("field fight", false);
            }
            // ReachabilityGuard holds a man whose target was on another part of the navmesh at the target it saw then, and only
            // lets go when that one is reachable: a formation's target moves on, so he would stand there for good.
            if (_t >= _nextHeld)
            {
                _nextHeld = _t + 2f;
                return true;
            }
            return false;
        }

        private IEnumerable<Formation> Commanded()
        {
            foreach (Team t in _teams)
            {
                foreach (Formation f in t.FormationsIncludingEmpty)
                {
                    if (f.CountOfUnits > 0 && f.IsAIControlled) yield return f;
                }
            }
        }

        /// <summary>A formation sent where it cannot get: for each AI-controlled formation not charging, its order's target, each
        /// time that moves on. Another navmesh island is final. On the same island (a town's interior is the same island with
        /// its gate faces off) a straight walk over the navmesh settles most; only when that stops short (a wood, a house) one
        /// real path query a second over all formations, bounded by the fight's A* cap, and none at all if the cap is not in.</summary>
        private void CheckTargets(int island)
        {
            int queries = 1;
            foreach (Formation f in Commanded().ToList())
            {
                if (_charging.Contains(f)) continue;
                MovementOrder order = f.GetReadonlyMovementOrderReference();
                if (order.OrderEnum == MovementOrder.MovementOrderEnum.Charge || order.OrderEnum == MovementOrder.MovementOrderEnum.ChargeToTarget) continue;
                Vec2 to = order.GetPosition(f);
                if (!to.IsValid) continue;
                Vec2 from = f.CachedAveragePosition;
                if ((to - from).LengthSquared < 25f * 25f) continue;
                if (_targetChecked.TryGetValue(f, out Vec2 last) && (last - to).LengthSquared < 15f * 15f) continue;
                string why = WhyNotReachable(f, to, from, island, ref queries, out bool decided);
                if (!decided) continue;
                if (why == null)
                {
                    _targetChecked[f] = to;
                    continue;
                }
                _badTargets++;
                Charge(f, $"order target ({to.x:F0},{to.y:F0}) {why}");
            }
        }

        private string WhyNotReachable(Formation f, Vec2 to, Vec2 from, int island, ref int queries, out bool decided)
        {
            decided = true;
            Scene scene = _mission.Scene;
            var face = PathFaceRecord.NullFaceRecord;
            var at = new Vec3(to.x, to.y, scene.GetTerrainHeight(to, true) + 0.3f);
            scene.GetNavMeshFaceIndex(ref face, at, true);
            if (!face.IsValid()) return null;   // (native's own alternate position for a target off the navmesh; no verdict)
            if (island >= 0 && face.FaceIslandIndex != island) return "is on another part of the navmesh";
            WorldPosition start = f.CachedMedianPosition;
            if (!start.IsValid) return null;
            Vec3 end = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref start, to);
            if (end.IsValid && (end.AsVec2 - to).LengthSquared < 25f) return null;
            if (!AStarCapPatch.Installed || AStarCapPatch.CurrentCap == int.MaxValue) return null;
            if (queries <= 0)
            {
                decided = false;
                return null;
            }
            queries--;
            _pathQueries++;
            WorldPosition goal = new WorldPosition(scene, at);
            if (!scene.GetPathDistanceBetweenPositions(ref start, ref goal, 0f, out float distance)) return "has no path within the A* cap";
            if (distance > (to - from).Length * 3f + 100f) return $"is {distance:F0} m round by path";
            return null;
        }

        /// <summary>The valve: over the men limit, the formations past the nearest N to the player charge.</summary>
        private void Relief(int standing, Vec2 playerAt)
        {
            int limit = BattleSettings.EnemyFormationsReliefMen;
            if (limit <= 0 || standing < limit) return;
            var shaped = Commanded().Where(f => !_charging.Contains(f)).OrderBy(f => (f.CachedAveragePosition - playerAt).LengthSquared).ToList();
            foreach (Formation f in shaped.Skip(BattleSettings.EnemyFormationsFullAI))
            {
                _relieved++;
                Charge(f, $"relief ({standing} men standing)");
            }
        }

        private void Charge(Formation f, string why)
        {
            _charging.Add(f);
            if (_logged++ < 24) Log.Info($"field AI: {f.Team?.Side} formation {f.FormationIndex} ({f.CountOfUnits} men) charges -- {why}");
            AssertCharge(f);
        }

        /// <summary>A tactic's next application resets the formation's weights, so a charging formation's are asserted again.
        /// With every other behaviour at 0 FindBestBehavior weighs only this one; TacticCharge sets it the same way.</summary>
        private static void AssertCharge(Formation f)
        {
            BehaviorCharge charge = f.AI?.GetBehavior<BehaviorCharge>();
            if (charge == null || charge.WeightFactor >= 1000f) return;
            f.AI.ResetBehaviorWeights();
            f.AI.SetBehaviorWeight<BehaviorCharge>(10000f);
        }

        private void KeepCharging()
        {
            foreach (Formation f in _charging)
            {
                if (f.CountOfUnits > 0 && f.IsAIControlled) AssertCharge(f);
            }
        }

        private void SampleSearches()
        {
            int largest = AStarCapPatch.SampleSearches(out int atCap);
            _searchSamples++;
            _searchMax = Math.Max(_searchMax, largest);
            _searchAtCap += atCap;
        }

        /// <summary>The fight's 10 s line: what each general has chosen and each formation is doing, and what the bounds caught.</summary>
        private string Describe()
        {
            var parts = new List<string>();
            foreach (Team t in _teams)
            {
                object tactic = CurrentTacticField?.GetValue(t.TeamAI);
                string formations = string.Join(", ", t.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).Select(f =>
                    $"{f.FormationIndex} {f.CountOfUnits} {(f.IsAIControlled ? f.AI?.ActiveBehavior?.GetType().Name.Replace("Behavior", "") ?? "no behaviour" : "player's")} {f.ArrangementOrder.OrderEnum}" +
                    (_charging.Contains(f) ? " (held to charge)" : "")));
                parts.Add($"{(t == _player ? "player's team" : "enemy")} {tactic?.GetType().Name ?? "no tactic"}: {formations}");
            }
            string line = $"field AI t={_t:F0}: {string.Join("; ", parts)}; assigned {_assigned}, bad targets {_badTargets}, relieved {_relieved}, path queries {_pathQueries}; " +
                          $"A* sampled over its 8 slots: largest {_searchMax} faces, {_searchAtCap} slot samples at the cap in {_searchSamples} samples";
            _searchMax = 0;
            _searchAtCap = 0;
            _searchSamples = 0;
            return line;
        }

        private void Snapshot(Formation f)
        {
            if (f.AI == null || BehaviorsField == null) return;
            var list = BehaviorsField.GetValue(f.AI) as List<BehaviorComponent>;
            var special = SpecialBehaviorsField?.GetValue(f.AI) as System.Collections.IList;
            _behaviorsBefore[f] = (list != null ? new List<BehaviorComponent>(list) : null, special?.Cast<object>().ToList(), f.AI.ActiveBehavior);
        }

        /// <summary>The behaviours the fight added go (BehaviorComponent.Equals compares types: by reference).</summary>
        private void PutBack(Formation f)
        {
            if (f.AI == null || !_behaviorsBefore.TryGetValue(f, out var was)) return;
            if (BehaviorsField?.GetValue(f.AI) is List<BehaviorComponent> list && was.Behaviors != null)
                list.RemoveAll(b => !was.Behaviors.Any(o => ReferenceEquals(o, b)));
            if (SpecialBehaviorsField?.GetValue(f.AI) is System.Collections.IList special && was.Special != null)
            {
                for (int i = special.Count - 1; i >= 0; i--)
                {
                    if (!was.Special.Any(o => ReferenceEquals(o, special[i]))) special.RemoveAt(i);
                }
            }
            if (!ReferenceEquals(f.AI.ActiveBehavior, was.Active))
            {
                try { f.AI.ActiveBehavior?.OnBehaviorCanceled(); } catch (Exception) { }
                ActiveBehaviorField?.SetValue(f.AI, was.Active);
            }
            f.AI.IsMainFormation = false;
            f.AI.Side = FormationAI.BehaviorSide.Middle;
        }

        /// <summary>The fight is over, however it ended. Call before the survivors stand down: the enemy's men leave their
        /// formations here (they fade over a moment, and an emptied formation can be reset), the player's stay in theirs and
        /// PartyPresence takes them back on the march.</summary>
        public void End(List<string> timed = null)
        {
            if (_ended) return;
            _ended = true;
            // battle_end_batch=3: FormationRecache's two prefixes only for this end (none in during the fight).
            bool lazy = BattleSettings.BattleEndRecacheLazy && BattleSettings.BattleEndBatch && FormationRecache.EnsureEndPatches(timed);
            // (The end's patches come out whatever the end's work does: the loop in a try, DropEndPatches in its finally.)
            try
            {
            foreach (Team t in _teams)
            {
                bool wasMine = t == _player;
                try
                {
                    if (t.HasTeamAi) t.ClearTacticOptions();
                    TeamAIProperty?.SetValue(t, _before.TryGetValue(t, out TeamAIComponent before) ? before : null);
                }
                catch (Exception e)
                {
                    Log.Info($"field AI: taking the team AI off failed: {e.GetType().Name}: {e.Message}");
                }
                foreach (Formation f in t.FormationsIncludingSpecialAndEmpty)
                {
                    try
                    {
                        bool underAI = f.IsAIControlled;
                        if (_aiControlBefore.TryGetValue(f, out bool was)) f.SetControlledByAI(was);
                        if (wasMine)
                        {
                            PutBack(f);
                            // (Delegated when the player fell: the general left its own orders on the formation. The movement
                            // and arrangement are PartyOrders' at the fight's end; the rest come back here.)
                            if (underAI && !f.IsAIControlled && f.CountOfUnits > 0)
                            {
                                f.SetFacingOrder(FacingOrder.FacingOrderLookAtEnemy);
                                f.SetFiringOrder(FiringOrder.FiringOrderFireAtWill);
                                f.SetRidingOrder(RidingOrder.RidingOrderFree);
                                f.SetFormOrder(FormOrder.FormOrderWide);
                            }
                            continue;
                        }
                        if (f.CountOfUnits > 0)
                        {
                            // battle_end_batch: native's own batch (as its panic handler's) -- the gaps, the form order and the
                            // query expiries once for the formation; the men leave it in the same order either way.
                            bool batch = BattleSettings.BattleEndBatch;
                            int men = f.CountOfUnits;
                            long at = timed != null ? Stopwatch.GetTimestamp() : 0L;
                            if (batch) f.OnBatchUnitRemovalStart();
                            // battle_end_batch=2: inside that batch, the three cache passes for the first, second-to-last and last man only.
                            bool recache = batch && BattleSettings.BattleEndRecache && FormationRecache.OpenRemoval(f, men);
                            int whole0 = FormationRecache.Whole, centre0 = FormationRecache.CentreOnly, skipped0 = FormationRecache.Skipped,
                                flush0 = FormationRecache.SafetyFlushes + FormationRecache.LateFlushes, high0 = FormationRecache.CountsTooHigh;
                            try
                            {
                                f.ApplyActionOnEachUnitViaBackupList(a =>
                                {
                                    // (A yielded man changed team and stays in the list, CombatTier2.Yield; a failure leaves the formation unreset.)
                                    try { a.Formation = null; } catch (Exception) { }
                                });
                            }
                            finally
                            {
                                if (batch) f.OnBatchUnitRemovalEnd();
                                if (recache) FormationRecache.CloseRemoval();
                            }
                            if (timed != null) timed.Add($"{f.FormationIndex} {men} men {(Stopwatch.GetTimestamp() - at) * 1000.0 / Stopwatch.Frequency:F1} ms" +
                                (recache ? $" (recache: whole {FormationRecache.Whole - whole0}, centre alone {FormationRecache.CentreOnly - centre0}, " +
                                           $"skipped {FormationRecache.Skipped - skipped0}, flushes {FormationRecache.SafetyFlushes + FormationRecache.LateFlushes - flush0}, " +
                                           $"counts too high {FormationRecache.CountsTooHigh - high0})" : ""));
                        }
                        PutBack(f);
                        if (f.CountOfUnits == 0) f.Reset();
                    }
                    catch (Exception e)
                    {
                        Log.Info($"field AI: formation {f.FormationIndex} of the {t.Side} team not restored: {e.GetType().Name}: {e.Message}");
                    }
                }
            }
            }
            finally
            {
                if (lazy)
                {
                    // battle_end_patch_early: out the tick after the end (scheduled here, so a throw above still has them come out).
                    if (BattleSettings.BattleEndPatchEarly) FormationRecache.ScheduleDrop();
                    else FormationRecache.DropEndPatches(timed);
                }
            }
            CloseScope();
            Log.Info($"field AI: off after {_t:F0} s (assigned {_assigned}, bad targets {_badTargets}, relieved {_relieved}, path queries {_pathQueries}; {_setUp})" +
                     (lazy ? (BattleSettings.BattleEndPatchEarly
                         ? $"; the end's patches: in at the results panel ({FormationRecache.LastInMs:F1} ms), out the tick after the end"
                         : $"; the end's patches: in {FormationRecache.LastInMs:F1} ms, out {(FormationRecache.LastOutOk ? $"{FormationRecache.LastOutMs:F1} ms" : "FAILED (left in)")}") : "") +
                     (timed != null ? $"; the men out of the enemy's formations{(BattleSettings.BattleEndBatch ? $" (battle_end_batch={BattleSettings.BattleEndBatchLevel}: in native's batch{(BattleSettings.BattleEndRecache ? $", recache {(lazy ? "in for the end only" : FormationRecache.Active ? "in" : "NOT in: " + FormationRecache.Status)}" : "")})" : "")}: {(timed.Count == 0 ? "none" : string.Join(", ", timed))}" : ""));
            if (BattleSettings.SiegeCallProfile) Sieges.SiegeCallProfile.Report("field fight's end", true);
        }

        /// <summary>The world closing mid-fight: only what outlives the mission.</summary>
        public void Close()
        {
            if (_ended) return;
            _ended = true;
            CloseScope();
        }

        private void CloseScope()
        {
            _mission.MissionTeamAIType = _typeBefore;
            _capScope?.Dispose();
            _capScope = null;
            if (Current == this) Current = null;
        }

        // ---------------------------------------------------------------- patches (only with the switch on)

        private static Action<TeamAIComponent, bool> _setDefenseApplicable;
        private static int _swallowed;

        /// <summary>GameplayHost.ApplyPatches. Off, nothing is patched.</summary>
        public static void Apply(Harmony h)
        {
            if (!BattleSettings.EnemyFormations || h == null) return;
            MethodInfo setter = AccessTools.PropertySetter(typeof(TeamAIComponent), nameof(TeamAIComponent.IsDefenseApplicable));
            _setDefenseApplicable = setter == null ? null : AccessTools.MethodDelegate<Action<TeamAIComponent, bool>>(setter);
            h.Patch(AccessTools.Method(typeof(TeamAIComponent), nameof(TeamAIComponent.CheckIsDefenseApplicable)),
                    postfix: new HarmonyMethod(typeof(FieldTeamAI), nameof(DefensePostfix)));
            // One native AI path not yet walked throwing inside Team.Tick would take the game down. Nothing of this has run: while a
            // field AI is on, an exception from a general's or a formation AI's tick is logged and that tick is lost, not the game.
            h.Patch(AccessTools.Method(typeof(TeamAIComponent), "Tick"), finalizer: new HarmonyMethod(typeof(FieldTeamAI), nameof(TickFinalizer)));
            h.Patch(AccessTools.Method(typeof(FormationAI), nameof(FormationAI.Tick)), finalizer: new HarmonyMethod(typeof(FieldTeamAI), nameof(TickFinalizer)));
        }

        /// <summary>TeamAIComponent.CheckIsDefenseApplicable, for a team the MapEvent says defends whatever its Team.Side:
        /// native's sum again, without its "not the Defender side" exit.</summary>
        private static void DefensePostfix(TeamAIComponent __instance)
        {
            if (!(__instance is FieldGeneral general) || !general.DefendsInThisFight || _setDefenseApplicable == null) return;
            Team team = general.Mine;
            if (team.Side == BattleSideEnum.Defender) return;
            TeamQuerySystem q = team.QuerySystem;
            int members = q.MemberCount;
            float mine = MBMath.ClampFloat((members * q.MaxUnderRangedAttackRatio + q.DeathByRangedCount) / (members + q.DeathCount), 0.05f, 1f);
            int enemies = q.EnemyUnitCount;
            float underFire = 0f;
            int byRanged = 0, deaths = 0;
            foreach (Team other in team.Mission.Teams)
            {
                if (!team.IsEnemyOf(other)) continue;
                TeamQuerySystem o = other.QuerySystem;
                byRanged += o.DeathByRangedCount;
                deaths += o.DeathCount;
                underFire += enemies == 0 ? 0f : o.MaxUnderRangedAttackRatio * ((float)o.MemberCount / (enemies <= 0 ? 1 : enemies));
            }
            int all = enemies + deaths;
            float theirs = MBMath.ClampFloat((enemies * underFire + byRanged) / (all <= 0 ? 1 : all), 0.05f, 1f);
            float ratio = TaleWorlds.Library.MathF.Pow(mine / theirs, 3f * (q.EnemyRangedRatio + q.EnemyRangedCavalryRatio));
            _setDefenseApplicable(__instance, ratio <= 1.5f);
        }

        private static Exception TickFinalizer(Exception __exception, MethodBase __originalMethod)
        {
            if (__exception == null || Current == null) return __exception;
            if (_swallowed++ < 6) Log.Info($"field AI: {__originalMethod?.DeclaringType?.Name}.{__originalMethod?.Name} threw: {__exception}");
            return null;
        }
    }
}
