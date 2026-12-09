using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// The tests' measure of the player's column in a camp raid: a man within <see cref="Joined"/> m of him is with him. (column_hurries_to_fight and
    /// column_rallies_to_player, the two fixes that sped the men up once the fight had begun, failed in batches 4 and 5 and were removed 11-27 for
    /// camp_waits_for_column, Logic/CampTurn, which holds the camp's turn until the men are there.) Game-free, so the rules are tested without the game.
    /// </summary>
    public static class ColumnHurry
    {
        /// <summary>A man nearer than this is with him (the tests' "joined").</summary>
        public const float Joined = 60f;

        /// <summary>The share of his men within <see cref="Joined"/> m (0 with none).</summary>
        public static float JoinedShare(IReadOnlyList<float> menMetres)
        {
            if (menMetres == null || menMetres.Count == 0) return 0f;
            int near = 0;
            for (int i = 0; i < menMetres.Count; i++) if (menMetres[i] <= Joined) near++;
            return near / (float)menMetres.Count;
        }
    }
}
