using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Attackers crowding a closed gate strike it (siege_gate_breaker; user, build 32: "my men just stand in front of it";
    /// run 20261021_175000 at town_V1: 94 attackers within 15 m of the closed inner gate, some 0.4 m from it, every one on a
    /// Charge order, "inner gate blows: none"). Native strikes a gate only under an AttackEntity order: BehaviorAssaultWalls'
    /// gate lane, whose AttackEntityOrderSecondaryDetachment gives each man <c>SetScriptedTargetEntity(gate, None,
    /// ignoreIfAlreadyAttacking: true)</c>. Formations on Charge (MovementOrder's siege charge thinks a lane is open, or
    /// that the enemy is on its side of the walls) never do, so they stand at the gate with the defenders out of reach
    /// behind it. Here, about once a second: the gate in the attackers' way (the outer gate while it holds, then the inner),
    /// and every attacker within <see cref="Reach"/> of it who is outside the walls, on foot, holds a melee weapon, is
    /// using nothing (no ladder, ram or tower) and has no enemy within <see cref="EnemyNear"/>, gets the same scripted
    /// target native's detachment gives. A man an enemy comes near, or one who has walked off, or every man once the gate
    /// is open or broken, is let go (DisableScriptedCombatMovement, as the detachment does).
    /// </summary>
    internal sealed class GateBreaker
    {
        private const float Reach = 9f, LetGoBeyond = 16f, EnemyNear = 4f;
        private readonly HashSet<Agent> _striking = new HashSet<Agent>();
        private readonly MBList<Agent> _near = new MBList<Agent>(), _enemies = new MBList<Agent>();
        private CastleGate _gate;
        private int _given, _released;

        public void Tick(Mission mission, Team attackers, Action<string> log)
        {
            if (!BattleSettings.SiegeGateBreaker || mission == null || attackers == null) return;
            var ai = attackers.TeamAI as TeamAISiegeComponent;
            CastleGate gate = Blocking(ai?.OuterGate) ?? Blocking(ai?.InnerGate);
            if (gate != _gate)
            {
                LetGoAll();
                if (_gate != null) log($"gate breaker: the {Which(ai, _gate)} gate is through ({_given} men set at it, {_released} let go)");
                _gate = gate;
                _given = _released = 0;
            }
            if (gate == null) return;
            Vec3 at = gate.GameEntity.GlobalPosition;
            _striking.RemoveWhere(a =>
            {
                if (a.IsActive() && a.Position.DistanceSquared(at) < LetGoBeyond * LetGoBeyond && !EnemyWithin(mission, a)) return false;
                LetGo(a);
                return true;
            });
            int added = 0;
            foreach (Agent a in mission.GetNearbyAgents(at.AsVec2, Reach, _near))
            {
                if (a.Team != attackers || !a.IsHuman || !a.IsActive() || a.IsPlayerControlled || a.HasMount || a.IsUsingGameObject ||
                    _striking.Contains(a) || Math.Abs(a.Position.z - at.z) > 4f || a.IsRangedCached || SiegeAssault.IsInside(a) || EnemyWithin(mission, a)) continue;
                try
                {
                    a.SetScriptedTargetEntity(gate.GameEntity, Agent.AISpecialCombatModeFlags.None, ignoreIfAlreadyAttacking: true);
                    _striking.Add(a);
                    added++;
                }
                catch (Exception e)
                {
                    log($"gate breaker: {a.Name} not set at the gate: {e.GetType().Name}: {e.Message}");
                    return;
                }
            }
            if (added > 0 && _given == 0) log($"gate breaker: {added} attackers at the closed {Which(ai, gate)} gate set to strike it ({gate.State}, hit points {gate.DestructionComponent?.HitPoint ?? -1:F0})");
            _given += added;
        }

        public void End() => LetGoAll();

        private static CastleGate Blocking(CastleGate g) => g != null && !g.IsDestroyed && !g.IsGateOpen && !g.IsDeactivated ? g : null;

        private static string Which(TeamAISiegeComponent ai, CastleGate g) => ai != null && g == ai.OuterGate ? "outer" : "inner";

        private bool EnemyWithin(Mission mission, Agent a)
        {
            foreach (Agent e in mission.GetNearbyEnemyAgents(a.Position.AsVec2, EnemyNear, a.Team, _enemies))
                if (e.IsActive() && Math.Abs(e.Position.z - a.Position.z) < 3f) return true;
            return false;
        }

        private void LetGo(Agent a)
        {
            _released++;
            try
            {
                if (a.IsActive() && a.GetScriptedCombatFlags().HasAnyFlag(Agent.AISpecialCombatModeFlags.AttackEntity)) a.DisableScriptedCombatMovement();
            }
            catch (Exception) { }
        }

        private void LetGoAll()
        {
            foreach (Agent a in _striking) LetGo(a);
            _striking.Clear();
        }
    }
}
