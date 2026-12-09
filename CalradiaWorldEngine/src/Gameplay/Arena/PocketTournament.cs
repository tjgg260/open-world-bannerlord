using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interiors;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using SandBox.Tournaments;
using SandBox.Tournaments.MissionLogics;
using SandBox.View;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Arena
{
    /// <summary>
    /// A town's tournament in its own arena in the running world, in place of the native tournament mission
    /// (FightTournamentGame.OpenMission -> TournamentMissionStarter.OpenTournamentFightMission, a scene of its own behind
    /// a loading screen). <see cref="ArenaPatches"/> sends the call here; the player walks (or is taken) into the
    /// town's arena pocket and the tournament runs there:
    /// <list type="bullet">
    /// <item>native, unchanged: <c>TournamentBehavior</c> (the brackets, rounds, betting and odds, the prize, the
    /// leaderboard, the campaign events) and its Gauntlet view (<c>MissionGauntletTournamentView</c>: brackets, bet,
    /// join / watch / skip / leave, the winner screen), added to the world mission at run time;</item>
    /// <item>ours: <see cref="PocketTournamentFight"/>, a port of <c>TournamentFightMissionController</c> scoped to the
    /// arena (its spawn points, the fight set only, the arena teams, its own agents) -- native clears every team,
    /// corpse and item of the mission between matches and spawns a second player.</item>
    /// </list>
    /// Leaving (the view's Leave, or walking out of the arena) skips the rest natively (EndTournamentViaLeave) and
    /// closes it; the player stands in the arena where they started.
    /// </summary>
    public sealed class PocketTournament : MissionLogic
    {
        public static PocketTournament Instance => Mission.Current?.GetMissionBehavior<PocketTournament>();
        public static bool Running => Instance != null && Instance._phase != Phase.Idle;

        private enum Phase { Idle, Entering, Running }

        private const float EnterTimeout = 60f;

        private Phase _phase;
        private TournamentGame _game;
        private Settlement _settlement;
        private bool _participating, _closeRequested;
        private string _closeWhy;
        private InteriorInfo _arena;
        private float _t, _since, _enterTry;
        private MissionMode _modeBefore;
        private MissionBehavior _txp;

        /// <summary>The native behaviours while it runs (tests read them).</summary>
        public TournamentBehavior Behavior { get; private set; }
        public PocketTournamentFight Fight { get; private set; }
        public MissionView View { get; private set; }

        // ---- tests and logs
        public int Started { get; private set; }
        public int Closed { get; private set; }
        public string LastClose { get; private set; }

        /// <summary>From the FightTournamentGame.OpenMission prefix: true when the tournament is held here.</summary>
        internal bool TryBegin(TournamentGame game, Settlement settlement, bool participating)
        {
            if (!BattleSettings.WorldTournaments)
            {
                Log.Info($"tournament: {settlement?.StringId ?? "?"} not held in place (world_tournaments=0)");
                return false;
            }
            if (_phase != Phase.Idle || settlement == null || !settlement.IsTown || InteriorsApi.DoorFrame(settlement.StringId, "arena") == null)
            {
                Log.Info($"tournament: {settlement?.StringId ?? "?"} not held in place ({(_phase != Phase.Idle ? "one is running" : "no arena interior")})");
                return false;
            }
            // Arena Overhaul's team tournament (compat_tournaments): its own mission is not held in the pocket (workstream 8, phase 1), so
            // its team state is ended and the lists run as single bracket fights, said aloud, rather than half a team in a plain bracket.
            if (Compat.Tournaments.TournamentCompat.On && TournamentCompatRules.RefuseTeamTournament(Compat.Tournaments.TournamentCompat.TeamTournamentStarted(), false))
            {
                Compat.Tournaments.TournamentCompat.FinishTeamTournament();
                InformationManager.DisplayMessage(new InformationMessage("This arena does not hold team tournaments yet: the lists are fought single."));
            }
            _game = game;
            _settlement = settlement;
            _participating = participating;
            _phase = Phase.Entering;
            _since = _t;
            _enterTry = 0f;
            Log.Info($"tournament: {settlement.Name}'s tournament in its arena -- the player {(participating ? "takes part" : "watches")}");
            return true;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_phase == Phase.Entering)
            {
                try { Enter(dt); }
                catch (Exception e) { Log.Info($"tournament: entering the arena failed: {e}"); _phase = Phase.Idle; }
            }
            else if (_phase == Phase.Running && !_closeRequested)
            {
                // Walking out of the arena is leaving the tournament (the rest is decided without the player).
                if (ArenaPocket.ArenaOf(_settlement.StringId) == null && ArenaPocket.Instance?.Stashed == null) RequestClose("the player left the arena");
            }
        }

        /// <summary>Into the arena pocket (it streams in first if need be; on foot: native doors refuse riders).</summary>
        private void Enter(float dt)
        {
            InteriorInfo arena = ArenaPocket.ArenaOf(_settlement.StringId);
            if (arena != null)
            {
                _arena = arena;
                Open();
                return;
            }
            if (_t - _since > EnterTimeout)
            {
                Log.Info("tournament: the arena never became ready -- not held");
                InformationManager.DisplayMessage(new InformationMessage("The arena isn't ready; the tournament goes on without you."));
                _phase = Phase.Idle;
                return;
            }
            if ((_enterTry -= dt) > 0f) return;
            _enterTry = 0.5f;
            EnterResult r = InteriorsApi.Enter(_settlement.StringId, "arena");
            if (r == EnterResult.Mounted && Mission.MainAgent != null) Interaction.MountToggle.RequestDismount();   // (inside the controller's frame: a flag set here was wiped)
            else if (r == EnterResult.Unavailable)
            {
                Log.Info("tournament: no arena interior after all -- not held");
                _phase = Phase.Idle;
            }
        }

        private void Open()
        {
            ArenaPocket pocket = ArenaPocket.Instance;
            pocket.UseSet(_arena, "tournament_fight");
            _modeBefore = Mission.Mode;
            Fight = new PocketTournamentFight(_settlement, _arena);
            Mission.AddMissionBehavior(Fight);
            Fight.Setup();
            Behavior = new TournamentBehavior(_game, _settlement, Fight, _participating);
            Mission.AddMissionBehavior(Behavior);
            Behavior.AfterStart();   // (added after the mission started: its AfterStart is ours to call)
            _txp = Compat.Tournaments.TournamentCompat.AttachTxp(Mission, Behavior);   // (Tournaments XPanded's observer: its own start-up never sees ours)
            AddView();
            _phase = Phase.Running;
            _closeRequested = false;
            Started++;
            Log.Info($"tournament: {_settlement.Name} -- {Behavior.Rounds.Length} rounds, {Behavior.CurrentRound.Matches.Length} matches in the first, " +
                     $"{Fight.SpawnPointCount} spawn points, prize {_game.Prize?.Name}");
        }

        /// <summary>The native tournament view, given what its AfterStart would have found: the behaviour, and the camera
        /// of the arena (its <c>camera_instance</c>, scoped to the pocket).</summary>
        private void AddView()
        {
            if (!(ScreenManager.TopScreen is MissionScreen screen) || screen.Mission != Mission)
            {
                Log.Info("tournament: no mission screen for the tournament view");
                return;
            }
            MissionView view = SandBoxViewCreator.CreateMissionTournamentView();
            Type t = view.GetType();
            AccessTools.Field(t, "_behavior")?.SetValue(view, Behavior);
            Camera camera = Camera.CreateCamera();
            GameEntity camEntity = ArenaPocket.Instance.Tagged(_arena, "camera_instance").FirstOrDefault();
            if (camEntity != null)
            {
                Vec3 dof = default;
                camEntity.GetCameraParamsFromCameraScript(camera, ref dof);
            }
            else
            {
                // No arena camera: one over the arena, looking down on its centre.
                Vec3 centre = Fight.Centre;
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = centre + new Vec3(0f, -25f, 18f);
                f.rotation.f = (centre - f.origin).NormalizedCopy();
                f.rotation.u = Vec3.Up;
                f.rotation.s = Vec3.CrossProduct(f.rotation.f, f.rotation.u).NormalizedCopy();
                f.rotation.u = Vec3.CrossProduct(f.rotation.s, f.rotation.f);
                camera.Frame = f;
                camera.SetFovVertical(65f * (MathF.PI / 180f), Screen.AspectRatio, 0.1f, 1000f);
            }
            AccessTools.Field(t, "_customCamera")?.SetValue(view, camera);
            screen.AddMissionView(view);
            View = view;
            Log.Info($"tournament: the tournament view is up ({(camEntity != null ? "the arena's camera" : "a camera over the arena")})");
        }

        /// <summary>Closes it at the next application tick (outside the mission's behaviour loop).</summary>
        public void RequestClose(string why)
        {
            if (_phase != Phase.Running || _closeRequested) return;
            _closeRequested = true;
            _closeWhy = why;
        }

        /// <summary>GameplayHost.OnApplicationTick.</summary>
        public static void AppTick()
        {
            PocketTournament p = Instance;
            if (p != null && p._closeRequested) p.Close();
        }

        private void Close()
        {
            _closeRequested = false;
            try
            {
                if (Behavior != null && Behavior.CurrentRoundIndex >= 0 && Behavior.Winner == null && Behavior.CurrentMatch != null)
                {
                    Behavior.EndTournamentViaLeave();   // the rest decided natively (the matches simulated, the prize given)
                }
            }
            catch (Exception e) { Log.Info($"tournament: finishing without the player failed: {e.GetType().Name}: {e.Message}"); }
            string winner = Behavior?.Winner?.Character?.Name?.ToString() ?? "none";
            Fight?.CleanUp();
            if (View != null && ScreenManager.TopScreen is MissionScreen screen)
            {
                try
                {
                    // (Native drops the whole screen after a tournament: its layer is ours to take off.)
                    var layer = AccessTools.Field(View.GetType(), "_gauntletLayer")?.GetValue(View) as ScreenLayer;
                    View.OnMissionScreenFinalize();
                    if (layer != null) screen.RemoveLayer(layer);
                    screen.UnregisterView(View);
                    Mission.RemoveMissionBehavior(View);
                    screen.CustomCamera = null;
                }
                catch (Exception e) { Log.Info($"tournament: removing the view failed: {e.GetType().Name}: {e.Message}"); }
            }
            foreach (MissionBehavior b in new MissionBehavior[] { _txp, Behavior, Fight })
            {
                if (b == null) continue;
                try { Mission.RemoveMissionBehavior(b); }
                catch (Exception e) { Log.Info($"tournament: removing {b.GetType().Name} failed: {e.Message}"); }
            }
            MissionGameModels.Current?.AgentStatCalculateModel?.ResetAILevelMultiplier();
            ArenaPocket.Instance?.RestoreSets();
            ArenaPocket.Instance?.RestorePlayer();
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Tournament)
            {
                Mission.SetMissionMode(_modeBefore == MissionMode.Battle || _modeBefore == MissionMode.Tournament ? MissionMode.StartUp : _modeBefore, false);
            }
            LastClose = $"{_closeWhy}; winner {winner}";
            Log.Info($"tournament: {_settlement?.Name} closed -- {LastClose}");
            Behavior = null;
            Fight = null;
            View = null;
            _txp = null;
            _phase = Phase.Idle;
            Closed++;
        }

        public override void OnRemoveBehavior()
        {
            _phase = Phase.Idle;
            base.OnRemoveBehavior();
        }
    }

    /// <summary>
    /// The fight of a tournament match in the arena pocket: <c>TournamentFightMissionController</c> ported to the
    /// running world. As native: the culture's team weapon templates and the participants' arena clothes, each team at
    /// an arena spawn point, the match over when one team stands, scores, simulated matches, XP for hits. Unlike
    /// native: the arena's spawn points only (not every arena in the world), the arena teams
    /// (<see cref="ArenaPocket.Teams"/>) instead of new ones and Teams.Clear(), its own agents faded instead of
    /// every corpse, item and missile of the mission cleared, and the player fighting in an arena body while their
    /// world agent stands aside (<see cref="ArenaPocket.StashPlayer"/>), Mission.PlayerTeam untouched.
    /// </summary>
    public sealed class PocketTournamentFight : MissionLogic, ITournamentGameBehavior
    {
        private readonly Settlement _settlement;
        private readonly InteriorInfo _arena;
        private CultureObject _culture;
        private TournamentMatch _match;
        private bool _isLastRound, _isSimulated, _forceEndMatch, _cheerStarted;
        private BasicMissionTimer _endTimer, _cheerTimer;
        private List<MatrixFrame> _spawnPoints = new List<MatrixFrame>();
        private List<TournamentParticipant> _aliveParticipants;
        private List<TournamentTeam> _aliveTeams;
        private readonly List<Agent> _agents = new List<Agent>();
        private readonly List<Agent> _mounts = new List<Agent>();

        public int SpawnPointCount => _spawnPoints.Count;
        public Vec3 Centre => _spawnPoints.Count == 0 ? _arena.Entry : _spawnPoints.Aggregate(Vec3.Zero, (s, f) => s + f.origin) * (1f / _spawnPoints.Count);
        public int MatchesFought { get; private set; }
        public IReadOnlyList<Agent> Agents => _agents;

        public PocketTournamentFight(Settlement settlement, InteriorInfo arena)
        {
            _settlement = settlement;
            _arena = arena;
            _culture = settlement.Culture;
        }

        /// <summary>Native AfterStart: the spawn points of the fight set (sp_arena_1..4, else sp_arena).</summary>
        internal void Setup()
        {
            ArenaPocket pocket = ArenaPocket.Instance;
            for (int i = 1; i <= 4; i++)
            {
                MatrixFrame? f = pocket.Frames(_arena, "sp_arena_" + i).Select(x => (MatrixFrame?)x).FirstOrDefault();
                if (f.HasValue) _spawnPoints.Add(f.Value);
            }
            if (_spawnPoints.Count < 4) _spawnPoints = pocket.Frames(_arena, "sp_arena");
            if (_spawnPoints.Count == 0)
            {
                // No tagged spawn points: around the arriving spot, as a last resort.
                for (int i = 0; i < 4; i++)
                {
                    MatrixFrame f = MatrixFrame.Identity;
                    float a = i * MathF.PI / 2f;
                    f.origin = _arena.Entry + new Vec3(MathF.Cos(a) * 8f, MathF.Sin(a) * 8f, 0f);
                    f.rotation.f = new Vec3(-MathF.Cos(a), -MathF.Sin(a), 0f);
                    f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                    _spawnPoints.Add(f);
                }
                Log.Info("tournament: the arena has no tagged spawn points -- four around the entrance");
            }
        }

        private void PrepareForMatch()
        {
            List<Equipment> weapons = GetTeamWeaponEquipmentList(_match.Teams.First().Participants.Count());
            foreach (TournamentTeam team in _match.Teams)
            {
                int n = 0;
                foreach (TournamentParticipant p in team.Participants)
                {
                    p.MatchEquipment = weapons[n % weapons.Count].Clone(false);
                    AddRandomClothes(p);
                    n++;
                }
            }
        }

        public void StartMatch(TournamentMatch match, bool isLastRound)
        {
            _cheerStarted = false;
            _lastHit = _t;
            _stallStage = 0;
            _match = match;
            _isLastRound = isLastRound;
            PrepareForMatch();
            Mission.SetMissionMode(MissionMode.Battle, true);
            IReadOnlyList<Team> pool = ArenaPocket.Instance.Teams;
            int k = 0;
            foreach (TournamentTeam team in _match.Teams)
            {
                Team t = pool[k % pool.Count];
                MatrixFrame spawn = _spawnPoints[k % _spawnPoints.Count];
                // The player first (native order), then the rest of the team.
                foreach (TournamentParticipant p in team.Participants.Where(x => x.Character.IsPlayerCharacter)) Spawn(spawn, p, t, team);
                foreach (TournamentParticipant p in team.Participants.Where(x => !x.Character.IsPlayerCharacter)) Spawn(spawn, p, t, team);
                k++;
            }
            _aliveParticipants = _match.Participants.ToList();
            _aliveTeams = _match.Teams.ToList();
            MatchesFought++;
            Log.Info($"tournament: match {MatchesFought} -- {string.Join(" vs ", _match.Teams.Select(x => string.Join("+", x.Participants.Select(p => p.Character.Name))))}" +
                     $"{(isLastRound ? " (the final)" : "")}");
        }

        private void Spawn(MatrixFrame frame, TournamentParticipant participant, Team team, TournamentTeam tteam)
        {
            frame.Strafe(MBRandom.RandomInt(-2, 2) * 1f);
            frame.Advance(MBRandom.RandomInt(0, 2) * 1f);
            CharacterObject c = participant.Character;
            bool player = c.IsPlayerCharacter;
            Vec2 dir = frame.rotation.f.AsVec2.Normalized();
            AgentBuildData data = new AgentBuildData(new SimpleAgentOrigin(c, -1, null, participant.Descriptor)).Team(team)
                .InitialPosition(in frame.origin).InitialDirection(in dir).Equipment(participant.MatchEquipment)
                .ClothingColor1(tteam.TeamColor).Banner(tteam.TeamBanner)
                .Controller(player ? AgentControllerType.Player : AgentControllerType.AI);
            try
            {
                Agent a = ArenaPocket.Instance.SpawnFighter(data, player);
                if (player) a.Health = c.HeroObject.HitPoints;
                a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
                _agents.Add(a);
                if (a.HasMount) _mounts.Add(a.MountAgent);
            }
            catch (Exception e)
            {
                Log.Info($"tournament: spawning {c.StringId} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private List<Equipment> GetTeamWeaponEquipmentList(int teamSize)
        {
            var list = new List<Equipment>();
            CultureObject culture = _settlement.Culture;
            MBReadOnlyList<CharacterObject> templates = teamSize == 2 ? culture.TournamentTeamTemplatesForTwoParticipant :
                teamSize == 4 ? culture.TournamentTeamTemplatesForFourParticipant : culture.TournamentTeamTemplatesForOneParticipant;
            CharacterObject template = templates != null && templates.Count > 0 ? templates[MBRandom.RandomInt(templates.Count)] :
                TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>(teamSize == 2 ? "tournament_template_empire_two_participant_set_v1" :
                    teamSize == 4 ? "tournament_template_empire_four_participant_set_v1" : "tournament_template_empire_one_participant_set_v1");
            foreach (Equipment e in template.BattleEquipments)
            {
                var copy = new Equipment();
                copy.FillFrom(e, true);
                list.Add(copy);
            }
            if (list.Count == 0) list.Add(new Equipment());
            return list;
        }

        private static void AddRandomClothes(TournamentParticipant participant)
        {
            Equipment armor = Campaign.Current.Models.TournamentModel.GetParticipantArmor(participant.Character);
            for (int i = 5; i < 10; i++)
            {
                EquipmentElement el = armor.GetEquipmentFromSlot((EquipmentIndex)i);
                if (el.Item != null) participant.MatchEquipment.AddEquipmentToSlotWithoutAgent((EquipmentIndex)i, el);
            }
        }

        public void SkipMatch(TournamentMatch match)
        {
            _match = match;
            PrepareForMatch();
            Simulate();
        }

        public bool IsMatchEnded()
        {
            if (_isSimulated || _match == null) return true;
            if ((_endTimer != null && _endTimer.ElapsedTime > 6f) || _forceEndMatch)
            {
                _forceEndMatch = false;
                _endTimer = null;
                return true;
            }
            if (_cheerTimer != null && !_cheerStarted && _cheerTimer.ElapsedTime > 1f)
            {
                OnMatchResultsReady();
                _cheerTimer = null;
                _cheerStarted = true;
                AgentVictoryLogic victory = Mission.GetMissionBehavior<AgentVictoryLogic>();
                if (victory != null)
                {
                    foreach (Agent a in _agents.Where(x => x.IsActive() && x.IsAIControlled)) victory.SetTimersOfVictoryReactionsOnTournamentVictoryForAgent(a, 1f, 3f);
                }
                return false;
            }
            if (_endTimer == null && !CheckIfIsThereAnyEnemies())
            {
                _endTimer = new BasicMissionTimer();
                if (!_cheerStarted) _cheerTimer = new BasicMissionTimer();
            }
            return false;
        }

        private void OnMatchResultsReady()
        {
            string text;
            bool team = _match.QualificationMode != TournamentGame.QualificationMode.IndividualScore;
            if (_match.IsPlayerParticipating())
            {
                if (_match.IsPlayerWinner())
                {
                    text = _isLastRound
                        ? (team ? "{=wOqOQuJl}Round is over, your team survived the final round of the tournament." : "{=Jn0k20c3}Round is over, you survived the final round of the tournament.")
                        : (team ? "{=fkOYvnVG}Round is over, your team is qualified for the next stage of the tournament." : "{=uytwdSVH}Round is over, you are qualified for the next stage of the tournament.");
                }
                else text = team ? "{=MLyBN51z}Round is over, your team is disqualified from the tournament." : "{=lcVauEKV}Round is over, you are disqualified from the tournament.";
            }
            else text = "{=UBd0dEPp}Match is over";
            MBInformationManager.AddQuickInformation(new TextObject(text));
        }

        private bool _ending;
        private float _t, _lastHit, _stallStage;

        /// <summary>A match nobody can finish (the last fighters out of each other's reach, on the arena's edge or
        /// stuck): 30 s without a hit brings those standing together near the centre; 30 s more, it ends on the scores.</summary>
        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_match == null || _ending || _endTimer != null || !CheckIfIsThereAnyEnemies()) return;
            if (_t - _lastHit < 30f) return;
            var standing = _agents.Where(a => a.IsActive() && a.IsHuman).ToList();
            if (_stallStage == 0)
            {
                _stallStage = 1;
                _lastHit = _t;
                Log.Info($"tournament: no blow for 30 s with {standing.Count} standing -- " + string.Join("; ", standing.Select(a =>
                    $"{a.Name} team {a.Team?.TeamIndex} at ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F1}) {(a.HasMount ? "mounted" : "on foot")}, target {a.GetTargetAgent()?.Name.ToString() ?? "none"}, " +
                    $"ctrl {a.Controller}, watch {a.CurrentWatchState}")) + " -- brought to the centre");
                Vec3 centre = Centre;
                var from = new WorldPosition(Mission.Scene, centre);
                int k = 0;
                foreach (Agent a in standing)
                {
                    float ang = k++ * 2f * MathF.PI / Math.Max(1, standing.Count);
                    Vec3 spot = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, centre.AsVec2 + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * 4f);
                    if (spot.IsValid) a.TeleportToPosition(spot);
                }
                return;
            }
            Log.Info($"tournament: still no blow 30 s after bringing them together -- the match ends on its scores ({standing.Count} standing)");
            _forceEndMatch = true;
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_agents.Contains(affectedAgent)) _lastHit = _t;
        }

        public void OnMatchEnded()
        {
            _ending = true;
            foreach (Agent a in _agents.Concat(_mounts).Where(x => x.IsActive()).ToList()) a.FadeOut(true, false);   // (a copy: fading removes them, and OnAgentRemoved edits the list)
            ArenaPocket pocket = ArenaPocket.Instance;
            foreach (Agent a in _agents.Concat(_mounts)) pocket?.Fighters.Remove(a);
            pocket?.RestorePlayer();
            if (Mission.Mode == MissionMode.Battle) Mission.SetMissionMode(MissionMode.StartUp, false);
            _match = null;
            _endTimer = null;
            _cheerTimer = null;
            _isSimulated = false;
            _agents.Clear();
            _mounts.Clear();
            _ending = false;
        }

        /// <summary>The tournament closing: its agents gone, the player back.</summary>
        internal void CleanUp()
        {
            if (_agents.Count > 0 || _mounts.Count > 0) OnMatchEnded();
            else ArenaPocket.Instance?.RestorePlayer();
        }

        private bool CheckIfTeamIsDead(TournamentTeam t) => !_aliveParticipants.Any(p => p.Team == t);

        private void AddScoreToRemainingTeams()
        {
            foreach (TournamentTeam t in _aliveTeams)
            {
                foreach (TournamentParticipant p in t.Participants) p.AddScore(1);
            }
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_ending || _match == null || !WorkerMarshal.IsHuman(affected) || !_agents.Contains(affected) || IsMatchEnded()) return;
            TournamentParticipant participant = _match.GetParticipant(affected.Origin.UniqueSeed);
            if (participant == null) return;
            _aliveParticipants.Remove(participant);
            _agents.Remove(affected);
            ArenaPocket.Instance?.Fighters.Remove(affected);
            if (CheckIfTeamIsDead(participant.Team))
            {
                _aliveTeams.Remove(participant.Team);
                AddScoreToRemainingTeams();
            }
        }

        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon, bool isBlocked, bool isSiegeEngineHit,
                                        in Blow blow, in AttackCollisionData collisionData, float damagedHp, float hitDistance, float shotDifficulty)
        {
            if (affectorAgent == null || !_agents.Contains(affectedAgent)) return;
            if (affectorAgent.IsMount && affectorAgent.RiderAgent != null) affectorAgent = affectorAgent.RiderAgent;
            if (!_agents.Contains(affectorAgent) || affectorAgent.Character == null || affectedAgent.Character == null) return;
            float damage = Math.Min(blow.InflictedDamage, affectedAgent.HealthLimit);
            float ratio = damage / affectedAgent.HealthLimit;
            if (affectedAgent.Origin == null || affectorAgent.Origin == null) return;
            bool horseCharge = affectorAgent.MountAgent != null && blow.AttackType == AgentAttackType.Collision;
            SkillLevelingManager.OnCombatHit((CharacterObject)affectorAgent.Character, (CharacterObject)affectedAgent.Character, null, null, blow.MovementSpeedDamageModifier,
                shotDifficulty, attackerWeapon, 0.5f * ratio, CombatXpModel.MissionTypeEnum.Tournament, affectorAgent.MountAgent != null,
                affectorAgent.Team == affectedAgent.Team, false, damage, affectedAgent.Health < 1f, false, horseCharge, collisionData.IsSneakAttack);
        }

        public bool CheckIfIsThereAnyEnemies()
        {
            Team first = null;
            foreach (Agent a in _agents)
            {
                if (!a.IsHuman || !a.IsActive() || a.Team == null) continue;
                if (first == null) first = a.Team;
                else if (first != a.Team) return true;
            }
            return false;
        }

        private void Simulate()
        {
            _isSimulated = false;
            if (_agents.Count == 0)
            {
                _aliveParticipants = _match.Participants.ToList();
                _aliveTeams = _match.Teams.ToList();
            }
            TournamentParticipant player = _aliveParticipants.FirstOrDefault(x => x.Character == CharacterObject.PlayerCharacter);
            if (player != null)
            {
                // A skipped match the player is in: forfeited.
                foreach (TournamentParticipant p in player.Team.Participants)
                {
                    p.ResetScore();
                    _aliveParticipants.Remove(p);
                }
                _aliveTeams.Remove(player.Team);
                AddScoreToRemainingTeams();
            }
            var power = new Dictionary<TournamentParticipant, Tuple<float, float>>();
            foreach (TournamentParticipant p in _aliveParticipants)
            {
                float attack = 0f, defence = 0f;
                p.Character.GetSimulationAttackPower(out attack, out defence, p.MatchEquipment);
                power[p] = new Tuple<float, float>(attack, defence);
            }
            int i = 0;
            int guard = 0;
            while (_aliveParticipants.Count > 1 && _aliveTeams.Count > 1 && guard++ < 10000)
            {
                i = (i + 1) % _aliveParticipants.Count;
                TournamentParticipant attacker = _aliveParticipants[i];
                int j;
                TournamentParticipant target;
                int tries = 0;
                do
                {
                    j = MBRandom.RandomInt(_aliveParticipants.Count);
                    target = _aliveParticipants[j];
                }
                while ((attacker == target || attacker.Team == target.Team) && ++tries < 100);
                if (tries >= 100) break;
                if (power[target].Item2 - power[attacker].Item1 > 0f)
                {
                    power[target] = new Tuple<float, float>(power[target].Item1, power[target].Item2 - power[attacker].Item1);
                    continue;
                }
                power.Remove(target);
                _aliveParticipants.Remove(target);
                if (CheckIfTeamIsDead(target.Team))
                {
                    _aliveTeams.Remove(target.Team);
                    AddScoreToRemainingTeams();
                }
                if (j < i) i--;
            }
            _isSimulated = true;
        }

        public override InquiryData OnEndMissionRequest(out bool canPlayerLeave)
        {
            canPlayerLeave = true;
            return null;
        }

        public override void OnRemoveBehavior()
        {
            if (_agents.Count > 0 || _mounts.Count > 0) OnMatchEnded();
            base.OnRemoveBehavior();
        }
    }
}
