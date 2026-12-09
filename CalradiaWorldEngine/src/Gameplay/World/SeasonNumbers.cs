namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The two season numberings (R-97). The campaign's (CampaignTime.GetSeasonOfYear): 0 spring, 1 summer, 2 autumn, 3 winter.
    /// The engine's (scene +0x342C, SetSeason 0x1C2830): 0 summer, 1 autumn, 2 winter, 3 spring, by its table 0xB2E810 = {3, 0, 1, 2}.
    /// Game-free (no TaleWorlds types): compiled into the offline tests too (tools/tests, SeasonNumbersTests).
    /// </summary>
    public static class SeasonNumbers
    {
        private static readonly int[] ToNative = { 3, 0, 1, 2 };
        private static readonly int[] ToManaged = { 1, 2, 3, 0 };

        /// <summary>The engine's season for a campaign season; any int wraps to 0..3 first (-1 is winter, 4 spring).</summary>
        public static int NativeSeason(int managed) => ToNative[Wrap(managed)];

        /// <summary>The campaign's season for an engine season (the inverse of <see cref="NativeSeason"/>); any int wraps first.</summary>
        public static int ManagedSeason(int native) => ToManaged[Wrap(native)];

        private static int Wrap(int season) => ((season % 4) + 4) % 4;
    }
}
