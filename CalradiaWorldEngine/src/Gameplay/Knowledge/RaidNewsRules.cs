namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>news_raids (vc16 news_travels, roadmap vc16_triage/news.md): a village raid becomes a fact from native's
    /// VillageStateChanged event. Native's VillageStateChangedLogEntry is not a chat notification, so the log path
    /// (LogFacts.From) never saw a raid. Pure: which state changes are news, when two changes are one raid, and what is said.</summary>
    public static class RaidNewsRules
    {
        public enum Step { None, Begun, Looted }

        /// <summary>Fact.LogId of a raid fact made from the village event (not a log entry; WorldReach links only log facts).</summary>
        public const long FromVillageEvent = -2;

        /// <summary>A raid begun and its looting within this many hours are one raid, one fact.</summary>
        public const double SameRaidHours = 48.0;

        public static Step Of(bool beingRaided, bool looted, bool hasRaider, bool on)
        {
            if (!on || !hasRaider) return Step.None;
            return looted ? Step.Looted : beingRaided ? Step.Begun : Step.None;
        }

        public static bool SameRaid(long logId, bool isRaid, string factSettlement, string village, double factWhen, double now)
        {
            double age = now - factWhen;
            return isRaid && logId == FromVillageEvent && village != null && factSettlement == village && age >= 0 && age <= SameRaidHours;
        }

        public static string Text(string village, string raider, Step step)
        {
            string by = string.IsNullOrEmpty(raider) ? "raiders" : raider;
            return step == Step.Looted ? $"{village} was raided and looted by {by}" : $"{village} is being raided by {by}";
        }
    }
}
