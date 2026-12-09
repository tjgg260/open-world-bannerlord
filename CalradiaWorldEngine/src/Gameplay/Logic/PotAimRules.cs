using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>Where a contest's pot is aimed at and scored from (no game types: tested offline). The pot's own origin is most likely its FOOT, where it stands on its post
    /// (Native/Prefabs/props_other.xml: "archery_target_pot" at +0.954 m over the stand, mesh pot_b, body bo_pot_b; the log of the next run reads the body's box); the contest's test aimed at that origin and ten arrows
    /// flew the aimed line exactly through it and on 7 m past, none touching the pot (runs 20261125_020713 and 20261125_021319: the last position of each arrow is on the line
    /// from the archer's eye through the origin, and its height matches a drag-free arc at 71 m/s to within 4 cm). A player aims at the pot's middle.</summary>
    public static class PotAimRules
    {
        /// <summary>Over the foot to the middle when the engine's physics box gives nothing usable: a clay pot a little under half a metre high.</summary>
        public const float FootToMiddle = 0.2f;

        /// <summary>The physics box's centre is believable as the pot's middle: above its foot (not below, not a post's height up) and almost over it.</summary>
        public static bool Plausible(float dx, float dy, float dz) =>
            dz >= 0.05f && dz <= 0.8f && dx * dx + dy * dy <= 0.25f && !float.IsNaN(dx + dy + dz);

        /// <summary>How far over the foot to aim: the box centre's own rise when it is believable, else <see cref="FootToMiddle"/>.</summary>
        public static float Rise(float dx, float dy, float dz) => Plausible(dx, dy, dz) ? dz : FootToMiddle;

        /// <summary>A pot's box when the engine's physics box is not believable: half a metre across, its middle at <paramref name="mz"/>.</summary>
        public const float FallbackHalf = 0.25f;

        /// <summary>alive_contests_path_hits: does an arrow's step (from a to b, one tick of its flight) pass through a box (lo..hi)? The slab test; t is where along
        /// the step it enters (0..1). vc7 run 20261125_095515: with the pots aimed at their middle a ray from the eye through that middle met nothing, and ten arrows
        /// flew through the pots untouched, so the engine's own collision never reaches runtime-made pots; the arrow's own path decides instead.</summary>
        public static bool SegmentHitsBox(float ax, float ay, float az, float bx, float by, float bz,
                                          float lx, float ly, float lz, float hx, float hy, float hz, out float t)
        {
            t = 0f;
            float t0 = 0f, t1 = 1f;
            if (!Slab(ax, bx - ax, lx, hx, ref t0, ref t1)) return false;
            if (!Slab(ay, by - ay, ly, hy, ref t0, ref t1)) return false;
            if (!Slab(az, bz - az, lz, hz, ref t0, ref t1)) return false;
            t = t0;
            return true;
        }

        private static bool Slab(float a, float d, float lo, float hi, ref float t0, ref float t1)
        {
            if (float.IsNaN(a + d + lo + hi)) return false;
            if (Math.Abs(d) < 1e-9f) return a >= lo && a <= hi;
            float u = (lo - a) / d, v = (hi - a) / d;
            if (u > v) { float w = u; u = v; v = w; }
            t0 = Math.Max(t0, u);
            t1 = Math.Min(t1, v);
            return t0 <= t1;
        }

        /// <summary>A physics box believable as one pot (not empty, not a post's height or a field's width), else false and the caller uses <see cref="FallbackHalf"/>.</summary>
        public static bool BoxPlausible(float lx, float ly, float lz, float hx, float hy, float hz)
        {
            float sx = hx - lx, sy = hy - ly, sz = hz - lz;
            return !float.IsNaN(sx + sy + sz) && sx > 0.05f && sy > 0.05f && sz > 0.05f && sx < 1.5f && sy < 1.5f && sz < 1.5f;
        }
    }
}
