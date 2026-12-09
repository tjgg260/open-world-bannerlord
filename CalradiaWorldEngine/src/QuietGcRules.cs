namespace CalradiaWorldEngine
{
    /// <summary>
    /// quiet_gc (mods-open-world 12-08; roadmap/WHOLE_MAP_STREAMING_1207.md "Half the climb is the .NET heap waiting"): when one
    /// full compacting .NET GC may run. The launcher starts the game with GCHighMemPercent 99 (so gen2 never hitches a ride), and the
    /// heap then keeps segments it would give back: about half of a ride's memory climb (run 20261208_162649). A GC is allowed only
    /// at a quiet moment the caller names (a loading screen, a game menu with no battle and the player still), at most once per
    /// <see cref="MinGapMs"/>, and only when the managed heap has grown <see cref="MinGrowthMb"/> since the last one. No engine here.
    /// </summary>
    internal sealed class QuietGcRules
    {
        public const int MinGapMs = 300000;
        public const long MinGrowthMb = 150;

        private bool _ran;
        private int _lastAt;
        private long _baseMb = -1;

        public long Runs, SkippedSmall;

        /// <summary>True = run the GC now; the caller then calls <see cref="Done"/> with the heap after it.</summary>
        public bool Due(bool quiet, int nowMs, long heapMb)
        {
            if (_baseMb < 0) _baseMb = heapMb;                       // the first look: the heap as the game found it
            if (!quiet) return false;
            if (_ran && unchecked(nowMs - _lastAt) < MinGapMs) return false;
            if (heapMb - _baseMb < MinGrowthMb) { SkippedSmall++; return false; }
            return true;
        }

        /// <summary>A GC ran at <paramref name="nowMs"/>; <paramref name="heapAfterMb"/> is the new baseline for growth.</summary>
        public void Done(int nowMs, long heapAfterMb)
        {
            _ran = true;
            _lastAt = nowMs;
            _baseMb = heapAfterMb;
            Runs++;
        }

        /// <summary>A fade's black, by ms since it began: from 150 (a door's 0.15 s fade-out) to 400.</summary>
        public static bool InFadeBlack(int msSinceFade) => msSinceFade >= 150 && msSinceFade <= 400;

        /// <summary>A rest the player chose (T): the camp, a town's or village's wait menu, or any other wait that is not a
        /// hidden visit menu. A settlement's visit menu (walked into, unseen) is not.</summary>
        public static bool IsRestMenu(string id, bool waitActive, bool hiddenVisit)
        {
            if (id == null) return false;
            if (id == "cwe_camp" || id == "town_wait_menus" || id == "village_wait_menus") return true;
            return waitActive && !hiddenVisit;
        }
    }
}
