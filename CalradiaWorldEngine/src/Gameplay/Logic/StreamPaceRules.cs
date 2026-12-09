using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// stream_far_gap_frames (0, D160, S2 12-02): when a settlement still beyond stream_far_pacing_m may read its next piece. vc15's R1 (20261202_093640):
    /// the frames that read a piece p95 44.4 ms against 30.8 for the rest (the loader 9.1 ms of each, a town piece 5-8 ms), so a piece on a 26 ms frame
    /// lands over 33. Off (0), a far unit reads a piece every other frame (stream_far_budget_ms). On (N), its pieces are at least N frames apart and
    /// each waits for a frame with room for it: the last frame plus the usual piece frame's loader step within stream_far_target_ms. At 3N frames it
    /// reads anyway, so a far town still fills in (161 pieces in 1-2.7 minutes at N = 10, 30 fps); within stream_far_pacing_m nothing changes.
    /// No game types (StreamPaceRulesTests).
    /// </summary>
    public static class StreamPaceRules
    {
        /// <summary>stream_far_gap_frames kept to 0-120 (0: off).</summary>
        public static int Gap(int setting) => setting <= 0 ? 0 : Math.Min(120, setting);

        /// <summary>stream_far_target_ms kept to 20-100 ms (32 when unreadable).</summary>
        public static double Target(double ms) => double.IsNaN(ms) || double.IsInfinity(ms) ? 32.0 : Math.Max(20.0, Math.Min(100.0, ms));

        /// <summary>True when a far unit may read a piece on this frame, <paramref name="framesSince"/> frames after its last far read.</summary>
        public static bool FarMayRead(int framesSince, int gap, double lastFrameMs, double pieceStepMs, double targetMs)
        {
            if (gap <= 0) return true;
            if (framesSince < gap) return false;
            if (Forced(framesSince, gap)) return true;
            return lastFrameMs + pieceStepMs <= targetMs;
        }

        /// <summary>True when the wait has run out (3 gaps): the piece is read whatever the frame.</summary>
        public static bool Forced(int framesSince, int gap) => gap > 0 && framesSince >= 3 * gap;
    }
}
