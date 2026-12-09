using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Compat.Bellum
{
    /// <summary>
    /// Compat workstream 8, Bellum Civile in the world (tools/design/COMPAT_BELLUM.md): the pure rules, with no game types
    /// (tests: BellumRulesTests). Which of its factions are risings, who is gathered to a claimant's rally and for how long, and
    /// the criers' words.
    /// </summary>
    public static class BellumRules
    {
        /// <summary>Bellum's FactionType names (1.5.5) that are a rising against the crown; the ideologies (Glory, Nobility, Liberty)
        /// are opinions, not risings.</summary>
        private static readonly HashSet<string> Risings = new HashSet<string>(StringComparer.Ordinal)
        {
            "Independence", "Abdication", "InstallRuler", "CrownTitleClaim",
        };

        public static bool IsRising(string factionType) => factionType != null && Risings.Contains(factionType);

        /// <summary>The rally: its lords gathered for at most this long, once per faction.</summary>
        public const double RallyHours = 72;
        /// <summary>A lord too far to arrive within the rally is not called.</summary>
        public const float RallyMaxDistance = 250f;

        /// <summary>A rising rallies its lords only in its first week.</summary>
        public const double RallyWithinHours = 7 * 24;

        /// <summary>Whether a member lord is called to the rally: the rising is less than a week old and not yet at war, and he leads
        /// a free party (not in an army, a siege or a fight), is not the player's, was not called for this rising before, and is near
        /// enough.</summary>
        public static bool Called(double risingAgeHours, bool risingAtWar, bool leadsParty, bool inArmy, bool inSiege, bool inBattle, bool playerClan,
                                  bool calledBefore, float distance)
        {
            if (risingAtWar || risingAgeHours < 0 || risingAgeHours > RallyWithinHours) return false;
            if (!leadsParty || inArmy || inSiege || inBattle || playerClan || calledBefore) return false;
            return distance <= RallyMaxDistance;
        }

        /// <summary>Whether a gathered lord is let go: the rally's time is up, or the faction is gone or at war (its war is the
        /// realm's to fight, not a feast's).</summary>
        public static bool Released(double sinceHours, bool factionGone, bool atWar) => factionGone || atWar || sinceHours >= RallyHours;

        // ---------------------------------------------------------------- the criers' words

        /// <summary>What the cause is, in a crier's words.</summary>
        public static string Cause(string factionType, string realm, string ruler)
        {
            switch (factionType)
            {
                case "Independence": return $"to rule their own lands apart from {realm}";
                case "Abdication": return $"that {ruler} give up the crown of {realm}";
                case "InstallRuler": return $"to set a new ruler on the throne of {realm}";
                case "CrownTitleClaim": return $"the crown of {realm}";
                default: return $"a cause against {ruler}";
            }
        }

        /// <summary>A rising is formed: its leader and the houses with him. houses: other member houses' names (the leader's not
        /// among them); at most four are named.</summary>
        public static string Formed(string leader, string house, string factionType, string realm, string ruler, IList<string> houses)
        {
            string with = houses == null || houses.Count == 0 ? "" : $" Beside {leader} {(houses.Count == 1 ? "stands" : "stand")} the {Houses(houses)}.";
            return $"Hear this! {leader} of {house} claims {Cause(factionType, realm, ruler)}.{with} Let every man know where he stands.";
        }

        public static string Declares(string lord, string house, string leader) => $"{lord} of {house} has declared for {leader}!";

        public static string Rally(string leader, string town) => $"{leader} calls the lords of the cause to {town}. Their banners will be seen on the roads.";

        public static string War(string leader, string realm) => $"{leader} has raised the standard against {realm}! It is war within the realm.";

        public static string Crowned(string leader, string realm) => $"{leader} is crowned ruler of {realm}! The rising has carried the day.";

        public static string Broken(string leader) => $"The claim of {leader} is broken. Those who rode for that cause must make their peace.";

        private static string Houses(IList<string> names)
        {
            if (names.Count == 1) return "house of " + names[0];
            var list = new List<string>();
            for (int i = 0; i < names.Count && i < 4; i++) list.Add(names[i]);
            if (names.Count > 4) return "houses of " + string.Join(", ", list) + $" and {names.Count - 4} more";
            return "houses of " + string.Join(", ", list.GetRange(0, list.Count - 1)) + " and " + list[list.Count - 1];
        }
    }
}
