using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// The lasting wounds in a mission (LastingWounds holds them): heavy blows and knock-outs on heroes roll them; a
    /// one-handed hero holds one-handed weapons only (and no shield without his hook); the stat postfix slows a lost hand
    /// (until he adapts), spoils a lost eye's aim and slows a crippled leg; the lost hand's bone is scaled away
    /// (MBAgentVisuals.ApplySkeletonScale, combat_wound_hand_visual).
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool HandVisualOn => BattleSettings.CombatWoundHandVisual;

        public int WoundRolls, HandsEnforced, HandsHidden;
        private readonly HashSet<Agent> _handScaled = new HashSet<Agent>();
        private readonly HashSet<Agent> _toldHands = new HashSet<Agent>();

        private static Hero HeroOf(Agent a) => (a?.Character as CharacterObject)?.HeroObject;

        private void WoundHit(Agent a, in Blow blow)
        {
            Hero h = HeroOf(a);
            if (h == null) return;
            float share = blow.InflictedDamage / Math.Max(1f, a.HealthLimit);
            // A lasting concussion: a hard blow anywhere may daze him again (15 %).
            if (share >= 0.2f && InjuriesOn && LastingWounds.Has(h, Wound.Concussion) && MBRandom.RandomFloat < 0.15f)
            {
                State cs = Get(a);
                cs.Dazed = true;
                cs.DazedUntil = Math.Max(cs.DazedUntil, _t + 3f);
                if (a == Agent.Main) Say(new TextObject("{=!}The old head wound -- the world swims."));
            }
            if (share < 0.25f) return;
            WoundRolls++;
            bool fire = blow.WeaponRecord.WeaponFlags.HasAnyFlag(WeaponFlags.Burning);
            LastingWounds.Instance?.RollFromBlow(h, blow.VictimBodyPart, blow.DamageType, share, false, fire);
        }

        private void WoundRemoved(Agent a, AgentState state, KillingBlow kb)
        {
            if (state != AgentState.Unconscious) return;
            Hero h = HeroOf(a);
            if (h == null) return;
            WoundRolls++;
            LastingWounds.Instance?.RollFromBlow(h, kb.VictimBodyPart, (DamageTypes)kb.DamageType, 0.3f, true);
        }

        /// <summary>Every step of a wounded hero's agent: one thing in his one hand; the hand's bone once.</summary>
        private void StepWounded(Agent a, State s)
        {
            Hero h = HeroOf(a);
            if (h == null || _t < s.HandsCheckAt) return;
            if (HandVisualOn && !_handScaled.Contains(a) && _t - s.Born > 1f && LastingWounds.Has(h, LastingWounds.LostHandOrArm | LastingWounds.LostLeg)) HideHand(a, h);
            if (!LastingWounds.OneHanded(h)) return;
            s.HandsCheckAt = _t + 0.5f;
            EquipmentIndex main = a.GetPrimaryWieldedItemIndex(), off = a.GetOffhandWieldedItemIndex();
            bool changed = false;
            if (main != EquipmentIndex.None && LastingWounds.NeedsTwoHands(a.Equipment[main].Item, h))
            {
                a.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.WithAnimation);
                // His best one-handed weapon instead.
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                {
                    ItemObject it = a.Equipment[i].Item;
                    if (it?.WeaponComponent?.PrimaryWeapon == null || it.WeaponComponent.PrimaryWeapon.IsShield || LastingWounds.NeedsTwoHands(it, h)) continue;
                    if (it.WeaponComponent.PrimaryWeapon.IsConsumable && !it.WeaponComponent.PrimaryWeapon.IsMeleeWeapon) continue;
                    Mission.AddTickAction(Mission.MissionTickAction.TryToWieldWeaponInSlot, a, (int)i, 0);
                    break;
                }
                changed = true;
            }
            if (off != EquipmentIndex.None && a.Equipment[off].IsShield() && (!LastingWounds.Wears(h, LastingWounds.HookId) || LastingWounds.Has(h, LastingWounds.LostArm)))
            {
                a.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.WithAnimation);
                changed = true;
            }
            if (!changed) return;
            HandsEnforced++;
            if (a == Agent.Main && _toldHands.Add(a)) Say(new TextObject("{=!}With one hand, you hold one thing: a one-handed weapon, or a shield on your hook."), 1f);
        }

        /// <summary>The lost hand's bone scaled to nothing on this agent (no new skinned asset; gloves on it go too).</summary>
        private void HideHand(Agent a, Hero h)
        {
            _handScaled.Add(a);
            try
            {
                MBAgentVisuals v = a.AgentVisuals;
                if (v == null) return;
                var bones = new List<sbyte>();
                if (LastingWounds.Has(h, Wound.LostLeftHand | Wound.LostLeftArm)) bones.Add(v.GetRealBoneIndex(HumanBone.HandL));
                if (LastingWounds.Has(h, Wound.LostRightHand | Wound.LostRightArm)) bones.Add(v.GetRealBoneIndex(HumanBone.HandR));
                // From the elbow (the forearm with the hand), below the knee (the calf and the foot): the same bone scale.
                if (LastingWounds.Has(h, Wound.LostLeftArm)) bones.Add(v.GetRealBoneIndex(HumanBone.ForearmL));
                if (LastingWounds.Has(h, Wound.LostRightArm)) bones.Add(v.GetRealBoneIndex(HumanBone.ForearmR));
                if (LastingWounds.Has(h, Wound.LostLeftLeg)) { bones.Add(v.GetRealBoneIndex(HumanBone.CalfL)); bones.Add(v.GetRealBoneIndex(HumanBone.FootL)); }
                if (LastingWounds.Has(h, Wound.LostRightLeg)) { bones.Add(v.GetRealBoneIndex(HumanBone.CalfR)); bones.Add(v.GetRealBoneIndex(HumanBone.FootR)); }
                bones.RemoveAll(b => b < 0);
                if (bones.Count == 0) return;
                var scales = new Vec3[bones.Count];
                for (int i = 0; i < scales.Length; i++) scales[i] = new Vec3(0.02f, 0.02f, 0.02f);
                v.ApplySkeletonScale(new Vec3(1f, 1f, 1f), 0f, bones.ToArray(), scales);
                AgentLodGuard.MarkRebuilt(a);
                HandsHidden++;
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: hiding {h.Name}'s hand failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A hero's wind: a wounded lung (×0.85) and broken ribs (×0.8) lower its top; a lung or a bad back (×0.85
        /// each) slow its return.</summary>
        internal static float WindMaxFactor(Agent a)
        {
            Hero h = HeroOf(a);
            if (h == null) return 1f;
            Wound w = LastingWounds.Of(h);
            return ((w & Wound.LungWound) != 0 ? 0.85f : 1f) * ((w & Wound.BrokenRibs) != 0 ? 0.8f : 1f);
        }

        internal static float WindRegenFactor(Agent a)
        {
            Hero h = HeroOf(a);
            if (h == null) return 1f;
            Wound w = LastingWounds.Of(h);
            return ((w & Wound.LungWound) != 0 ? 0.85f : 1f) * ((w & Wound.BadBack) != 0 ? 0.85f : 1f);
        }

        /// <summary>The stat postfix's part for a hero's lasting wounds.</summary>
        private static void LastingStats(Agent a, AgentDrivenProperties p)
        {
            Hero h = HeroOf(a);
            if (h == null) return;
            Wound w = LastingWounds.Of(h);
            if (w == Wound.None) return;
            if ((w & LastingWounds.LostHandOrArm) != 0)
            {
                float hands = 0.8f + 0.2f * LastingWounds.Adapted(h);
                Scale(p, DrivenProperty.SwingSpeedMultiplier, hands);
                Scale(p, DrivenProperty.ThrustOrRangedReadySpeedMultiplier, hands);
                Scale(p, DrivenProperty.HandlingMultiplier, hands);
            }
            if ((w & (Wound.LostLeftEye | Wound.LostRightEye)) != 0)
            {
                Scale(p, DrivenProperty.WeaponInaccuracy, 1.7f);
                Scale(p, DrivenProperty.BipedalRangedReadySpeedMultiplier, 0.9f);
            }
            if ((w & Wound.CrippledLeg) != 0 && (w & LastingWounds.LostLeg) == 0)
            {
                float feet = LastingWounds.Wears(h, LastingWounds.WoodenLegId) ? 0.9f : 0.8f;
                Scale(p, DrivenProperty.MaxSpeedMultiplier, feet);
                Scale(p, DrivenProperty.CombatMaxSpeedMultiplier, feet);
            }
            // COMBAT.md 7.5's designed rows (combat_lasting_wounds_more; the wounds are only given with it on).
            if ((w & LastingWounds.LostArm) != 0)
            {
                Scale(p, DrivenProperty.MaxSpeedMultiplier, 0.93f);   // the balance of a man missing an arm
                Scale(p, DrivenProperty.CombatMaxSpeedMultiplier, 0.93f);
            }
            if ((w & Wound.LostFingers) != 0)
            {
                Scale(p, DrivenProperty.HandlingMultiplier, 0.9f);
                Scale(p, DrivenProperty.ReloadSpeed, 0.85f);
            }
            if ((w & LastingWounds.LostLeg) != 0)
            {
                Scale(p, DrivenProperty.MaxSpeedMultiplier, 0.6f);   // a peg or a crutch: wooden leg or not
                Scale(p, DrivenProperty.CombatMaxSpeedMultiplier, 0.6f);
                Scale(p, DrivenProperty.AttributeRiding, 0.9f);
            }
            if ((w & Wound.BadKnee) != 0) Scale(p, DrivenProperty.AttributeRiding, 0.9f);
            if ((w & Wound.ShoulderWound) != 0) Scale(p, DrivenProperty.ThrustOrRangedReadySpeedMultiplier, 0.92f);
            // The rare rows (combat_lasting_wounds_rare).
            if (!LastingWounds.RareOn) return;
            if ((w & Wound.Burned) != 0) Scale(p, DrivenProperty.HandlingMultiplier, 0.9f);   // a burned hand
            if (LastingWounds.Blind(h) && !a.IsPlayerControlled)
            {
                // A blind lord on the field (only AI heroes can be blinded): he fights by sound and touch.
                Scale(p, DrivenProperty.WeaponInaccuracy, 2f);
                Scale(p, DrivenProperty.AIBlockOnDecideAbility, 0.35f);
                Scale(p, DrivenProperty.AIParryOnDecideAbility, 0.35f);
                Scale(p, DrivenProperty.AIParryOnAttackAbility, 0.35f);
                Scale(p, DrivenProperty.AIDecideOnRealizeEnemyBlockingAttackAbility, 0.3f);
                Scale(p, DrivenProperty.MaxSpeedMultiplier, 0.75f);
                Scale(p, DrivenProperty.CombatMaxSpeedMultiplier, 0.75f);
            }
        }

        /// <summary>A formation led by a deaf captain hears its orders late (COMBAT.md 7.5: deafness): its men's
        /// AiMovementDelayFactor x1.2. Read in the stats postfix; the captains are checked every 5 s (DeafCaptains).</summary>
        private static void DeafCaptainStats(Agent a, AgentDrivenProperties p)
        {
            if (!LastingWounds.RareOn) return;
            Agent cap = a.Formation?.Captain;
            if (cap == null || cap == a) return;
            Hero h = HeroOf(cap);
            if (h != null && LastingWounds.Has(h, Wound.Deaf)) Scale(p, DrivenProperty.AiMovementDelayFactor, 1.2f);
        }
    }
}
