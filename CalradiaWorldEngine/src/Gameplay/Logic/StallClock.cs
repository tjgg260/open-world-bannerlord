namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// battle_stall_watch (Relay 11-26, vc8 run 20261126_205141: a hideout raid on hideout_forest_15 ran 300 s with nobody fallen, 42 against 26, and nothing in the
    /// log said so until the test gave up): a number that should move -- the fallen of a fight, the men waiting in a side's reserve -- and has not, while it could.
    /// <see cref="Tick"/> says when to speak: once at <see cref="After"/> seconds without a change, again every <see cref="After"/> seconds after, at most
    /// <see cref="MaxSaid"/> times a streak; a change, or a time it could not move, starts it again. Game-free, so it is tested without the game.
    /// </summary>
    public sealed class StallClock
    {
        public const float After = 30f;
        public const int MaxSaid = 10;

        private int _value = int.MinValue;
        private float _since;
        private int _said;

        /// <summary>How long the value has stood still, at <paramref name="now"/>.</summary>
        public float For(float now) => _value == int.MinValue ? 0f : now - _since;

        /// <summary>The value now, and whether it could move now (both sides have men; there is room to stand a reserve man). True when a line is due.</summary>
        public bool Tick(float now, int value, bool live)
        {
            if (!live || value != _value)
            {
                _value = live ? value : int.MinValue;
                _since = now;
                _said = 0;
                return false;
            }
            if (_said >= MaxSaid || now - _since < After * (_said + 1)) return false;
            _said++;
            return true;
        }
    }
}
