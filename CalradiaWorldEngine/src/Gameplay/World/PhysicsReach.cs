using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Everything that can touch a stepped-world body, as points: every agent (alive or not: a corpse's ragdoll), every missile
    /// in flight, every siege weapon, and every dynamic or kinematic actor of the stepped PhysX world (ragdolls, loose props,
    /// ship hulls) -- the same set G3's mover parking checks (Gameplay/Battle/MoverBodies.Check). The PhysX actors come from
    /// G3's reader Gameplay.Battle.PhysxStats.DynamicPositions, found by name: without it (or when it can't read the world)
    /// <see cref="Gather"/> says so, and a caller that holds bodies back holds nothing.
    /// </summary>
    internal static class PhysicsReach
    {
        private static MethodInfo _dyn;
        private static bool _dynLooked;
        private static PropertyInfo _missileEntity;

        /// <summary>Fills <paramref name="into"/>; false when the PhysX dynamics couldn't be read (treat as "something is near").</summary>
        public static bool Gather(Mission m, List<Vec3> into)
        {
            into.Clear();
            if (m == null) return false;
            foreach (Agent a in m.Agents) into.Add(a.Position);
            var missiles = m.MissilesList;
            if (missiles != null)
                foreach (var ms in missiles)
                    if (MissilePosition(ms) is Vec3 mp) into.Add(mp);
            foreach (MissionObject o in m.MissionObjects)
                if (o is SiegeWeapon w && w.GameEntity != null && w.GameEntity.IsValid) into.Add(w.GameEntity.GlobalPosition);
            if (!HasDynamicsReader) return false;
            try { return (bool)_dyn.Invoke(null, new object[] { m, into }); }
            catch (Exception) { return false; }
        }

        /// <summary>True when G3's PhysX dynamics reader is in this build.</summary>
        public static bool HasDynamicsReader
        {
            get
            {
                if (!_dynLooked)
                {
                    _dynLooked = true;
                    _dyn = typeof(PhysicsReach).Assembly.GetType("CalradiaWorldEngine.Gameplay.Battle.PhysxStats")?
                        .GetMethod("DynamicPositions", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                                   new[] { typeof(Mission), typeof(List<Vec3>) }, null);
                }
                return _dyn != null;
            }
        }

        /// <summary>The squared distance from p to the box lo..hi (0 inside).</summary>
        public static float BoxDistanceSquared(Vec3 p, Vec3 lo, Vec3 hi)
        {
            float dx = Math.Max(0f, Math.Max(lo.x - p.x, p.x - hi.x));
            float dy = Math.Max(0f, Math.Max(lo.y - p.y, p.y - hi.y));
            float dz = Math.Max(0f, Math.Max(lo.z - p.z, p.z - hi.z));
            return dx * dx + dy * dy + dz * dz;
        }

        private static Vec3? MissilePosition(object missile)
        {
            if (missile == null) return null;
            _missileEntity ??= missile.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object v = _missileEntity?.GetValue(missile);
            if (v is GameEntity g) return g.GlobalPosition;
            if (v is WeakGameEntity w && w.IsValid) return w.GlobalPosition;
            return null;
        }
    }
}
