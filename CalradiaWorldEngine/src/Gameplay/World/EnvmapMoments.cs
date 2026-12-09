namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// When the environment probe may re-render. A refresh is the engine's own: six scene faces, a prefilter and the SH
    /// ambient, about 200-270 ms over two frames whatever the far plane (dn:s2, run 163542; DAYNIGHT_SEASONS.md 1.2). So it
    /// runs only at a hidden moment (a door's exit cut, camp broken behind its menu; AtmosphereDirector.HiddenMoment under
    /// envmap_refresh=1), at most once per two game hours. Never in open play: envmap_settlement and envmap_dawn_dusk asked
    /// for refreshes there and were retired on 2026-12-01 (vc14 15b) after their pair, run 20261201_203652, showed that a
    /// screen closed over the world is no hidden moment either (a close already stalls ~340 ms, D120; the refresh made it
    /// ~550 ms). Pure, so the offline tests hold the rule.
    /// </summary>
    public sealed class EnvmapMoments
    {
        /// <summary>The least time between two refreshes, game hours.</summary>
        public const double RatedGapHours = 2.0;

        private double _lastHours = -1e9;

        /// <summary>A hidden moment at <paramref name="nowHours"/> (campaign hours): true when the refresh may run now (and the
        /// two-hour limit starts again from here), false inside the limit.</summary>
        public bool Hidden(double nowHours)
        {
            if (nowHours - _lastHours < RatedGapHours) return false;
            _lastHours = nowHours;
            return true;
        }
    }
}
