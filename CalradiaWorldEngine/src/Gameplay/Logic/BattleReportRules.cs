using System;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-146, no battle summary (battle_summary_in_world): what native's loot screens would have taken with "take all", and
    /// what the captain says after the fight instead of the results panel. Game-free (xUnit BattleReportRulesTests).
    /// </summary>
    public static class BattleReportRules
    {
        /// <summary>How many of <paramref name="want"/> fit in a party with <paramref name="room"/> places left (never below 0).</summary>
        public static int Fits(int room, int want) => Math.Max(0, Math.Min(room, want));

        /// <summary>Room left in a roster: its limit less what it holds (never below 0).</summary>
        public static int Room(int limit, int held) => Math.Max(0, limit - held);

        /// <summary>The captain's report. Numbers of 0 are left out; a fight with no losses says so.</summary>
        public static string Report(int dead, int wounded, int prisoners, int freed, int goods)
        {
            var s = new StringBuilder("It's done, my lord. ");
            if (dead <= 0 && wounded <= 0) s.Append("We lost no one.");
            else if (dead <= 0) s.Append($"No one dead; {Men(wounded)} hurt.");
            else if (wounded <= 0) s.Append($"We lost {Men(dead)}.");
            else s.Append($"We lost {Men(dead)}, and {wounded} more {(wounded == 1 ? "is" : "are")} hurt.");
            if (prisoners > 0) s.Append($" We took {prisoners} of them.");
            if (freed > 0) s.Append($" {Men(freed, true)} of ours {(freed == 1 ? "was" : "were")} freed and {(freed == 1 ? "rides" : "ride")} with us.");
            if (goods > 0) s.Append($" Their gear is in the packs, {goods} pieces.");
            return s.ToString();
        }

        /// <summary>Whether native's loot screens (the party screen on the prisoners and freed men, the item screen) are answered
        /// as "take all" instead of opened: always while the battle summary has the encounter (battle_summary_in_world), and with
        /// loot_screens_take_all in the open world (0.2's freeze after a big win: the party screen opened over the world froze it,
        /// runs 20261203_165746 and 20261205_151804). Off the open world (a native battle, a settlement), native's screens stay.</summary>
        public static bool TakeAll(bool summaryPending, bool takeAllSwitch, bool inOpenWorld) => summaryPending || (takeAllSwitch && inOpenWorld);

        /// <summary>The line the player reads when the screens are answered without the summary: empty when nothing moved.</summary>
        public static string TakenLine(int prisoners, int freed, int goods)
        {
            if (prisoners <= 0 && freed <= 0 && goods <= 0) return "";
            var parts = new System.Collections.Generic.List<string>();
            if (prisoners > 0) parts.Add($"{prisoners} prisoner{(prisoners == 1 ? "" : "s")} taken");
            if (freed > 0) parts.Add($"{freed} freed {(freed == 1 ? "man joins" : "men join")} you");
            if (goods > 0) parts.Add($"{goods} piece{(goods == 1 ? "" : "s")} of loot into the packs");
            return string.Join("; ", parts) + ".";
        }

        /// <summary>The lords taken prisoner by loot_screens_take_all, named, with where to let them go.</summary>
        public static string LordsLine(System.Collections.Generic.IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            string who = Names(names);
            return $"Taken prisoner: {who}. Talk to {(names.Count == 1 ? "them" : "any of them")} or open your party to let them go.";
        }

        /// <summary>The player's own heroes freed by the fight and back in the party.</summary>
        public static string FreedHeroesLine(System.Collections.Generic.IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            return $"Freed and back with you: {Names(names)}.";
        }

        /// <summary>"A", "A and B", "A, B and C".</summary>
        private static string Names(System.Collections.Generic.IList<string> names)
        {
            var s = new StringBuilder(names[0]);
            for (int i = 1; i < names.Count; i++) s.Append(i == names.Count - 1 ? " and " : ", ").Append(names[i]);
            return s.ToString();
        }

        /// <summary>Whether the captain offers the prisoner lines: only when this fight took any.</summary>
        public static bool AsksAboutPrisoners(int prisoners) => prisoners > 0;

        private static string Men(int n, bool capital = false) => n == 1 ? (capital ? "One man" : "one man") : $"{n} men";
    }
}
