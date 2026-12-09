using System;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>How loud the crowd is round a brawl, for one roar.</summary>
    public enum CrowdRoar { None, Small, Medium, Big }

    /// <summary>
    /// The rules of action_sounds (D108; pure, tested by xUnit ActionSoundRulesTests): how many of an ambush's men shout as
    /// it springs, and when and how loud a brawl's crowd roars. The events themselves are in ActionSounds.cs.
    /// </summary>
    public static class ActionSoundRules
    {
        /// <summary>At most this many of an ambush's men shout as it springs (a band's cry, not a choir).</summary>
        public const int MaxShouters = 3;
        /// <summary>A brawl's crowd roars at most this often, and at most this many times in one brawl.</summary>
        public const float CrowdGapMin = 5f, CrowdGapMax = 9f;
        public const int MaxCrowdRoars = 12;

        public static int Shouters(int men) => Math.Max(0, Math.Min(MaxShouters, men));

        /// <summary>Seconds to the crowd's next roar.</summary>
        public static float CrowdGap(Random r) => CrowdGapMin + (float)r.NextDouble() * (CrowdGapMax - CrowdGapMin);

        /// <summary>The roar for this moment of a brawl: medium as the ring clears, small and medium by turns while it lasts
        /// (none after MaxCrowdRoars), big at the end with a winner, none when the watch breaks it up.</summary>
        public static CrowdRoar Roar(int roarsSoFar, bool starting, bool over, bool hasWinner)
        {
            if (over) return hasWinner ? CrowdRoar.Big : CrowdRoar.None;
            if (starting) return CrowdRoar.Medium;
            if (roarsSoFar >= MaxCrowdRoars) return CrowdRoar.None;
            return roarsSoFar % 2 == 0 ? CrowdRoar.Small : CrowdRoar.Medium;
        }
    }
}
