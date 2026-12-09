namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// D161 evening life (evening_life; tools/design/EVENING_LIFE.md): the rules, pure (no game types), xUnit EveningRulesTests.
    /// From the end of work until dark the town goes home a few at a time. Before this, the day's whole cast stood at its spots until
    /// civil dusk (RoutineDirector's refresh, about 21 h in summer): 87% of the people seen at 19 h stood idle (run 20261202_101623).
    /// </summary>
    public static class EveningRules
    {
        /// <summary>The first hour anyone goes home, and the hour by which <see cref="FullShare"/> of the common townsfolk have.</summary>
        public const float Start = 17f, Full = 20f;
        /// <summary>The share of the common townsfolk gone home by <see cref="Full"/>. The rest are the evening's few, until dark brings
        /// native's night list.</summary>
        public const float FullShare = 0.75f;
        /// <summary>Seconds between two leavers the player can see (out of sight they go at once, as if they had gone earlier).</summary>
        public const float VisibleGap = 4f;
        /// <summary>At most this many out of sight sent home in one tick (a second).</summary>
        public const int HiddenPerTick = 3;
        /// <summary>One visible leaver in this many stops first for a talk with a neighbour (and both go home after it).</summary>
        public const int TalkEvery = 3;
        /// <summary>At most this many talks at once.</summary>
        public const int MaxTalks = 3;
        /// <summary>A neighbour to talk to stands within these metres of the one who goes over.</summary>
        public const float TalkMin = 3f, TalkMax = 25f;
        /// <summary>A talk lasts this long once they stand together (seconds), each speech this long before the other answers.</summary>
        public const float TalkSecondsMin = 20f, TalkSecondsMax = 40f, TurnSeconds = 7f;
        /// <summary>Walking over to the neighbour is given up after this long (seconds): they talk where they are.</summary>
        public const float WalkGiveUp = 20f;

        /// <summary>The share of the common townsfolk that should be home at this hour (0 by day, after dark and before dawn:
        /// dark is the night cast's, which the refresh brings).</summary>
        public static float GoneShare(float hour, bool dark)
        {
            if (dark) return 0f;
            hour = ((hour % 24f) + 24f) % 24f;
            if (hour < Start) return 0f;
            float t = (hour - Start) / (Full - Start);
            if (t > 1f) t = 1f;
            return t * FullShare;
        }

        /// <summary>How many more should go home now: the share of (away + present) not yet away. Never below 0.</summary>
        public static int ToSend(int away, int present, float share)
        {
            if (away < 0) away = 0;
            if (present <= 0 || share <= 0f) return 0;
            int want = (int)(share * (away + present) + 0.5f);
            int n = want - away;
            if (n > present) n = present;
            return n > 0 ? n : 0;
        }

        /// <summary>A clip name that is only a pose (standing, idling, walking, sitting down or getting up): never "busy" (AliveBusy),
        /// so the idle count can't be gamed by a stand (the relay, 12-02).</summary>
        public static bool PoseName(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "act_none") return true;
            return name.StartsWith("act_stand") || name.StartsWith("act_idle") || name.StartsWith("act_walk")
                || name.StartsWith("act_sit_down") || name.StartsWith("act_stand_up") || name.StartsWith("act_cwe_idle");
        }

        /// <summary>A talk's speeches: the one who speaks now (0: the one who came over, 1: the neighbour), by the seconds talked.</summary>
        public static int Speaker(float talked) => ((int)(talked / TurnSeconds)) % 2;

        /// <summary>A talk's length from a 0-1 roll.</summary>
        public static float TalkSeconds(double roll)
        {
            if (roll < 0) roll = 0; else if (roll > 1) roll = 1;
            return TalkSecondsMin + (float)roll * (TalkSecondsMax - TalkSecondsMin);
        }
    }
}
