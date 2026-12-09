using System.Diagnostics;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>
    /// What a per-tick piece of the sound and talk costs on the main thread, measured in the run itself (R-94: the relay's bar is under 0.5 ms a frame).
    /// Frame() once a tick, Begin()/End() round the timed work; Report() (every 60 s of play) gives the line "ms per frame" = all timed work over all
    /// frames, plus the worst single call. No allocation. Read by tools/voice/check_valley_log.py (FAIL over 0.5 ms).
    /// </summary>
    public sealed class CostMeter
    {
        private long _start, _total, _worst, _calls, _frames;
        private float _lastReport = float.NaN;

        public void Frame() { _frames++; }
        public void Begin() { _start = Stopwatch.GetTimestamp(); }
        public void End()
        {
            long d = Stopwatch.GetTimestamp() - _start;
            _total += d; _calls++;
            if (d > _worst) _worst = d;
        }

        /// <summary>The line to log now (null: not yet due). <paramref name="now"/> is the mission's clock in seconds.</summary>
        public string Report(string name, float now, float every = 60f)
        {
            if (float.IsNaN(_lastReport)) { _lastReport = now; return null; }
            if (now - _lastReport < every || _frames == 0) return null;
            _lastReport = now;
            double ms = 1000.0 / Stopwatch.Frequency;
            return $"{name} cost: {_total * ms / _frames:F3} ms per frame over {_frames} frames ({_calls} timed calls, mean {(_calls == 0 ? 0 : _total * ms / _calls):F3} ms, worst {_worst * ms:F3} ms)";
        }
    }
}
