using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>How the fight went, as the captain tells it: the opener's words and the voice's mood (tools/design/CAPTAIN_REPORT_VOICE.md).</summary>
    public enum CaptainOutcome { Clean, Costly, Near }

    /// <summary>What the player told the captain to do; his acknowledgement.</summary>
    public enum CaptainOrder { Chain, LetGo, SeeToWounded }

    /// <summary>
    /// The captain's report after a fight (R-146 battle_summary_in_world, voiced by R-94's pipeline; switch captain_voice). The report
    /// is a few whole sentences, each its own clip in the same voice (tools/voice/captain_lines.tsv), said back to back: an opener by
    /// how the fight went, the dead, the wounded, the prisoners, the captives freed, the loot, then his question. Counts are said
    /// exactly up to twelve and in bands beyond (a captain does not count a field of dead to the man). Pure: no game types, so the
    /// unit tests check every sentence it can say has a line in the table, and the table has no line it can never say.
    /// </summary>
    public static class CaptainReportRules
    {
        public sealed class Report
        {
            /// <summary>The sentences in order; each one is a line of captain_lines.tsv (its key is VoiceLines.Key of the text).</summary>
            public readonly List<string> Lines = new List<string>();
            public CaptainOutcome Outcome;
            /// <summary>The whole report as the talk shows it: the sentences joined by a space.</summary>
            public string Text => string.Join(" ", Lines);
        }

        private static readonly string[] Words =
            { "no one", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };

        /// <summary>A count as the captain says it: the word up to twelve, then a band. Never empty for n >= 1.</summary>
        public static string Count(int n)
        {
            if (n <= 12) return Words[Math.Max(0, n)];
            if (n <= 17) return "fifteen or so";
            if (n <= 24) return "about a score";
            if (n <= 34) return "near thirty";
            if (n <= 49) return "two score or more";
            return "more than fifty";
        }

        private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        public static string Dead(int n) => n <= 0 ? "We lost no one." : n == 1 ? "We lost one man." : $"We lost {Count(n)}.";
        public static string Wounded(int n) => n <= 0 ? "None are badly hurt." : n == 1 ? "One is wounded." : $"{Cap(Count(n))} are wounded.";
        public static string Took(int n) => n <= 0 ? "We took none of them alive." : $"We took {Count(n)} of them alive.";
        /// <summary>Freed captives (the enemy's prisoners): exact to twelve, then "a good many"; null for none (not said).</summary>
        public static string Freed(int n) => n <= 0 ? null : n == 1 ? "We freed one of their captives." : n <= 12 ? $"We freed {Count(n)} of their captives." : "We freed a good many of their captives.";

        public static readonly string[] Goods = { "Their gear is in the packs.", "We've stripped what's worth having." };

        public static readonly string[] OpenClean = { "It's done, my lord.", "That's the end of them, my lord.", "They're beaten, my lord. It went well." };
        public static readonly string[] OpenCostly = { "It's done, my lord. It cost us.", "We held, my lord, but we paid for it.", "It's over, my lord. Dear bought, though." };
        public static readonly string[] OpenNear = { "It's done, my lord. That was too close.", "We're still standing, my lord. Barely.", "I thought they had us for a while there, my lord." };
        public static readonly string[] AskPrisoners = { "What do we do with the prisoners, my lord?", "And the prisoners, my lord?" };
        public static readonly string[] AskOrders = { "Your orders, my lord?", "What now, my lord?" };
        public static readonly string[] AckChain = { "Aye, my lord. They'll walk with the wagons.", "Aye. I'll see them chained." };
        public static readonly string[] AckLetGo = { "Aye, my lord. I'll cut them loose.", "As you say. They can run home." };
        public static readonly string[] AckWounded = { "Aye, my lord. I'll see to them.", "I'll have the wounded seen to." };

        /// <summary>
        /// How the fight went. Near: half our men or more down (dead or wounded), or a third down against a host half again ours.
        /// Costly: ten dead or more, 15% of ours dead, or 30% down. Otherwise clean.
        /// </summary>
        public static CaptainOutcome OutcomeOf(int oursAtStart, int dead, int wounded, int enemyAtStart)
        {
            int start = Math.Max(1, oursAtStart);
            float down = (Math.Max(0, dead) + Math.Max(0, wounded)) / (float)start;
            if (down >= 0.5f || (down >= 0.3f && enemyAtStart >= 1.5f * start)) return CaptainOutcome.Near;
            if (dead >= 10 || dead >= 0.15f * start || down >= 0.3f) return CaptainOutcome.Costly;
            return CaptainOutcome.Clean;
        }

        /// <summary>"my lord" becomes "my lady" for a woman (each form is its own line in the table).</summary>
        public static string ToPlayer(string line, bool playerFemale) => playerFemale ? line.Replace("my lord", "my lady") : line;

        private static string Pick(string[] set, int seed, int salt) => set[(int)((uint)(seed * 31 + salt * 7919) % (uint)set.Length)];

        /// <summary>The report, sentence by sentence. seed: anything stable for the fight (the same fight, the same words).</summary>
        public static Report Compose(CaptainOutcome outcome, int dead, int wounded, int prisoners, int freed, bool goods, bool playerFemale, int seed)
        {
            var r = new Report { Outcome = outcome };
            string[] open = outcome == CaptainOutcome.Near ? OpenNear : outcome == CaptainOutcome.Costly ? OpenCostly : OpenClean;
            r.Lines.Add(ToPlayer(Pick(open, seed, 1), playerFemale));
            r.Lines.Add(Dead(dead));
            r.Lines.Add(Wounded(wounded));
            r.Lines.Add(Took(prisoners));
            string f = Freed(freed);
            if (f != null) r.Lines.Add(f);
            if (goods) r.Lines.Add(Pick(Goods, seed, 2));
            r.Lines.Add(ToPlayer(Pick(prisoners > 0 ? AskPrisoners : AskOrders, seed, 3), playerFemale));
            return r;
        }

        /// <summary>The captain's answer to an order.</summary>
        public static string Ack(CaptainOrder order, bool playerFemale, int seed) =>
            ToPlayer(Pick(order == CaptainOrder.Chain ? AckChain : order == CaptainOrder.LetGo ? AckLetGo : AckWounded, seed, 4), playerFemale);

        /// <summary>Every sentence the rules can say, with its table group and mood (the tests hold captain_lines.tsv to exactly these).</summary>
        public static IEnumerable<(string Group, string Text, string Mood)> AllLines()
        {
            foreach (bool lady in new[] { false, true })
            {
                foreach (string s in OpenClean) yield return ("capt_open", ToPlayer(s, lady), "relieved");
                foreach (string s in OpenCostly) yield return ("capt_open", ToPlayer(s, lady), "grim");
                foreach (string s in OpenNear) yield return ("capt_open", ToPlayer(s, lady), "shaken");
            }
            var seen = new HashSet<string>();
            for (int n = 0; n <= 60; n++)
            {
                foreach (string s in new[] { Dead(n), Wounded(n), Took(n), Freed(n) })
                    if (s != null && seen.Add(s)) yield return ("capt_count", s, "");
            }
            foreach (string s in Goods) yield return ("capt_count", s, "");
            foreach (bool lady in new[] { false, true })
            {
                var asks = new List<string>(AskPrisoners); asks.AddRange(AskOrders);
                foreach (string s in asks) if (!lady || s.Contains("my lord")) yield return ("capt_ask", ToPlayer(s, lady), "");
                var acks = new List<string>(AckChain); acks.AddRange(AckLetGo); acks.AddRange(AckWounded);
                foreach (string s in acks) if (!lady || s.Contains("my lord")) yield return ("capt_ack", ToPlayer(s, lady), "");
            }
        }
    }
}
