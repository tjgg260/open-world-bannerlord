namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// music_end_by_result (D100): which end theme a fight in the world gets. The music judged by who stood within 150 m three
    /// seconds after the last blow: a camp cleared while its survivors ran played the defeat sting (5 of 14 valley wins), and a
    /// raid left with 12 bandits standing in their camp got the victory fanfare because they were past 150 m. Now the fight's own
    /// result decides (OpenWorldBattles.EndPlayerFight: the winner the encounter is given) when that fight ended within
    /// <see cref="ResultSeconds"/>; a fight with no such result (a street fight, a brawl) is won when the player stands and no
    /// enemy near him is still standing his ground (the fleeing do not count). Game-free, so it is tested without the game.
    /// </summary>
    public static class MusicEndRules
    {
        /// <summary>A fight's result counts for the music this long after it ended (the end panel and the 3 s of quiet fit in it).</summary>
        public const float ResultSeconds = 30f;

        public static bool Victory(float lastEndAt, bool lastWon, float now, bool playerStanding, int enemiesStandingNear)
        {
            if (lastEndAt >= 0f && now >= lastEndAt && now - lastEndAt <= ResultSeconds) return lastWon;
            return playerStanding && enemiesStandingNear == 0;
        }
    }
}
