using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// Where a bowman must aim so an arrow of a given speed reaches a target that is moving (R-125, vc6 run 20261125_014037: things_hunt
    /// loosed 30 arrows at deer 25-34 m off and none hit, things_wolves 40 at wolves up to 90 m off). The old test aim looked straight at
    /// the target's chest and led it by range / 60 m/s, with no drop at all: a native arrow falls 0.5 g t^2, 1.1 m at 30 m and 9.7 m at
    /// 90 m, so every shot at range struck the ground in front of the animal (and hit only at 1-6 m, where the drop is a hand's breadth).
    /// A real archer holds over. Plain numbers, no game types: the xUnit project compiles it. The contest's own arrows
    /// (AutoTestPlay.ContestArrow) always held over for the drop and hit.
    /// </summary>
    public static class ArrowAim
    {
        /// <summary>Metres a second squared (the contest's ContestArrow uses the same 9.81).</summary>
        public const float Gravity = 9.81f;

        /// <summary>The point to aim at: the target led by the arrow's flight to it, then held over for the drop in that time. The flight depends on
        /// the led point and the led point on the flight, so it is worked out a few times over (it settles in two).</summary>
        public static void Hold(float ex, float ey, float ez, float tx, float ty, float tz, float vx, float vy, float vz, float speed,
                                out float ax, out float ay, out float az, out float flight, out float drop)
        {
            if (speed < 1f) speed = 1f;
            float lx = tx, ly = ty, lz = tz;
            flight = 0f;
            for (int i = 0; i < 4; i++)
            {
                float dx = lx - ex, dy = ly - ey, dz = lz - ez;
                flight = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz) / speed;
                lx = tx + vx * flight;
                ly = ty + vy * flight;
                lz = tz + vz * flight;
            }
            drop = 0.5f * Gravity * flight * flight;
            ax = lx;
            ay = ly;
            az = lz + drop;
        }

        /// <summary>How high above the ground the mark on an animal is: a fraction of its standing chest height, never under 0.45 m (a monster that
        /// reports a small or zero chest height, as a custom skeleton may, would put the aim into the turf).</summary>
        public static float MarkHeight(float standingChestHeight, float fraction) => Math.Max(0.45f, standingChestHeight * fraction);

        /// <summary>How far a hunter looses at an animal: past this, no arrow is spent (a native bow's flight to 90 m takes a second and a half and
        /// an animal that moves a metre in that time is missed).</summary>
        public const float Reach = 70f;
    }
}
