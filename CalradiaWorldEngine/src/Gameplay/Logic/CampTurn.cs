using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// camp_waits_for_column (shared notes roadmap/CAMP_FIGHT_PLAN.md, approved by the relay 11-27): a bandit camp turns on the player only once most of his
    /// party is with him. Audit 11-27 (content 1): at the shipping settings 7 of 8 raids in batches 3-5 began with his men 135-524 m behind, because the camp's
    /// own triggers (2 s in its middle, the sentries, the alarm running out) never looked at his men. Until they are with him the camp holds its turn: its men
    /// (the nearest of them) shout, and he is told how far behind his men are. His own acts start the fight at once (a blow or a missile on a camp man, the
    /// signal): that is his choice. A party with nobody in it is never turned on (the camp watches; he can ride out). Game-free, so the rules are tested without the game.
    /// </summary>
    public static class CampTurn
    {
        /// <summary>A man within this of the player is with him (the tests' "joined", ColumnHurry.Joined).</summary>
        public const float With = ColumnHurry.Joined;
        /// <summary>Three in four of his men with him (or not yet in the world: they come in at his side as the fight's reserves) and the camp turns.</summary>
        public const int ShareNum = 3, ShareDen = 4;
        /// <summary>The hold's line again every this many seconds, with a shout (no silence).</summary>
        public const float SayEvery = 15f;

        public enum Cause { Camp, Player }
        public enum Verdict { Turn, Hold }

        /// <summary>The player's acts (a blow or a missile on a camp man, the signal) and the tests' own starts; anything else is the camp's.</summary>
        public static Cause CauseOf(string why) =>
            why != null && (why.StartsWith("you struck first") || why.StartsWith("you loosed the signal") || why.StartsWith("test")) ? Cause.Player : Cause.Camp;

        /// <summary>Whether the camp turns on him now. <paramref name="withHim"/>: his men in the world within <see cref="With"/> m; <paramref name="notShown"/>:
        /// his men not in the world; <paramref name="total"/>: all his fit men (not him).</summary>
        public static Verdict Decide(bool switchOn, Cause cause, int withHim, int notShown, int total)
        {
            if (!switchOn || cause == Cause.Player) return Verdict.Turn;
            if (total <= 0) return Verdict.Hold;   // alone: never caught alone
            return (withHim + notShown) * ShareDen >= total * ShareNum ? Verdict.Turn : Verdict.Hold;
        }

        /// <summary>A party fewer than a third of the camp's men: warned of the odds.</summary>
        public static bool Weak(int total, int campMen) => campMen > 0 && total * 3 < campMen;

        /// <summary>How far the column still is, in metres: the distance of the man who would make it three in four (0: it is there; -1: no men shown).
        /// <paramref name="shownMetres"/> is sorted in place.</summary>
        public static float Gap(List<float> shownMetres, int notShown, int total)
        {
            int need = (total * ShareNum + ShareDen - 1) / ShareDen - notShown;
            if (need <= 0) return 0f;
            if (shownMetres == null || shownMetres.Count == 0) return -1f;
            shownMetres.Sort();
            float d = shownMetres[System.Math.Min(need, shownMetres.Count) - 1];
            return d <= With ? 0f : d;
        }

        /// <summary>What the player is told while the camp holds (first, and every <see cref="SayEvery"/> s).</summary>
        public static string HoldLine(bool first, float gap, int total, int campMen)
        {
            string up = first ? "The bandits are on their feet, watching you. " : "";
            if (total <= 0) return up + $"You are alone against about {campMen} of them. You can still ride out.";
            if (Weak(total, campMen)) return up + $"Your {total} men against about {campMen} of them{(gap > With ? $", and your men are still {gap:F0} m behind" : "")}. You can still ride out.";
            return up + (gap > With ? $"Your men are still {gap:F0} m behind." : "Your men are coming up.");
        }

        /// <summary>When the column is with him and the camp turns.</summary>
        public const string ArrivedLine = "Your men are with you.";
    }
}
