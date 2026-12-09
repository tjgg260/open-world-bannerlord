using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.WorldStory.Sim
{
    /// <summary>
    /// The order in which the arising director tries its openings (ArisingDirector.Daily and, for causes near the player, its hourly pass).
    /// Today: nearest the player first, a template offered last time pushed back 200 map units. With no salt this is that order exactly
    /// (a stable sort over the same float sums), so the switch off changes nothing. With a salt, each opening's distance is scaled by its own
    /// per-campaign factor in [1 - Spread, 1 + Spread], so a nearer opening is still likelier first but two campaigns need not start alike.
    /// No TaleWorlds types (tools/tests).
    /// </summary>
    public static class QuestDirectorRules
    {
        /// <summary>Map units added for the template offered last (ArisingTemplates.Daily since 0.1).</summary>
        public const float RepeatPenalty = 200f;

        /// <summary>How far a salt may stretch or shrink an opening's distance, as a share of it.</summary>
        public const float Spread = 0.5f;

        /// <summary>An opening's distance as the director weighs it.</summary>
        public static float Score(float distance, string template, string lastTemplate, string salt, string key)
        {
            float f = string.IsNullOrEmpty(salt) ? 1f : 1f + Spread * (float)(2.0 * WorldSalt.Unit(salt, key) - 1.0);
            return distance * f + (lastTemplate != null && template == lastTemplate ? RepeatPenalty : 0f);
        }

        /// <summary>R-126 phase 2 (world_quests_pacing): what one tier (QuestPacing.Tier) adds, more than any distance on the map.</summary>
        public const float TierStep = 1e6f;

        /// <summary>Indexes into the openings, in the order to try them: by <see cref="Score"/>, ties in their own order (stable). With tiers
        /// (phase 2's pacing), a lower tier always comes first; null tiers, today's order exactly.</summary>
        public static List<int> Order(IReadOnlyList<float> distances, IReadOnlyList<string> templates, IReadOnlyList<string> keys, string lastTemplate, string salt,
            IReadOnlyList<int> tiers = null)
        {
            int n = distances?.Count ?? 0;
            var score = new float[n];
            var order = new List<int>(n);
            for (int i = 0; i < n; i++)
            {
                score[i] = Score(distances[i], templates?[i], lastTemplate, salt, keys?[i]) + (tiers == null ? 0f : tiers[i] * TierStep);
                // insertion: after every earlier one that scores the same or less (stable, as LINQ's OrderBy)
                int at = order.Count;
                while (at > 0 && score[order[at - 1]] > score[i]) at--;
                order.Insert(at, i);
            }
            return order;
        }
    }
}
