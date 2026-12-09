using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Whether the player can see a ship at a spot now (ShipSightRules, the shared pop-in rule: in view, not occluded, 4 px or
    /// taller at 1080p). The camera's real field of view, and one ray from the eye to the ship's mid-height. A hit on the ship
    /// itself (its last <see cref="ShipSightRules.ShipHeight"/> metres of the ray) does not count as cover. Called a few times a
    /// second at most (the naval logics tick each 1-2 s), never per frame.
    /// </summary>
    public static class ShipSight
    {
        /// <summary>Rays cast (tests and logs).</summary>
        public static int Rays;

        private static float Radians(float fov) => fov > 3.2f ? fov * (float)(Math.PI / 180.0) : fov;   // (logged 1.59: radians)

        public static bool Seen(Scene scene, Vec3 at, float heightM = ShipSightRules.ShipHeight)
        {
            if (!(ScreenManager.TopScreen is MissionScreen ms) || ms.CombatCamera == null || scene == null)
                return ShipSightRules.Seen(false, false, false, 0f);
            Camera cam = ms.CombatCamera;
            Vec3 eye = cam.Position;
            Vec3 look = cam.Direction;
            Vec3 mid = at + new Vec3(0f, 0f, heightM * 0.5f);
            Vec3 d = mid - eye;
            float dist = d.Length;
            if (dist < 1f || look.LengthSquared < 0.01f) return ShipSightRules.Seen(true, true, false, float.MaxValue);
            float vfov = Radians(cam.GetFovVertical()), hfov = Radians(cam.GetFovHorizontal());
            float cos = Vec3.DotProduct(d * (1f / dist), look.NormalizedCopy());
            bool inCone = ShipSightRules.InCone(cos, ShipSightRules.HalfCone(hfov, vfov));
            float px = ShipSightRules.PixelsTall(heightM, dist, vfov);
            if (!inCone || px < ShipSightRules.MinPixels) return false;
            Rays++;
            bool occluded = false;
            try
            {
                occluded = scene.RayCastForClosestEntityOrTerrain(eye, mid, out float hit, 0.01f, BodyFlags.None) && hit < dist - ShipSightRules.ShipHeight;
            }
            catch (Exception) { occluded = false; }   // (no ray: counted seen)
            return ShipSightRules.Seen(true, true, occluded, px);
        }
    }
}
