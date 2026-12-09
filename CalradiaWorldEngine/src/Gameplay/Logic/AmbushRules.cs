using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    public enum PartyKind { Other, Bandit, BanditBoss, Caravan, Villager, Lord }

    /// <summary>What the ambush rules need to know of a party, read from the game by PartyAmbushes (no game types here).</summary>
    public struct Who
    {
        public PartyKind Kind;
        public int Men;
        /// <summary>The leader's Calculating trait level (a lord's; 0 for anyone else).</summary>
        public int Calculating;
        public bool InArmy, Besieging, OnQuest;
        /// <summary>Another system already holds the party (its decisions are off, it lurks for the player, it sat out a plan, it is already a plan's quarry).</summary>
        public bool Held;
        /// <summary>In a battle, inside a settlement, at sea, without a faction (or, as a quarry, without a settlement to head for).</summary>
        public bool Busy;
    }

    /// <summary>
    /// ambush_parties (tools/design/LOOT_AND_AMBUSH.md 2): who may lie in wait and who may be waited for, by level. Level 1: bandit bands (not
    /// a boss's party, at least 4 men) on caravans and villagers. Level 2 adds the lords at war (the doc's "level 2"): a lord with a host
    /// of his own (no army, no siege, at least 20 men) whose leader is Calculating lies in wait, and an enemy lord's host (no army, no siege, at
    /// least 10 men, on the move) may be waited for. At most <see cref="MaxLordPlans"/> lords lie in wait at once, so a war's pace is changed
    /// by a little and not by a lot. Whether the band outmatches the quarry, and the site, are AmbushPlan.Choose's.
    /// </summary>
    public static class AmbushRules
    {
        public const int MinBandMen = 4, MinLordMen = 20, MinLordQuarryMen = 10, MaxLordPlans = 2;

        public static bool CanLieInWait(int level, Who w)
        {
            if (level < 1 || w.Busy || w.Held || w.OnQuest || w.InArmy) return false;
            if (w.Kind == PartyKind.Bandit) return w.Men >= MinBandMen;
            if (w.Kind == PartyKind.Lord) return level >= 2 && !w.Besieging && w.Men >= MinLordMen && w.Calculating > 0;
            return false;
        }

        public static bool CanBeQuarry(int level, Who w)
        {
            if (level < 1 || w.Busy) return false;
            if (w.Kind == PartyKind.Caravan || w.Kind == PartyKind.Villager) return true;
            if (w.Kind == PartyKind.Lord) return level >= 2 && !w.Held && !w.InArmy && !w.Besieging && w.Men >= MinLordQuarryMen;
            return false;
        }

        public static bool LordSlotFree(int lordPlans) => lordPlans < MaxLordPlans;
    }
}
