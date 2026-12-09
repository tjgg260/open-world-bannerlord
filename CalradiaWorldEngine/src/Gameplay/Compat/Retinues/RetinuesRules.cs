namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_retinues (workstream 8, tools/design/COMPAT_RETINUES_FREECOMPANY.md): the pure rule for what Retinues should believe about our mission.
    /// Retinues asks "is this a combat mission?" once per Mission and remembers the answer; our open-world mission is one Mission for the whole
    /// session, and it carries arena behaviours (a name containing "arena" makes Retinues answer no, fight or not), so the answer is pinned to the
    /// truth: yes while one of our fights runs, no otherwise. Game-free, for the xUnit tests.
    /// </summary>
    public static class RetinuesRules
    {
        public enum Pin { Keep, Combat, Peace }

        /// <summary>What to pin now: <paramref name="inFight"/> is whether a fight of the player's is running; <paramref name="pinnedCombat"/> what
        /// Retinues was last told (null: never told). Told only on a change, so a steady state costs one compare.</summary>
        public static Pin Next(bool inFight, bool? pinnedCombat)
        {
            if (pinnedCombat.HasValue && pinnedCombat.Value == inFight) return Pin.Keep;
            if (!pinnedCombat.HasValue && !inFight) return Pin.Peace;   // told once at the start: not combat, with a mission cached under our own name
            return inFight ? Pin.Combat : Pin.Peace;
        }
    }
}
