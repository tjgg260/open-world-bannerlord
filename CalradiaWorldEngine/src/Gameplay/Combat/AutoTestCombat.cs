using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// "play:combat" (AutoTestPlay; needs battle_settings.txt combat_stamina=1, combat_injuries=1, combat_morale_shock=1):
    /// <list type="number">
    /// <item>the patches (the stat model, the guard-break decision);</item>
    /// <item>a lab by the player -- a few soldiers, struck with synthetic blows as native's drown blow is made: spent
    /// stamina slows the swing and the feet, it comes back at rest, a spent guard crushes through; a leg wound slows, an
    /// arm wound slows the swing and spoils the aim, a head blow dazes and wears off; a blow from behind shakes the man and
    /// his neighbours more than one from the front, a charge more still;</item>
    /// <item>a real fight with bandits (the player AI-driven, invulnerable): swings and blocks spend stamina, men tire,
    /// wounds and flank hits happen, no errors.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestCombat
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Func<int, MobileParty> _bringBandits;
        private readonly Func<MobileParty, IEnumerable<float>> _fight;
        private readonly Action _goHome;
        private readonly List<Agent> _lab = new List<Agent>();
        private Team _labEnemy;

        public AutoTestCombat(Mission world, Action<bool, string> check, Action<string> record, Func<int, MobileParty> bringBandits,
                              Func<MobileParty, IEnumerable<float>> fight, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _bringBandits = bringBandits;
            _fight = fight;
            _goHome = goHome;
        }

        public IEnumerable<float> Run()
        {
            _check(CombatMechanics.InjuriesOn && CombatMechanics.MoraleShockOn, "combat switches on (combat_injuries, combat_morale_shock; combat_stamina off since the user 12-01)");
            CombatMechanics m = CombatMechanics.Instance;
            _check(m != null, "the combat logic is in the world");
            if (m == null) yield break;
            _check(CombatMechanics.Patched.Any(x => x.EndsWith(".UpdateAgentStats")) && CombatMechanics.Patched.Any(x => x.EndsWith(".DecideCrushedThrough")), $"patched: {string.Join(", ", CombatMechanics.Patched)}");
            _goHome();
            yield return 2f;
            foreach (float w in Lab(m)) yield return w;
            foreach (Agent a in _lab) if (a.IsActive()) a.FadeOut(true, false);
            _lab.Clear();
            yield return 1f;
            foreach (float w in RealFight(m)) yield return w;
            _record($"  combat: {m.Report()}");
        }

        // ---------------------------------------------------------------- the lab

        private Agent Spawn(Team team, Vec3 at, Vec2 dir)
        {
            CharacterObject c = Hero.MainHero.Culture.BasicTroop?.UpgradeTargets?.FirstOrDefault() ?? Hero.MainHero.Culture.BasicTroop;
            var data = new AgentBuildData(c).Team(team).InitialPosition(in at).InitialDirection(in dir).NoHorses(true)
                .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI);
            Agent a = _world.SpawnAgent(data);
            a.SetMortalityState(Agent.MortalityState.Immortal);   // (the blows must not end the lab: HandleBlow takes no health off)
            a.SetIsAIPaused(true);
            _lab.Add(a);
            return a;
        }

        private Vec3 Ground(Vec2 xy, float z)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, z + 1f));
            return new Vec3(xy.x, xy.y, wp.GetGroundZ());
        }

        /// <summary>A blow as native's drown blow is made (Mission.cs RegisterDrownBlow), from `from`, on a body part.</summary>
        private static void Strike(Agent victim, Agent from, BoneBodyPartType part, int damage, bool missile = false, bool charge = false)
        {
            var blow = new Blow(from?.Index ?? victim.Index);
            blow.DamageType = DamageTypes.Cut;
            blow.BoneIndex = part == BoneBodyPartType.Head ? victim.Monster.HeadLookDirectionBoneIndex : victim.Monster.MainHandItemBoneIndex;
            blow.VictimBodyPart = part;
            blow.BaseMagnitude = damage;
            blow.GlobalPosition = victim.Position + new Vec3(0f, 0f, 1f);
            blow.DamagedPercentage = 1f;
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            Vec3 dir = from != null ? (victim.Position - from.Position).NormalizedCopy() : victim.LookDirection;
            blow.SwingDirection = dir;
            blow.Direction = dir;
            blow.InflictedDamage = damage;
            blow.DamageCalculated = true;
            AttackCollisionData col = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(false, false, false, true, false, missile, false, false, false, false, false, false,
                CombatCollisionResult.StrikeAgent, -1, 0, 1, blow.BoneIndex, part, victim.Monster.MainHandItemBoneIndex, Agent.UsageDirection.AttackLeft, -1,
                CombatHitResultFlags.NormalHit, 0.5f, 1f, 0f, 0f, 0f, 0f, charge ? 8f : 0f, 0f, Vec3.Up, blow.Direction, blow.GlobalPosition, Vec3.Zero, Vec3.Zero, victim.Velocity, Vec3.Up);
            victim.RegisterBlow(blow, in col);
        }

        private IEnumerable<float> Lab(CombatMechanics m)
        {
            Agent me = _world.MainAgent;
            if (me == null) { _check(false, "lab: a player"); yield break; }
            _labEnemy = _world.Teams.Add(BattleSideEnum.Attacker, 0xFF902020u, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team t in _world.Teams.Where(t => t != _labEnemy)) { t.SetIsEnemyOf(_labEnemy, false); _labEnemy.SetIsEnemyOf(t, false); }
            _labEnemy.SetIsEnemyOf(_world.PlayerTeam, true);
            _world.PlayerTeam.SetIsEnemyOf(_labEnemy, true);
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            Vec2 side = new Vec2(-look.y, look.x);
            Vec2 c = me.Position.AsVec2 + look * 8f;
            Agent victim = Spawn(_labEnemy, Ground(c, me.Position.z), -look);
            Agent buddy1 = Spawn(_labEnemy, Ground(c + side * 2f, me.Position.z), -look);
            Agent buddy2 = Spawn(_labEnemy, Ground(c - side * 2f, me.Position.z), -look);
            Agent striker = Spawn(_world.PlayerTeam, Ground(c + look * 1.5f, me.Position.z), look);   // behind the victim (he faces the player)
            yield return 1.5f;

            // Stamina: spent, then back (only while combat_stamina is on: the user 12-01 removed it from the shipped game).
            CombatMechanics.State s = m.StateOf(victim);
            if (s == null) { _check(false, "lab: no combat state for the victim"); yield break; }
            float swing0 = victim.AgentDrivenProperties.SwingSpeedMultiplier, speed0 = victim.AgentDrivenProperties.MaxSpeedMultiplier;
            if (!CombatMechanics.StaminaOn) _record("  stamina: off (combat_stamina=0, the user 12-01) -- its checks are skipped");
            else
            {
                _check(s.Stamina >= s.Max * 0.99f, $"stamina: a fresh man has his wind ({s.Stamina:F0} of {s.Max:F0})");
                s.Stamina = 0f;
                s.LastSpend = m.Now;
                yield return 0.6f;
                float swing1 = victim.AgentDrivenProperties.SwingSpeedMultiplier, speed1 = victim.AgentDrivenProperties.MaxSpeedMultiplier;
                _check(s.Tier == 3 && swing1 < swing0 * 0.8f && speed1 < speed0 * 0.95f,
                       $"stamina: spent, he swings slower ({swing0:F2} -> {swing1:F2}) and moves slower ({speed0:F2} -> {speed1:F2})");
                AgentApplyDamageModelProbe(victim, striker, out bool crushed);
                _check(crushed, "stamina: a spent man's block crushes through (the guard breaks)");
                yield return 4f;
                _check(s.Stamina > s.Max * 0.3f, $"stamina: at rest it comes back ({s.Stamina:F0} of {s.Max:F0} after 4 s)");
                s.Stamina = s.Max;
                yield return 0.6f;
                _check(Math.Abs(victim.AgentDrivenProperties.SwingSpeedMultiplier - swing0) < 0.01f, $"stamina: rested, his swing is back ({victim.AgentDrivenProperties.SwingSpeedMultiplier:F2})");
            }

            // Injuries.
            int hp = (int)(victim.HealthLimit * 0.3f);
            victim.Health = victim.HealthLimit;
            Strike(victim, null, BoneBodyPartType.Legs, hp);
            yield return 0.6f;
            float speed2 = victim.AgentDrivenProperties.MaxSpeedMultiplier;
            _check(s.Leg >= 0.4f && speed2 < speed0 * 0.85f, $"injuries: a leg wound ({s.Leg:F2}) makes him limp ({speed0:F2} -> {speed2:F2})");
            float inacc0 = victim.AgentDrivenProperties.WeaponInaccuracy;
            Strike(victim, null, BoneBodyPartType.ArmRight, hp);
            yield return 0.6f;
            _check(s.Arm >= 0.4f && victim.AgentDrivenProperties.SwingSpeedMultiplier < swing0 * 0.9f && (inacc0 <= 0f || victim.AgentDrivenProperties.WeaponInaccuracy > inacc0),
                   $"injuries: an arm wound ({s.Arm:F2}) slows the swing ({victim.AgentDrivenProperties.SwingSpeedMultiplier:F2}) and spoils the aim ({inacc0:F4} -> {victim.AgentDrivenProperties.WeaponInaccuracy:F4})");
            Strike(victim, null, BoneBodyPartType.Head, hp);
            yield return 0.3f;
            bool dazed = s.Dazed;
            float wears = s.DazedUntil - m.Now;
            yield return Math.Max(0.5f, wears + 1f);
            _check(dazed && !s.Dazed, $"injuries: a head blow dazes him, and it wears off ({wears:F1} s)");
            victim.Health = victim.HealthLimit;

            // Morale shock: from the front, then from behind, then a charge.
            float Morale(Agent a) => a.GetMorale();
            foreach (Agent a in new[] { victim, buddy1, buddy2 }) a.SetMorale(80f);
            striker.TeleportToPosition(Ground(victim.Position.AsVec2 - victim.LookDirection.AsVec2 * -1.5f, victim.Position.z));   // in front of him
            yield return 1.2f;
            Strike(victim, striker, BoneBodyPartType.Chest, 5);
            yield return 0.3f;
            float front = 80f - Morale(victim);
            striker.TeleportToPosition(Ground(victim.Position.AsVec2 - victim.LookDirection.AsVec2 * 1.5f, victim.Position.z));   // behind him
            foreach (Agent a in new[] { victim, buddy1, buddy2 }) a.SetMorale(80f);
            yield return 1.2f;
            Strike(victim, striker, BoneBodyPartType.Chest, 5);
            yield return 0.3f;
            float rear = 80f - Morale(victim), nearby = 80f - Math.Max(Morale(buddy1), Morale(buddy2));
            _check(rear >= 5f && rear > front + 3f && nearby > 1f,
                   $"morale: a blow from behind shakes him ({rear:F1}, from the front {front:F1}) and the men by him ({nearby:F1})");
            foreach (Agent a in new[] { victim, buddy1, buddy2 }) a.SetMorale(80f);
            yield return 1.2f;
            Strike(victim, striker, BoneBodyPartType.Chest, 5, charge: true);
            yield return 0.3f;
            float charged = 80f - Morale(victim);
            _check(charged >= 8f, $"morale: a charge's impact shakes him harder ({charged:F1})");
            _record($"  lab: {m.Report()}");
        }

        /// <summary>The mission's own damage model's guard-break decision, for a defender (patched).</summary>
        private static void AgentApplyDamageModelProbe(Agent defender, Agent attacker, out bool crushed)
        {
            var model = MissionGameModels.Current.AgentApplyDamageModel;
            crushed = model.DecideCrushedThrough(attacker, defender, 10f, Agent.UsageDirection.AttackLeft, StrikeType.Swing, null, false);
        }

        // ---------------------------------------------------------------- a real fight

        private IEnumerable<float> RealFight(CombatMechanics m)
        {
            int swings0 = m.Swings, blocks0 = m.BlocksTaken, wounds0 = m.LegWounds + m.ArmWounds + m.Dazes, shocks0 = m.RearHits + m.FlankHits + m.ChargeHits, refresh0 = m.Refreshes;
            float spent0 = m.StaminaSpent;
            _goHome();
            yield return 1f;
            MobileParty bandits = _bringBandits(25);
            if (bandits == null) { _check(false, "fight: bandits"); yield break; }
            float lowest = 1f;
            int tired = 0;
            var watch = _fight(bandits).GetEnumerator();
            float t = 0f;
            while (true)
            {
                bool more;
                try { more = watch.MoveNext(); }
                catch (Exception e) { _check(false, $"fight threw {e.GetType().Name}: {e.Message}"); break; }
                if (!more) break;
                t += watch.Current;
                foreach (Agent a in _world.Agents.Where(x => x.IsHuman && x.IsActive()).Take(300))
                {
                    CombatMechanics.State s = m.StateOf(a);
                    if (s == null) continue;
                    lowest = Math.Min(lowest, s.Stamina / s.Max);
                    if (s.Tier >= 2) tired++;
                }
                yield return watch.Current;
            }
            _check(m.Swings > swings0 && (!CombatMechanics.StaminaOn || m.StaminaSpent > spent0), $"fight: swings counted ({m.Swings - swings0} swings, {m.StaminaSpent - spent0:F0} stamina spent)");
            _check(m.BlocksTaken > blocks0, $"fight: blows stopped on a guard cost the defender ({m.BlocksTaken - blocks0} blocks)");
            if (CombatMechanics.StaminaOn) _check(lowest < 0.5f && m.Refreshes > refresh0, $"fight: men tire (lowest {lowest:P0}, {tired} tired samples, {m.Refreshes - refresh0} stat refreshes)");
            _check(m.LegWounds + m.ArmWounds + m.Dazes > wounds0, $"fight: wounds land ({m.LegWounds + m.ArmWounds + m.Dazes - wounds0})");
            _record($"  fight: shocks {m.RearHits + m.FlankHits + m.ChargeHits - shocks0} (rear {m.RearHits}, flank {m.FlankHits}, charge {m.ChargeHits}), formations shaken {m.FormationsShaken}, guard breaks {m.GuardBreaks}, {t:F0} s");
        }
    }
}
