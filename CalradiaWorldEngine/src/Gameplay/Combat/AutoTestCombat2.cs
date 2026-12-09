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
    /// "play:combat2" (AutoTestPlay; needs combat_disarms, combat_shoves, combat_walls, combat_mercy, combat_water = 1, and
    /// combat_stamina / combat_injuries for the tired and hurt cases): COMBAT.md's second tier.
    /// <list type="number">
    /// <item>the damage-model patches;</item>
    /// <item>a lab by the player: a disarmed man's weapon falls and he walks to it and picks it up; a kick on a spent man
    /// knocks him down, on a fresh one it doesn't (the decision as native asks it); a polearm drags riders down more often;
    /// three men in a shield wall shoulder to shoulder are braced (no knock-back); a man who yields drops his weapons,
    /// leaves the fight, surrenders and kneels, the use key spares him (knocked out: a prisoner) and a second one is
    /// finished (killed); wading slows the feet;</item>
    /// <item>a real fight with every switch on: no errors, and what happened counted.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestCombat2
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Func<int, MobileParty> _bringBandits;
        private readonly Func<MobileParty, IEnumerable<float>> _fight;
        private readonly Action _goHome;
        private readonly List<Agent> _lab = new List<Agent>();
        private Team _labEnemy;
        private bool _labPicked;

        public AutoTestCombat2(Mission world, Action<bool, string> check, Action<string> record, Func<int, MobileParty> bringBandits,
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
            _check(CombatMechanics.DisarmsOn && CombatMechanics.ShovesOn && CombatMechanics.WallsOn && CombatMechanics.MercyOn && CombatMechanics.WaterOn,
                   "combat tier 2 switches on (combat_disarms, combat_shoves, combat_walls, combat_mercy, combat_water)");
            CombatMechanics m = CombatMechanics.Instance;
            if (m == null) { _check(false, "the combat logic is in the world"); yield break; }
            string[] want = { "DecideAgentKnockedBackByBlow", "DecideAgentKnockedDownByBlow", "DecideAgentDismountedByBlow", "DecideMountRearedByBlow", "CalculatePassiveAttackDamage" };
            _check(want.All(w => CombatMechanics.Patched.Any(p => p.EndsWith("." + w))), $"patched: {string.Join(", ", CombatMechanics.Patched)}");
            _goHome();
            yield return 2f;
            _labEnemy = _world.Teams.Add(BattleSideEnum.Attacker, 0xFF902020u, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team t in _world.Teams.Where(t => t != _labEnemy)) { t.SetIsEnemyOf(_labEnemy, false); _labEnemy.SetIsEnemyOf(t, false); }
            _labEnemy.SetIsEnemyOf(_world.PlayerTeam, true);
            _world.PlayerTeam.SetIsEnemyOf(_labEnemy, true);
            foreach (float w in ShovesAndRiders(m)) yield return w;
            foreach (float w in Walls(m)) yield return w;
            foreach (float w in Mercy(m)) yield return w;
            foreach (float w in Water(m)) yield return w;
            foreach (float w in Disarm(m)) yield return w;   // last: the pick-up has taken the game down twice
            foreach (Agent a in _lab) if (a.IsActive()) a.FadeOut(true, false);
            _lab.Clear();
            yield return 1f;
            foreach (float w in RealFight(m)) yield return w;
        }

        // ---------------------------------------------------------------- helpers

        private Vec3 Ground(Vec2 xy, float z)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, z + 1f));
            return new Vec3(xy.x, xy.y, wp.GetGroundZ());
        }

        private Vec2 Look => _world.MainAgent.LookDirection.AsVec2.Normalized();
        private Vec2 Front(float d) => _world.MainAgent.Position.AsVec2 + Look * d;

        private static CharacterObject Troop(Func<CharacterObject, bool> want)
        {
            CharacterObject basic = Hero.MainHero.Culture.BasicTroop;
            var seen = new List<CharacterObject>();
            var q = new Queue<CharacterObject>();
            if (basic != null) q.Enqueue(basic);
            while (q.Count > 0 && seen.Count < 40)
            {
                CharacterObject c = q.Dequeue();
                if (seen.Contains(c)) continue;
                seen.Add(c);
                if (want(c)) return c;
                foreach (CharacterObject u in c.UpgradeTargets ?? Array.Empty<CharacterObject>()) q.Enqueue(u);
            }
            return null;
        }

        private static bool HasShield(CharacterObject c) => Enumerable.Range(0, 4).Any(i => c.FirstBattleEquipment[i].Item?.Type == ItemObject.ItemTypeEnum.Shield);

        private Agent Spawn(CharacterObject c, Team team, Vec3 at, Vec2 dir, bool horse = false, Equipment eq = null, bool immortal = true, Formation formation = null)
        {
            var data = new AgentBuildData(c).Team(team).InitialPosition(in at).InitialDirection(in dir).NoHorses(!horse)
                .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI);
            if (eq != null) data = data.Equipment(eq);
            if (formation != null) data = data.Formation(formation);
            Agent a = _world.SpawnAgent(data);
            if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));   // as native's AgentHumanAILogic gives every AI man
            a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
            if (immortal) a.SetMortalityState(Agent.MortalityState.Immortal);
            a.SetIsAIPaused(true);
            _lab.Add(a);
            return a;
        }

        private static AttackCollisionData Alternative(Agent victim) =>
            AttackCollisionData.GetAttackCollisionDataForDebugPurpose(false, false, true, true, false, false, false, false, false, false, false, false,
                CombatCollisionResult.StrikeAgent, -1, 0, 2, victim.Monster.MainHandItemBoneIndex, BoneBodyPartType.Chest, victim.Monster.MainHandItemBoneIndex,
                Agent.UsageDirection.AttackLeft, -1, CombatHitResultFlags.NormalHit, 0.5f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, Vec3.Up, victim.LookDirection,
                victim.Position, Vec3.Zero, Vec3.Zero, victim.Velocity, Vec3.Up);

        // ---------------------------------------------------------------- disarms

        private IEnumerable<float> Disarm(CombatMechanics m)
        {
            CharacterObject c = Troop(x => Enumerable.Range(0, 4).Any(i => x.FirstBattleEquipment[i].Item?.Type == ItemObject.ItemTypeEnum.OneHandedWeapon)) ?? Hero.MainHero.Culture.BasicTroop;
            // One weapon only: a disarmed man has nothing else to draw.
            var eq = c.FirstBattleEquipment.Clone(true);
            EquipmentElement one = Enumerable.Range(0, 4).Select(i => c.FirstBattleEquipment[i]).FirstOrDefault(e => e.Item?.Type == ItemObject.ItemTypeEnum.OneHandedWeapon);
            if (one.Item == null) one = Enumerable.Range(0, 4).Select(i => c.FirstBattleEquipment[i]).FirstOrDefault(e => e.Item?.WeaponComponent != null && e.Item.Type != ItemObject.ItemTypeEnum.Shield);
            eq[EquipmentIndex.Weapon0] = one;
            Agent a = Spawn(c, _labEnemy, Ground(Front(6f), _world.MainAgent.Position.z), -Look, eq: eq);
            yield return 1f;
            ItemObject item = one.Item;
            bool dropped = m.Disarm(a, "test");
            yield return 1f;
            bool emptyHand = a.GetPrimaryWieldedItemIndex() == EquipmentIndex.None;
            _check(dropped && emptyHand && item != null, $"disarm: {a.Name}'s {item?.Name} knocked from his hand (hand empty {emptyHand})");
            // He goes for it.
            a.SetIsAIPaused(false);
            a.SetWatchState(Agent.WatchState.Alarmed);
            int picks0 = m.PickUps;
            for (int i = 0; i < 60 && m.PickUps == picks0; i++) yield return 0.5f;
            EquipmentIndex now = a.GetPrimaryWieldedItemIndex();
            bool armed = now != EquipmentIndex.None && a.Equipment[now].Item == item;
            _labPicked = m.PickUps > picks0 || armed;
            _record($"  disarm: the lab man {(_labPicked ? "picked his weapon up" : "did not get his weapon back")} (pick-ups {m.PickUps - picks0}, armed {armed}; HumanAIComponent {a.HumanAIComponent != null})");
            a.SetIsAIPaused(true);
        }

        // ---------------------------------------------------------------- shoves, riders

        private IEnumerable<float> ShovesAndRiders(CombatMechanics m)
        {
            CharacterObject c = Hero.MainHero.Culture.BasicTroop;
            Agent v = Spawn(c, _labEnemy, Ground(Front(7f), _world.MainAgent.Position.z), -Look);
            Agent atk = Spawn(c, _world.PlayerTeam, Ground(Front(5.8f), _world.MainAgent.Position.z), Look);
            yield return 1f;
            CombatMechanics.State s = m.StateOf(v);
            AttackCollisionData kick = Alternative(v);
            int fresh = 0, spent = 0;
            for (int i = 0; i < 40; i++)
            {
                bool r = false;
                CombatMechanics.KnockedDownPostfix(atk, v, ref kick, ref r);
                if (r) fresh++;
            }
            s.Stamina = 0f;
            s.Tier = 3;
            float leg0 = s.Leg;
            if (!CombatMechanics.StaminaOn) s.Leg = 0.5f;   // combat_stamina off (the user 12-01): a limping man stands in for a spent one
            for (int i = 0; i < 40; i++)
            {
                bool r = false;
                CombatMechanics.KnockedDownPostfix(atk, v, ref kick, ref r);
                if (r) spent++;
            }
            s.Stamina = s.Max;
            s.Leg = leg0;
            _check(fresh == 0 && spent >= 10, $"shoves: a kick knocks a spent (or limping) man down ({spent} of 40), never a fresh one ({fresh} of 40)");

            CharacterObject cav = Troop(x => x.HasMount());
            if (cav == null) { _record("  riders: no mounted troop in the culture's tree -- the unhorsing odds are not driven"); yield break; }
            Agent rider = Spawn(cav, _labEnemy, Ground(Front(10f), _world.MainAgent.Position.z), -Look, horse: true);
            yield return 1.5f;
            if (!rider.HasMount) { _record("  riders: the rider spawned without his horse"); yield break; }
            WeaponComponentData pole = Game.Current.ObjectManager.GetObjectTypeList<ItemObject>()
                .FirstOrDefault(x => x.WeaponComponent?.PrimaryWeapon?.WeaponClass == WeaponClass.TwoHandedPolearm)?.WeaponComponent?.PrimaryWeapon;
            int pulled = 0;
            for (int i = 0; i < 100; i++)
            {
                bool r = false;
                CombatMechanics.DismountedPostfix(atk, rider, pole, ref r);
                if (r) pulled++;
            }
            _check(pole != null && pulled >= 1 && pulled <= 15, $"unhorsing: a polearm drags a rider down more often ({pulled} of 100 extra blows, ~5 expected)");
        }

        // ---------------------------------------------------------------- walls

        private IEnumerable<float> Walls(CombatMechanics m)
        {
            CharacterObject c = Troop(HasShield) ?? Hero.MainHero.Culture.BasicTroop;
            Vec2 side = new Vec2(-Look.y, Look.x);
            Vec2 at = Front(9f);
            // Their shield wall by the test override: putting the lab's men into a formation of this late-added team threw in
            // Agent.Formation's setter and left native's formation state broken (the game went down, play:combat2 run 1).
            // The real fight below orders the player's own formations into a shield wall.
            var line = new List<Agent>();
            for (int i = -1; i <= 1; i++) line.Add(Spawn(c, _labEnemy, Ground(at + side * (0.9f * i), _world.MainAgent.Position.z), -Look));
            CombatMechanics.ArrangementOverride = x => line.Contains(x) ? ArrangementOrder.ArrangementOrderEnum.ShieldWall : (ArrangementOrder.ArrangementOrderEnum?)null;
            yield return 1.5f;
            Agent mid = line[1];
            bool shield = mid.GetOffhandWieldedItemIndex() != EquipmentIndex.None && mid.HasShieldCached;
            bool braced = m.IsBraced(mid);
            bool knocked = true;
            CombatMechanics.KnockedBackPostfix(null, mid, ref knocked);
            _check(braced && !knocked, $"walls: three men shoulder to shoulder in a shield wall are braced ({braced}, shield up {shield}) and not knocked back ({!knocked})");
            line[0].TeleportToPosition(Ground(at + side * -6f, _world.MainAgent.Position.z));
            line[2].TeleportToPosition(Ground(at + side * 6f, _world.MainAgent.Position.z));
            yield return 0.8f;
            _check(!m.IsBraced(mid), "walls: alone, he is not braced");
            CombatMechanics.ArrangementOverride = null;
        }

        // ---------------------------------------------------------------- mercy

        private IEnumerable<float> Mercy(CombatMechanics m)
        {
            CharacterObject c = Hero.MainHero.Culture.BasicTroop;
            Agent a = Spawn(c, _labEnemy, Ground(Front(2f), _world.MainAgent.Position.z), -Look, immortal: false);
            Agent b = Spawn(c, _labEnemy, Ground(Front(2f) + new Vec2(-Look.y, Look.x) * 3f, _world.MainAgent.Position.z), -Look, immortal: false);
            yield return 1f;
            Team before = a.Team;
            m.Yield(a);
            yield return 1f;
            bool unarmed = a.GetPrimaryWieldedItemIndex() == EquipmentIndex.None;
            bool neutral = a.Team != before && !a.Team.IsEnemyOf(_world.PlayerTeam);
            string act0 = a.GetCurrentAction(0).GetName();
            _check(m.IsYielded(a) && unarmed && neutral, $"mercy: {a.Name} yields -- weapons down ({unarmed}), out of the fight ({neutral}), {act0}");
            yield return 2.5f;
            string act1 = a.GetCurrentAction(0).GetName();
            _check(act1 != act0, $"mercy: then he kneels ({act1})");
            bool spared = Interaction.InteractionHub.Instance?.TryInteract(a) == true;
            yield return 1f;
            _check(spared && a.State == AgentState.Unconscious, $"mercy: the use key spares him -- knocked out, a prisoner after the battle ({a.State}; last interaction {Interaction.InteractionHub.Instance?.LastInteraction})");
            m.Yield(b);
            yield return 1f;
            m.Finish(b, _world.MainAgent);
            yield return 1f;
            _check(b.State == AgentState.Killed, $"mercy: a second one is finished ({b.State})");
        }

        // ---------------------------------------------------------------- water

        private IEnumerable<float> Water(CombatMechanics m)
        {
            CharacterObject c = Hero.MainHero.Culture.BasicTroop;
            Agent a = Spawn(c, _labEnemy, Ground(Front(5f), _world.MainAgent.Position.z), -Look);
            yield return 1f;
            float dry = a.AgentDrivenProperties.MaxSpeedMultiplier;
            CombatMechanics.DepthOverride = x => x == a ? 0.9f : 0f;
            yield return 1f;
            float wet = a.AgentDrivenProperties.MaxSpeedMultiplier;
            CombatMechanics.State s = m.StateOf(a);
            _check(s != null && s.Wade > 0.4f && wet < dry * 0.85f, $"water: wading waist deep ({s?.Wade:F2}) slows him ({dry:F2} -> {wet:F2})");
            CombatMechanics.DepthOverride = null;
            yield return 1f;
            _check(Math.Abs(a.AgentDrivenProperties.MaxSpeedMultiplier - dry) < 0.01f, "water: out of it, his pace is back");
        }

        // ---------------------------------------------------------------- a real fight

        private IEnumerable<float> RealFight(CombatMechanics m)
        {
            int f0 = m.Failures;
            _goHome();
            yield return 1f;
            MobileParty bandits = _bringBandits(30);
            if (bandits == null) { _check(false, "fight: bandits"); yield break; }
            bool ordered = false;
            int braced0 = m.Braced;
            foreach (float w in _fight(bandits))
            {
                if (!ordered && Context.OpenWorldCampaignContext.InPlayerFight && _world.PlayerTeam?.PlayerOrderController != null)
                {
                    // The player's men into a shield wall: the real brace path (native formations).
                    ordered = true;
                    _world.PlayerTeam.PlayerOrderController.SelectAllFormations();
                    _world.PlayerTeam.PlayerOrderController.SetOrder(OrderType.ArrangementCloseOrder);
                    _record("  fight: the player's formations ordered into a shield wall");
                }
                yield return w;
            }
            _record($"  fight: braced blows {m.Braced - braced0}");
            _check(m.Failures == f0, $"fight: no errors in the combat logic ({m.Failures - f0})");
            // The pick-up: a disarmed man walks to his weapon and native's AI pick-up hands it back -- the lab's or any
            // in the real fight (whose men get native's HumanAIComponent as they enlist).
            _check(_labPicked || m.PickUps > 0, $"disarm: a disarmed man picked his weapon up again (lab {_labPicked}, in the fight {m.PickUps} of {m.Disarms} disarms)");
            _record($"  fight: fighters given native's HumanAIComponent as they enlisted: {OpenWorldBattles.AIComponentsAdded}");
            _record($"  fight: disarms {m.Disarms}, pick-ups {m.PickUps}, shoves {m.Shoves}, knocked down {m.KnockedDown}, unhorsed {m.Unhorsed}, braced {m.Braced}, rears {m.Rears}, " +
                    $"pike hits {m.PikeHits}, yields {m.Yields}, spared {m.Spared}, finished {m.Finished}, wading {m.Wading}, shields lost {m.ShieldsLost}; {m.Report()}");
        }
    }
}
