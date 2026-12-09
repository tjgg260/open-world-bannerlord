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
    /// "play:combat3" (AutoTestPlay; needs combat_feints=1, combat_ambush=1, and combat_stamina / combat_morale_shock):
    /// <list type="number">
    /// <item>the ambush rule (night and standing still: caught unready; day or moving: not) and an ambush sprung on a lab
    /// team: each man loses heart as he comes in;</item>
    /// <item>two lab men duel with the feint chance raised: AI feints happen (the component on native's AI input hook)
    /// and cost wind;</item>
    /// <item>a real fight with bandits: no errors, the feints counted.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestCombat3
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Func<int, MobileParty> _bringBandits;
        private readonly Func<MobileParty, IEnumerable<float>> _fight;
        private readonly Action _goHome;
        private readonly List<Agent> _lab = new List<Agent>();

        public AutoTestCombat3(Mission world, Action<bool, string> check, Action<string> record, Func<int, MobileParty> bringBandits,
                               Func<MobileParty, IEnumerable<float>> fight, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _bringBandits = bringBandits;
            _fight = fight;
            _goHome = goHome;
        }

        private Vec3 Ground(Vec2 xy, float z)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, z + 1f));
            return new Vec3(xy.x, xy.y, wp.GetGroundZ());
        }

        private Team NewTeam(BattleSideEnum side, uint color)
        {
            Team t = _world.Teams.Add(side, color, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team o in _world.Teams.Where(o => o != t)) { o.SetIsEnemyOf(t, false); t.SetIsEnemyOf(o, false); }
            return t;
        }

        private Agent Spawn(Team team, Vec3 at, Vec2 dir)
        {
            CharacterObject c = Hero.MainHero.Culture.BasicTroop?.UpgradeTargets?.FirstOrDefault() ?? Hero.MainHero.Culture.BasicTroop;
            var data = new AgentBuildData(c).Team(team).InitialPosition(in at).InitialDirection(in dir).NoHorses(true)
                .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI);
            Agent a = _world.SpawnAgent(data);
            if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
            a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
            a.SetMortalityState(Agent.MortalityState.Immortal);
            _lab.Add(a);
            return a;
        }

        public IEnumerable<float> Run()
        {
            _check(CombatMechanics.FeintsOn && CombatMechanics.AmbushOn, "combat tier 3 switches on (combat_feints, combat_ambush)");
            CombatMechanics m = CombatMechanics.Instance;
            if (m == null) { _check(false, "the combat logic is in the world"); yield break; }
            _goHome();
            yield return 2f;
            Agent me = _world.MainAgent;
            Vec2 look = me.LookDirection.AsVec2.Normalized(), side = new Vec2(-look.y, look.x);

            // The ambush rule, then an ambush on a lab team.
            MobileParty still = MobileParty.All.FirstOrDefault(p => p.IsActive && !p.IsMoving && p.IsBandit);
            MobileParty moving = MobileParty.All.FirstOrDefault(p => p.IsActive && p.IsMoving);
            _check((still == null || (CombatMechanics.CaughtUnready(still, true) && !CombatMechanics.CaughtUnready(still, false))) &&
                   (moving == null || !CombatMechanics.CaughtUnready(moving, true)),
                   $"ambush: a party standing still at night is caught unready ({still?.Name}), by day or on the move it isn't ({moving?.Name})");
            Team prey = NewTeam(BattleSideEnum.Defender, 0xFF207020u);
            var men = new List<Agent>();
            for (int i = 0; i < 3; i++) men.Add(Spawn(prey, Ground(me.Position.AsVec2 + look * 10f + side * (i * 1.5f), me.Position.z), -look));
            yield return 1f;
            foreach (Agent a in men) a.SetMorale(80f);
            int hit0 = m.AmbushedMen;
            m.SpringAmbush(prey, "the lab");
            yield return 1.5f;
            float worst = men.Max(a => a.GetMorale());
            _check(m.AmbushedMen - hit0 == 3 && worst <= 66f, $"ambush: the lab's 3 men lose heart as the ambush is sprung (highest morale now {worst:F0}, from 80)");
            foreach (Agent a in men) a.FadeOut(true, false);

            // AI feints in a duel.
            Team red = NewTeam(BattleSideEnum.Attacker, 0xFF902020u), blue = NewTeam(BattleSideEnum.Defender, 0xFF203090u);
            red.SetIsEnemyOf(blue, true);
            blue.SetIsEnemyOf(red, true);
            Agent x = Spawn(red, Ground(me.Position.AsVec2 + look * 8f, me.Position.z), side);
            Agent y = Spawn(blue, Ground(me.Position.AsVec2 + look * 8f + side * 2.5f, me.Position.z), -side);
            foreach (Agent a in new[] { x, y }) { a.SetWatchState(Agent.WatchState.Alarmed); a.SetAutomaticTargetSelection(true); }
            CombatMechanics.FeintChanceScale = 20f;
            int feints0 = m.Feints, comps0 = m.FeintComponents;
            float spent0 = m.StaminaSpent;
            for (int i = 0; i < 60 && m.Feints == feints0; i++) yield return 0.5f;
            CombatMechanics.FeintChanceScale = 1f;
            _check(m.FeintComponents > comps0 && m.Feints > feints0, $"feints: the duellists got the feint component ({m.FeintComponents - comps0}) and feinted ({m.Feints - feints0} feints; wind spent {m.StaminaSpent - spent0:F0}; windups seen {m.FeintWindups}, decided {m.FeintDecisions})");
            foreach (Agent a in _lab) if (a.IsActive()) a.FadeOut(true, false);
            _lab.Clear();
            yield return 1f;

            // A real fight.
            int f0 = m.Failures, feintsF = m.Feints;
            MobileParty bandits = _bringBandits(25);
            if (bandits == null) { _check(false, "fight: bandits"); yield break; }
            foreach (float w in _fight(bandits)) yield return w;
            _check(m.Failures == f0, $"fight: no errors in the combat logic ({m.Failures - f0})");
            _record($"  fight: feints {m.Feints - feintsF} (components {m.FeintComponents}), player feints {m.PlayerFeints}, ambushes sprung {m.AmbushesSprung}, men caught {m.AmbushedMen}; night {Campaign.Current.IsNight}");
        }
    }
}
