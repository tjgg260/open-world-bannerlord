using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Arena;
using CalradiaWorldEngine.Gameplay.Interiors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Engine;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// A duel a quest asks for (CampaignMission.OpenArenaDuelMission: The Spy Party's "I challenge you"), in place.
    /// Native ArenaDuelMissionController spawns the two in a town's arena at two sp_arena points with the given health,
    /// and calls the quest back with the winner when either falls. Here:
    /// <list type="bullet">
    /// <item>in a town with an arena pocket: into the arena (Interiors.Enter, waiting for it to load), the tournament set,
    /// an arena body for the player (ArenaPocket: knocked out, never killed; the world agent stands aside) and the
    /// opponent on two of the arena's team pool;</item>
    /// <item>elsewhere (no arena, or it doesn't load in 60 s): on the spot, the player's own agent and the opponent 6 m
    /// ahead, on the same team pool.</item>
    /// </list>
    /// The winner goes to the quest's callback once (only the two duellists count: in the world any other agent may come
    /// and go). Then the town's menu runs again: the spy quest applies its result in its BeforeGameMenuOpened.
    /// </summary>
    public sealed class PocketDuel : MissionLogic
    {
        public static PocketDuel Instance => Mission.Current?.GetMissionBehavior<PocketDuel>();

        private Settlement _settlement;
        private CharacterObject _oppChar;
        private Action<CharacterObject> _cb;
        private float _health = 100f, _t, _since, _endAt = -1f;
        private bool _civilian, _pending, _active, _inArena;
        private Agent _me, _opp;
        private float _savedHealth;
        private Team _savedTeam;

        public bool Busy => _pending || _active;
        public int Duels { get; private set; }
        public CharacterObject LastWinner { get; private set; }
        public string Where { get; private set; } = "";
        internal Agent Opponent => _opp;
        internal Agent Duellist => _me;

        internal bool TryBegin(Settlement settlement, CharacterObject opponent, bool civilian, Action<CharacterObject> onEnd, float health)
        {
            if (Busy || opponent == null || Mission.MainAgent == null || ArenaPocket.Instance == null) return false;
            _settlement = settlement;
            _oppChar = opponent;
            _cb = onEnd;
            _civilian = civilian;
            _health = health > 0f ? health : opponent.HitPoints;
            _since = _t;
            _endAt = -1f;
            Duels++;
            if (settlement != null && settlement.IsTown && InteriorsApi.DoorFrame(settlement.StringId, "arena") != null)
            {
                _pending = true;
                EnterResult r = InteriorsApi.Enter(settlement.StringId, "arena");
                Log.Info($"quests: a duel with {opponent.Name} -- into {settlement.Name}'s arena ({r})");
            }
            else
            {
                StartOnSpot();
            }
            return true;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                if (_pending)
                {
                    InteriorInfo arena = _settlement != null ? ArenaPocket.ArenaOf(_settlement.StringId) : null;
                    if (arena != null) StartInArena(arena);
                    else if (_t - _since > 60f)
                    {
                        Log.Info("quests: the arena did not open in 60 s -- the duel is fought on the spot");
                        StartOnSpot();
                    }
                }
                else if (_active && _endAt > 0f && _t > _endAt)
                {
                    Finish();
                }
            }
            catch (Exception e)
            {
                Log.Info($"quests: duel tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _pending = false;
                if (_active) Finish();
            }
        }

        private Equipment Kit(CharacterObject c) => _civilian ? c.FirstCivilianEquipment : c.FirstBattleEquipment;

        private void StartInArena(InteriorInfo arena)
        {
            _pending = false;
            ArenaPocket pocket = ArenaPocket.Instance;
            pocket.UseSet(arena, "tournament_fight");
            List<MatrixFrame> frames = pocket.Frames(arena, "sp_arena");
            if (frames.Count < 2)
            {
                Log.Info("quests: the arena has fewer than two sp_arena points -- the duel is fought on the spot");
                pocket.RestoreSets();
                StartOnSpot();
                return;
            }
            // The two points farthest apart (native: two different random ones).
            (MatrixFrame a, MatrixFrame b) = frames.SelectMany(x => frames.Select(y => (x, y))).OrderByDescending(p => (p.x.origin - p.y.origin).LengthSquared).First();
            IReadOnlyList<Team> pool = pocket.Teams;
            _me = Spawn(pocket, CharacterObject.PlayerCharacter, a, pool[0], true);
            _opp = Spawn(pocket, _oppChar, b, pool[1], false);
            _inArena = true;
            Begin($"{_settlement.Name}'s arena");
        }

        private Agent Spawn(ArenaPocket pocket, CharacterObject c, MatrixFrame f, Team team, bool player)
        {
            Vec2 dir = f.rotation.f.AsVec2.Normalized();
            var data = new AgentBuildData(c).Team(team).InitialPosition(in f.origin).InitialDirection(in dir).NoHorses(true).Equipment(Kit(c))
                .TroopOrigin(new SimpleAgentOrigin(c, -1, null, default)).Controller(player ? AgentControllerType.Player : AgentControllerType.AI);
            Agent agent = pocket.SpawnFighter(data, player);
            agent.FadeIn();
            agent.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
            agent.BaseHealthLimit = agent.HealthLimit = agent.Health = _health;
            if (!player) agent.Defensiveness = 1f;
            return agent;
        }

        private void StartOnSpot()
        {
            _pending = false;
            ArenaPocket pocket = ArenaPocket.Instance;
            Agent me = Mission.MainAgent;
            if (me == null) { Log.Info("quests: no player for the duel"); _cb = null; return; }
            IReadOnlyList<Team> pool = pocket.Teams;
            _savedHealth = me.Health;
            _savedTeam = me.Team;
            _me = me;
            me.SetTeam(pool[0], true);
            pocket.Fighters.Add(me);
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            WorldPosition from = me.GetWorldPosition();
            Vec3 at = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, me.Position.AsVec2 + look * 6f);
            if (!at.IsValid) at = me.Position + new Vec3(look.x * 6f, look.y * 6f, 0f);
            Vec2 back = -look;
            var data = new AgentBuildData(_oppChar).Team(pool[1]).InitialPosition(in at).InitialDirection(in back).NoHorses(true).Equipment(Kit(_oppChar))
                .TroopOrigin(new SimpleAgentOrigin(_oppChar, -1, null, default)).Controller(AgentControllerType.AI);
            _opp = pocket.SpawnFighter(data, false);
            _opp.FadeIn();
            _opp.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
            _opp.BaseHealthLimit = _opp.HealthLimit = _opp.Health = _health;
            _opp.Defensiveness = 1f;
            _inArena = false;
            Begin("on the spot");
        }

        private void Begin(string where)
        {
            _active = true;
            Where = where;
            Mission.SetMissionMode(MissionMode.Battle, false);
            Log.Info($"quests: duel with {_oppChar.Name} {where} -- {_health:F0} health each");
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState agentState, KillingBlow blow)
        {
            if (!_active || _cb == null || (affected != _me && affected != _opp)) return;
            CharacterObject winner = affected == _opp ? CharacterObject.PlayerCharacter : _oppChar;
            Action<CharacterObject> cb = _cb;
            _cb = null;
            LastWinner = winner;
            Log.Info($"quests: the duel is over -- {winner.Name} won");
            try { cb(winner); }
            catch (Exception e) { Log.Info($"quests: the duel's quest callback failed: {e.GetType().Name}: {e.Message}"); }
            _endAt = _t + 4f;
        }

        /// <summary>Tests: the duel's end without the fight (the opponent knocked out).</summary>
        internal void Concede(bool playerWins)
        {
            Agent loser = playerWins ? _opp : _me;
            if (loser != null && loser.IsActive()) Mission.KillAgentCheat(loser);
        }

        private void Finish()
        {
            _active = false;
            _endAt = -1f;
            ArenaPocket pocket = ArenaPocket.Instance;
            if (_opp != null && _opp.IsActive()) _opp.FadeOut(false, true);
            if (_inArena)
            {
                if (_me != null && _me.IsActive() && _me != pocket.Stashed) _me.FadeOut(false, true);
                pocket.RestorePlayer();
                pocket.RestoreSets();
            }
            else if (_me != null && _me.IsActive())
            {
                _me.SetTeam(_savedTeam ?? Mission.PlayerTeam, true);
                _me.Health = Math.Max(1f, Math.Min(_me.HealthLimit, _savedHealth));
                pocket.Fighters.Remove(_me);
            }
            if (Mission.Mode == MissionMode.Battle) Mission.SetMissionMode(MissionMode.StartUp, false);
            _me = _opp = null;
            _cb = null;
            // The spy quest applies its result when the town's menu opens (BeforeGameMenuOpened): run it again.
            try
            {
                var menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == "town") menu.Refresh();
            }
            catch (Exception e) { Log.Info($"quests: the town menu after the duel failed: {e.GetType().Name}: {e.Message}"); }
            Log.Info("quests: duel done");
        }
    }
}
