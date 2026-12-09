using System;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_customspawns' rules (CustomSpawnsCompat), game-free (xUnit CustomSpawnsRulesTests). Custom Spawns rolls every spawn entry
    /// in one hourly tick each night (~49 parties at its multiplier 6 on an empty map: a 25-100 ms frame); here the night is a queue
    /// stepped one party a frame. Its spawn sites favour the player's area 4:1; here a site near the player is refused while enough of
    /// its parties are near already.
    /// </summary>
    public static class CustomSpawnsRules
    {
        /// <summary>Metres from the player inside which Custom Spawns parties are counted and capped.</summary>
        public const float NearMetres = 3000f;

        /// <summary>A night's steps: each of an entry's rolls is one step; a party it spawns with ("along with") is one step more,
        /// queued after its roll. At most one party is created a step, one step a frame.</summary>
        public sealed class Night
        {
            private readonly int[] _rolls;
            private int _entry, _roll, _escorts;
            public int Steps { get; private set; }

            public Night(int[] rollsPerEntry) { _rolls = rollsPerEntry ?? new int[0]; }

            public bool Done => _escorts == 0 && _entry >= _rolls.Length;

            /// <summary>The next step: an escort of the last roll (entry -1, roll -1) or (entry, roll); false when the night is done.</summary>
            public bool Next(out int entry, out int roll)
            {
                entry = roll = -1;
                if (_escorts > 0) { _escorts--; Steps++; return true; }
                while (_entry < _rolls.Length && _roll >= Math.Max(0, _rolls[_entry])) { _entry++; _roll = 0; }
                if (_entry >= _rolls.Length) return false;
                entry = _entry; roll = _roll++;
                Steps++;
                return true;
            }

            /// <summary>The roll just stepped spawned its party: its escorts come one a step after it.</summary>
            public void Spawned(int escorts) => _escorts += Math.Max(0, escorts);

            /// <summary>The entry stops rolling (its cap reached, no spawn site, a day's minimum not yet reached): the original's break.</summary>
            public void EndEntry() { if (_entry < _rolls.Length) { _entry++; _roll = 0; } }
        }

        /// <summary>Whether a spawn site this far from the player may be used: past <see cref="NearMetres"/> always; inside, only while
        /// fewer than <paramref name="maxNear"/> Custom Spawns parties are within <see cref="NearMetres"/>.</summary>
        public static bool SiteAllowed(float siteMetres, int nearParties, int maxNear) => siteMetres >= NearMetres || nearParties < maxNear;

        /// <summary>The original's per-roll chance test (SpawnBehaviour.RegularSpawn): all-spawn mode, or a roll under chance x multiplier.</summary>
        public static bool RollSpawns(bool allSpawnMode, float roll01, float chance, float flatMultiplier) => allSpawnMode || roll01 < chance * flatMultiplier;

        /// <summary>The original's cap test (it lets one more spawn than MaximumOnMap: "&gt;", kept as theirs).</summary>
        public static bool OverCap(int onMap, int maximumOnMap) => onMap > maximumOnMap;

        /// <summary>The original's day test: an entry spawns only once more whole days have passed than its minimum.</summary>
        public static bool TooEarly(int minimumDays, double elapsedDays) => minimumDays >= (int)Math.Ceiling(elapsedDays);

        /// <summary>party_inside_built_land: a party's scene spot is inside the built scene, a margin in from its edges (a window build
        /// is a piece of the map; a party beyond it would be shown over nothing).</summary>
        public static bool InsideBuilt(float x, float y, float minX, float minY, float maxX, float maxY, float margin) =>
            maxX - minX > 2f * margin && maxY - minY > 2f * margin && x >= minX + margin && x <= maxX - margin && y >= minY + margin && y <= maxY - margin;
    }
}
