using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// What each animal is like (WISHLIST_WORLD 4, the Kingdom Come way): how many keep together, how far they see a
    /// standing man (a crouching or still one less, nothing at night beyond half) and hear a running one (a walker half,
    /// a crouched walker a quarter, a galloping horse more), how fast they walk and run, how far they flee, and what a
    /// carcass gives. <see cref="Game"/>: a lord's game, poached in his forests (deer, boar); <see cref="Domestic"/>: a
    /// village's beast, theft (WildlifeLogic's herds); <see cref="Fights"/>: turns on whoever hurt it (boar);
    /// <see cref="Predator"/>: the wolves' pack logic instead of a herd's.
    /// </summary>
    public sealed class Species
    {
        public string Id, Name;
        public int MinGroup, MaxGroup;
        public float Sight, Hearing, Walk, Run, Safe, AlertDelay;
        public int Meat, Hides, SkillXp;
        public bool Game, Domestic, Fights, Predator;
        public int Bite;

        private static readonly Dictionary<string, Species> All = new Dictionary<string, Species>
        {
            // Wild (our own or stand-ins: AnimalAssets).
            ["hare"] = new Species { Id = "hare", Name = "hare", MinGroup = 1, MaxGroup = 2, Sight = 25f, Hearing = 30f, Walk = 1.0f, Run = 7f, Safe = 55f, AlertDelay = 0.2f, Meat = 1, Hides = 0, SkillXp = 10 },
            ["deer"] = new Species { Id = "deer", Name = "deer", MinGroup = 2, MaxGroup = 6, Sight = 80f, Hearing = 65f, Walk = 1.3f, Run = 10f, Safe = 160f, AlertDelay = 1.2f, Meat = 4, Hides = 2, SkillXp = 30, Game = true },
            ["boar"] = new Species { Id = "boar", Name = "boar", MinGroup = 2, MaxGroup = 5, Sight = 35f, Hearing = 55f, Walk = 1.0f, Run = 6.5f, Safe = 90f, AlertDelay = 0.6f, Meat = 4, Hides = 1, SkillXp = 30, Game = true, Fights = true, Bite = 16 },
            ["wolf"] = new Species { Id = "wolf", Name = "wolf", MinGroup = 3, MaxGroup = 6, Sight = 90f, Hearing = 80f, Walk = 1.4f, Run = 9f, Safe = 220f, AlertDelay = 0f, Meat = 0, Hides = 1, SkillXp = 35, Predator = true, Bite = 9 },
            // Native beasts.
            ["sheep"] = new Species { Id = "sheep", Name = "sheep", MinGroup = 4, MaxGroup = 9, Sight = 20f, Hearing = 18f, Walk = 1.0f, Run = 3.5f, Safe = 35f, Meat = 1, Hides = 1, SkillXp = 5, Domestic = true },
            ["cow"] = new Species { Id = "cow", Name = "cow", MinGroup = 3, MaxGroup = 7, Sight = 16f, Hearing = 14f, Walk = 0.9f, Run = 3.5f, Safe = 30f, Meat = 3, Hides = 1, SkillXp = 5, Domestic = true },
            ["hog"] = new Species { Id = "hog", Name = "hog", MinGroup = 3, MaxGroup = 7, Sight = 18f, Hearing = 16f, Walk = 0.9f, Run = 3.5f, Safe = 30f, Meat = 2, Hides = 0, SkillXp = 5, Domestic = true },
            ["goose"] = new Species { Id = "goose", Name = "goose", MinGroup = 2, MaxGroup = 4, Sight = 8f, Hearing = 8f, Walk = 0.8f, Run = 2.5f, Safe = 15f, Meat = 1, Hides = 0, SkillXp = 2, Domestic = true },
            ["chicken"] = new Species { Id = "chicken", Name = "hen", MinGroup = 2, MaxGroup = 4, Sight = 8f, Hearing = 8f, Walk = 0.8f, Run = 2.5f, Safe = 15f, Meat = 1, Hides = 0, SkillXp = 2, Domestic = true },
            ["camel"] = new Species { Id = "camel", Name = "camel", MinGroup = 2, MaxGroup = 5, Sight = 35f, Hearing = 30f, Walk = 1.2f, Run = 6f, Safe = 70f, AlertDelay = 0.8f, Meat = 3, Hides = 1, SkillXp = 10 },
            ["horse"] = new Species { Id = "horse", Name = "horse", MinGroup = 5, MaxGroup = 12, Sight = 55f, Hearing = 50f, Walk = 1.6f, Run = 9f, Safe = 140f, AlertDelay = 0.8f, Meat = 2, Hides = 1, SkillXp = 10 },
        };

        /// <summary>The species of an id: our own species by name, a native horse item (a herd of the steppe or a horse
        /// ranch) as "horse", else the native beast; an unknown one borrows the sheep's habits.</summary>
        public static Species Of(string id)
        {
            if (id != null && All.TryGetValue(id, out Species s)) return s;
            return id != null && (id.Contains("horse") || id.Contains("pony")) ? All["horse"] : All["sheep"];
        }

        public static bool Known(string id) => id != null && All.ContainsKey(id);
    }
}
