using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace CalradiaWorldEngine
{
    /// <summary>Diagnostics: main-thread time each world system spends in its mission tick, reported as ms per frame.</summary>
    internal static class Perf
    {
        private static readonly Dictionary<string, long> Ticks = new Dictionary<string, long>();
        private static readonly Dictionary<string, long> Worst = new Dictionary<string, long>();
        /// <summary>Since the start, never reset (the 10 s report resets the others): for probes that diff two moments.</summary>
        private static readonly Dictionary<string, long> Totals = new Dictionary<string, long>();

        private static readonly Dictionary<string, (long Ticks, int Gcs)> Frame = new Dictionary<string, (long, int)>();
        private static int _gcAtStart;

        public static long Start()
        {
            _gcAtStart = System.GC.CollectionCount(0);
            return Stopwatch.GetTimestamp();
        }

        /// <summary>This frame's time and gen0 collections per system, most expensive first; clears it.</summary>
        public static string FrameReport()
        {
            string s = string.Join(", ", Frame.OrderByDescending(kv => kv.Value.Ticks).Take(5)
                .Select(kv => $"{kv.Key} {kv.Value.Ticks * 1000.0 / Stopwatch.Frequency:F0} ms{(kv.Value.Gcs > 0 ? $" ({kv.Value.Gcs} GCs)" : "")}"));
            Frame.Clear();
            return s;
        }

        public static void ClearFrame() => Frame.Clear();

        /// <summary>This frame's timed systems, summed (ms); read before FrameReport clears it (R-158's freeze probe).</summary>
        public static double FrameTotalMs()
        {
            long t = 0;
            foreach (var kv in Frame) t += kv.Value.Ticks;
            return t * 1000.0 / Stopwatch.Frequency;
        }

        public static void Add(string name, long start)
        {
            long d = Stopwatch.GetTimestamp() - start;
            Frame.TryGetValue(name, out var fr);
            Frame[name] = (fr.Ticks + d, fr.Gcs + System.GC.CollectionCount(0) - _gcAtStart);
            Ticks.TryGetValue(name, out long t);
            Ticks[name] = t + d;
            Totals.TryGetValue(name, out long all);
            Totals[name] = all + d;
            if (!Worst.TryGetValue(name, out long w) || d > w) Worst[name] = d;   // (always set: Report reads it for every name in Ticks)
        }

        /// <summary>Each system's time since the start (Stopwatch ticks), a copy.</summary>
        public static Dictionary<string, long> TotalsCopy() => new Dictionary<string, long>(Totals);

        /// <summary>Two copies of <see cref="TotalsCopy"/>: each system's ms a frame between them, biggest first.</summary>
        public static List<(string Name, double Ms)> Between(Dictionary<string, long> a, Dictionary<string, long> b, int frames) =>
            b.Select(kv => (kv.Key, (kv.Value - (a.TryGetValue(kv.Key, out long v) ? v : 0)) * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames)))
             .OrderByDescending(x => x.Item2).ToList();

        /// <summary>ms per frame over the last <paramref name="frames"/> frames, biggest first; resets the counters.</summary>
        public static string Report(int frames)
        {
            string s = string.Join(", ", Ticks.OrderByDescending(kv => kv.Value)
                .Select(kv => $"{kv.Key} {kv.Value * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):F2} (worst {Worst[kv.Key] * 1000.0 / Stopwatch.Frequency:F0})"));
            Ticks.Clear();
            Worst.Clear();
            return s;
        }
    }
}
