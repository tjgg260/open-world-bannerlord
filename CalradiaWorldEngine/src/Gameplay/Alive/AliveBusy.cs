using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// D161 / R-157: who is busy at something the player can see (a talk, eating, kneeling, carrying, working), for the idle count
    /// (Tests/BoredomCount, faster-builds-2's). The relay's rule (12-02): someone is busy only while a registered activity clip is
    /// actually playing on them. A registration alone counts for nothing, and a pose (EveningRules.PoseName: a stand, an idle, a walk,
    /// a sit-down) can't be registered at all. Flat arrays by agent index: no allocation after the first growth, no LINQ.
    /// </summary>
    public static class AliveBusy
    {
        private static int[] _act = new int[0];
        private static float[] _until = new float[0];
        private static Mission _mission;

        /// <summary>Registrations refused because the clip is only a pose (tests read it).</summary>
        public static int PosesRefused { get; private set; }

        /// <summary>The agent plays <paramref name="act"/> (named <paramref name="name"/>: 1.5.6's ActionIndexCache has no name) as an
        /// activity for up to <paramref name="seconds"/> (register again on each new clip). False when refused (a pose, an invalid action).</summary>
        public static bool Register(Agent a, in ActionIndexCache act, string name, float seconds)
        {
            Mission m = Mission.Current;
            if (a == null || m == null || act.Index < 0) return false;
            if (EveningRules.PoseName(name)) { PosesRefused++; return false; }
            if (m != _mission) { _mission = m; System.Array.Clear(_act, 0, _act.Length); System.Array.Clear(_until, 0, _until.Length); }
            int i = a.Index;
            if (i < 0) return false;
            if (i >= _act.Length)
            {
                int n = System.Math.Max(256, System.Math.Max(i + 1, _act.Length * 2));
                System.Array.Resize(ref _act, n);
                System.Array.Resize(ref _until, n);
            }
            _act[i] = act.Index + 1;   // (0: none)
            _until[i] = m.CurrentTime + seconds;
            return true;
        }

        /// <summary>The agent is no longer busy with ours (a talk ended).</summary>
        public static void Clear(Agent a)
        {
            if (a == null) return;
            int i = a.Index;
            if (i >= 0 && i < _act.Length) { _act[i] = 0; _until[i] = 0f; }
        }

        /// <summary>Busy: a registration that has not run out, and its clip is the one playing on channel 0 or 1 now.</summary>
        public static bool Is(Agent a)
        {
            Mission m = Mission.Current;
            if (a == null || m == null || m != _mission) return false;
            int i = a.Index;
            if (i < 0 || i >= _act.Length || _act[i] == 0 || m.CurrentTime > _until[i]) return false;
            int want = _act[i] - 1;
            try { return a.GetCurrentAction(0).Index == want || a.GetCurrentAction(1).Index == want; }
            catch (System.Exception) { return false; }
        }
    }
}
