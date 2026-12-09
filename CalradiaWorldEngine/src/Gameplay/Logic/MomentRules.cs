using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-147 roadside moments (tools/design/ROADSIDE_MOMENTS.md; battle_settings roadside_moments, 0 while built): the spacing rule of the
    /// roadside director. It keeps one moment staged on the road ahead so that the rider meets one every 60-120 s of riding by day (75-150
    /// at dawn and dusk, 180-360 at night), never the same scene twice in an hour and never a kind within 8 minutes of itself, the least
    /// recently met kind first. It only chooses among scenes the caller says have a cause where the rider is; it never invents one, and
    /// when none is allowed it says so (-1) and the gap stays (the user, 2026-11-22: counts along a road are measurements). Plain numbers,
    /// no game types, no allocation after construction: the xUnit project compiles it.
    /// </summary>
    public sealed class MomentRules
    {
        /// <summary>The day phases by the number RoutineClock.DayPhase has (as RoadLifeRules).</summary>
        public const int Night = 0, Dawn = 1, Morning = 2, Afternoon = 3, Evening = 4, Phases = 5;

        /// <summary>Weather bits for a scene's weather mask.</summary>
        public const int Dry = 1, Rain = 2, Snow = 4, AnyWeather = Dry | Rain | Snow;

        /// <summary>Phase-mask helpers.</summary>
        public const int AllPhases = (1 << Phases) - 1, DayPhases = (1 << Morning) | (1 << Afternoon), Daylight = (1 << Dawn) | DayPhases | (1 << Evening);

        /// <summary>The riding clock runs at real time at this speed (a canter, m/s) or faster, in proportion below it, not at all standing.</summary>
        public const float RefSpeed = 8f;

        /// <summary>A staged moment's distance ahead along the road is clamped to this (m): nearer is built in view, farther is a guess past junctions.</summary>
        public const float StageMin = 450f, StageMax = 1600f;

        /// <summary>No scene id twice within this much play (s); no kind within <see cref="KindRepeat"/> of itself.</summary>
        public const float SceneRepeat = 3600f, KindRepeat = 480f;

        /// <summary>A kind's weight grows x(1 + since / <see cref="LeastRecentScale"/>) with the play seconds since it was last met, at most x<see cref="LeastRecentCap"/>.</summary>
        public const float LeastRecentScale = 600f, LeastRecentCap = 3f;

        /// <summary>The mean speed along the road is an average over about this many seconds.</summary>
        public const float SpeedTau = 20f;

        private readonly float[] _sceneAt, _kindAt;
        private float _clock, _lastAt, _gap, _mean;

        public MomentRules(int scenes, int kinds)
        {
            if (scenes <= 0 || kinds <= 0) throw new ArgumentException("a catalogue needs scenes and kinds");
            _sceneAt = new float[scenes];
            _kindAt = new float[kinds];
            Reset();
        }

        public int Scenes => _sceneAt.Length;
        public int Kinds => _kindAt.Length;

        /// <summary>Riding seconds so far.</summary>
        public float Clock => _clock;

        /// <summary>Mean speed along the road (m/s).</summary>
        public float MeanSpeed => _mean;

        /// <summary>The riding seconds wanted between the last moment and the next.</summary>
        public float GapTarget => _gap;

        /// <summary>The riding clock when the last moment was met or passed.</summary>
        public float LastAt => _lastAt;

        /// <summary>Riding seconds left before the next moment is due (0 when overdue).</summary>
        public float GapLeft => Math.Max(0f, _lastAt + _gap - _clock);

        public static bool IsNight(int phase) => phase == Night;

        /// <summary>The gap band for a phase, in riding seconds: day 60-120, dawn and evening 75-150, night 180-360.</summary>
        public static void GapBand(int phase, out float lo, out float hi)
        {
            switch (phase)
            {
                case Morning: case Afternoon: lo = 60f; hi = 120f; return;
                case Dawn: case Evening: lo = 75f; hi = 150f; return;
                default: lo = 180f; hi = 360f; return;
            }
        }

        /// <summary>Does a scene with these masks fit the phase and weather?</summary>
        public static bool Fits(int phaseMask, int phase, int weatherMask, int weather) =>
            phase >= 0 && phase < Phases && (phaseMask & (1 << phase)) != 0 && (weatherMask & weather) != 0;

        /// <summary>Time passes: <paramref name="dt"/> real seconds at <paramref name="speed"/> m/s along the road.</summary>
        public void Advance(float dt, float speed)
        {
            if (dt <= 0f) return;
            if (speed < 0f || float.IsNaN(speed)) speed = 0f;
            _clock += dt * Math.Min(1f, speed / RefSpeed);
            float a = dt >= SpeedTau ? 1f : dt / SpeedTau;
            _mean += (speed - _mean) * a;
        }

        /// <summary>The last moment was met or passed: the next gap is drawn now (<paramref name="u01"/> a roll in [0, 1)) for this phase.</summary>
        public void StartGap(float u01, int phase)
        {
            GapBand(phase, out float lo, out float hi);
            _gap = lo + Clamp01(u01) * (hi - lo);
            _lastAt = _clock;
        }

        /// <summary>How far ahead along the road to stage the next moment (m): the gap left at the rider's pace, or at a canter if he is slower
        /// (the riding clock slows with him), clamped to <see cref="StageMin"/>-<see cref="StageMax"/>.</summary>
        public float StageDistance()
        {
            float d = GapLeft * Math.Max(_mean, RefSpeed);
            return d < StageMin ? StageMin : d > StageMax ? StageMax : d;
        }

        /// <summary>May this scene (of this kind) be staged at play time <paramref name="now"/>? Not within an hour of itself, nor within 8 minutes of its kind.</summary>
        public bool Allowed(int scene, int kind, float now) =>
            now - _sceneAt[scene] >= SceneRepeat && now - _kindAt[kind] >= KindRepeat;

        /// <summary>A scene's weight now: its base weight, grown with the time since its kind was last met (a kind never met counts as the cap).</summary>
        public float WeightOf(float baseWeight, int kind, float now)
        {
            if (baseWeight <= 0f) return 0f;
            float since = now - _kindAt[kind];
            float f = 1f + since / LeastRecentScale;
            return baseWeight * (f > LeastRecentCap || float.IsInfinity(since) ? LeastRecentCap : f);
        }

        /// <summary>
        /// Of <paramref name="count"/> candidates (scene index, its kind, its base weight from its causes where the rider is; 0 = no cause), the
        /// one to stage: allowed ones only, weighted by <see cref="WeightOf"/>, picked by the roll <paramref name="u01"/>. -1 when none may be.
        /// </summary>
        public int Choose(IReadOnlyList<int> scenes, IReadOnlyList<int> kinds, IReadOnlyList<float> baseWeights, int count, float now, float u01)
        {
            float total = 0f;
            for (int i = 0; i < count; i++)
                if (Allowed(scenes[i], kinds[i], now)) total += WeightOf(baseWeights[i], kinds[i], now);
            if (total <= 0f) return -1;
            float roll = Clamp01(u01) * total;
            int last = -1;
            for (int i = 0; i < count; i++)
            {
                if (!Allowed(scenes[i], kinds[i], now)) continue;
                float w = WeightOf(baseWeights[i], kinds[i], now);
                if (w <= 0f) continue;
                last = i;
                roll -= w;
                if (roll < 0f) return i;
            }
            return last;
        }

        /// <summary>The rider met (or rode past) this scene at play time <paramref name="now"/>.</summary>
        public void Met(int scene, int kind, float now)
        {
            _sceneAt[scene] = now;
            _kindAt[kind] = now;
        }

        public void Reset()
        {
            for (int i = 0; i < _sceneAt.Length; i++) _sceneAt[i] = float.NegativeInfinity;
            for (int i = 0; i < _kindAt.Length; i++) _kindAt[i] = float.NegativeInfinity;
            _clock = 0f;
            _lastAt = 0f;
            _gap = 0f;
            _mean = 0f;
        }

        private static float Clamp01(float u) => u < 0f || float.IsNaN(u) ? 0f : u >= 1f ? 0.99999f : u;
    }
}
