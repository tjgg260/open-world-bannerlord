using System;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// R-153 horse_call (tools/design/HORSE_CALL.md): the rules of a horse called by its rider's whistle. Pure: no game types, no
    /// allocation; xUnit HorseCallRulesTests.
    /// </summary>
    public static class HorseCallRules
    {
        /// <summary>Paces (m/s): a canter far off, a trot nearer, a walk at the last.</summary>
        public const float Canter = 7f, Trot = 3.5f, Walk = 1.6f;
        /// <summary>Beyond these distances (m) the horse canters, trots.</summary>
        public const float CanterBeyond = 60f, TrotBeyond = 15f;
        /// <summary>It stands when this close to its spot (m); its spot is this far to the rider's right.</summary>
        public const float ArriveWithin = 2.5f, Beside = 2.5f;
        /// <summary>A path longer than this many times the straight line (plus the slack) is no way back.</summary>
        public const float DetourFactor = 2.5f, DetourSlack = 40f;
        /// <summary>Stuck: less than this much closer (m) in this many seconds.</summary>
        public const float StuckGain = 1f, StuckSeconds = 6f;
        /// <summary>The whistle is ignored this soon after the last; the whole call gives up after this long.</summary>
        public const float Cooldown = 3f, GiveUpSeconds = 60f;
        /// <summary>Re-aim at the rider when they have moved this far (m), at most this often (s).</summary>
        public const float ReaimMoved = 3f, ReaimEvery = 0.5f;

        public enum Way { None, OwnFeet, OutOfSight }

        /// <summary>The pace for the distance left to its spot.</summary>
        public static float Pace(float distance)
        {
            if (float.IsNaN(distance)) return Walk;
            return distance > CanterBeyond ? Canter : distance > TrotBeyond ? Trot : Walk;
        }

        /// <summary>How it comes: on its own feet when it heard and has a fair path; else from out of sight. No horse at all and none to
        /// bring: <see cref="Way.None"/>.</summary>
        public static Way Choose(bool horseExists, bool canBring, float straight, float range, bool hasPath, float pathLength)
        {
            if (!horseExists) return canBring ? Way.OutOfSight : Way.None;
            bool heard = !float.IsNaN(straight) && straight <= range;
            bool fair = hasPath && !float.IsNaN(pathLength) && pathLength <= straight * DetourFactor + DetourSlack;
            if (heard && fair) return Way.OwnFeet;
            return canBring ? Way.OutOfSight : Way.None;
        }

        /// <summary>It has made no headway: less than <see cref="StuckGain"/> closer over the last <see cref="StuckSeconds"/>.</summary>
        public static bool Stuck(float distanceThen, float distanceNow, float secondsSince) =>
            secondsSince >= StuckSeconds && distanceThen - distanceNow < StuckGain;

        public static bool Arrived(float distance) => distance <= ArriveWithin;

        public static bool CoolingDown(float now, float lastWhistle) => now - lastWhistle < Cooldown;

        /// <summary>The <paramref name="i"/>-th spot to try for coming from out of sight, as an offset from the rider (x, y) given the way
        /// they face (fx, fy; unit): behind first, then behind on each side, then the sides, at 40, 60, 80 and 120 m. False past the last.</summary>
        public static bool HiddenSpot(int i, float fx, float fy, out float x, out float y)
        {
            x = y = 0;
            if (i < 0 || i >= HiddenSpots) return false;
            float len = (float)Math.Sqrt(fx * fx + fy * fy);
            if (len < 1e-4f) { fx = 0; fy = 1; } else { fx /= len; fy /= len; }
            int ring = i / Bearings.Length, b = i % Bearings.Length;
            float d = Rings[ring];
            double a = Bearings[b] * Math.PI / 180.0;   // (0 = straight behind; + to the rider's right)
            float bx = -fx, by = -fy;                    // behind
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            // rotate "behind" by a, + towards the rider's right (x right, y forward, seen from above)
            float rx = bx * c - by * s, ry = bx * s + by * c;
            x = rx * d;
            y = ry * d;
            return true;
        }

        private static readonly float[] Rings = { 40f, 60f, 80f, 120f };
        private static readonly float[] Bearings = { 0f, 35f, -35f, 70f, -70f, 105f, -105f };
        public static int HiddenSpots => Rings.Length * Bearings.Length;

        /// <summary>The rider's right of their facing (fx, fy): (fy, -fx).</summary>
        public static void RightOf(float fx, float fy, out float rx, out float ry) { rx = fy; ry = -fx; }
    }
}
