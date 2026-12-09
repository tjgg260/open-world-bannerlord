namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// Where the wild may come in, and when a wolf pack has closed on the player (game-free: WildlifeLogic asks it, tools/tests
    /// checks it). wildlife_packs_come (R-125, run 20261124_194505): since 0.1 every wild animal must come in at least 200 m
    /// from the player, out of view, but a pack's spot is 130-180 m off, so every natural pack's spot, and every wolf of it,
    /// was refused as "in view" (things_wolves: 12 tries, all "in view"; run 20261113_015007's five wild nights without a
    /// pack). And a pack waited for its middle to come within 85 m, so two wolves that never moved held it at 107 m for a
    /// minute (play:hunting, "no fire": 0 bites).
    /// </summary>
    public static class PackRules
    {
        /// <summary>The nearest game (deer, boar, herds) may come in, and a hare's (Wildlife.WildlifeLogic.MinSpawn, MinSpawnSmall).</summary>
        public const float GameMin = 200f, SmallMin = 120f;
        /// <summary>A pack's spot: this far from its focus (the player, or his camp).</summary>
        public const float SpawnMin = 130f, SpawnMax = 180f;
        /// <summary>A pack closes on its focus here and starts to circle.</summary>
        public const float CloseIn = 85f;

        /// <summary>The nearest an animal may come into the world (always out of view as well): a hare 120 m, game 200 m, and
        /// with packs coming a wolf 120 m (inside its 130-180 m spot); without, a wolf is held to game's 200 m.</summary>
        public static float MinSpawn(bool hare, bool predator, bool packsCome) => hare || predator && packsCome ? SmallMin : GameMin;

        /// <summary>Whether a pack has closed on its focus: its middle within <see cref="CloseIn"/>, or with packs coming, at
        /// least half its living wolves within it (one that cannot move no longer holds the rest).</summary>
        public static bool Closed(float middleMetres, int wolvesNear, int wolvesAlive, bool packsCome) =>
            middleMetres < CloseIn || packsCome && wolvesAlive > 0 && wolvesNear * 2 >= wolvesAlive;

        /// <summary>Whether a pack spends the night's pause between packs (10 min after one runs, 5 after one ends): one a test word set on
        /// itself (its group's key starts "test") does not, or a word that follows it would find the next natural pack held off and have to
        /// clear the pause, a forced step (vc6 run 20261125_014037: things_wolves failed on "forced steps: ClearPackCooldownForTest").</summary>
        public static bool Pauses(string groupKey) => groupKey == null || !groupKey.StartsWith("test");

        /// <summary>How many other points an order is tried at when its own is off the navmesh.</summary>
        public const int Fallbacks = 3;

        /// <summary>An order's point is off the baked ground (vc7 run 20261125_094441: three of a pack's six wolves, the ones given the widest offsets from the cluster's
        /// point, were ordered off the navmesh every 0.4 s for 11 s, kept the walking limit they spawned with and never took a step): the k-th point to try instead (k = 1 to
        /// <see cref="Fallbacks"/>) is the wish pulled toward the beast by a quarter, a half, three quarters, so the order still goes toward the wish from where it can.</summary>
        public static void Fallback(int k, float fromX, float fromY, float wishX, float wishY, out float x, out float y)
        {
            float f = 0.25f * System.Math.Max(1, System.Math.Min(Fallbacks, k));
            x = wishX + (fromX - wishX) * f;
            y = wishY + (fromY - wishY) * f;
        }
    }
}
