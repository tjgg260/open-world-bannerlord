using System;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// How a felled trunk goes over (anim_fell_physics, R-144). Pure rules, no game types; xUnit FellingFallTests.
    ///
    /// The player moment: the last blow lands, the trunk leans a hand's breadth and seems to hang there, then it goes, slowly at
    /// first and ever faster, and hits the ground hard. That is a trunk hinged at its stump: a uniform rod of length L pivoting at
    /// one end, theta'' = (3g / 2L) sin(theta) from upright. Written in scaled time tau = t * sqrt(3g / 2L), the curve is one
    /// curve for every tree (theta'' = sin(theta)), integrated once (RK4) into a table; a tree's own time is tau / sqrt(3g / 2L), so
    /// a 15 m beech takes about 5 s and a 5 m sapling about 3. Before it the hinge holds: a lean from upright to LeanRadians over
    /// HoldSeconds, eased so the speed is zero where gravity takes over (no jerk). After it, FellingRules' bounce, unchanged.
    /// </summary>
    public static class FellingFall
    {
        public const float G = 9.81f;
        /// <summary>The lean the hinge gives before it lets go (about 4.6 degrees), and how long that takes.</summary>
        public const float LeanRadians = 0.08f;
        public const float HoldSeconds = 0.7f;
        /// <summary>The table runs to the steepest rest FellingRules.RestAngle allows (pi/2 + 0.6: down a slope).</summary>
        public const float MaxRest = (float)(Math.PI / 2 + 0.6);
        private const float Step = 0.005f;   // scaled-time step of the table

        private static readonly float[] Table = Build();   // theta at tau = i * Step, from LeanRadians at rest

        private static float[] Build()
        {
            var t = new System.Collections.Generic.List<float>(4096);
            double th = LeanRadians, w = 0.0, h = Step;
            t.Add((float)th);
            while (th < MaxRest + 0.05 && t.Count < 100000)
            {
                // RK4 on (theta, omega)' = (omega, sin theta)
                double k1t = w, k1w = Math.Sin(th);
                double k2t = w + 0.5 * h * k1w, k2w = Math.Sin(th + 0.5 * h * k1t);
                double k3t = w + 0.5 * h * k2w, k3w = Math.Sin(th + 0.5 * h * k2t);
                double k4t = w + h * k3w, k4w = Math.Sin(th + h * k3t);
                th += h / 6.0 * (k1t + 2 * k2t + 2 * k3t + k4t);
                w += h / 6.0 * (k1w + 2 * k2w + 2 * k3w + k4w);
                t.Add((float)th);
            }
            return t.ToArray();
        }

        /// <summary>sqrt(3g / 2L): seconds to scaled time for a trunk of this height (2 m at least).</summary>
        public static float Rate(float heightMetres) => (float)Math.Sqrt(3.0 * G / (2.0 * Math.Max(2f, heightMetres)));

        /// <summary>Scaled time at which the curve reaches theta (linear between table rows).</summary>
        private static float TauAt(float theta)
        {
            if (theta <= Table[0]) return 0f;
            int lo = 0, hi = Table.Length - 1;
            if (theta >= Table[hi]) return hi * Step;
            while (hi - lo > 1) { int m = (lo + hi) >> 1; if (Table[m] < theta) lo = m; else hi = m; }
            float u = (theta - Table[lo]) / Math.Max(1e-9f, Table[hi] - Table[lo]);
            return (lo + u) * Step;
        }

        private static float ThetaAt(float tau)
        {
            float x = tau / Step;
            if (x <= 0f) return Table[0];
            int i = (int)x;
            if (i >= Table.Length - 1) return Table[Table.Length - 1];
            float u = x - i;
            return Table[i] + (Table[i + 1] - Table[i]) * u;
        }

        /// <summary>Seconds from the last blow until the trunk meets the ground at rest radians from upright.</summary>
        public static float Seconds(float heightMetres, float rest)
        {
            rest = Math.Max(LeanRadians + 0.01f, Math.Min(MaxRest, rest));
            return HoldSeconds + TauAt(rest) / Rate(heightMetres);
        }

        /// <summary>The trunk's angle from upright t seconds after the last blow (clamped at rest; then FellingRules' bounce).</summary>
        public static float Angle(float t, float heightMetres, float rest)
        {
            if (t <= 0f) return 0f;
            rest = Math.Max(LeanRadians + 0.01f, Math.Min(MaxRest, rest));
            if (t < HoldSeconds)
            {
                float u = t / HoldSeconds;
                return LeanRadians * u * u * (3f - 2f * u);   // smoothstep: still at both ends
            }
            float fall = Seconds(heightMetres, rest);
            if (t < fall) return Math.Min(rest, ThetaAt((t - HoldSeconds) * Rate(heightMetres)));
            float tau = t - fall;
            if (tau >= FellingRules.BounceSeconds) return rest;
            return rest - FellingRules.BounceRadians * (float)Math.Exp(-4.0 * tau) * (float)Math.Abs(Math.Sin(9.0 * tau));
        }

        /// <summary>The tip's speed at impact (m/s): how hard it lands (about 21 m/s for a 15 m tree).</summary>
        public static float TipSpeedAtImpact(float heightMetres, float rest)
        {
            rest = Math.Max(LeanRadians + 0.01f, Math.Min(MaxRest, rest));
            // Energy: omega_tau^2 = 2 (cos lean - cos rest); omega = omega_tau * Rate.
            double wt = Math.Sqrt(Math.Max(0.0, 2.0 * (Math.Cos(LeanRadians) - Math.Cos(rest))));
            return (float)(wt * Rate(heightMetres) * Math.Max(2f, heightMetres));
        }
    }
}
