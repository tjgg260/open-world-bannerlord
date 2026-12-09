using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// Mod compatibility, workstream 8 (tournaments; switch compat_tournaments; tools/design/COMPAT_TOURNAMENTS.md): the rules that need no
    /// game. How many opponents a practice fight sends against the player when Arena Overhaul Redux or More Arena Events tune it, what
    /// is refused when a team tournament is asked for in a place that holds only plain brackets, and the herald's words.
    /// Tested by xUnit (TournamentCompatRulesTests).
    /// </summary>
    public static class TournamentCompatRules
    {
        /// <summary>What a practice fight sends: opponents alive at once, in all, how few alive make the next arrive at once, whether
        /// "few" means at most (Arena Overhaul's change) or exactly that (native's), the seconds between arrivals, the first wave.</summary>
        public readonly struct Practice
        {
            public readonly int MaxAlive, Total, MinAlive, FirstWave;
            public readonly bool MinIsAtMost;
            public readonly float Seconds;
            public Practice(int maxAlive, int total, int minAlive, bool minIsAtMost, float seconds, int firstWave)
            {
                MaxAlive = maxAlive; Total = total; MinAlive = minAlive; MinIsAtMost = minIsAtMost; Seconds = seconds; FirstWave = firstWave;
            }
            public override string ToString() => $"{MaxAlive} alive, {Total} in all, next at {(MinIsAtMost ? "<=" : "==")}{MinAlive}, every {Seconds:F0} s, first wave {FirstWave}";
        }

        /// <summary>Native's practice: six at a time, thirty in all, the next at once when two are left, one every 14 s, six at the start.</summary>
        public static readonly Practice Native = new Practice(6, 30, 2, false, 14f, 6);

        public const int MaxAliveCap = 24, TotalCap = 200;

        /// <summary>A mod's numbers made safe: nothing under 1, the first wave no larger than the number alive, the total no smaller
        /// than the first wave, and a bad number (zero, negative) the native one. A mod that breaks must not stop a fight or flood
        /// the arena.</summary>
        public static Practice Sanitise(int maxAlive, int total, int minAlive, bool minIsAtMost, float seconds, int firstWave)
        {
            Practice n = Native;
            int alive = maxAlive <= 0 ? n.MaxAlive : Math.Min(maxAlive, MaxAliveCap);
            int all = total <= 0 ? n.Total : Math.Min(total, TotalCap);
            int first = firstWave <= 0 ? Math.Min(n.FirstWave, alive) : Math.Min(firstWave, alive);
            all = Math.Max(all, first);
            int few = minAlive < 0 ? n.MinAlive : Math.Min(minAlive, alive);
            float s = seconds < 3f || seconds > 60f || float.IsNaN(seconds) ? n.Seconds : seconds;
            return new Practice(alive, all, few, minIsAtMost, s, first);
        }

        /// <summary>More Arena Events' rule for how many fight at once: as many opponents as there are fighters on the player's
        /// side (the player and the allies in the arena), at least 1 and at most 24.</summary>
        public static int MaeAlive(int fightersOnPlayerSide) => Math.Max(1, Math.Min(MaxAliveCap, fightersOnPlayerSide));

        /// <summary>More Arena Events' first wave in a training fight: the player's heroes and one more, at most 6; a plain practice
        /// keeps native's 6.</summary>
        public static int MaeFirstWave(bool training, int partyHeroes) => training ? Math.Max(1, Math.Min(6, 1 + Math.Max(0, partyHeroes))) : 6;

        /// <summary>How many of the party's heroes come into the arena as allies in a training fight: at most five, fit ones only.</summary>
        public static int Allies(int fitHeroes) => Math.Max(0, Math.Min(5, fitHeroes));

        /// <summary>A team tournament (Arena Overhaul's) was started, and this arena holds plain brackets only: it is refused, and the
        /// mod's team state is cleared, so the player is not left with a half-made team.</summary>
        public static bool RefuseTeamTournament(bool teamTournamentStarted, bool teamsSupported) => teamTournamentStarted && !teamsSupported;

        /// <summary>Whole days from now to a start (0 when it is open or past).</summary>
        public static int DaysAhead(double startDay, double nowDay) => startDay <= nowDay ? 0 : (int)Math.Ceiling(startDay - nowDay);

        /// <summary>Whether the herald announces a tournament: it is new (made within two days), not announced before, and the host
        /// is a realm (a clan's or a lone town's has no crier to cry it).</summary>
        public static bool Announces(double ageDays, bool announcedBefore, bool hostIsRealm) => hostIsRealm && !announcedBefore && ageDays <= 2.0;

        /// <summary>The herald's words. A grand tournament names its start; a plain one is said to be held in the lists.</summary>
        public static string Announcement(string town, string host, int daysAhead, string prize, bool grand)
        {
            string when = daysAhead <= 0 ? "The lists are open now" : daysAhead == 1 ? "The lists open tomorrow" : $"The lists open in {daysAhead} days";
            string what = grand ? $"A grand tournament is proclaimed at {town}" : $"A tournament is to be held at {town}";
            string by = string.IsNullOrEmpty(host) ? "" : $" by order of {host}";
            string pr = string.IsNullOrWhiteSpace(prize) ? "" : $" The prize: {prize}.";
            return $"{what}{by}! {when}, outside the walls.{pr} All who can bear arms are welcome.";
        }
    }
}
