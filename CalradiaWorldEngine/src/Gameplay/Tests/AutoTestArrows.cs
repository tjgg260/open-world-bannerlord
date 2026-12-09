using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // Mission.AddCustomMissile passes a damage bonus of 0: its arrows carry only the arrow's own few points, never the bow's,
        // so a hit by one barely scratches an animal (things_hunt 2026-11-04: 79 arrows, nothing died). A real shot
        // (Mission.OnAgentShootMissile) adds the bow's thrust damage and flies at the bow's missile speed. ShootArrow does the
        // same as AddCustomMissile with those two numbers taken from a native bow, so flight, collision, the strike magnitude
        // (speed squared over the bow's base speed, times the total), armour and the hit callbacks are all native's.
        private static MethodInfo _addMissileSingle;
        private static FieldInfo _missilesList, _missilesDict;

        /// <summary>One arrow loosed from <paramref name="from"/> along <paramref name="dir"/> as if drawn on <paramref name="bowId"/>
        /// (full draw: the bow's own missile speed and damage). Falls back to AddCustomMissile (no bow damage) if the private
        /// path is missing in this game version, and says so.</summary>
        private Mission.Missile ShootArrow(Agent shooter, Vec3 from, Vec3 dir, string arrowsId = "default_arrows", string bowId = "hunting_bow")
        {
            ItemObject arrows = MBObjectManager.Instance.GetObject<ItemObject>(arrowsId);
            ItemObject bowItem = MBObjectManager.Instance.GetObject<ItemObject>(bowId);
            var arrow = new MissionWeapon(arrows, null, null);
            arrow.Amount = 1;
            Mat3 orient = Mat3.CreateMat3WithForward(dir);
            float speed = 60f, bonus = 0f;
            if (bowItem != null)
            {
                var bow = new MissionWeapon(bowItem, null, null);
                speed = bow.GetModifiedMissileSpeedForCurrentUsage();
                bonus = bow.GetModifiedThrustDamageForCurrentUsage();
            }
            _addMissileSingle = _addMissileSingle ?? AccessTools.Method(typeof(Mission), "AddMissileSingleUsageAux");
            _missilesList = _missilesList ?? AccessTools.Field(typeof(Mission), "_missilesList");
            _missilesDict = _missilesDict ?? AccessTools.Field(typeof(Mission), "_missilesDictionary");
            if (_addMissileSingle == null || _missilesList == null || _missilesDict == null || bowItem == null || arrow.WeaponsCount != 1)
            {
                if (!_arrowFallbackSaid) { _arrowFallbackSaid = true; Record($"  (arrows by AddCustomMissile, no bow damage: path {_addMissileSingle != null}, bow {bowItem != null}, usages {arrow.WeaponsCount})"); }
                _world.AddCustomMissile(shooter, arrow, from, dir, orient, speed, speed, false, null);
                return null;
            }
            WeaponData data = arrow.GetWeaponData(needBatchedVersionForMeshes: true);
            WeaponStatsData stats = arrow.GetWeaponStatsDataForUsage(0);
            object[] args = { -1, false, shooter, data, stats, bonus, from, dir, orient, speed, speed, false, WeakGameEntity.Invalid, true, null };
            int index = (int)_addMissileSingle.Invoke(_world, args);
            data.DeinitializeManagedPointers();
            var missile = new Mission.Missile(_world, index, (GameEntity)args[14], shooter, arrow, null);
            ((MBList<Mission.Missile>)_missilesList.GetValue(_world)).Add(missile);
            ((Dictionary<int, Mission.Missile>)_missilesDict.GetValue(_world)).Add(index, missile);
            if (!_arrowSaid) { _arrowSaid = true; Record($"  (arrows as from a {bowItem.Name}: {speed:F0} m/s, +{bonus:F0} damage)"); }
            return missile;
        }

        /// <summary>Whether an arrow loosed by <see cref="ShootArrow"/> still flies: the mission's missile table holds it until the engine takes it out (it struck
        /// something or left the world).</summary>
        private bool ArrowFlies(Mission.Missile m) =>
            m != null && _missilesDict != null && _world != null && ((Dictionary<int, Mission.Missile>)_missilesDict.GetValue(_world)).ContainsKey(m.Index);

        /// <summary>Follows an arrow frame by frame until the engine takes it out of the table (up to 3 s) and records where it was last seen against the mark it was aimed
        /// at (horizontal miss, height over or under it): a run that scores no hit then says whether the arrows fell short, flew over or struck something else
        /// (run 20261124_201538: "0 hits, 0 pots broken" with nothing in the log to say why).</summary>
        private IEnumerable<float> FollowArrow(Mission.Missile m, Vec3 mark, string label)
        {
            if (m == null) { Record($"  {label}: not followed (AddCustomMissile)"); yield break; }
            Vec3 last = m.GetPosition();
            float t = 0f;
            bool ended = false;
            for (int k = 0; k < 150; k++)
            {
                yield return 0.02f;
                t += 0.02f;
                if (!ArrowFlies(m)) { ended = true; break; }
                last = m.GetPosition();
            }
            Record($"  {label}: {(ended ? "ended" : "still flying")} after ~{t:F2} s, last seen {(last.AsVec2 - mark.AsVec2).Length:F1} m (horizontal) from the mark and {last.z - mark.z:+0.0;-0.0} m in height, at ({last.x:F1},{last.y:F1},{last.z:F1})");
        }

        private bool _arrowSaid, _arrowFallbackSaid;
        private readonly Dictionary<string, int> _aimSaid = new Dictionary<string, int>();   // (the first few aims at each kind of animal: vc7 run 20261125_094441 logged three at deer and none at wolves)

        /// <summary>One arrow at a living animal as an archer looses it: the bow's own missile speed, the animal led by the flight to it and the aim
        /// held over for the drop (<see cref="Logic.ArrowAim"/>). vc6 run 20261125_014037: aimed straight at the chest with no drop, 30 arrows at deer
        /// 25-34 m off all struck the turf in front of them, and a boar was hit only from 1-6 m. The first few shots say what was aimed at.</summary>
        private void AimedArrow(Agent me, Agent prey, float markFraction, string bowId = "hunting_bow")
        {
            ItemObject bowItem = MBObjectManager.Instance.GetObject<ItemObject>(bowId);
            float speed = 60f;
            if (bowItem != null)
            {
                float s = new MissionWeapon(bowItem, null, null).GetModifiedMissileSpeedForCurrentUsage();
                if (s > 10f) speed = s;
            }
            Vec3 eye = me.GetEyeGlobalPosition();
            float chest = prey.Monster.StandingChestHeight;
            Vec3 mark = prey.Position + new Vec3(0f, 0f, Logic.ArrowAim.MarkHeight(chest, markFraction));
            Vec3 v = prey.Velocity;
            Logic.ArrowAim.Hold(eye.x, eye.y, eye.z, mark.x, mark.y, mark.z, v.x, v.y, v.z, speed, out float ax, out float ay, out float az, out float flight, out float drop);
            Vec3 dir = (new Vec3(ax, ay, az) - eye).NormalizedCopy();
            me.LookDirection = dir;
            string kindName = prey.Name ?? "?";
            _aimSaid.TryGetValue(kindName, out int said);
            if (said < 3)
            {
                _aimSaid[kindName] = said + 1;
                Record($"  (aim at {prey.Name}:{(prey.Position - me.Position).Length:F0} m, flight {flight:F2} s at {speed:F0} m/s, held over {drop:F2} m; mark {mark.z - prey.Position.z:F2} m up of a chest height {chest:F2} m; it moves {v.AsVec2.Length:F1} m/s)");
            }
            ShootArrow(me, ArrowFrom(me, dir), dir, "default_arrows", bowId);
        }

        /// <summary>Where an arrow leaves the shooter: eye height, a little ahead (clear of his own capsule and, mounted, of
        /// the horse's head).</summary>
        private static Vec3 ArrowFrom(Agent me, Vec3 dir) => me.GetEyeGlobalPosition() + dir * (me.HasMount ? 1.6f : 0.8f);
    }
}
