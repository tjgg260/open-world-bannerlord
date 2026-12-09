using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// "play:lastingwounds" (AutoTestPlay; needs combat_lasting_wounds=1): permanent injuries on the player's own hero.
    /// <list type="number">
    /// <item>the behaviour, the items (the hook, the wooden leg), the patches;</item>
    /// <item>a heavy cut to the left arm (a synthetic blow on the player's agent, the odds raised) is a lost hand after
    /// the hour, with no surgeon; with a sure surgeon, a second roll is saved;</item>
    /// <item>one-handed: no two-handed weapon or shield in the inventory's check, a one-handed weapon still; the hook
    /// lets the shield back; slower swings, back up as he adapts;</item>
    /// <item>a lost eye: worse aim, the player's view darkened on that side; a crippled leg: slower; a scar: the face's
    /// tattoo changes; a broken nose: a courageous lord warms faster; the encyclopedia line; the hand's bone hidden;</item>
    /// <item>everything put back (the face, the wounds, the hook).</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestLastingWounds
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;

        public AutoTestLastingWounds(Mission world, Action<bool, string> check, Action<string> record)
        {
            _world = world;
            _check = check;
            _record = record;
        }

        private static void Strike(Agent victim, BoneBodyPartType part, DamageTypes type, int damage)
        {
            var blow = new Blow(victim.Index);
            blow.DamageType = type;
            blow.BoneIndex = victim.Monster.MainHandItemBoneIndex;
            blow.VictimBodyPart = part;
            blow.BaseMagnitude = damage;
            blow.GlobalPosition = victim.Position + new Vec3(0f, 0f, 1f);
            blow.DamagedPercentage = 1f;
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            blow.SwingDirection = victim.LookDirection;
            blow.Direction = victim.LookDirection;
            blow.InflictedDamage = damage;
            blow.DamageCalculated = true;
            AttackCollisionData col = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(false, false, false, true, false, false, false, false, false, false, false, false,
                CombatCollisionResult.StrikeAgent, -1, 0, (int)type, blow.BoneIndex, part, victim.Monster.MainHandItemBoneIndex, Agent.UsageDirection.AttackLeft, -1,
                CombatHitResultFlags.NormalHit, 0.5f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, Vec3.Up, blow.Direction, blow.GlobalPosition, Vec3.Zero, Vec3.Zero, victim.Velocity, Vec3.Up);
            victim.RegisterBlow(blow, in col);
        }

        private static ItemObject FirstItem(Func<ItemObject, bool> want) => MBObjectManager.Instance.GetObjectTypeList<ItemObject>().FirstOrDefault(want);

        public IEnumerable<float> Run()
        {
            _check(LastingWounds.On, "lasting wounds on (combat_lasting_wounds)");
            // After another test's fight the player can be away (captured, then ransomed: the combined run of the four
            // combat tests): wait for him to be back in the world.
            for (int i = 0; i < 90 && _world.MainAgent == null; i++) yield return 1f;
            LastingWounds lw = LastingWounds.Instance;
            CombatMechanics m = CombatMechanics.Instance;
            Hero me = Hero.MainHero;
            Agent agent = _world.MainAgent;
            _check(lw != null && m != null && agent != null, $"the lasting-wound behaviour and the combat logic are up (behaviour {lw != null}, combat logic {m != null}, player in the world {agent != null})");
            if (lw == null || m == null || agent == null) yield break;
            ItemObject hook = MBObjectManager.Instance.GetObject<ItemObject>(LastingWounds.HookId), leg = MBObjectManager.Instance.GetObject<ItemObject>(LastingWounds.WoodenLegId);
            _check(hook != null && leg != null, $"prosthetics are items ({hook?.Name}, {leg?.Name}: ModuleData/cwe_items.xml)");
            _check(new[] { "CharacterHelper.CanUseItem", "DefaultDiplomacyModel.GetEffectiveRelationChange", "EncyclopediaHeroPageVM.Refresh" }.All(p => CombatMechanics.Patched.Contains(p)),
                   $"patched: {string.Join(", ", CombatMechanics.Patched.Where(p => !p.Contains("Agent")))}");
            StaticBodyProperties face0 = me.StaticBodyProperties;
            Equipment battle0 = me.BattleEquipment.Clone();
            Agent.MortalityState mortality0 = agent.CurrentMortalityState;
            agent.SetMortalityState(Agent.MortalityState.Immortal);
            float health0 = agent.Health;
            try
            {
                foreach (float w in Lab(lw, m, me, agent, hook)) yield return w;
            }
            finally
            {
                // Put everything back.
                lw.Remove(me, (Wound)0x7F);
                LastingWounds.ChanceScale = 1f;
                LastingWounds.SurgeonOverride = null;
                me.StaticBodyProperties = face0;
                for (EquipmentIndex i = 0; i < EquipmentIndex.NumEquipmentSetSlots; i++) me.BattleEquipment[i] = battle0[i];
                if (agent.IsActive())
                {
                    agent.SetMortalityState(mortality0);
                    agent.Health = health0;
                    agent.UpdateAgentProperties();
                }
            }
            _check(LastingWounds.Of(me) == Wound.None && me.StaticBodyProperties.Equals(face0), "put back: no wounds, the face as it was");
        }

        private IEnumerable<float> Lab(LastingWounds lw, CombatMechanics m, Hero me, Agent agent, ItemObject hook)
        {
            // A heavy cut to the left arm: a lost hand within the hour, no surgeon.
            LastingWounds.ChanceScale = 1000f;
            LastingWounds.SurgeonOverride = 0f;
            int rolls0 = m.WoundRolls;
            Strike(agent, BoneBodyPartType.ArmLeft, DamageTypes.Cut, (int)(agent.HealthLimit * 0.4f));
            yield return 0.5f;
            _check(m.WoundRolls > rolls0 && lw.Pending > 0, $"a heavy cut to the left arm rolls a lasting wound ({lw.Pending} pending)");
            lw.ResolvePending();
            _check(LastingWounds.Has(me, Wound.LostLeftHand), $"no surgeon: {me.Name} has lost the left hand ({LastingWounds.Describe(me)})");
            // A sure surgeon saves the next.
            LastingWounds.SurgeonOverride = 1f;
            int saved0 = lw.Saved;
            lw.RollFromBlow(me, BoneBodyPartType.Legs, DamageTypes.Blunt, 0.4f, false);
            lw.ResolvePending();
            _check(lw.Saved > saved0 && !LastingWounds.Has(me, Wound.CrippledLeg), $"a surgeon saves the leg ({lw.Saved - saved0} saved)");
            LastingWounds.ChanceScale = 1f;

            // One-handed: the inventory's check.
            ItemObject twoHander = FirstItem(x => x.ItemType == ItemObject.ItemTypeEnum.TwoHandedWeapon && x.Difficulty == 0);
            ItemObject oneHander = FirstItem(x => x.ItemType == ItemObject.ItemTypeEnum.OneHandedWeapon && x.Difficulty == 0);
            ItemObject shield = FirstItem(x => x.ItemType == ItemObject.ItemTypeEnum.Shield && x.Difficulty == 0);
            bool two = Helpers.CharacterHelper.CanUseItem(me.CharacterObject, new EquipmentElement(twoHander), out _);
            bool one = Helpers.CharacterHelper.CanUseItem(me.CharacterObject, new EquipmentElement(oneHander), out _);
            bool shieldOk = Helpers.CharacterHelper.CanUseItem(me.CharacterObject, new EquipmentElement(shield), out _);
            _check(!two && one && !shieldOk, $"one hand: no {twoHander?.Name} ({two}) or {shield?.Name} ({shieldOk}), a {oneHander?.Name} still ({one})");
            me.BattleEquipment[EquipmentIndex.Gloves] = new EquipmentElement(hook);
            bool hooked = Helpers.CharacterHelper.CanUseItem(me.CharacterObject, new EquipmentElement(shield), out _);
            _check(hooked, $"with the {hook?.Name}, the shield straps on again ({hooked})");

            // Slower swings, until he adapts.
            agent.UpdateAgentProperties();
            yield return 0.3f;
            float swingHurt = agent.AgentDrivenProperties.SwingSpeedMultiplier;
            for (int d = 0; d < 60; d++) lw.Adapt();
            agent.UpdateAgentProperties();
            yield return 0.3f;
            float swingAdapted = agent.AgentDrivenProperties.SwingSpeedMultiplier;
            _check(swingAdapted > swingHurt * 1.05f && LastingWounds.Adapted(me) > 0.5f,
                   $"he adapts: swing {swingHurt:F2} -> {swingAdapted:F2} after 60 days ({LastingWounds.Adapted(me):P0})");
            yield return 2f;
            _record($"  the hand's bone hidden on {m.HandsHidden} agents (MBAgentVisuals.ApplySkeletonScale), hands enforced {m.HandsEnforced}; failures {m.Failures}");
            _check(m.HandsHidden > 0, "the lost hand's bone is scaled away on his agent");

            // A lost eye; a crippled leg. The aim is measured with a missile weapon in his hand (with a blade it is 0 either
            // way): javelins, which he can still throw one-handed (a bow needs the hand he has lost).
            ItemObject javelin = MBObjectManager.Instance.GetObjectTypeList<ItemObject>().FirstOrDefault(i => i.ItemType == ItemObject.ItemTypeEnum.Thrown
                && i.PrimaryWeapon != null && i.PrimaryWeapon.IsRangedWeapon && (i.PrimaryWeapon.WeaponFlags & WeaponFlags.NotUsableWithOneHand) == 0 && !LastingWounds.NeedsTwoHands(i, me));
            // A free slot (the extra one too); with all four full (the merged run: he carried four), one he is not
            // wielding is borrowed and given back after.
            EquipmentIndex thrown = EquipmentIndex.None;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i <= EquipmentIndex.ExtraWeaponSlot && thrown == EquipmentIndex.None; i++)
                if (agent.Equipment[i].IsEmpty) thrown = i;
            MissionWeapon borrowed = MissionWeapon.Invalid;
            if (thrown == EquipmentIndex.None)
            {
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.ExtraWeaponSlot && thrown == EquipmentIndex.None; i++)
                    if (i != agent.GetPrimaryWieldedItemIndex() && i != agent.GetOffhandWieldedItemIndex()) thrown = i;
                if (thrown != EquipmentIndex.None)
                {
                    borrowed = agent.Equipment[thrown];
                    agent.RemoveEquippedWeapon(thrown);
                }
            }
            _record($"  aim: {javelin?.Name} into slot {thrown}{(borrowed.IsEmpty ? "" : $" (borrowed from {borrowed.Item?.Name})")}");
            if (javelin != null && thrown != EquipmentIndex.None)
            {
                var weapon = new MissionWeapon(javelin, null, null);
                agent.EquipWeaponWithNewEntity(thrown, ref weapon);
                agent.TryToWieldWeaponInSlot(thrown, Agent.WeaponWieldActionType.Instant, false);
                yield return 0.5f;
                agent.UpdateAgentProperties();
                yield return 0.2f;
            }
            string held = agent.WieldedWeapon.Item?.Name?.ToString() ?? "nothing";
            float aim0 = agent.AgentDrivenProperties.WeaponInaccuracy, speed0 = agent.AgentDrivenProperties.MaxSpeedMultiplier;
            lw.Apply(me, Wound.LostRightEye, "a test");
            lw.Apply(me, Wound.CrippledLeg, "a test");
            agent.UpdateAgentProperties();
            yield return 0.5f;
            float aim1 = agent.AgentDrivenProperties.WeaponInaccuracy, speed1 = agent.AgentDrivenProperties.MaxSpeedMultiplier;
            bool vignette = CombatHudView.Instance?.VM?.BlindRight == true;
            if (thrown != EquipmentIndex.None && !agent.Equipment[thrown].IsEmpty) agent.RemoveEquippedWeapon(thrown);
            if (!borrowed.IsEmpty) agent.EquipWeaponWithNewEntity(thrown, ref borrowed);
            _check(speed1 < speed0 * 0.85f && aim0 > 0f && aim1 > aim0 * 1.5f && vignette,
                   $"a lost eye spoils the aim (throwing {held}: inaccuracy {aim0:F4} -> {aim1:F4}) and darkens the right of the view ({vignette}); a crippled leg slows him ({speed0:F2} -> {speed1:F2})");

            // A scar on the face; a broken nose and a courageous lord.
            StaticBodyProperties before = me.StaticBodyProperties;
            Hero brave = Hero.AllAliveHeroes.FirstOrDefault(x => x.IsLord && x != me && x.GetTraitLevel(DefaultTraits.Valor) > 0);
            // (Before the second scar: two scars mark him as a broken nose does, so the baseline is taken unmarked.)
            int plain = brave != null ? Campaign.Current.Models.DiplomacyModel.GetEffectiveRelationChange(me, brave, 10) : 0;
            lw.Apply(me, Wound.Scarred, "a test");
            _check(!me.StaticBodyProperties.Equals(before), $"a scar marks his face (a native scar tattoo; {LastingWounds.Scars(me)} scars; {LastingWounds.LastFace})");
            if (brave != null)
            {
                lw.Apply(me, Wound.BrokenNose, "a test");
                int marked = Campaign.Current.Models.DiplomacyModel.GetEffectiveRelationChange(me, brave, 10);
                _check(marked > plain, $"a broken nose: {brave.Name} (Valor {brave.GetTraitLevel(DefaultTraits.Valor)}) warms faster ({plain} -> {marked})");
            }
            else _record("  no lord with Valor to test the relation effect");
            string line = LastingWounds.Describe(me);
            _check(line.Contains("left hand") && line.Contains("right eye") && line.Contains("leg") && line.Contains("scar"), $"the encyclopedia line: \"{line}\"");
        }
    }
}
