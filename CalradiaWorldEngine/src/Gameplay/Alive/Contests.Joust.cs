using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The joust (ALIVE_WORLD.md 6.6 option, alive_contests_joust). Native's TournamentJoustingMissionController needs the
    /// arena scene's lane entities and its own team set-up, so the parts are kept and scoped to the field: a straight lane
    /// of 80 m laid outside the gate (a row of fences down its middle, flags at both ends), the player mounted with the
    /// contest lance and shield (his own weapons held aside), one local knight on a charger with the same kit under AI
    /// control. A pass is a ride from one end to the other; when the player starts one, the knight charges from his end
    /// along his side of the fence, couched lance as the AI does it. Both are immortal and healed after each blow; a lance
    /// that strikes the other rider scores a point; three win, or the better after 150 s. Native's lance (vlandia_lance_2_t4),
    /// shield and charger.
    /// </summary>
    public sealed partial class Contests
    {
        private Vec2 _laneA, _laneB, _laneDir;
        private Agent _knight;
        private int _pScore, _kScore;
        private float _joustUntil, _knightCharging, _joustStart;
        private bool _knightAtB = true, _riding;
        private MissionEquipment _joustGear;
        private Team _joustOldTeam;
        private bool _joustTeams;
        public int JoustScore => _pScore;
        public int KnightScore => _kScore;
        public bool JoustHit(bool byPlayer) { if (byPlayer) _pScore++; else _kScore++; return _pScore >= 3 || _kScore >= 3; }

        public bool StartJoust()
        {
            Agent me = Mission.MainAgent;
            if (Town == null || Running != null || me == null) return false;
            if (me.MountAgent == null)
            {
                InformationManager.DisplayMessage(new InformationMessage("You'll need a horse for the lists.", Colors.Red));
                return false;
            }
            Vec2 centre = LivingWorld.MapToScene(Town.Position.ToVec2());
            Vec2 outward = (FieldAt - centre).Normalized();
            if (!outward.IsNonZero()) outward = new Vec2(1f, 0f);
            Vec2 side = outward.LeftVec();
            _laneDir = outward;
            _laneA = FieldAt + side * 35f;
            _laneB = _laneA + outward * 80f;
            float yaw = (float)Math.Atan2(outward.y, outward.x);
            for (float d = 0f; d <= 80f; d += 4f) Prop("fence_a", _laneA + outward * d, yaw);
            Prop("flag_pole_big_cloth", _laneA + side * 3f, 0f);
            Prop("flag_pole_big_cloth", _laneB + side * 3f, 0f);
            // The kit.
            ItemObject lance = MBObjectManager.Instance.GetObject<ItemObject>("vlandia_lance_2_t4") ?? MBObjectManager.Instance.GetObject<ItemObject>("lance");
            ItemObject shield = MBObjectManager.Instance.GetObject<ItemObject>("leather_round_shield") ?? MBObjectManager.Instance.GetObject<ItemObject>("wooden_shield");
            if (lance == null)
            {
                Log.Info("contests: no lance in the game's items; no joust");
                return false;
            }
            _joustGear = new MissionEquipment();
            _joustGear.FillFrom(me.Equipment);
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) me.RemoveEquippedWeapon(i);
            var wl = new MissionWeapon(lance, null, null);
            me.EquipWeaponWithNewEntity(EquipmentIndex.Weapon0, ref wl);
            if (shield != null) { var ws = new MissionWeapon(shield, null, null); me.EquipWeaponWithNewEntity(EquipmentIndex.Weapon1, ref ws); }
            // The knight, at the far end, on his side of the fence.
            CharacterObject c = Locals(1, ch => ch.IsMounted).FirstOrDefault() ?? Town.Culture.EliteBasicTroop ?? Town.Culture.BasicTroop;
            _knight = Spawn(c, _laneB - side * 2.5f, true);
            if (_knight == null)
            {
                RestoreJoustGear(me);
                Log.Info("contests: no knight could be placed; no joust");
                return false;
            }
            if (lance != null) { _knight.RemoveEquippedWeapon(EquipmentIndex.Weapon0); var kl = new MissionWeapon(lance, null, null); _knight.EquipWeaponWithNewEntity(EquipmentIndex.Weapon0, ref kl); }
            if (shield != null) { _knight.RemoveEquippedWeapon(EquipmentIndex.Weapon1); var ks = new MissionWeapon(shield, null, null); _knight.EquipWeaponWithNewEntity(EquipmentIndex.Weapon1, ref ks); }
            if (_knight.HumanAIComponent == null) _knight.AddComponent(new HumanAIComponent(_knight));
            _knight.SetMortalityState(Agent.MortalityState.Immortal);
            me.SetMortalityState(Agent.MortalityState.Immortal);
            // alive_contests_joust_teams (the relay's audit, row 54): the player and the knight on two of ArenaPocket's hostile teams, as
            // FistFights does. The knight was spawned with no team, so native AI had no foe to strike at; and the player's lance hits on
            // a non-enemy went through Law.Crime (+2 crime by the herald's crowd, the knight "fighting back").
            _joustTeams = false;
            IReadOnlyList<Team> arenaTeams = BattleSettings.AliveContestsJoustTeams ? Arena.ArenaPocket.Instance?.Teams : null;
            if (arenaTeams != null && arenaTeams.Count >= 2)
            {
                _joustOldTeam = me.Team;
                me.SetTeam(arenaTeams[0], false);
                _knight.SetTeam(arenaTeams[1], false);
                _knight.SetWatchState(Agent.WatchState.Alarmed);
                _knight.SetAutomaticTargetSelection(true);
                _joustTeams = true;
            }
            _knightAtB = true;
            _pScore = _kScore = 0;
            _riding = false;
            _joustStart = _t;
            _joustUntil = _t + 150f + 60f;
            Running = "joust";
            Log.Info($"contests: joust at {Town.Name}: lane {_laneA.x:F0},{_laneA.y:F0} to {_laneB.x:F0},{_laneB.y:F0}; {c?.Name} on his charger{(_joustTeams ? "; the player and the knight on two arena teams" : "")}");
            InformationManager.DisplayMessage(new InformationMessage("Ride the lane end to end: lance couched, three strikes win. The knight charges when you do.", Colors.Yellow));
            return true;
        }

        private void RestoreJoustGear(Agent me)
        {
            if (me == null || _joustGear == null) return;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) me.RemoveEquippedWeapon(i);
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                MissionWeapon w = _joustGear[i];
                if (!w.IsEmpty) me.EquipWeaponWithNewEntity(i, ref w);
            }
            _joustGear = null;
        }

        private void JoustTick()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || _knight == null || !_knight.IsActive()) { FinishJoust(true); return; }
            Vec2 p = me.Position.AsVec2;
            float along = Vec2.DotProduct(p - _laneA, _laneDir);
            // A pass begins when the player is moving along the lane at a gallop.
            Vec2 vel = me.MountAgent != null ? me.MountAgent.Velocity.AsVec2 : me.Velocity.AsVec2;
            float v = Vec2.DotProduct(vel, _laneDir);
            if (!_riding && Math.Abs(v) > 4f && along > -15f && along < 95f)
            {
                _riding = true;
                _knightCharging = _t;
                // The knight rides to the end farthest from him, along his side of the fence.
                Vec2 side = _laneDir.LeftVec();
                Vec2 k = _knight.Position.AsVec2;
                Vec2 target = (k - _laneA).Length < (k - _laneB).Length ? _laneB - side * 2.5f : _laneA - side * 2.5f;
                Charge(target);
            }
            else if (_riding)
            {
                // The pass is over when the knight has reached his end.
                Vec2 end = _knightTarget;
                if ((_knight.Position.AsVec2 - end).Length < 8f || _t - _knightCharging > 14f)
                {
                    _riding = false;
                    _knight.DisableScriptedMovement();
                    _knight.SetMaximumSpeedLimit(-1f, false);
                }
            }
            if (_pScore >= 3 || _kScore >= 3 || _t > _joustUntil) FinishJoust(false);
        }

        private Vec2 _knightTarget;

        private void Charge(Vec2 target)
        {
            _knightTarget = target;
            Vec3 at = OnNavmesh(target);
            if (!at.IsValid) at = new Vec3(target.x, target.y, Mission.Scene.GetTerrainHeight(target, true));
            var wp = new WorldPosition(Mission.Scene, at);
            _knight.SetMaximumSpeedLimit(11f, false);
            _knight.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (Running != "joust" || affectedAgent == null || affectorAgent == null || _knight == null) return;
            Agent me = Mission.MainAgent;
            bool pk = affectorAgent == me && affectedAgent == _knight, kp = affectorAgent == _knight && affectedAgent == me;
            if (!pk && !kp) return;
            if (affectedAgent.MountAgent == null || affectorAgent.MountAgent == null) return;   // a point only between riders
            bool over = JoustHit(pk);
            affectedAgent.Health = affectedAgent.HealthLimit;
            InformationManager.DisplayMessage(new InformationMessage(pk ? $"A hit! {_pScore} to {_kScore}." : $"The knight strikes you. {_pScore} to {_kScore}.", pk ? Colors.Green : Colors.Yellow));
            Log.Info($"contests: joust {(pk ? "player" : "knight")} scores: {_pScore}-{_kScore}");
        }

        public void FinishJoust(bool aborted)
        {
            if (Running != "joust") return;
            Running = null;
            Agent me = Mission.MainAgent;
            try { me?.SetMortalityState(Agent.MortalityState.Mortal); } catch (Exception) { }
            if (_joustTeams) { try { if (me != null && me.IsActive()) me.SetTeam(_joustOldTeam, false); } catch (Exception) { } _joustTeams = false; _joustOldTeam = null; }
            RestoreJoustGear(me);
            string knight = _knight?.Name.ToString() ?? "the knight";
            try { if (_knight != null && _knight.IsActive()) { _knight.DisableScriptedMovement(); _knight.FadeOut(false, true); } } catch (Exception) { }
            _knight = null;
            if (aborted) { _stake = 0; return; }
            if (_pScore > _kScore) Win("joust", Purse(150, 450), 3f, DefaultSkills.Riding);
            else Lose("joust", _pScore == _kScore ? "nobody" : knight);
            Log.Info($"contests: joust over {_pScore}-{_kScore}");
        }
    }
}
