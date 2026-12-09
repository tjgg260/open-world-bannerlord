using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// alive_foraging_sight (R-125, the valley RPG brief 2026-11-24; Relay 11-25 after vc7 run 20261125_091805): how far a rider is told of a forage patch from the
    /// saddle. A patch is laid 80-125 m off, anywhere round the rider, and was told of only within 14 m, so a straight ride passed one about once in nine (17 laid
    /// in 417 s, none told). The player moment: riding the track he sees a clump of wild greens on the bank and is told of it before he has passed it, which side and
    /// how far, as Places points out a shrine. Game-free, so the telling is tested without the game.
    /// </summary>
    public static class ForageSight
    {
        /// <summary>The old reach: a patch beside the rider is told of whatever way he looks.</summary>
        public const float Near = 14f;
        /// <summary>The sight reach (alive_foraging_sight): a patch this near, within <see cref="MinLookDot"/> of where he looks and in clear sight.</summary>
        public const float Far = 40f;
        /// <summary>The cosine of 75 degrees: the same cone as Places.Sight.</summary>
        public const float MinLookDot = 0.26f;

        /// <summary>Whether a patch at this distance, at this cosine to where the rider looks, is in reach to be told of (the line of sight is the game's to check).</summary>
        public static bool InReach(float metres, float lookDot, bool sight) =>
            metres <= Near || (sight && metres <= Far && lookDot >= MinLookDot);

        /// <summary>The side a patch lies on, from the cross product of the look and the way to it (positive: to the left), as Places says it.</summary>
        public static string Side(float turn) => turn > 0.35f ? "off to your left" : turn < -0.35f ? "off to your right" : "ahead";

        /// <summary>The distance in paces, to the nearest five.</summary>
        public static int Paces(float metres) => Math.Max(5, (int)(Math.Round(metres / 5f) * 5f));

        /// <summary>What the rider is told: beside him, "Wild greens here"; farther, which side and how far.</summary>
        public static string Said(string what, float metres, float turn)
        {
            string cap = what.Length == 0 ? what : char.ToUpperInvariant(what[0]) + what.Substring(1);
            return metres <= Near ? $"{cap} here. Get down to gather them." : $"{cap} {Side(turn)}, some {Paces(metres)} paces away. Get down to gather them.";
        }
    }
}
