using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Fades streamed roots in instead of popping them (WORLD_ARCHITECTURE_V2 part 1 step 3; battle_settings fade_seconds,
    /// fade_steps, fade_what). GameEntity.SetAlpha (native 0x32CC20) sets the alpha of every mesh of the entity and calls
    /// itself on each child, so one call a step covers a whole piece. A settlement's far stand-in fades out once its pieces
    /// are in (hidden at alpha 0) and back in when they go. Materials that ignore the entity alpha (alpha-tested foliage,
    /// decals, the water surface) still pop, at the end of the fade; fade_steps 4 is the cheap fallback (five calls a root).
    /// A mission behaviour only to tick (wall clock: mission dt is clamped); the state is static. A root removed while
    /// fading must be forgotten first (<see cref="Forget"/>).
    /// </summary>
    public class StreamFade : MissionBehavior
    {
        private sealed class Fade
        {
            public GameEntity Entity;
            public float From, To, Time, Length;
            public int Step = -1;
            public bool HideAtEnd;
        }

        private static readonly Dictionary<UIntPtr, Fade> Fades = new Dictionary<UIntPtr, Fade>();
        private static readonly List<UIntPtr> Done = new List<UIntPtr>();
        private static string _whatFor;
        private static bool _pieces, _standins, _water, _roads, _broken;
        public static int Started, Finished, Calls;

        public static bool Pieces { get { Kinds(); return _pieces; } }
        public static bool Standins { get { Kinds(); return _standins; } }
        public static bool Water { get { Kinds(); return _water; } }
        public static bool Roads { get { Kinds(); return _roads; } }

        private static void Kinds()
        {
            string what = BattleSettings.FadeSeconds > 0f && !_broken ? BattleSettings.FadeWhat : "";
            if (what == _whatFor) return;
            _whatFor = what;
            _pieces = what.Contains("pieces");
            _standins = what.Contains("standins");
            _water = what.Contains("water");
            _roads = what.Contains("roads");
        }

        /// <summary>A root that just went into the world: from invisible to whole.</summary>
        public static void In(GameEntity e) => Start(e, 0f, 1f, false);

        /// <summary>A hidden root shown again (the stand-in when a settlement's pieces go): from its current alpha to whole.</summary>
        public static void Show(GameEntity e)
        {
            if (e == null) return;
            bool fading = Fades.TryGetValue(e.Pointer, out Fade f);
            if (!fading && e.GetVisibilityExcludeParents()) return;   // shown and whole already (a load stopped half way)
            float from = fading ? Current(f) : 0f;
            e.SetVisibilityExcludeParents(true);
            Start(e, from, 1f, false);
        }

        /// <summary>A shown root faded out, then hidden.</summary>
        public static void Hide(GameEntity e)
        {
            if (e == null) return;
            bool fading = Fades.TryGetValue(e.Pointer, out Fade f);
            if (!fading && !e.GetVisibilityExcludeParents()) return;   // hidden already
            float from = fading ? Current(f) : 1f;
            Start(e, from, 0f, true);
        }

        /// <summary>Before a root is removed.</summary>
        public static void Forget(GameEntity e)
        {
            if (e != null && Fades.Count > 0) Fades.Remove(e.Pointer);
        }

        public static void Clear() => Fades.Clear();

        public static int Running => Fades.Count;

        public static bool IsFading(GameEntity e) => e != null && Fades.ContainsKey(e.Pointer);

        private static void Start(GameEntity e, float from, float to, bool hide)
        {
            if (e == null) return;
            float length = BattleSettings.FadeSeconds * Math.Abs(to - from);
            if (length <= 0f)
            {
                Set(e, to);
                if (hide) e.SetVisibilityExcludeParents(false);
                Fades.Remove(e.Pointer);
                return;
            }
            var f = new Fade { Entity = e, From = from, To = to, Length = length, HideAtEnd = hide };
            Fades[e.Pointer] = f;
            Apply(f);
            Started++;
        }

        private static float Current(Fade f) => f.From + (f.To - f.From) * Math.Min(1f, f.Time / f.Length);

        private static void Set(GameEntity e, float alpha)
        {
            e.SetAlpha(alpha);
            Calls++;
        }

        /// <summary>Sets the fade's alpha when its step changed; true once it is over.</summary>
        private static bool Apply(Fade f)
        {
            float t = Math.Min(1f, f.Time / f.Length);
            int steps = BattleSettings.FadeSteps;
            int step = steps > 0 ? (int)Math.Floor(t * steps + 1e-4f) : (int)(t * 1000f);
            if (step != f.Step)
            {
                f.Step = step;
                float q = steps > 0 ? (float)step / steps : t;
                Set(f.Entity, f.From + (f.To - f.From) * q);
            }
            return t >= 1f;
        }

        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            float wall = (float)Clock.Elapsed.TotalSeconds;
            Clock.Restart();
            if (Fades.Count == 0 || FrameBudgetAb.Frozen) return;
            long perfStart = Perf.Start();
            try { Tick(Math.Min(wall, 0.25f)); }
            catch (Exception e)
            {
                // Off for the session (WorldHealth's failure policy): every root set whole, and the callers pop from now on.
                foreach (Fade f in Fades.Values) { try { f.Entity.SetAlpha(1f); if (f.HideAtEnd) f.Entity.SetVisibilityExcludeParents(false); } catch (Exception) { } }
                Fades.Clear();
                _broken = true;
                _whatFor = null;
                WorldHealth.Fail(nameof(StreamFade), e);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        protected override void OnEndMission()
        {
            Clear();
            _broken = false;
            _whatFor = null;
        }

        private static void Tick(float dt)
        {
            foreach (KeyValuePair<UIntPtr, Fade> kv in Fades)
            {
                Fade f = kv.Value;
                f.Time += dt;
                if (!Apply(f)) continue;
                if (f.HideAtEnd)
                {
                    f.Entity.SetVisibilityExcludeParents(false);
                    Set(f.Entity, 1f);   // whole again for whoever shows it next without a fade
                }
                Done.Add(kv.Key);
            }
            foreach (UIntPtr p in Done) Fades.Remove(p);
            Finished += Done.Count;
            Done.Clear();
        }

        /// <summary>Tests: a root's fade now -- "alpha 0.43 to 1" while one runs, null when none does.</summary>
        public static string FadeOf(GameEntity e) => e != null && Fades.TryGetValue(e.Pointer, out Fade f) ? $"fading, alpha {Current(f):F2} to {f.To:F0}{(f.HideAtEnd ? " then hidden" : "")}" : null;

        public static string Report() => $"fades: {Fades.Count} running, {Started} started, {Finished} finished, {Calls} alpha calls ({BattleSettings.FadeSeconds:F2} s, steps {BattleSettings.FadeSteps}, {_whatFor})";
    }
}
