using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interiors;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using SandBox.Missions.MissionLogics.Arena;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Arena
{
    /// <summary>
    /// Arena practice fights in a town's arena pocket, in the running world. The arena master's native lines read
    /// <c>Mission.Current.GetMissionBehavior&lt;ArenaPracticeFightMissionController&gt;()</c> (whether a practice just
    /// ended, how many the player beat -- the payout) and start one through its <c>StartPlayerPractice</c>; without the
    /// controller in the mission they threw. This subclass is always in the world mission, idle until the player asks:
    /// its native lines, payout and the town menu's "Practice fight" work as in a native arena mission.
    /// <para>As native: up to 6 opponents at a time, 30 in all (the garrison's tier 3-5 troops and the culture's,
    /// weakest first), each in the practice weapons of their stage and arena clothes; respawns away from the player;
    /// the practice over when the player falls or all 30 are beaten; 5 s later the player stands by the arena master,
    /// who pays out. Unlike native (which fades every player-controlled agent and clears the mission's corpses and
    /// items): its own agents only, the arena teams (<see cref="ArenaPocket"/>), the player fighting in an arena body
    /// while their world agent stands aside.</para>
    /// </summary>
    public sealed class ArenaPractice : ArenaPracticeFightMissionController
    {
        public static ArenaPractice Instance => Mission.Current?.GetMissionBehavior<ArenaPractice>();

        // The numbers of the fight: native's (6 at a time, 30 in all), or the ones Arena Overhaul or More Arena Events put in place of them
        // (Compat/Tournaments, compat_tournaments; with neither loaded they are native's, as before).
        private TournamentCompatRules.Practice _p = TournamentCompatRules.Native;
        private bool _training;
        private readonly List<Agent> _allies = new List<Agent>();

        private Settlement _settlement;
        private InteriorInfo _arena;
        private List<MatrixFrame> _initialFrames = new List<MatrixFrame>(), _respawnFrames = new List<MatrixFrame>();
        private List<CharacterObject> _characters = new List<CharacterObject>();
        private readonly List<Agent> _agents = new List<Agent>();
        private Agent _body;
        private int _spawned, _alive, _beaten;
        private float _nextSpawn, _endAt = -1f, _t;
        private bool _active, _pendingFromMenu, _forfeit;
        // arena_leave_forfeit: the fighting ground (its spawn points' centre and reach) the player may not leave
        private Vec2 _centre;
        private float _reach;

        // ---- tests and logs
        public bool Active => _active;
        public int Practices { get; private set; }
        public int Spawned => _spawned;
        public int Beaten => _beaten;
        public Agent Body => _body;

        private static readonly AccessTools.FieldRef<ArenaPracticeFightMissionController, bool> PracticingField = Ref<bool>("<IsPlayerPracticing>k__BackingField");
        private static readonly AccessTools.FieldRef<ArenaPracticeFightMissionController, int> BeatenField = Ref<int>("<OpponentCountBeatenByPlayer>k__BackingField");
        private static readonly AccessTools.FieldRef<ArenaPracticeFightMissionController, int> RemainingField = Ref<int>("<RemainingOpponentCountFromLastPractice>k__BackingField");
        private static readonly AccessTools.FieldRef<ArenaPracticeFightMissionController, bool> SurvivedField = Ref<bool>("<IsPlayerSurvived>k__BackingField");

        private static AccessTools.FieldRef<ArenaPracticeFightMissionController, T> Ref<T>(string name)
        {
            try { return AccessTools.FieldRefAccess<ArenaPracticeFightMissionController, T>(name); }
            catch (Exception e) { Log.Info($"arena: practice field {name} not found ({e.Message})"); return null; }
        }

        private int Remaining => _p.Total - _spawned + _alive;

        // The native controller's mission hooks, idle here (it is a whole arena mission natively).
        public override void AfterStart() => InteriorsApi.Hiding += OnPocketHiding;

        public override void OnRemoveBehavior()
        {
            InteriorsApi.Hiding -= OnPocketHiding;
            base.OnRemoveBehavior();
        }

        /// <summary>arena_leave_forfeit: the arena's pocket hidden behind the player (Ctrl+E, or out through its doorway and away):
        /// the practice ends before it is gone, or the opponents and the player's own world body fell 400 m into the town and the
        /// respawns went on in the sky (the NPC audit's item 13).</summary>
        private void OnPocketHiding(string settlementId, string location)
        {
            if (!_active || !BattleSettings.ArenaLeaveForfeit || location != "arena" || _settlement?.StringId != settlementId) return;
            Forfeit("the arena hidden behind the player");
        }

        /// <summary>The player left the fight: it ends at once, lost; their world body comes back where the arena body stands.</summary>
        private void Forfeit(string why)
        {
            Agent world = ArenaPocket.Instance?.Stashed;
            if (world != null && world.IsActive() && _body != null && _body.IsActive()) world.TeleportToPosition(_body.Position);
            Log.Info($"arena: the player left the practice ({why}) -- a forfeit");
            _forfeit = true;
            if (SurvivedField != null) SurvivedField(this) = false;
            AfterPractice = true;
            End();
        }
        public override void OnAfterMissionLoadingFinished() { }
        public override bool MissionEnded(ref MissionResult missionResult) => false;

        public override InquiryData OnEndMissionRequest(out bool canPlayerLeave)
        {
            canPlayerLeave = true;
            return null;
        }

        /// <summary>The town menu's "Practice fight" (SandBoxMissions.OpenArenaStartMission, through ArenaPatches): into
        /// the arena, then the practice starts at once (native AfterMissionStarted).</summary>
        internal bool BeginFromMenu(Settlement settlement)
        {
            if (settlement == null || !settlement.IsTown || InteriorsApi.DoorFrame(settlement.StringId, "arena") == null) return false;
            _pendingFromMenu = true;
            _pendingSince = _t;
            Log.Info($"arena: practice fight from the menu -- into {settlement.Name}'s arena");
            return true;
        }

        private float _pendingSince, _enterTry;

        /// <summary>Native StartPlayerPractice (the arena master's "I'd like to participate in a practice fight", after the
        /// talk), redirected here by ArenaPatches.</summary>
        internal void Begin()
        {
            _settlement = Settlement.CurrentSettlement;
            _arena = _settlement != null ? ArenaPocket.ArenaOf(_settlement.StringId) : null;
            if (_arena == null)
            {
                Log.Info("arena: a practice fight asked for outside an arena -- not started");
                return;
            }
            if (_active) return;
            ArenaPocket pocket = ArenaPocket.Instance;
            pocket.UseSet(_arena, "tournament_practice", "tournament_fight");
            _initialFrames = pocket.Frames(_arena, "sp_arena");
            _respawnFrames = pocket.Frames(_arena, "sp_arena_respawn");
            if (_respawnFrames.Count == 0) _respawnFrames = _initialFrames;
            if (_initialFrames.Count == 0)
            {
                Log.Info("arena: the arena has no sp_arena spawn points -- no practice");
                pocket.RestoreSets();
                return;
            }
            _characters = GetParticipantCharacters(_settlement).OrderBy(c => c.Level).ToList();
            _spawned = _alive = _beaten = 0;
            _agents.Clear();
            _allies.Clear();
            // More Arena Events' "Train Party" (through the arena master's talk): the party's heroes fight beside the player.
            _training = Compat.Tournaments.TournamentCompat.TakeTraining(this);
            List<CharacterObject> heroes = _training ? FitHeroes() : new List<CharacterObject>();
            _p = Compat.Tournaments.TournamentCompat.ReadPractice(this, 1 + heroes.Count, _training, heroes.Count);
            _endAt = -1f;
            _forfeit = false;
            var ground = _initialFrames.Concat(_respawnFrames).Select(f => f.origin.AsVec2).ToList();
            _centre = new Vec2(ground.Average(p => p.x), ground.Average(p => p.y));
            _reach = Math.Max(45f, ground.Max(p => (p - _centre).Length) + 20f);   // (generous: a fight at the arena's wall is no forfeit)
            _active = true;
            Practices++;
            SetPracticing(true);
            AfterPractice = false;
            Mission.SetMissionMode(MissionMode.Battle, false);
            _body = SpawnOne(true, Frame(false, true));
            if (_training)
            {
                foreach (CharacterObject h in heroes) SpawnAlly(h, Frame(false, true));
                Compat.Tournaments.TournamentCompat.ForceBattleGear(Mission);
            }
            for (int i = 0; _spawned < _p.FirstWave && i < 20; i++) SpawnOne(false, Frame(false, true));
            _nextSpawn = _t + _p.Seconds;
            Log.Info($"arena: practice fight in {_settlement.Name}'s arena -- {_characters.Count} opponent types, {_initialFrames.Count} spawn points, {_respawnFrames.Count} respawn points" +
                     $"; {_p}{(_training ? $"; training with {_allies.Count} of the party's heroes" : "")}");
        }

        /// <summary>The party's heroes fit to fight beside the player in a training fight (at most five).</summary>
        private static List<CharacterObject> FitHeroes()
        {
            var list = new List<CharacterObject>();
            MobileParty party = MobileParty.MainParty;
            if (party == null) return list;
            foreach (TroopRosterElement e in party.MemberRoster.GetTroopRoster())
            {
                CharacterObject c = e.Character;
                if (c == null || !c.IsHero || c == CharacterObject.PlayerCharacter || c.HeroObject == null || c.HeroObject.IsWounded) continue;
                list.Add(c);
            }
            return list.Take(TournamentCompatRules.Allies(list.Count)).ToList();
        }

        /// <summary>A hero of the party in the arena on the player's team, in their own battle gear, fighting as the AI does.</summary>
        private void SpawnAlly(CharacterObject hero, MatrixFrame frame)
        {
            try
            {
                Team team = ArenaPocket.Instance.Teams[0];
                Vec2 dir = frame.rotation.f.AsVec2.Normalized();
                var data = new AgentBuildData(hero).Team(team).InitialPosition(in frame.origin).InitialDirection(in dir).NoHorses(true)
                    .Equipment(new Equipment(hero.HeroObject.BattleEquipment)).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default)).Controller(AgentControllerType.AI);
                Agent a = ArenaPocket.Instance.SpawnFighter(data, false);
                a.FadeIn();
                a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
                _agents.Add(a);
                _allies.Add(a);
            }
            catch (Exception e) { Log.Info($"arena: the training ally {hero.StringId} failed to spawn: {e.GetType().Name}: {e.Message}"); }
        }

        private void SetPracticing(bool v) { if (PracticingField != null) PracticingField(this) = v; }

        private MatrixFrame Frame(bool awayFromPlayer, bool initial)
        {
            List<MatrixFrame> frames = initial ? _initialFrames : _respawnFrames;
            Agent me = Mission.MainAgent;
            var ok = frames.Where(f => !awayFromPlayer || me == null || (f.origin - me.Position).LengthSquared > 144f).ToList();
            if (ok.Count == 0) ok = frames;
            return ok[MBRandom.RandomInt(ok.Count)];
        }

        private Agent SpawnOne(bool player, MatrixFrame frame)
        {
            IReadOnlyList<Team> pool = ArenaPocket.Instance.Teams;
            CharacterObject c = player ? CharacterObject.PlayerCharacter : _characters[Math.Min(_spawned, _characters.Count - 1)];
            int index = player ? 0 : _spawned;
            Team team = player ? pool[0] : PickTeam(pool);
            var equipment = new Equipment();
            AddWeapons(equipment, index);
            AddClothes(c, equipment);
            Vec2 dir = frame.rotation.f.AsVec2.Normalized();
            var data = new AgentBuildData(c).Team(team).InitialPosition(in frame.origin).InitialDirection(in dir).NoHorses(true).Equipment(equipment)
                .TroopOrigin(new SimpleAgentOrigin(c, -1, null, default)).Controller(player ? AgentControllerType.Player : AgentControllerType.AI);
            try
            {
                Agent a = ArenaPocket.Instance.SpawnFighter(data, player);
                a.FadeIn();
                if (player) a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
                else
                {
                    _alive++;
                    _spawned++;
                }
                _agents.Add(a);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"arena: practice spawn of {c.StringId} failed: {e.GetType().Name}: {e.Message}");
                if (!player) _spawned++;
                return null;
            }
        }

        /// <summary>A team with nobody standing first, else any of the four opponents' teams (native: six).</summary>
        private Team PickTeam(IReadOnlyList<Team> pool)
        {
            var teams = pool.Skip(1).ToList();
            Team empty = teams.FirstOrDefault(t => !_agents.Any(a => a.IsActive() && a.Team == t));
            return empty ?? teams[MBRandom.RandomInt(teams.Count)];
        }

        private void AddWeapons(Equipment equipment, int spawnIndex)
        {
            int stage = 1 + spawnIndex * 3 / _p.Total;
            CharacterObject set = Game.Current.ObjectManager.GetObject<CharacterObject>($"weapon_practice_stage_{stage}_{_settlement.MapFaction.Culture.StringId}")
                ?? Game.Current.ObjectManager.GetObject<CharacterObject>($"weapon_practice_stage_{stage}_empire");
            if (set == null) return;
            var sets = set.BattleEquipments.ToList();
            Equipment pick = sets[MBRandom.RandomInt(sets.Count)];
            for (int i = 0; i <= 3; i++)
            {
                EquipmentElement el = pick.GetEquipmentFromSlot((EquipmentIndex)i);
                if (el.Item != null) equipment.AddEquipmentToSlotWithoutAgent((EquipmentIndex)i, el);
            }
        }

        private static void AddClothes(CharacterObject troop, Equipment equipment)
        {
            Equipment armor = Campaign.Current.Models.TournamentModel.GetParticipantArmor(troop);
            for (int i = 0; i < 12; i++)
            {
                if (i <= 4 || i == 10 || i == 11) continue;
                EquipmentElement el = armor.GetEquipmentFromSlot((EquipmentIndex)i);
                if (el.Item != null) equipment.AddEquipmentToSlotWithoutAgent((EquipmentIndex)i, el);
            }
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_pendingFromMenu) TickMenuEntry(dt);
            if (!_active) return;
            try
            {
                if (_endAt < 0f && _alive < _p.MaxAlive && _spawned < _p.Total && ((_p.MinIsAtMost ? _alive <= _p.MinAlive : _alive == _p.MinAlive) || _nextSpawn < _t))
                {
                    SpawnOne(false, Frame(true, false));
                    _nextSpawn = _t + _p.Seconds - _spawned / 3f;
                }
                bool playerUp = _body != null && _body.IsActive();
                // arena_leave_forfeit: walked off the fighting ground (Sargot's ring has no wall: the opponents chased him through the streets)
                if (_endAt < 0f && playerUp && BattleSettings.ArenaLeaveForfeit && _reach > 0f && (_body.Position.AsVec2 - _centre).Length > _reach)
                {
                    Forfeit($"{(_body.Position.AsVec2 - _centre).Length:F0} m from the fighting ground's centre, reach {_reach:F0} m");
                    return;
                }
                if (_endAt < 0f && (!playerUp || Remaining == 0))
                {
                    _endAt = _t + TeleportTime;
                    if (SurvivedField != null) SurvivedField(this) = playerUp;
                    if (playerUp) MBInformationManager.AddQuickInformation(new TextObject("{=seyti8xR}Victory!"), 0, null, null, "event:/ui/mission/arena_victory");
                    AfterPractice = true;
                }
                if (_endAt >= 0f && _t >= _endAt) End();
            }
            catch (Exception e)
            {
                Log.Info($"arena: practice tick failed: {e.GetType().Name}: {e.Message}");
                End();
            }
        }

        private void TickMenuEntry(float dt)
        {
            Settlement s = Settlement.CurrentSettlement;
            if (s != null && ArenaPocket.ArenaOf(s.StringId) != null)
            {
                _pendingFromMenu = false;
                Begin();
                return;
            }
            if (s == null || _t - _pendingSince > 60f)
            {
                _pendingFromMenu = false;
                Log.Info("arena: the arena never became ready -- no practice");
                return;
            }
            if ((_enterTry -= dt) > 0f) return;
            _enterTry = 0.5f;
            EnterResult r = InteriorsApi.Enter(s.StringId, "arena");
            if (r == EnterResult.Mounted && Mission.MainAgent != null) Interaction.MountToggle.RequestDismount();   // (inside the controller's frame: a flag set here was wiped)
        }

        /// <summary>Native: the practice is over -- everyone gone, the player by the arena master, who talks (the payout).</summary>
        private void End()
        {
            _active = false;
            if (RemainingField != null) RemainingField(this) = Remaining;
            if (BeatenField != null) BeatenField(this) = _beaten;
            SetPracticing(false);
            ArenaPocket pocket = ArenaPocket.Instance;
            foreach (Agent a in _agents.Where(x => x.IsActive()).ToList()) a.FadeOut(true, false);
            foreach (Agent a in _agents) pocket.Fighters.Remove(a);
            _agents.Clear();
            _allies.Clear();
            _training = false;
            _p = TournamentCompatRules.Native;
            _body = null;
            pocket.RestorePlayer();
            pocket.RestoreSets();
            if (Mission.Mode == MissionMode.Battle) Mission.SetMissionMode(MissionMode.StartUp, false);
            Agent me = Mission.MainAgent;
            Agent master = Mission.Agents.FirstOrDefault(x => x.IsActive() && x.Character is CharacterObject c && c.Occupation == Occupation.ArenaMaster);
            if (me != null && master != null && !_forfeit)   // (a forfeit: the player has left; not back to the master)
            {
                // Native: the player is put by the arena master (sp_player_near_arena_master), who starts the talk.
                MatrixFrame? near = pocket.Frames(_arena, "sp_player_near_arena_master").Select(f => (MatrixFrame?)f).FirstOrDefault();
                Vec3 at = near?.origin ?? master.Position + (me.Position - master.Position).NormalizedCopy() * 1.6f;
                me.TeleportToPosition(at);
                Conversation.OpenWorldConversations.Instance?.StartTalk(master);
            }
            Log.Info($"arena: practice over -- {_beaten} beaten, {Remaining} left, the player {(_forfeit ? "gone (forfeit)" : SurvivedField != null && SurvivedField(this) ? "standing" : "down")}; " +
                     $"{(_forfeit ? "no talk" : master != null ? "the arena master talks" : "no arena master here")}");
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (!_active || !_agents.Contains(affected) || !WorkerMarshal.IsHuman(affected)) return;
            if (_allies.Contains(affected)) return;   // (a training ally is not one of the opponents)
            if (affected != _body)
            {
                _alive--;
                if (affector != null && affector == _body) _beaten++;
            }
        }

        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon, bool isBlocked, bool isSiegeEngineHit,
                                        in Blow blow, in AttackCollisionData collisionData, float damagedHp, float hitDistance, float shotDifficulty)
        {
            if (!_active || affectorAgent == null || !_agents.Contains(affectedAgent)) return;
            if (affectorAgent.IsMount && affectorAgent.RiderAgent != null) affectorAgent = affectorAgent.RiderAgent;
            if (!_agents.Contains(affectorAgent) || affectorAgent.Character == null || affectedAgent.Character == null) return;
            if (affectedAgent.Origin == null || affectorAgent.Origin == null) return;
            float damage = Math.Min(blow.InflictedDamage, affectedAgent.HealthLimit);
            bool mounted = affectorAgent.MountAgent != null;
            SkillLevelingManager.OnCombatHit((CharacterObject)affectorAgent.Character, (CharacterObject)affectedAgent.Character, null, null, blow.MovementSpeedDamageModifier,
                shotDifficulty, attackerWeapon, 0.5f * damage / affectedAgent.HealthLimit, CombatXpModel.MissionTypeEnum.PracticeFight, mounted,
                affectorAgent.Team == affectedAgent.Team, false, damage, affectedAgent.Health < 1f, false, mounted && blow.AttackType == AgentAttackType.Collision, collisionData.IsSneakAttack);
        }

        /// <summary>Tests: give up / stop the practice now.</summary>
        internal void Stop()
        {
            if (_active) End();
        }
    }
}
