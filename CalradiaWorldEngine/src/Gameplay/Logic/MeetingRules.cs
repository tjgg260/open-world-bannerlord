using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 4; battle_settings meetings_director): when the rider may be told of something to do. Every
    /// teller (wayside finds, herbs, fishing, work sites, places, the land points, road scenes) asks here first: a gap between two, never two
    /// of a kind in a row, a quieter night. It holds tellings back; it never places, spawns or wants a thing (the user, 2026-11-22: what is there
    /// comes from the simulation's causes, and a count along a road is a measurement, not a target). Plain numbers and strings, no game types: the xUnit project compiles
    /// it, and tools/design/things_to_do/ride_meetings.py reads these same constants (ride_meetings_test.py checks that they match).
    /// </summary>
    public sealed class MeetingRules
    {
        /// <summary>Seconds between two things told of, by day and by night.</summary>
        public const float GapDay = 40f, GapNight = 90f;

        /// <summary>Seconds before a kind may speak straight after itself.</summary>
        public const float SameKind = 240f;

        /// <summary>A much rarer thing (<see cref="Over"/> or more in weight above the last one) may speak this soon after it, not waiting the gap:
        /// an inn 250 m off passes by in half a minute.</summary>
        public const float GapOver = 15f;
        public const int Over = 3;

        /// <summary>Night, in hours of the day.</summary>
        public const float NightFrom = 21f, NightTo = 5f;

        /// <summary>Kinds never held back: danger, and a talk the player himself started.</summary>
        private static readonly HashSet<string> Urgent = new HashSet<string> { "ambush", "wolves", "alarm", "talk" };

        /// <summary>The rarer and the more storied first, where two could speak at once (unknown kinds: 0). The last row is what already speaks.</summary>
        private static readonly Dictionary<string, int> Weights = new Dictionary<string, int>
        {
            ["inn"] = 8, ["deserted_hamlet"] = 7, ["gallows"] = 7, ["mill"] = 6, ["hamlet"] = 5, ["ford"] = 5, ["bridge"] = 5,
            ["shrine"] = 4, ["farmstead"] = 4, ["boundary_stone"] = 3, ["crossroads"] = 3, ["holloway"] = 3, ["wood"] = 2, ["pasture"] = 2, ["field"] = 1,
            ["alehouse"] = 6, ["windmill"] = 6, ["smithy"] = 4, ["cross"] = 4,
            ["tale"] = 7, ["place"] = 5, ["work"] = 2, ["wayside"] = 2, ["fishing"] = 2, ["herbs"] = 1,
        };

        /// <summary>Metres from the road at which a rider is told of a land point of a kind (0: not told of, as an unknown kind, or a lurk, a
        /// lonely stretch where robbing pays: it is for an ambush, not for a telling).</summary>
        private static readonly Dictionary<string, float> Tells = new Dictionary<string, float>
        {
            ["inn"] = 250f, ["mill"] = 140f, ["hamlet"] = 160f, ["farmstead"] = 120f, ["deserted_hamlet"] = 140f, ["gallows"] = 120f,
            ["shrine"] = 60f, ["boundary_stone"] = 45f, ["ford"] = 60f, ["bridge"] = 60f, ["crossroads"] = 40f, ["holloway"] = 40f, ["wood"] = 60f,
            ["pasture"] = 90f, ["field"] = 70f,
            ["alehouse"] = 160f, ["windmill"] = 160f, ["smithy"] = 90f, ["cross"] = 60f,
        };

        private float _lastAt = float.NegativeInfinity;
        private string _lastKind = "";

        /// <summary>When something was last told of (seconds on the caller's clock), and of what kind.</summary>
        public float LastAt => _lastAt;
        public string LastKind => _lastKind;

        public static bool IsNight(float hour) => hour >= NightFrom || hour < NightTo;

        /// <summary>The kind a finer kind belongs to: "wayside:cart" is a wayside find (its weight), though two finds of different kinds are different
        /// kinds to <see cref="May"/>.</summary>
        public static string Base(string kind)
        {
            int c = kind == null ? -1 : kind.IndexOf(':');
            return c > 0 ? kind.Substring(0, c) : kind;
        }

        public static int Weight(string kind) => kind != null && Weights.TryGetValue(Base(kind), out int w) ? w : 0;

        public static float Tell(string kind) => kind != null && Tells.TryGetValue(Base(kind), out float m) ? m : 0f;

        /// <summary>May this kind be told of now? Asking changes nothing; <see cref="Told"/> does. A kind held back is asked about again on the
        /// teller's next look, so it is put off while the rider is still in its reach; a small reach (herbs 14 m, a find 30 m) may be ridden
        /// past in that time, which is why a much rarer thing does not wait the gap (<see cref="GapOver"/>).</summary>
        public bool May(string kind, float now, float hour)
        {
            if (kind != null && Urgent.Contains(kind)) return true;
            float since = now - _lastAt;
            if (since < (IsNight(hour) ? GapNight : GapDay)) return since >= GapOver && Weight(kind) >= Weight(_lastKind) + Over;
            return !(string.Equals(kind, _lastKind, StringComparison.Ordinal) && since < SameKind);
        }

        /// <summary>It was told: the gap and the kind start from here. Danger and talk don't count (they'd hold back the next thing).</summary>
        public void Told(string kind, float now)
        {
            if (kind != null && Urgent.Contains(kind)) return;
            _lastAt = now;
            _lastKind = kind ?? "";
        }

        /// <summary>Of the kinds that may all speak now, the one to speak (the heaviest; the first of two alike).</summary>
        public static int Best(IReadOnlyList<string> kinds)
        {
            int best = -1;
            for (int i = 0; i < kinds.Count; i++)
                if (best < 0 || Weight(kinds[i]) > Weight(kinds[best])) best = i;
            return best;
        }

        public void Reset()
        {
            _lastAt = float.NegativeInfinity;
            _lastKind = "";
        }
    }
}
