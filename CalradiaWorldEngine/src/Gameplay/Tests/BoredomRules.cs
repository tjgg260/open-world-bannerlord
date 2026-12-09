using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// R-152 the boredom count (the user 12-01, "Just build everything"; BRIEF_R147_ALIVE.md): the rules of the "boredom" ride
    /// word, without the game, so tools/tests can hold them. The CLAUDE.md bar is something interesting every 60-90 s on the R1
    /// ride; these turn the times of the interesting things met into gaps (longest, p90, how many over 90 s and their share of
    /// the ride), find a crested rise from the rider's heights, and say whether a far point is in sight over the ground between.
    /// </summary>
    public static class BoredomRules
    {
        public const float Bar = 90f;

        /// <summary>(12-02, the relay's people-drop look: vc14's 119 "people" were a passing party's troops) A person met is a soldier
        /// when he rides with a lord's, bandit or garrison party, or his trade is soldiering (occupation Soldier, Mercenary, Bandit,
        /// Lord, Gangster); everyone else (villagers, townsfolk, notables, travellers) is a civilian. Emptiness is judged on civilians.</summary>
        public static bool IsSoldier(string occupation, bool warParty) =>
            warParty || occupation == "Soldier" || occupation == "Mercenary" || occupation == "Bandit" || occupation == "Lord" || occupation == "Gangster";

        /// <summary>The event times without the kinds left out (e.g. "soldier"): the gaps a ride has without them.</summary>
        public static List<float> TimesWithout(IReadOnlyList<float> times, IReadOnlyList<string> kinds, string without)
        {
            var o = new List<float>(times.Count);
            for (int i = 0; i < times.Count; i++) if (kinds[i] != without) o.Add(times[i]);
            return o;
        }

        public struct Gap
        {
            public float Start, Seconds;
            public int After;   // index of the event the gap follows (-1: the ride's start)
        }

        public sealed class GapStats
        {
            public readonly List<Gap> Gaps = new List<Gap>();
            public float Longest, P90, OverShare, Ride;
            public int Over;
        }

        /// <summary>The gaps between the ride's start, each event time (sorted or not, clamped to the ride) and the ride's end.
        /// P90 is the nearest-rank 90th percentile of the gaps; OverShare is the ride time inside gaps longer than
        /// <paramref name="over"/> as a share of the whole ride (0..1).</summary>
        public static GapStats Gaps(IReadOnlyList<float> times, float start, float end, float over = Bar)
        {
            var s = new GapStats { Ride = Math.Max(0f, end - start) };
            var t = new List<float>(times.Count);
            foreach (float x in times) t.Add(Math.Min(end, Math.Max(start, x)));
            var order = new List<int>(t.Count);
            for (int i = 0; i < t.Count; i++) order.Add(i);
            order.Sort((a, b) => t[a] != t[b] ? t[a].CompareTo(t[b]) : a.CompareTo(b));
            float prev = start;
            int after = -1;
            foreach (int i in order)
            {
                s.Gaps.Add(new Gap { Start = prev, Seconds = t[i] - prev, After = after });
                prev = t[i];
                after = i;
            }
            s.Gaps.Add(new Gap { Start = prev, Seconds = end - prev, After = after });
            var secs = new List<float>(s.Gaps.Count);
            float overTime = 0f;
            foreach (Gap g in s.Gaps)
            {
                secs.Add(g.Seconds);
                if (g.Seconds > s.Longest) s.Longest = g.Seconds;
                if (g.Seconds > over) { s.Over++; overTime += g.Seconds; }
            }
            secs.Sort();
            s.P90 = secs[Math.Max(0, (int)Math.Ceiling(0.9 * secs.Count) - 1)];
            s.OverShare = s.Ride > 0f ? overTime / s.Ride : 0f;
            return s;
        }

        /// <summary>R-157 the idle share: people seen and of them idle, summed over samples.</summary>
        public sealed class Tally
        {
            public int Samples, Seen, Idle;
            public void Add(int seen, int idle)
            {
                Samples++;
                Seen += Math.Max(0, seen);
                Idle += Math.Max(0, Math.Min(idle, seen));
            }
            public float Share => Seen > 0 ? (float)Idle / Seen : 0f;
        }

        /// <summary>A rise crested: fed the rider's height along the ride, true once at the top of each climb of at least
        /// <see cref="Rise"/> m that is then followed by a fall of at least <see cref="Drop"/> m (the view opens over the top).</summary>
        public sealed class Crests
        {
            public float Rise = 8f, Drop = 3f;
            private float _low = float.MaxValue, _high = float.MinValue;
            private bool _climbed;

            public bool Feed(float h)
            {
                if (h < _low && !_climbed) _low = h;
                if (h - _low >= Rise) _climbed = true;
                if (h > _high) _high = h;
                if (_climbed && _high - h >= Drop)
                {
                    _climbed = false;
                    _low = h;
                    _high = h;
                    return true;
                }
                if (!_climbed && h < _high - Drop) _high = h;   // a fall before any real climb: start the climb again from here
                return false;
            }
        }

        /// <summary>Sight over the ground: the eye at height <paramref name="eye"/>, the target at <paramref name="target"/>,
        /// and <paramref name="ground"/> the ground heights at evenly spaced points strictly between them (sample i at fraction
        /// (i + 1) / (n + 1)). In sight when no sample stands above the straight line by more than <paramref name="slack"/> m.</summary>
        public static bool InSight(float eye, float target, IReadOnlyList<float> ground, float slack = 0.5f)
        {
            int n = ground.Count;
            for (int i = 0; i < n; i++)
            {
                float f = (i + 1f) / (n + 1f);
                if (ground[i] > eye + (target - eye) * f + slack) return false;
            }
            return true;
        }
    }
}
