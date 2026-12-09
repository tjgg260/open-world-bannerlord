using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The ferry's own course over the map (Ferry.cs, on naval_ferry's path). The 0.1.2 release run 20261116_233935 had the
    /// crossing run 174 campaign hours with the party still at the departure port (HOTFIX row 52): native's map movement
    /// never took it across. Native moves a party in ferry state as any party at sea (FerryCampaignBehavior: a GoToSettlement
    /// order to the target's port, AI off, War Sails' ship-less sea speed). When the party has not made way after
    /// <see cref="WatchHours"/>, the ferry carries it along native's own sea path at native's own pace, and native's arrival
    /// check ends the crossing as before. Pure rules: no game types (offline tests, tools/tests).
    /// </summary>
    public static class FerryCourseRules
    {
        /// <summary>Campaign hours of crossing before the party is judged to be making no way.</summary>
        public const float WatchHours = 2f;
        /// <summary>Share of the way native would have made in that time that counts as moving.</summary>
        public const float MinProgress = 0.1f;
        /// <summary>War Sails' sea speed for a party without ships (NavalDLCPartySpeedCalculationModel.CalculateNavalBaseSpeed: 4).</summary>
        public const float FallbackSpeed = 4f;
        /// <summary>Native's sea speeds lie between these (the same model's LimitMax(10)).</summary>
        public const float MinSpeed = 0.5f, MaxSpeed = 10f;
        /// <summary>Campaign hours in one unit of the campaign's tick dt: Campaign.TickMapTime ticks the clock 4,320 s per unit,
        /// and MobileParty.ComputeNextMoveDistance moves a party Speed x dt.</summary>
        public const float HoursPerDtUnit = 4320f / 3600f;

        /// <summary>The pace to carry at: native's party speed, or War Sails' ship-less speed when that is unusable.</summary>
        public static float Speed(float native) =>
            float.IsNaN(native) || float.IsInfinity(native) || native < MinSpeed ? FallbackSpeed : Math.Min(native, MaxSpeed);

        /// <summary>Map distance native would move a party at <paramref name="speed"/> in <paramref name="hours"/>.</summary>
        public static float Distance(float hours, float speed) => hours <= 0f ? 0f : Speed(speed) * hours / HoursPerDtUnit;

        /// <summary>Whether a crossing <paramref name="hours"/> old in which the party moved <paramref name="moved"/> (map units)
        /// is making no way.</summary>
        public static bool Stuck(float hours, float moved, float speed) =>
            hours >= WatchHours && moved < MinProgress * Distance(hours, speed);

        /// <summary>Whether the ferry may carry the party: only along a sea path native found (one with points). Without one
        /// the party is left to native; a straight line could cross land on the map (coordinator-3, 11-30).</summary>
        public static bool CanCarry(bool pathFound, int pathPoints) => pathFound && pathPoints > 0;

        /// <summary>A course along points (map units); <see cref="Advance"/> moves along it.</summary>
        public sealed class Course
        {
            private readonly float[] _x, _y, _at;
            public float Length { get; }
            public float Along { get; private set; }
            public int Points => _x.Length;
            public bool Ended => Along >= Length;

            /// <summary>From the party (<paramref name="fromX"/>, <paramref name="fromY"/>) through <paramref name="via"/> (x, y
            /// pairs: native's path points) to the end. Points closer than a hair to the last are dropped.</summary>
            public Course(float fromX, float fromY, IList<float> via, float toX, float toY)
            {
                var xs = new List<float> { fromX };
                var ys = new List<float> { fromY };
                if (via != null)
                    for (int i = 0; i + 1 < via.Count; i += 2) Add(xs, ys, via[i], via[i + 1]);
                Add(xs, ys, toX, toY);
                if (xs.Count == 1) { xs.Add(fromX); ys.Add(fromY); }
                _x = xs.ToArray();
                _y = ys.ToArray();
                _at = new float[_x.Length];
                for (int i = 1; i < _x.Length; i++) _at[i] = _at[i - 1] + Len(_x[i] - _x[i - 1], _y[i] - _y[i - 1]);
                Length = _at[_at.Length - 1];
            }

            private static void Add(List<float> xs, List<float> ys, float x, float y)
            {
                int n = xs.Count - 1;
                if (Len(x - xs[n], y - ys[n]) < 1e-4f) return;
                xs.Add(x);
                ys.Add(y);
            }

            private static float Len(float dx, float dy) => (float)Math.Sqrt(dx * dx + dy * dy);

            /// <summary>Moves <paramref name="distance"/> on (never past the end); the point reached. True once at the end.</summary>
            public bool Advance(float distance, out float x, out float y)
            {
                if (distance > 0f) Along = Math.Min(Length, Along + distance);
                At(Along, out x, out y);
                return Ended;
            }

            /// <summary>The point <paramref name="along"/> the course.</summary>
            public void At(float along, out float x, out float y)
            {
                int n = _x.Length;
                if (along <= 0f) { x = _x[0]; y = _y[0]; return; }
                if (along >= Length) { x = _x[n - 1]; y = _y[n - 1]; return; }
                int i = 1;
                while (i < n - 1 && _at[i] < along) i++;
                float seg = _at[i] - _at[i - 1];
                float t = seg > 0f ? (along - _at[i - 1]) / seg : 1f;
                x = _x[i - 1] + (_x[i] - _x[i - 1]) * t;
                y = _y[i - 1] + (_y[i] - _y[i - 1]) * t;
            }
        }
    }
}
