using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// A really fast horse for running around the world (free play; user, 2026-10-16). <c>player_horse_speed</c> in
    /// battle_settings.txt, or <c>horse=N</c> on the launch line (explore.ps1 -FastHorse): above 1, the player's hero gets
    /// the fastest native horse if they have none, and the player's own mount -- that one only -- runs at N times its
    /// native speed and acceleration.
    /// <para>The engine reads mount speed from the horse agent's driven properties (SandboxAgentStatCalculateModel:
    /// MountSpeed = 0.22 x (1 + the horse's speed); MountDashAccelerationMultiplier). Native recomputes them on spawn,
    /// remount and equipment changes; every quarter second the current values are checked and scaled again when native
    /// has put them back. A horse the player leaves runs at its native speed again.</para>
    /// <para>Safe speed: settlements stream in from 2,500 m at 4 ms of work a frame -- a town is ~9 s of work, ~35 s of
    /// wall time at today's frame rate -- so at 3x (~36 m/s on a fast courser) they are in before the player arrives; at
    /// 4x (~48 m/s) dense regions can still be assembling on arrival (no harm, pieces finishing in view). Capped at
    /// <see cref="BattleSettings.MaxHorseSpeed"/>.</para>
    /// </summary>
    public class FastHorse : MissionLogic
    {
        private Agent _mount;
        private float _baseSpeed, _baseDash, _appliedSpeed, _appliedDash, _timer;

        public static float Multiplier => BattleSettings.PlayerHorseSpeed;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            if (Multiplier > 1f) GiveHorseIfNone();
        }

        /// <summary>Before the player's agent spawns: the fastest native horse, if the hero has no horse.</summary>
        public static void GiveHorseIfNone()
        {
            Hero hero = Hero.MainHero;
            if (hero == null || !hero.BattleEquipment[EquipmentIndex.Horse].IsEmpty) return;
            ItemObject horse = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == ItemObject.ItemTypeEnum.Horse && i.HorseComponent != null && !i.HorseComponent.IsPackAnimal && !i.NotMerchandise)
                .OrderByDescending(i => i.HorseComponent.Speed).ThenByDescending(i => i.HorseComponent.Maneuver).FirstOrDefault();
            if (horse == null) return;
            hero.BattleEquipment[EquipmentIndex.Horse] = new EquipmentElement(horse);
            Log.Info($"fast horse: {hero.Name} given a {horse.Name} (speed {horse.HorseComponent.Speed}, maneuver {horse.HorseComponent.Maneuver})");
        }

        public override void OnMissionTick(float dt)
        {
            if (Multiplier <= 1f || (_timer -= dt) > 0f) return;
            _timer = 0.25f;
            try
            {
                Agent mount = Mission.MainAgent != null && Mission.MainAgent.IsActive() ? Mission.MainAgent.MountAgent : null;
                if (mount != _mount)
                {
                    Restore();   // the horse the player left: native speed again
                    _mount = mount;
                    _appliedSpeed = _appliedDash = -1f;
                }
                if (_mount == null || !_mount.IsActive()) return;
                float speed = _mount.GetAgentDrivenPropertyValue(DrivenProperty.MountSpeed);
                float dash = _mount.GetAgentDrivenPropertyValue(DrivenProperty.MountDashAccelerationMultiplier);
                // Native recomputed them (spawn, remount, equipment): those are the new native values.
                if (Math.Abs(speed - _appliedSpeed) > 1e-3f) _baseSpeed = speed;
                if (Math.Abs(dash - _appliedDash) > 1e-3f) _baseDash = dash;
                float wantSpeed = _baseSpeed * Multiplier, wantDash = _baseDash * Multiplier;
                if (Math.Abs(speed - wantSpeed) < 1e-3f && Math.Abs(dash - wantDash) < 1e-3f) return;
                _mount.SetAgentDrivenPropertyValueFromConsole(DrivenProperty.MountSpeed, wantSpeed);
                _mount.SetAgentDrivenPropertyValueFromConsole(DrivenProperty.MountDashAccelerationMultiplier, wantDash);
                _mount.UpdateCustomDrivenProperties();
                _appliedSpeed = wantSpeed;
                _appliedDash = wantDash;
                Log.Info($"fast horse: the player's mount at {Multiplier:F1}x -- speed {_baseSpeed:F2} -> {wantSpeed:F2}, dash {_baseDash:F2} -> {wantDash:F2}");
            }
            catch (Exception e)
            {
                Log.Info($"fast horse: scaling the mount failed: {e.GetType().Name}: {e.Message}");
                _timer = 5f;
            }
        }

        private void Restore()
        {
            if (_mount == null || !_mount.IsActive() || _appliedSpeed < 0f) return;
            try
            {
                _mount.SetAgentDrivenPropertyValueFromConsole(DrivenProperty.MountSpeed, _baseSpeed);
                _mount.SetAgentDrivenPropertyValueFromConsole(DrivenProperty.MountDashAccelerationMultiplier, _baseDash);
                _mount.UpdateCustomDrivenProperties();
            }
            catch (Exception) { }
        }
    }
}
