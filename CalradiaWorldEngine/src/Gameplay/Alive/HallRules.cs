using System;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>A gathering in a lord's hall (tools/design/COMPAT_FEASTMOD.md F3): what kind, what it is called in the log, and how
    /// many of its real guests stand in the settlement. Filled by a HallGatherings provider.</summary>
    public sealed class HallGathering
    {
        public string Kind = HallRules.Feast;
        public string Title = "";
        public int Guests;
        /// <summary>The gathering's own key (one toast per guest per gathering).</summary>
        public string Key = "";
        /// <summary>Whether a hero (by StringId) is one of its guests; null: nobody takes a toast.</summary>
        public Func<string, bool> IsGuest;
    }

    /// <summary>
    /// The hall gathering's pure rules (tests: HallRulesTests): RoomLife fills the lord's hall for our wedding feast, FeastMod's
    /// feasts, weddings, funerals and birthdays, and a Bellum rising's rally, each in its own tone.
    /// </summary>
    public static class HallRules
    {
        public const string Wedding = "wedding", Feast = "feast", Funeral = "funeral", Birthday = "birthday", Rally = "rally";

        /// <summary>Whether its kind is a gathering (tavern nights are not).</summary>
        public static bool IsGathering(string kind) =>
            kind == Wedding || kind == Feast || kind == Funeral || kind == Birthday || kind == Rally;

        /// <summary>The couple takes the high seat at a wedding only; at a funeral it is left empty.</summary>
        public static bool HighSeat(string kind) => kind == Wedding;

        /// <summary>How many extras (servants, townsfolk) join the real guests: the hall full at 14 (a funeral quieter at 8, a
        /// council at 10), never fewer than a few so the hall reads as an occasion.</summary>
        public static int Want(string kind, int guests)
        {
            int full = kind == Funeral ? 8 : kind == Rally ? 10 : 14;
            int least = kind == Funeral ? 3 : 4;
            return Math.Max(least, full - Math.Max(0, guests));
        }

        /// <summary>The poses an extra tries in order (the first whose clip exists is used).</summary>
        public static string[] Poses(string kind, int index, bool atHighSeat)
        {
            if (atHighSeat) return new[] { index == 0 ? "act_cutscene_wedding_male_loop" : "act_cutscene_wedding_female_loop", "act_cheer_1", "act_listen_1" };
            switch (kind)
            {
                case Funeral: return new[] { "act_listen_" + (1 + index % 2), "act_listen_1" };
                case Rally: return new[] { index % 2 == 0 ? "act_gossip_2" : "act_listen_" + (1 + index % 2), "act_listen_1" };
                default: return new[] { "act_cheer_" + (1 + index % 4), "act_applaud_1", "act_listen_" + (1 + index % 2) };
            }
        }
    }
}
