using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.WorldStory.Sim
{
    /// <summary>R-126 phase 2: the session's last offer, as the pacing reads it. Not saved: a load starts a new session, whose first offer waits
    /// only for a cause.</summary>
    public sealed class PaceState
    {
        /// <summary>Something was offered this session.</summary>
        public bool Any;
        /// <summary>Campaign hours and play seconds (the session's clock) of the last offer.</summary>
        public double LastHours, LastSeconds;
        /// <summary>The shell of the last offer, by either pass (null: none yet).</summary>
        public string LastShell;
    }

    /// <summary>R-126 phase 2: the pacing's numbers (battle_settings world_story_quest_cap, world_quests_space_minutes, world_quests_space_hours).</summary>
    public struct PaceRules
    {
        /// <summary>Jobs of ours standing at once.</summary>
        public int Cap;
        /// <summary>Slots a far or realm cause may take: the rest are kept for causes near the player.</summary>
        public int FarSlots;
        /// <summary>Standing jobs of one cause kind at most (two bands, then something else).</summary>
        public int SameCause;
        /// <summary>After an offer, the next waits this many campaign hours and this many seconds of play. Both.</summary>
        public double SpaceHours, SpaceSeconds;

        public static PaceRules Default => new PaceRules { Cap = 4, FarSlots = 2, SameCause = 2, SpaceHours = 3, SpaceSeconds = 300 };
    }

    /// <summary>
    /// R-126 phase 2 (world_quests_pacing): when the next job may be offered, for the daily and the hourly pass alike.
    /// <list type="bullet">
    /// <item>The cap holds for everything; a far or realm cause only takes the first <see cref="PaceRules.FarSlots"/> slots; one cause kind
    /// holds at most <see cref="PaceRules.SameCause"/>.</item>
    /// <item>A job the player asked for (reported) waits for nothing else.</item>
    /// <item>Otherwise the next waits both its campaign hours and its seconds of play since the last: a rest that skips three days in a minute
    /// gives one offer, not four. The session's first waits for nothing.</item>
    /// <item>The last shell offered goes to the back of the next cause's plans.</item>
    /// </list>
    /// No TaleWorlds types (tools/tests).
    /// </summary>
    public static class QuestPacing
    {
        public const string Cap = "cap", NearSlots = "kept for near causes", SameCause = "enough of that kind standing",
            SpacePlay = "too soon after the last (play)", SpaceCampaign = "too soon after the last (campaign hours)";

        /// <summary>May a job be offered now? False, and why not.</summary>
        public static bool MayOffer(PaceRules r, PaceState s, bool near, bool reported, int standing, int standingSameCause, double nowHours, double nowSeconds, out string why)
        {
            why = null;
            if (standing >= r.Cap) { why = Cap; return false; }
            if (!near && standing >= r.FarSlots) { why = NearSlots; return false; }
            if (standingSameCause >= r.SameCause) { why = SameCause; return false; }
            if (reported || s == null || !s.Any) return true;
            if (nowSeconds - s.LastSeconds < r.SpaceSeconds) { why = SpacePlay; return false; }
            if (nowHours - s.LastHours < r.SpaceHours) { why = SpaceCampaign; return false; }
            return true;
        }

        /// <summary>An offer made: the clock starts again.</summary>
        public static void Offered(PaceState s, double nowHours, double nowSeconds, string shell)
        {
            if (s == null) return;
            s.Any = true;
            s.LastHours = nowHours;
            s.LastSeconds = nowSeconds;
            s.LastShell = shell;
        }

        /// <summary>Indexes into a cause's plans, in the order to try them: the last shell offered goes to the back, the rest keep their order.</summary>
        public static List<int> ShellOrder(IReadOnlyList<string> shells, string lastShell)
        {
            int n = shells?.Count ?? 0;
            var front = new List<int>(n);
            var back = new List<int>(n);
            for (int i = 0; i < n; i++) (lastShell != null && shells[i] == lastShell ? back : front).Add(i);
            front.AddRange(back);
            return front;
        }

        /// <summary>The director's tier for an opening: near and heard of first, then near, then far and heard of, then far.</summary>
        public static int Tier(bool near, bool heard) => (near ? 0 : 2) + (heard ? 0 : 1);
    }
}
