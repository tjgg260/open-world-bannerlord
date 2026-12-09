namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// D159 (the user's playtest 12-02, "children are still being shown as adults"): the age a spawned child is given. Native
    /// (CommonTownsfolkCampaignBehavior.CreateMaleChild / CreateFemaleChild) gives a child both a body
    /// (LocationCharacter: Character.GetBodyProperties(Character.Equipment, seed)) and an age, MBRandom.RandomInt(min, max) from
    /// AgeModel.GetAgeLimitForLocation(child, out min, out max, "Child"). Mission.SpawnAgent sets that age on that body. Without
    /// both, SpawnAgent builds the body from the template's face key (villager_empire...: an adult's range), so the child
    /// came out grown. Pure: xUnit ChildAgesTests.
    /// </summary>
    public static class ChildAges
    {
        /// <summary>The engine's child body is under 14 (Agent: "IsFemale &amp;&amp; Age &gt;= 14" for the grown skin).</summary>
        public const int GrownAt = 14;
        /// <summary>The ages used when the age model gives nothing usable.</summary>
        public const int FallbackMin = 5, FallbackMax = 13;

        /// <summary>An age as native draws it (RandomInt(min, max): max excluded), roll in [0, 1); always a child's.</summary>
        public static int Pick(int min, int max, double roll)
        {
            if (min < 1 || max <= min || min >= GrownAt) { min = FallbackMin; max = FallbackMax; }
            if (max > GrownAt) max = GrownAt;
            if (roll < 0) roll = 0;
            int age = min + (int)(roll * (max - min));
            if (age >= max) age = max - 1;
            return age;
        }
    }
}
