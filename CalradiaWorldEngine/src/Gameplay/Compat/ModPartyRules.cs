using System;
using System.Collections.Generic;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// Mod-made parties in the world (the mod compatibility plan, workstream 3; the relay 12-06): the pure rules for parties and people whose
    /// culture, troops or numbers a mod made and we have never met. Game-free, for the xUnit tests (ModPartyRulesTests).
    /// </summary>
    public static class ModPartyRules
    {
        /// <summary>Where a man with no kit of his own gets one (voice_accent_fallback / party_kit_fallback), best first.</summary>
        public enum KitSource { Own, CultureBasic, CultureElite, CultureMilitia, Civilian, None }

        /// <summary>A troop the game gives no battle clothes (a mod's template with an empty or missing equipment set) would spawn bare or not
        /// at all: his own kit if he has one, else his culture's basic, elite or militia troop's, else his civilian clothes, else nothing to
        /// give (the man is left as the game makes him).</summary>
        public static KitSource KitFor(bool own, bool basic, bool elite, bool militia, bool civilian) =>
            own ? KitSource.Own : basic ? KitSource.CultureBasic : elite ? KitSource.CultureElite : militia ? KitSource.CultureMilitia : civilian ? KitSource.Civilian : KitSource.None;

        /// <summary>The accent a speaker is cast in. His culture's own (native's model; empty for a culture it has never heard of, and
        /// the same as null for a troop with no culture); else his side's (the realm or party he walks with); else the town's he stands in;
        /// else one the pack has, the same one every time for that culture (so a mod's culture always sounds the same). "" when the pack
        /// has none. <paramref name="own"/> is kept as it is when native gave one, even if the pack has no voices of it (a bandit
        /// culture: the line stays on screen, as before).</summary>
        public static string AccentFor(string own, string side, string town, IEnumerable<string> pack, string cultureId)
        {
            if (!string.IsNullOrEmpty(own)) return own;
            List<string> have = pack == null ? new List<string>() : pack.Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.Ordinal).OrderBy(a => a, StringComparer.Ordinal).ToList();
            if (have.Count == 0) return "";
            if (!string.IsNullOrEmpty(side) && have.Contains(side)) return side;
            if (!string.IsNullOrEmpty(town) && have.Contains(town)) return town;
            uint h = 2166136261u;
            foreach (char c in cultureId ?? "") { h ^= c; h *= 16777619u; }
            return have[(int)(h % (uint)have.Count)];
        }

        /// <summary>Whether another party's group may be made this update: at most <paramref name="cap"/> new groups an update, so a mod that
        /// drops a crowd of parties beside the player (a warband wave, an army's arrival) is built up over a few updates, not in one frame.</summary>
        public static bool MayCreateGroup(int createdThisUpdate, int cap) => createdThisUpdate < Math.Max(1, cap);
    }
}
