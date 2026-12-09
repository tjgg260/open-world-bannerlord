using System;
using System.Diagnostics;
using System.Globalization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// TEST ONLY (battle_settings diag_frame_pad_ms, default 0; G3's big-battle lane, 2026-11-09): the main thread spins this
    /// many milliseconds every mission tick. The control for physx_park_movers' outcome check: parking on, frames padded back
    /// to the off arm's frame time (41.5 against 33.1 ms: diag_frame_pad_ms=8.4), so the PhysX rate (which tracks fps) and the
    /// per-frame AI ticks match the off arm while the parking stays on. If the fights' wounded counts come back at the off
    /// arm's level, frame rate was the difference; if they stay at the on arm's, it was not. Never in a shipping profile.
    /// </summary>
    public class FramePad : MissionLogic
    {
        private double _padMs;
        private long _frames;
        private double _spunMs;

        public override void AfterStart()
        {
            string raw = BattleSettings.Raw("diag_frame_pad_ms");
            if (string.IsNullOrEmpty(raw) || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) || ms <= 0) return;
            _padMs = Math.Min(ms, 100.0);
            Log.Info($"frame pad (TEST ONLY): the main thread spins {_padMs:F1} ms every mission tick");
        }

        public override void OnMissionTick(float dt)
        {
            if (_padMs <= 0) return;
            long until = Stopwatch.GetTimestamp() + (long)(_padMs * Stopwatch.Frequency / 1000.0);
            while (Stopwatch.GetTimestamp() < until) { }
            _frames++; _spunMs += _padMs;
        }

        protected override void OnEndMission()
        {
            if (_padMs > 0) Log.Info($"frame pad (TEST ONLY): {_frames} ticks padded, {_spunMs / 1000.0:F1} s spun");
        }
    }
}
