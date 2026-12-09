using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// A starving garrison's surrender (SiegeSurrender's rules, moved here unchanged so tools/tests can check them): the chance
    /// it takes the player's terms, and the day it offers its own. Pure numbers; the caller reads the siege.
    /// </summary>
    public static class SurrenderRules
    {
        /// <summary>The terms' chance before the game's clamp to 2-90 %: 12 % a day starving, 12 % per unit of the odds
        /// (besiegers / garrison, the garrison at least 1) above two to one, 15 % with the stores empty, 10 % under a blockade, less 5 %.</summary>
        public static float ChanceUnclamped(float starvingDays, int besiegers, int garrison, bool storesEmpty, bool blockade)
        {
            float odds = besiegers / (float)Math.Max(1, garrison);
            return 0.12f * starvingDays + 0.12f * (odds - 2f) + (storesEmpty ? 0.15f : 0f) + (blockade ? 0.1f : 0f) - 0.05f;
        }

        public const float ChanceMin = 0.02f, ChanceMax = 0.9f;

        /// <summary>Days starving before a garrison offers its keys: the setting, two days sooner under a blockade, at least one.</summary>
        public static float DaysBeforeTerms(float settingDays, bool blockade) => Math.Max(1f, settingDays - (blockade ? 2f : 0f));

        /// <summary>Whether a garrison starving since <paramref name="since"/> offers its terms today (once a siege).</summary>
        public static bool OffersTerms(float today, float since, float daysBeforeTerms, bool alreadyOffered) =>
            !(today - since < daysBeforeTerms || alreadyOffered);

        // ---- the save (SiegeSurrender.SyncData): "id=day;..." for the starving garrisons, "id,..." for the terms offered ----

        public static string WriteStarving(IEnumerable<KeyValuePair<string, float>> starvingSince) =>
            string.Join(";", starvingSince.Select(kv => kv.Key + "=" + kv.Value.ToString(CultureInfo.InvariantCulture)));

        public static string WriteOffered(IEnumerable<string> termsOffered) => string.Join(",", termsOffered);

        /// <summary>Reads the starving garrisons back: a pair with no '=' (or one first) or an unreadable day is skipped.</summary>
        public static void ReadStarving(string saved, IDictionary<string, float> starvingSince)
        {
            foreach (string pair in (saved ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0 && float.TryParse(pair.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float day))
                    starvingSince[pair.Substring(0, eq)] = day;
            }
        }

        public static void ReadOffered(string saved, ICollection<string> termsOffered)
        {
            foreach (string id in (saved ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) termsOffered.Add(id);
        }
    }
}
